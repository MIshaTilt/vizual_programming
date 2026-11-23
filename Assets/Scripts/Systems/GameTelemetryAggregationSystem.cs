using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(CapsuleCatchAndDestroySystem))]
    [BurstCompile]
    public partial struct GameTelemetryAggregationSystem : ISystem
    {
        private EntityQuery _activeCapsulesQuery;
        private EntityQuery _chaseStateQuery;
        private EntityQuery _attackStateQuery;
        private EntityQuery _restStateQuery;
        private NativeList<CapsuleTelemetrySample> _samples;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameTelemetrySingleton>();
            state.RequireForUpdate<TargetTag>();

            _activeCapsulesQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, HealthData, MoveData>()
                .WithDisabled<DeadTag>()
                .Build();

            _chaseStateQuery = SystemAPI.QueryBuilder()
                .WithAll<CapsuleChaseState>()
                .WithDisabled<DeadTag>()
                .Build();

            _attackStateQuery = SystemAPI.QueryBuilder()
                .WithAll<CapsuleAttackState>()
                .WithDisabled<DeadTag>()
                .Build();

            _restStateQuery = SystemAPI.QueryBuilder()
                .WithAll<CapsuleRestState>()
                .WithDisabled<DeadTag>()
                .Build();

            _samples = new NativeList<CapsuleTelemetrySample>(256, Allocator.Persistent);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity targetEntity = SystemAPI.GetSingletonEntity<TargetTag>();
            Entity telemetryEntity = SystemAPI.GetSingletonEntity<GameTelemetrySingleton>();
            SystemAPI.TryGetSingletonEntity<WaveSpawnerState>(out Entity spawnerEntity);
            SystemAPI.TryGetSingletonEntity<CapsulesDestroyedStats>(out Entity destroyedEntity);
            bool hasFlow = SystemAPI.TryGetSingleton<FlowFieldSingleton>(out var flowField);
            int flowBlockedCells = hasFlow ? flowField.BlockedCellsCount : 0;
            int flowSwampCells = hasFlow ? flowField.SwampCellsCount : 0;

            int capsuleCount = _activeCapsulesQuery.CalculateEntityCount();
            int chaseCount = _chaseStateQuery.CalculateEntityCount();
            int attackCount = _attackStateQuery.CalculateEntityCount();
            int restCount = _restStateQuery.CalculateEntityCount();

            if (_samples.Capacity < capsuleCount + 16)
            {
                state.Dependency.Complete();
                _samples.Capacity = math.max(256, (capsuleCount + 16) * 2);
            }

            if (capsuleCount > 0)
            {
                var collectJob = new CollectCapsuleTelemetryJob
                {
                    Samples = _samples.AsParallelWriter(),
                    TargetEntity = targetEntity,
                    TransformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true)
                };
                state.Dependency = collectJob.ScheduleParallel(_activeCapsulesQuery, state.Dependency);
            }

            var reduceJob = new ReduceTelemetryJob
            {
                Samples = _samples,
                TargetEntity = targetEntity,
                TelemetryEntity = telemetryEntity,
                SpawnerEntity = spawnerEntity,
                DestroyedEntity = destroyedEntity,
                ChaseCount = chaseCount,
                AttackCount = attackCount,
                RestCount = restCount,
                FlowBlockedCells = flowBlockedCells,
                FlowSwampCells = flowSwampCells,
                HealthLookup = SystemAPI.GetComponentLookup<HealthData>(true),
                SpawnerLookup = SystemAPI.GetComponentLookup<WaveSpawnerState>(true),
                DestroyedLookup = SystemAPI.GetComponentLookup<CapsulesDestroyedStats>(true),
                TelemetryLookup = SystemAPI.GetComponentLookup<GameTelemetrySingleton>(false)
            };
            state.Dependency = reduceJob.Schedule(state.Dependency);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_samples.IsCreated)
            {
                _samples.Dispose();
            }
        }
    }

    [BurstCompile]
    public partial struct CollectCapsuleTelemetryJob : IJobEntity
    {
        [NativeDisableContainerSafetyRestriction]
        public NativeList<CapsuleTelemetrySample>.ParallelWriter Samples;

        public Entity TargetEntity;
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;

        [BurstCompile]
        public void Execute(in LocalTransform transform, in HealthData health)
        {
            if (TransformLookup.TryGetComponent(TargetEntity, out LocalTransform targetTransform))
            {
                float3 capFlat = new float3(transform.Position.x, 0f, transform.Position.z);
                float3 targetFlat = new float3(targetTransform.Position.x, 0f, targetTransform.Position.z);
                float distSq = math.distancesq(capFlat, targetFlat);

                Samples.AddNoResize(new CapsuleTelemetrySample
                {
                    DistanceSq = distSq,
                    Health = health.Current
                });
            }
        }
    }

    [BurstCompile]
    public struct ReduceTelemetryJob : IJob
    {
        [NativeDisableContainerSafetyRestriction]
        public NativeList<CapsuleTelemetrySample> Samples;

        public Entity TargetEntity;
        public Entity TelemetryEntity;
        public Entity SpawnerEntity;
        public Entity DestroyedEntity;

        public int ChaseCount;
        public int AttackCount;
        public int RestCount;
        public int FlowBlockedCells;
        public int FlowSwampCells;

        [ReadOnly] public ComponentLookup<HealthData> HealthLookup;
        [ReadOnly] public ComponentLookup<WaveSpawnerState> SpawnerLookup;
        [ReadOnly] public ComponentLookup<CapsulesDestroyedStats> DestroyedLookup;
        public ComponentLookup<GameTelemetrySingleton> TelemetryLookup;

        [BurstCompile]
        public void Execute()
        {
            float targetHealth = 0f;
            float targetMaxHealth = 0f;
            if (TargetEntity != Entity.Null && HealthLookup.TryGetComponent(TargetEntity, out HealthData targetHp))
            {
                targetHealth = targetHp.Current;
                targetMaxHealth = targetHp.Max;
            }

            int waveIndex = 0;
            bool allWavesSpawned = false;
            if (SpawnerEntity != Entity.Null && SpawnerLookup.TryGetComponent(SpawnerEntity, out WaveSpawnerState spawner))
            {
                waveIndex = spawner.CurrentWaveIndex;
                allWavesSpawned = spawner.AllWavesSpawned;
            }

            int destroyedCount = 0;
            if (DestroyedEntity != Entity.Null && DestroyedLookup.TryGetComponent(DestroyedEntity, out CapsulesDestroyedStats destroyedStats))
            {
                destroyedCount = destroyedStats.TotalDestroyed;
            }

            float minDistSq = float.MaxValue;
            float nearestHealth = 0f;
            int activeCount = Samples.Length;

            for (int i = 0; i < activeCount; i++)
            {
                CapsuleTelemetrySample sample = Samples[i];
                if (sample.DistanceSq < minDistSq)
                {
                    minDistSq = sample.DistanceSq;
                    nearestHealth = sample.Health;
                }
            }

            float nearestDist = activeCount > 0 ? math.sqrt(minDistSq) : -1f;

            if (TelemetryLookup.TryGetRefRW(TelemetryEntity, out RefRW<GameTelemetrySingleton> telemetry))
            {
                telemetry.ValueRW.TargetCurrentHealth = targetHealth;
                telemetry.ValueRW.TargetMaxHealth = targetMaxHealth;
                telemetry.ValueRW.NearestCapsuleHealth = nearestHealth;
                telemetry.ValueRW.NearestCapsuleDistance = nearestDist;
                telemetry.ValueRW.ActiveCapsulesCount = activeCount;
                telemetry.ValueRW.DestroyedCapsulesCount = destroyedCount;
                telemetry.ValueRW.CurrentWaveIndex = waveIndex;
                telemetry.ValueRW.AllWavesSpawned = allWavesSpawned;
                telemetry.ValueRW.ChaseStateCount = ChaseCount;
                telemetry.ValueRW.AttackStateCount = AttackCount;
                telemetry.ValueRW.RestStateCount = RestCount;
                telemetry.ValueRW.FlowFieldBlockedCells = FlowBlockedCells;
                telemetry.ValueRW.FlowFieldSwampCells = FlowSwampCells;
            }

            Samples.Clear();
        }
    }
}
