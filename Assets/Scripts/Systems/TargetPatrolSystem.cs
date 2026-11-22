using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateBefore(typeof(TargetUpdateSystem))]
    [BurstCompile]
    public partial struct TargetPatrolSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<WaypointPatrolData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            SystemAPI.TryGetSingleton<TargetInputData>(out TargetInputData inputData);

            var job = new TargetPatrolJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                Input = inputData,
                ArenaHalfExtent = 16f
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct TargetPatrolJob : IJobEntity
    {
        public float DeltaTime;
        public TargetInputData Input;
        public float ArenaHalfExtent;

        [BurstCompile]
        public void Execute(
            ref LocalTransform transform,
            ref WaypointPatrolData patrol,
            in DynamicBuffer<WaypointElement> waypoints)
        {
            if (math.lengthsq(Input.MovementDirection) > 0.001f)
            {
                float3 moveDir = math.normalizesafe(new float3(Input.MovementDirection.x, 0f, Input.MovementDirection.z));
                float speedMultiplier = Input.TriggerDashBoost ? 1.8f : 1.0f;
                float3 pos = transform.Position + moveDir * (patrol.Speed * speedMultiplier * DeltaTime);
                pos.x = math.clamp(pos.x, -ArenaHalfExtent, ArenaHalfExtent);
                pos.z = math.clamp(pos.z, -ArenaHalfExtent, ArenaHalfExtent);
                transform.Position = pos;
                transform.Rotation = quaternion.LookRotationSafe(moveDir, math.up());
                return;
            }
            else if (Input.IsManualControlActive)
            {
                return;
            }

            if (waypoints.IsEmpty)
            {
                return;
            }

            int currentIndex = patrol.CurrentWaypointIndex;
            if (currentIndex >= waypoints.Length)
            {
                patrol.CurrentWaypointIndex = 0;
                currentIndex = 0;
            }

            float3 currentPos = transform.Position;
            float3 targetWaypointPos = waypoints[currentIndex].Position;
            targetWaypointPos.y = currentPos.y;

            float3 direction = targetWaypointPos - currentPos;
            float distance = math.length(direction);

            if (distance <= patrol.ArriveDistance)
            {
                patrol.CurrentWaypointIndex = (currentIndex + 1) % waypoints.Length;
            }
            else
            {
                float3 dirNorm = math.normalize(direction);
                float step = math.min(patrol.Speed * DeltaTime, distance);
                transform.Position += dirNorm * step;
                transform.Rotation = quaternion.LookRotationSafe(dirNorm, math.up());
            }
        }
    }
}
