using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CrowdCity
{
    [BurstCompile, UpdateAfter(typeof(CitizenStateMachineSystem))]
    public partial struct CitizenFightStateSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<CrowdConfig>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            byte phase = SystemAPI.GetComponent<MatchState>(singleton).Phase;
            if (phase != CrowdConstants.MatchPlaying) return;

            var config = SystemAPI.GetSingleton<CrowdConfig>();
            var job = new CitizenFightStateJob
            {
                Obstacles = config.ObstaclesBlob,
                MapHalfSize = config.MapHalfSize,
                DeltaTime = math.min(SystemAPI.Time.DeltaTime, 0.05f)
            };
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile, WithAll(typeof(CitizenFightState))]
    public partial struct CitizenFightStateJob : IJobEntity
    {
        [ReadOnly] public BlobAssetReference<CityObstaclesBlob> Obstacles;
        public float MapHalfSize;
        public float DeltaTime;

        public void Execute(Entity entity, ref CitizenData citizen, ref CitizenMotion motion)
        {
            ref var obstacles = ref Obstacles.Value;
            float2 pos = motion.Position;
            float2 toClash = citizen.FightFocusPos - pos;
            float dist = math.length(toClash);
            float2 dir = dist > 0.01f ? toClash / dist : new float2(0f, 1f);
            float2 perp = new float2(-dir.y, dir.x);

            float pulse = math.sin(citizen.FightTimer * 36f + entity.Index * 1.7f);
            float targetStandoff = 0.50f + pulse * 0.16f;
            float2 targetPos = citizen.FightFocusPos - dir * targetStandoff + perp * (math.cos(citizen.FightTimer * 28f + entity.Index) * 0.22f);
            float2 desiredVel = (targetPos - pos) * 8.0f + motion.Separation * 0.4f;

            float maxBrawlSpeed = citizen.BaseSpeed * 0.85f;
            float dvSq = math.lengthsq(desiredVel);
            if (dvSq > maxBrawlSpeed * maxBrawlSpeed)
            {
                desiredVel *= maxBrawlSpeed / math.sqrt(dvSq);
            }

            citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 16f));
            pos += citizen.Velocity * DeltaTime + motion.Depenetration * 0.6f;
            ObstacleMath.ResolveObstacles(ref pos, 0.40f, MapHalfSize, ref obstacles);

            motion.FaceDir = dir;
            motion.Clip = CrowdConstants.ClipFight;
            motion.AnimSpeed = 1.25f;
            motion.Position = pos;
        }
    }
}
