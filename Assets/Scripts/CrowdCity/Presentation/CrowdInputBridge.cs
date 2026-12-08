using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CrowdCity
{
    public class CrowdInputBridge : MonoBehaviour
    {
        public Camera MainCamera;
        public float MouseDeadzonePixels = 28f;

        private EntityQuery _inputQuery;
        private EntityQuery _matchQuery;
        private World _cachedWorld;

        private void Update()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            if (_cachedWorld != world)
            {
                _cachedWorld = world;
                var em = world.EntityManager;
                _inputQuery = em.CreateEntityQuery(ComponentType.ReadWrite<PlayerInputData>());
                _matchQuery = em.CreateEntityQuery(ComponentType.ReadOnly<MatchState>());
            }

            if (_inputQuery.IsEmptyIgnoreFilter || _matchQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            var match = _matchQuery.GetSingleton<MatchState>();
            float2 move = float2.zero;

            if (match.Phase == CrowdConstants.MatchPlaying)
            {
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                    if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                    if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                }

                // Mouse steering: hold left mouse button (or touch/pointer drag) toward cursor relative to screen center
                var mouse = Mouse.current;
                if (math.lengthsq(move) < 0.01f && mouse != null && mouse.leftButton.isPressed)
                {
                    Vector2 screenPos = mouse.position.ReadValue();
                    Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                    Vector2 delta = screenPos - center;
                    float dist = delta.magnitude;
                    if (dist > MouseDeadzonePixels)
                    {
                        Vector2 dir = delta / dist;
                        float mag = Mathf.Clamp01((dist - MouseDeadzonePixels) / (Mathf.Min(Screen.width, Screen.height) * 0.22f));
                        move = new float2(dir.x, dir.y) * mag;
                    }
                }

                if (math.lengthsq(move) > 1f)
                {
                    move = math.normalize(move);
                }
            }

            _inputQuery.SetSingleton(new PlayerInputData { MoveInput = move });
        }

        private void OnDestroy()
        {
            _cachedWorld = null;
        }
    }
}
