using Unity.Entities;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using VisualProgramming;

namespace CrowdCity.Editor
{
    // Scene view only. Read the actual player field, without running a second pathfinder.
    public static class CrowdFlowFieldPreview
    {
        private const string MenuPath = "Tools/Crowd City/Show Player Flow Field";

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            bool show = !Menu.GetChecked(MenuPath);
            Menu.SetChecked(MenuPath, show);
            SceneView.duringSceneGui -= Draw;
            if (show) SceneView.duringSceneGui += Draw;
            SceneView.RepaintAll();
        }

        private static void Draw(SceneView view)
        {
            if (!EditorApplication.isPlaying || Event.current.type != EventType.Repaint) return;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;

            var em = world.EntityManager;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<CrowdConfig>());
            if (query.CalculateEntityCount() != 1) return;
            var entity = query.GetSingletonEntity();
            if (em.GetComponentData<MatchState>(entity).Phase != CrowdConstants.MatchPlaying) return;

            var grid = new CityGrid(query.GetSingleton<CrowdConfig>().MapHalfSize);
            var fields = em.GetBuffer<CityFlowDirection>(entity, true);
            int start = CrowdConstants.TeamPlayer * grid.Count;
            if (fields.Length < start + grid.Count) return;

            var team = em.GetBuffer<TeamStateElement>(entity, true)[CrowdConstants.TeamPlayer];
            if (team.IsAlive == 0) return;
            int2 center = grid.Cell(team.LeaderPos);
            using var scope = new Handles.DrawingScope(Color.cyan);
            Handles.DrawWireDisc(new Vector3(team.LeaderPos.x, 0.3f, team.LeaderPos.y), Vector3.up, 1f);
            for (int y = math.max(0, center.y - 12); y <= math.min(grid.Width - 1, center.y + 12); y++)
            for (int x = math.max(0, center.x - 12); x <= math.min(grid.Width - 1, center.x + 12); x++)
            {
                int2 cell = new int2(x, y);
                float2 arrow = fields[start + FlowFieldUtility.CellToIndex(cell, grid.Width)].Value;
                if (math.lengthsq(arrow) < 0.01f) continue;
                float2 p = grid.Center(cell);
                var dir = new Vector3(arrow.x, 0f, arrow.y);
                var tip = new Vector3(p.x, 0.3f, p.y) + dir * 0.55f;
                var side = Vector3.Cross(Vector3.up, dir) * 0.25f;
                Handles.DrawLine(tip - dir * 1.1f, tip);
                Handles.DrawLine(tip - dir * 0.35f + side, tip);
                Handles.DrawLine(tip - dir * 0.35f - side, tip);
            }
        }
    }
}
