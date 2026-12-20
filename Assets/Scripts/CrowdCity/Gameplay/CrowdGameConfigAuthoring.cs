using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CrowdCity
{
    [DisallowMultipleComponent]
    public class CrowdGameConfigAuthoring : MonoBehaviour
    {
        [Header("Citizen Prefab")]
        public GameObject CitizenPrefab;
        public GameObject CitizenPrefabCP;
        public GameObject CitizenPrefabSI;
        public GameObject CitizenPrefabBurberry;

        [Header("Population & Teams")]
        public int InitialNeutralCount = 1080;
        public int InitialTeamSize = 15;
        public int AITeamCount = 7;

        [Header("Arena & Match Rules")]
        public float MapHalfSize = 78f;
        public float MatchDuration = 180f;
        public float NeutralCaptureRadius = 2.6f;
        public float EnemyCaptureRadius = 2.0f;
        public float SeparationRadius = 0.95f;
        [Range(0.35f, 0.85f)] public float FormationSpacing = 0.56f;
        public float BaseMoveSpeed = 9.0f;
        public float NeutralWalkSpeed = 2.1f;

        [Header("Baked City Navigation Data")]
        public List<Rect> ObstacleRects = new List<Rect>();
        public List<Vector2> Waypoints = new List<Vector2>();

        public class CrowdGameConfigBaker : Baker<CrowdGameConfigAuthoring>
        {
            public override void Bake(CrowdGameConfigAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.None);
                Entity prefabEntity = authoring.CitizenPrefab != null
                    ? GetEntity(authoring.CitizenPrefab, TransformUsageFlags.Dynamic)
                    : Entity.Null;
                Entity prefabCP = authoring.CitizenPrefabCP != null
                    ? GetEntity(authoring.CitizenPrefabCP, TransformUsageFlags.Dynamic)
                    : prefabEntity;
                Entity prefabSI = authoring.CitizenPrefabSI != null
                    ? GetEntity(authoring.CitizenPrefabSI, TransformUsageFlags.Dynamic)
                    : prefabEntity;
                Entity prefabBurberry = authoring.CitizenPrefabBurberry != null
                    ? GetEntity(authoring.CitizenPrefabBurberry, TransformUsageFlags.Dynamic)
                    : prefabEntity;

                var obsBuilder = new BlobBuilder(Allocator.Temp);
                ref var obsRoot = ref obsBuilder.ConstructRoot<CityObstaclesBlob>();
                int obsCount = authoring.ObstacleRects != null ? authoring.ObstacleRects.Count : 0;
                var obsArr = obsBuilder.Allocate(ref obsRoot.Rects, obsCount);
                for (int i = 0; i < obsCount; i++)
                {
                    Rect r = authoring.ObstacleRects[i];
                    obsArr[i] = new ObstacleRect
                    {
                        Min = new float2(r.xMin, r.yMin),
                        Max = new float2(r.xMax, r.yMax)
                    };
                }
                var obsBlobRef = obsBuilder.CreateBlobAssetReference<CityObstaclesBlob>(Allocator.Persistent);
                obsBuilder.Dispose();
                AddBlobAsset(ref obsBlobRef, out _);

                var wpBuilder = new BlobBuilder(Allocator.Temp);
                ref var wpRoot = ref wpBuilder.ConstructRoot<CityWaypointsBlob>();
                int wpCount = authoring.Waypoints != null ? authoring.Waypoints.Count : 0;
                if (wpCount == 0)
                {
                    var wpArr = wpBuilder.Allocate(ref wpRoot.Points, 1);
                    wpArr[0] = float2.zero;
                }
                else
                {
                    var wpArr = wpBuilder.Allocate(ref wpRoot.Points, wpCount);
                    for (int i = 0; i < wpCount; i++)
                    {
                        Vector2 p = authoring.Waypoints[i];
                        wpArr[i] = new float2(p.x, p.y);
                    }
                }
                var wpBlobRef = wpBuilder.CreateBlobAssetReference<CityWaypointsBlob>(Allocator.Persistent);
                wpBuilder.Dispose();
                AddBlobAsset(ref wpBlobRef, out _);

                AddComponent(entity, new CrowdConfig
                {
                    CitizenPrefab = prefabEntity,
                    CitizenPrefabCP = prefabCP,
                    CitizenPrefabSI = prefabSI,
                    CitizenPrefabBurberry = prefabBurberry,
                    InitialNeutralCount = math.max(100, authoring.InitialNeutralCount),
                    InitialTeamSize = math.max(5, authoring.InitialTeamSize),
                    AITeamCount = math.clamp(authoring.AITeamCount, 1, CrowdConstants.MaxTeams - 2),
                    MapHalfSize = authoring.MapHalfSize,
                    MatchDuration = authoring.MatchDuration,
                    NeutralCaptureRadius = authoring.NeutralCaptureRadius,
                    EnemyCaptureRadius = authoring.EnemyCaptureRadius,
                    SeparationRadius = authoring.SeparationRadius,
                    FormationSpacing = math.clamp(authoring.FormationSpacing, 0.35f, 0.85f),
                    BaseMoveSpeed = authoring.BaseMoveSpeed,
                    NeutralWalkSpeed = authoring.NeutralWalkSpeed,
                    ObstaclesBlob = obsBlobRef,
                    WaypointsBlob = wpBlobRef
                });

                AddComponent(entity, new MatchState
                {
                    Phase = CrowdConstants.MatchMenu,
                    TimeRemaining = authoring.MatchDuration,
                    TotalAbsorbedByPlayer = 0,
                    TotalActiveCitizens = 0,
                    WinnerTeamId = 0,
                    SelectedPlayerClubId = CrowdConstants.TeamPlayer,
                    StartRequested = 0,
                    RestartRequested = 0,
                    ClubApplyRequested = 0,
                    ReturnToMenuRequested = 0,
                    InitialSpawnDone = 0,
                    LastCountdownSecond = 11
                });

                AddComponent(entity, new PlayerInputData
                {
                    MoveInput = float2.zero
                });

                AddComponent(entity, new RandomStateData
                {
                    Rng = new Unity.Mathematics.Random(133742u)
                });

                AddBuffer<TeamStateElement>(entity);
                AddBuffer<CityFlowDirection>(entity);
                AddBuffer<SoundEventElement>(entity);
                AddBuffer<FightFxEvent>(entity);
                AddComponent(entity, new SpatialGridHolder());
                AddComponent(entity, new ConvertBufferHolder());
            }
        }
    }
}
