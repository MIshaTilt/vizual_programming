using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace CrowdCity
{
    public static class CrowdConstants
    {
        public const byte TeamNeutral = 0;
        public const byte TeamPlayer = 1;
        public const int MaxTeams = 9; // 0 = Neutral, 1 = Player, 2..8 = 7 AI Rivals

        public const int ClipIdle = 0;
        public const int ClipWalk = 1;
        public const int ClipRun = 2;
        public const int ClipCheer = 3;
        public const int ClipFight = 4;

        public const byte MatchMenu = 0;
        public const byte MatchPlaying = 1;
        public const byte MatchVictory = 2;
        public const byte MatchDefeat = 3;

        public const byte SoundRecruitNeutral = 0;
        public const byte SoundStealEnemy = 1;
        public const byte SoundTeamEliminated = 2;
        public const byte SoundCountdownTick = 3;
        public const byte SoundVictory = 4;
        public const byte SoundDefeat = 5;
        public const byte SoundFight = 6;

        public const float SpatialCellSize = 2.5f;
    }

    public struct CitizenData : IComponentData
    {
        public byte TeamId;
        public Entity MeshEntity;
        public float ConvertCooldown;
        public float WanderTimer;
        public float2 WanderDir;
        public float BaseSpeed;
        public float AnimPhaseOffset;
        public byte CurrentAnimIntent;
        public ushort FormationSlot;
        public float2 Velocity;
        public float FightTimer;
        public byte PendingTeamId;
        public float2 FightFocusPos;
    }

    public struct ObstacleRect
    {
        public float2 Min;
        public float2 Max;
    }

    public struct CityObstaclesBlob
    {
        public BlobArray<ObstacleRect> Rects;
    }

    public struct CityWaypointsBlob
    {
        public BlobArray<float2> Points;
    }

    public struct CrowdConfig : IComponentData
    {
        public Entity CitizenPrefab;
        public Entity CitizenPrefabCP;
        public Entity CitizenPrefabSI;
        public Entity CitizenPrefabBurberry;
        public int InitialNeutralCount;
        public int InitialTeamSize;
        public int AITeamCount;
        public float MapHalfSize;
        public float MatchDuration;
        public float NeutralCaptureRadius;
        public float EnemyCaptureRadius;
        public float SeparationRadius;
        public float FormationSpacing;
        public float BaseMoveSpeed;
        public float NeutralWalkSpeed;
        public BlobAssetReference<CityObstaclesBlob> ObstaclesBlob;
        public BlobAssetReference<CityWaypointsBlob> WaypointsBlob;
    }

    [InternalBufferCapacity(9)]
    public struct TeamStateElement : IBufferElementData
    {
        public byte TeamId;
        public byte ClubId;
        public float4 Color;
        public float2 LeaderPos;
        public float2 LeaderVelocity;
        public float2 MoveDir;
        public float2 TargetPos;
        public float AiDecisionTimer;
        public int MemberCount;
        public int PeakCount;
        public byte IsAlive;
        public byte IsPlayer;
    }

    [InternalBufferCapacity(32)]
    public struct SoundEventElement : IBufferElementData
    {
        public byte Type;
        public float Intensity;
    }

    [InternalBufferCapacity(32)]
    public struct FightFxEvent : IBufferElementData
    {
        public float2 Position;
        public float4 ColorA;
        public float4 ColorB;
    }

    public struct MatchState : IComponentData
    {
        public byte Phase;
        public float TimeRemaining;
        public int TotalAbsorbedByPlayer;
        public int TotalActiveCitizens;
        public byte WinnerTeamId;
        public byte SelectedPlayerClubId;
        public byte StartRequested;
        public byte RestartRequested;
        public byte ClubApplyRequested;
        public byte ReturnToMenuRequested;
        public byte InitialSpawnDone;
        public int LastCountdownSecond;
    }

    public struct PlayerInputData : IComponentData
    {
        public float2 MoveInput;
    }

    public struct RandomStateData : IComponentData
    {
        public Unity.Mathematics.Random Rng;
    }

    public struct SpatialAgent
    {
        public Entity Entity;
        public Entity MeshEntity;
        public float2 Pos;
        public byte TeamId;
        public float ConvertCooldown;
        public float FightTimer;
    }

    public struct ConvertEvent
    {
        public Entity Citizen;
        public Entity MeshEntity;
        public Entity Attacker;
        public float2 ClashPos;
        public byte OldTeam;
        public byte NewTeam;
        public byte IsFightStart;
    }

    [ChunkSerializable]
    public struct SpatialGridHolder : IComponentData
    {
        public NativeParallelMultiHashMap<int2, SpatialAgent> Grid;
    }

    [ChunkSerializable]
    public struct ConvertBufferHolder : IComponentData
    {
        public NativeList<ConvertEvent> Events;
    }

    public static class ObstacleMath
    {
        public static int2 GetCell(float2 pos)
        {
            return (int2)math.floor(pos / CrowdConstants.SpatialCellSize);
        }

        public static void ResolveObstacles(
            ref float2 pos,
            float radius,
            float mapHalfSize,
            ref CityObstaclesBlob obstacles)
        {
            float limit = mapHalfSize - radius;
            pos = math.clamp(pos, new float2(-limit, -limit), new float2(limit, limit));

            for (int i = 0; i < obstacles.Rects.Length; i++)
            {
                ObstacleRect rect = obstacles.Rects[i];
                float2 closest = math.clamp(pos, rect.Min, rect.Max);
                float2 delta = pos - closest;
                float distSq = math.lengthsq(delta);

                if (distSq < radius * radius)
                {
                    if (distSq > 1e-6f)
                    {
                        float dist = math.sqrt(distSq);
                        pos = closest + (delta / dist) * radius;
                    }
                    else
                    {
                        // Inside AABB: push out along shallowest axis
                        float left = pos.x - rect.Min.x;
                        float right = rect.Max.x - pos.x;
                        float bottom = pos.y - rect.Min.y;
                        float top = rect.Max.y - pos.y;

                        float minPen = math.min(math.min(left, right), math.min(bottom, top));
                        if (minPen == left) pos.x = rect.Min.x - radius;
                        else if (minPen == right) pos.x = rect.Max.x + radius;
                        else if (minPen == bottom) pos.y = rect.Min.y - radius;
                        else pos.y = rect.Max.y + radius;
                    }
                }
            }

            pos = math.clamp(pos, new float2(-limit, -limit), new float2(limit, limit));
        }

        public static bool IsInsideAnyObstacle(float2 pos, float margin, ref CityObstaclesBlob obstacles)
        {
            for (int i = 0; i < obstacles.Rects.Length; i++)
            {
                ObstacleRect rect = obstacles.Rects[i];
                if (pos.x >= rect.Min.x - margin && pos.x <= rect.Max.x + margin &&
                    pos.y >= rect.Min.y - margin && pos.y <= rect.Max.y + margin)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public static class CrowdFormationMath
    {
        /// <summary>
        /// Computes a uniform Vogel-spiral formation offset in XZ around the team leader.
        /// </summary>
        public static float2 GetFormationOffset(ushort slot, int entityIndex, float spacing = 0.56f)
        {
            const float goldenAngle = 2.39996323f; // pi * (3 - sqrt(5))
            float s = math.max(0.30f, spacing);
            float r = (slot == 0) ? 0f : s * math.sqrt(slot + 0.35f);
            float theta = slot * goldenAngle;
            float jitterAng = (entityIndex * 2.17f) % 6.283185f;
            float jitterMag = 0.08f * ((entityIndex & 3) * 0.33f);
            return new float2(
                math.cos(theta) * r + math.cos(jitterAng) * jitterMag,
                math.sin(theta) * r + math.sin(jitterAng) * jitterMag);
        }
    }
}
