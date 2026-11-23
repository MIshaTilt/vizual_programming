using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Система состояния отдыха (CapsuleRestState) в ECS State Machine (слайды 6–8 методички 6).
    /// Восстанавливает выносливость остановленной капсулы и возвращает её в состояние Chase при полном заряде.
    /// </summary>
    [UpdateAfter(typeof(CapsuleAttackStateSystem))]
    [UpdateBefore(typeof(MovementSystem))]
    [BurstCompile]
    public partial struct CapsuleRestStateSystem : ISystem
    {
        private EntityQuery _restQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _restQuery = SystemAPI.QueryBuilder()
                .WithAll<CapsuleRestState>()
                .WithAllRW<StaminaData>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_restQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new CapsuleRestStateJob
            {
                ChaseStateLookup = SystemAPI.GetComponentLookup<CapsuleChaseState>(false),
                ExhaustedLookup = SystemAPI.GetComponentLookup<ExhaustedTag>(false),
                DeltaTime = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.ScheduleParallel(_restQuery, state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct CapsuleRestStateJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public ComponentLookup<CapsuleChaseState> ChaseStateLookup;
        [NativeDisableParallelForRestriction] public ComponentLookup<ExhaustedTag> ExhaustedLookup;

        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            Entity entity,
            EnabledRefRW<CapsuleRestState> restState,
            ref StaminaData stamina)
        {
            stamina.Current += stamina.RecoveryRate * DeltaTime;

            if (stamina.Current >= stamina.Max)
            {
                stamina.Current = stamina.Max;
                if (ChaseStateLookup.HasComponent(entity))
                {
                    var chaseState = ChaseStateLookup.GetEnabledRefRW<CapsuleChaseState>(entity);
                    StateMachineUtility.SwitchState(restState, chaseState);
                }
                if (ExhaustedLookup.HasComponent(entity))
                {
                    ExhaustedLookup.SetComponentEnabled(entity, false);
                }
            }
        }
    }
}
