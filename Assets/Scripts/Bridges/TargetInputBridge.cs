using UnityEngine;
using Unity.Entities;
using Unity.Mathematics;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Мост ввода из мира GameObject в мир Entity (сценарий 1 задания 5, слайд 2 методички 5).
    /// Считывает нажатия клавиш на управляемом MonoBehaviour, упаковывает их в неуправляемую структуру
    /// TargetInputData и записывает в ECS-синглтон через EntityManager.SetComponentData.
    /// </summary>
    public class TargetInputBridge : MonoBehaviour
    {
        public bool IsManualControlActive { get; private set; }
        public float3 LastDirection { get; private set; }
        public bool IsBoosting { get; private set; }

        private World _world;
        private EntityManager _entityManager;
        private EntityQuery _inputQuery;
        private bool _queryReady;

        private void EnsureQueryReady()
        {
            World defaultWorld = World.DefaultGameObjectInjectionWorld;
            if (defaultWorld == null || !defaultWorld.IsCreated)
            {
                _queryReady = false;
                _world = null;
                return;
            }

            if (_world != defaultWorld || !_queryReady)
            {
                _world = defaultWorld;
                _entityManager = _world.EntityManager;
                _inputQuery = _entityManager.CreateEntityQuery(typeof(TargetInputData));
                _queryReady = true;
            }
        }

        private void Update()
        {
            EnsureQueryReady();

            float horizontal = 0f;
            float vertical = 0f;
            bool boost = false;

#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) horizontal += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) horizontal -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) vertical += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) vertical -= 1f;
                boost = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                if (kb.mKey.wasPressedThisFrame)
                {
                    IsManualControlActive = !IsManualControlActive;
                }
            }
#else
            horizontal = Input.GetAxisRaw("Horizontal");
            vertical = Input.GetAxisRaw("Vertical");
            boost = Input.GetKey(KeyCode.LeftShift);
            if (Input.GetKeyDown(KeyCode.M))
            {
                IsManualControlActive = !IsManualControlActive;
            }
#endif

            float3 dir = math.normalizesafe(new float3(horizontal, 0f, vertical));
            LastDirection = dir;
            IsBoosting = boost;

            // Во время асинхронной загрузки SubScene синглтон появляется не на первом кадре,
            // поэтому проверяем CalculateEntityCount() == 1 перед записью.
            if (_queryReady && _world != null && _world.IsCreated && _inputQuery.CalculateEntityCount() == 1)
            {
                Entity singletonEntity = _inputQuery.GetSingletonEntity();
                _entityManager.SetComponentData(singletonEntity, new TargetInputData
                {
                    MovementDirection = dir,
                    IsManualControlActive = IsManualControlActive,
                    TriggerDashBoost = boost
                });
            }
        }
    }
}
