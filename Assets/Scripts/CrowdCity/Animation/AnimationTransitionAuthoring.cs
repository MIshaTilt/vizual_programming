using Unity.Entities;
using UnityEngine;

namespace CrowdCity
{
    [DisallowMultipleComponent]
    public class AnimationTransitionAuthoring : MonoBehaviour
    {
        public class Baker : Baker<AnimationTransitionAuthoring>
        {
            public override void Bake(AnimationTransitionAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new AnimationTransition
                {
                    TargetClipID = 0,
                    TargetTime = 0f,
                    Duration = 0.25f,
                    Elapsed = 0f,
                    Active = 0,
                    NeedsStart = 0
                });
            }
        }
    }
}
