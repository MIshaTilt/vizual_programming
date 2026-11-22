using UnityEngine;
using Unity.Entities;
using Unity.Mathematics;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Авторинг-компонент, запекающий синглтоны для обмена данными между миром GameObject и миром Entity.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameBridgeSingletonsAuthoring : MonoBehaviour
    {
        public class GameBridgeSingletonsBaker : Baker<GameBridgeSingletonsAuthoring>
        {
            public override void Bake(GameBridgeSingletonsAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.None);

                AddComponent(entity, new TargetInputData
                {
                    MovementDirection = float3.zero,
                    IsManualControlActive = false,
                    TriggerDashBoost = false
                });

                AddComponent(entity, new CapsulesDestroyedStats
                {
                    TotalDestroyed = 0
                });

                AddComponent(entity, new GameTelemetrySingleton
                {
                    NearestCapsuleDistance = -1f
                });
            }
        }
    }
}
