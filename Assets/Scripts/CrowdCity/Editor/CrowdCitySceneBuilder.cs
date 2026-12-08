using System.Collections.Generic;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CrowdCity.Editor
{
    public static class CrowdCitySceneBuilder
    {
        public const string SubScenePath = "Assets/Scenes/CrowdCitySubScene.unity";
        public const string MainScenePath = "Assets/Scenes/CrowdCityScene.unity";
        private const string CityRoot = "Assets/SimplePoly City - Low Poly Assets/Prefab";

        [MenuItem("Tools/Crowd City/Build Complete Game")]
        public static void BuildCompleteGame()
        {
            GameObject citizenPrefab = CrowdCityAssetSetup.SetupAllAssets();

            BuildSubScene(citizenPrefab);
            BuildMainScene();
            ConfigureBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CrowdCitySceneBuilder] Complete Crowd City 3D scene and SubScene built successfully!");
        }

        [MenuItem("Tools/Crowd City/Start Active Match (PlayMode)")]
        public static void StartActiveMatchPlayMode()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[CrowdCitySceneBuilder] Enter Play Mode first.");
                return;
            }
            var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            var em = world.EntityManager;
            using var q = em.CreateEntityQuery(Unity.Entities.ComponentType.ReadWrite<MatchState>());
            if (q.IsEmptyIgnoreFilter) return;
            var e = q.GetSingletonEntity();
            var ms = em.GetComponentData<MatchState>(e);
            ms.StartRequested = 1;
            em.SetComponentData(e, ms);
            Debug.Log("[CrowdCitySceneBuilder] Active match started via PlayMode menu item.");
        }

        private static void BuildSubScene(GameObject citizenPrefab)
        {
            Scene subScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var obstacles = new List<Rect>();
            var waypoints = new List<Vector2>();

            // 1. Road & Asphalt Ground Foundation (180x180m)
            GameObject groundRoot = new GameObject("CityGround");
            GameObject groundPlane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            groundPlane.name = "AsphaltBase";
            groundPlane.transform.SetParent(groundRoot.transform);
            groundPlane.transform.position = new Vector3(0f, -0.02f, 0f);
            groundPlane.transform.localScale = new Vector3(19f, 1f, 19f);

            var roadMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/SimplePoly City - Low Poly Assets/Materials/Road.mat");
            if (roadMat != null)
            {
                groundPlane.GetComponent<MeshRenderer>().sharedMaterial = roadMat;
            }
            else
            {
                const string fallbackPath = "Assets/Materials/CityAsphaltFallback.mat";
                var fallbackMat = AssetDatabase.LoadAssetAtPath<Material>(fallbackPath);
                if (fallbackMat == null)
                {
                    fallbackMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    fallbackMat.color = new Color(0.24f, 0.26f, 0.30f);
                    AssetDatabase.CreateAsset(fallbackMat, fallbackPath);
                }
                groundPlane.GetComponent<MeshRenderer>().sharedMaterial = fallbackMat;
            }

            // Road grid coordinates: avenues at -60, -30, 0, 30, 60 (30m pitch)
            float[] avenues = { -60f, -30f, 0f, 30f, 60f };
            for (int ix = 0; ix < avenues.Length; ix++)
            {
                for (int iz = 0; iz < avenues.Length; iz++)
                {
                    waypoints.Add(new Vector2(avenues[ix], avenues[iz]));
                }
            }
            // Add extra intermediate waypoints along avenues
            float[] mids = { -45f, -15f, 15f, 45f };
            foreach (float a in avenues)
            {
                foreach (float m in mids)
                {
                    waypoints.Add(new Vector2(a, m));
                    waypoints.Add(new Vector2(m, a));
                }
            }

            // Visual Central Plaza pad at (0,0)
            GameObject plazaGO = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plazaGO.name = "CentralPlazaPad";
            plazaGO.transform.SetParent(groundRoot.transform);
            plazaGO.transform.position = new Vector3(0f, -0.01f, 0f);
            plazaGO.transform.localScale = new Vector3(22f, 0.04f, 22f);
            var concreteMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/SimplePoly City - Low Poly Assets/Materials/Road Concrete Tile.mat");
            if (concreteMat != null)
            {
                plazaGO.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
            }

            // Visual road stripes along avenues for authentic Crowd City street look
            const string stripeMatPath = "Assets/Materials/RoadStripeMat.mat";
            Material stripeMat = AssetDatabase.LoadAssetAtPath<Material>(stripeMatPath);
            if (stripeMat == null)
            {
                stripeMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                stripeMat.color = new Color(0.88f, 0.89f, 0.92f);
                AssetDatabase.CreateAsset(stripeMat, stripeMatPath);
            }

            foreach (float a in avenues)
            {
                for (float d = -72f; d <= 72f; d += 8f)
                {
                    CreateStripe(groundRoot.transform, new Vector3(a, 0.005f, d), new Vector3(0.45f, 0.01f, 3.6f), stripeMat);
                    CreateStripe(groundRoot.transform, new Vector3(d, 0.005f, a), new Vector3(3.6f, 0.01f, 0.45f), stripeMat);
                }
            }

            // 2. City Blocks (Buildings, Parks, Props, Vehicles)
            GameObject cityRoot = new GameObject("CityEnvironment");

            string[] blockBuildings =
            {
                "Buildings/Building_Bakery.prefab",
                "Buildings/Building_Pizza.prefab",
                "Buildings/Building_Coffee Shop.prefab",
                "Buildings/Building_Super Market.prefab",
                "Buildings/Building Sky_big_color01.prefab",
                "Buildings/Building Sky_small_color02.prefab",
                "Buildings/Building_Bar.prefab",
                "Buildings/Building_Restaurant.prefab",
                "Buildings/Building_Books Shop.prefab",
                "Buildings/Building_Music Store.prefab",
                "Buildings/Building_House_01_color01.prefab",
                "Buildings/Building_House_02_color02.prefab",
                "Buildings/Building_House_03_color03.prefab",
                "Buildings/Building_Residential_color01.prefab",
                "Buildings/Building_Auto Service.prefab",
                "Buildings/Building_Gift Shop.prefab",
                "Buildings/Building Sky_big_color03.prefab",
                "Buildings/Building_Fast Food.prefab",
                "Buildings/Building_Drug Store.prefab",
                "Buildings/Building_Clothing.prefab"
            };

            string[] naturePrefabs =
            {
                "Natures/Natures_Big Tree.prefab",
                "Natures/Natures_Fir Tree.prefab",
                "Natures/Natures_Cube Tree.prefab"
            };

            string[] vehiclePrefabs =
            {
                "Vehicles/Vehicle with Static Wheels/Vehicle_Taxi.prefab",
                "Vehicles/Vehicle with Static Wheels/Vehicle_Police Car.prefab",
                "Vehicles/Vehicle with Static Wheels/Vehicle_Bus_color01.prefab",
                "Vehicles/Vehicle with Static Wheels/Vehicle_Car_color01.prefab",
                "Vehicles/Vehicle with Static Wheels/Vehicle_Car_color02.prefab",
                "Vehicles/Vehicle with Static Wheels/Vehicle_SUV_color02.prefab"
            };

            // 4x4 grid block centers at +-15, +-45. Leave inner 4 blocks (+-15, +-15) partially open as parks/plaza corners,
            // and fill the 12 outer blocks (+-15,+-45), (+-45,+-15), (+-45,+-45) with buildings + sidewalks + trees + cars!
            float[] blockCoords = { -45f, -15f, 15f, 45f };
            int bIdx = 0;
            int vIdx = 0;

            for (int bx = 0; bx < blockCoords.Length; bx++)
            {
                for (int bz = 0; bz < blockCoords.Length; bz++)
                {
                    float cx = blockCoords[bx];
                    float cz = blockCoords[bz];
                    bool isInnerPlazaBlock = Mathf.Abs(cx) < 20f && Mathf.Abs(cz) < 20f;

                    // Sidewalk slab per block (slightly outside central plaza)
                    if (!isInnerPlazaBlock)
                    {
                        GameObject sidewalk = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        sidewalk.name = $"Sidewalk_{bx}_{bz}";
                        sidewalk.transform.SetParent(cityRoot.transform);
                        sidewalk.transform.position = new Vector3(cx, 0.04f, cz);
                        sidewalk.transform.localScale = new Vector3(17.5f, 0.08f, 17.5f);
                        if (concreteMat != null) sidewalk.GetComponent<MeshRenderer>().sharedMaterial = concreteMat;
                        Object.DestroyImmediate(sidewalk.GetComponent<BoxCollider>());

                        // Place 1-2 buildings inside this block
                        if ((bx == 0 && bz == 0) || (bx == 3 && bz == 3))
                        {
                            // Landmark large building or stadium
                            string landmark = (bx == 0 && bz == 0)
                                ? "Buildings/Building_Stadium.prefab"
                                : "Buildings/Building Sky_big_color02.prefab";
                            PlaceBuildingWithObstacle(landmark, cityRoot.transform, new Vector3(cx, 0f, cz), 0f, 0.85f, obstacles);
                        }
                        else
                        {
                            string b1 = blockBuildings[bIdx++ % blockBuildings.Length];
                            string b2 = blockBuildings[bIdx++ % blockBuildings.Length];
                            float yaw1 = ((bx + bz) % 4) * 90f;
                            float yaw2 = ((bx + bz + 2) % 4) * 90f;
                            PlaceBuildingWithObstacle(b1, cityRoot.transform, new Vector3(cx - 3.8f, 0f, cz), yaw1, 0.9f, obstacles);
                            PlaceBuildingWithObstacle(b2, cityRoot.transform, new Vector3(cx + 3.8f, 0f, cz), yaw2, 0.9f, obstacles);
                        }

                        // Trees & streetlights on block corners
                        PlacePropGrounded(naturePrefabs[(bx + bz) % naturePrefabs.Length], cityRoot.transform, new Vector3(cx - 7.5f, 0f, cz - 7.5f), 0f, 1.0f);
                        PlacePropGrounded(naturePrefabs[(bx + bz + 1) % naturePrefabs.Length], cityRoot.transform, new Vector3(cx + 7.5f, 0f, cz + 7.5f), 0f, 1.0f);
                        PlacePropGrounded("Props/Props_Street Light.prefab", cityRoot.transform, new Vector3(cx - 7.8f, 0f, cz + 7.8f), 45f, 1.0f);

                        // Parked vehicle along curb
                        if ((bx + bz) % 2 == 0)
                        {
                            PlaceBuildingWithObstacle(vehiclePrefabs[vIdx++ % vehiclePrefabs.Length], cityRoot.transform,
                                new Vector3(cx, 0f, cz - 9.8f), (bx % 2 == 0) ? 90f : -90f, 1.0f, obstacles);
                        }
                    }
                    else
                    {
                        // Inner plaza corners: small cafe/kiosk or bench+tree cluster so central plaza stays spacious
                        float signX = Mathf.Sign(cx);
                        float signZ = Mathf.Sign(cz);
                        Vector3 treePos = new Vector3(cx + signX * 3.5f, 0f, cz + signZ * 3.5f);
                        PlacePropGrounded(naturePrefabs[(bx + bz) % naturePrefabs.Length], cityRoot.transform, treePos, 0f, 1.15f);
                        PlacePropGrounded("Props/Props_Bench_1.prefab", cityRoot.transform,
                            new Vector3(cx - signX * 2f, 0f, cz - signZ * 2f), signX > 0 ? -135f : 45f, 1.0f);
                    }
                }
            }

            // Outer perimeter skyline frame (visual city horizon outside MapHalfSize = 78)
            for (float p = -72f; p <= 72f; p += 18f)
            {
                PlacePropGrounded(blockBuildings[bIdx++ % blockBuildings.Length], cityRoot.transform, new Vector3(p, 0f, 88f), 180f, 1.1f);
                PlacePropGrounded(blockBuildings[bIdx++ % blockBuildings.Length], cityRoot.transform, new Vector3(p, 0f, -88f), 0f, 1.1f);
                PlacePropGrounded(blockBuildings[bIdx++ % blockBuildings.Length], cityRoot.transform, new Vector3(88f, 0f, p), -90f, 1.1f);
                PlacePropGrounded(blockBuildings[bIdx++ % blockBuildings.Length], cityRoot.transform, new Vector3(-88f, 0f, p), 90f, 1.1f);
            }

            // 3. ECS Singleton Authoring
            GameObject configGO = new GameObject("CrowdGameConfig");
            var configAuth = configGO.AddComponent<CrowdGameConfigAuthoring>();
            configAuth.CitizenPrefab = citizenPrefab;
            configAuth.CitizenPrefabCP = AssetDatabase.LoadAssetAtPath<GameObject>(CrowdCityAssetSetup.PrefabCPPath);
            configAuth.CitizenPrefabSI = AssetDatabase.LoadAssetAtPath<GameObject>(CrowdCityAssetSetup.PrefabSIPath);
            configAuth.CitizenPrefabBurberry = AssetDatabase.LoadAssetAtPath<GameObject>(CrowdCityAssetSetup.PrefabBurberryPath);
            configAuth.InitialNeutralCount = 1080;
            configAuth.InitialTeamSize = 15;
            configAuth.AITeamCount = 7;
            configAuth.MapHalfSize = 76f;
            configAuth.MatchDuration = 180f;
            configAuth.NeutralCaptureRadius = 2.6f;
            configAuth.EnemyCaptureRadius = 2.0f;
            configAuth.SeparationRadius = 0.92f;
            configAuth.FormationSpacing = 0.56f;
            configAuth.BaseMoveSpeed = 9.0f;
            configAuth.NeutralWalkSpeed = 2.1f;
            configAuth.ObstacleRects = obstacles;
            configAuth.Waypoints = waypoints;

            EditorSceneManager.SaveScene(subScene, SubScenePath);
            Debug.Log($"[CrowdCitySceneBuilder] SubScene saved with {obstacles.Count} obstacle AABBs and {waypoints.Count} waypoints.");
        }

        private static void CreateStripe(Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject s = GameObject.CreatePrimitive(PrimitiveType.Cube);
            s.name = "RoadStripe";
            s.transform.SetParent(parent);
            s.transform.position = pos;
            s.transform.localScale = scale;
            s.GetComponent<MeshRenderer>().sharedMaterial = mat;
            Object.DestroyImmediate(s.GetComponent<BoxCollider>());
        }

        private static void PlaceBuildingWithObstacle(string relPath, Transform parent, Vector3 pos, float yaw, float scale, List<Rect> obstacles)
        {
            GameObject go = PlacePropGrounded(relPath, parent, pos, yaw, scale);
            if (go == null) return;

            Bounds b = CalculateWorldBounds(go);
            if (b.size.x > 0.1f && b.size.z > 0.1f)
            {
                // Shrink slightly (0.35m) so characters brush cleanly along walls
                float pad = 0.25f;
                float minX = b.min.x + pad;
                float minZ = b.min.z + pad;
                float width = Mathf.Max(0.8f, b.size.x - pad * 2f);
                float depth = Mathf.Max(0.8f, b.size.z - pad * 2f);
                obstacles.Add(new Rect(minX, minZ, width, depth));

                var col = go.GetComponent<BoxCollider>();
                if (col == null) col = go.AddComponent<BoxCollider>();
                col.center = go.transform.InverseTransformPoint(b.center);
                col.size = new Vector3(
                    b.size.x / Mathf.Max(0.01f, go.transform.lossyScale.x),
                    b.size.y / Mathf.Max(0.01f, go.transform.lossyScale.y),
                    b.size.z / Mathf.Max(0.01f, go.transform.lossyScale.z));
            }
        }

        private static GameObject PlacePropGrounded(string relPath, Transform parent, Vector3 pos, float yaw, float scale)
        {
            string fullPath = $"{CityRoot}/{relPath}";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fullPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[CrowdCitySceneBuilder] Prefab not found: {fullPath}");
                return null;
            }

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.SetParent(parent);
            inst.transform.position = pos;
            inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            inst.transform.localScale = Vector3.one * scale;

            Bounds b = CalculateWorldBounds(inst);
            if (b.size.sqrMagnitude > 0.001f)
            {
                inst.transform.position += new Vector3(0f, -b.min.y, 0f);
            }
            return inst;
        }

        private static Bounds CalculateWorldBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return new Bounds(go.transform.position, Vector3.zero);
            }
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                b.Encapsulate(renderers[i].bounds);
            }
            return b;
        }

        private static void BuildMainScene()
        {
            Scene mainScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Sky & Fog
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.76f, 0.87f, 0.98f);
            RenderSettings.fogStartDistance = 65f;
            RenderSettings.fogEndDistance = 165f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.66f, 0.72f);

            // Main Camera
            GameObject camGO = new GameObject("Main Camera");
            camGO.tag = "MainCamera";
            Camera cam = camGO.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.68f, 0.84f, 0.98f);
            cam.fieldOfView = 48f;
            cam.farClipPlane = 240f;
            camGO.AddComponent<AudioListener>();
            camGO.AddComponent<UniversalAdditionalCameraData>();
            camGO.transform.position = new Vector3(0f, 22f, -16f);
            camGO.transform.rotation = Quaternion.Euler(54f, 0f, 0f);
            camGO.AddComponent<CrowdCameraController>();

            // Directional Light
            GameObject lightGO = new GameObject("Directional Light");
            Light light = lightGO.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.96f, 0.88f);
            light.intensity = 1.35f;
            light.shadows = LightShadows.Soft;
            lightGO.AddComponent<UniversalAdditionalLightData>();
            lightGO.transform.rotation = Quaternion.Euler(52f, -32f, 0f);

            // SubScene
            GameObject subSceneGO = new GameObject("CrowdCitySubScene");
            SubScene subSceneComp = subSceneGO.AddComponent<SubScene>();
            subSceneComp.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(SubScenePath);
            subSceneComp.AutoLoadScene = true;

            // Game Manager (Input + Audio)
            GameObject managerGO = new GameObject("CrowdGameManager");
            var inputBridge = managerGO.AddComponent<CrowdInputBridge>();
            inputBridge.MainCamera = cam;

            var audioBridge = managerGO.AddComponent<CrowdAudioBridge>();
            audioBridge.RecruitClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_recruit.wav");
            audioBridge.StealClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_steal.wav");
            audioBridge.EliminatedClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_eliminated.wav");
            audioBridge.CountdownClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_countdown.wav");
            audioBridge.VictoryClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_victory.wav");
            audioBridge.DefeatClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_defeat.wav");
            audioBridge.AmbienceClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_ambience.wav");
            audioBridge.FightClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/sfx_fight.wav");
            managerGO.AddComponent<CrowdFightFxBridge>();

            // EventSystem (InputSystemUIInputModule)
            GameObject esGO = new GameObject("EventSystem");
            esGO.AddComponent<EventSystem>();
            esGO.AddComponent<InputSystemUIInputModule>();

            // UI Canvas
            BuildGameCanvas(cam);

            EditorSceneManager.SaveScene(mainScene, MainScenePath);
        }

        private static void BuildGameCanvas(Camera cam)
        {
            Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null)
            {
                uiFont = Font.CreateDynamicFontFromOSFont("Arial", 20);
            }

            GameObject canvasGO = new GameObject("CrowdCanvas");
            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGO.AddComponent<GraphicRaycaster>();

            var hud = canvasGO.AddComponent<CrowdHudController>();
            hud.MainCamera = cam;

            // 1. HUD Panel (always visible during Play)
            GameObject hudPanel = CreatePanel("HudPanel", canvasGO.transform, new Color(0, 0, 0, 0));
            hud.HudPanel = hudPanel;

            // Floating Crowd Badges & Off-Screen Arrows (8 Active Teams: 1..8)
            for (int i = 0; i < 8; i++)
            {
                GameObject badgeGO = new GameObject($"CrowdBadge_{i + 1}");
                badgeGO.transform.SetParent(hudPanel.transform, false);
                RectTransform bRect = badgeGO.AddComponent<RectTransform>();
                bRect.sizeDelta = new Vector2(68, 34);
                Image bg = badgeGO.AddComponent<Image>();
                bg.color = new Color(0.14f, 0.56f, 1f, 0.9f);
                bg.raycastTarget = false;

                Text txt = CreateText("Count", badgeGO.transform, "15", 20, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, uiFont);
                StretchFull(txt.rectTransform);

                // Offscreen directional arrow indicator
                GameObject arrowGO = new GameObject("Arrow");
                arrowGO.transform.SetParent(badgeGO.transform, false);
                RectTransform aRect = arrowGO.AddComponent<RectTransform>();
                aRect.sizeDelta = new Vector2(18, 18);
                aRect.anchoredPosition = new Vector2(0, 26);
                Image aImg = arrowGO.AddComponent<Image>();
                aImg.color = Color.white;
                aImg.raycastTarget = false;

                hud.CrowdBadges.Add(new CrowdHudController.FloatingBadge
                {
                    Rect = bRect,
                    Background = bg,
                    CountText = txt,
                    ArrowRect = aRect,
                    ArrowImage = aImg
                });
            }

            // Top-Left Stats Pill (Entities & FPS)
            GameObject statsPill = CreateRoundedBox("StatsPill", canvasGO.transform, new Color(0.08f, 0.10f, 0.14f, 0.72f));
            RectTransform statsRect = statsPill.GetComponent<RectTransform>();
            statsRect.anchorMin = new Vector2(0, 1);
            statsRect.anchorMax = new Vector2(0, 1);
            statsRect.pivot = new Vector2(0, 1);
            statsRect.anchoredPosition = new Vector2(24, -22);
            statsRect.sizeDelta = new Vector2(310, 44);
            hud.StatsText = CreateText("StatsText", statsPill.transform, "Entities: 1200  |  FPS: 60", 19, FontStyle.Bold, new Color(0.85f, 0.93f, 1f), TextAnchor.MiddleCenter, uiFont);
            StretchFull(hud.StatsText.rectTransform);

            // Top-Center Timer + Player Score
            GameObject topCenter = CreateRoundedBox("TimerPill", hudPanel.transform, new Color(0.08f, 0.10f, 0.14f, 0.78f));
            RectTransform tcRect = topCenter.GetComponent<RectTransform>();
            tcRect.anchorMin = new Vector2(0.5f, 1f);
            tcRect.anchorMax = new Vector2(0.5f, 1f);
            tcRect.pivot = new Vector2(0.5f, 1f);
            tcRect.anchoredPosition = new Vector2(0, -20);
            tcRect.sizeDelta = new Vector2(360, 76);

            hud.TimerText = CreateText("TimerText", topCenter.transform, "03:00", 34, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft, uiFont);
            hud.TimerText.rectTransform.anchorMin = new Vector2(0, 0);
            hud.TimerText.rectTransform.anchorMax = new Vector2(0.55f, 1);
            hud.TimerText.rectTransform.offsetMin = new Vector2(24, 0);
            hud.TimerText.rectTransform.offsetMax = Vector2.zero;

            hud.PlayerCountText = CreateText("PlayerCountText", topCenter.transform, "15", 38, FontStyle.Bold, new Color(0.28f, 0.72f, 1f), TextAnchor.MiddleRight, uiFont);
            hud.PlayerCountText.rectTransform.anchorMin = new Vector2(0.55f, 0);
            hud.PlayerCountText.rectTransform.anchorMax = new Vector2(1, 1);
            hud.PlayerCountText.rectTransform.offsetMin = Vector2.zero;
            hud.PlayerCountText.rectTransform.offsetMax = new Vector2(-24, 0);

            // Top-Right Leaderboard (7 rows)
            GameObject lbPanel = CreateRoundedBox("Leaderboard", hudPanel.transform, new Color(0.06f, 0.08f, 0.12f, 0.65f));
            RectTransform lbRect = lbPanel.GetComponent<RectTransform>();
            lbRect.anchorMin = new Vector2(1, 1);
            lbRect.anchorMax = new Vector2(1, 1);
            lbRect.pivot = new Vector2(1, 1);
            lbRect.anchoredPosition = new Vector2(-24, -22);
            lbRect.sizeDelta = new Vector2(280, 290);

            for (int i = 0; i < 7; i++)
            {
                GameObject rowGO = CreateRoundedBox($"Row_{i}", lbPanel.transform, new Color(0.08f, 0.10f, 0.14f, 0.6f));
                RectTransform rRect = rowGO.GetComponent<RectTransform>();
                rRect.anchorMin = new Vector2(0, 1);
                rRect.anchorMax = new Vector2(1, 1);
                rRect.pivot = new Vector2(0.5f, 1);
                rRect.anchoredPosition = new Vector2(0, -10 - i * 38);
                rRect.sizeDelta = new Vector2(-16, 34);

                GameObject swGO = new GameObject("Swatch");
                swGO.transform.SetParent(rowGO.transform, false);
                RectTransform swRect = swGO.AddComponent<RectTransform>();
                swRect.anchorMin = new Vector2(0, 0.5f);
                swRect.anchorMax = new Vector2(0, 0.5f);
                swRect.anchoredPosition = new Vector2(16, 0);
                swRect.sizeDelta = new Vector2(18, 18);
                Image swImg = swGO.AddComponent<Image>();
                swImg.raycastTarget = false;

                Text nameTxt = CreateText("Name", rowGO.transform, $"1. Игрок", 18, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft, uiFont);
                nameTxt.rectTransform.anchorMin = new Vector2(0, 0);
                nameTxt.rectTransform.anchorMax = new Vector2(0.75f, 1);
                nameTxt.rectTransform.offsetMin = new Vector2(34, 0);
                nameTxt.rectTransform.offsetMax = Vector2.zero;

                Text cntTxt = CreateText("Count", rowGO.transform, "15", 19, FontStyle.Bold, Color.white, TextAnchor.MiddleRight, uiFont);
                cntTxt.rectTransform.anchorMin = new Vector2(0.75f, 0);
                cntTxt.rectTransform.anchorMax = new Vector2(1, 1);
                cntTxt.rectTransform.offsetMin = Vector2.zero;
                cntTxt.rectTransform.offsetMax = new Vector2(-12, 0);

                hud.LeaderboardRows.Add(new CrowdHudController.LeaderboardRow
                {
                    Root = rowGO,
                    Background = rowGO.GetComponent<Image>(),
                    Swatch = swImg,
                    NameText = nameTxt,
                    CountText = cntTxt
                });
            }

            // 2. Start Panel with Club Selector
            GameObject startPanel = CreatePanel("StartPanel", canvasGO.transform, new Color(0.05f, 0.08f, 0.14f, 0.78f));
            hud.StartPanel = startPanel;

            GameObject startCard = CreateRoundedBox("StartCard", startPanel.transform, new Color(0.11f, 0.14f, 0.21f, 0.96f));
            startCard.GetComponent<RectTransform>().sizeDelta = new Vector2(820, 580);

            Text title = CreateText("Title", startCard.transform, "ОКОЛОФУТБОЛА", 54, FontStyle.Bold, new Color(0.28f, 0.72f, 1f), TextAnchor.MiddleCenter, uiFont);
            title.rectTransform.anchoredPosition = new Vector2(0, 222);
            title.rectTransform.sizeDelta = new Vector2(680, 80);

            Text desc = CreateText("Desc", startCard.transform,
                "Собирай прохожих и побеждай вражеские фирмы в стычках!\nУправление: WASD / Стрелки или зажатая ЛКМ",
                22, FontStyle.Normal, new Color(0.88f, 0.91f, 0.96f), TextAnchor.MiddleCenter, uiFont);
            desc.rectTransform.anchoredPosition = new Vector2(0, 152);
            desc.rectTransform.sizeDelta = new Vector2(720, 68);

            Text clubPrompt = CreateText("ClubPrompt", startCard.transform, "ВЫБЕРИ СВОЙ КЛУБ:", 20, FontStyle.Bold, new Color(0.76f, 0.84f, 0.95f), TextAnchor.MiddleCenter, uiFont);
            clubPrompt.rectTransform.anchoredPosition = new Vector2(0, 96);
            clubPrompt.rectTransform.sizeDelta = new Vector2(460, 32);

            for (int i = 0; i < 8; i++)
            {
                byte clubId = (byte)(i + 1);
                int col = i % 4;
                int row = i / 4;
                float x = -285f + col * 190f;
                float y = 36f - row * 72f;

                Button cBtn = CreateButton($"ClubBtn_{clubId}", startCard.transform, string.Empty, new Color(0.15f, 0.19f, 0.27f, 0.92f), uiFont);
                RectTransform cRect = cBtn.GetComponent<RectTransform>();
                cRect.anchoredPosition = new Vector2(x, y);
                cRect.sizeDelta = new Vector2(176f, 58f);

                // Replace auto label text or reuse it
                Text existingLbl = cBtn.GetComponentInChildren<Text>();
                if (existingLbl != null)
                {
                    existingLbl.text = CrowdHudController.ClubNames[clubId];
                    existingLbl.fontSize = 19;
                    existingLbl.fontStyle = FontStyle.Normal;
                    existingLbl.rectTransform.offsetMin = new Vector2(16f, 0f);
                    existingLbl.rectTransform.offsetMax = new Vector2(-6f, 0f);
                }

                GameObject swGO = CreateRoundedBox("Swatch", cBtn.transform, CrowdHudController.ClubColors[clubId]);
                RectTransform swRt = swGO.GetComponent<RectTransform>();
                swRt.anchorMin = new Vector2(0f, 0f);
                swRt.anchorMax = new Vector2(0f, 1f);
                swRt.pivot = new Vector2(0f, 0.5f);
                swRt.anchoredPosition = Vector2.zero;
                swRt.sizeDelta = new Vector2(12f, 0f);

                hud.ClubButtons.Add(new CrowdHudController.ClubOptionButton
                {
                    ClubId = clubId,
                    Button = cBtn,
                    Background = cBtn.GetComponent<Image>(),
                    Swatch = swGO.GetComponent<Image>(),
                    Label = existingLbl
                });
            }

            hud.SelectedClubHintText = CreateText("SelectedClubHint", startCard.transform, "Выбранный клуб: Динамо", 21, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, uiFont);
            hud.SelectedClubHintText.rectTransform.anchoredPosition = new Vector2(0, -118);
            hud.SelectedClubHintText.rectTransform.sizeDelta = new Vector2(600, 36);

            Button playBtn = CreateButton("PlayButton", startCard.transform, "ИГРАТЬ", CrowdHudController.ClubColors[1], uiFont);
            RectTransform playRect = playBtn.GetComponent<RectTransform>();
            playRect.anchoredPosition = new Vector2(0, -198);
            playRect.sizeDelta = new Vector2(300, 70);
            hud.PlayButton = playBtn;
            hud.PlayButtonBackground = playBtn.GetComponent<Image>();

            // 3. End Panel
            GameObject endPanel = CreatePanel("EndPanel", canvasGO.transform, new Color(0.05f, 0.08f, 0.14f, 0.82f));
            hud.EndPanel = endPanel;
            endPanel.SetActive(false);

            GameObject endCard = CreateRoundedBox("EndCard", endPanel.transform, new Color(0.11f, 0.14f, 0.21f, 0.96f));
            endCard.GetComponent<RectTransform>().sizeDelta = new Vector2(640, 500);

            hud.EndTitleText = CreateText("EndTitle", endCard.transform, "ПОБЕДА!", 58, FontStyle.Bold, new Color(0.25f, 0.92f, 0.48f), TextAnchor.MiddleCenter, uiFont);
            hud.EndTitleText.rectTransform.anchoredPosition = new Vector2(0, 160);
            hud.EndTitleText.rectTransform.sizeDelta = new Vector2(560, 80);

            hud.EndRankText = CreateText("EndRank", endCard.transform, "Динамо — Место #1 из 8", 27, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, uiFont);
            hud.EndRankText.rectTransform.anchoredPosition = new Vector2(0, 75);
            hud.EndRankText.rectTransform.sizeDelta = new Vector2(580, 46);

            hud.EndScoreText = CreateText("EndScore", endCard.transform, "Итоговая фирма: 150", 24, FontStyle.Normal, new Color(0.86f, 0.90f, 0.96f), TextAnchor.MiddleCenter, uiFont);
            hud.EndScoreText.rectTransform.anchoredPosition = new Vector2(0, 22);
            hud.EndScoreText.rectTransform.sizeDelta = new Vector2(560, 44);

            hud.EndAbsorbedText = CreateText("EndAbsorbed", endCard.transform, "Переманено в стычках: 135", 24, FontStyle.Normal, new Color(0.86f, 0.90f, 0.96f), TextAnchor.MiddleCenter, uiFont);
            hud.EndAbsorbedText.rectTransform.anchoredPosition = new Vector2(0, -24);
            hud.EndAbsorbedText.rectTransform.sizeDelta = new Vector2(560, 44);

            Button restartBtn = CreateButton("RestartButton", endCard.transform, "ИГРАТЬ СНОВА", new Color(0.16f, 0.72f, 0.42f), uiFont);
            RectTransform restRect = restartBtn.GetComponent<RectTransform>();
            restRect.anchoredPosition = new Vector2(0, -112);
            restRect.sizeDelta = new Vector2(320, 66);
            hud.RestartButton = restartBtn;

            Button changeClubBtn = CreateButton("ChangeClubButton", endCard.transform, "ВЫБРАТЬ КЛУБ", new Color(0.24f, 0.30f, 0.42f), uiFont);
            RectTransform chRect = changeClubBtn.GetComponent<RectTransform>();
            chRect.anchoredPosition = new Vector2(0, -190);
            chRect.sizeDelta = new Vector2(320, 54);
            Text chLbl = changeClubBtn.GetComponentInChildren<Text>();
            if (chLbl != null) chLbl.fontSize = 23;
            hud.ChangeClubButton = changeClubBtn;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            StretchFull(rt);
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = color.a > 0.05f;
            return go;
        }

        private static GameObject CreateRoundedBox(string name, Transform parent, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return go;
        }

        private static Text CreateText(string name, Transform parent, string text, int size, FontStyle style, Color color, TextAnchor align, Font font)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            Text t = go.AddComponent<Text>();
            t.text = text;
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private static Button CreateButton(string name, Transform parent, string label, Color bgColor, Font font)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            Image img = go.AddComponent<Image>();
            img.color = bgColor;
            Button btn = go.AddComponent<Button>();

            Text txt = CreateText("Label", go.transform, label, 30, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter, font);
            StretchFull(txt.rectTransform);
            return btn;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void ConfigureBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(MainScenePath, true)
            };
            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (existing.path != MainScenePath)
                {
                    scenes.Add(existing);
                }
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
