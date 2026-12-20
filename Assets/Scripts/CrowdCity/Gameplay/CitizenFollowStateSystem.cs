using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CrowdCity
{
    [BurstCompile, UpdateAfter(typeof(CitizenStateMachineSystem))]
    public partial struct CitizenFollowStateSystem : ISystem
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
            var job = new CitizenFollowStateJob
            {
                Obstacles = config.ObstaclesBlob,
                MapHalfSize = config.MapHalfSize,
                Teams = SystemAPI.GetBuffer<TeamStateElement>(singleton).AsNativeArray(),
                Fields = SystemAPI.GetBuffer<CityFlowDirection>(singleton).Reinterpret<float2>().AsNativeArray(),
                Grid = new CityGrid(config.MapHalfSize),
                Spacing = config.FormationSpacing,
                DeltaTime = math.min(SystemAPI.Time.DeltaTime, 0.05f)
            };
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile, WithAll(typeof(CitizenFollowState))]
    public partial struct CitizenFollowStateJob : IJobEntity
    {
        [ReadOnly] public BlobAssetReference<CityObstaclesBlob> Obstacles;
        public float MapHalfSize;
        public float DeltaTime;
        [ReadOnly] public NativeArray<TeamStateElement> Teams;
        [ReadOnly] public NativeArray<float2> Fields;
        public CityGrid Grid;
        public float Spacing;

        public void Execute(Entity entity, ref CitizenData citizen, ref CitizenMotion motion)
        {
            ref var obstacles = ref Obstacles.Value;
            float2 pos = motion.Position;
            byte teamId = citizen.TeamId;
            float2 leaderPos = Teams[teamId].LeaderPos;
            float2 leaderVel = Teams[teamId].LeaderVelocity;

            float2 slotTarget = leaderPos + CrowdFormationMath.GetFormationOffset(citizen.FormationSlot, entity.Index, Spacing);
            ObstacleMath.ResolveObstacles(ref slotTarget, 0.45f, MapHalfSize, ref obstacles);

            // Do not pull a formation slot through a building. Regroup first, then spread out.
            if (CityGrid.Blocked(leaderPos, slotTarget, 0.39f, ref obstacles))
                slotTarget = leaderPos;

            float2 toSlot = slotTarget - pos;
            float distToSlot = math.length(toSlot);
            float2 desiredVel = leaderVel + toSlot * 4.2f + motion.Separation;

            if (CityGrid.Blocked(pos, slotTarget, 0.39f, ref obstacles))
            {
                float2 dir = Grid.Sample(Fields, teamId, pos);
                if (math.lengthsq(dir) < 0.01f)
                    dir = math.normalizesafe(leaderPos - pos);
                desiredVel = dir * (citizen.BaseSpeed * 1.48f) + motion.Separation;
            }
            else if (math.lengthsq(leaderVel) < 0.04f && distToSlot < 0.14f && math.lengthsq(motion.Separation) < 0.09f)
            {
                desiredVel = float2.zero;
            }

            float maxSpeed = citizen.BaseSpeed * 1.48f;
            float dvSq = math.lengthsq(desiredVel);
            if (dvSq > maxSpeed * maxSpeed)
            {
                desiredVel *= maxSpeed / math.sqrt(dvSq);
            }

            citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 11f));

            pos += citizen.Velocity * DeltaTime + motion.Depenetration;
            ObstacleMath.ResolveObstacles(ref pos, 0.40f, MapHalfSize, ref obstacles);

            motion.FaceDir = (math.lengthsq(leaderVel) > 1.0f && distToSlot < 3.5f)
                ? (citizen.Velocity * 0.65f + leaderVel * 0.35f)
                : citizen.Velocity;

            float spd = math.length(citizen.Velocity);
            bool isMoving = spd > 0.65f || (math.lengthsq(Teams[teamId].MoveDir) > 0.01f && distToSlot > 0.25f);
            if (isMoving)
            {
                motion.Clip = CrowdConstants.ClipRun;
                motion.AnimSpeed = math.clamp(math.max(spd, math.length(leaderVel)) / 7.5f, 0.85f, 1.35f);
            }
            else
            {
                motion.Clip = CrowdConstants.ClipIdle;
                motion.AnimSpeed = 1.0f;
            }
            motion.Position = pos;
        }
    }
}
