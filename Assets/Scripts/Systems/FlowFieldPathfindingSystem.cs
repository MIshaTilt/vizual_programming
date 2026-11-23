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
    /// <summary>
    /// Вспомогательные методы индексации сетки и выборки векторов Flow Field (инлайнятся внутрь Burst-джоб).
    /// </summary>
    public static class FlowFieldUtility
    {
        public const int ObstacleLayer = 6;
        public const int SwampLayer = 7;

        public static int2 WorldToCell(float3 worldPos, float2 origin, float cellSize, int width, int height)
        {
            int x = (int)math.floor((worldPos.x - origin.x) / cellSize);
            int z = (int)math.floor((worldPos.z - origin.y) / cellSize);
            return new int2(math.clamp(x, 0, width - 1), math.clamp(z, 0, height - 1));
        }

        public static int CellToIndex(int2 cell, int width)
        {
            return cell.y * width + cell.x;
        }

        public static float3 CellToWorldCenter(int2 cell, float2 origin, float cellSize, float y)
        {
            return new float3(
                origin.x + (cell.x + 0.5f) * cellSize,
                y,
                origin.y + (cell.y + 0.5f) * cellSize
            );
        }

        public static int2 GetDirectionOffset(int directionIndex)
        {
            switch (directionIndex)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(-1, 0);
                case 2: return new int2(0, 1);
                case 3: return new int2(0, -1);
                case 4: return new int2(1, 1);
                case 5: return new int2(-1, -1);
                case 6: return new int2(1, -1);
                case 7: return new int2(-1, 1);
                default: return int2.zero;
            }
        }

        public static int GetReverseDirection(int directionIndex)
        {
            // Пары направлений (0,1), (2,3), (4,5), (6,7) противоположны по знаку
            return directionIndex ^ 1;
        }

        public static float3 SampleFlowDirection(
            in NativeArray<float2> flowDirections,
            float2 origin,
            float cellSize,
            int width,
            int height,
            float3 worldPos)
        {
            int2 cell = WorldToCell(worldPos, origin, cellSize, width, height);
            int idx = CellToIndex(cell, width);
            float2 dir = flowDirections[idx];
            if (math.lengthsq(dir) < 0.0001f)
            {
                return float3.zero;
            }

            return math.normalize(new float3(dir.x, 0f, dir.y));
        }
    }

    /// <summary>
    /// Система навигации Flow Field (алгоритм Дейкстры по навигационной сетке).
    /// Строит единое поле направлений для всех капсул на основе CollisionWorld.CheckBox (препятствия и болото)
    /// и CollisionWorld.BoxCast (проверка переходов между соседними клетками).
    /// </summary>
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

            // Дожидаемся стриминга статических коллайдеров стен и арены из SubScene
            if (physicsWorld.PhysicsWorld.NumStaticBodies <= 0)
            {
                return;
            }

            // 1. Первичное сканирование геометрии арены через CheckBox + BoxCast (слайд 1 методички 6)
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

            // 2. Расчет Flow Field с приоритетной очередью при смене клетки цели (слайды 2–3 методички 6)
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

    /// <summary>
    /// Сканирование сетки препятствий и поверхностей через CollisionWorld.CheckBox и CollisionWorld.BoxCast (слайд 1).
    /// </summary>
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

            // Проход 1: проверка проходимости каждой клетки и выявление «неудобных» поверхностей (болота)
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

            // Проход 2: проверка переходов к 8 соседям через CollisionWorld.BoxCast (слайд 1)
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

                        // Не срезаем углы стен по диагонали, если одна из смежных ортогональных клеток непроходима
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

    /// <summary>
    /// Построение поля направлений Flow Field алгоритмом Дейкстры с двоичной min-кучей (слайды 2–3).
    /// Пересчитывается только тогда, когда цель перешла в другую клетку сетки.
    /// </summary>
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

            // Если цель внутри непроходимой клетки, подбираем ближайшую проходимую клетку вокруг неё
            if (WalkableCells[targetIdx] == 0)
            {
                int fallbackIdx = FindNearestWalkableCell(targetCell);
                if (fallbackIdx < 0)
                {
                    return;
                }
                targetIdx = fallbackIdx;
            }

            if (LastTargetCell[0] == targetIdx)
            {
                return;
            }

            int totalCells = GridWidth * GridHeight;
            for (int i = 0; i < totalCells; i++)
            {
                IntegrationCosts[i] = int.MaxValue;
                FlowDirections[i] = float2.zero;
            }

            IntegrationCosts[targetIdx] = 0;

            NativeList<FlowQueueNode> openHeap = new NativeList<FlowQueueNode>(totalCells, Allocator.Temp);
            HeapPush(ref openHeap, new FlowQueueNode { CellIndex = targetIdx, Cost = 0 });

            while (openHeap.Length > 0)
            {
                FlowQueueNode current = HeapPop(ref openHeap);
                int curIdx = current.CellIndex;

                if (current.Cost > IntegrationCosts[curIdx])
                {
                    continue;
                }

                int curX = curIdx % GridWidth;
                int curY = curIdx / GridWidth;
                float2 curCenter = new float2(
                    GridOrigin.x + (curX + 0.5f) * CellSize,
                    GridOrigin.y + (curY + 0.5f) * CellSize
                );

                for (int d = 0; d < 8; d++)
                {
                    int2 offset = FlowFieldUtility.GetDirectionOffset(d);
                    int nx = curX + offset.x;
                    int ny = curY + offset.y;

                    if (nx < 0 || nx >= GridWidth || ny < 0 || ny >= GridHeight)
                    {
                        continue;
                    }

                    int nIdx = ny * GridWidth + nx;
                    if (WalkableCells[nIdx] == 0)
                    {
                        continue;
                    }

                    int reverseDir = FlowFieldUtility.GetReverseDirection(d);
                    if ((NeighborMasks[nIdx] & (1 << reverseDir)) == 0)
                    {
                        continue;
                    }

                    // Прямой переход стоит 10, диагональный — 14, на болоте цена умножается на 2 (слайд 2)
                    int stepCost = (d < 4 ? 10 : 14) * BaseCosts[nIdx];
                    int newCost = current.Cost + stepCost;

                    if (newCost < IntegrationCosts[nIdx])
                    {
                        IntegrationCosts[nIdx] = newCost;

                        float2 nCenter = new float2(
                            GridOrigin.x + (nx + 0.5f) * CellSize,
                            GridOrigin.y + (ny + 0.5f) * CellSize
                        );
                        FlowDirections[nIdx] = math.normalizesafe(curCenter - nCenter);

                        HeapPush(ref openHeap, new FlowQueueNode { CellIndex = nIdx, Cost = newCost });
                    }
                }
            }

            openHeap.Dispose();
            LastTargetCell[0] = targetIdx;
        }

        private int FindNearestWalkableCell(int2 center)
        {
            int bestIdx = -1;
            int bestDistSq = int.MaxValue;

            for (int r = 1; r <= 4; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int x = center.x + dx;
                        int y = center.y + dy;
                        if (x < 0 || x >= GridWidth || y < 0 || y >= GridHeight)
                        {
                            continue;
                        }

                        int idx = y * GridWidth + x;
                        if (WalkableCells[idx] != 0)
                        {
                            int dSq = dx * dx + dy * dy;
                            if (dSq < bestDistSq)
                            {
                                bestDistSq = dSq;
                                bestIdx = idx;
                            }
                        }
                    }
                }

                if (bestIdx >= 0)
                {
                    return bestIdx;
                }
            }

            return -1;
        }

        private static void HeapPush(ref NativeList<FlowQueueNode> heap, FlowQueueNode node)
        {
            heap.Add(node);
            int i = heap.Length - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (heap[parent].Cost <= heap[i].Cost)
                {
                    break;
                }

                FlowQueueNode tmp = heap[parent];
                heap[parent] = heap[i];
                heap[i] = tmp;
                i = parent;
            }
        }

        private static FlowQueueNode HeapPop(ref NativeList<FlowQueueNode> heap)
        {
            FlowQueueNode root = heap[0];
            int lastIdx = heap.Length - 1;
            heap[0] = heap[lastIdx];
            heap.RemoveAt(lastIdx);

            int count = heap.Length;
            int i = 0;
            while (true)
            {
                int left = (i << 1) + 1;
                int right = left + 1;
                int smallest = i;

                if (left < count && heap[left].Cost < heap[smallest].Cost)
                {
                    smallest = left;
                }
                if (right < count && heap[right].Cost < heap[smallest].Cost)
                {
                    smallest = right;
                }
                if (smallest == i)
                {
                    break;
                }

                FlowQueueNode tmp = heap[i];
                heap[i] = heap[smallest];
                heap[smallest] = tmp;
                i = smallest;
            }

            return root;
        }
    }
}
