using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace CrowdCity
{
    [UpdateAfter(typeof(CitizenWanderStateSystem))]
    [UpdateAfter(typeof(CitizenFollowStateSystem))]
    [UpdateAfter(typeof(CitizenFightStateSystem))]
    [BurstCompile]
    public partial struct CrowdMovementAndAnimationSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<MatchState>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            Entity singleton = SystemAPI.GetSingletonEntity<MatchState>();
            var match = SystemAPI.GetComponent<MatchState>(singleton);
            var job = new CrowdMoveAndAnimateJob
            {
                MatchPhase = match.Phase,
                WinnerTeamId = match.WinnerTeamId,
                DeltaTime = math.min(SystemAPI.Time.DeltaTime, 0.05f)
            };
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct CrowdMoveAndAnimateJob : IJobEntity
    {
        public byte MatchPhase;
        public byte WinnerTeamId;
        public float DeltaTime;

        public void Execute(in CitizenMotion motion, ref LocalTransform transform,
            ref CitizenData citizen, ref AnimationState animState, ref AnimationTransition animTransition)
        {
            float2 faceDir = motion.FaceDir;
            int desiredClip = motion.Clip;
            float desiredAnimSpeed = motion.AnimSpeed;
            if (MatchPhase != CrowdConstants.MatchPlaying && desiredClip == CrowdConstants.ClipIdle)
            {
                citizen.Velocity = math.lerp(citizen.Velocity, float2.zero, math.saturate(DeltaTime * 10f));
                if ((MatchPhase == CrowdConstants.MatchVictory || MatchPhase == CrowdConstants.MatchDefeat)
                    && citizen.TeamId != CrowdConstants.TeamNeutral && citizen.TeamId == WinnerTeamId)
                    desiredClip = CrowdConstants.ClipCheer;
            }

            transform.Position = new float3(motion.Position.x, 0f, motion.Position.y);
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
    }
}
