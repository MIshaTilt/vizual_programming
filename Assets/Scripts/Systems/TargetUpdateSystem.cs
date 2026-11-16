using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateBefore(typeof(MovementSystem))]
    [BurstCompile]
    public partial struct TargetUpdateSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TargetTag>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out Entity targetEntity))
            {
                return;
            }

            ComponentLookup<LocalTransform> transformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true);

            var selectTargetJob = new SelectTargetJob
            {
                Target = targetEntity,
                TransformLookup = transformLookup
            };
            state.Dependency = selectTargetJob.ScheduleParallel(state.Dependency);

            var assignAttackTargetJob = new AssignAttackTargetJob
            {
                Target = targetEntity
            };
            state.Dependency = assignAttackTargetJob.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct SelectTargetJob : IJobEntity
    {
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;
        public Entity Target;

        [BurstCompile]
        public void Execute(ref MoveData move)
        {
            if (TransformLookup.HasComponent(Target))
            {
                move.TargetPosition = TransformLookup[Target].Position;
            }
        }
    }

    [BurstCompile]
    public partial struct AssignAttackTargetJob : IJobEntity
    {
        public Entity Target;

        [BurstCompile]
        public void Execute(ref AttackerData attacker)
        {
            attacker.CurrentTarget = Target;
        }
    }
}
