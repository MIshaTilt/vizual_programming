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

        [Serializable]
        public class ClubOptionButton
        {
            public byte ClubId;
            public Button Button;
            public Image Background;
            public Image Swatch;
            public Text Label;
        }

        [Header("Panels")]
        public GameObject StartPanel;
        public GameObject HudPanel;
        public GameObject EndPanel;

        [Header("Buttons & Club Selector")]
        public Button PlayButton;
        public Image PlayButtonBackground;
        public Button RestartButton;
        public Button ChangeClubButton;
        public Text SelectedClubHintText;
        public List<ClubOptionButton> ClubButtons = new List<ClubOptionButton>();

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
        private byte _selectedClubId = CrowdConstants.TeamPlayer;
        private bool _pendingClubPush;

        public static readonly string[] ClubNames =
        {
            "Прохожие",
            "Динамо",
            "Спартак",
            "Урал",
            "Краснодар",
            "Фиорентина",
            "Ростов",
            "Зенит",
            "Палермо"
        };

        public static readonly Color[] ClubColors =
        {
            new Color(0.84f, 0.85f, 0.88f, 1f),
            new Color(0.14f, 0.56f, 1.00f, 1f),
            new Color(0.96f, 0.24f, 0.24f, 1f),
            new Color(1.00f, 0.56f, 0.12f, 1f),
            new Color(0.16f, 0.82f, 0.42f, 1f),
            new Color(0.68f, 0.28f, 0.96f, 1f),
            new Color(0.98f, 0.82f, 0.14f, 1f),
            new Color(0.10f, 0.86f, 0.90f, 1f),
            new Color(0.96f, 0.28f, 0.72f, 1f)
        };

        private readonly List<(int teamIndex, byte clubId, int count, float4 color, bool isPlayer)> _sortedTeams =
            new List<(int, byte, int, float4, bool)>(9);

        private void Awake()
        {
            if (ClubButtons.Count == 0 && StartPanel != null)
            {
                BuildRuntimeClubSelectorFallback();
            }

            if (PlayButton != null)
            {
                if (PlayButtonBackground == null)
                {
                    PlayButtonBackground = PlayButton.GetComponent<Image>();
                }
                PlayButton.onClick.AddListener(OnPlayClicked);
            }
            if (RestartButton != null)
            {
                RestartButton.onClick.AddListener(OnRestartClicked);
            }
            if (ChangeClubButton != null)
            {
                ChangeClubButton.onClick.AddListener(OnChangeClubClicked);
            }

            for (int i = 0; i < ClubButtons.Count; i++)
            {
                var opt = ClubButtons[i];
                if (opt != null && opt.Button != null)
                {
                    byte cid = opt.ClubId;
                    opt.Button.onClick.AddListener(() => SelectClub(cid));
                }
            }

            if (MainCamera == null)
            {
                MainCamera = Camera.main;
            }

            UpdateClubSelectionVisuals();
        }

        public void SelectClub(byte clubId)
        {
            _selectedClubId = (byte)Mathf.Clamp(clubId, 1, 8);
            _pendingClubPush = true;
            UpdateClubSelectionVisuals();
            TryPushSelectedClubToEcs();
        }

        private bool TryPushSelectedClubToEcs()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || _matchQuery == default || _matchQuery.IsEmptyIgnoreFilter)
            {
                return false;
            }

            Entity singleton = _matchQuery.GetSingletonEntity();
            var match = world.EntityManager.GetComponentData<MatchState>(singleton);
            match.SelectedPlayerClubId = _selectedClubId;
            match.ClubApplyRequested = 1;
            world.EntityManager.SetComponentData(singleton, match);
            _pendingClubPush = false;
            return true;
        }

        private void UpdateClubSelectionVisuals()
        {
            Color chosenCol = _selectedClubId < ClubColors.Length
                ? ClubColors[_selectedClubId]
                : ClubColors[1];

            for (int i = 0; i < ClubButtons.Count; i++)
            {
                var opt = ClubButtons[i];
                if (opt == null) continue;

                bool selected = opt.ClubId == _selectedClubId;
                Color clubCol = opt.ClubId < ClubColors.Length ? ClubColors[opt.ClubId] : Color.white;

                if (opt.Background != null)
                {
                    opt.Background.color = selected
                        ? Color.Lerp(new Color(0.18f, 0.23f, 0.34f, 1f), clubCol, 0.35f)
                        : new Color(0.15f, 0.19f, 0.27f, 0.92f);
                }
                if (opt.Swatch != null)
                {
                    opt.Swatch.color = clubCol;
                }
                if (opt.Label != null)
                {
                    opt.Label.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
                    opt.Label.color = selected ? Color.white : new Color(0.84f, 0.88f, 0.94f, 1f);
                }
            }

            if (PlayButtonBackground != null)
            {
                PlayButtonBackground.color = chosenCol;
            }

            if (SelectedClubHintText != null)
            {
                string clubName = _selectedClubId < ClubNames.Length ? ClubNames[_selectedClubId] : "Динамо";
                SelectedClubHintText.text = $"Выбранный клуб: {clubName}";
                SelectedClubHintText.color = Color.Lerp(Color.white, chosenCol, 0.45f);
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
            match.SelectedPlayerClubId = _selectedClubId;
            match.ClubApplyRequested = 1;
            match.StartRequested = 1;
            world.EntityManager.SetComponentData(singleton, match);
            _pendingClubPush = false;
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
            match.SelectedPlayerClubId = _selectedClubId;
            match.ReturnToMenuRequested = 0;
            match.RestartRequested = 1;
            world.EntityManager.SetComponentData(singleton, match);
        }

        private void OnChangeClubClicked()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated || _matchQuery == default || _matchQuery.IsEmptyIgnoreFilter)
            {
                return;
            }

            Entity singleton = _matchQuery.GetSingletonEntity();
            var match = world.EntityManager.GetComponentData<MatchState>(singleton);
            match.SelectedPlayerClubId = _selectedClubId;
            match.ReturnToMenuRequested = 1;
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

            if (_pendingClubPush)
            {
                TryPushSelectedClubToEcs();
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
                PlayerCountText.color = new Color(playerTeam.Color.x, playerTeam.Color.y, playerTeam.Color.z, 1f);
            }

            // Build sorted leaderboard (Teams 1..8)
            _sortedTeams.Clear();
            for (int t = 1; t < teams.Length; t++)
            {
                if (teams[t].IsAlive == 1 || t == CrowdConstants.TeamPlayer)
                {
                    byte clubId = teams[t].ClubId != 0 ? teams[t].ClubId : (byte)t;
                    _sortedTeams.Add((t, clubId, teams[t].MemberCount, teams[t].Color, t == CrowdConstants.TeamPlayer));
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
                        string clubName = item.clubId < ClubNames.Length ? ClubNames[item.clubId] : $"Клуб {item.clubId}";
                        row.NameText.text = item.isPlayer ? $"{i + 1}. {clubName} (Вы)" : $"{i + 1}. {clubName}";
                        row.NameText.fontStyle = item.isPlayer ? FontStyle.Bold : FontStyle.Normal;
                    }
                    if (row.CountText != null) row.CountText.text = item.count.ToString();
                    if (row.Background != null)
                    {
                        row.Background.color = item.isPlayer
                            ? new Color(teamColor.r, teamColor.g, teamColor.b, 0.36f)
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

                byte playerClubId = playerTeam.ClubId != 0 ? playerTeam.ClubId : (byte)1;
                string playerClubName = playerClubId < ClubNames.Length ? ClubNames[playerClubId] : "Динамо";
                if (EndRankText != null) EndRankText.text = $"{playerClubName} — Место #{rank} из {math.max(1, _sortedTeams.Count)}";
                if (EndScoreText != null) EndScoreText.text = $"Итоговая фирма: {playerTeam.MemberCount} (пик: {playerTeam.PeakCount})";
                if (EndAbsorbedText != null) EndAbsorbedText.text = $"Переманено в стычках: {match.TotalAbsorbedByPlayer}";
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

        // Seamless runtime UI fallback if CrowdCityScene hasn't been rebuilt yet
        private void BuildRuntimeClubSelectorFallback()
        {
            Transform startCard = StartPanel.transform.Find("StartCard");
            if (startCard == null) return;

            Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null) uiFont = Font.CreateDynamicFontFromOSFont("Arial", 20);

            startCard.GetComponent<RectTransform>().sizeDelta = new Vector2(820f, 580f);

            var title = startCard.Find("Title") as RectTransform;
            if (title != null) title.anchoredPosition = new Vector2(0f, 222f);
            var desc = startCard.Find("Desc") as RectTransform;
            if (desc != null) desc.anchoredPosition = new Vector2(0f, 152f);
            if (PlayButton != null)
            {
                var pr = PlayButton.GetComponent<RectTransform>();
                pr.anchoredPosition = new Vector2(0f, -198f);
                pr.sizeDelta = new Vector2(300f, 70f);
            }

            SelectedClubHintText = CreateRuntimeText("SelectedClubHint", startCard, "Выбранный клуб: Динамо", 21, FontStyle.Bold, Color.white, uiFont);
            SelectedClubHintText.rectTransform.anchoredPosition = new Vector2(0f, -118f);
            SelectedClubHintText.rectTransform.sizeDelta = new Vector2(600f, 36f);

            for (int i = 0; i < 8; i++)
            {
                byte clubId = (byte)(i + 1);
                int col = i % 4;
                int row = i / 4;
                float x = -285f + col * 190f;
                float y = 36f - row * 72f;

                var btnGO = new GameObject($"ClubBtn_{clubId}");
                btnGO.transform.SetParent(startCard, false);
                var rt = btnGO.AddComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(176f, 58f);

                var bg = btnGO.AddComponent<Image>();
                bg.color = new Color(0.15f, 0.19f, 0.27f, 0.92f);
                var btn = btnGO.AddComponent<Button>();

                var swGO = new GameObject("Swatch");
                swGO.transform.SetParent(btnGO.transform, false);
                var swRt = swGO.AddComponent<RectTransform>();
                swRt.anchorMin = new Vector2(0f, 0f);
                swRt.anchorMax = new Vector2(0f, 1f);
                swRt.pivot = new Vector2(0f, 0.5f);
                swRt.anchoredPosition = Vector2.zero;
                swRt.sizeDelta = new Vector2(12f, 0f);
                var swImg = swGO.AddComponent<Image>();
                swImg.color = ClubColors[clubId];
                swImg.raycastTarget = false;

                var lbl = CreateRuntimeText("Label", btnGO.transform, ClubNames[clubId], 19, FontStyle.Normal, Color.white, uiFont);
                lbl.rectTransform.anchorMin = Vector2.zero;
                lbl.rectTransform.anchorMax = Vector2.one;
                lbl.rectTransform.offsetMin = new Vector2(16f, 0f);
                lbl.rectTransform.offsetMax = new Vector2(-6f, 0f);

                ClubButtons.Add(new ClubOptionButton
                {
                    ClubId = clubId,
                    Button = btn,
                    Background = bg,
                    Swatch = swImg,
                    Label = lbl
                });
            }

            if (EndPanel != null && ChangeClubButton == null)
            {
                Transform endCard = EndPanel.transform.Find("EndCard");
                if (endCard != null)
                {
                    endCard.GetComponent<RectTransform>().sizeDelta = new Vector2(640f, 500f);
                    if (RestartButton != null)
                    {
                        var rr = RestartButton.GetComponent<RectTransform>();
                        rr.anchoredPosition = new Vector2(0f, -112f);
                        rr.sizeDelta = new Vector2(320f, 66f);
                    }

                    var chGO = new GameObject("ChangeClubButton");
                    chGO.transform.SetParent(endCard, false);
                    var chRt = chGO.AddComponent<RectTransform>();
                    chRt.anchoredPosition = new Vector2(0f, -190f);
                    chRt.sizeDelta = new Vector2(320f, 54f);
                    var chBg = chGO.AddComponent<Image>();
                    chBg.color = new Color(0.24f, 0.30f, 0.42f, 1f);
                    ChangeClubButton = chGO.AddComponent<Button>();

                    var chLbl = CreateRuntimeText("Label", chGO.transform, "ВЫБРАТЬ КЛУБ", 23, FontStyle.Bold, Color.white, uiFont);
                    chLbl.rectTransform.anchorMin = Vector2.zero;
                    chLbl.rectTransform.anchorMax = Vector2.one;
                    chLbl.rectTransform.offsetMin = Vector2.zero;
                    chLbl.rectTransform.offsetMax = Vector2.zero;
                }
            }
        }

        private static Text CreateRuntimeText(string name, Transform parent, string content, int fontSize, FontStyle style, Color col, Font font)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var t = go.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }
    }
}
