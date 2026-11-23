using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace VisualProgramming.Capsules
{
    public struct MoveData : IComponentData
    {
        public float Speed;
        public float3 TargetPosition;
    }

    public struct StaminaData : IComponentData
    {
        public float Current;
        public float Max;
        public float DrainRate;
        public float RecoveryRate;
    }

    public struct ExhaustedTag : IComponentData, IEnableableComponent
    {
    }

    public struct HealthData : IComponentData
    {
        public float Current;
        public float Max;
    }

    public struct DeadTag : IComponentData, IEnableableComponent
    {
    }

    public struct TargetTag : IComponentData
    {
    }

    public struct TargetMovementData : IComponentData
    {
        public float Radius;
        public float Speed;
        public float3 Center;
    }

    public enum CapsuleType : byte
    {
        Fast = 0,
        Balanced = 1,
        Tank = 2
    }

    public struct CapsuleInWave
    {
        public CapsuleType EnemyType;
        public int Amount;
    }

    public struct Wave
    {
        public float WaitTimeBeforeWave;
        public BlobArray<CapsuleInWave> Enemies;
    }

    public struct WavesBlob
    {
        public BlobArray<Wave> Waves;
    }

    public struct WavesHolder : IComponentData
    {
        public BlobAssetReference<WavesBlob> WavesReference;
    }

    public struct PrefabHolder : IComponentData
    {
        public Entity FastCapsulePrefab;
        public Entity BalancedCapsulePrefab;
        public Entity TankCapsulePrefab;
    }

    [InternalBufferCapacity(8)]
    public struct WaypointElement : IBufferElementData
    {
        public float3 Position;
    }

    public struct WaypointPatrolData : IComponentData
    {
        public int CurrentWaypointIndex;
        public float Speed;
        public float ArriveDistance;
    }

    public struct RandomHolder : IComponentData
    {
        public Unity.Mathematics.Random rng;
    }

    public struct WaveSpawnerState : IComponentData
    {
        public int CurrentWaveIndex;
        public float WaveTimer;
        public int TotalSpawned;
        public bool AllWavesSpawned;
    }

    public struct LifetimeData : IComponentData
    {
        public float RemainingTime;
    }

    public struct SpawnedCapsuleTag : IComponentData
    {
    }

    public struct RegenerationData : IComponentData
    {
        public float HealthRegeneratedPerUpdate;
    }

    public struct AttackerData : IComponentData
    {
        public Entity CurrentTarget;
        public float DamagePerSecond;
        public float AttackRange;
    }

    public struct DamageEvent
    {
        public Entity DamageTarget;
        public float Damage;
    }

    [ChunkSerializable]
    public struct DamageBufferHolder : IComponentData
    {
        public NativeList<DamageEvent> Damages;
    }

    // ==========================================
    // КОМПОНЕНТЫ СВЯЗИ ENTITY И GAMEOBJECT (Задание 5)
    // ==========================================

    /// <summary>
    /// Синглтон-компонент пользовательского ввода из мира GameObject в мир Entity.
    /// </summary>
    public struct TargetInputData : IComponentData
    {
        public float3 MovementDirection;
        public bool IsManualControlActive;
        public bool TriggerDashBoost;
    }

    /// <summary>
    /// Счетчик уничтоженных капсул (агрегируется в ECS).
    /// </summary>
    public struct CapsulesDestroyedStats : IComponentData
    {
        public int TotalDestroyed;
    }

    /// <summary>
    /// Предварительно агрегированный в Burst/Jobs синглтон телеметрии для чтения из HUD.
    /// </summary>
    public struct GameTelemetrySingleton : IComponentData
    {
        public float TargetCurrentHealth;
        public float TargetMaxHealth;
        public float NearestCapsuleHealth;
        public float NearestCapsuleDistance;
        public int ActiveCapsulesCount;
        public int DestroyedCapsulesCount;
        public int CurrentWaveIndex;
        public bool AllWavesSpawned;
        public int ChaseStateCount;
        public int AttackStateCount;
        public int RestStateCount;
        public int FlowFieldBlockedCells;
        public int FlowFieldSwampCells;
    }

    /// <summary>
    /// Промежуточная структура выборки расстояния и здоровья для параллельного сбора телеметрии.
    /// </summary>
    public struct CapsuleTelemetrySample
    {
        public float DistanceSq;
        public float Health;
    }

    // ==========================================
    // КОМПОНЕНТЫ ПОИСКА ПУТИ (FLOW FIELD) И STATE MACHINE (Задание 6)
    // ==========================================

    /// <summary>
    /// Общий маркерный интерфейс для компонентов-тегов состояний State Machine (слайд 6 методички 6).
    /// </summary>
    public interface IStateTag
    {
    }

    /// <summary>
    /// Состояние преследования цели по Flow Field.
    /// </summary>
    public struct CapsuleChaseState : IComponentData, IEnableableComponent, IStateTag
    {
    }

    /// <summary>
    /// Состояние сближения и атаки по цели в радиусе поражения.
    /// </summary>
    public struct CapsuleAttackState : IComponentData, IEnableableComponent, IStateTag
    {
    }

    /// <summary>
    /// Состояние отдыха и восстановления выносливости после истощения.
    /// </summary>
    public struct CapsuleRestState : IComponentData, IEnableableComponent, IStateTag
    {
    }

    /// <summary>
    /// Синглтон навигационной сетки и поля направлений Flow Field (управляется системой FlowFieldPathfindingSystem).
    /// </summary>
    [ChunkSerializable]
    public struct FlowFieldSingleton : IComponentData
    {
        public int GridWidth;
        public int GridHeight;
        public float CellSize;
        public float2 GridOrigin;
        public int TargetCellIndex;
        public int BlockedCellsCount;
        public int SwampCellsCount;
        public bool IsReady;
        public NativeArray<float2> FlowDirections;
        public NativeArray<byte> WalkableCells;
        public NativeArray<byte> BaseCosts;
    }

    /// <summary>
    /// Элемент приоритетной очереди для алгоритма Дейкстры при построении Flow Field.
    /// </summary>
    public struct FlowQueueNode
    {
        public int CellIndex;
        public int Cost;
    }
}
