using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Система состояния преследования (CapsuleChaseState) в ECS State Machine (слайды 6–8 методички 6).
    /// Расходует выносливость во время преследования и переключает состояние на Rest (при истощении)
    /// либо на Attack (при входе в радиус атаки цели).
    /// </summary>
    [UpdateAfter(typeof(FlowFieldPathfindingSystem))]
    [UpdateBefore(typeof(CapsuleAttackStateSystem))]
    [BurstCompile]
    public partial struct CapsuleChaseStateSystem : ISystem
    {
        private EntityQuery _chaseQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TargetTag>();

            _chaseQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, AttackerData, CapsuleChaseState>()
                .WithAllRW<StaminaData>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_chaseQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out Entity targetEntity))
            {
                return;
            }

            var job = new CapsuleChaseStateJob
            {
                AttackStateLookup = SystemAPI.GetComponentLookup<CapsuleAttackState>(false),
                RestStateLookup = SystemAPI.GetComponentLookup<CapsuleRestState>(false),
                ExhaustedLookup = SystemAPI.GetComponentLookup<ExhaustedTag>(false),
                TransformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true),
                TargetEntity = targetEntity,
                DeltaTime = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.ScheduleParallel(_chaseQuery, state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct CapsuleChaseStateJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public ComponentLookup<CapsuleAttackState> AttackStateLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<CapsuleRestState> RestStateLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<ExhaustedTag> ExhaustedLookup;
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;

        public Entity TargetEntity;
        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            Entity entity,
            EnabledRefRW<CapsuleChaseState> chaseState,
            ref StaminaData stamina,
            in LocalTransform transform,
            in AttackerData attacker)
        {
            stamina.Current -= stamina.DrainRate * DeltaTime;

            if (stamina.Current <= 0f)
            {
                stamina.Current = 0f;
                if (RestStateLookup.HasComponent(entity))
                {
                    var restState = RestStateLookup.GetEnabledRefRW<CapsuleRestState>(entity);
                    StateMachineUtility.SwitchState(chaseState, restState);
                }
                if (ExhaustedLookup.HasComponent(entity))
                {
                    ExhaustedLookup.SetComponentEnabled(entity, true);
                }
                return;
            }

            if (TransformLookup.TryGetComponent(TargetEntity, out LocalTransform targetTransform))
            {
                float3 targetPos = targetTransform.Position;
                targetPos.y = transform.Position.y;
                float distance = math.distance(transform.Position, targetPos);

                if (distance <= attacker.AttackRange && AttackStateLookup.HasComponent(entity))
                {
                    var attackState = AttackStateLookup.GetEnabledRefRW<CapsuleAttackState>(entity);
                    StateMachineUtility.SwitchState(chaseState, attackState);
                }
            }
        }
    }
}
