using Unity.Entities;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Система отслеживания редких игровых вех и вызова управляемого делегата в мир GameObject
    /// (сценарий 3 задания 5, слайд 3 методички 5).
    /// Намеренно работает без [BurstCompile], так как вызывает managed-событие крайне редко
    /// (1 раз при достижении порога и 1 раз при победе, после чего отключает себя).
    /// </summary>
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
