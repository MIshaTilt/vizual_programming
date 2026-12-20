using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(TargetPatrolSystem))]
    [UpdateBefore(typeof(CapsuleChaseStateSystem))]
    [BurstCompile]
    public partial struct FlowFieldPathfindingSystem : ISystem
    {
        public const int GridWidth = 32;
        public const int GridHeight = 32;
        public const float CellSize = 1.0f;
        public static readonly float2 GridOrigin = new float2(-16f, -16f);

        private NativeArray<byte> _walkable;
        private NativeArray<byte> _baseCost;
        private NativeArray<byte> _neighborMask;
        private NativeArray<int> _integrationCosts;
        private NativeArray<float2> _flowDirections;
        private NativeArray<int> _gridStats;
        private NativeArray<int> _lastTargetCell;
        private bool _gridScanned;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PhysicsWorldSingleton>();
            state.RequireForUpdate<TargetTag>();
            state.RequireForUpdate<FlowFieldSingleton>();

            int totalCells = GridWidth * GridHeight;
            _walkable = new NativeArray<byte>(totalCells, Allocator.Persistent);
            _baseCost = new NativeArray<byte>(totalCells, Allocator.Persistent);
            _neighborMask = new NativeArray<byte>(totalCells, Allocator.Persistent);
            _integrationCosts = new NativeArray<int>(totalCells, Allocator.Persistent);
            _flowDirections = new NativeArray<float2>(totalCells, Allocator.Persistent);
            _gridStats = new NativeArray<int>(2, Allocator.Persistent);
            _lastTargetCell = new NativeArray<int>(1, Allocator.Persistent);
            _lastTargetCell[0] = -1;
            _gridScanned = false;
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity targetEntity = SystemAPI.GetSingletonEntity<TargetTag>();
            Entity flowEntity = SystemAPI.GetSingletonEntity<FlowFieldSingleton>();
            PhysicsWorldSingleton physicsWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>();

            // Всегда привязываем актуальные буферы текущего runtime-мира в синглтон
            ref var flowSingleton = ref SystemAPI.GetComponentRW<FlowFieldSingleton>(flowEntity).ValueRW;
            flowSingleton.GridWidth = GridWidth;
            flowSingleton.GridHeight = GridHeight;
            flowSingleton.CellSize = CellSize;
            flowSingleton.GridOrigin = GridOrigin;
            flowSingleton.FlowDirections = _flowDirections;
            flowSingleton.WalkableCells = _walkable;
            flowSingleton.BaseCosts = _baseCost;

            if (physicsWorld.PhysicsWorld.NumStaticBodies <= 0)
            {
                return;
            }

            if (!_gridScanned)
            {
                var scanJob = new ScanNavigationGridJob
                {
                    CollisionWorld = physicsWorld.CollisionWorld,
                    GridWidth = GridWidth,
                    GridHeight = GridHeight,
                    CellSize = CellSize,
                    GridOrigin = GridOrigin,
                    WalkableCells = _walkable,
                    BaseCosts = _baseCost,
                    NeighborMasks = _neighborMask,
                    GridStats = _gridStats
                };

                state.Dependency = scanJob.Schedule(state.Dependency);
                state.Dependency.Complete();

                _gridScanned = true;
                _lastTargetCell[0] = -1;

                flowSingleton = ref SystemAPI.GetComponentRW<FlowFieldSingleton>(flowEntity).ValueRW;
                flowSingleton.BlockedCellsCount = _gridStats[0];
                flowSingleton.SwampCellsCount = _gridStats[1];
                flowSingleton.IsReady = true;
            }

            var flowJob = new ComputeFlowFieldJob
            {
                TargetEntity = targetEntity,
                TransformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true),
                GridWidth = GridWidth,
                GridHeight = GridHeight,
                CellSize = CellSize,
                GridOrigin = GridOrigin,
                WalkableCells = _walkable,
                BaseCosts = _baseCost,
                NeighborMasks = _neighborMask,
                IntegrationCosts = _integrationCosts,
                FlowDirections = _flowDirections,
                LastTargetCell = _lastTargetCell
            };

            state.Dependency = flowJob.Schedule(state.Dependency);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_walkable.IsCreated) _walkable.Dispose();
            if (_baseCost.IsCreated) _baseCost.Dispose();
            if (_neighborMask.IsCreated) _neighborMask.Dispose();
            if (_integrationCosts.IsCreated) _integrationCosts.Dispose();
            if (_flowDirections.IsCreated) _flowDirections.Dispose();
            if (_gridStats.IsCreated) _gridStats.Dispose();
            if (_lastTargetCell.IsCreated) _lastTargetCell.Dispose();
        }
    }

    [BurstCompile]
    public struct ScanNavigationGridJob : IJob
    {
        [ReadOnly] public CollisionWorld CollisionWorld;

        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float2 GridOrigin;

        [NativeDisableContainerSafetyRestriction] public NativeArray<byte> WalkableCells;
        [NativeDisableContainerSafetyRestriction] public NativeArray<byte> BaseCosts;
        [NativeDisableContainerSafetyRestriction] public NativeArray<byte> NeighborMasks;
        [NativeDisableContainerSafetyRestriction] public NativeArray<int> GridStats;

        [BurstCompile]
        public void Execute()
        {
            CollisionFilter obstacleFilter = new CollisionFilter
            {
                BelongsTo = 1u << FlowFieldUtility.ObstacleLayer,
                CollidesWith = 1u << FlowFieldUtility.ObstacleLayer,
                GroupIndex = 0
            };

            CollisionFilter swampFilter = new CollisionFilter
            {
                BelongsTo = 1u << FlowFieldUtility.SwampLayer,
                CollidesWith = 1u << FlowFieldUtility.SwampLayer,
                GroupIndex = 0
            };

            int blockedCount = 0;
            int swampCount = 0;

            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    int idx = y * GridWidth + x;
                    float3 obstacleCenter = FlowFieldUtility.CellToWorldCenter(new int2(x, y), GridOrigin, CellSize, 1.0f);

                    bool isBlocked = CollisionWorld.CheckBox(
                        obstacleCenter,
                        quaternion.identity,
                        new float3(0.42f, 0.45f, 0.42f),
                        obstacleFilter,
                        QueryInteraction.IgnoreTriggers
                    );

                    if (isBlocked)
                    {
                        WalkableCells[idx] = 0;
                        BaseCosts[idx] = byte.MaxValue;
                        NeighborMasks[idx] = 0;
                        blockedCount++;
                    }
                    else
                    {
                        WalkableCells[idx] = 1;

                        float3 swampCenter = FlowFieldUtility.CellToWorldCenter(new int2(x, y), GridOrigin, CellSize, 0.2f);
                        bool isSwamp = CollisionWorld.CheckBox(
                            swampCenter,
                            quaternion.identity,
                            new float3(0.40f, 0.35f, 0.40f),
                            swampFilter,
                            QueryInteraction.Default
                        );

                        if (isSwamp)
                        {
                            BaseCosts[idx] = 2;
                            swampCount++;
                        }
                        else
                        {
                            BaseCosts[idx] = 1;
                        }
                    }
                }
            }

            for (int y = 0; y < GridHeight; y++)
            {
                for (int x = 0; x < GridWidth; x++)
                {
                    int idx = y * GridWidth + x;
                    if (WalkableCells[idx] == 0)
                    {
                        continue;
                    }

                    float3 fromCenter = FlowFieldUtility.CellToWorldCenter(new int2(x, y), GridOrigin, CellSize, 1.0f);
                    byte mask = 0;

                    for (int d = 0; d < 8; d++)
                    {
                        int2 offset = FlowFieldUtility.GetDirectionOffset(d);
                        int nx = x + offset.x;
                        int ny = y + offset.y;

                        if (nx < 0 || nx >= GridWidth || ny < 0 || ny >= GridHeight)
                        {
                            continue;
                        }

                        int nIdx = ny * GridWidth + nx;
                        if (WalkableCells[nIdx] == 0)
                        {
                            continue;
                        }

                        if (d >= 4)
                        {
                            int cardA = y * GridWidth + (x + offset.x);
                            int cardB = (y + offset.y) * GridWidth + x;
                            if (WalkableCells[cardA] == 0 || WalkableCells[cardB] == 0)
                            {
                                continue;
                            }
                        }

                        float3 dir3 = math.normalize(new float3(offset.x, 0f, offset.y));
                        float stepDist = (d < 4 ? 1.0f : 1.41421356f) * CellSize;

                        bool passageBlocked = CollisionWorld.BoxCast(
                            fromCenter,
                            quaternion.identity,
                            new float3(0.32f, 0.40f, 0.32f),
                            dir3,
                            stepDist,
                            obstacleFilter,
                            QueryInteraction.IgnoreTriggers
                        );

                        if (!passageBlocked)
                        {
                            mask |= (byte)(1 << d);
                        }
                    }

                    NeighborMasks[idx] = mask;
                }
            }

            GridStats[0] = blockedCount;
            GridStats[1] = swampCount;
        }
    }

    [BurstCompile]
    public struct ComputeFlowFieldJob : IJob
    {
        public Entity TargetEntity;
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;

        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float2 GridOrigin;

        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<byte> WalkableCells;
        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<byte> BaseCosts;
        [NativeDisableContainerSafetyRestriction, ReadOnly] public NativeArray<byte> NeighborMasks;

        [NativeDisableContainerSafetyRestriction] public NativeArray<int> IntegrationCosts;
        [NativeDisableContainerSafetyRestriction] public NativeArray<float2> FlowDirections;
        [NativeDisableContainerSafetyRestriction] public NativeArray<int> LastTargetCell;

        [BurstCompile]
        public void Execute()
        {
            if (!TransformLookup.TryGetComponent(TargetEntity, out LocalTransform targetTransform))
            {
                return;
            }

            int2 targetCell = FlowFieldUtility.WorldToCell(targetTransform.Position, GridOrigin, CellSize, GridWidth, GridHeight);
            int targetIdx = FlowFieldUtility.CellToIndex(targetCell, GridWidth);

            var solver = new FlowFieldSolver
            {
                GridWidth = GridWidth, GridHeight = GridHeight,
                WalkableCells = WalkableCells, BaseCosts = BaseCosts, NeighborMasks = NeighborMasks,
                IntegrationCosts = IntegrationCosts, FlowDirections = FlowDirections
            };
            if (WalkableCells[targetIdx] == 0)
                targetIdx = solver.FindNearestWalkableCell(targetCell);

            if (targetIdx < 0 || LastTargetCell[0] == targetIdx)
                return;

            solver.Build(targetIdx);
            LastTargetCell[0] = targetIdx;
        }
    }
}
