#if UNITY_5_3_OR_NEWER
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Elements.Battle;
using Newtonsoft.Json;
using SFB;
using TinyPinyin;
using UnityEngine;
using UnityEngine.UI;

namespace PCRCaculator.Guild
{
    /// <summary>
    /// Brute-force UI panel for GuildScene that enumerates 5-unit team combinations and all 2^5 = 32
    /// simple SET ('O') / AUTO ('A') strategies via the companion PCRCalculatorServer.
    /// </summary>
    public sealed class SimpleStrategyPanel : MonoBehaviour
    {
        private enum EnhanceMode
        {
            AutoGlobalFirst = 0,
            GlobalOnly = 1,
            CurrentTeamOnly = 2
        }

        private sealed class UnitCandidateEntry
        {
            public int UnitId;
            public string DisplayName;
            public string SearchBlob;
            public string PinyinBlob;
            public int SearchAreaWidth;
            public PositionType PositionType;
            public List<int> TalentIds;
            public int MaxRarity;
        }

        private sealed class UnitCardView
        {
            public int UnitId;
            public GameObject Root;
            public Image Background;
            public Image Border;
            public Text SelectedTag;
        }

        private sealed class ResultRowView
        {
            public GameObject Root;
            public Image Background;
            public Text RankText;
            public Text TeamText;
            public Text DamageText;
            public Text StrategyText;
            public Button DetailButton;
            public Button ApplyButton;
        }

        private sealed class DetailRowView
        {
            public GameObject Root;
            public Image Background;
            public Text RankText;
            public Text StrategyText;
            public Text DamageText;
            public Text StatusText;
            public Button ApplyButton;
        }

        private const int TeamSize = SimpleStrategyHelper.DefaultTeamSize;
        private const int ChunkTeamCount = 4;
        private const int ConfirmTeamThreshold = 500;
        private const int MaxDisplayedRows = 200;

        private static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.68f);
        private static readonly Color PanelColor = new Color(0.11f, 0.13f, 0.17f, 0.98f);
        private static readonly Color SectionColor = new Color(0.15f, 0.17f, 0.22f, 1f);
        private static readonly Color CardColor = new Color(0.18f, 0.21f, 0.27f, 1f);
        private static readonly Color SelectedCardColor = new Color(0.17f, 0.30f, 0.24f, 1f);
        private static readonly Color SelectedBorderColor = new Color(0.95f, 0.68f, 0.20f, 1f);
        private static readonly Color IdleBorderColor = new Color(0.28f, 0.32f, 0.40f, 1f);
        private static readonly Color PrimaryButtonColor = new Color(0.18f, 0.50f, 0.27f, 1f);
        private static readonly Color DangerButtonColor = new Color(0.72f, 0.22f, 0.22f, 1f);
        private static readonly Color AccentButtonColor = new Color(0.22f, 0.40f, 0.65f, 1f);
        private static readonly Color FilterActiveColor = new Color(0.84f, 0.50f, 0.16f, 1f);
        private static readonly Color FilterIdleColor = new Color(0.23f, 0.26f, 0.33f, 1f);

        private static SimpleStrategyPanel instance;

        private GuildManager guildManager;
        private Text fontTemplate;
        private bool uiBuilt;
        private bool catalogInitialized;
        private bool hasInitializedDefaultPool;

        private GameObject panelRoot;
        private Text bossInfoText;
        private InputField searchInput;
        private readonly List<Button> talentFilterButtons = new List<Button>();
        private readonly List<Button> positionFilterButtons = new List<Button>();
        private Text poolCountText;
        private RectTransform unitGridContent;

        private Button growthModeButton;
        private Text growthModeLabel;
        private Button enhanceModeButton;
        private Text enhanceModeLabel;
        private Button seedModeButton;
        private Text seedModeLabel;
        private InputField seedInput;
        private InputField sampleCountInput;
        private Text enhanceSummaryText;

        private Button startCancelButton;
        private Image startCancelImage;
        private Text startCancelLabel;
        private Button exportCsvButton;
        private Image progressFill;
        private Text statusText;
        private RectTransform resultListContent;
        private Text truncationNoticeText;

        private GameObject detailOverlay;
        private Text detailTitleText;
        private Text detailStatusText;
        private RectTransform detailListContent;
        private readonly List<DetailRowView> detailRows = new List<DetailRowView>();

        private readonly List<UnitCandidateEntry> allCandidates = new List<UnitCandidateEntry>();
        private readonly Dictionary<int, UnitCandidateEntry> candidateMap = new Dictionary<int, UnitCandidateEntry>();
        private readonly Dictionary<int, UnitCardView> cardViews = new Dictionary<int, UnitCardView>();
        private readonly HashSet<int> selectedUnitIds = new HashSet<int>();
        private readonly Dictionary<int, List<string>> aliasByUnitId = new Dictionary<int, List<string>>();
        private readonly Dictionary<int, List<string>> pinyinByUnitId = new Dictionary<int, List<string>>();

        private readonly List<ResultRowView> resultRowPool = new List<ResultRowView>();
        private readonly List<SimpleTeamBestResult> currentResults = new List<SimpleTeamBestResult>();
        private readonly Dictionary<int, UnitData> lastEvaluatedUnits = new Dictionary<int, UnitData>();

        private int activeTalentFilter;
        private int activePositionFilter;
        private bool useMaxGrowth = true;
        private EnhanceMode enhanceMode = EnhanceMode.AutoGlobalFirst;
        private bool useFixedSeed = true;
        private bool isEnumerating;
        private bool isLoadingDetail;

        private Coroutine enumerationCoroutine;
        private Coroutine detailCoroutine;
        private CancellationTokenSource enumerationCts;
        private CancellationTokenSource detailCts;
        private RemoteSimulator activeSimulator;
        private RemoteSimulator detailSimulator;

        private int lastSampleCount = 1;
        private List<int> lastUsedSeeds = new List<int>();
        private GuildRandomData lastRandomSettings;
        private TeamEnhanceConfiguration lastTeamEnhance;
        private List<int> lastGuildEnemyList;
        private int lastBattleTime = 90;
        private int lastWaveGroupId;
        private bool lastIsTalentQuest;
        private GuildPlayerGroupData lastLabyrinthSnapshot;

        /// <summary>
        /// Clones the native sidebar button in GuildScene so users can open the brute-force enumerator panel.
        /// Safe to call multiple times (idempotent).
        /// </summary>
        public static void AttachEntryButton(GuildManager manager)
        {
            if (manager == null || manager.version == null)
                return;

            var sidebar = manager.version.transform.parent;
            if (sidebar == null || sidebar.Find("SimpleStrategyButton") != null)
                return;

            Transform templateTransform = sidebar.Find("设置阵容");
            if (templateTransform == null)
            {
                var fallbackButton = sidebar.GetComponentInChildren<Button>(true);
                if (fallbackButton == null)
                    return;
                templateTransform = fallbackButton.transform;
            }

            var buttonObj = Instantiate(templateTransform.gameObject, sidebar);
            buttonObj.name = "SimpleStrategyButton";
            buttonObj.transform.localScale = Vector3.one;

            int targetIndex = templateTransform.GetSiblingIndex() + 1;
            buttonObj.transform.SetSiblingIndex(Mathf.Min(targetIndex, sidebar.childCount - 1));

            var label = buttonObj.GetComponentInChildren<Text>(true);
            if (label != null)
                label.text = "简易穷举";

            var button = buttonObj.GetComponent<Button>();
            if (button != null)
            {
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(() => Open(manager));
            }
        }

        /// <summary>
        /// Opens (or builds and opens) the brute-force enumeration modal panel for the given GuildManager.
        /// </summary>
        public static void Open(GuildManager manager)
        {
            if (manager == null)
                return;

            if (instance == null)
            {
                Transform hostParent = BaseBackManager.Instance != null && BaseBackManager.Instance.latestUIback != null
                    ? BaseBackManager.Instance.latestUIback.transform
                    : manager.transform.root;

                var host = new GameObject("SimpleStrategyPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(SimpleStrategyPanel));
                host.transform.SetParent(hostParent, false);
                var hostRect = host.GetComponent<RectTransform>();
                StretchFull(hostRect);

                var backdropImage = host.GetComponent<Image>();
                backdropImage.color = BackdropColor;
                backdropImage.raycastTarget = true;

                instance = host.GetComponent<SimpleStrategyPanel>();
                instance.panelRoot = host;
                instance.guildManager = manager;
                instance.fontTemplate = manager.BossText != null ? manager.BossText : manager.version;
                instance.BuildUI();
            }

            instance.guildManager = manager;
            instance.fontTemplate = manager.BossText != null ? manager.BossText : manager.version;
            instance.gameObject.SetActive(true);
            instance.transform.SetAsLastSibling();
            instance.RefreshOnOpen();
        }

        private void OnDestroy()
        {
            CancelEnumeration();
            CancelDetailQuery();
            if (instance == this)
                instance = null;
        }

        private void BuildUI()
        {
            if (uiBuilt)
                return;

            var window = CreatePanelBox("Window", transform, 1180f, 660f, PanelColor);
            var windowRect = window.GetComponent<RectTransform>();
            AddOutline(window, new Color(0.30f, 0.35f, 0.45f, 1f), 1.5f);

            BuildHeader(windowRect);
            var body = CreateRegion("Body", windowRect, Vector2.zero, new Vector2(1f, 1f), new Vector2(12f, 12f), new Vector2(-12f, -56f));
            BuildLeftColumn(body);
            BuildRightColumn(body);
            BuildDetailOverlay(windowRect);

            uiBuilt = true;
        }

        private void BuildHeader(RectTransform windowRect)
        {
            var header = CreateRegion("Header", windowRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -48f), new Vector2(-12f, -8f));
            var headerBg = header.gameObject.AddComponent<Image>();
            headerBg.color = SectionColor;

            var title = CreateText("Title", header, "简易打法伤害穷举 (SET=O / AUTO=A)", 19, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(title.rectTransform, new Vector2(0f, 0f), new Vector2(0.36f, 1f), new Vector2(12f, 0f), new Vector2(-6f, 0f));
            title.fontStyle = FontStyle.Bold;

            bossInfoText = CreateText("BossInfo", header, "当前目标: 未选择", 14, TextAnchor.MiddleLeft, new Color(0.86f, 0.91f, 1f, 1f));
            PlaceRect(bossInfoText.rectTransform, new Vector2(0.36f, 0f), new Vector2(0.90f, 1f), new Vector2(6f, 0f), new Vector2(-8f, 0f));

            var closeBtn = CreateButton("CloseBtn", header, "关闭", DangerButtonColor, 14, ClosePanel);
            PlaceRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-86f, -15f), new Vector2(-10f, 15f));
        }

        private void BuildLeftColumn(RectTransform body)
        {
            var left = CreateRegion("LeftColumn", body, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(468f, 0f));
            var leftBg = left.gameObject.AddComponent<Image>();
            leftBg.color = SectionColor;

            var sectionTitle = CreateText("LeftTitle", left, "可选角色范围", 16, TextAnchor.MiddleLeft, new Color(1f, 0.84f, 0.45f, 1f));
            PlaceRect(sectionTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -30f), new Vector2(-10f, -6f));
            sectionTitle.fontStyle = FontStyle.Bold;

            // Search row
            searchInput = CreateInputField("SearchInput", left, "搜索角色名 / 别名 / 拼音 / ID...", 13);
            PlaceRect(searchInput.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -62f), new Vector2(-78f, -34f));
            searchInput.onValueChanged.AddListener(_ => RefreshUnitGridVisibility());

            var clearSearchBtn = CreateButton("ClearSearchBtn", left, "重置", FilterIdleColor, 12, () =>
            {
                if (searchInput != null)
                    searchInput.text = string.Empty;
            });
            PlaceRect(clearSearchBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-72f, -62f), new Vector2(-10f, -34f));

            // Talent filter row
            var talentRow = CreateHorizontalRow("TalentRow", left, 6f);
            PlaceRect(talentRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -94f), new Vector2(-10f, -68f));
            string[] talentLabels = { "全部", "火", "水", "风", "光", "暗" };
            talentFilterButtons.Clear();
            for (int i = 0; i < talentLabels.Length; i++)
            {
                int talentIdx = i;
                var btn = CreateButton($"Talent_{i}", talentRow.transform, talentLabels[i], FilterIdleColor, 13, () => SetTalentFilter(talentIdx));
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 24f);
                talentFilterButtons.Add(btn);
            }

            // Position filter row
            var posRow = CreateHorizontalRow("PosRow", left, 6f);
            PlaceRect(posRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -124f), new Vector2(-10f, -98f));
            string[] posLabels = { "全部站位", "前卫", "中卫", "后卫" };
            positionFilterButtons.Clear();
            for (int i = 0; i < posLabels.Length; i++)
            {
                int posIdx = i;
                var btn = CreateButton($"Pos_{i}", posRow.transform, posLabels[i], FilterIdleColor, 13, () => SetPositionFilter(posIdx));
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 24f);
                positionFilterButtons.Add(btn);
            }

            // Quick actions row
            var actionRow = CreateHorizontalRow("PoolActionRow", left, 6f);
            PlaceRect(actionRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -156f), new Vector2(-10f, -128f));

            var importTeamBtn = CreateButton("ImportCurrentTeamBtn", actionRow.transform, "导入当前队", AccentButtonColor, 12, ImportCurrentTeamToPool);
            EnsureLayoutElement(importTeamBtn.gameObject, flexibleWidth: 1f, minHeight: 26f);

            var selectFilteredBtn = CreateButton("SelectFilteredBtn", actionRow.transform, "全选筛选", AccentButtonColor, 12, SelectAllFilteredUnits);
            EnsureLayoutElement(selectFilteredBtn.gameObject, flexibleWidth: 1f, minHeight: 26f);

            var clearPoolBtn = CreateButton("ClearPoolBtn", actionRow.transform, "清空已选", DangerButtonColor, 12, ClearSelectedPool);
            EnsureLayoutElement(clearPoolBtn.gameObject, flexibleWidth: 1f, minHeight: 26f);

            poolCountText = CreateText("PoolCountText", left, "已选 0 人", 13, TextAnchor.MiddleLeft, new Color(0.75f, 0.93f, 0.78f, 1f));
            PlaceRect(poolCountText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -182f), new Vector2(-10f, -158f));

            // Scrollable character grid
            var scroll = CreateScrollView("UnitGridScroll", left, out unitGridContent);
            PlaceRect(scroll.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -186f));

            var grid = unitGridContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(82f, 94f);
            grid.spacing = new Vector2(6f, 6f);
            grid.padding = new RectOffset(4, 4, 4, 4);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperLeft;

            var fitter = unitGridContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void BuildRightColumn(RectTransform body)
        {
            var right = CreateRegion("RightColumn", body, Vector2.zero, Vector2.one, new Vector2(478f, 0f), Vector2.zero);

            // Top configuration section
            var configBox = CreateRegion("ConfigBox", right, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -124f), Vector2.zero);
            var configBg = configBox.gameObject.AddComponent<Image>();
            configBg.color = SectionColor;

            // Row 1: Growth, Enhance, Seed, Sample
            var row1 = CreateHorizontalRow("ConfigRow1", configBox, 6f);
            PlaceRect(row1.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -38f), new Vector2(-10f, -8f));

            growthModeButton = CreateButton("GrowthModeBtn", row1.transform, "角色练度: 上限拉满(默认)", FilterIdleColor, 12, ToggleGrowthMode);
            growthModeLabel = growthModeButton.GetComponentInChildren<Text>(true);
            EnsureLayoutElement(growthModeButton.gameObject, minWidth: 168f, flexibleWidth: 1.2f, minHeight: 28f);

            enhanceModeButton = CreateButton("EnhanceModeBtn", row1.transform, "属性: 默认(全局优先)", FilterIdleColor, 12, CycleEnhanceMode);
            enhanceModeLabel = enhanceModeButton.GetComponentInChildren<Text>(true);
            EnsureLayoutElement(enhanceModeButton.gameObject, minWidth: 158f, flexibleWidth: 1.15f, minHeight: 28f);

            seedModeButton = CreateButton("SeedModeBtn", row1.transform, "种子: 固定", FilterIdleColor, 12, ToggleSeedMode);
            seedModeLabel = seedModeButton.GetComponentInChildren<Text>(true);
            EnsureLayoutElement(seedModeButton.gameObject, minWidth: 82f, minHeight: 28f);

            seedInput = CreateInputField("SeedInput", row1.transform, "666", 12);
            seedInput.characterValidation = InputField.CharacterValidation.Integer;
            EnsureLayoutElement(seedInput.gameObject, minWidth: 74f, minHeight: 28f);

            var sampleLabel = CreateText("SampleLabel", row1.transform, "采样", 12, TextAnchor.MiddleRight, Color.white);
            EnsureLayoutElement(sampleLabel.gameObject, minWidth: 32f, minHeight: 28f);

            sampleCountInput = CreateInputField("SampleInput", row1.transform, "1", 12);
            sampleCountInput.characterValidation = InputField.CharacterValidation.Integer;
            sampleCountInput.text = "1";
            EnsureLayoutElement(sampleCountInput.gameObject, minWidth: 46f, minHeight: 28f);

            // Row 2: Live attribute summary
            enhanceSummaryText = CreateText("EnhanceSummary", configBox, "属性练度加载中...", 12, TextAnchor.MiddleLeft, new Color(0.84f, 0.88f, 0.96f, 1f));
            PlaceRect(enhanceSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -64f), new Vector2(-10f, -42f));

            // Row 3: Start/Cancel, CSV, Progress bar
            var row3 = CreateRegion("ControlRow", configBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -100f), new Vector2(-10f, -68f));

            startCancelButton = CreateButton("StartCancelBtn", row3, "开始穷举", PrimaryButtonColor, 14, OnStartOrCancelClicked);
            startCancelImage = startCancelButton.GetComponent<Image>();
            startCancelLabel = startCancelButton.GetComponentInChildren<Text>(true);
            startCancelLabel.fontStyle = FontStyle.Bold;
            PlaceRect(startCancelButton.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(128f, 0f));

            exportCsvButton = CreateButton("ExportCsvBtn", row3, "导出 CSV", AccentButtonColor, 13, ExportCsv);
            PlaceRect(exportCsvButton.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(136f, 0f), new Vector2(226f, 0f));

            var progressBg = CreateRegion("ProgressBg", row3, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(236f, -10f), new Vector2(0f, 10f));
            var progressBgImg = progressBg.gameObject.AddComponent<Image>();
            progressBgImg.color = new Color(0.08f, 0.10f, 0.14f, 1f);

            var progressFillRect = CreateRegion("ProgressFill", progressBg, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            progressFill = progressFillRect.gameObject.AddComponent<Image>();
            progressFill.color = new Color(0.24f, 0.68f, 0.40f, 1f);
            progressFill.type = Image.Type.Filled;
            progressFill.fillMethod = Image.FillMethod.Horizontal;
            progressFill.fillOrigin = 0;
            progressFill.fillAmount = 0f;

            statusText = CreateText("StatusText", configBox, "请选择角色范围后点击「开始穷举」", 12, TextAnchor.MiddleLeft, new Color(0.86f, 0.90f, 0.96f, 1f));
            PlaceRect(statusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 24f));

            // Legend + Leaderboard box
            var resultBox = CreateRegion("ResultBox", right, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -132f));
            var resultBg = resultBox.gameObject.AddComponent<Image>();
            resultBg.color = SectionColor;

            var legend = CreateText(
                "Legend",
                resultBox,
                "排名   阵容 (5号位 -> 1号位 / 左 -> 右)                       最高伤害           最优打法      操作",
                12,
                TextAnchor.MiddleLeft,
                new Color(1f, 0.84f, 0.45f, 1f));
            PlaceRect(legend.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-10f, -4f));

            truncationNoticeText = CreateText(
                "TruncationNotice",
                resultBox,
                string.Empty,
                11,
                TextAnchor.MiddleLeft,
                new Color(0.74f, 0.80f, 0.90f, 1f));
            PlaceRect(truncationNoticeText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 2f), new Vector2(-10f, 20f));

            var resultScroll = CreateScrollView("ResultScroll", resultBox, out resultListContent);
            PlaceRect(resultScroll.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 22f), new Vector2(-8f, -28f));

            var vLayout = resultListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 4f;
            vLayout.padding = new RectOffset(2, 2, 2, 2);
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = false;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;

            var vFitter = resultListContent.gameObject.AddComponent<ContentSizeFitter>();
            vFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            vFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void BuildDetailOverlay(RectTransform windowRect)
        {
            var overlayObj = new GameObject("StrategyDetailOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            overlayObj.transform.SetParent(windowRect, false);
            var overlayRect = overlayObj.GetComponent<RectTransform>();
            StretchFull(overlayRect);

            var dim = overlayObj.GetComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.72f);
            dim.raycastTarget = true;

            var modal = CreatePanelBox("DetailModal", overlayRect, 840f, 540f, PanelColor);
            var modalRect = modal.GetComponent<RectTransform>();
            AddOutline(modal, new Color(0.42f, 0.50f, 0.64f, 1f), 1.5f);

            detailTitleText = CreateText("DetailTitle", modalRect, "32 种简易打法明细 (5号位 -> 1号位)", 15, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.45f, 1f));
            PlaceRect(detailTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -38f), new Vector2(-94f, -8f));
            detailTitleText.fontStyle = FontStyle.Bold;

            var closeDetailBtn = CreateButton("CloseDetailBtn", modalRect, "关闭", DangerButtonColor, 13, () =>
            {
                CancelDetailQuery();
                if (detailOverlay != null)
                    detailOverlay.SetActive(false);
            });
            PlaceRect(closeDetailBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-84f, -36f), new Vector2(-12f, -10f));

            detailStatusText = CreateText("DetailStatus", modalRect, "正在查询 32 种打法...", 12, TextAnchor.MiddleLeft, new Color(0.84f, 0.88f, 0.96f, 1f));
            PlaceRect(detailStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -62f), new Vector2(-14f, -40f));

            var detailScroll = CreateScrollView("DetailScroll", modalRect, out detailListContent);
            PlaceRect(detailScroll.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -66f));

            var dLayout = detailListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            dLayout.spacing = 4f;
            dLayout.padding = new RectOffset(2, 2, 2, 2);
            dLayout.childControlWidth = true;
            dLayout.childControlHeight = false;
            dLayout.childForceExpandWidth = true;
            dLayout.childForceExpandHeight = false;

            var dFitter = detailListContent.gameObject.AddComponent<ContentSizeFitter>();
            dFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            dFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            detailOverlay = overlayObj;
            detailOverlay.SetActive(false);
        }

        private void RefreshOnOpen()
        {
            if (!catalogInitialized)
            {
                LoadAliasData();
                BuildUnitCatalog();
                catalogInitialized = true;
            }

            if (!hasInitializedDefaultPool)
            {
                ImportCurrentTeamToPoolInternal(false);
                hasInitializedDefaultPool = true;
            }

            var randomData = guildManager != null && guildManager.SettingData != null
                ? guildManager.SettingData.GetCurrentRandomData()
                : null;
            if (randomData != null && !isEnumerating)
            {
                useFixedSeed = randomData.UseFixedRandomSeed;
                if (seedInput != null)
                    seedInput.text = randomData.RandomSeed.ToString();
            }

            RefreshBossHeader();
            RefreshFilterButtonVisuals();
            RefreshUnitGridSelectionVisuals();
            RefreshUnitGridVisibility();
            RefreshPoolFormulaText();
            RefreshConfigVisuals();
            RefreshControlsState();
        }

        private void RefreshBossHeader()
        {
            if (bossInfoText == null || guildManager == null)
                return;

            string bossName = guildManager.BossText != null ? guildManager.BossText.text : "未知Boss";
            int limitTime = guildManager.SettingData != null ? guildManager.SettingData.limitTime : 90;
            bossInfoText.text = $"当前目标: {bossName}  |  时限: {limitTime}s";
        }

        private void LoadAliasData()
        {
            aliasByUnitId.Clear();
            pinyinByUnitId.Clear();
            try
            {
                string filePath = Path.Combine(Application.streamingAssetsPath, "Datas", "chara_name.json");
                if (!File.Exists(filePath))
                    return;

                string json = File.ReadAllText(filePath);
                var raw = JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(json);
                if (raw == null)
                    return;

                foreach (var kv in raw)
                {
                    if (!int.TryParse(kv.Key + "01", out int unitId) || kv.Value == null)
                        continue;

                    var aliases = kv.Value.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
                    aliasByUnitId[unitId] = aliases;
                    pinyinByUnitId[unitId] = aliases
                        .Select(a => PinyinHelper.GetPinyin(a, string.Empty).ToUpperInvariant())
                        .Distinct()
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"加载 chara_name.json 失败（将仅使用名称与ID搜索）: {ex.Message}");
            }
        }

        private void BuildUnitCatalog()
        {
            allCandidates.Clear();
            candidateMap.Clear();
            cardViews.Clear();

            var mm = MainManager.Instance;
            if (mm == null || mm.UnitRarityDic == null)
                return;

            foreach (var kv in mm.UnitRarityDic)
            {
                int unitId = kv.Key;
                var rarityData = kv.Value;
                if (rarityData == null || rarityData.detailData == null || !mm.JudgeWeatherShowThisUnit(unitId))
                    continue;

                string displayName = SimpleStrategyHelper.GetDisplayUnitName(unitId);
                var names = new List<string> { unitId.ToString(), displayName };
                if (mm.UnitName_cn != null && mm.UnitName_cn.TryGetValue(unitId, out var cnName) && !string.IsNullOrWhiteSpace(cnName))
                    names.Add(cnName);
                if (!string.IsNullOrWhiteSpace(rarityData.unitName))
                    names.Add(rarityData.unitName);
                if (aliasByUnitId.TryGetValue(unitId, out var aliases))
                    names.AddRange(aliases);

                var pinyins = names
                    .Select(n => PinyinHelper.GetPinyin(n, string.Empty).ToUpperInvariant())
                    .ToList();
                if (pinyinByUnitId.TryGetValue(unitId, out var aliasPinyins))
                    pinyins.AddRange(aliasPinyins);

                int maxRarity = mm.PlayerSetting != null && mm.PlayerSetting.allowRarity6
                    ? rarityData.GetMaxRarity()
                    : 5;

                var entry = new UnitCandidateEntry
                {
                    UnitId = unitId,
                    DisplayName = displayName,
                    SearchBlob = string.Join("|", names.Distinct()).ToUpperInvariant(),
                    PinyinBlob = string.Join("|", pinyins.Where(p => !string.IsNullOrEmpty(p)).Distinct()),
                    SearchAreaWidth = rarityData.detailData.searchAreaWidth,
                    PositionType = rarityData.unitPositionType,
                    TalentIds = rarityData.detailData.talent_id != null
                        ? new List<int>(rarityData.detailData.talent_id)
                        : new List<int>(),
                    MaxRarity = maxRarity
                };

                allCandidates.Add(entry);
                candidateMap[unitId] = entry;
            }

            allCandidates.Sort((a, b) =>
            {
                int cmp = a.SearchAreaWidth.CompareTo(b.SearchAreaWidth);
                return cmp != 0 ? cmp : a.UnitId.CompareTo(b.UnitId);
            });

            foreach (var candidate in allCandidates)
            {
                cardViews[candidate.UnitId] = CreateUnitCard(candidate);
            }
        }

        private UnitCardView CreateUnitCard(UnitCandidateEntry entry)
        {
            var cardObj = new GameObject($"Unit_{entry.UnitId}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            cardObj.transform.SetParent(unitGridContent, false);

            var bg = cardObj.GetComponent<Image>();
            bg.color = CardColor;

            var borderObj = new GameObject("Border", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            borderObj.transform.SetParent(cardObj.transform, false);
            var borderRect = borderObj.GetComponent<RectTransform>();
            StretchFull(borderRect);
            var borderImg = borderObj.GetComponent<Image>();
            borderImg.color = IdleBorderColor;
            borderImg.raycastTarget = false;

            var innerObj = new GameObject("Inner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            innerObj.transform.SetParent(cardObj.transform, false);
            var innerRect = innerObj.GetComponent<RectTransform>();
            PlaceRect(innerRect, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            var innerImg = innerObj.GetComponent<Image>();
            innerImg.color = CardColor;
            innerImg.raycastTarget = false;

            var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconObj.transform.SetParent(cardObj.transform, false);
            var iconRect = iconObj.GetComponent<RectTransform>();
            PlaceRect(iconRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-32f, -68f), new Vector2(32f, -4f));
            var iconImg = iconObj.GetComponent<Image>();
            iconImg.raycastTarget = false;
            var sprite = TryGetUnitIcon(entry.UnitId, entry.MaxRarity);
            if (sprite != null)
            {
                iconImg.sprite = sprite;
                iconImg.color = Color.white;
            }
            else
            {
                iconImg.color = new Color(0.28f, 0.32f, 0.40f, 1f);
            }

            var nameText = CreateText("Name", cardObj.transform, entry.DisplayName, 11, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(nameText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(3f, 2f), new Vector2(-3f, 24f));
            nameText.raycastTarget = false;

            var selectedTag = CreateText("SelectedTag", cardObj.transform, "✓", 14, TextAnchor.UpperRight, SelectedBorderColor);
            PlaceRect(selectedTag.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-5f, -3f));
            selectedTag.fontStyle = FontStyle.Bold;
            selectedTag.raycastTarget = false;
            selectedTag.gameObject.SetActive(false);

            int capturedId = entry.UnitId;
            var button = cardObj.GetComponent<Button>();
            button.targetGraphic = innerImg;
            button.onClick.AddListener(() => ToggleUnitSelection(capturedId));

            return new UnitCardView
            {
                UnitId = entry.UnitId,
                Root = cardObj,
                Background = innerImg,
                Border = borderImg,
                SelectedTag = selectedTag
            };
        }

        private static Sprite TryGetUnitIcon(int unitId, int maxRarity)
        {
            try
            {
                int iconId = (unitId == UnitData.JitaUnitId && maxRarity == 6)
                    ? UnitData.JitaSixStarIconId
                    : (unitId >= 200000 ? unitId : maxRarity >= 6 ? unitId + 60 : unitId + 30);

                var sprite = ABExTool.GetSprites(ABExTool.SpriteType.角色图标, iconId);
                if (sprite == null && maxRarity >= 6 && unitId < 200000)
                    sprite = ABExTool.GetSprites(ABExTool.SpriteType.角色图标, unitId + 30);
                return sprite;
            }
            catch
            {
                return null;
            }
        }

        private void ToggleUnitSelection(int unitId)
        {
            if (isEnumerating)
                return;

            if (!selectedUnitIds.Remove(unitId))
                selectedUnitIds.Add(unitId);

            RefreshSingleCardVisual(unitId);
            RefreshPoolFormulaText();
        }

        private void SetTalentFilter(int talent)
        {
            activeTalentFilter = talent;
            RefreshFilterButtonVisuals();
            RefreshUnitGridVisibility();
        }

        private void SetPositionFilter(int pos)
        {
            activePositionFilter = pos;
            RefreshFilterButtonVisuals();
            RefreshUnitGridVisibility();
        }

        private void RefreshFilterButtonVisuals()
        {
            for (int i = 0; i < talentFilterButtons.Count; i++)
            {
                var img = talentFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = i == activeTalentFilter ? FilterActiveColor : FilterIdleColor;
            }

            for (int i = 0; i < positionFilterButtons.Count; i++)
            {
                var img = positionFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = i == activePositionFilter ? FilterActiveColor : FilterIdleColor;
            }
        }

        private bool MatchesFilters(UnitCandidateEntry entry)
        {
            if (activeTalentFilter > 0 && (entry.TalentIds == null || !entry.TalentIds.Contains(activeTalentFilter)))
                return false;

            if (activePositionFilter == 1 && entry.PositionType != PositionType.frount)
                return false;
            if (activePositionFilter == 2 && entry.PositionType != PositionType.middle)
                return false;
            if (activePositionFilter == 3 && entry.PositionType != PositionType.backword)
                return false;

            string query = searchInput != null ? searchInput.text?.Trim() : string.Empty;
            if (!string.IsNullOrEmpty(query))
            {
                string upperQuery = query.ToUpperInvariant();
                string queryPinyin = PinyinHelper.GetPinyin(query, string.Empty).ToUpperInvariant();
                bool matchText = entry.SearchBlob.Contains(upperQuery);
                bool matchPinyin = !string.IsNullOrEmpty(queryPinyin) && entry.PinyinBlob.Contains(queryPinyin);
                if (!matchText && !matchPinyin)
                    return false;
            }

            return true;
        }

        private void RefreshUnitGridVisibility()
        {
            foreach (var entry in allCandidates)
            {
                if (cardViews.TryGetValue(entry.UnitId, out var view))
                    view.Root.SetActive(MatchesFilters(entry));
            }
        }

        private void RefreshUnitGridSelectionVisuals()
        {
            foreach (int unitId in cardViews.Keys)
            {
                RefreshSingleCardVisual(unitId);
            }
        }

        private void RefreshSingleCardVisual(int unitId)
        {
            if (!cardViews.TryGetValue(unitId, out var view))
                return;

            bool isSelected = selectedUnitIds.Contains(unitId);
            view.Background.color = isSelected ? SelectedCardColor : CardColor;
            view.Border.color = isSelected ? SelectedBorderColor : IdleBorderColor;
            view.SelectedTag.gameObject.SetActive(isSelected);
        }

        private void RefreshPoolFormulaText()
        {
            if (poolCountText == null)
                return;

            int count = selectedUnitIds.Count;
            if (count < TeamSize)
            {
                poolCountText.text = $"已选 {count} 人  （至少需选择 {TeamSize} 名不同角色）";
                poolCountText.color = new Color(1f, 0.65f, 0.50f, 1f);
                return;
            }

            long comb = SimpleStrategyHelper.CountCombinations(count, TeamSize);
            long battles = comb == long.MaxValue || comb > long.MaxValue / 32 ? long.MaxValue : comb * 32L;
            poolCountText.text = comb == long.MaxValue
                ? $"已选 {count} 人  →  组合数超出显示范围"
                : $"已选 {count} 人  →  C({count},5) = {comb:N0} 队 × 32 = {battles:N0} 场";
            poolCountText.color = new Color(0.68f, 0.94f, 0.72f, 1f);
        }

        private void ImportCurrentTeamToPool()
        {
            if (isEnumerating)
                return;

            ImportCurrentTeamToPoolInternal(true);
        }

        private void ImportCurrentTeamToPoolInternal(bool notifyIfEmpty)
        {
            var group = guildManager != null && guildManager.SettingData != null
                ? guildManager.SettingData.GetCurrentPlayerGroup()
                : null;
            var chars = group?.playerData?.playrCharacters;
            if (chars == null || chars.Count == 0)
            {
                if (notifyIfEmpty)
                    MainManager.Instance?.WindowMessage("当前队伍暂无角色。");
                return;
            }

            foreach (var unit in chars)
            {
                if (unit != null && candidateMap.ContainsKey(unit.unitId))
                    selectedUnitIds.Add(unit.unitId);
            }

            RefreshUnitGridSelectionVisuals();
            RefreshPoolFormulaText();
        }

        private void SelectAllFilteredUnits()
        {
            if (isEnumerating)
                return;

            foreach (var entry in allCandidates)
            {
                if (MatchesFilters(entry))
                    selectedUnitIds.Add(entry.UnitId);
            }

            RefreshUnitGridSelectionVisuals();
            RefreshPoolFormulaText();
        }

        private void ClearSelectedPool()
        {
            if (isEnumerating)
                return;

            selectedUnitIds.Clear();
            RefreshUnitGridSelectionVisuals();
            RefreshPoolFormulaText();
        }

        private void ToggleGrowthMode()
        {
            if (isEnumerating)
                return;

            useMaxGrowth = !useMaxGrowth;
            RefreshConfigVisuals();
        }

        private void CycleEnhanceMode()
        {
            if (isEnumerating)
                return;

            enhanceMode = (EnhanceMode)(((int)enhanceMode + 1) % 3);
            RefreshConfigVisuals();
        }

        private void ToggleSeedMode()
        {
            if (isEnumerating)
                return;

            useFixedSeed = !useFixedSeed;
            RefreshConfigVisuals();
        }

        private void RefreshConfigVisuals()
        {
            if (growthModeLabel != null)
                growthModeLabel.text = useMaxGrowth ? "角色练度: 上限拉满(默认)" : "角色练度: 已保存Box练度";

            if (enhanceModeLabel != null)
            {
                enhanceModeLabel.text = enhanceMode switch
                {
                    EnhanceMode.AutoGlobalFirst => "属性: 默认(全局优先)",
                    EnhanceMode.GlobalOnly => "属性: 全局配置",
                    EnhanceMode.CurrentTeamOnly => "属性: 当前队伍配置",
                    _ => "属性: 默认(全局优先)"
                };
            }

            if (seedModeLabel != null)
                seedModeLabel.text = useFixedSeed ? "种子: 固定" : "种子: 随机";
            if (seedInput != null)
                seedInput.interactable = !isEnumerating && useFixedSeed;

            if (enhanceSummaryText != null)
            {
                var config = ResolveCurrentEnhanceConfig(out string sourceLabel);
                var names = guildManager != null && guildManager.TalentNames != null && guildManager.TalentNames.Length >= 5
                    ? guildManager.TalentNames
                    : new[] { "火", "水", "风", "光", "暗" };
                var lv = config.talentLevel;
                enhanceSummaryText.text =
                    $"当前生效属性 ({sourceLabel}): {names[0]}{lv.GetValueOrDefault(1, 0)} / {names[1]}{lv.GetValueOrDefault(2, 0)} / {names[2]}{lv.GetValueOrDefault(3, 0)} / {names[3]}{lv.GetValueOrDefault(4, 0)} / {names[4]}{lv.GetValueOrDefault(5, 0)}" +
                    $"   |   ex节点:{config.talentSkill.Count} 队技:{config.teamSkill.Count} 职介:{config.roleMastery.Count}";
            }
        }

        private TeamEnhanceConfiguration ResolveCurrentEnhanceConfig(out string sourceLabel)
        {
            var mm = MainManager.Instance;
            var group = guildManager != null && guildManager.SettingData != null
                ? guildManager.SettingData.GetCurrentPlayerGroup()
                : null;

            switch (enhanceMode)
            {
                case EnhanceMode.GlobalOnly:
                    return SimpleStrategyHelper.ResolveTeamEnhance(
                        null,
                        null,
                        null,
                        null,
                        mm != null ? mm.PlayerSetting : null,
                        null,
                        out sourceLabel);

                case EnhanceMode.CurrentTeamOnly:
                    var resolvedCurrent = SimpleStrategyHelper.ResolveTeamEnhance(
                        group?.talentLevel ?? new Dictionary<int, int>(),
                        group?.talentSkill ?? new Dictionary<int, int>(),
                        group?.teamSkill ?? new Dictionary<int, int>(),
                        group?.roleMastery ?? new Dictionary<int, (int, int)>(),
                        null,
                        group,
                        out _);
                    sourceLabel = SimpleStrategyHelper.HasConfiguredTeamEnhance(group) ? "当前队伍配置" : "当前队伍(未配置)";
                    return resolvedCurrent;

                default:
                    return SimpleStrategyHelper.ResolveTeamEnhance(
                        null,
                        null,
                        null,
                        null,
                        mm != null ? mm.PlayerSetting : null,
                        group,
                        out sourceLabel);
            }
        }

        private void OnStartOrCancelClicked()
        {
            if (isEnumerating)
            {
                CancelEnumeration();
                if (statusText != null)
                    statusText.text = $"已取消穷举（保留已完成的 {currentResults.Count} 支队伍结果）。";
                RefreshControlsState();
                return;
            }

            if (selectedUnitIds.Count < TeamSize)
            {
                MainManager.Instance?.WindowMessage($"请至少选择 {TeamSize} 名不同角色！");
                return;
            }

            var battleData = guildManager != null ? guildManager.GetBattleData(true) : null;
            if (battleData == null || battleData.enemyData == null || battleData.enemyData.Count == 0)
            {
                MainManager.Instance?.WindowMessage("未找到有效的 Boss 目标，请先选择 Boss！");
                return;
            }

            long totalTeams = SimpleStrategyHelper.CountCombinations(selectedUnitIds.Count, TeamSize);
            if (totalTeams <= 0 || totalTeams > int.MaxValue)
            {
                MainManager.Instance?.WindowMessage("可选角色过多，组合数超出支持范围，请缩小角色范围！");
                return;
            }

            if (totalTeams > ConfirmTeamThreshold)
            {
                MainManager.Instance?.WindowConfigMessage(
                    $"当前共需模拟 {totalTeams:N0} 支队伍（{totalTeams * 32:N0} 场），预计耗时较长。\n确认开始穷举吗？",
                    () =>
                    {
                        if (this != null && gameObject.activeInHierarchy)
                            StartEnumerationInternal(battleData);
                    });
                return;
            }

            StartEnumerationInternal(battleData);
        }

        private void StartEnumerationInternal(GuildBattleData battleData)
        {
            CancelEnumeration();
            CancelDetailQuery();

            var mm = MainManager.Instance;
            var settings = battleData.SettingData ?? guildManager.SettingData;
            var group = settings.GetCurrentPlayerGroup();
            int battleMode = guildManager.IsGuildBoss ? 0 : 1;

            // Snapshot evaluated units cleanly so client cap & Box growth match GuildScene exactly.
            lastEvaluatedUnits.Clear();
            foreach (int unitId in selectedUnitIds)
            {
                UnitData unit;
                if (!useMaxGrowth && mm != null && mm.unitDataDic != null && mm.unitDataDic.TryGetValue(unitId, out var saved) && saved != null)
                {
                    unit = saved.Clone();
                }
                else
                {
                    unit = new UnitData(unitId);
                    unit.SetMax(battleMode, true);
                    unit.SetMaxLove();
                }
                lastEvaluatedUnits[unitId] = unit;
            }

            lastTeamEnhance = ResolveCurrentEnhanceConfig(out _);
            lastRandomSettings = CloneRandomSettings(settings.GetCurrentRandomData());
            lastRandomSettings.UseFixedRandomSeed = useFixedSeed;
            if (seedInput != null && int.TryParse(seedInput.text, out int parsedSeed))
                lastRandomSettings.RandomSeed = parsedSeed;

            int parsedSamples = 1;
            if (sampleCountInput != null && int.TryParse(sampleCountInput.text, out int s))
                parsedSamples = s;
            lastSampleCount = Mathf.Clamp(parsedSamples, 1, 200);
            if (sampleCountInput != null)
                sampleCountInput.text = lastSampleCount.ToString();

            lastUsedSeeds = SimpleStrategyHelper.ResolveSeeds(lastRandomSettings, lastSampleCount);
            lastGuildEnemyList = battleData.enemyData.Select(e => e.enemy_id).ToList();
            lastBattleTime = settings.limitTime > 0 ? settings.limitTime : 90;
            lastWaveGroupId = group.waveGroupId;
            lastIsTalentQuest = guildManager.IsTalentQuestBoss;
            lastLabyrinthSnapshot = group;

            var sortedRoster = SimpleStrategyHelper.SortTeamFrontToBack(lastEvaluatedUnits.Values, mm?.UnitRarityDic);
            var allTeams = SimpleStrategyHelper.GenerateCombinations(sortedRoster, TeamSize);

            currentResults.Clear();
            RefreshLeaderboard();
            RefreshBossHeader();

            isEnumerating = true;
            if (progressFill != null)
                progressFill.fillAmount = 0f;
            if (statusText != null)
                statusText.text = $"正在准备穷举 {allTeams.Count} 支队伍 ({allTeams.Count * 32 * lastSampleCount:N0} 场)...";

            enumerationCts = new CancellationTokenSource();
            activeSimulator = new RemoteSimulator();
            RefreshControlsState();
            enumerationCoroutine = StartCoroutine(RunEnumerationCoroutine(allTeams, enumerationCts.Token));
        }

        private IEnumerator RunEnumerationCoroutine(List<List<UnitData>> allTeams, CancellationToken token)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int totalTeams = allTeams.Count;
            int completedTeams = 0;
            int totalSimulations = 0;

            for (int offset = 0; offset < totalTeams; offset += ChunkTeamCount)
            {
                if (token.IsCancellationRequested)
                    break;

                int count = Mathf.Min(ChunkTeamCount, totalTeams - offset);
                var chunkTeams = allTeams.GetRange(offset, count);
                var request = BuildEnumerateRequest(chunkTeams, includeAllStrategies: false);

                var task = activeSimulator.EnumerateSimpleStrategiesAsync(request, token);
                while (!task.IsCompleted)
                    yield return null;

                if (token.IsCancellationRequested || task.IsCanceled)
                    break;

                if (task.IsFaulted)
                {
                    string errMsg = task.Exception?.GetBaseException().Message ?? "未知错误";
                    isEnumerating = false;
                    DisposeActiveSimulator();
                    if (statusText != null)
                        statusText.text = $"穷举失败: {errMsg}";
                    RefreshControlsState();
                    MainManager.Instance?.WindowMessage($"穷举过程中发生错误：\n{errMsg}");
                    yield break;
                }

                var response = task.Result;
                if (response == null || !response.Success)
                {
                    string errMsg = response?.Message ?? "服务端返回失败状态。";
                    isEnumerating = false;
                    DisposeActiveSimulator();
                    if (statusText != null)
                        statusText.text = $"穷举失败: {errMsg}";
                    RefreshControlsState();
                    MainManager.Instance?.WindowMessage($"穷举失败：\n{errMsg}");
                    yield break;
                }

                completedTeams += count;
                totalSimulations += response.TotalSimulations;
                if (response.Results != null)
                    currentResults.AddRange(response.Results);

                currentResults.Sort(CompareTeamResults);
                for (int i = 0; i < currentResults.Count; i++)
                    currentResults[i].Rank = i + 1;

                RefreshLeaderboard();

                if (progressFill != null)
                    progressFill.fillAmount = totalTeams > 0 ? (float)completedTeams / totalTeams : 1f;
                if (statusText != null)
                    statusText.text = $"进度: {completedTeams}/{totalTeams} 队 ({(100f * completedTeams / totalTeams):F1}%)  |  已跑 {totalSimulations:N0} 场  |  {stopwatch.Elapsed.TotalSeconds:F1}s";
            }

            stopwatch.Stop();
            isEnumerating = false;
            DisposeActiveSimulator();

            if (!token.IsCancellationRequested)
            {
                string seedSummary = lastUsedSeeds.Count > 3
                    ? $"{string.Join(",", lastUsedSeeds.Take(3))}..."
                    : string.Join(",", lastUsedSeeds);
                if (statusText != null)
                    statusText.text = $"完成: {currentResults.Count} 队 · {totalSimulations:N0} 场 · 耗时 {stopwatch.Elapsed.TotalSeconds:F1}s · 种子 [{seedSummary}]";
            }

            RefreshControlsState();
        }

        private SimpleStrategyEnumerateRequest BuildEnumerateRequest(List<List<UnitData>> teamsUnits, bool includeAllStrategies)
        {
            return new SimpleStrategyEnumerateRequest
            {
                TeamsUnits = teamsUnits.Select(team => team.Select(u => u.Clone()).ToList()).ToList(),
                TeamSize = teamsUnits.Count > 0 ? teamsUnits[0].Count : TeamSize,
                ToMaxUnitAttr = false,
                GuildEnemyList = lastGuildEnemyList?.ToList(),
                IsGuildBattle = true,
                BattleTime = lastBattleTime,
                WaveGroupId = lastWaveGroupId,
                IsTalentQuest = lastIsTalentQuest,
                TalentSkillLevels = new Dictionary<int, int>(lastTeamEnhance.talentLevel),
                TalentSkillNodeLevels = new Dictionary<int, int>(lastTeamEnhance.talentSkill),
                MasterSkillNodeLevels = new Dictionary<int, int>(lastTeamEnhance.teamSkill),
                RoleMastery = new Dictionary<int, (int slotLevel, int enhanceLevel)>(lastTeamEnhance.roleMastery),
                LabyrinthEnhancedNodeIds = lastLabyrinthSnapshot?.labyrinthEnhancedNodeIds?.ToList() ?? new List<int>(),
                LabyrinthRelicIds = lastLabyrinthSnapshot?.labyrinthRelicIds?.ToList() ?? new List<int>(),
                LabyrinthAlphaRupee = lastLabyrinthSnapshot?.labyrinthAlphaRupee ?? 0,
                LabyrinthOwnedUnitsCount = lastLabyrinthSnapshot?.labyrinthOwnedUnitsCount,
                LabyrinthOwnedUnitRoleCounts = lastLabyrinthSnapshot?.labyrinthOwnedUnitRoleCounts != null
                    ? new Dictionary<int, int>(lastLabyrinthSnapshot.labyrinthOwnedUnitRoleCounts)
                    : null,
                LabyrinthOwnedUnitTalentCounts = lastLabyrinthSnapshot?.labyrinthOwnedUnitTalentCounts != null
                    ? new Dictionary<int, int>(lastLabyrinthSnapshot.labyrinthOwnedUnitTalentCounts)
                    : null,
                LabyrinthQuestId = lastLabyrinthSnapshot?.labyrinthQuestId ?? 0,
                LabyrinthDifficulty = lastLabyrinthSnapshot?.labyrinthDifficulty ?? 0,
                Settings = CloneRandomSettings(lastRandomSettings),
                SampleCount = lastSampleCount,
                Seeds = lastUsedSeeds.ToList(),
                IncludeAllStrategies = includeAllStrategies
            };
        }

        private void RefreshLeaderboard()
        {
            int visibleCount = Mathf.Min(currentResults.Count, MaxDisplayedRows);
            while (resultRowPool.Count < visibleCount)
                resultRowPool.Add(CreateResultRow(resultRowPool.Count));

            for (int i = 0; i < resultRowPool.Count; i++)
            {
                var row = resultRowPool[i];
                if (i >= visibleCount)
                {
                    row.Root.SetActive(false);
                    continue;
                }

                row.Root.SetActive(true);
                BindResultRow(row, currentResults[i], i);
            }

            if (truncationNoticeText != null)
            {
                truncationNoticeText.text = currentResults.Count > MaxDisplayedRows
                    ? $"界面展示前 {MaxDisplayedRows} 名，共 {currentResults.Count} 支队伍；点击「导出 CSV」可保存全部结果。"
                    : (currentResults.Count > 0 ? $"共 {currentResults.Count} 支队伍，按全胜高返秒优先、最高伤害降序排列。" : string.Empty);
            }

            RefreshControlsState();
        }

        private ResultRowView CreateResultRow(int index)
        {
            var rowObj = new GameObject($"ResultRow_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rowObj.transform.SetParent(resultListContent, false);
            var rowRect = rowObj.GetComponent<RectTransform>();
            rowRect.sizeDelta = new Vector2(0f, 34f);
            EnsureLayoutElement(rowObj, minHeight: 34f);

            var bg = rowObj.GetComponent<Image>();
            bg.color = CardColor;

            var rankText = CreateText("Rank", rowObj.transform, "#1", 13, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(rankText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(4f, 0f), new Vector2(46f, 0f));
            rankText.fontStyle = FontStyle.Bold;

            var teamText = CreateText("Team", rowObj.transform, string.Empty, 12, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(teamText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(50f, 0f), new Vector2(-334f, 0f));

            var damageText = CreateText("Damage", rowObj.transform, string.Empty, 12, TextAnchor.MiddleRight, Color.white);
            PlaceRect(damageText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-332f, 0f), new Vector2(-202f, 0f));

            var strategyText = CreateText("Strategy", rowObj.transform, string.Empty, 14, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(strategyText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 0f), new Vector2(-120f, 0f));
            strategyText.fontStyle = FontStyle.Bold;

            var detailBtn = CreateButton("DetailBtn", rowObj.transform, "32打法", FilterIdleColor, 11, null);
            PlaceRect(detailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-116f, -13f), new Vector2(-60f, 13f));

            var applyBtn = CreateButton("ApplyBtn", rowObj.transform, "套用", PrimaryButtonColor, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-56f, -13f), new Vector2(-4f, 13f));

            return new ResultRowView
            {
                Root = rowObj,
                Background = bg,
                RankText = rankText,
                TeamText = teamText,
                DamageText = damageText,
                StrategyText = strategyText,
                DetailButton = detailBtn,
                ApplyButton = applyBtn
            };
        }

        private void BindResultRow(ResultRowView row, SimpleTeamBestResult item, int rowIndex)
        {
            row.Background.color = item.Rank == 1
                ? new Color(0.26f, 0.23f, 0.14f, 1f)
                : (rowIndex % 2 == 0 ? CardColor : new Color(0.15f, 0.18f, 0.23f, 1f));

            row.RankText.text = $"#{item.Rank}";
            row.RankText.color = item.Rank == 1 ? SelectedBorderColor : Color.white;

            row.TeamText.text = item.UnitNames != null ? string.Join(" / ", item.UnitNames) : string.Empty;

            bool isWin = item.BestResult == Elements.eBattleResult.WIN && item.BestBackTimeSeconds > 0;
            row.DamageText.text = isWin
                ? $"{item.BestDamage:N0} [返{item.BestBackTimeSeconds}s]"
                : $"{item.BestDamage:N0}";
            row.DamageText.color = isWin ? new Color(0.50f, 0.88f, 1f, 1f) : new Color(0.98f, 0.90f, 0.55f, 1f);

            row.StrategyText.text = FormatColoredStrategyCode(item.BestStrategy);

            row.DetailButton.onClick.RemoveAllListeners();
            row.DetailButton.onClick.AddListener(() => ShowStrategyDetails(item));

            row.ApplyButton.onClick.RemoveAllListeners();
            row.ApplyButton.onClick.AddListener(() => ApplyTeamResult(item.FrontToBackUnitIds, item.BestSetToggles, item.BestStrategy));
        }

        private void ShowStrategyDetails(SimpleTeamBestResult item)
        {
            if (item == null || isLoadingDetail)
                return;

            CancelDetailQuery();
            detailOverlay.SetActive(true);
            detailOverlay.transform.SetAsLastSibling();

            string teamNames = item.UnitNames != null ? string.Join(" / ", item.UnitNames) : string.Empty;
            detailTitleText.text = $"32 打法明细: {teamNames}";
            detailStatusText.text = "正在加载该队伍全部 32 种 O/A 打法明细 (O=SET / A=AUTO，左->右为 5->1)...";

            foreach (var r in detailRows)
                r.Root.SetActive(false);

            var teamUnits = ResolveFrontToBackUnits(item.FrontToBackUnitIds);
            if (teamUnits.Count == 0)
            {
                detailStatusText.text = "无法解析该队伍角色数据。";
                return;
            }

            isLoadingDetail = true;
            detailCts = new CancellationTokenSource();
            detailCoroutine = StartCoroutine(RunDetailQueryCoroutine(teamUnits, item.FrontToBackUnitIds, detailCts.Token));
        }

        private IEnumerator RunDetailQueryCoroutine(List<UnitData> teamUnits, List<int> frontToBackIds, CancellationToken token)
        {
            detailSimulator = new RemoteSimulator();
            var request = BuildEnumerateRequest(new List<List<UnitData>> { teamUnits }, includeAllStrategies: true);
            var task = detailSimulator.EnumerateSimpleStrategiesAsync(request, token);
            while (!task.IsCompleted)
                yield return null;

            DisposeDetailSimulator();
            isLoadingDetail = false;
            if (token.IsCancellationRequested || task.IsCanceled)
                yield break;

            if (task.IsFaulted || task.Result == null || !task.Result.Success || task.Result.Results == null || task.Result.Results.Count == 0)
            {
                string err = task.Exception?.GetBaseException().Message ?? task.Result?.Message ?? "查询失败";
                detailStatusText.text = $"加载 32 打法失败: {err}";
                yield break;
            }

            var outcomes = task.Result.Results[0].Strategies ?? new List<SimpleStrategyOutcome>();
            detailStatusText.text = $"共 {outcomes.Count} 种打法（左->右为 5号位->1号位，O=SET，A=AUTO；当前采样 {lastSampleCount} 次）";

            while (detailRows.Count < outcomes.Count)
                detailRows.Add(CreateDetailRow(detailRows.Count));

            for (int i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                var row = detailRows[i];
                row.Root.SetActive(true);
                row.Background.color = i == 0
                    ? new Color(0.25f, 0.23f, 0.14f, 1f)
                    : (i % 2 == 0 ? CardColor : new Color(0.15f, 0.18f, 0.23f, 1f));
                row.RankText.text = $"#{i + 1}";
                row.StrategyText.text = FormatColoredStrategyCode(outcome.Strategy);
                row.DamageText.text = $"{outcome.Damage:N0}";
                row.StatusText.text = outcome.Result == Elements.eBattleResult.WIN
                    ? $"击杀 (返{outcome.BackTimeSeconds}s)"
                    : (outcome.Result == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
                row.StatusText.color = outcome.Result == Elements.eBattleResult.WIN
                    ? new Color(0.50f, 0.88f, 1f, 1f)
                    : (outcome.Result == Elements.eBattleResult.LOSE ? new Color(1f, 0.52f, 0.52f, 1f) : Color.white);

                var capturedToggles = outcome.SetToggles;
                string capturedCode = outcome.Strategy;
                row.ApplyButton.onClick.RemoveAllListeners();
                row.ApplyButton.onClick.AddListener(() =>
                {
                    detailOverlay.SetActive(false);
                    ApplyTeamResult(frontToBackIds, capturedToggles, capturedCode);
                });
            }
        }

        private DetailRowView CreateDetailRow(int index)
        {
            var rowObj = new GameObject($"DetailRow_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rowObj.transform.SetParent(detailListContent, false);
            EnsureLayoutElement(rowObj, minHeight: 30f);

            var bg = rowObj.GetComponent<Image>();
            bg.color = CardColor;

            var rank = CreateText("Rank", rowObj.transform, "#1", 12, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(rank.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(8f, 0f), new Vector2(56f, 0f));

            var strategy = CreateText("Strategy", rowObj.transform, "OAOAO", 14, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(strategy.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(64f, 0f), new Vector2(180f, 0f));
            strategy.fontStyle = FontStyle.Bold;

            var dmg = CreateText("Damage", rowObj.transform, "0", 13, TextAnchor.MiddleRight, new Color(0.98f, 0.90f, 0.55f, 1f));
            PlaceRect(dmg.rectTransform, new Vector2(0f, 0f), new Vector2(0.6f, 1f), new Vector2(188f, 0f), new Vector2(-10f, 0f));

            var status = CreateText("Status", rowObj.transform, "打满时限", 12, TextAnchor.MiddleCenter, Color.white);
            PlaceRect(status.rectTransform, new Vector2(0.6f, 0f), new Vector2(1f, 1f), new Vector2(6f, 0f), new Vector2(-78f, 0f));

            var applyBtn = CreateButton("Apply", rowObj.transform, "套用", PrimaryButtonColor, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-68f, -12f), new Vector2(-8f, 12f));

            return new DetailRowView
            {
                Root = rowObj,
                Background = bg,
                RankText = rank,
                StrategyText = strategy,
                DamageText = dmg,
                StatusText = status,
                ApplyButton = applyBtn
            };
        }

        private void ApplyTeamResult(List<int> frontToBackIds, List<bool> frontToBackSetToggles, string strategyCode)
        {
            if (guildManager == null)
                return;

            var units = ResolveFrontToBackUnits(frontToBackIds);
            if (units.Count == 0)
            {
                MainManager.Instance?.WindowMessage("套用失败：找不到队伍角色数据。");
                return;
            }

            guildManager.ApplySimpleStrategyResult(units, frontToBackSetToggles);
            ClosePanel();
            MainManager.Instance?.WindowMessage($"已套用队伍与简易打法：{strategyCode}（5号位->1号位，O=SET / A=AUTO）");
        }

        private List<UnitData> ResolveFrontToBackUnits(IReadOnlyList<int> frontToBackIds)
        {
            var result = new List<UnitData>();
            if (frontToBackIds == null)
                return result;

            int battleMode = guildManager != null && guildManager.IsGuildBoss ? 0 : 1;
            foreach (int id in frontToBackIds)
            {
                if (lastEvaluatedUnits.TryGetValue(id, out var snapshot) && snapshot != null)
                {
                    result.Add(snapshot.Clone());
                }
                else
                {
                    var fallback = new UnitData(id);
                    fallback.SetMax(battleMode, true);
                    fallback.SetMaxLove();
                    result.Add(fallback);
                }
            }
            return result;
        }

        private void ExportCsv()
        {
            if (currentResults.Count == 0)
                return;

            try
            {
                string defaultName = $"简易打法穷举_{DateTime.Now:yyyyMMdd_HHmmss}";
                string filePath;
#if PLATFORM_ANDROID
                filePath = Path.Combine(Application.persistentDataPath, defaultName + ".csv");
#else
                string chosen = StandaloneFileBrowser.SaveFilePanel("保存穷举结果", string.Empty, defaultName, "csv");
                if (string.IsNullOrEmpty(chosen))
                    return;
                filePath = chosen.Replace("\\", "/");
#endif
                var sb = new StringBuilder();
                sb.AppendLine("排名,5号位,4号位,3号位,2号位,1号位,最优打法(5到1),平均伤害,最高伤害,最低伤害,胜场,总采样,战斗结果,返秒(s)");
                foreach (var r in currentResults)
                {
                    var names = r.UnitNames ?? new List<string>();
                    string slot5 = names.Count > 0 ? EscapeCsv(names[0]) : string.Empty;
                    string slot4 = names.Count > 1 ? EscapeCsv(names[1]) : string.Empty;
                    string slot3 = names.Count > 2 ? EscapeCsv(names[2]) : string.Empty;
                    string slot2 = names.Count > 3 ? EscapeCsv(names[3]) : string.Empty;
                    string slot1 = names.Count > 4 ? EscapeCsv(names[4]) : string.Empty;
                    string resLabel = r.BestResult == Elements.eBattleResult.WIN
                        ? "击杀"
                        : (r.BestResult == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
                    sb.AppendLine($"{r.Rank},{slot5},{slot4},{slot3},{slot2},{slot1},{r.BestStrategy},{r.BestDamage},{r.BestMaxDamage},{r.BestMinDamage},{r.BestWinCount},{lastSampleCount},{resLabel},{r.BestBackTimeSeconds}");
                }

                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
                MainManager.Instance?.WindowMessage($"已导出 {currentResults.Count} 支队伍结果到：\n{filePath}");
            }
            catch (Exception ex)
            {
                MainManager.Instance?.WindowMessage($"导出 CSV 失败：\n{ex.Message}");
            }
        }

        private void ClosePanel()
        {
            CancelEnumeration();
            CancelDetailQuery();
            if (detailOverlay != null)
                detailOverlay.SetActive(false);
            if (panelRoot != null)
                panelRoot.SetActive(false);
        }

        private void CancelEnumeration()
        {
            if (enumerationCoroutine != null)
            {
                StopCoroutine(enumerationCoroutine);
                enumerationCoroutine = null;
            }

            if (enumerationCts != null)
            {
                try { enumerationCts.Cancel(); } catch { }
                enumerationCts.Dispose();
                enumerationCts = null;
            }

            isEnumerating = false;
            DisposeActiveSimulator();
        }

        private void CancelDetailQuery()
        {
            if (detailCoroutine != null)
            {
                StopCoroutine(detailCoroutine);
                detailCoroutine = null;
            }

            if (detailCts != null)
            {
                try { detailCts.Cancel(); } catch { }
                detailCts.Dispose();
                detailCts = null;
            }

            isLoadingDetail = false;
            DisposeDetailSimulator();
        }

        private void DisposeDetailSimulator()
        {
            if (detailSimulator != null)
            {
                try { detailSimulator.Dispose(); } catch { }
                detailSimulator = null;
            }
        }

        private void DisposeActiveSimulator()
        {
            if (activeSimulator != null)
            {
                try { activeSimulator.Dispose(); } catch { }
                activeSimulator = null;
            }
        }

        private void RefreshControlsState()
        {
            if (startCancelImage != null)
                startCancelImage.color = isEnumerating ? DangerButtonColor : PrimaryButtonColor;
            if (startCancelLabel != null)
                startCancelLabel.text = isEnumerating ? "取消计算" : "开始穷举";
            if (exportCsvButton != null)
                exportCsvButton.interactable = !isEnumerating && currentResults.Count > 0;
            if (seedInput != null)
                seedInput.interactable = !isEnumerating && useFixedSeed;
            if (sampleCountInput != null)
                sampleCountInput.interactable = !isEnumerating;
            if (growthModeButton != null)
                growthModeButton.interactable = !isEnumerating;
            if (enhanceModeButton != null)
                enhanceModeButton.interactable = !isEnumerating;
            if (seedModeButton != null)
                seedModeButton.interactable = !isEnumerating;
        }

        private int CompareTeamResults(SimpleTeamBestResult left, SimpleTeamBestResult right)
        {
            var leftOutcome = new SimpleStrategyOutcome
            {
                Strategy = left.BestStrategy,
                Damage = left.BestDamage,
                AverageDamage = left.BestAverageDamage,
                MinDamage = left.BestMinDamage,
                MaxDamage = left.BestMaxDamage,
                WinCount = left.BestWinCount,
                Result = left.BestResult,
                BackTimeSeconds = left.BestBackTimeSeconds,
                RemainingFrames = left.BestRemainingFrames
            };
            var rightOutcome = new SimpleStrategyOutcome
            {
                Strategy = right.BestStrategy,
                Damage = right.BestDamage,
                AverageDamage = right.BestAverageDamage,
                MinDamage = right.BestMinDamage,
                MaxDamage = right.BestMaxDamage,
                WinCount = right.BestWinCount,
                Result = right.BestResult,
                BackTimeSeconds = right.BestBackTimeSeconds,
                RemainingFrames = right.BestRemainingFrames
            };

            int cmp = SimpleStrategyHelper.CompareOutcomes(leftOutcome, rightOutcome, lastSampleCount);
            if (cmp != 0)
                return cmp;

            int count = Math.Min(left.UnitIds?.Count ?? 0, right.UnitIds?.Count ?? 0);
            for (int i = 0; i < count; i++)
            {
                int idCmp = left.UnitIds[i].CompareTo(right.UnitIds[i]);
                if (idCmp != 0)
                    return idCmp;
            }
            return 0;
        }

        private static string FormatColoredStrategyCode(string strategyCode)
        {
            if (string.IsNullOrEmpty(strategyCode))
                return string.Empty;

            var sb = new StringBuilder(strategyCode.Length * 24);
            foreach (char ch in strategyCode)
            {
                if (ch == 'O')
                    sb.Append("<color=#FFB74D>O</color>");
                else if (ch == 'A')
                    sb.Append("<color=#64B5F6>A</color>");
                else
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            if (value.Contains(",") || value.Contains("\"") || value.Contains("\n"))
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }

        private static GuildRandomData CloneRandomSettings(GuildRandomData source)
        {
            if (source == null)
                return new GuildRandomData();

            return new GuildRandomData
            {
                DataName = source.DataName,
                UseFixedRandomSeed = source.UseFixedRandomSeed,
                RandomSeed = source.RandomSeed,
                ForceNoCritical_player = source.ForceNoCritical_player,
                ForceNoCritical_enemy = source.ForceNoCritical_enemy,
                ForceIgnoreDodge_player = source.ForceIgnoreDodge_player,
                ForceIgnoreDodge_enemy = source.ForceIgnoreDodge_enemy,
                ForceCritical_player = source.ForceCritical_player,
                randomSpecialDatas = source.randomSpecialDatas?.Select(s => s != null ? new GuildRandomSpecialData
                {
                    fixTimeExec = s.fixTimeExec,
                    startFream = s.startFream,
                    endFream = s.endFream,
                    fixCountExec = s.fixCountExec,
                    countEcexNum = s.countEcexNum,
                    sourceNum = s.sourceNum,
                    sourceSkillNum = s.sourceSkillNum,
                    sourceSkillType = s.sourceSkillType,
                    targetNum = s.targetNum,
                    resuleType = s.resuleType
                } : null).ToList() ?? new List<GuildRandomSpecialData>()
            };
        }

        #region Programmatic UGUI Helpers

        private Font ResolveFont()
        {
            if (fontTemplate != null && fontTemplate.font != null)
                return fontTemplate.font;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static void StretchFull(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private static void PlaceRect(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            rect.localScale = Vector3.one;
        }

        private static RectTransform CreateRegion(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            PlaceRect(rect, anchorMin, anchorMax, offsetMin, offsetMax);
            return rect;
        }

        private static GameObject CreatePanelBox(string name, Transform parent, float width, float height, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
            go.GetComponent<Image>().color = color;
            return go;
        }

        private static void AddOutline(GameObject go, Color color, float thickness)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(thickness, thickness);
        }

        private static HorizontalLayoutGroup CreateHorizontalRow(string name, Transform parent, float spacing)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            return layout;
        }

        private static void EnsureLayoutElement(GameObject go, float minWidth = -1f, float minHeight = -1f, float flexibleWidth = -1f)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (minWidth >= 0f)
                le.minWidth = minWidth;
            if (minHeight >= 0f)
                le.minHeight = minHeight;
            if (flexibleWidth >= 0f)
                le.flexibleWidth = flexibleWidth;
        }

        private Text CreateText(string name, Transform parent, string content, int fontSize, TextAnchor alignment, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = ResolveFont();
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.text = content;
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        private Button CreateButton(string name, Transform parent, string label, Color color, int fontSize, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            if (onClick != null)
                button.onClick.AddListener(onClick);

            var text = CreateText("Label", go.transform, label, fontSize, TextAnchor.MiddleCenter, Color.white);
            StretchFull(text.rectTransform);
            text.raycastTarget = false;
            return button;
        }

        private InputField CreateInputField(string name, Transform parent, string placeholderText, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var bg = go.GetComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 1f);

            var placeholder = CreateText("Placeholder", go.transform, placeholderText, fontSize, TextAnchor.MiddleLeft, new Color(0.55f, 0.58f, 0.65f, 1f));
            PlaceRect(placeholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            placeholder.supportRichText = false;

            var textComp = CreateText("Text", go.transform, string.Empty, fontSize, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(textComp.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            textComp.supportRichText = false;

            var input = go.GetComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = textComp;
            input.placeholder = placeholder;
            return input;
        }

        private static ScrollRect CreateScrollView(string name, Transform parent, out RectTransform contentRect)
        {
            var scrollGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(parent, false);
            var scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = new Color(0.09f, 0.11f, 0.15f, 1f);

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = viewportGo.GetComponent<RectTransform>();
            StretchFull(viewportRect);
            var viewportImg = viewportGo.GetComponent<Image>();
            viewportImg.color = new Color(0f, 0f, 0f, 0.01f);

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            contentRect = contentGo.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0f, 1f);
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;
            contentRect.localScale = Vector3.one;

            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 35f;
            return scroll;
        }

        #endregion
    }
}
#endif
