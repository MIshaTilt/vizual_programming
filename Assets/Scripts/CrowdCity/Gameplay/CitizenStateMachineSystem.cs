using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using VisualProgramming;

namespace CrowdCity
{
    public struct CitizenWanderState : IComponentData, IEnableableComponent, IStateTag { }
    public struct CitizenFollowState : IComponentData, IEnableableComponent, IStateTag { }
    public struct CitizenFightState : IComponentData, IEnableableComponent, IStateTag { }

    // Frame-local motion proposal, committed once after the active state runs.
    public struct CitizenMotion : IComponentData
    {
        public float2 Position;
        public float2 Separation;
        public float2 Depenetration;
        public float2 FaceDir;
        public int Clip;
        public float AnimSpeed;
    }

    [UpdateAfter(typeof(CrowdSpatialGridAndConversionSystem))]
    [BurstCompile]
    public partial struct CitizenStateMachineSystem : ISystem
    {
        private EntityQuery _citizensQuery;
        private EntityQuery _slotCompactQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CrowdConfig>();
            state.RequireForUpdate<MatchState>();
            state.RequireForUpdate<SpatialGridHolder>();

            _citizensQuery = SystemAPI.QueryBuilder()
                .WithAll<LocalTransform>()
                .WithAllRW<CitizenData, CitizenMotion>()
                .Build();

            _slotCompactQuery = SystemAPI.QueryBuilder()
                .WithAllRW<CitizenData>()
                .Build();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (_citizensQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            var gridHolder = SystemAPI.GetSingleton<SpatialGridHolder>();
            if (!gridHolder.Grid.IsCreated)
            {
                return;
            }

            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            var matchState = SystemAPI.GetComponent<MatchState>(singleton);
            var config = SystemAPI.GetSingleton<CrowdConfig>();

            if (matchState.Phase == CrowdConstants.MatchPlaying)
            {
                var teams = SystemAPI.GetBuffer<TeamStateElement>(singleton);
                var teamCounts = new NativeArray<int>(CrowdConstants.MaxTeams, Allocator.TempJob);
                for (int i = 0; i < teams.Length; i++)
                    teamCounts[i] = teams[i].MemberCount;

                int maxSlots = math.max(128, matchState.TotalActiveCitizens + 16);
                var slotUsed = new NativeArray<byte>(CrowdConstants.MaxTeams * maxSlots, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                var nextFree = new NativeArray<int>(CrowdConstants.MaxTeams, Allocator.TempJob, NativeArrayOptions.ClearMemory);

                var markJob = new MarkValidSlotsJob
                {
                    TeamCounts = teamCounts,
                    SlotUsed = slotUsed,
                    MaxSlots = maxSlots
                };
                state.Dependency = markJob.Schedule(_slotCompactQuery, state.Dependency);

                var assignJob = new AssignOverflowSlotsJob
                {
                    SlotUsed = slotUsed,
                    NextFree = nextFree,
                    MaxSlots = maxSlots
                };
                state.Dependency = assignJob.Schedule(_slotCompactQuery, state.Dependency);

                state.Dependency = teamCounts.Dispose(state.Dependency);
                state.Dependency = slotUsed.Dispose(state.Dependency);
                state.Dependency = nextFree.Dispose(state.Dependency);
            }

            state.Dependency = new CitizenTransitionJob().ScheduleParallel(state.Dependency);
            var job = new CitizenSeparationJob
            {
                Grid = gridHolder.Grid,
                SeparationRadius = config.SeparationRadius,
                FormationSpacing = config.FormationSpacing,
                DeltaTime = math.min(SystemAPI.Time.DeltaTime, 0.05f)
            };
            state.Dependency = job.ScheduleParallel(_citizensQuery, state.Dependency);
        }
    }

    // Read all three enable bits, including the two disabled ones. Conversions
    // and fight timers have already been applied for this frame.
    [BurstCompile, WithOptions(EntityQueryOptions.IgnoreComponentEnabledState)]
    public partial struct CitizenTransitionJob : IJobEntity
    {
        public void Execute(in CitizenData citizen, EnabledRefRW<CitizenWanderState> wander,
            EnabledRefRW<CitizenFollowState> follow, EnabledRefRW<CitizenFightState> fight)
        {
            if (citizen.TeamId == CrowdConstants.TeamNeutral)
            {
                if (follow.ValueRO) StateMachineUtility.SwitchState(follow, wander);
                if (fight.ValueRO) StateMachineUtility.SwitchState(fight, wander);
            }
            else if (citizen.FightTimer > 0f)
            {
                if (follow.ValueRO) StateMachineUtility.SwitchState(follow, fight);
                if (wander.ValueRO) StateMachineUtility.SwitchState(wander, fight);
            }
            else
            {
                if (wander.ValueRO) StateMachineUtility.SwitchState(wander, follow);
                if (fight.ValueRO) StateMachineUtility.SwitchState(fight, follow);
            }
        }
    }

    [BurstCompile]
    public partial struct MarkValidSlotsJob : IJobEntity
    {
        [ReadOnly] public NativeArray<int> TeamCounts;
        public NativeArray<byte> SlotUsed;
        public int MaxSlots;

        [BurstCompile]
        public void Execute(ref CitizenData citizen)
        {
            byte teamId = citizen.TeamId;
            if (teamId == CrowdConstants.TeamNeutral || teamId >= CrowdConstants.MaxTeams)
            {
                return;
            }

            int count = TeamCounts[teamId];
            int slot = citizen.FormationSlot;
            if (slot < count && slot < MaxSlots)
            {
                int idx = teamId * MaxSlots + slot;
                if (SlotUsed[idx] == 0)
                {
                    SlotUsed[idx] = 1;
                    return;
                }
            }

            citizen.FormationSlot = ushort.MaxValue;
        }
    }

    [BurstCompile]
    public partial struct AssignOverflowSlotsJob : IJobEntity
    {
        public NativeArray<byte> SlotUsed;
        public NativeArray<int> NextFree;
        public int MaxSlots;

        [BurstCompile]
        public void Execute(ref CitizenData citizen)
        {
            byte teamId = citizen.TeamId;
            if (teamId == CrowdConstants.TeamNeutral || teamId >= CrowdConstants.MaxTeams || citizen.FormationSlot != ushort.MaxValue)
            {
                return;
            }

            int baseIdx = teamId * MaxSlots;
            int s = NextFree[teamId];
            while (s < MaxSlots && SlotUsed[baseIdx + s] != 0)
            {
                s++;
            }

            if (s < MaxSlots)
            {
                SlotUsed[baseIdx + s] = 1;
                citizen.FormationSlot = (ushort)s;
                NextFree[teamId] = s + 1;
            }
            else
            {
                citizen.FormationSlot = (ushort)math.max(0, MaxSlots - 1);
            }
        }
    }

    [BurstCompile]
    public partial struct CitizenSeparationJob : IJobEntity
    {
        private const int MaxNeighborChecks = 48;

        [ReadOnly] public NativeParallelMultiHashMap<int2, SpatialAgent> Grid;
        public float SeparationRadius;
        public float FormationSpacing;
        public float DeltaTime;

        public void Execute(Entity entity, in LocalTransform transform, ref CitizenData citizen, ref CitizenMotion motion)
        {
            if (citizen.ConvertCooldown > 0f)
            {
                citizen.ConvertCooldown = math.max(0f, citizen.ConvertCooldown - DeltaTime);
            }

            float2 pos = new float2(transform.Position.x, transform.Position.z);
            int2 myCell = ObstacleMath.GetCell(pos);

            // Boundary-aware symmetric local separation: always scan own cell (0,0) first,
            // then only neighboring cells within sepRadius of cell borders (at most 4 cells).
            float spacing = FormationSpacing > 0.1f ? FormationSpacing : 0.56f;
            float sepRadius = math.max(SeparationRadius, spacing * 1.55f);
            float minBodyDist = math.min(0.70f, spacing * 1.25f);
            float2 localPos = pos - (float2)myCell * CrowdConstants.SpatialCellSize;

            int dxMin = localPos.x < sepRadius ? -1 : 0;
            int dxMax = localPos.x > CrowdConstants.SpatialCellSize - sepRadius ? 1 : 0;
            int dzMin = localPos.y < sepRadius ? -1 : 0;
            int dzMax = localPos.y > CrowdConstants.SpatialCellSize - sepRadius ? 1 : 0;

            float2 sepForce = float2.zero;
            float2 depenetration = float2.zero;
            int neighborChecks = 0;

            AccumulateCellSeparation(myCell, entity, pos, sepRadius, minBodyDist, ref sepForce, ref depenetration, ref neighborChecks);
            for (int dx = dxMin; dx <= dxMax && neighborChecks < MaxNeighborChecks; dx++)
            {
                for (int dz = dzMin; dz <= dzMax && neighborChecks < MaxNeighborChecks; dz++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }
                    AccumulateCellSeparation(myCell + new int2(dx, dz), entity, pos, sepRadius, minBodyDist, ref sepForce, ref depenetration, ref neighborChecks);
                }
            }

            float2 sepVel = sepForce * 4.8f;
            float sepLenSq = math.lengthsq(sepVel);
            if (sepLenSq > 5.5f * 5.5f)
            {
                sepVel *= 5.5f / math.sqrt(sepLenSq);
            }

            float depLenSq = math.lengthsq(depenetration);
            if (depLenSq > 0.18f * 0.18f)
            {
                depenetration *= 0.18f / math.sqrt(depLenSq);
            }

            motion = new CitizenMotion
            {
                Position = pos, Separation = sepVel, Depenetration = depenetration,
                Clip = CrowdConstants.ClipIdle, AnimSpeed = 1f
            };
        }

        private void AccumulateCellSeparation(
            int2 cell,
            Entity selfEntity,
            float2 pos,
            float sepRadius,
            float minBodyDist,
            ref float2 sepForce,
            ref float2 depenetration,
            ref int neighborChecks)
        {
            if (!Grid.TryGetFirstValue(cell, out SpatialAgent other, out var it))
            {
                return;
            }

            float sepSq = sepRadius * sepRadius;
            do
            {
                if (other.Entity == selfEntity)
                {
                    continue;
                }

                float2 away = pos - other.Pos;
                float dSq = math.lengthsq(away);
                if (dSq < sepSq)
                {
                    if (dSq > 1e-5f)
                    {
                        float d = math.sqrt(dSq);
                        float2 dir = away / d;
                        sepForce += dir * ((sepRadius - d) / sepRadius);
                        if (d < minBodyDist)
                        {
                            depenetration += dir * ((minBodyDist - d) * 0.35f);
                        }
                    }
                    else
                    {
                        float ang = (selfEntity.Index * 1.6180339f) % 6.283185f;
                        float2 dir = new float2(math.cos(ang), math.sin(ang));
                        sepForce += dir * 0.6f;
                        depenetration += dir * (minBodyDist * 0.15f);
                    }
                }

                neighborChecks++;
                if (neighborChecks >= MaxNeighborChecks)
                {
                    break;
                }
            }
            while (Grid.TryGetNextValue(out other, ref it));
        }
    }
}
