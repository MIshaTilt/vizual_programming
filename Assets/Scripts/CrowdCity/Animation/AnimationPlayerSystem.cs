using Latios.Kinemation;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace CrowdCity
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(CrowdMovementAndAnimationSystem))]
    [UpdateBefore(typeof(TransformSystemGroup))]
    [BurstCompile]
    public partial struct AnimationPlayerSystem : ISystem
    {
        private EntityQuery _animatedQuery;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _animatedQuery = SystemAPI.QueryBuilder()
                .WithAll<AnimationClipsHolder, LocalToWorld, OptimizedSkeletonHierarchyBlobReference>()
                .WithAllRW<AnimationState, AnimationTransition>()
                .WithAllRW<OptimizedSkeletonState>()
                .WithAllRW<OptimizedBoneTransform, OptimizedBoneInertialBlendState>()
                .WithAll<DependentSkinnedMesh>()
                .Build();

            state.RequireForUpdate(_animatedQuery);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = math.min(SystemAPI.Time.DeltaTime, 0.05f);
            if (dt <= 0f)
            {
                return;
            }

            var job = new AnimationPlayerJob
            {
                DeltaTime = dt
            };
            state.Dependency = job.ScheduleParallel(_animatedQuery, state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct AnimationPlayerJob : IJobEntity
    {
        public float DeltaTime;

        [BurstCompile]
        public void Execute(
            in AnimationClipsHolder animationClips,
            ref AnimationState animationState,
            ref AnimationTransition transition,
            in LocalToWorld localToWorld,
            RefRO<OptimizedSkeletonHierarchyBlobReference> hierarchy,
            RefRW<OptimizedSkeletonState> skeletonState,
            ref DynamicBuffer<OptimizedBoneTransform> boneTransforms,
            ref DynamicBuffer<OptimizedBoneInertialBlendState> inertialBlendStates,
            DynamicBuffer<DependentSkinnedMesh> dependentSkinnedMeshes)
        {
            if (!animationClips.AnimationsReference.IsCreated)
            {
                return;
            }

            ref var clipSet = ref animationClips.AnimationsReference.Value;
            int clipCount = clipSet.clips.Length;
            if (clipCount == 0)
            {
                return;
            }

            var skeleton = new OptimizedSkeletonAspect(
                localToWorld,
                hierarchy,
                skeletonState,
                ref boneTransforms,
                ref inertialBlendStates,
                dependentSkinnedMeshes
            );

            int currentId = math.clamp(animationState.CurrentClipID, 0, clipCount - 1);

            if (transition.Active == 0 || skeleton.needsHistorySync)
            {
                transition.Active = 0;
                transition.NeedsStart = 0;

                ref var clip = ref clipSet.clips[currentId];
                animationState.Time += DeltaTime * animationState.Speed;
                float clipTime = clip.LoopToClipTime(animationState.Time);

                clip.SamplePose(ref skeleton, clipTime, 1f);
                skeleton.EndSamplingAndSync();
                return;
            }

            if (transition.NeedsStart == 1)
            {
                ref var currentClip = ref clipSet.clips[currentId];
                float prevClipTime = currentClip.LoopToClipTime(animationState.Time);
                currentClip.SamplePose(ref skeleton, prevClipTime, 1f);

                skeleton.StartNewInertialBlend(DeltaTime, math.max(0.05f, transition.Duration));
                transition.NeedsStart = 0;
            }

            int targetId = math.clamp(transition.TargetClipID, 0, clipCount - 1);
            transition.TargetTime += DeltaTime * animationState.Speed;
            ref var targetClip = ref clipSet.clips[targetId];
            float targetClipTime = targetClip.LoopToClipTime(transition.TargetTime);

            targetClip.SamplePose(ref skeleton, targetClipTime, 1f);

            transition.Elapsed += DeltaTime;
            skeleton.InertialBlend(transition.Elapsed);
            skeleton.EndSamplingAndSync();

            if (transition.Elapsed >= transition.Duration)
            {
                animationState.CurrentClipID = targetId;
                animationState.Time = transition.TargetTime;
                transition.Active = 0;
                transition.NeedsStart = 0;
            }
        }
    }
}
