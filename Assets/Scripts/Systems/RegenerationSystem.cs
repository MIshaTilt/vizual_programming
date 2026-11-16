using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace VisualProgramming.Capsules
{
    [UpdateInGroup(typeof(WaveSpawnSystemGroup))]
    [BurstCompile]
    public partial struct RegenerationSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var job = new RegenerationJob();
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }
    }

    [BurstCompile]
    public partial struct RegenerationJob : IJobEntity
    {
        [BurstCompile]
        public void Execute(in RegenerationData regeneration, ref HealthData health)
        {
            if (health.Current < health.Max)
            {
                health.Current = math.min(health.Max, health.Current + regeneration.HealthRegeneratedPerUpdate);
            }
        }
    }
}
