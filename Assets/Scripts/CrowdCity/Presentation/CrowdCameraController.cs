using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace CrowdCity
{
    public class CrowdCameraController : MonoBehaviour
    {
        public float MinHeight = 20f;
        public float MaxHeight = 46f;
        public float PitchAngle = 54f;
        public float FollowSmoothSpeed = 7f;
        public float ZoomSmoothSpeed = 3f;

        private World _cachedWorld;
        private EntityQuery _teamQuery;
        private Vector3 _smoothedFocus;
        private float _currentHeight;

        private void Awake()
        {
            _currentHeight = MinHeight;
            _smoothedFocus = Vector3.zero;
        }

        private void LateUpdate()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            if (_cachedWorld != world)
            {
                _cachedWorld = world;
                _teamQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<MatchState>(),
                    ComponentType.ReadOnly<TeamStateElement>());
            }

            if (_teamQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _teamQuery.GetSingletonEntity();
            var teams = world.EntityManager.GetBuffer<TeamStateElement>(singleton);
            if (teams.Length <= CrowdConstants.TeamPlayer)
            {
                return;
            }

            var player = teams[CrowdConstants.TeamPlayer];
            Vector3 targetFocus = new Vector3(player.LeaderPos.x, 0f, player.LeaderPos.y);
            _smoothedFocus = Vector3.Lerp(_smoothedFocus, targetFocus, Mathf.Clamp01(Time.deltaTime * FollowSmoothSpeed));

            float sizeFactor = Mathf.Clamp01((player.MemberCount - 15f) / 650f);
            float targetHeight = Mathf.Lerp(MinHeight, MaxHeight, Mathf.Sqrt(sizeFactor));
            _currentHeight = Mathf.Lerp(_currentHeight, targetHeight, Mathf.Clamp01(Time.deltaTime * ZoomSmoothSpeed));

            float rad = PitchAngle * Mathf.Deg2Rad;
            float backDist = _currentHeight / Mathf.Tan(rad);

            transform.position = _smoothedFocus + new Vector3(0f, _currentHeight, -backDist);
            transform.rotation = Quaternion.Euler(PitchAngle, 0f, 0f);
        }
    }
}
