using Unity.Collections;
using Unity.Mathematics;

namespace VisualProgramming
{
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

    public struct FlowQueueNode
    {
        public int CellIndex;
        public int Cost;
    }

    // Practice 6: reverse Dijkstra on a pre-scanned grid. Both scenes supply
    // their own costs and legal edges, and keep the resulting directions.
    public struct FlowFieldSolver
    {
        public int GridWidth;
        public int GridHeight;
        public NativeArray<byte> WalkableCells;
        public NativeArray<byte> BaseCosts;
        public NativeArray<byte> NeighborMasks;
        public NativeArray<int> IntegrationCosts;
        public NativeArray<float2> FlowDirections;

        public void Build(int targetIdx)
        {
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

                    int stepCost = (d < 4 ? 10 : 14) * BaseCosts[nIdx];
                    int newCost = current.Cost + stepCost;

                    if (newCost < IntegrationCosts[nIdx])
                    {
                        IntegrationCosts[nIdx] = newCost;

                        FlowDirections[nIdx] = math.normalize(-(float2)offset);

                        HeapPush(ref openHeap, new FlowQueueNode { CellIndex = nIdx, Cost = newCost });
                    }
                }
            }

            openHeap.Dispose();
        }

        public int FindNearestWalkableCell(int2 center)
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
