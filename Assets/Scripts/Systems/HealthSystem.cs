using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(StaminaSystem))]
    [BurstCompile]
    public partial struct HealthSystem : ISystem
    {
        private EntityQuery _healthSystemQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _healthSystemQuery = SystemAPI.QueryBuilder()
                .WithAll<HealthData>()
                .WithAllRW<LocalTransform>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_healthSystemQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);

            var job = new HealthJob
            {
                ecb = ecb.AsParallelWriter()
            };

            state.Dependency = job.ScheduleParallel(_healthSystemQuery, state.Dependency);

            state.Dependency.Complete();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }
    }

    [WithChangeFilter(typeof(HealthData))]
    [BurstCompile]
    public partial struct HealthJob : IJobEntity
    {
        public EntityCommandBuffer.ParallelWriter ecb;

        [BurstCompile]
        public void Execute(
            [ChunkIndexInQuery] int chunkIndexInQuery,
            Entity entity,
            in HealthData health,
            ref LocalTransform transform)
        {
            if (health.Current <= 0f)
            {
                ecb.SetComponentEnabled<DeadTag>(chunkIndexInQuery, entity, true);
                transform.Scale = 0.2f;
            }
        }
    }
}
