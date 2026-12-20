using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;

namespace CrowdCity
{
    [UpdateAfter(typeof(CrowdLeaderAISystem))]
    [BurstCompile]
    public partial struct CrowdSpatialGridAndConversionSystem : ISystem
    {
        private EntityQuery _citizensQuery;
        private NativeParallelMultiHashMap<int2, SpatialAgent> _spatialGrid;
        private NativeList<ConvertEvent> _convertEvents;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CrowdConfig>();
            state.RequireForUpdate<MatchState>();
            state.RequireForUpdate<SpatialGridHolder>();
            state.RequireForUpdate<ConvertBufferHolder>();

            _citizensQuery = SystemAPI.QueryBuilder()
                .WithAll<CitizenData, LocalTransform>()
                .Build();

            _spatialGrid = new NativeParallelMultiHashMap<int2, SpatialAgent>(4096, Allocator.Persistent);
            _convertEvents = new NativeList<ConvertEvent>(1024, Allocator.Persistent);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (_spatialGrid.IsCreated) _spatialGrid.Dispose();
            if (_convertEvents.IsCreated) _convertEvents.Dispose();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            var matchState = SystemAPI.GetComponent<MatchState>(singleton);
            var config = SystemAPI.GetSingleton<CrowdConfig>();
            var teamsBuffer = SystemAPI.GetBuffer<TeamStateElement>(singleton);

            int citizenCount = _citizensQuery.CalculateEntityCount();
            if (citizenCount == 0)
            {
                return;
            }

            state.Dependency.Complete();

            if (_spatialGrid.Capacity < citizenCount * 2)
            {
                _spatialGrid.Capacity = math.max(4096, citizenCount * 2);
            }
            _spatialGrid.Clear();

            if (_convertEvents.Capacity < citizenCount * 2)
            {
                _convertEvents.Capacity = math.max(2048, citizenCount * 2);
            }
            _convertEvents.Clear();

            SystemAPI.SetSingleton(new SpatialGridHolder { Grid = _spatialGrid });
            SystemAPI.SetSingleton(new ConvertBufferHolder { Events = _convertEvents });

            float dt = math.min(SystemAPI.Time.DeltaTime, 0.05f);

            // Step 0: Advance active 0.5s brawls and emit completion conversions
            if (matchState.Phase == CrowdConstants.MatchPlaying)
            {
                var tickFightsJob = new TickFightsJob
                {
                    DeltaTime = dt,
                    ConvertEvents = _convertEvents.AsParallelWriter()
                };
                state.Dependency = tickFightsJob.ScheduleParallel(_citizensQuery, state.Dependency);
            }

            // Step 1: Build 2D Spatial Hash Grid in parallel
            var buildJob = new BuildSpatialGridJob
            {
                Grid = _spatialGrid.AsParallelWriter()
            };
            state.Dependency = buildJob.ScheduleParallel(_citizensQuery, state.Dependency);

            if (matchState.Phase != CrowdConstants.MatchPlaying)
            {
                return;
            }

            // Copy current team counts for lock-free parallel read
            var teamCounts = new NativeArray<int>(CrowdConstants.MaxTeams, Allocator.TempJob);
            for (int i = 0; i < CrowdConstants.MaxTeams && i < teamsBuffer.Length; i++)
            {
                teamCounts[i] = teamsBuffer[i].MemberCount;
            }

            // Step 2: Detect conversions in parallel across 3x3 grid cells
            var detectJob = new DetectConversionsJob
            {
                Grid = _spatialGrid,
                TeamCounts = teamCounts,
                NeutralRadiusSq = config.NeutralCaptureRadius * config.NeutralCaptureRadius,
                EnemyRadiusSq = config.EnemyCaptureRadius * config.EnemyCaptureRadius,
                ConvertEvents = _convertEvents.AsParallelWriter()
            };
            state.Dependency = detectJob.ScheduleParallel(_citizensQuery, state.Dependency);

            // Step 3: Apply conversions & update match timer / leaderboard / sound + FX events sequentially
            var applyJob = new ApplyConversionsJob
            {
                SingletonEntity = singleton,
                Events = _convertEvents,
                CitizenLookup = SystemAPI.GetComponentLookup<CitizenData>(false),
                ColorLookup = SystemAPI.GetComponentLookup<URPMaterialPropertyBaseColor>(false),
                MatchLookup = SystemAPI.GetComponentLookup<MatchState>(false),
                TeamBufferLookup = SystemAPI.GetBufferLookup<TeamStateElement>(false),
                SoundBufferLookup = SystemAPI.GetBufferLookup<SoundEventElement>(false),
                FightFxBufferLookup = SystemAPI.GetBufferLookup<FightFxEvent>(false),
                DeltaTime = dt
            };
            state.Dependency = applyJob.Schedule(state.Dependency);
            state.Dependency = teamCounts.Dispose(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct TickFightsJob : IJobEntity
    {
        public float DeltaTime;

        [NativeDisableContainerSafetyRestriction]
        public NativeList<ConvertEvent>.ParallelWriter ConvertEvents;

        [BurstCompile]
        public void Execute(Entity entity, ref CitizenData citizen)
        {
            if (citizen.FightTimer <= 0f)
            {
                return;
            }

            citizen.FightTimer = math.max(0f, citizen.FightTimer - DeltaTime);
            if (citizen.FightTimer <= 0f && citizen.PendingTeamId != 0)
            {
                byte newTeam = citizen.PendingTeamId;
                citizen.PendingTeamId = 0;
                citizen.ConvertCooldown = 0.75f;
                ConvertEvents.AddNoResize(new ConvertEvent
                {
                    Citizen = entity,
                    MeshEntity = citizen.MeshEntity,
                    Attacker = Entity.Null,
                    ClashPos = citizen.FightFocusPos,
                    OldTeam = citizen.TeamId,
                    NewTeam = newTeam,
                    IsFightStart = 0
                });
            }
        }
    }

    [BurstCompile]
    public partial struct BuildSpatialGridJob : IJobEntity
    {
        [NativeDisableContainerSafetyRestriction]
        public NativeParallelMultiHashMap<int2, SpatialAgent>.ParallelWriter Grid;

        [BurstCompile]
        public void Execute(Entity entity, in CitizenData citizen, in LocalTransform transform)
        {
            float2 pos = new float2(transform.Position.x, transform.Position.z);
            int2 cell = ObstacleMath.GetCell(pos);
            Grid.Add(cell, new SpatialAgent
            {
                Entity = entity,
                MeshEntity = citizen.MeshEntity,
                Pos = pos,
                TeamId = citizen.TeamId,
                ConvertCooldown = citizen.ConvertCooldown,
                FightTimer = citizen.FightTimer
            });
        }
    }

    [BurstCompile]
    public partial struct DetectConversionsJob : IJobEntity
    {
        [ReadOnly] public NativeParallelMultiHashMap<int2, SpatialAgent> Grid;
        [ReadOnly] public NativeArray<int> TeamCounts;
        public float NeutralRadiusSq;
        public float EnemyRadiusSq;

        [NativeDisableContainerSafetyRestriction]
        public NativeList<ConvertEvent>.ParallelWriter ConvertEvents;

        [BurstCompile]
        public void Execute(Entity entity, in CitizenData citizen, in LocalTransform transform)
        {
            if (citizen.ConvertCooldown > 0f || citizen.FightTimer > 0f || citizen.PendingTeamId != 0)
            {
                return;
            }

            float2 myPos = new float2(transform.Position.x, transform.Position.z);
            int2 myCell = ObstacleMath.GetCell(myPos);
            byte myTeam = citizen.TeamId;
            int myCount = myTeam == CrowdConstants.TeamNeutral ? 0 : TeamCounts[myTeam];

            byte bestNewTeam = 0;
            int bestNewTeamCount = myCount;
            float bestDistSq = myTeam == CrowdConstants.TeamNeutral ? NeutralRadiusSq : EnemyRadiusSq;
            Entity bestAttacker = Entity.Null;
            float2 bestAttackerPos = myPos;

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    int2 neighborCell = myCell + new int2(dx, dz);
                    if (!Grid.TryGetFirstValue(neighborCell, out SpatialAgent other, out var it))
                    {
                        continue;
                    }

                    do
                    {
                        if (other.Entity == entity || other.TeamId == CrowdConstants.TeamNeutral || other.TeamId == myTeam)
                        {
                            continue;
                        }

                        int otherCount = TeamCounts[other.TeamId];
                        if (myTeam != CrowdConstants.TeamNeutral && otherCount <= myCount)
                        {
                            continue;
                        }

                        float distSq = math.lengthsq(other.Pos - myPos);
                        if (distSq <= bestDistSq)
                        {
                            if (otherCount > bestNewTeamCount || (otherCount == bestNewTeamCount && distSq < bestDistSq))
                            {
                                bestDistSq = distSq;
                                bestNewTeam = other.TeamId;
                                bestNewTeamCount = otherCount;
                                bestAttacker = other.Entity;
                                bestAttackerPos = other.Pos;
                            }
                        }
                    }
                    while (Grid.TryGetNextValue(out other, ref it));
                }
            }

            if (bestNewTeam != 0)
            {
                bool isEnemyFight = myTeam != CrowdConstants.TeamNeutral;
                ConvertEvents.AddNoResize(new ConvertEvent
                {
                    Citizen = entity,
                    MeshEntity = citizen.MeshEntity,
                    Attacker = bestAttacker,
                    ClashPos = (myPos + bestAttackerPos) * 0.5f,
                    OldTeam = myTeam,
                    NewTeam = bestNewTeam,
                    IsFightStart = (byte)(isEnemyFight ? 1 : 0)
                });
            }
        }
    }

    [BurstCompile]
    public struct ApplyConversionsJob : IJob
    {
        public Entity SingletonEntity;

        [NativeDisableContainerSafetyRestriction]
        public NativeList<ConvertEvent> Events;

        public ComponentLookup<CitizenData> CitizenLookup;
        public ComponentLookup<URPMaterialPropertyBaseColor> ColorLookup;
        public ComponentLookup<MatchState> MatchLookup;
        public BufferLookup<TeamStateElement> TeamBufferLookup;
        public BufferLookup<SoundEventElement> SoundBufferLookup;
        public BufferLookup<FightFxEvent> FightFxBufferLookup;
        public float DeltaTime;

        [BurstCompile]
        public void Execute()
        {
            var match = MatchLookup[SingletonEntity];
            var teams = TeamBufferLookup[SingletonEntity];
            var sounds = SoundBufferLookup[SingletonEntity];
            var fxEvents = FightFxBufferLookup[SingletonEntity];

            int recruitedNeutralByPlayer = 0;
            int stolenEnemyByPlayer = 0;
            int fightsWithPlayer = 0;
            int fxAddedThisFrame = 0;

            for (int i = 0; i < Events.Length; i++)
            {
                ConvertEvent ev = Events[i];
                if (!CitizenLookup.HasComponent(ev.Citizen))
                {
                    continue;
                }

                CitizenData c = CitizenLookup[ev.Citizen];
                byte actualOld = c.TeamId;
                if (actualOld == ev.NewTeam || ev.NewTeam >= teams.Length)
                {
                    continue;
                }

                if (ev.IsFightStart == 1)
                {
                    if (actualOld == CrowdConstants.TeamNeutral || c.FightTimer > 0f || c.PendingTeamId != 0)
                    {
                        continue;
                    }

                    c.FightTimer = 0.5f;
                    c.PendingTeamId = ev.NewTeam;
                    c.FightFocusPos = ev.ClashPos;
                    CitizenLookup[ev.Citizen] = c;

                    if (ev.Attacker != Entity.Null && CitizenLookup.HasComponent(ev.Attacker))
                    {
                        CitizenData attacker = CitizenLookup[ev.Attacker];
                        if (attacker.TeamId == ev.NewTeam && attacker.FightTimer <= 0f && attacker.PendingTeamId == 0)
                        {
                            attacker.FightTimer = 0.45f;
                            attacker.PendingTeamId = 0;
                            attacker.FightFocusPos = ev.ClashPos;
                            CitizenLookup[ev.Attacker] = attacker;
                        }
                    }

                    if (fxAddedThisFrame < 24 && fxEvents.Length < 48)
                    {
                        fxEvents.Add(new FightFxEvent
                        {
                            Position = ev.ClashPos,
                            ColorA = actualOld < teams.Length ? teams[actualOld].Color : new float4(1f),
                            ColorB = teams[ev.NewTeam].Color
                        });
                        fxAddedThisFrame++;
                    }

                    if (ev.NewTeam == CrowdConstants.TeamPlayer || actualOld == CrowdConstants.TeamPlayer)
                    {
                        fightsWithPlayer++;
                    }
                    continue;
                }

                if (actualOld < teams.Length)
                {
                    var oldT = teams[actualOld];
                    oldT.MemberCount = math.max(0, oldT.MemberCount - 1);
                    teams[actualOld] = oldT;
                }

                var newT = teams[ev.NewTeam];
                newT.MemberCount++;
                if (newT.MemberCount > newT.PeakCount)
                {
                    newT.PeakCount = newT.MemberCount;
                }
                teams[ev.NewTeam] = newT;

                c.TeamId = ev.NewTeam;
                c.ConvertCooldown = 0.75f;
                c.PendingTeamId = 0;
                c.FightTimer = 0f;
                c.FormationSlot = (ushort)math.max(0, newT.MemberCount - 1);
                CitizenLookup[ev.Citizen] = c;

                if (ev.MeshEntity != Entity.Null && ColorLookup.HasComponent(ev.MeshEntity))
                {
                    ColorLookup[ev.MeshEntity] = new URPMaterialPropertyBaseColor
                    {
                        Value = newT.Color
                    };
                }

                if (ev.NewTeam == CrowdConstants.TeamPlayer)
                {
                    match.TotalAbsorbedByPlayer++;
                    if (actualOld == CrowdConstants.TeamNeutral)
                        recruitedNeutralByPlayer++;
                    else
                        stolenEnemyByPlayer++;
                }
            }

            if (fightsWithPlayer > 0)
            {
                sounds.Add(new SoundEventElement
                {
                    Type = CrowdConstants.SoundFight,
                    Intensity = math.saturate(fightsWithPlayer * 0.35f)
                });
            }
            if (recruitedNeutralByPlayer > 0)
            {
                sounds.Add(new SoundEventElement
                {
                    Type = CrowdConstants.SoundRecruitNeutral,
                    Intensity = math.saturate(recruitedNeutralByPlayer * 0.25f)
                });
            }
            if (stolenEnemyByPlayer > 0)
            {
                sounds.Add(new SoundEventElement
                {
                    Type = CrowdConstants.SoundStealEnemy,
                    Intensity = math.saturate(stolenEnemyByPlayer * 0.2f)
                });
            }

            // Check eliminations & count living AI teams
            int aliveAICount = 0;
            byte bestTeam = CrowdConstants.TeamPlayer;
            int bestCount = -1;

            for (int t = 1; t < teams.Length; t++)
            {
                var team = teams[t];
                if (team.IsAlive == 1 && team.MemberCount <= 0)
                {
                    team.IsAlive = 0;
                    teams[t] = team;
                    sounds.Add(new SoundEventElement { Type = CrowdConstants.SoundTeamEliminated, Intensity = 1f });
                }

                if (team.IsAlive == 1)
                {
                    if (t > CrowdConstants.TeamPlayer)
                    {
                        aliveAICount++;
                    }
                    if (team.MemberCount > bestCount)
                    {
                        bestCount = team.MemberCount;
                        bestTeam = (byte)t;
                    }
                }
            }

            // Update timer
            match.TimeRemaining = math.max(0f, match.TimeRemaining - DeltaTime);
            int sec = (int)math.ceil(match.TimeRemaining);
            if (sec <= 10 && sec > 0 && sec < match.LastCountdownSecond)
            {
                match.LastCountdownSecond = sec;
                sounds.Add(new SoundEventElement { Type = CrowdConstants.SoundCountdownTick, Intensity = 1f });
            }

            // Check Win / Loss conditions
            bool playerAlive = teams.Length > CrowdConstants.TeamPlayer && teams[CrowdConstants.TeamPlayer].IsAlive == 1;
            if (!playerAlive)
            {
                match.Phase = CrowdConstants.MatchDefeat;
                match.WinnerTeamId = bestTeam;
                sounds.Add(new SoundEventElement { Type = CrowdConstants.SoundDefeat, Intensity = 1f });
            }
            else if (aliveAICount == 0)
            {
                match.Phase = CrowdConstants.MatchVictory;
                match.WinnerTeamId = CrowdConstants.TeamPlayer;
                sounds.Add(new SoundEventElement { Type = CrowdConstants.SoundVictory, Intensity = 1f });
            }
            else if (match.TimeRemaining <= 0f)
            {
                bool playerWon = bestTeam == CrowdConstants.TeamPlayer;
                match.Phase = playerWon ? CrowdConstants.MatchVictory : CrowdConstants.MatchDefeat;
                match.WinnerTeamId = bestTeam;
                sounds.Add(new SoundEventElement
                {
                    Type = playerWon ? CrowdConstants.SoundVictory : CrowdConstants.SoundDefeat,
                    Intensity = 1f
                });
            }

            MatchLookup[SingletonEntity] = match;
            Events.Clear();
        }
    }
}
