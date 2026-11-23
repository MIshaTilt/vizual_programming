using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(StaminaSystem))]
    [BurstCompile]
    public partial struct CombatAttackQuerySystem : ISystem
    {
        private EntityQuery _attackersQuery;
        private NativeList<DamageEvent> _runtimeDamages;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<DamageBufferHolder>();

            _attackersQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform, AttackerData>()
                .WithDisabled<DeadTag>()
                .Build();

            _runtimeDamages = new NativeList<DamageEvent>(1024, Allocator.Persistent);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ref var holder = ref SystemAPI.GetSingletonRW<DamageBufferHolder>().ValueRW;
            holder.Damages = _runtimeDamages;

            if (_attackersQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            int requiredCapacity = _attackersQuery.CalculateEntityCount() * 2 + 64;
            if (_runtimeDamages.Capacity < requiredCapacity)
            {
                state.Dependency.Complete();
                _runtimeDamages.Capacity = math.max(1024, requiredCapacity * 2);
                holder.Damages = _runtimeDamages;
            }

            ComponentLookup<LocalTransform> transformLookup = SystemAPI.GetComponentLookup<LocalTransform>(true);
            ComponentLookup<CapsuleAttackState> attackStateLookup = SystemAPI.GetComponentLookup<CapsuleAttackState>(true);

            var job = new CombatAttackQueryJob
            {
                Damages = holder.Damages.AsParallelWriter(),
                TransformLookup = transformLookup,
                AttackStateLookup = attackStateLookup,
                DeltaTime = SystemAPI.Time.DeltaTime
            };

            state.Dependency = job.ScheduleParallel(_attackersQuery, state.Dependency);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_runtimeDamages.IsCreated)
            {
                _runtimeDamages.Dispose();
            }
        }
    }

    [BurstCompile]
    public partial struct CombatAttackQueryJob : IJobEntity
    {
        [NativeDisableContainerSafetyRestriction]
        public NativeList<DamageEvent>.ParallelWriter Damages;

        [ReadOnly]
        public ComponentLookup<LocalTransform> TransformLookup;

        [ReadOnly]
        public ComponentLookup<CapsuleAttackState> AttackStateLookup;

        public float DeltaTime;

        [BurstCompile]
        public void Execute(Entity entity, in LocalTransform transform, in AttackerData attacker)
        {
            if (attacker.CurrentTarget == Entity.Null || !TransformLookup.HasComponent(attacker.CurrentTarget))
            {
                return;
            }

            float3 myPos = transform.Position;
            float3 targetPos = TransformLookup[attacker.CurrentTarget].Position;
            targetPos.y = myPos.y;

            float distance = math.distance(myPos, targetPos);

            bool canAttack = !AttackStateLookup.HasComponent(entity) || AttackStateLookup.IsComponentEnabled(entity);
            if (canAttack && distance <= attacker.AttackRange)
            {
                Damages.AddNoResize(new DamageEvent
                {
                    DamageTarget = attacker.CurrentTarget,
                    Damage = attacker.DamagePerSecond * DeltaTime
                });
            }

            if (distance <= 5.0f)
            {
                Damages.AddNoResize(new DamageEvent
                {
                    DamageTarget = entity,
                    Damage = 18.0f * DeltaTime
                });
            }
        }
    }
}
