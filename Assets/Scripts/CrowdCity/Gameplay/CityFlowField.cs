using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using VisualProgramming;

namespace CrowdCity
{
    // One contiguous field per destination, stored on the match entity.
    [InternalBufferCapacity(0)]
    public struct CityFlowDirection : IBufferElementData
    {
        public float2 Value;
    }

    public struct CityGrid
    {
        public const float CellSize = 2f;
        public float2 Origin;
        public int Width;
        public int Count => Width * Width;

        public CityGrid(float halfSize)
        {
            Origin = new float2(-halfSize);
            Width = (int)math.ceil(2f * halfSize / CellSize);
        }

        public int2 Cell(float2 pos) =>
            FlowFieldUtility.WorldToCell(new float3(pos.x, 0, pos.y), Origin, CellSize, Width, Width);

        public float2 Center(int2 cell) =>
            FlowFieldUtility.CellToWorldCenter(cell, Origin, CellSize, 0).xz;

        // Follow the arrow toward the next cell's center, so agents can clear corners.
        public float2 Sample(NativeArray<float2> fields, int field, float2 pos)
        {
            int2 cell = Cell(pos);
            int i = FlowFieldUtility.CellToIndex(cell, Width);
            float2 arrow = fields[field * Count + i];
            if (math.lengthsq(arrow) < 0.01f)
                arrow = fields[i]; // field zero points out of blocked boundary cells
            if (math.lengthsq(arrow) < 0.01f)
                return float2.zero;

            return math.normalizesafe(Center(cell + (int2)math.round(arrow)) - pos);
        }

        // Segment vs expanded building rectangles (separating axes X, Z and segment normal).
        public static bool Blocked(float2 from, float2 to, float radius, ref CityObstaclesBlob city)
        {
            float2 mid = (from + to) * 0.5f;
            float2 half = (to - from) * 0.5f;
            float2 normal = new float2(-half.y, half.x);
            for (int i = 0; i < city.Rects.Length; i++)
            {
                var rect = city.Rects[i];
                float2 delta = mid - (rect.Min + rect.Max) * 0.5f;
                float2 extents = (rect.Max - rect.Min) * 0.5f + radius;
                if (math.any(math.abs(delta) > extents + math.abs(half))) continue;
                if (math.abs(math.dot(delta, normal)) <= math.dot(extents, math.abs(normal)))
                    return true;
            }
            return false;
        }
    }

    // Owned by CrowdLeaderAISystem. Only the resulting arrows are read by citizens.
    public struct CityFlowField
    {
        public CityGrid Grid;
        private FlowFieldSolver _solver;
        private NativeArray<int> _lastTargetCell;
        private BlobAssetReference<CityObstaclesBlob> _city;

        public void Prepare(CrowdConfig config, DynamicBuffer<CityFlowDirection> buffer)
        {
            var grid = new CityGrid(config.MapHalfSize);
            int length = grid.Count * CrowdConstants.MaxTeams * 2;
            if (_city == config.ObstaclesBlob && Grid.Origin.x == grid.Origin.x && buffer.Length == length)
                return;

            Dispose();
            Grid = grid;
            _city = config.ObstaclesBlob;
            buffer.ResizeUninitialized(length);
            _lastTargetCell = new NativeArray<int>(CrowdConstants.MaxTeams * 2, Allocator.Persistent);
            for (int i = 0; i < _lastTargetCell.Length; i++)
                _lastTargetCell[i] = -1;

            _solver = new FlowFieldSolver
            {
                GridWidth = grid.Width, GridHeight = grid.Width,
                WalkableCells = new NativeArray<byte>(grid.Count, Allocator.Persistent),
                BaseCosts = new NativeArray<byte>(grid.Count, Allocator.Persistent),
                NeighborMasks = new NativeArray<byte>(grid.Count, Allocator.Persistent),
                IntegrationCosts = new NativeArray<int>(grid.Count, Allocator.Persistent)
            };
            Scan(ref config.ObstaclesBlob.Value, buffer.Reinterpret<float2>().AsNativeArray());
        }

        private void Scan(ref CityObstaclesBlob city, NativeArray<float2> fields)
        {
            int width = Grid.Width;
            for (int i = 0; i < Grid.Count; i++)
            {
                float2 center = Grid.Center(new int2(i % width, i / width));
                if (!ObstacleMath.IsInsideAnyObstacle(center, 1.05f, ref city))
                {
                    _solver.WalkableCells[i] = 1;
                    _solver.BaseCosts[i] = 1;
                }
            }

            for (int i = 0; i < Grid.Count; i++)
            {
                int2 cell = new int2(i % width, i / width);
                byte mask = 0;
                fields[i] = float2.zero;
                for (int d = 0; d < 8; d++)
                {
                    int2 offset = FlowFieldUtility.GetDirectionOffset(d);
                    int2 next = cell + offset;
                    if (math.any(next < 0) || math.any(next >= width)) continue;
                    if (_solver.WalkableCells[FlowFieldUtility.CellToIndex(next, width)] == 0) continue;
                    if (_solver.WalkableCells[i] == 0)
                    {
                        // A collision can push a citizen into a cell whose center is inside a wall.
                        fields[i] = offset;
                        break;
                    }
                    if (d >= 4 && (_solver.WalkableCells[i + offset.x] == 0 ||
                                   _solver.WalkableCells[i + offset.y * width] == 0)) continue;
                    mask |= (byte)(1 << d);
                }
                _solver.NeighborMasks[i] = mask;
            }
        }

        public bool UpdateField(NativeArray<float2> fields, int field, float2 target)
        {
            int2 cell = Grid.Cell(target);
            int idx = FlowFieldUtility.CellToIndex(cell, Grid.Width);
            if (_solver.WalkableCells[idx] == 0)
                idx = _solver.FindNearestWalkableCell(cell);

            if (_lastTargetCell[field] != idx || _lastTargetCell[field] < 0)
            {
                var solver = _solver;
                solver.FlowDirections = fields.GetSubArray(field * Grid.Count, Grid.Count);
                if (idx >= 0)
                    solver.Build(idx);
                else
                    for (int i = 0; i < Grid.Count; i++) solver.FlowDirections[i] = float2.zero;
                _lastTargetCell[field] = idx;
            }
            return idx >= 0;
        }

        public void Dispose()
        {
            if (!_lastTargetCell.IsCreated) return;
            _lastTargetCell.Dispose();
            _solver.WalkableCells.Dispose();
            _solver.BaseCosts.Dispose();
            _solver.NeighborMasks.Dispose();
            _solver.IntegrationCosts.Dispose();
        }
    }
}
