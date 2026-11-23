using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Система состояния атаки (CapsuleAttackState) в ECS State Machine (слайды 6–8 методички 6).
    /// Поддерживает бой на близкой дистанции и переключает состояние обратно на Chase
    /// при отдалении цели (с гистерезисом +0.75м) либо на Rest при окончании выносливости.
    /// </summary>
    [UpdateAfter(typeof(CapsuleChaseStateSystem))]
    [UpdateBefore(typeof(CapsuleRestStateSystem))]
    [BurstCompile]
    public partial struct CapsuleAttackStateSystem : ISystem
    {
        private EntityQuery _attackQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<TargetTag>();

            _attackQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, AttackerData, CapsuleAttackState>()
                .WithAllRW<StaminaData>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_attackQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out Entity targetEntity))
            {
                return;
            }

            var job = new CapsuleAttackStateJob
            {
                ChaseStateLookup = SystemAPI.GetComponentLookup<CapsuleChaseState>(false),
                RestStateLookup = SystemAPI.GetComponentLookup<CapsuleRestState>(false),
                ExhaustedLookup = SystemAPI.GetComponentLookup<ExhaustedTag>(false),
                TransformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true),
                TargetEntity = targetEntity,
                DeltaTime = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.ScheduleParallel(_attackQuery, state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct CapsuleAttackStateJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public ComponentLookup<CapsuleChaseState> ChaseStateLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<CapsuleRestState> RestStateLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<ExhaustedTag> ExhaustedLookup;
        [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;

        public Entity TargetEntity;
        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            Entity entity,
            EnabledRefRW<CapsuleAttackState> attackState,
            ref StaminaData stamina,
            in LocalTransform transform,
            in AttackerData attacker)
        {
            stamina.Current -= stamina.DrainRate * 0.5f * DeltaTime;

            if (stamina.Current <= 0f)
            {
                stamina.Current = 0f;
                if (RestStateLookup.HasComponent(entity))
                {
                    var restState = RestStateLookup.GetEnabledRefRW<CapsuleRestState>(entity);
                    StateMachineUtility.SwitchState(attackState, restState);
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

                if (distance > attacker.AttackRange + 0.75f && ChaseStateLookup.HasComponent(entity))
                {
                    var chaseState = ChaseStateLookup.GetEnabledRefRW<CapsuleChaseState>(entity);
                    StateMachineUtility.SwitchState(attackState, chaseState);
                }
            }
        }
    }
}
