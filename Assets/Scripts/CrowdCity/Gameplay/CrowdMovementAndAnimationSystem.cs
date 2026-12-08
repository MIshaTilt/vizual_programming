using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace CrowdCity
{
    [UpdateAfter(typeof(CrowdSpatialGridAndConversionSystem))]
    [BurstCompile]
    public partial struct CrowdMovementAndAnimationSystem : ISystem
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
                .WithAllRW<LocalTransform, CitizenData>()
                .WithAllRW<AnimationState, AnimationTransition>()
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
            var teamsBuffer = SystemAPI.GetBuffer<TeamStateElement>(singleton);

            var teamPositions = new NativeArray<float2>(CrowdConstants.MaxTeams, Allocator.TempJob);
            var teamVelocities = new NativeArray<float2>(CrowdConstants.MaxTeams, Allocator.TempJob);
            var teamAlive = new NativeArray<byte>(CrowdConstants.MaxTeams, Allocator.TempJob);
            var teamCounts = new NativeArray<int>(CrowdConstants.MaxTeams, Allocator.TempJob);
            var teamMoving = new NativeArray<byte>(CrowdConstants.MaxTeams, Allocator.TempJob);

            for (int i = 0; i < CrowdConstants.MaxTeams && i < teamsBuffer.Length; i++)
            {
                var t = teamsBuffer[i];
                teamPositions[i] = t.LeaderPos;
                teamVelocities[i] = matchState.Phase == CrowdConstants.MatchPlaying ? t.LeaderVelocity : float2.zero;
                teamAlive[i] = t.IsAlive;
                teamCounts[i] = t.MemberCount;
                teamMoving[i] = (byte)(math.lengthsq(t.MoveDir) > 0.01f ? 1 : 0);
            }

            if (matchState.Phase == CrowdConstants.MatchPlaying)
            {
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

                state.Dependency = slotUsed.Dispose(state.Dependency);
                state.Dependency = nextFree.Dispose(state.Dependency);
            }

            float dt = math.min(SystemAPI.Time.DeltaTime, 0.05f);
            var moveJob = new CrowdMoveAndAnimateJob
            {
                Grid = gridHolder.Grid,
                ObstaclesBlob = config.ObstaclesBlob,
                TeamPositions = teamPositions,
                TeamVelocities = teamVelocities,
                TeamAlive = teamAlive,
                TeamCounts = teamCounts,
                TeamMoving = teamMoving,
                MatchPhase = matchState.Phase,
                WinnerTeamId = matchState.WinnerTeamId,
                MapHalfSize = config.MapHalfSize,
                SeparationRadius = config.SeparationRadius,
                FormationSpacing = config.FormationSpacing,
                NeutralWalkSpeed = config.NeutralWalkSpeed,
                DeltaTime = dt
            };

            state.Dependency = moveJob.ScheduleParallel(_citizensQuery, state.Dependency);
            state.Dependency = teamPositions.Dispose(state.Dependency);
            state.Dependency = teamVelocities.Dispose(state.Dependency);
            state.Dependency = teamAlive.Dispose(state.Dependency);
            state.Dependency = teamCounts.Dispose(state.Dependency);
            state.Dependency = teamMoving.Dispose(state.Dependency);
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
    public partial struct CrowdMoveAndAnimateJob : IJobEntity
    {
        private const int MaxNeighborChecks = 48;

        [ReadOnly] public NativeParallelMultiHashMap<int2, SpatialAgent> Grid;
        [ReadOnly] public BlobAssetReference<CityObstaclesBlob> ObstaclesBlob;
        [ReadOnly] public NativeArray<float2> TeamPositions;
        [ReadOnly] public NativeArray<float2> TeamVelocities;
        [ReadOnly] public NativeArray<byte> TeamAlive;
        [ReadOnly] public NativeArray<int> TeamCounts;
        [ReadOnly] public NativeArray<byte> TeamMoving;

        public byte MatchPhase;
        public byte WinnerTeamId;
        public float MapHalfSize;
        public float SeparationRadius;
        public float FormationSpacing;
        public float NeutralWalkSpeed;
        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            Entity entity,
            ref LocalTransform transform,
            ref CitizenData citizen,
            ref AnimationState animState,
            ref AnimationTransition animTransition)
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

            float2 faceDir = float2.zero;
            int desiredClip = CrowdConstants.ClipIdle;
            float desiredAnimSpeed = 1f;
            ref var obstacles = ref ObstaclesBlob.Value;

            if (MatchPhase == CrowdConstants.MatchPlaying)
            {
                if (citizen.TeamId == CrowdConstants.TeamNeutral)
                {
                    citizen.WanderTimer -= DeltaTime;
                    if (citizen.WanderTimer <= 0f)
                    {
                        citizen.WanderTimer = 2.0f + ((entity.Index % 17) * 0.15f);
                        float turnAngle = ((entity.Index * 0.754f + citizen.AnimPhaseOffset * 3.1f) % 2.4f) - 1.2f;
                        float s = math.sin(turnAngle);
                        float c = math.cos(turnAngle);
                        float2 d = citizen.WanderDir;
                        citizen.WanderDir = math.normalizesafe(new float2(d.x * c - d.y * s, d.x * s + d.y * c), new float2(0f, 1f));
                    }

                    float2 desiredVel = citizen.WanderDir * NeutralWalkSpeed + sepVel * 0.55f;
                    faceDir = StepNeutralWander(desiredVel, depenetration * 0.5f, ref pos, ref citizen, ref obstacles);
                    desiredClip = CrowdConstants.ClipWalk;
                    desiredAnimSpeed = 1.0f;
                }
                else if (citizen.FightTimer > 0f)
                {
                    // Active 0.5s brawl: square up face-to-face around clash point & punch energetically
                    float2 toClash = citizen.FightFocusPos - pos;
                    float dist = math.length(toClash);
                    float2 dir = dist > 0.01f ? toClash / dist : new float2(0f, 1f);
                    float2 perp = new float2(-dir.y, dir.x);

                    float pulse = math.sin(citizen.FightTimer * 36f + entity.Index * 1.7f);
                    float targetStandoff = 0.50f + pulse * 0.16f;
                    float2 targetPos = citizen.FightFocusPos - dir * targetStandoff + perp * (math.cos(citizen.FightTimer * 28f + entity.Index) * 0.22f);
                    float2 desiredVel = (targetPos - pos) * 8.0f + sepVel * 0.4f;

                    float maxBrawlSpeed = citizen.BaseSpeed * 0.85f;
                    float dvSq = math.lengthsq(desiredVel);
                    if (dvSq > maxBrawlSpeed * maxBrawlSpeed)
                    {
                        desiredVel *= maxBrawlSpeed / math.sqrt(dvSq);
                    }

                    citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 16f));
                    pos += citizen.Velocity * DeltaTime + depenetration * 0.6f;
                    ObstacleMath.ResolveObstacles(ref pos, 0.40f, MapHalfSize, ref obstacles);

                    faceDir = dir;
                    desiredClip = CrowdConstants.ClipFight;
                    desiredAnimSpeed = 1.25f;
                }
                else
                {
                    byte teamId = citizen.TeamId;
                    float2 leaderPos = TeamPositions[teamId];
                    float2 leaderVel = TeamVelocities[teamId];

                    float2 slotTarget = leaderPos + CrowdFormationMath.GetFormationOffset(citizen.FormationSlot, entity.Index, spacing);
                    ObstacleMath.ResolveObstacles(ref slotTarget, 0.45f, MapHalfSize, ref obstacles);

                    float2 toSlot = slotTarget - pos;
                    float distToSlot = math.length(toSlot);
                    float2 desiredVel = leaderVel + toSlot * 4.2f + sepVel;

                    if (math.lengthsq(leaderVel) < 0.04f && distToSlot < 0.14f && math.lengthsq(sepVel) < 0.09f)
                    {
                        desiredVel = float2.zero;
                    }

                    float maxSpeed = citizen.BaseSpeed * 1.48f;
                    float dvSq = math.lengthsq(desiredVel);
                    if (dvSq > maxSpeed * maxSpeed)
                    {
                        desiredVel *= maxSpeed / math.sqrt(dvSq);
                    }

                    citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 11f));

                    pos += citizen.Velocity * DeltaTime + depenetration;
                    ObstacleMath.ResolveObstacles(ref pos, 0.40f, MapHalfSize, ref obstacles);

                    faceDir = (math.lengthsq(leaderVel) > 1.0f && distToSlot < 3.5f)
                        ? (citizen.Velocity * 0.65f + leaderVel * 0.35f)
                        : citizen.Velocity;

                    float spd = math.length(citizen.Velocity);
                    bool isMoving = spd > 0.65f || (TeamMoving[teamId] == 1 && distToSlot > 0.25f);
                    if (isMoving)
                    {
                        desiredClip = CrowdConstants.ClipRun;
                        desiredAnimSpeed = math.clamp(math.max(spd, math.length(leaderVel)) / 7.5f, 0.85f, 1.35f);
                    }
                    else
                    {
                        desiredClip = CrowdConstants.ClipIdle;
                        desiredAnimSpeed = 1.0f;
                    }
                }
            }
            else if (MatchPhase == CrowdConstants.MatchVictory || MatchPhase == CrowdConstants.MatchDefeat)
            {
                citizen.Velocity = math.lerp(citizen.Velocity, float2.zero, math.saturate(DeltaTime * 10f));
                if (citizen.TeamId != CrowdConstants.TeamNeutral && citizen.TeamId == WinnerTeamId)
                {
                    desiredClip = CrowdConstants.ClipCheer;
                    desiredAnimSpeed = 1.0f;
                }
                else
                {
                    desiredClip = CrowdConstants.ClipIdle;
                    desiredAnimSpeed = 1.0f;
                }
            }
            else
            {
                // Menu idle preview: gentle idle / walk around
                desiredClip = citizen.TeamId == CrowdConstants.TeamNeutral ? CrowdConstants.ClipWalk : CrowdConstants.ClipIdle;
                if (citizen.TeamId == CrowdConstants.TeamNeutral && MatchPhase == CrowdConstants.MatchMenu)
                {
                    float2 desiredVel = citizen.WanderDir * (NeutralWalkSpeed * 0.65f) + sepVel * 0.45f;
                    faceDir = StepNeutralWander(desiredVel, depenetration * 0.5f, ref pos, ref citizen, ref obstacles);
                }
                else
                {
                    citizen.Velocity = math.lerp(citizen.Velocity, float2.zero, math.saturate(DeltaTime * 10f));
                }
            }

            transform.Position = new float3(pos.x, 0f, pos.y);
            if (math.lengthsq(faceDir) > 0.20f)
            {
                float3 forward = math.normalizesafe(new float3(faceDir.x, 0f, faceDir.y), new float3(0f, 0f, 1f));
                quaternion targetRot = quaternion.LookRotationSafe(forward, math.up());
                transform.Rotation = math.slerp(transform.Rotation, targetRot, math.saturate(DeltaTime * 10f));
            }

            animState.Speed = desiredAnimSpeed;
            if (citizen.CurrentAnimIntent != desiredClip)
            {
                citizen.CurrentAnimIntent = (byte)desiredClip;
                float blendDuration = desiredClip == CrowdConstants.ClipFight
                    ? 0.08f
                    : (desiredClip == CrowdConstants.ClipRun ? 0.18f : 0.28f);
                AnimationUtilities.StartAnimationTransition(new TransitionInfo
                {
                    TargetClipID = desiredClip,
                    TargetTime = citizen.AnimPhaseOffset,
                    Duration = blendDuration
                }, animState, ref animTransition);
            }
        }

        private float2 StepNeutralWander(
            float2 desiredVel,
            float2 depenetrationStep,
            ref float2 pos,
            ref CitizenData citizen,
            ref CityObstaclesBlob obstacles)
        {
            citizen.Velocity = math.lerp(citizen.Velocity, desiredVel, math.saturate(DeltaTime * 10f));

            float2 prePos = pos;
            pos += citizen.Velocity * DeltaTime + depenetrationStep;
            float2 beforeResolve = pos;
            ObstacleMath.ResolveObstacles(ref pos, 0.38f, MapHalfSize, ref obstacles);

            if (math.distancesq(pos, beforeResolve) > 0.0004f)
            {
                citizen.WanderDir = math.normalizesafe(pos - prePos, -citizen.WanderDir);
            }

            return citizen.Velocity;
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
