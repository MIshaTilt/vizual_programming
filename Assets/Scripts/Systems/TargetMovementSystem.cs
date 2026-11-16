using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateBefore(typeof(TargetUpdateSystem))]
    [BurstCompile]
    public partial struct TargetMovementSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TargetMovementData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new TargetCircularMovementJob
            {
                ElapsedTime = (float)SystemAPI.Time.ElapsedTime
            };

            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct TargetCircularMovementJob : IJobEntity
    {
        public float ElapsedTime;

        [BurstCompile]
        public void Execute(ref LocalTransform transform, in TargetMovementData movement)
        {
            float angle = ElapsedTime * movement.Speed;
            float3 offset = new float3(
                math.cos(angle) * movement.Radius,
                0f,
                math.sin(angle) * movement.Radius
            );

            transform.Position = movement.Center + offset;
        }
    }
}
