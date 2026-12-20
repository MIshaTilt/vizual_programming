using System;
using System.IO;
using Latios.Kinemation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CrowdCity.Editor
{
    [InitializeOnLoad]
    public static class CrowdCityPlayModeVerifier
    {
        private const double StartupTimeoutSeconds = 600; // First SubScene import can take several minutes.
        private const string SessionKeyActive = "CrowdCity_VerifyActive";
        private const string SessionKeyStage = "CrowdCity_VerifyStage";
        private const string SessionKeyExitOnDone = "CrowdCity_VerifyExit";
        private const string SessionKeyExitCode = "CrowdCity_VerifyExitCode";
        private static readonly string ScratchDir = Path.GetFullPath("Logs/CrowdCity");

        private static double _stageStartTime;
        private static int _frameCounter;
        private static float _fpsAccum;
        private static int _fpsFrames;
        private static int _runtimeErrors;
        private static bool _sampledBoneA;
        private static quaternion _boneRotA;
        private static float _maxBoneDelta;
        private static int _observedBlends;
        private static int _citizensCount;
        private static int _skeletonCount;
        private static Entity _fighter;
        private static bool _sawFight;
        private static bool _resumedFollow;

        static CrowdCityPlayModeVerifier()
        {
            if (!SessionState.GetBool(SessionKeyActive, false))
            {
                return;
            }

            Application.logMessageReceived += OnLogReceived;
            EditorApplication.update += OnEditorUpdate;
            _stageStartTime = EditorApplication.timeSinceStartup;
        }

        [MenuItem("Tools/Crowd City/Verify PlayMode (Interactive)")]
        public static void RunInteractiveVerification()
        {
            StartVerification(exitEditorOnDone: false);
        }

        public static void RunBatchVerification()
        {
            StartVerification(exitEditorOnDone: true);
        }

        private static void StartVerification(bool exitEditorOnDone)
        {
            Directory.CreateDirectory(ScratchDir);
            EditorSceneManager.OpenScene(CrowdCitySceneBuilder.MainScenePath, OpenSceneMode.Single);

            SessionState.SetBool(SessionKeyActive, true);
            SessionState.SetInt(SessionKeyStage, 0);
            SessionState.SetBool(SessionKeyExitOnDone, exitEditorOnDone);
            SessionState.SetInt(SessionKeyExitCode, 0);

            Application.logMessageReceived -= OnLogReceived;
            Application.logMessageReceived += OnLogReceived;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            _stageStartTime = EditorApplication.timeSinceStartup;

            Debug.Log("[Verify] Starting CrowdCity PlayMode verification...");
            EditorApplication.EnterPlaymode();
        }

        private static void OnLogReceived(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                _runtimeErrors++;
            }
        }

        private static void OnEditorUpdate()
        {
            if (!SessionState.GetBool(SessionKeyActive, false))
            {
                EditorApplication.update -= OnEditorUpdate;
                Application.logMessageReceived -= OnLogReceived;
                return;
            }

            int stage = SessionState.GetInt(SessionKeyStage, 0);
            double elapsed = EditorApplication.timeSinceStartup - _stageStartTime;

            // Stage 0: Wait for PlayMode + SubScene spawn
            if (stage == 0)
            {
                if (!EditorApplication.isPlaying)
                {
                    if (elapsed > StartupTimeoutSeconds)
                    {
                        FailAndFinish("Timed out waiting for PlayMode to start.");
                    }
                    return;
                }

                var world = World.DefaultGameObjectInjectionWorld;
                if (world == null || !world.IsCreated)
                {
                    if (elapsed > StartupTimeoutSeconds) FailAndFinish("DefaultGameObjectInjectionWorld not created.");
                    return;
                }

                var em = world.EntityManager;
                using var matchQ = em.CreateEntityQuery(ComponentType.ReadOnly<MatchState>());
                if (matchQ.IsEmptyIgnoreFilter)
                {
                    if (elapsed > StartupTimeoutSeconds) FailAndFinish("MatchState singleton not baked from SubScene.");
                    return;
                }

                var match = matchQ.GetSingleton<MatchState>();
                if (match.InitialSpawnDone == 0 || match.TotalActiveCitizens < 1000)
                {
                    _frameCounter = 0;
                    if (elapsed > StartupTimeoutSeconds) FailAndFinish($"Spawn incomplete: done={match.InitialSpawnDone}, citizens={match.TotalActiveCitizens}");
                    return;
                }

                // Wait a few frames so Camera & Entities Graphics finish rendering the SubScene and citizens
                _frameCounter++;
                if (_frameCounter < 12)
                {
                    return;
                }

                _citizensCount = match.TotalActiveCitizens;
                using var skelQ = em.CreateEntityQuery(
                    ComponentType.ReadOnly<OptimizedSkeletonHierarchyBlobReference>(),
                    ComponentType.ReadOnly<AnimationClipsHolder>(),
                    ComponentType.ReadOnly<AnimationState>(),
                    ComponentType.ReadOnly<AnimationTransition>(),
                    ComponentType.ReadOnly<OptimizedBoneTransform>());
                _skeletonCount = skelQ.CalculateEntityCount();

                // Capture start screenshot + camera render
                CaptureCameraPng(Path.Combine(ScratchDir, "verify_start_cam.png"));
                ScreenCapture.CaptureScreenshot(Path.Combine(ScratchDir, "verify_start.png"));

                // Advance to Stage 1: sample bone pose A, start match, disable InputBridge for deterministic steering
                SampleFirstBone(em, skelQ, out _boneRotA);
                _sampledBoneA = true;

                var inputBridge = UnityEngine.Object.FindFirstObjectByType<CrowdInputBridge>();
                if (inputBridge != null) inputBridge.enabled = false;

                Entity singleton = matchQ.GetSingletonEntity();
                if (!CheckDetour(em, singleton) || !CheckStates(em))
                {
                    FailAndFinish("Building detour or initial citizen states failed.");
                    return;
                }

                // Trigger an attacker's short fight, without transferring them to another team.
                using var members = em.CreateEntityQuery(ComponentType.ReadOnly<CitizenFollowState>());
                using var followers = members.ToEntityArray(Allocator.Temp);
                if (followers.Length == 0)
                {
                    FailAndFinish("No team members found.");
                    return;
                }
                _fighter = followers[0];
                var fighter = em.GetComponentData<CitizenData>(_fighter);
                fighter.FightFocusPos = em.GetComponentData<Unity.Transforms.LocalTransform>(_fighter).Position.xz;
                fighter.FightTimer = 0.45f;
                fighter.ConvertCooldown = 2f;
                em.SetComponentData(_fighter, fighter);
                _sawFight = _resumedFollow = false;

                match.StartRequested = 1;
                em.SetComponentData(singleton, match);

                _frameCounter = 0;
                _fpsAccum = 0f;
                _fpsFrames = 0;
                _maxBoneDelta = 0f;
                _observedBlends = 0;
                _stageStartTime = EditorApplication.timeSinceStartup;
                SessionState.SetInt(SessionKeyStage, 1);
                Debug.Log($"[Verify] Stage 0 passed: citizens={_citizensCount}, skeletons={_skeletonCount}. Starting match...");
                return;
            }

            // Stage 1: Run active match for ~5 seconds
            if (stage == 1)
            {
                if (!EditorApplication.isPlaying)
                {
                    FailAndFinish("PlayMode exited unexpectedly.");
                    return;
                }

                _frameCounter++;
                _fpsAccum += Time.unscaledDeltaTime;
                _fpsFrames++;

                var world = World.DefaultGameObjectInjectionWorld;
                var em = world.EntityManager;

                using (var inputQ = em.CreateEntityQuery(ComponentType.ReadWrite<PlayerInputData>()))
                {
                    if (!inputQ.IsEmptyIgnoreFilter)
                    {
                        float angle = (float)(elapsed * 0.65);
                        float2 steer = math.normalizesafe(new float2(math.cos(angle), math.sin(angle)));
                        inputQ.SetSingleton(new PlayerInputData { MoveInput = steer });
                    }
                }

                _sawFight |= em.IsComponentEnabled<CitizenFightState>(_fighter);
                _resumedFollow |= _sawFight && em.IsComponentEnabled<CitizenFollowState>(_fighter);

                // Check bone movement & animation transitions
                using (var skelQ = em.CreateEntityQuery(
                    ComponentType.ReadOnly<AnimationTransition>(),
                    ComponentType.ReadOnly<OptimizedBoneTransform>()))
                {
                    if (_sampledBoneA && _frameCounter >= 12)
                    {
                        if (SampleFirstBone(em, skelQ, out quaternion boneRotB))
                        {
                            float delta = math.length(boneRotB.value - _boneRotA.value);
                            if (delta > _maxBoneDelta) _maxBoneDelta = delta;
                        }
                    }

                    using var transitions = skelQ.ToComponentDataArray<AnimationTransition>(Allocator.Temp);
                    for (int i = 0; i < transitions.Length; i++)
                    {
                        if (transitions[i].Active == 1) _observedBlends++;
                    }
                }

                if (elapsed >= 5.0 && (_frameCounter >= 30 || elapsed >= 60.0))
                {
                    CaptureCameraPng(Path.Combine(ScratchDir, "verify_gameplay_cam.png"));
                    ScreenCapture.CaptureScreenshot(Path.Combine(ScratchDir, "verify_gameplay.png"));

                    using var matchQ = em.CreateEntityQuery(ComponentType.ReadOnly<MatchState>(), ComponentType.ReadOnly<TeamStateElement>());
                    var match = matchQ.GetSingleton<MatchState>();
                    var teams = em.GetBuffer<TeamStateElement>(matchQ.GetSingletonEntity());
                    int playerCount = teams.Length > CrowdConstants.TeamPlayer ? teams[CrowdConstants.TeamPlayer].MemberCount : 0;
                    float avgFps = _fpsAccum > 0.01f ? _fpsFrames / _fpsAccum : 0f;

                    bool statesOk = CheckStates(em) && _resumedFollow;
                    Debug.Log($"[VERIFY_SUMMARY] states={statesOk} fight={_sawFight} resumed={_resumedFollow} citizens={_citizensCount} skeletons={_skeletonCount} boneDelta={_maxBoneDelta:F4} blendsObserved={_observedBlends} absorbed={match.TotalAbsorbedByPlayer} playerCount={playerCount} fps={avgFps:F1} errors={_runtimeErrors}");

                    int exitCode = (statesOk && _runtimeErrors == 0 && _citizensCount >= 1000 && _skeletonCount >= 1000 && _maxBoneDelta > 0.001f) ? 0 : 1;
                    SessionState.SetInt(SessionKeyExitCode, exitCode);
                    SessionState.SetInt(SessionKeyStage, 2);
                    _stageStartTime = EditorApplication.timeSinceStartup;
                    EditorApplication.ExitPlaymode();
                }
                return;
            }

            // Stage 2: Wait for PlayMode exit, then close batch process cleanly
            if (stage == 2)
            {
                if (!EditorApplication.isPlaying)
                {
                    bool shouldExit = SessionState.GetBool(SessionKeyExitOnDone, false);
                    int exitCode = SessionState.GetInt(SessionKeyExitCode, 0);
                    SessionState.EraseBool(SessionKeyActive);
                    SessionState.EraseInt(SessionKeyStage);
                    SessionState.EraseBool(SessionKeyExitOnDone);
                    SessionState.EraseInt(SessionKeyExitCode);
                    EditorApplication.update -= OnEditorUpdate;
                    Application.logMessageReceived -= OnLogReceived;

                    Debug.Log($"[Verify] Verification finished cleanly (exitCode={exitCode}).");
                    if (shouldExit)
                    {
                        EditorApplication.Exit(exitCode);
                    }
                }
            }
        }

        private static bool CheckStates(EntityManager em)
        {
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<CitizenData>());
            using var citizens = query.ToEntityArray(Allocator.Temp);
            foreach (var e in citizens)
            {
                var data = em.GetComponentData<CitizenData>(e);
                bool neutral = data.TeamId == CrowdConstants.TeamNeutral;
                bool fighting = !neutral && data.FightTimer > 0;
                if (em.IsComponentEnabled<CitizenWanderState>(e) != neutral ||
                    em.IsComponentEnabled<CitizenFightState>(e) != fighting ||
                    em.IsComponentEnabled<CitizenFollowState>(e) != (!neutral && !fighting))
                    return false;
            }
            return citizens.Length == _citizensCount;
        }

        private static bool CheckDetour(EntityManager em, Entity singleton)
        {
            // Cross the western block in CrowdCitySubScene from east to west.
            var config = em.GetComponentData<CrowdConfig>(singleton);
            var target = new float2(-62, -15);
            var bot = new TeamStateElement { TeamId = 2, LeaderPos = new float2(-30, -15), TargetPos = target };
            ref var city = ref config.ObstaclesBlob.Value;
            if (!CityGrid.Blocked(bot.LeaderPos, target, 0.9f, ref city)) return false;

            var flow = new CityFlowField();
            var buffer = em.GetBuffer<CityFlowDirection>(singleton);
            try
            {
                flow.Prepare(config, buffer);
                var fields = buffer.Reinterpret<float2>().AsNativeArray();
                for (int step = 0; step < 600; step++)
                {
                    CrowdLeaderAISystem.MoveAI(ref bot, config, 1f / 60f, ref flow, fields);
                    if (ObstacleMath.IsInsideAnyObstacle(bot.LeaderPos, 0f, ref city)) return false;
                    if (math.distance(bot.LeaderPos, target) < 0.5f)
                    {
                        Debug.Log($"[Verify] Flow Field detour reached target in {step + 1} steps.");
                        return true;
                    }
                }
                Debug.LogError($"[Verify] Detour stalled at {bot.LeaderPos}.");
                return false;
            }
            finally
            {
                flow.Dispose();
                buffer.Clear();
            }
        }

        private static bool SampleFirstBone(EntityManager em, EntityQuery skelQ, out quaternion rot)
        {
            rot = quaternion.identity;
            using var entities = skelQ.ToEntityArray(Allocator.Temp);
            if (entities.Length == 0) return false;

            var bones = em.GetBuffer<OptimizedBoneTransform>(entities[0]);
            if (bones.Length <= 2) return false;

            // Sample bone index 2 (or 1) local rotation
            int idx = math.min(2, bones.Length - 1);
            rot = bones[idx].boneTransform.rotation;
            return true;
        }

        private static void CaptureCameraPng(string path)
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            int w = 1280, h = 720;
            RenderTexture rt = new RenderTexture(w, h, 24);
            RenderTexture prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();

            cam.targetTexture = prev;
            RenderTexture.active = null;
            UnityEngine.Object.Destroy(rt);

            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        private static void FailAndFinish(string reason)
        {
            Debug.LogError($"[Verify] FAILED: {reason}");
            if (EditorApplication.isPlaying)
            {
                SessionState.SetInt(SessionKeyExitCode, 1);
                SessionState.SetInt(SessionKeyStage, 2);
                _stageStartTime = EditorApplication.timeSinceStartup;
                EditorApplication.ExitPlaymode();
                return;
            }

            bool shouldExit = SessionState.GetBool(SessionKeyExitOnDone, false);
            SessionState.EraseBool(SessionKeyActive);
            SessionState.EraseInt(SessionKeyStage);
            SessionState.EraseBool(SessionKeyExitOnDone);
            SessionState.EraseInt(SessionKeyExitCode);
            EditorApplication.update -= OnEditorUpdate;
            Application.logMessageReceived -= OnLogReceived;
            if (shouldExit) EditorApplication.Exit(1);
        }
    }
}
