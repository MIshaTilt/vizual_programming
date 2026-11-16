using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(CombatAttackQuerySystem))]
    [UpdateBefore(typeof(HealthSystem))]
    [BurstCompile]
    public partial struct CombatDamageHandlerSystem : ISystem
    {
        private EntityQuery _attackersQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<DamageBufferHolder>();

            _attackersQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, AttackerData>()
                .WithDisabled<DeadTag>()
                .Build();

            state.RequireForUpdate(_attackersQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            NativeList<DamageEvent> damages = SystemAPI.GetSingleton<DamageBufferHolder>().Damages;
            if (!damages.IsCreated)
            {
                return;
            }

            ComponentLookup<HealthData> healthLookup = SystemAPI.GetComponentLookup<HealthData>(false);

            var job = new CombatDamageHandlerJob
            {
                Damages = damages,
                HealthLookup = healthLookup
            };

            state.Dependency = job.Schedule(state.Dependency);
        }
    }

    [BurstCompile]
    public struct CombatDamageHandlerJob : IJob
    {
        [NativeDisableContainerSafetyRestriction]
        public NativeList<DamageEvent> Damages;

        public ComponentLookup<HealthData> HealthLookup;

        [BurstCompile]
        public void Execute()
        {
            foreach (DamageEvent damage in Damages)
            {
                if (HealthLookup.TryGetRefRW(damage.DamageTarget, out RefRW<HealthData> health))
                {
                    health.ValueRW.Current = math.max(0f, health.ValueRO.Current - damage.Damage);
                }
            }

            Damages.Clear();
        }
    }
}
