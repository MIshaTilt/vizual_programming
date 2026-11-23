using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(MovementSystem))]
    [BurstCompile]
    public partial struct StaminaSystem : ISystem
    {
        private EntityQuery _staminaQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _staminaQuery = SystemAPI.QueryBuilder()
                .WithAllRW<StaminaData>()
                .WithAll<ExhaustedTag>()
                .WithNone<CapsuleRestState>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_staminaQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);

            var job = new StaminaRecoveryJob
            {
                DeltaTime = SystemAPI.Time.DeltaTime,
                ecb = ecb.AsParallelWriter()
            };

            state.Dependency = job.ScheduleParallel(_staminaQuery, state.Dependency);

            state.Dependency.Complete();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
        }
    }

    [BurstCompile]
    public partial struct StaminaRecoveryJob : IJobEntity
    {
        public float DeltaTime;
        public EntityCommandBuffer.ParallelWriter ecb;

        [BurstCompile]
        public void Execute([ChunkIndexInQuery] int chunkIndexInQuery, Entity entity, ref StaminaData stamina)
        {
            stamina.Current += stamina.RecoveryRate * DeltaTime;

            if (stamina.Current >= stamina.Max)
            {
                stamina.Current = stamina.Max;
                ecb.SetComponentEnabled<ExhaustedTag>(chunkIndexInQuery, entity, false);
            }
        }
    }
}
