using System;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Управляемый мост событий между миром Entity и миром GameObject (сценарий 3 задания 5).
    /// Используется системой GameMilestoneEventSystem для редких событий (достижения, завершение волн).
    /// </summary>
    public static class GameEventsBridge
    {
        public static event Action<int> OnCapsulesMilestoneReached;
        public static event Action<int> OnAllWavesCleared;

        public static void RaiseCapsulesMilestone(int destroyedCount)
        {
            OnCapsulesMilestoneReached?.Invoke(destroyedCount);
        }

        public static void RaiseAllWavesCleared(int totalDestroyed)
        {
            OnAllWavesCleared?.Invoke(totalDestroyed);
        }
    }
}
