using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using UnityEngine;

namespace CrowdCity
{
    [DisallowMultipleComponent]
    public class CitizenMeshColorAuthoring : MonoBehaviour
    {
        public Color InitialColor = new Color(0.84f, 0.85f, 0.88f, 1f);

        public class CitizenMeshColorBaker : Baker<CitizenMeshColorAuthoring>
        {
            public override void Bake(CitizenMeshColorAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Renderable);
                AddComponent(entity, new URPMaterialPropertyBaseColor
                {
                    Value = new float4(
                        authoring.InitialColor.r,
                        authoring.InitialColor.g,
                        authoring.InitialColor.b,
                        authoring.InitialColor.a)
                });
            }
        }
    }
}
