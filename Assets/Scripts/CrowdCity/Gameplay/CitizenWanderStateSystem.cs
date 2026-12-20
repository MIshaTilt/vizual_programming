using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CrowdCity
{
    [BurstCompile, UpdateAfter(typeof(CitizenStateMachineSystem))]
    public partial struct CitizenWanderStateSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<CrowdConfig>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            byte phase = SystemAPI.GetComponent<MatchState>(singleton).Phase;
            if (phase != CrowdConstants.MatchPlaying && phase != CrowdConstants.MatchMenu) return;

            var config = SystemAPI.GetSingleton<CrowdConfig>();
            var job = new CitizenWanderStateJob
            {
                Obstacles = config.ObstaclesBlob,
                MapHalfSize = config.MapHalfSize,
                Preview = phase == CrowdConstants.MatchMenu,
                WalkSpeed = config.NeutralWalkSpeed * (phase == CrowdConstants.MatchMenu ? 0.65f : 1f),
                DeltaTime = math.min(SystemAPI.Time.DeltaTime, 0.05f)
            };
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile, WithAll(typeof(CitizenWanderState))]
    public partial struct CitizenWanderStateJob : IJobEntity
    {
        [ReadOnly] public BlobAssetReference<CityObstaclesBlob> Obstacles;
        public float MapHalfSize;
        public float DeltaTime;
        public bool Preview;
        public float WalkSpeed;

        public void Execute(Entity entity, ref CitizenData citizen, ref CitizenMotion motion)
        {
            ref var obstacles = ref Obstacles.Value;
            float2 pos = motion.Position;
            if (!Preview)
            {
                citizen.WanderTimer -= DeltaTime;
                if (citizen.WanderTimer <= 0f)
                {
                    citizen.WanderTimer = 2.0f + ((entity.Index % 17) * 0.15f);
                    float turnAngle = ((entity.Index * 0.754f + citizen.AnimPhaseOffset * 3.1f) % 2.4f) - 1.2f;
                    float s = math.sin(turnAngle);
                    float c = math.cos(turnAngle);
                    float2 d = citizen.WanderDir;
                    citizen.WanderDir = math.normalizesafe(new float2(d.x * c - d.y * s, d.x * s + d.y * c), new float2(0f, 1f));
                }
            }

            float2 desiredVel = citizen.WanderDir * WalkSpeed + motion.Separation * (Preview ? 0.45f : 0.55f);
            citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 10f));
            float2 prePos = pos;
            pos += citizen.Velocity * DeltaTime + motion.Depenetration * 0.5f;
            float2 beforeResolve = pos;
            ObstacleMath.ResolveObstacles(ref pos, 0.38f, MapHalfSize, ref obstacles);
            if (math.distancesq(pos, beforeResolve) > 0.0004f)
                citizen.WanderDir = math.normalizesafe(pos - prePos, -citizen.WanderDir);

            motion.FaceDir = citizen.Velocity;
            motion.Clip = CrowdConstants.ClipWalk;
            motion.Position = pos;
        }
    }
}
