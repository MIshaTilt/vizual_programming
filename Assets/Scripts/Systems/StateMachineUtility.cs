using System.Runtime.CompilerServices;
using Unity.Entities;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Вспомогательная утилита для переключения взаимоисключающих enableable состояний (слайд 7 методички 6).
    /// </summary>
    public static class StateMachineUtility
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SwitchState<TFrom, TTo>(EnabledRefRW<TFrom> fromTag, EnabledRefRW<TTo> toTag)
            where TFrom : unmanaged, IComponentData, IEnableableComponent, IStateTag
            where TTo : unmanaged, IComponentData, IEnableableComponent, IStateTag
        {
            fromTag.ValueRW = false;
            toTag.ValueRW = true;
        }
    }
}
