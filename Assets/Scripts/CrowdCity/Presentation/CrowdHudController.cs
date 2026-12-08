using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.UI;

namespace CrowdCity
{
    public class CrowdHudController : MonoBehaviour
    {
        [Serializable]
        public class LeaderboardRow
        {
            public GameObject Root;
            public Image Background;
            public Image Swatch;
            public Text NameText;
            public Text CountText;
        }

        [Serializable]
        public class FloatingBadge
        {
            public RectTransform Rect;
            public Image Background;
            public Text CountText;
            public RectTransform ArrowRect;
            public Image ArrowImage;
        }

        [Header("Panels")]
        public GameObject StartPanel;
        public GameObject HudPanel;
        public GameObject EndPanel;

        [Header("Buttons")]
        public Button PlayButton;
        public Button RestartButton;

        [Header("Top HUD")]
        public Text TimerText;
        public Text PlayerCountText;
        public Text StatsText;

        [Header("End Screen")]
        public Text EndTitleText;
        public Text EndRankText;
        public Text EndScoreText;
        public Text EndAbsorbedText;

        [Header("Leaderboard & World Indicators")]
        public List<LeaderboardRow> LeaderboardRows = new List<LeaderboardRow>();
        public List<FloatingBadge> CrowdBadges = new List<FloatingBadge>();
        public Camera MainCamera;

        private World _cachedWorld;
        private EntityQuery _matchQuery;
        private float _fpsAccumulator;
        private int _fpsFrames;
        private int _displayedFps = 60;

        private static readonly string[] TeamNames =
        {
            "Нейтралы",
            "Вы",
            "Красные",
            "Оранжевые",
            "Зелёные",
            "Фиолетовые",
            "Золотые",
            "Голубые",
            "Розовые"
        };

        private readonly List<(int index, int count, float4 color, bool isPlayer)> _sortedTeams = new List<(int, int, float4, bool)>(9);

        private void Awake()
        {
            if (PlayButton != null)
            {
                PlayButton.onClick.AddListener(OnPlayClicked);
            }
            if (RestartButton != null)
            {
                RestartButton.onClick.AddListener(OnRestartClicked);
            }
            if (MainCamera == null)
            {
                MainCamera = Camera.main;
            }
        }

        private void OnPlayClicked()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || _matchQuery == default || _matchQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _matchQuery.GetSingletonEntity();
            var match = world.EntityManager.GetComponentData<MatchState>(singleton);
            match.StartRequested = 1;
            world.EntityManager.SetComponentData(singleton, match);
        }

        private void OnRestartClicked()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || _matchQuery == default || _matchQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _matchQuery.GetSingletonEntity();
            var match = world.EntityManager.GetComponentData<MatchState>(singleton);
            match.RestartRequested = 1;
            world.EntityManager.SetComponentData(singleton, match);
        }

        private void Update()
        {
            _fpsAccumulator += Time.unscaledDeltaTime;
            _fpsFrames++;
            if (_fpsAccumulator >= 0.4f)
            {
                _displayedFps = Mathf.RoundToInt(_fpsFrames / _fpsAccumulator);
                _fpsAccumulator = 0f;
                _fpsFrames = 0;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
            {
                return;
            }

            if (_cachedWorld != world)
            {
                _cachedWorld = world;
                _matchQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadWrite<MatchState>(),
                    ComponentType.ReadOnly<TeamStateElement>());
            }

            if (_matchQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _matchQuery.GetSingletonEntity();
            var match = world.EntityManager.GetComponentData<MatchState>(singleton);
            var teams = world.EntityManager.GetBuffer<TeamStateElement>(singleton);

            bool isMenu = match.Phase == CrowdConstants.MatchMenu;
            bool isPlaying = match.Phase == CrowdConstants.MatchPlaying;
            bool isEnded = match.Phase == CrowdConstants.MatchVictory || match.Phase == CrowdConstants.MatchDefeat;

            if (StartPanel != null) StartPanel.SetActive(isMenu);
            if (HudPanel != null) HudPanel.SetActive(isPlaying);
            if (EndPanel != null) EndPanel.SetActive(isEnded);

            if (StatsText != null)
            {
                StatsText.text = $"Entities: {match.TotalActiveCitizens}  |  FPS: {_displayedFps}";
            }

            if (teams.Length <= CrowdConstants.TeamPlayer)
            {
                return;
            }

            int totalSecs = Mathf.CeilToInt(match.TimeRemaining);
            int mins = totalSecs / 60;
            int secs = totalSecs % 60;
            if (TimerText != null)
            {
                TimerText.text = $"{mins:00}:{secs:00}";
                TimerText.color = totalSecs <= 10 ? new Color(1f, 0.35f, 0.35f) : Color.white;
            }

            var playerTeam = teams[CrowdConstants.TeamPlayer];
            if (PlayerCountText != null)
            {
                PlayerCountText.text = playerTeam.MemberCount.ToString();
            }

            // Build sorted leaderboard (Teams 1..7)
            _sortedTeams.Clear();
            for (int t = 1; t < teams.Length; t++)
            {
                if (teams[t].IsAlive == 1 || t == CrowdConstants.TeamPlayer)
                {
                    _sortedTeams.Add((t, teams[t].MemberCount, teams[t].Color, t == CrowdConstants.TeamPlayer));
                }
            }
            _sortedTeams.Sort((a, b) => b.count.CompareTo(a.count));

            for (int i = 0; i < LeaderboardRows.Count; i++)
            {
                var row = LeaderboardRows[i];
                if (row == null || row.Root == null) continue;

                if (i < _sortedTeams.Count && isPlaying)
                {
                    row.Root.SetActive(true);
                    var item = _sortedTeams[i];
                    Color teamColor = new Color(item.color.x, item.color.y, item.color.z, 1f);
                    if (row.Swatch != null) row.Swatch.color = teamColor;
                    if (row.NameText != null)
                    {
                        string tName = item.index < TeamNames.Length ? TeamNames[item.index] : $"Команда {item.index}";
                        row.NameText.text = $"{i + 1}. {tName}";
                        row.NameText.fontStyle = item.isPlayer ? FontStyle.Bold : FontStyle.Normal;
                    }
                    if (row.CountText != null) row.CountText.text = item.count.ToString();
                    if (row.Background != null)
                    {
                        row.Background.color = item.isPlayer
                            ? new Color(0.14f, 0.56f, 1f, 0.38f)
                            : new Color(0.08f, 0.10f, 0.14f, 0.62f);
                    }
                }
                else
                {
                    row.Root.SetActive(false);
                }
            }

            // Floating world-space crowd badges & off-screen arrows
            UpdateCrowdBadges(teams, isPlaying);

            // End screen summary
            if (isEnded)
            {
                bool won = match.Phase == CrowdConstants.MatchVictory;
                if (EndTitleText != null)
                {
                    EndTitleText.text = won ? "ПОБЕДА!" : "ПОРАЖЕНИЕ";
                    EndTitleText.color = won ? new Color(0.25f, 0.92f, 0.48f) : new Color(1f, 0.35f, 0.35f);
                }

                int rank = 1;
                for (int i = 0; i < _sortedTeams.Count; i++)
                {
                    if (_sortedTeams[i].isPlayer)
                    {
                        rank = i + 1;
                        break;
                    }
                }

                if (EndRankText != null) EndRankText.text = $"Место: #{rank} из {math.max(1, _sortedTeams.Count)}";
                if (EndScoreText != null) EndScoreText.text = $"Итоговая толпа: {playerTeam.MemberCount} (пик: {playerTeam.PeakCount})";
                if (EndAbsorbedText != null) EndAbsorbedText.text = $"Поглощено за матч: {match.TotalAbsorbedByPlayer}";
            }
        }

        private void UpdateCrowdBadges(DynamicBuffer<TeamStateElement> teams, bool show)
        {
            Camera cam = MainCamera != null ? MainCamera : Camera.main;
            if (cam == null)
            {
                return;
            }

            float w = Screen.width;
            float h = Screen.height;
            float pad = 42f;

            for (int i = 0; i < CrowdBadges.Count; i++)
            {
                var badge = CrowdBadges[i];
                if (badge == null || badge.Rect == null) continue;

                int teamIdx = i + 1;
                if (!show || teamIdx >= teams.Length || teams[teamIdx].IsAlive == 0)
                {
                    badge.Rect.gameObject.SetActive(false);
                    continue;
                }

                var t = teams[teamIdx];
                badge.Rect.gameObject.SetActive(true);

                Color teamColor = new Color(t.Color.x, t.Color.y, t.Color.z, 0.92f);
                if (badge.Background != null) badge.Background.color = teamColor;
                if (badge.CountText != null) badge.CountText.text = t.MemberCount.ToString();

                Vector3 worldPos = new Vector3(t.LeaderPos.x, 3.2f, t.LeaderPos.y);
                Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
                if (screenPos.z < 0f)
                {
                    screenPos.x = w - screenPos.x;
                    screenPos.y = h - screenPos.y;
                }

                bool onScreen = screenPos.z > 0f &&
                                screenPos.x >= pad && screenPos.x <= w - pad &&
                                screenPos.y >= pad && screenPos.y <= h - pad;

                if (onScreen)
                {
                    badge.Rect.position = new Vector3(screenPos.x, screenPos.y, 0f);
                    if (badge.ArrowRect != null) badge.ArrowRect.gameObject.SetActive(false);
                }
                else
                {
                    Vector2 clamped = new Vector2(
                        Mathf.Clamp(screenPos.x, pad, w - pad),
                        Mathf.Clamp(screenPos.y, pad, h - pad));
                    badge.Rect.position = new Vector3(clamped.x, clamped.y, 0f);

                    if (badge.ArrowRect != null)
                    {
                        badge.ArrowRect.gameObject.SetActive(teamIdx != CrowdConstants.TeamPlayer);
                        Vector2 dir = (new Vector2(screenPos.x, screenPos.y) - new Vector2(w * 0.5f, h * 0.5f)).normalized;
                        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                        badge.ArrowRect.localRotation = Quaternion.Euler(0f, 0f, ang);
                        if (badge.ArrowImage != null) badge.ArrowImage.color = teamColor;
                    }
                }
            }
        }
    }
}
