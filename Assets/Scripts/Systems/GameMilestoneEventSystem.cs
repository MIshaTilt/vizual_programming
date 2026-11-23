using Unity.Entities;

namespace VisualProgramming.Capsules
{
    [UpdateAfter(typeof(GameTelemetryAggregationSystem))]
    public partial struct GameMilestoneEventSystem : ISystem
    {
        private bool _firstMilestoneFired;
        private bool _allWavesClearedFired;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<GameTelemetrySingleton>();
            _firstMilestoneFired = false;
            _allWavesClearedFired = false;
        }

        public void OnUpdate(ref SystemState state)
        {
            state.Dependency.Complete();
            var telemetry = SystemAPI.GetSingleton<GameTelemetrySingleton>();

            if (!_firstMilestoneFired && telemetry.DestroyedCapsulesCount >= 5)
            {
                _firstMilestoneFired = true;
                GameEventsBridge.RaiseCapsulesMilestone(telemetry.DestroyedCapsulesCount);
            }

            if (!_allWavesClearedFired &&
                telemetry.AllWavesSpawned &&
                telemetry.ActiveCapsulesCount == 0 &&
                telemetry.DestroyedCapsulesCount > 0)
            {
                _allWavesClearedFired = true;
                GameEventsBridge.RaiseAllWavesCleared(telemetry.DestroyedCapsulesCount);
                state.Enabled = false;
            }
        }
    }
}
