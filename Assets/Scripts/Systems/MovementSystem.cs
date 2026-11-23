using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Параллельная система перемещения капсул (задания 3, 4 и 6).
    /// Интегрирована с Flow Field и 3-состоянием State Machine:
    /// - В состоянии Chase капсула движется по вектору Flow Field и замедляется на клетках болота.
    /// - В состоянии Attack капсула сближается напрямую к цели.
    /// - В состоянии Rest горизонтальное движение полностью останавливается на время отдыха.
    /// </summary>
    [UpdateAfter(typeof(CapsuleRestStateSystem))]
    [UpdateBefore(typeof(StaminaSystem))]
    [BurstCompile]
    public partial struct MovementSystem : ISystem
    {
        private EntityQuery _uprightQuery;
        private EntityQuery _chasePhysicsQuery;
        private EntityQuery _attackPhysicsQuery;
        private EntityQuery _restPhysicsQuery;
        private EntityQuery _legacyTransformQuery;

        private NativeArray<float2> _fallbackFlow;
        private NativeArray<byte> _fallbackCosts;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _uprightQuery = SystemAPI.QueryBuilder()
                .WithAllRW<PhysicsMass, LocalTransform>()
                .WithAll<MoveData>()
                .WithDisabled<DeadTag>()
                .Build();

            _chasePhysicsQuery = SystemAPI.QueryBuilder()
                .WithAllRW<PhysicsVelocity>()
                .WithAll<LocalTransform, MoveData, CapsuleChaseState>()
                .WithDisabled<DeadTag>()
                .Build();

            _attackPhysicsQuery = SystemAPI.QueryBuilder()
                .WithAllRW<PhysicsVelocity>()
                .WithAll<LocalTransform, MoveData, CapsuleAttackState>()
                .WithDisabled<DeadTag>()
                .Build();

            _restPhysicsQuery = SystemAPI.QueryBuilder()
                .WithAllRW<PhysicsVelocity>()
                .WithAll<CapsuleRestState>()
                .WithDisabled<DeadTag>()
                .Build();

            _legacyTransformQuery = SystemAPI.QueryBuilder()
                .WithAllRW<LocalTransform, StaminaData>()
                .WithAll<MoveData>()
                .WithNone<PhysicsVelocity, CapsuleChaseState>()
                .WithDisabled<DeadTag, ExhaustedTag>()
                .Build();

            _fallbackFlow = new NativeArray<float2>(1, Allocator.Persistent);
            _fallbackCosts = new NativeArray<byte>(1, Allocator.Persistent);
            _fallbackCosts[0] = 1;
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            bool hasFlow = SystemAPI.TryGetSingleton<FlowFieldSingleton>(out var flowField)
                           && flowField.IsReady
                           && flowField.FlowDirections.IsCreated
                           && flowField.BaseCosts.IsCreated;

            NativeArray<float2> flowDirs = hasFlow ? flowField.FlowDirections : _fallbackFlow;
            NativeArray<byte> baseCosts = hasFlow ? flowField.BaseCosts : _fallbackCosts;
            int gridW = hasFlow ? flowField.GridWidth : 1;
            int gridH = hasFlow ? flowField.GridHeight : 1;
            float cellSize = hasFlow ? flowField.CellSize : 1f;
            float2 origin = hasFlow ? flowField.GridOrigin : float2.zero;
            float deltaTime = SystemAPI.Time.DeltaTime;

            if (!_uprightQuery.IsEmptyIgnoreFilter)
            {
                var uprightJob = new PhysicsUprightAndRotationJob
                {
                    FlowDirections = flowDirs,
                    HasFlowField = hasFlow,
                    GridWidth = gridW,
                    GridHeight = gridH,
                    CellSize = cellSize,
                    GridOrigin = origin
                };
                state.Dependency = uprightJob.ScheduleParallel(_uprightQuery, state.Dependency);
            }

            if (!_chasePhysicsQuery.IsEmptyIgnoreFilter)
            {
                var chaseJob = new PhysicsChaseMovementJob
                {
                    FlowDirections = flowDirs,
                    BaseCosts = baseCosts,
                    HasFlowField = hasFlow,
                    GridWidth = gridW,
                    GridHeight = gridH,
                    CellSize = cellSize,
                    GridOrigin = origin
                };
                state.Dependency = chaseJob.ScheduleParallel(_chasePhysicsQuery, state.Dependency);
            }

            if (!_attackPhysicsQuery.IsEmptyIgnoreFilter)
            {
                var attackJob = new PhysicsAttackMovementJob();
                state.Dependency = attackJob.ScheduleParallel(_attackPhysicsQuery, state.Dependency);
            }

            if (!_restPhysicsQuery.IsEmptyIgnoreFilter)
            {
                var restJob = new PhysicsRestStopJob();
                state.Dependency = restJob.ScheduleParallel(_restPhysicsQuery, state.Dependency);
            }

            if (!_legacyTransformQuery.IsEmptyIgnoreFilter)
            {
                EntityCommandBuffer ecb = new EntityCommandBuffer(Allocator.TempJob);
                var transformJob = new MovementJob
                {
                    DeltaTime = deltaTime,
                    ecb = ecb.AsParallelWriter()
                };
                state.Dependency = transformJob.ScheduleParallel(_legacyTransformQuery, state.Dependency);

                state.Dependency.Complete();
                ecb.Playback(state.EntityManager);
                ecb.Dispose();
            }
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_fallbackFlow.IsCreated) _fallbackFlow.Dispose();
            if (_fallbackCosts.IsCreated) _fallbackCosts.Dispose();
        }
    }

    [BurstCompile]
    public partial struct PhysicsUprightAndRotationJob : IJobEntity
    {
        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<float2> FlowDirections;
        public bool HasFlowField;
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float2 GridOrigin;

        [BurstCompile]
        public void Execute(ref PhysicsMass physicsMass, ref LocalTransform transform, in MoveData move)
        {
            // Ограничение наклона капсулы по осям X и Z (слайд 2 методички 4)
            physicsMass.InverseInertia = new float3(0f, physicsMass.InverseInertia.y, 0f);

            float3 currentPos = transform.Position;
            float3 targetPos = move.TargetPosition;
            targetPos.y = currentPos.y;

            float3 toTarget = targetPos - currentPos;
            float dist = math.length(toTarget);
            float3 desiredDir = float3.zero;

            if (HasFlowField && dist > 1.6f)
            {
                desiredDir = FlowFieldUtility.SampleFlowDirection(
                    in FlowDirections,
                    GridOrigin,
                    CellSize,
                    GridWidth,
                    GridHeight,
                    currentPos
                );
            }

            if (math.lengthsq(desiredDir) < 0.0001f && dist > 0.1f)
            {
                desiredDir = math.normalize(toTarget);
            }

            if (math.lengthsq(desiredDir) > 0.01f)
            {
                transform.Rotation = quaternion.LookRotationSafe(desiredDir, math.up());
            }
        }
    }

    /// <summary>
    /// Физическое преследование по Flow Field с учетом стоимости поверхности (болото замедляет движение).
    /// </summary>
    [BurstCompile]
    public partial struct PhysicsChaseMovementJob : IJobEntity
    {
        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<float2> FlowDirections;
        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<byte> BaseCosts;
        public bool HasFlowField;
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float2 GridOrigin;

        [BurstCompile]
        public void Execute(ref PhysicsVelocity physicsVelocity, in LocalTransform transform, in MoveData move)
        {
            float3 currentPos = transform.Position;
            float3 targetPos = move.TargetPosition;
            targetPos.y = currentPos.y;

            float3 toTarget = targetPos - currentPos;
            float distance = math.length(toTarget);

            if (distance > 0.25f)
            {
                float3 desiredDir = float3.zero;
                float terrainSpeedFactor = 1.0f;

                if (HasFlowField)
                {
                    int2 cell = FlowFieldUtility.WorldToCell(currentPos, GridOrigin, CellSize, GridWidth, GridHeight);
                    int idx = FlowFieldUtility.CellToIndex(cell, GridWidth);
                    if (BaseCosts[idx] > 1)
                    {
                        terrainSpeedFactor = 0.6f;
                    }

                    if (distance > 1.6f)
                    {
                        desiredDir = FlowFieldUtility.SampleFlowDirection(
                            in FlowDirections,
                            GridOrigin,
                            CellSize,
                            GridWidth,
                            GridHeight,
                            currentPos
                        );
                    }
                }

                if (math.lengthsq(desiredDir) < 0.0001f)
                {
                    desiredDir = math.normalize(toTarget);
                }

                float3 desiredVelocity = desiredDir * (move.Speed * terrainSpeedFactor);
                physicsVelocity.Linear = new float3(desiredVelocity.x, physicsVelocity.Linear.y, desiredVelocity.z);
                physicsVelocity.Angular = float3.zero;
            }
            else
            {
                physicsVelocity.Linear = new float3(0f, physicsVelocity.Linear.y, 0f);
                physicsVelocity.Angular = float3.zero;
            }
        }
    }

    /// <summary>
    /// Прямое сближение к цели в состоянии атаки CapsuleAttackState.
    /// </summary>
    [BurstCompile]
    public partial struct PhysicsAttackMovementJob : IJobEntity
    {
        [BurstCompile]
        public void Execute(ref PhysicsVelocity physicsVelocity, in LocalTransform transform, in MoveData move)
        {
            float3 currentPos = transform.Position;
            float3 targetPos = move.TargetPosition;
            targetPos.y = currentPos.y;

            float3 direction = targetPos - currentPos;
            float distance = math.length(direction);

            if (distance > 0.25f)
            {
                float3 dirNormalized = math.normalize(direction);
                float3 desiredVelocity = dirNormalized * (move.Speed * 0.65f);
                physicsVelocity.Linear = new float3(desiredVelocity.x, physicsVelocity.Linear.y, desiredVelocity.z);
                physicsVelocity.Angular = float3.zero;
            }
            else
            {
                physicsVelocity.Linear = new float3(0f, physicsVelocity.Linear.y, 0f);
                physicsVelocity.Angular = float3.zero;
            }
        }
    }

    /// <summary>
    /// Остановка движения при активном состоянии отдыха CapsuleRestState.
    /// </summary>
    [BurstCompile]
    public partial struct PhysicsRestStopJob : IJobEntity
    {
        [BurstCompile]
        public void Execute(ref PhysicsVelocity physicsVelocity)
        {
            physicsVelocity.Linear = new float3(0f, physicsVelocity.Linear.y, 0f);
            physicsVelocity.Angular = float3.zero;
        }
    }

    /// <summary>
    /// Резервная джоба движения для сущностей без PhysicsVelocity и State Machine.
    /// </summary>
    [BurstCompile]
    public partial struct MovementJob : IJobEntity
    {
        public float DeltaTime;
        public EntityCommandBuffer.ParallelWriter ecb;

        [BurstCompile]
        public void Execute(
            [ChunkIndexInQuery] int chunkIndexInQuery,
            Entity entity,
            ref LocalTransform transform,
            in MoveData move,
            ref StaminaData stamina)
        {
            float3 currentPos = transform.Position;
            float3 targetPos = move.TargetPosition;
            targetPos.y = currentPos.y;

            float3 direction = targetPos - currentPos;
            float distance = math.length(direction);

            if (distance > 0.5f)
            {
                float3 dirNormalized = math.normalize(direction);
                float step = math.min(move.Speed * DeltaTime, distance);

                transform.Position += dirNormalized * step;
                transform.Rotation = quaternion.LookRotationSafe(dirNormalized, math.up());

                stamina.Current -= stamina.DrainRate * DeltaTime;

                if (stamina.Current <= 0f)
                {
                    stamina.Current = 0f;
                    ecb.SetComponentEnabled<ExhaustedTag>(chunkIndexInQuery, entity, true);
                }
            }
        }
    }
}
