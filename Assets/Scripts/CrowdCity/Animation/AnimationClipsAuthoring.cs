using System.Collections.Generic;
using Latios.Authoring;
using Latios.Kinemation;
using Latios.Kinemation.Authoring;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace CrowdCity
{
    public struct AnimationClipsHolder : IComponentData
    {
        public BlobAssetReference<SkeletonClipSetBlob> AnimationsReference;
    }

    [DisallowMultipleComponent]
    public class AnimationClipsAuthoring : MonoBehaviour
    {
        public List<AnimationClip> clips = new List<AnimationClip>();
    }

    [TemporaryBakingType]
    public struct AnimationClipsSmartBakeItem : ISmartBakeItem<AnimationClipsAuthoring>
    {
        private SmartBlobberHandle<SkeletonClipSetBlob> _blob;

        public bool Bake(AnimationClipsAuthoring authoring, IBaker baker)
        {
            if (authoring.clips == null || authoring.clips.Count == 0)
            {
                return false;
            }

            var animator = baker.GetComponent<Animator>();
            if (animator == null)
            {
                return false;
            }

            var clips = new NativeArray<SkeletonClipConfig>(authoring.clips.Count, Allocator.Temp);
            for (int i = 0; i < authoring.clips.Count; i++)
            {
                var sourceClip = authoring.clips[i];
                clips[i] = new SkeletonClipConfig
                {
                    clip = sourceClip,
                    settings = SkeletonClipCompressionSettings.kDefaultSettings,
                    events = sourceClip != null
                        ? sourceClip.ExtractKinemationClipEvents(Allocator.Temp)
                        : default
                };
            }

            _blob = baker.RequestCreateBlobAsset(animator, clips);
            return true;
        }

        public void PostProcessBlobRequests(EntityManager entityManager, Entity entity)
        {
            entityManager.AddComponentData(entity, new AnimationClipsHolder
            {
                AnimationsReference = _blob.Resolve(entityManager)
            });
        }
    }

    public class AnimationClipsBaker : SmartBaker<AnimationClipsAuthoring, AnimationClipsSmartBakeItem>
    {
    }
}
