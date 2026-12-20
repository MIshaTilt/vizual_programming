using Unity.Burst;
using Unity.Entities;
using Unity.Collections;
using Unity.Mathematics;

namespace CrowdCity
{
    [UpdateAfter(typeof(CrowdCitySpawnerSystem))]
    [BurstCompile]
    public partial struct CrowdLeaderAISystem : ISystem
    {
        private CityFlowField _flow;

        [BurstCompile]
        public void OnDestroy(ref SystemState state) => _flow.Dispose();

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<CrowdConfig>();
            state.RequireForUpdate<MatchState>();
            state.RequireForUpdate<PlayerInputData>();
            state.RequireForUpdate<RandomStateData>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            var matchState = SystemAPI.GetComponent<MatchState>(singleton);
            if (matchState.Phase != CrowdConstants.MatchPlaying)
            {
                return;
            }

            var config = SystemAPI.GetSingleton<CrowdConfig>();
            var playerInput = SystemAPI.GetSingleton<PlayerInputData>();
            var rng = SystemAPI.GetComponent<RandomStateData>(singleton).Rng;
            var teams = SystemAPI.GetBuffer<TeamStateElement>(singleton);

            ref var obstacles = ref config.ObstaclesBlob.Value;
            ref var waypoints = ref config.WaypointsBlob.Value;
            float dt = math.min(SystemAPI.Time.DeltaTime, 0.05f);

            // 1. Update Player Leader (Team 1)
            if (teams.Length > CrowdConstants.TeamPlayer && teams[CrowdConstants.TeamPlayer].IsAlive == 1)
            {
                TeamStateElement player = teams[CrowdConstants.TeamPlayer];
                float2 input = playerInput.MoveInput;
                float inputLen = math.length(input);
                if (inputLen > 0.05f)
                {
                    float2 prevPos = player.LeaderPos;
                    float2 dir = input / math.max(1f, inputLen);
                    player.MoveDir = math.normalizesafe(math.lerp(player.MoveDir, dir, math.saturate(dt * 12f)), dir);
                    float speed = config.BaseMoveSpeed * math.min(1f, inputLen);
                    player.LeaderPos += player.MoveDir * (speed * dt);
                    ObstacleMath.ResolveObstacles(ref player.LeaderPos, 0.9f, config.MapHalfSize, ref obstacles);
                    player.LeaderVelocity = dt > 1e-4f ? (player.LeaderPos - prevPos) / dt : float2.zero;
                }
                else
                {
                    player.MoveDir = float2.zero;
                    player.LeaderVelocity = float2.zero;
                }
                teams[CrowdConstants.TeamPlayer] = player;
            }

            var buffer = SystemAPI.GetBuffer<CityFlowDirection>(singleton);
            _flow.Prepare(config, buffer);
            var fields = buffer.Reinterpret<float2>().AsNativeArray();

            // 2. AI leaders (teams 2..8) keep their original decision rules.
            for (int t = 2; t < teams.Length; t++)
            {
                TeamStateElement ai = teams[t];
                if (ai.IsAlive == 0)
                {
                    continue;
                }

                ai.AiDecisionTimer -= dt;
                if (ai.AiDecisionTimer <= 0f)
                {
                    ai.AiDecisionTimer = rng.NextFloat(0.25f, 0.45f);

                    float2 fleeVec = float2.zero;
                    bool shouldFlee = false;
                    float nearestPreyDist = 28f;
                    float2 preyPos = float2.zero;
                    bool foundPrey = false;

                    for (int other = 1; other < teams.Length; other++)
                    {
                        if (other == t || teams[other].IsAlive == 0)
                        {
                            continue;
                        }

                        TeamStateElement rival = teams[other];
                        float2 diff = rival.LeaderPos - ai.LeaderPos;
                        float dist = math.length(diff);

                        if (rival.MemberCount > ai.MemberCount && dist < 24f && dist > 0.01f)
                        {
                            shouldFlee = true;
                            fleeVec -= (diff / dist) * (24f - dist);
                        }
                        else if (rival.MemberCount < ai.MemberCount && dist < nearestPreyDist)
                        {
                            nearestPreyDist = dist;
                            preyPos = rival.LeaderPos;
                            foundPrey = true;
                        }
                    }

                    if (shouldFlee && math.lengthsq(fleeVec) > 0.01f)
                    {
                        ai.TargetPos = ai.LeaderPos + math.normalize(fleeVec) * 20f;
                    }
                    else if (foundPrey)
                    {
                        ai.TargetPos = preyPos;
                    }
                    else
                    {
                        float distToWp = math.distance(ai.LeaderPos, ai.TargetPos);
                        if (distToWp < 4.5f || ObstacleMath.IsInsideAnyObstacle(ai.TargetPos, 0.5f, ref obstacles))
                        {
                            if (waypoints.Points.Length > 0)
                            {
                                ai.TargetPos = waypoints.Points[rng.NextInt(0, waypoints.Points.Length)];
                            }
                            else
                            {
                                float lim = config.MapHalfSize - 10f;
                                ai.TargetPos = new float2(rng.NextFloat(-lim, lim), rng.NextFloat(-lim, lim));
                            }
                        }
                    }
                }

                MoveAI(ref ai, config, dt, ref _flow, fields);
                teams[t] = ai;
            }

            // 3. One shared field per team leads stragglers back to its moving center.
            for (int t = CrowdConstants.TeamPlayer; t < teams.Length; t++)
            {
                if (teams[t].IsAlive != 0)
                    _flow.UpdateField(fields, t, teams[t].LeaderPos);
            }

            SystemAPI.SetComponent(singleton, new RandomStateData { Rng = rng });
        }

        public static void MoveAI(ref TeamStateElement ai, CrowdConfig config, float dt,
            ref CityFlowField flow, NativeArray<float2> fields)
        {
            ref var obstacles = ref config.ObstaclesBlob.Value;
            // Project flee targets back into the arena and out of buildings.
            ObstacleMath.ResolveObstacles(ref ai.TargetPos, 1.1f, config.MapHalfSize, ref obstacles);
            float2 toTarget = ai.TargetPos - ai.LeaderPos;
            float len = math.length(toTarget);
            if (len > 0.4f)
            {
                float2 prevPos = ai.LeaderPos;
                float2 desiredDir = toTarget / len;
                if (CityGrid.Blocked(ai.LeaderPos, ai.TargetPos, 0.89f, ref obstacles))
                {
                    int field = CrowdConstants.MaxTeams + ai.TeamId;
                    flow.UpdateField(fields, field, ai.TargetPos);
                    desiredDir = flow.Grid.Sample(fields, field, ai.LeaderPos);
                    if (math.lengthsq(desiredDir) < 0.01f)
                    {
                        // No usable path. Request a new waypoint at the next decision.
                        ai.TargetPos = ai.LeaderPos;
                        ai.AiDecisionTimer = 0f;
                    }
                }

                ai.MoveDir = desiredDir;
                ai.LeaderPos += ai.MoveDir * (config.BaseMoveSpeed * 0.92f * dt);
                ObstacleMath.ResolveObstacles(ref ai.LeaderPos, 0.9f, config.MapHalfSize, ref obstacles);
                ai.LeaderVelocity = dt > 1e-4f ? (ai.LeaderPos - prevPos) / dt : float2.zero;
            }
            else
            {
                ai.MoveDir = float2.zero;
                ai.LeaderVelocity = float2.zero;
            }
        }
    }
}
