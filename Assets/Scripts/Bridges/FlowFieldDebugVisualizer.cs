using UnityEngine;
using Unity.Entities;
using Unity.Mathematics;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Визуализатор навигационной сетки Flow Field и векторов направлений в окне Scene View (через Gizmos).
    /// </summary>
    public class FlowFieldDebugVisualizer : MonoBehaviour
    {
        [SerializeField] private bool _drawFlowArrows = true;
        [SerializeField] private bool _drawObstacleAndSwampCells = true;

        private World _world;
        private EntityManager _entityManager;
        private EntityQuery _flowQuery;
        private bool _queryReady;

        private void EnsureQueryReady()
        {
            World defaultWorld = World.DefaultGameObjectInjectionWorld;
            if (defaultWorld == null || !defaultWorld.IsCreated)
            {
                _queryReady = false;
                _world = null;
                return;
            }

            if (_world != defaultWorld || !_queryReady)
            {
                _world = defaultWorld;
                _entityManager = _world.EntityManager;
                _flowQuery = _entityManager.CreateEntityQuery(ComponentType.ReadOnly<FlowFieldSingleton>());
                _queryReady = true;
            }
        }

        private void OnDrawGizmos()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            EnsureQueryReady();
            if (!_queryReady || _world == null || !_world.IsCreated || _flowQuery.CalculateEntityCount() != 1)
            {
                return;
            }

            _entityManager.CompleteAllTrackedJobs();
            FlowFieldSingleton flow = _entityManager.GetComponentData<FlowFieldSingleton>(_flowQuery.GetSingletonEntity());
            if (!flow.IsReady || !flow.FlowDirections.IsCreated || !flow.WalkableCells.IsCreated || !flow.BaseCosts.IsCreated)
            {
                return;
            }

            int width = flow.GridWidth;
            int height = flow.GridHeight;
            float cellSize = flow.CellSize;
            float2 origin = flow.GridOrigin;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = y * width + x;
                    float3 center = FlowFieldUtility.CellToWorldCenter(new int2(x, y), origin, cellSize, 0.15f);

                    if (flow.WalkableCells[idx] == 0)
                    {
                        if (_drawObstacleAndSwampCells)
                        {
                            Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.65f);
                            Gizmos.DrawWireCube(center + new float3(0f, 0.35f, 0f), new Vector3(cellSize * 0.9f, 0.25f, cellSize * 0.9f));
                        }
                        continue;
                    }

                    if (_drawObstacleAndSwampCells && flow.BaseCosts[idx] > 1)
                    {
                        Gizmos.color = new Color(0.85f, 0.25f, 1f, 0.7f);
                        Gizmos.DrawWireCube(center, new Vector3(cellSize * 0.9f, 0.05f, cellSize * 0.9f));
                    }

                    if (_drawFlowArrows)
                    {
                        float2 dir = flow.FlowDirections[idx];
                        if (math.lengthsq(dir) > 0.001f)
                        {
                            Gizmos.color = idx == flow.TargetCellIndex
                                ? Color.yellow
                                : new Color(0.2f, 0.9f, 1f, 0.65f);
                            Vector3 dir3 = new Vector3(dir.x, 0f, dir.y) * (cellSize * 0.42f);
                            Gizmos.DrawRay(center, dir3);
                        }
                    }
                }
            }
        }
    }
}
