using UnityEngine;
using Unity.Entities;

namespace VisualProgramming.Capsules
{
    /// <summary>
    /// Мост отображения телеметрии и реакции на редкие события из мира Entity (сценарии 2 и 3 задания 5).
    /// Считывает только один предварительно агрегированный синглтон GameTelemetrySingleton в Update()
    /// и подписывается на статические события GameEventsBridge для обновления UI и света на сцене.
    /// </summary>
    public class GameHudBridge : MonoBehaviour
    {
        [SerializeField] private TargetInputBridge _inputBridge;
        [SerializeField] private Light _sceneLight;

        private World _world;
        private EntityManager _entityManager;
        private EntityQuery _telemetryQuery;
        private bool _queryReady;
        private bool _hasTelemetry;
        private GameTelemetrySingleton _latestTelemetry;

        private string _milestoneBanner = string.Empty;
        private bool _stylesInitialized;
        private GUIStyle _boxStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _bannerStyle;

        private void Start()
        {
            if (_inputBridge == null)
            {
                _inputBridge = GetComponent<TargetInputBridge>();
                if (_inputBridge == null)
                {
                    _inputBridge = FindFirstObjectByType<TargetInputBridge>();
                }
            }

            if (_sceneLight == null)
            {
                _sceneLight = FindFirstObjectByType<Light>();
            }
        }

        private void OnEnable()
        {
            GameEventsBridge.OnCapsulesMilestoneReached += HandleCapsulesMilestone;
            GameEventsBridge.OnAllWavesCleared += HandleAllWavesCleared;
        }

        private void OnDisable()
        {
            GameEventsBridge.OnCapsulesMilestoneReached -= HandleCapsulesMilestone;
            GameEventsBridge.OnAllWavesCleared -= HandleAllWavesCleared;
        }

        private void HandleCapsulesMilestone(int destroyedCount)
        {
            _milestoneBanner = $"ДОСТИЖЕНИЕ: Уничтожено 5+ капсул ({destroyedCount})!";
            Debug.Log($"[GameHudBridge] Milestone unlocked: destroyedCount={destroyedCount}");

            if (_sceneLight != null)
            {
                _sceneLight.color = new Color(1.0f, 0.92f, 0.72f);
            }
        }

        private void HandleAllWavesCleared(int totalDestroyed)
        {
            _milestoneBanner = $"ПОБЕДА: Все волны отражены (всего уничтожено: {totalDestroyed})!";
            Debug.Log($"[GameHudBridge] All waves cleared! totalDestroyed={totalDestroyed}");

            if (_sceneLight != null)
            {
                _sceneLight.color = new Color(0.75f, 1.0f, 0.92f);
            }
        }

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
                _telemetryQuery = _entityManager.CreateEntityQuery(ComponentType.ReadOnly<GameTelemetrySingleton>());
                _queryReady = true;
            }
        }

        private void Update()
        {
            EnsureQueryReady();

            if (_queryReady && _world != null && _world.IsCreated && _telemetryQuery.CalculateEntityCount() == 1)
            {
                _hasTelemetry = true;
                _latestTelemetry = _entityManager.GetComponentData<GameTelemetrySingleton>(_telemetryQuery.GetSingletonEntity());
            }
        }

        private void EnsureGuiStyles()
        {
            if (_stylesInitialized)
            {
                return;
            }

            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(12, 12, 10, 10)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold
            };
            _headerStyle.normal.textColor = new Color(0.95f, 0.9f, 0.55f);

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                wordWrap = true
            };
            _labelStyle.normal.textColor = Color.white;

            _bannerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = true
            };
            _bannerStyle.normal.textColor = new Color(0.45f, 1.0f, 0.65f);

            _stylesInitialized = true;
        }

        private void OnGUI()
        {
            EnsureGuiStyles();

            GUILayout.BeginArea(new Rect(14, 14, 390, 270), _boxStyle);

            GUILayout.Label("DOTS <-> GameObject Bridges (Задание 5)", _headerStyle);

            // Сценарий 1: Управление целью из GameObject
            bool manualMode = _inputBridge != null && _inputBridge.IsManualControlActive;
            bool boosting = _inputBridge != null && _inputBridge.IsBoosting;
            string controlModeText = manualMode ? "Ручной (удержание)" : "Авто-патруль (WASD перехватывает)";
            string boostText = boosting ? " [Ускорение Shift]" : "";
            GUILayout.Label($"Управление целью: {controlModeText}{boostText}", _labelStyle);
            GUILayout.Label("Клавиши: WASD / Стрелки — движение, Shift — рывок, M — режим", _labelStyle);

            GUILayout.Space(6);

            // Сценарий 2: Предварительно агрегированная телеметрия из Burst/Jobs
            if (_hasTelemetry)
            {
                string nearestText = _latestTelemetry.NearestCapsuleDistance >= 0f
                    ? $"{_latestTelemetry.NearestCapsuleDistance:F1} м (HP: {_latestTelemetry.NearestCapsuleHealth:F0})"
                    : "нет активных капсул";

                string waveText = _latestTelemetry.AllWavesSpawned
                    ? $"{_latestTelemetry.CurrentWaveIndex} (все волны выпущены)"
                    : $"{_latestTelemetry.CurrentWaveIndex}";

                GUILayout.Label($"HP цели: {_latestTelemetry.TargetCurrentHealth:F0} / {_latestTelemetry.TargetMaxHealth:F0}", _labelStyle);
                GUILayout.Label($"Активных капсул: {_latestTelemetry.ActiveCapsulesCount} | Уничтожено: {_latestTelemetry.DestroyedCapsulesCount}", _labelStyle);
                GUILayout.Label($"Ближайшая капсула: {nearestText}", _labelStyle);
                GUILayout.Label($"Волна: {waveText}", _labelStyle);
            }
            else
            {
                GUILayout.Label("Ожидание загрузки SubScene и синглтона телеметрии...", _labelStyle);
            }

            // Сценарий 3: Баннер редкого события через управляемый делегат
            if (!string.IsNullOrEmpty(_milestoneBanner))
            {
                GUILayout.Space(6);
                GUILayout.Label(_milestoneBanner, _bannerStyle);
            }

            GUILayout.EndArea();
        }
    }
}
