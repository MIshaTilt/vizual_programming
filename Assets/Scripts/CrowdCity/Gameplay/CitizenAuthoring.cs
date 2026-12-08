using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CrowdCity
{
    [DisallowMultipleComponent]
    public class CitizenAuthoring : MonoBehaviour
    {
        public float BaseSpeed = 8.5f;

        public class CitizenBaker : Baker<CitizenAuthoring>
        {
            public override void Bake(CitizenAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                Entity meshEntity = Entity.Null;

                var smr = authoring.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null)
                {
                    meshEntity = GetEntity(smr.gameObject, TransformUsageFlags.Renderable);
                }

                AddComponent(entity, new CitizenData
                {
                    TeamId = CrowdConstants.TeamNeutral,
                    MeshEntity = meshEntity,
                    ConvertCooldown = 0f,
                    WanderTimer = 0f,
                    WanderDir = new float2(0f, 1f),
                    BaseSpeed = authoring.BaseSpeed,
                    AnimPhaseOffset = 0f,
                    CurrentAnimIntent = CrowdConstants.ClipIdle
                });
            }
        }
    }
}
