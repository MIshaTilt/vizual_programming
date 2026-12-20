using System.Runtime.CompilerServices;
using Unity.Entities;

namespace VisualProgramming
{
    public interface IStateTag
    {
    }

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
