using Unity.Entities;
using UnityEngine;

namespace CrowdCity
{
    [DisallowMultipleComponent]
    public class AnimationStateAuthoring : MonoBehaviour
    {
        public int InitialClipID = 0;
        public float InitialSpeed = 1f;

        public class Baker : Baker<AnimationStateAuthoring>
        {
            public override void Bake(AnimationStateAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, new AnimationState
                {
                    CurrentClipID = authoring.InitialClipID,
                    Time = 0f,
                    Speed = authoring.InitialSpeed
                });
            }
        }
    }
}
