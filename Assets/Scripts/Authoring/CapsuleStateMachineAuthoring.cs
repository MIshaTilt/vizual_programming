using UnityEngine;
using Unity.Entities;

namespace VisualProgramming.Capsules
{
    [DisallowMultipleComponent]
    public class CapsuleStateMachineAuthoring : MonoBehaviour
    {
        public class CapsuleStateMachineBaker : Baker<CapsuleStateMachineAuthoring>
        {
            public override void Bake(CapsuleStateMachineAuthoring authoring)
            {
                Entity entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new CapsuleChaseState());
                AddComponent(entity, new CapsuleAttackState());
                AddComponent(entity, new CapsuleRestState());

                SetComponentEnabled<CapsuleChaseState>(entity, true);
                SetComponentEnabled<CapsuleAttackState>(entity, false);
                SetComponentEnabled<CapsuleRestState>(entity, false);
            }
        }
    }
}
