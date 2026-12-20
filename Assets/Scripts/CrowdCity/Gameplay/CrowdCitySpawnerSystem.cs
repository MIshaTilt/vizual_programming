using Latios.Kinemation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;

namespace CrowdCity
{
    [UpdateInGroup(typeof(SimulationSystemGroup), OrderFirst = true)]
    [BurstCompile]
    public partial struct CrowdCitySpawnerSystem : ISystem
    {
        private EntityQuery _citizensQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CrowdConfig>();
            state.RequireForUpdate<MatchState>();
            state.RequireForUpdate<RandomStateData>();

            _citizensQuery = SystemAPI.QueryBuilder()
                .WithAll<CitizenData>()
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singletonEntity = SystemAPI.GetSingletonEntity<MatchState>();
            var matchState = SystemAPI.GetComponent<MatchState>(singletonEntity);

            if (matchState.StartRequested == 1)
            {
                matchState.StartRequested = 0;
                if (matchState.Phase == CrowdConstants.MatchMenu)
                {
                    matchState.Phase = CrowdConstants.MatchPlaying;
                }
                SystemAPI.SetComponent(singletonEntity, matchState);
            }

            // Handle live club selection preview while in menu (no full respawn needed)
            if (matchState.InitialSpawnDone == 1 && matchState.RestartRequested == 0 && matchState.ClubApplyRequested == 1)
            {
                matchState.ClubApplyRequested = 0;
                SystemAPI.SetComponent(singletonEntity, matchState);

                state.Dependency.Complete();
                var liveTeams = SystemAPI.GetBuffer<TeamStateElement>(singletonEntity);
                AssignClubColorsAndIds(ref liveTeams, matchState.SelectedPlayerClubId);

                if (!_citizensQuery.IsEmptyIgnoreFilter)
                {
                    var liveCitizens = _citizensQuery.ToEntityArray(Allocator.Temp);
                    var citLookup = SystemAPI.GetComponentLookup<CitizenData>(true);
                    var colLookup = SystemAPI.GetComponentLookup<URPMaterialPropertyBaseColor>(false);
                    for (int i = 0; i < liveCitizens.Length; i++)
                    {
                        Entity e = liveCitizens[i];
                        var cit = citLookup[e];
                        if (cit.TeamId < liveTeams.Length && cit.MeshEntity != Entity.Null && colLookup.HasComponent(cit.MeshEntity))
                        {
                            colLookup[cit.MeshEntity] = new URPMaterialPropertyBaseColor { Value = liveTeams[cit.TeamId].Color };
                        }
                    }
                    liveCitizens.Dispose();
                }
            }

            bool needsSpawn = matchState.InitialSpawnDone == 0 || matchState.RestartRequested == 1;
            if (!needsSpawn)
            {
                return;
            }

            var config = SystemAPI.GetSingleton<CrowdConfig>();
            Entity p0 = config.CitizenPrefabCP != Entity.Null ? config.CitizenPrefabCP : config.CitizenPrefab;
            Entity p1 = config.CitizenPrefabSI != Entity.Null ? config.CitizenPrefabSI : config.CitizenPrefab;
            Entity p2 = config.CitizenPrefabBurberry != Entity.Null ? config.CitizenPrefabBurberry : config.CitizenPrefab;
            if (p0 == Entity.Null) p0 = p1 != Entity.Null ? p1 : p2;
            if (p1 == Entity.Null) p1 = p0;
            if (p2 == Entity.Null) p2 = p0;
            if (p0 == Entity.Null)
            {
                return;
            }

            state.Dependency.Complete();

            // Clear existing citizens if restarting (NativeArray overload expands LinkedEntityGroup to linked SM_StickMan children)
            if (!_citizensQuery.IsEmptyIgnoreFilter)
            {
                var existingCitizens = _citizensQuery.ToEntityArray(Allocator.Temp);
                state.EntityManager.DestroyEntity(existingCitizens);
                existingCitizens.Dispose();
            }

            var rng = SystemAPI.GetComponent<RandomStateData>(singletonEntity).Rng;
            var teams = SystemAPI.GetBuffer<TeamStateElement>(singletonEntity);
            teams.Clear();

            // Index 0 = Neutral, 1 = Player, 2..8 = AI Rivals
            InitTeams(ref teams, ref config.WaypointsBlob.Value, config, matchState.SelectedPlayerClubId, ref rng);

            int totalToSpawn = config.InitialNeutralCount + (1 + config.AITeamCount) * config.InitialTeamSize;
            var spawnedEntities = new NativeArray<Entity>(totalToSpawn, Allocator.Temp);
            int c0 = totalToSpawn / 3;
            int c1 = totalToSpawn / 3;
            int c2 = totalToSpawn - c0 - c1;
            if (c0 > 0) state.EntityManager.Instantiate(p0, spawnedEntities.GetSubArray(0, c0));
            if (c1 > 0) state.EntityManager.Instantiate(p1, spawnedEntities.GetSubArray(c0, c1));
            if (c2 > 0) state.EntityManager.Instantiate(p2, spawnedEntities.GetSubArray(c0 + c1, c2));

            // Fisher-Yates shuffle so all 3 casual gear styles mix uniformly across clubs & passersby
            for (int i = totalToSpawn - 1; i > 0; i--)
            {
                int j = rng.NextInt(0, i + 1);
                Entity tmp = spawnedEntities[i];
                spawnedEntities[i] = spawnedEntities[j];
                spawnedEntities[j] = tmp;
            }

            var citizenLookup = SystemAPI.GetComponentLookup<CitizenData>(false);
            // Instantiate invalidates previously acquired dynamic buffers.
            teams = SystemAPI.GetBuffer<TeamStateElement>(singletonEntity);
            var transformLookup = SystemAPI.GetComponentLookup<LocalTransform>(false);
            var animStateLookup = SystemAPI.GetComponentLookup<AnimationState>(false);
            var colorLookup = SystemAPI.GetComponentLookup<URPMaterialPropertyBaseColor>(false);
            var depMeshLookup = SystemAPI.GetBufferLookup<DependentSkinnedMesh>(true);

            ref var obstacles = ref config.ObstaclesBlob.Value;
            ref var waypoints = ref config.WaypointsBlob.Value;
            int idx = 0;

            // Spawn team crowds (Team 1 = Player, 2..AITeamCount+1 = AI)
            int activeTeams = 1 + config.AITeamCount;
            for (int t = 1; t <= activeTeams; t++)
            {
                TeamStateElement team = teams[t];
                for (int m = 0; m < config.InitialTeamSize; m++)
                {
                    Entity e = spawnedEntities[idx++];
                    float angle = rng.NextFloat(0f, math.PI * 2f);
                    float2 pos = team.LeaderPos + CrowdFormationMath.GetFormationOffset((ushort)m, e.Index, config.FormationSpacing);
                    ObstacleMath.ResolveObstacles(ref pos, 0.45f, config.MapHalfSize, ref obstacles);

                    float phase = rng.NextFloat(0f, 1.5f);
                    var citizen = citizenLookup[e];
                    if (citizen.MeshEntity == Entity.Null && depMeshLookup.HasBuffer(e))
                    {
                        var depMeshes = depMeshLookup[e];
                        if (depMeshes.Length > 0)
                        {
                            citizen.MeshEntity = depMeshes[0].skinnedMesh;
                        }
                    }
                    citizen.TeamId = (byte)t;
                    citizen.ConvertCooldown = 0f;
                    citizen.WanderTimer = rng.NextFloat(0.5f, 3.0f);
                    citizen.WanderDir = math.normalizesafe(new float2(rng.NextFloat(-1f, 1f), rng.NextFloat(-1f, 1f)), new float2(0f, 1f));
                    citizen.BaseSpeed = config.BaseMoveSpeed * rng.NextFloat(0.95f, 1.08f);
                    citizen.AnimPhaseOffset = phase;
                    citizen.CurrentAnimIntent = CrowdConstants.ClipIdle;
                    citizen.FormationSlot = (ushort)m;
                    citizen.Velocity = float2.zero;
                    citizen.FightTimer = 0f;
                    citizen.PendingTeamId = 0;
                    citizen.FightFocusPos = float2.zero;
                    citizenLookup[e] = citizen;

                    transformLookup[e] = LocalTransform.FromPositionRotation(
                        new float3(pos.x, 0f, pos.y),
                        quaternion.RotateY(angle));

                    if (animStateLookup.HasComponent(e))
                    {
                        animStateLookup[e] = new AnimationState
                        {
                            CurrentClipID = CrowdConstants.ClipIdle,
                            Time = phase,
                            Speed = 1f
                        };
                    }

                    if (citizen.MeshEntity != Entity.Null && colorLookup.HasComponent(citizen.MeshEntity))
                    {
                        colorLookup[citizen.MeshEntity] = new URPMaterialPropertyBaseColor { Value = team.Color };
                    }
                }
            }

            // Spawn Neutral citizens distributed across streets & plazas
            float4 neutralColor = teams[0].Color;
            for (int n = 0; n < config.InitialNeutralCount; n++)
            {
                Entity e = spawnedEntities[idx++];
                float2 pos = PickValidStreetPosition(ref rng, config.MapHalfSize, ref obstacles, ref waypoints);

                float angle = rng.NextFloat(0f, math.PI * 2f);
                float2 dir = new float2(math.cos(angle), math.sin(angle));
                float phase = rng.NextFloat(0f, 1.5f);

                var citizen = citizenLookup[e];
                if (citizen.MeshEntity == Entity.Null && depMeshLookup.HasBuffer(e))
                {
                    var depMeshes = depMeshLookup[e];
                    if (depMeshes.Length > 0)
                    {
                        citizen.MeshEntity = depMeshes[0].skinnedMesh;
                    }
                }
                citizen.TeamId = CrowdConstants.TeamNeutral;
                citizen.ConvertCooldown = 0f;
                citizen.WanderTimer = rng.NextFloat(1.0f, 4.5f);
                citizen.WanderDir = dir;
                citizen.BaseSpeed = config.BaseMoveSpeed * rng.NextFloat(0.95f, 1.08f);
                citizen.AnimPhaseOffset = phase;
                citizen.CurrentAnimIntent = CrowdConstants.ClipWalk;
                citizen.FormationSlot = 0;
                citizen.Velocity = float2.zero;
                citizen.FightTimer = 0f;
                citizen.PendingTeamId = 0;
                citizen.FightFocusPos = float2.zero;
                citizenLookup[e] = citizen;

                transformLookup[e] = LocalTransform.FromPositionRotation(
                    new float3(pos.x, 0f, pos.y),
                    quaternion.LookRotationSafe(new float3(dir.x, 0f, dir.y), math.up()));

                if (animStateLookup.HasComponent(e))
                {
                    animStateLookup[e] = new AnimationState
                    {
                        CurrentClipID = CrowdConstants.ClipWalk,
                        Time = phase,
                        Speed = rng.NextFloat(0.85f, 1.15f)
                    };
                }

                if (citizen.MeshEntity != Entity.Null && colorLookup.HasComponent(citizen.MeshEntity))
                {
                    colorLookup[citizen.MeshEntity] = new URPMaterialPropertyBaseColor { Value = neutralColor };
                }
            }

            spawnedEntities.Dispose();

            // Reset match state
            bool wasRestart = matchState.RestartRequested == 1;
            bool returnToMenu = matchState.ReturnToMenuRequested == 1;
            matchState.InitialSpawnDone = 1;
            matchState.RestartRequested = 0;
            matchState.ClubApplyRequested = 0;
            matchState.ReturnToMenuRequested = 0;
            matchState.Phase = (wasRestart && !returnToMenu) ? CrowdConstants.MatchPlaying : CrowdConstants.MatchMenu;
            matchState.TimeRemaining = config.MatchDuration;
            matchState.TotalAbsorbedByPlayer = 0;
            matchState.TotalActiveCitizens = totalToSpawn;
            matchState.WinnerTeamId = 0;
            matchState.LastCountdownSecond = 11;

            SystemAPI.SetComponent(singletonEntity, matchState);
            SystemAPI.SetComponent(singletonEntity, new RandomStateData { Rng = rng });

            var sounds = SystemAPI.GetBuffer<SoundEventElement>(singletonEntity);
            sounds.Clear();
            var fxEvents = SystemAPI.GetBuffer<FightFxEvent>(singletonEntity);
            fxEvents.Clear();
        }

        private static void InitTeams(
            ref DynamicBuffer<TeamStateElement> teams,
            ref CityWaypointsBlob waypoints,
            in CrowdConfig config,
            byte selectedPlayerClubId,
            ref Unity.Mathematics.Random rng)
        {
            // Team 0: Neutral
            teams.Add(new TeamStateElement
            {
                TeamId = 0,
                ClubId = 0,
                Color = new float4(0.84f, 0.85f, 0.88f, 1f),
                LeaderPos = float2.zero,
                LeaderVelocity = float2.zero,
                MoveDir = float2.zero,
                TargetPos = float2.zero,
                AiDecisionTimer = 0f,
                MemberCount = config.InitialNeutralCount,
                PeakCount = config.InitialNeutralCount,
                IsAlive = 1,
                IsPlayer = 0
            });

            int activeTeams = 1 + config.AITeamCount;
            ref var obstacles = ref config.ObstaclesBlob.Value;

            for (int t = 1; t < CrowdConstants.MaxTeams; t++)
            {
                bool active = t <= activeTeams;
                float2 spawnPos = float2.zero;

                if (t > 1)
                {
                    float ringAngle = ((t - 2) / (float)math.max(1, config.AITeamCount)) * math.PI * 2f + 0.35f;
                    float ringDist = config.MapHalfSize * 0.56f;
                    spawnPos = new float2(math.cos(ringAngle), math.sin(ringAngle)) * ringDist;
                    ObstacleMath.ResolveObstacles(ref spawnPos, 2.5f, config.MapHalfSize, ref obstacles);
                }

                float2 initialTarget = waypoints.Points.Length > 0
                    ? waypoints.Points[rng.NextInt(0, waypoints.Points.Length)]
                    : float2.zero;

                teams.Add(new TeamStateElement
                {
                    TeamId = (byte)t,
                    ClubId = (byte)t,
                    Color = new float4(0.8f, 0.8f, 0.8f, 1f),
                    LeaderPos = spawnPos,
                    LeaderVelocity = float2.zero,
                    MoveDir = float2.zero,
                    TargetPos = initialTarget,
                    AiDecisionTimer = rng.NextFloat(0f, 0.35f),
                    MemberCount = active ? config.InitialTeamSize : 0,
                    PeakCount = active ? config.InitialTeamSize : 0,
                    IsAlive = (byte)(active ? 1 : 0),
                    IsPlayer = (byte)(t == CrowdConstants.TeamPlayer ? 1 : 0)
                });
            }

            AssignClubColorsAndIds(ref teams, selectedPlayerClubId);
        }

        private static void AssignClubColorsAndIds(ref DynamicBuffer<TeamStateElement> teams, byte selectedPlayerClubId)
        {
            // Vibrant low-poly palette matching Clubs 1..8
            FixedList512Bytes<float4> colors = default;
            colors.Add(new float4(0.14f, 0.56f, 1.00f, 1f)); // 1: Динамо
            colors.Add(new float4(0.96f, 0.24f, 0.24f, 1f)); // 2: Спартак
            colors.Add(new float4(1.00f, 0.56f, 0.12f, 1f)); // 3: Урал
            colors.Add(new float4(0.16f, 0.82f, 0.42f, 1f)); // 4: Краснодар
            colors.Add(new float4(0.68f, 0.28f, 0.96f, 1f)); // 5: Фиорентина
            colors.Add(new float4(0.98f, 0.82f, 0.14f, 1f)); // 6: Ростов
            colors.Add(new float4(0.10f, 0.86f, 0.90f, 1f)); // 7: Зенит
            colors.Add(new float4(0.96f, 0.28f, 0.72f, 1f)); // 8: Палермо

            byte chosen = (byte)math.clamp((int)selectedPlayerClubId, 1, 8);
            if (teams.Length > CrowdConstants.TeamPlayer)
            {
                var pTeam = teams[CrowdConstants.TeamPlayer];
                pTeam.ClubId = chosen;
                pTeam.Color = colors[chosen - 1];
                teams[CrowdConstants.TeamPlayer] = pTeam;
            }

            byte aiClub = 1;
            for (int t = 2; t < teams.Length; t++)
            {
                if (aiClub == chosen)
                {
                    aiClub++;
                }

                if (aiClub <= 8)
                {
                    var aiTeam = teams[t];
                    aiTeam.ClubId = aiClub;
                    aiTeam.Color = colors[aiClub - 1];
                    teams[t] = aiTeam;
                    aiClub++;
                }
            }
        }

        private static float2 PickValidStreetPosition(
            ref Unity.Mathematics.Random rng,
            float mapHalfSize,
            ref CityObstaclesBlob obstacles,
            ref CityWaypointsBlob waypoints)
        {
            float spawnLimit = mapHalfSize - 3f;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                float2 candidate;
                if (waypoints.Points.Length > 0 && attempt < 12)
                {
                    float2 wp = waypoints.Points[rng.NextInt(0, waypoints.Points.Length)];
                    candidate = wp + new float2(rng.NextFloat(-12f, 12f), rng.NextFloat(-12f, 12f));
                }
                else
                {
                    candidate = new float2(rng.NextFloat(-spawnLimit, spawnLimit), rng.NextFloat(-spawnLimit, spawnLimit));
                }

                candidate = math.clamp(candidate, new float2(-spawnLimit, -spawnLimit), new float2(spawnLimit, spawnLimit));
                if (!ObstacleMath.IsInsideAnyObstacle(candidate, 0.8f, ref obstacles))
                {
                    return candidate;
                }
            }

            float2 fallback = waypoints.Points.Length > 0
                ? waypoints.Points[rng.NextInt(0, waypoints.Points.Length)]
                : float2.zero;
            ObstacleMath.ResolveObstacles(ref fallback, 0.8f, mapHalfSize, ref obstacles);
            return fallback;
        }
    }
}
