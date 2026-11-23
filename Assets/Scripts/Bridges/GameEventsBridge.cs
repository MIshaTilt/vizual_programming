using System;

namespace VisualProgramming.Capsules
{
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
