using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(HealthSystem))]
    [BurstCompile]
    public partial struct CapsuleCatchAndDestroySystem : ISystem
    {
        private EntityQuery _lifetimeQuery;
        private EntityQuery _deadQuery;
        private EntityQuery _allCapsulesQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TargetTag>();

            _lifetimeQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform>()
                .WithAllRW<LifetimeData>()
                .Build();

            _deadQuery = SystemAPI.QueryBuilder()
                .WithAll<HealthData, DeadTag>()
                .Build();

            _allCapsulesQuery = SystemAPI.QueryBuilder()
                .WithAll<MoveData>()
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (_lifetimeQuery.IsEmptyIgnoreFilter && _deadQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out Entity targetEntity))
            {
                return;
            }

            ComponentLookup<LocalTransform> transformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true);

            EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);
            EntityCommandBuffer.ParallelWriter parallelEcb = ecb.AsParallelWriter();

            if (!_lifetimeQuery.IsEmptyIgnoreFilter)
            {
                var catchJob = new CapsuleCatchAndLifetimeJob
                {
                    TargetEntity = targetEntity,
                    TransformLookup = transformLookup,
                    DeltaTime = SystemAPI.Time.DeltaTime,
                    ecb = parallelEcb
                };
                state.Dependency = catchJob.ScheduleParallel(_lifetimeQuery, state.Dependency);
            }

            if (!_deadQuery.IsEmptyIgnoreFilter)
            {
                var deadCleanupJob = new DeadCapsuleDestroyJob
                {
                    ecb = parallelEcb
                };
                state.Dependency = deadCleanupJob.ScheduleParallel(_deadQuery, state.Dependency);
            }

            state.Dependency.Complete();
            int countBefore = _allCapsulesQuery.CalculateEntityCount();
            ecb.Playback(state.EntityManager);
            ecb.Dispose();
            int countAfter = _allCapsulesQuery.CalculateEntityCount();
            int destroyedNow = math.max(0, countBefore - countAfter);
            if (destroyedNow > 0 && SystemAPI.TryGetSingletonRW<CapsulesDestroyedStats>(out var stats))
            {
                stats.ValueRW.TotalDestroyed += destroyedNow;
            }
        }
    }

    [BurstCompile]
    public partial struct CapsuleCatchAndLifetimeJob : IJobEntity
    {
        public Entity TargetEntity;
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;
        public float DeltaTime;
        public EntityCommandBuffer.ParallelWriter ecb;

        [BurstCompile]
        public void Execute(
            [ChunkIndexInQuery] int chunkIndexInQuery,
            Entity entity,
            in LocalTransform transform,
            ref LifetimeData lifetime)
        {
            lifetime.RemainingTime -= DeltaTime;

            if (lifetime.RemainingTime <= 0f)
            {
                ecb.DestroyEntity(chunkIndexInQuery, entity);
                return;
            }

            if (TransformLookup.TryGetComponent(TargetEntity, out LocalTransform targetTransform))
            {
                float3 targetPos = targetTransform.Position;
                float3 capsulePos = transform.Position;
                capsulePos.y = targetPos.y;
                float distanceToTarget = math.distance(capsulePos, targetPos);

                if (distanceToTarget < 0.8f)
                {
                    ecb.DestroyEntity(chunkIndexInQuery, entity);
                }
            }
        }
    }

    [BurstCompile]
    public partial struct DeadCapsuleDestroyJob : IJobEntity
    {
        public EntityCommandBuffer.ParallelWriter ecb;

        [BurstCompile]
        public void Execute(
            [ChunkIndexInQuery] int chunkIndexInQuery,
            Entity entity,
            in HealthData health)
        {
            if (health.Current <= 0f)
            {
                ecb.DestroyEntity(chunkIndexInQuery, entity);
            }
        }
    }
}
