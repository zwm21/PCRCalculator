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
    /// Styled to match PCRGuildCalculator's native bright card-and-pill interface.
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
            public int PrimaryTalentId;
            public int MaxRarity;
        }

        private sealed class UnitCardView
        {
            public int UnitId;
            public GameObject Root;
            public Image Border;
            public Image Background;
            public Image TalentIcon;
            public GameObject SelectedBadge;
        }

        private sealed class SlotPortraitView
        {
            public GameObject Root;
            public Image Portrait;
            public Image ModeBadgeBg;
            public Text ModeBadgeText;
            public Text NameText;
        }

        private sealed class ResultRowView
        {
            public GameObject Root;
            public Image Background;
            public Text RankText;
            public readonly List<SlotPortraitView> Slots = new List<SlotPortraitView>(TeamSize);
            public Text DamageText;
            public Text SubStatusText;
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
        private const int ResultsPerPage = 50;

        // Native PCRGuildCalculator light theme palette
        private static readonly Color BackdropColor = new Color(0.06f, 0.09f, 0.14f, 0.56f);
        private static readonly Color WindowBgColor = new Color(0.945f, 0.957f, 0.976f, 1f);
        private static readonly Color WindowBorderColor = new Color(0.72f, 0.78f, 0.87f, 1f);
        private static readonly Color HeaderBgColor = new Color(0.227f, 0.427f, 0.698f, 1f);
        private static readonly Color HeaderBadgeBgColor = new Color(0.165f, 0.333f, 0.569f, 1f);
        private static readonly Color CardBgColor = Color.white;
        private static readonly Color CardBorderColor = new Color(0.835f, 0.867f, 0.918f, 1f);
        private static readonly Color SubtleSurfaceColor = new Color(0.953f, 0.965f, 0.984f, 1f);
        private static readonly Color TableHeaderBgColor = new Color(0.902f, 0.933f, 0.976f, 1f);
        private static readonly Color ScrollViewportBgColor = new Color(0.914f, 0.933f, 0.965f, 1f);

        private static readonly Color TextPrimaryColor = new Color(0.196f, 0.196f, 0.196f, 1f);
        private static readonly Color TextSecondaryColor = new Color(0.39f, 0.44f, 0.52f, 1f);
        private static readonly Color TextMutedColor = new Color(0.55f, 0.60f, 0.68f, 1f);

        private static readonly Color SelectedCardColor = new Color(1f, 0.965f, 0.863f, 1f);
        private static readonly Color SelectedBorderColor = new Color(0.92f, 0.60f, 0.12f, 1f);
        private static readonly Color Rank1RowColor = new Color(1f, 0.976f, 0.894f, 1f);
        private static readonly Color RowEvenColor = Color.white;
        private static readonly Color RowOddColor = new Color(0.965f, 0.976f, 0.992f, 1f);

        private static readonly Color PrimaryGreenColor = new Color(0.188f, 0.612f, 0.357f, 1f);
        private static readonly Color PrimaryBlueColor = new Color(0.235f, 0.486f, 0.788f, 1f);
        private static readonly Color SecondaryButtonColor = new Color(0.918f, 0.937f, 0.965f, 1f);
        private static readonly Color DangerRedColor = new Color(0.835f, 0.294f, 0.322f, 1f);
        private static readonly Color SetOrangeColor = new Color(0.925f, 0.475f, 0.125f, 1f);
        private static readonly Color AutoBlueColor = new Color(0.169f, 0.506f, 0.867f, 1f);

        private static readonly Color[] TalentFilterColors =
        {
            new Color(0.235f, 0.486f, 0.788f, 1f), // 全部
            new Color(0.875f, 0.333f, 0.298f, 1f), // 火
            new Color(0.204f, 0.569f, 0.898f, 1f), // 水
            new Color(0.227f, 0.651f, 0.388f, 1f), // 风
            new Color(0.890f, 0.608f, 0.118f, 1f), // 光
            new Color(0.533f, 0.361f, 0.878f, 1f), // 暗
        };

        private static SimpleStrategyPanel instance;

        private GuildManager guildManager;
        private Text fontTemplate;
        private Sprite nativePanelSprite;
        private Sprite nativeButtonSprite;
        private Sprite nativeInputSprite;
        private Sprite nativeCheckboxBgSprite;
        private Sprite nativeCheckmarkSprite;
        private Sprite nativeScrollTrackSprite;
        private Sprite nativeScrollHandleSprite;

        private bool uiBuilt;
        private bool catalogInitialized;
        private bool hasInitializedDefaultPool;

        private GameObject panelRoot;
        private Text bossInfoText;
        private InputField searchInput;
        private readonly List<Button> talentFilterButtons = new List<Button>();
        private readonly List<Text> talentFilterLabels = new List<Text>();
        private readonly List<Button> positionFilterButtons = new List<Button>();
        private readonly List<Text> positionFilterLabels = new List<Text>();
        private Button selectedOnlyButton;
        private Text selectedOnlyLabel;
        private Text selectedCountBadgeText;
        private Text poolCountText;
        private ScrollRect unitGridScrollRect;
        private RectTransform unitGridContent;

        private Button growthModeButton;
        private Text growthModeLabel;
        private Button enhanceModeButton;
        private Text enhanceModeLabel;
        private Toggle fixedSeedToggle;
        private InputField seedInput;
        private InputField sampleCountInput;
        private Text enhanceSummaryText;

        private Button startCancelButton;
        private Image startCancelImage;
        private Text startCancelLabel;
        private Button exportCsvButton;
        private Image progressFill;
        private Text progressPercentText;
        private Text statusText;
        private ScrollRect resultScrollRect;
        private RectTransform resultListContent;

        private Text pageSummaryText;
        private Button firstPageButton;
        private Button prevPageButton;
        private Text pageIndicatorText;
        private Button nextPageButton;
        private Button lastPageButton;

        private GameObject detailOverlay;
        private Text detailTitleText;
        private Text detailStatusText;
        private readonly List<SlotPortraitView> detailTeamSlots = new List<SlotPortraitView>(TeamSize);
        private ScrollRect detailScrollRect;
        private RectTransform detailListContent;
        private readonly List<DetailRowView> detailRows = new List<DetailRowView>();

        private readonly List<UnitCandidateEntry> allCandidates = new List<UnitCandidateEntry>();
        private readonly Dictionary<int, UnitCandidateEntry> candidateMap = new Dictionary<int, UnitCandidateEntry>();
        private readonly Dictionary<int, Sprite> unitIconSprites = new Dictionary<int, Sprite>();
        private readonly Dictionary<int, UnitCardView> cardViews = new Dictionary<int, UnitCardView>();
        private readonly HashSet<int> selectedUnitIds = new HashSet<int>();
        private readonly Dictionary<int, List<string>> aliasByUnitId = new Dictionary<int, List<string>>();
        private readonly Dictionary<int, List<string>> pinyinByUnitId = new Dictionary<int, List<string>>();

        private readonly List<ResultRowView> resultRowPool = new List<ResultRowView>();
        private readonly List<SimpleTeamBestResult> currentResults = new List<SimpleTeamBestResult>();
        private readonly Dictionary<int, UnitData> lastEvaluatedUnits = new Dictionary<int, UnitData>();

        private int activeTalentFilter;
        private int activePositionFilter;
        private bool showSelectedOnly;
        private bool useMaxGrowth = true;
        private EnhanceMode enhanceMode = EnhanceMode.AutoGlobalFirst;
        private bool useFixedSeed = true;
        private bool isEnumerating;
        private bool isLoadingDetail;
        private int currentPage;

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
                StretchFull(host.GetComponent<RectTransform>());

                var backdropImage = host.GetComponent<Image>();
                backdropImage.color = BackdropColor;
                backdropImage.raycastTarget = true;

                instance = host.GetComponent<SimpleStrategyPanel>();
                instance.panelRoot = host;
                instance.guildManager = manager;
                instance.CacheNativeSceneTemplates(manager);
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

        private void CacheNativeSceneTemplates(GuildManager manager)
        {
            fontTemplate = manager.BossText != null ? manager.BossText : manager.version;

            var sidebar = manager.version != null ? manager.version.transform.parent : null;
            var sidebarImage = sidebar != null ? sidebar.GetComponent<Image>() : null;
            if (sidebarImage != null)
                nativePanelSprite = sidebarImage.sprite;

            var templateBtnTrans = sidebar != null ? sidebar.Find("设置阵容") : null;
            var templateBtnImage = templateBtnTrans != null ? templateBtnTrans.GetComponent<Image>() : null;
            if (templateBtnImage != null)
                nativeButtonSprite = templateBtnImage.sprite;
            if (nativePanelSprite == null)
                nativePanelSprite = nativeButtonSprite;

            var randomSeedImage = manager.RandomSeed != null ? manager.RandomSeed.GetComponent<Image>() : null;
            if (randomSeedImage != null)
                nativeInputSprite = randomSeedImage.sprite;

            if (manager.UseFixedRandomSeed != null)
            {
                if (manager.UseFixedRandomSeed.targetGraphic is Image bgImg)
                    nativeCheckboxBgSprite = bgImg.sprite;
                if (manager.UseFixedRandomSeed.graphic is Image checkImg)
                    nativeCheckmarkSprite = checkImg.sprite;
            }

            var rootScroll = manager.transform.root.GetComponentInChildren<Scrollbar>(true);
            if (rootScroll != null)
            {
                var trackImg = rootScroll.GetComponent<Image>();
                if (trackImg != null)
                    nativeScrollTrackSprite = trackImg.sprite;
                if (rootScroll.targetGraphic is Image handleImg)
                    nativeScrollHandleSprite = handleImg.sprite;
            }
        }

        private void BuildUI()
        {
            if (uiBuilt)
                return;

            var window = CreatePanelBox("Window", transform, 1200f, 668f, WindowBgColor, nativePanelSprite);
            var windowRect = window.GetComponent<RectTransform>();
            AddOutline(window, WindowBorderColor, 1.5f);

            BuildHeader(windowRect);
            var body = CreateRegion("Body", windowRect, Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -54f));
            BuildLeftColumn(body);
            BuildRightColumn(body);
            BuildDetailOverlay(windowRect);

            uiBuilt = true;
        }

        private void BuildHeader(RectTransform windowRect)
        {
            var header = CreateRegion("Header", windowRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -46f), Vector2.zero);
            var headerBg = header.gameObject.AddComponent<Image>();
            headerBg.color = HeaderBgColor;

            var title = CreateText("Title", header, "简易打法伤害穷举", 18, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(title.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(16f, 0f), new Vector2(190f, 0f));
            title.fontStyle = FontStyle.Bold;

            var tagObj = new GameObject("ModeTag", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            tagObj.transform.SetParent(header, false);
            var tagRect = tagObj.GetComponent<RectTransform>();
            PlaceRect(tagRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(196f, -12f), new Vector2(362f, 12f));
            ApplyRoundedSprite(tagObj.GetComponent<Image>(), nativeButtonSprite, HeaderBadgeBgColor);
            var tagText = CreateText("TagText", tagObj.transform, "O = SET   /   A = AUTO", 12, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f, 1f));
            StretchFull(tagText.rectTransform);
            tagText.fontStyle = FontStyle.Bold;

            var bossBadgeObj = new GameObject("BossBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bossBadgeObj.transform.SetParent(header, false);
            PlaceRect(bossBadgeObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(376f, -14f), new Vector2(-100f, 14f));
            ApplyRoundedSprite(bossBadgeObj.GetComponent<Image>(), nativeButtonSprite, HeaderBadgeBgColor);

            bossInfoText = CreateText("BossInfo", bossBadgeObj.transform, "当前目标: 未选择", 13, TextAnchor.MiddleLeft, new Color(1f, 0.96f, 0.84f, 1f));
            PlaceRect(bossInfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f));
            bossInfoText.fontStyle = FontStyle.Bold;

            var closeBtn = CreateRoundedButton("CloseBtn", header, "关闭", DangerRedColor, Color.white, 13, ClosePanel);
            PlaceRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-86f, -15f), new Vector2(-12f, 15f));
            closeBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;
        }

        private void BuildLeftColumn(RectTransform body)
        {
            var left = CreateRegion("LeftColumn", body, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(478f, 0f));
            var leftBg = left.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(leftBg, nativePanelSprite, CardBgColor);
            AddOutline(left.gameObject, CardBorderColor, 1f);

            // Title + selected pill
            var sectionTitle = CreateText("LeftTitle", left, "可选角色范围", 15, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(sectionTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -32f), new Vector2(-120f, -6f));
            sectionTitle.fontStyle = FontStyle.Bold;

            var countBadgeObj = new GameObject("SelectedCountBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            countBadgeObj.transform.SetParent(left, false);
            PlaceRect(countBadgeObj.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-114f, -30f), new Vector2(-12f, -8f));
            ApplyRoundedSprite(countBadgeObj.GetComponent<Image>(), nativeButtonSprite, TableHeaderBgColor);
            selectedCountBadgeText = CreateText("CountText", countBadgeObj.transform, "已选 0 人", 12, TextAnchor.MiddleCenter, PrimaryBlueColor);
            StretchFull(selectedCountBadgeText.rectTransform);
            selectedCountBadgeText.fontStyle = FontStyle.Bold;

            // Search bar
            searchInput = CreateNativeInputField("SearchInput", left, "搜索角色名 / 别名 / 拼音 / ID...", 13);
            PlaceRect(searchInput.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -64f), new Vector2(-78f, -36f));
            searchInput.onValueChanged.AddListener(_ => RefreshUnitGridVisibility());

            var clearSearchBtn = CreateRoundedButton("ClearSearchBtn", left, "重置", SecondaryButtonColor, TextPrimaryColor, 12, () =>
            {
                if (searchInput != null)
                    searchInput.text = string.Empty;
            });
            PlaceRect(clearSearchBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-72f, -64f), new Vector2(-12f, -36f));

            // Talent filter row (with native element icons when available)
            var talentRow = CreateHorizontalRow("TalentRow", left, 5f);
            PlaceRect(talentRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -96f), new Vector2(-12f, -68f));
            string[] talentLabels = { "全部", "火", "水", "风", "光", "暗" };
            talentFilterButtons.Clear();
            talentFilterLabels.Clear();
            for (int i = 0; i < talentLabels.Length; i++)
            {
                int talentIdx = i;
                Sprite icon = talentIdx > 0 && guildManager != null && guildManager.TalentSprites != null && talentIdx <= guildManager.TalentSprites.Count
                    ? guildManager.TalentSprites[talentIdx - 1]
                    : null;
                var btn = CreateIconLabelButton($"Talent_{i}", talentRow.transform, talentLabels[i], icon, SecondaryButtonColor, TextPrimaryColor, 12, out var lbl, () => SetTalentFilter(talentIdx));
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 28f);
                talentFilterButtons.Add(btn);
                talentFilterLabels.Add(lbl);
            }

            // Position filter row
            var posRow = CreateHorizontalRow("PosRow", left, 5f);
            PlaceRect(posRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -126f), new Vector2(-12f, -100f));
            string[] posLabels = { "全部站位", "前卫", "中卫", "后卫" };
            positionFilterButtons.Clear();
            positionFilterLabels.Clear();
            for (int i = 0; i < posLabels.Length; i++)
            {
                int posIdx = i;
                var btn = CreateRoundedButton($"Pos_{i}", posRow.transform, posLabels[i], SecondaryButtonColor, TextPrimaryColor, 12, () => SetPositionFilter(posIdx));
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 26f);
                positionFilterButtons.Add(btn);
                positionFilterLabels.Add(btn.GetComponentInChildren<Text>(true));
            }

            // Quick actions row (including 仅看已选 toggle)
            var actionRow = CreateHorizontalRow("PoolActionRow", left, 5f);
            PlaceRect(actionRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -158f), new Vector2(-12f, -130f));

            var importTeamBtn = CreateRoundedButton("ImportCurrentTeamBtn", actionRow.transform, "导入当前队", PrimaryBlueColor, Color.white, 12, ImportCurrentTeamToPool);
            EnsureLayoutElement(importTeamBtn.gameObject, flexibleWidth: 1.05f, minHeight: 28f);

            var selectFilteredBtn = CreateRoundedButton("SelectFilteredBtn", actionRow.transform, "全选筛选", PrimaryBlueColor, Color.white, 12, SelectAllFilteredUnits);
            EnsureLayoutElement(selectFilteredBtn.gameObject, flexibleWidth: 0.95f, minHeight: 28f);

            selectedOnlyButton = CreateRoundedButton("SelectedOnlyBtn", actionRow.transform, "仅看已选", SecondaryButtonColor, TextPrimaryColor, 12, ToggleSelectedOnlyFilter);
            selectedOnlyLabel = selectedOnlyButton.GetComponentInChildren<Text>(true);
            EnsureLayoutElement(selectedOnlyButton.gameObject, flexibleWidth: 0.95f, minHeight: 28f);

            var clearPoolBtn = CreateRoundedButton("ClearPoolBtn", actionRow.transform, "清空", DangerRedColor, Color.white, 12, ClearSelectedPool);
            EnsureLayoutElement(clearPoolBtn.gameObject, flexibleWidth: 0.65f, minHeight: 28f);

            poolCountText = CreateText("PoolCountText", left, "已选 0 人", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(poolCountText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -184f), new Vector2(-12f, -160f));
            poolCountText.fontStyle = FontStyle.Bold;

            // Scrollable unit grid with visible vertical scrollbar
            unitGridScrollRect = CreateScrollView("UnitGridScroll", left, ScrollViewportBgColor, out unitGridContent);
            PlaceRect(unitGridScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -186f));
            AddOutline(unitGridScrollRect.gameObject, CardBorderColor, 1f);

            var grid = unitGridContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(82f, 94f);
            grid.spacing = new Vector2(5f, 6f);
            grid.padding = new RectOffset(6, 6, 6, 6);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperLeft;

            var fitter = unitGridContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void BuildRightColumn(RectTransform body)
        {
            var right = CreateRegion("RightColumn", body, Vector2.zero, Vector2.one, new Vector2(488f, 0f), Vector2.zero);

            // Top configuration card
            var configBox = CreateRegion("ConfigBox", right, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -124f), Vector2.zero);
            var configBg = configBox.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(configBg, nativePanelSprite, CardBgColor);
            AddOutline(configBox.gameObject, CardBorderColor, 1f);

            // Row 1: Growth, Enhance, Fixed Seed checkbox, Seed input, Sample count
            var row1 = CreateHorizontalRow("ConfigRow1", configBox, 6f);
            PlaceRect(row1.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -38f), new Vector2(-10f, -8f));

            growthModeButton = CreateRoundedButton("GrowthModeBtn", row1.transform, "练度: 上限拉满(默认)", SubtleSurfaceColor, TextPrimaryColor, 12, ToggleGrowthMode);
            growthModeLabel = growthModeButton.GetComponentInChildren<Text>(true);
            AddOutline(growthModeButton.gameObject, CardBorderColor, 1f);
            EnsureLayoutElement(growthModeButton.gameObject, minWidth: 162f, flexibleWidth: 1.25f, minHeight: 28f);

            enhanceModeButton = CreateRoundedButton("EnhanceModeBtn", row1.transform, "属性: 默认(全局优先)", SubtleSurfaceColor, TextPrimaryColor, 12, CycleEnhanceMode);
            enhanceModeLabel = enhanceModeButton.GetComponentInChildren<Text>(true);
            AddOutline(enhanceModeButton.gameObject, CardBorderColor, 1f);
            EnsureLayoutElement(enhanceModeButton.gameObject, minWidth: 152f, flexibleWidth: 1.15f, minHeight: 28f);

            fixedSeedToggle = CreateNativeCheckbox("FixedSeedToggle", row1.transform, "固定种子", useFixedSeed, OnFixedSeedToggleChanged);
            EnsureLayoutElement(fixedSeedToggle.gameObject, minWidth: 86f, minHeight: 28f);

            seedInput = CreateNativeInputField("SeedInput", row1.transform, "666", 12);
            seedInput.characterValidation = InputField.CharacterValidation.Integer;
            EnsureLayoutElement(seedInput.gameObject, minWidth: 82f, minHeight: 28f);

            var sampleLabel = CreateText("SampleLabel", row1.transform, "采样", 12, TextAnchor.MiddleRight, TextSecondaryColor);
            EnsureLayoutElement(sampleLabel.gameObject, minWidth: 32f, minHeight: 28f);

            sampleCountInput = CreateNativeInputField("SampleInput", row1.transform, "1", 12);
            sampleCountInput.characterValidation = InputField.CharacterValidation.Integer;
            sampleCountInput.text = "1";
            EnsureLayoutElement(sampleCountInput.gameObject, minWidth: 48f, minHeight: 28f);

            // Row 2: Live attribute enhance summary
            enhanceSummaryText = CreateText("EnhanceSummary", configBox, "属性练度加载中...", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(enhanceSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -64f), new Vector2(-12f, -42f));

            // Row 3: Action buttons + progress bar
            var row3 = CreateRegion("ControlRow", configBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -98f), new Vector2(-10f, -66f));

            startCancelButton = CreateRoundedButton("StartCancelBtn", row3, "开始穷举", PrimaryGreenColor, Color.white, 14, OnStartOrCancelClicked);
            startCancelImage = startCancelButton.GetComponent<Image>();
            startCancelLabel = startCancelButton.GetComponentInChildren<Text>(true);
            startCancelLabel.fontStyle = FontStyle.Bold;
            PlaceRect(startCancelButton.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(128f, 0f));

            exportCsvButton = CreateRoundedButton("ExportCsvBtn", row3, "导出 CSV", PrimaryBlueColor, Color.white, 13, ExportCsv);
            exportCsvButton.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;
            PlaceRect(exportCsvButton.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0f, 1f), new Vector2(136f, 0f), new Vector2(226f, 0f));

            var progressBg = CreateRegion("ProgressBg", row3, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(236f, -12f), new Vector2(0f, 12f));
            var progressBgImg = progressBg.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(progressBgImg, nativeButtonSprite, new Color(0.89f, 0.92f, 0.96f, 1f));
            AddOutline(progressBg.gameObject, CardBorderColor, 1f);

            var progressFillRect = CreateRegion("ProgressFill", progressBg, Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            progressFill = progressFillRect.gameObject.AddComponent<Image>();
            progressFill.color = new Color(0.55f, 0.87f, 0.66f, 1f);
            progressFill.type = Image.Type.Filled;
            progressFill.fillMethod = Image.FillMethod.Horizontal;
            progressFill.fillOrigin = 0;
            progressFill.fillAmount = 0f;

            progressPercentText = CreateText("ProgressPercent", progressBg, "就绪", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            StretchFull(progressPercentText.rectTransform);
            progressPercentText.fontStyle = FontStyle.Bold;

            statusText = CreateText("StatusText", configBox, "请选择至少 5 名角色后点击「开始穷举」", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(statusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 4f), new Vector2(-12f, 24f));

            // Leaderboard card
            var resultBox = CreateRegion("ResultBox", right, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -132f));
            var resultBg = resultBox.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(resultBg, nativePanelSprite, CardBgColor);
            AddOutline(resultBox.gameObject, CardBorderColor, 1f);

            BuildLeaderboardHeader(resultBox);

            resultScrollRect = CreateScrollView("ResultScroll", resultBox, ScrollViewportBgColor, out resultListContent);
            PlaceRect(resultScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 36f), new Vector2(-8f, -32f));

            var vLayout = resultListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 4f;
            vLayout.padding = new RectOffset(4, 4, 4, 4);
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = false;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;

            var vFitter = resultListContent.gameObject.AddComponent<ContentSizeFitter>();
            vFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            vFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            BuildLeaderboardFooter(resultBox);
        }

        private void BuildLeaderboardHeader(RectTransform resultBox)
        {
            var headerBar = CreateRegion("TableHeader", resultBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -30f), new Vector2(-8f, -4f));
            var headerBg = headerBar.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(headerBg, nativeButtonSprite, TableHeaderBgColor);

            // Offset by -12px on the right so column headers align identically with ScrollRect viewport (which reserves 12px for scrollbar)
            var inner = CreateRegion("HeaderCols", headerBar, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-16f, 0f));

            var hRank = CreateText("HRank", inner, "排名", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hRank.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(44f, 0f));
            hRank.fontStyle = FontStyle.Bold;

            var hTeam = CreateText("HTeam", inner, "阵容 (5号位 -> 1号位，头像角标即 O/A)", 12, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(hTeam.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(50f, 0f), new Vector2(-312f, 0f));
            hTeam.fontStyle = FontStyle.Bold;

            var hDmg = CreateText("HDmg", inner, "最高伤害 / 返秒", 12, TextAnchor.MiddleRight, TextPrimaryColor);
            PlaceRect(hDmg.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-308f, 0f), new Vector2(-186f, 0f));
            hDmg.fontStyle = FontStyle.Bold;

            var hStrat = CreateText("HStrat", inner, "最优打法", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hStrat.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 0f), new Vector2(-112f, 0f));
            hStrat.fontStyle = FontStyle.Bold;

            var hOps = CreateText("HOps", inner, "操作", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hOps.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 0f), new Vector2(-4f, 0f));
            hOps.fontStyle = FontStyle.Bold;
        }

        private void BuildLeaderboardFooter(RectTransform resultBox)
        {
            var footer = CreateRegion("TableFooter", resultBox, Vector2.zero, new Vector2(1f, 0f), new Vector2(8f, 4f), new Vector2(-8f, 34f));
            var footerBg = footer.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(footerBg, nativeButtonSprite, SubtleSurfaceColor);

            pageSummaryText = CreateText("PageSummary", footer, "暂无结果，待计算完成后可翻页浏览全部队伍或导出 CSV", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(pageSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-236f, 0f));

            var pager = CreateHorizontalRow("Pager", footer, 4f);
            PlaceRect(pager.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-232f, -12f), new Vector2(-6f, 12f));

            firstPageButton = CreateRoundedButton("FirstPage", pager.transform, "首页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(0));
            EnsureLayoutElement(firstPageButton.gameObject, minWidth: 42f, minHeight: 24f);

            prevPageButton = CreateRoundedButton("PrevPage", pager.transform, "上页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(currentPage - 1));
            EnsureLayoutElement(prevPageButton.gameObject, minWidth: 42f, minHeight: 24f);

            pageIndicatorText = CreateText("PageIndicator", pager.transform, "0/0", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            pageIndicatorText.fontStyle = FontStyle.Bold;
            EnsureLayoutElement(pageIndicatorText.gameObject, minWidth: 46f, flexibleWidth: 1f, minHeight: 24f);

            nextPageButton = CreateRoundedButton("NextPage", pager.transform, "下页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(currentPage + 1));
            EnsureLayoutElement(nextPageButton.gameObject, minWidth: 42f, minHeight: 24f);

            lastPageButton = CreateRoundedButton("LastPage", pager.transform, "末页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(GetTotalPages() - 1));
            EnsureLayoutElement(lastPageButton.gameObject, minWidth: 42f, minHeight: 24f);
        }

        private void BuildDetailOverlay(RectTransform windowRect)
        {
            var overlayObj = new GameObject("StrategyDetailOverlay", typeof(RectTransform));
            overlayObj.transform.SetParent(windowRect, false);
            StretchFull(overlayObj.GetComponent<RectTransform>());

            var backdropObj = new GameObject("BackdropDismiss", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            backdropObj.transform.SetParent(overlayObj.transform, false);
            StretchFull(backdropObj.GetComponent<RectTransform>());

            var dim = backdropObj.GetComponent<Image>();
            dim.color = BackdropColor;
            dim.raycastTarget = true;

            var backdropBtn = backdropObj.GetComponent<Button>();
            backdropBtn.targetGraphic = dim;
            backdropBtn.transition = Selectable.Transition.None;
            backdropBtn.onClick.AddListener(() =>
            {
                CancelDetailQuery();
                if (detailOverlay != null)
                    detailOverlay.SetActive(false);
            });

            var modal = CreatePanelBox("DetailModal", overlayObj.transform, 860f, 560f, WindowBgColor, nativePanelSprite);
            var modalRect = modal.GetComponent<RectTransform>();
            AddOutline(modal, WindowBorderColor, 1.5f);

            // Header
            var header = CreateRegion("DetailHeader", modalRect, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, -42f));
            header.gameObject.AddComponent<Image>().color = HeaderBgColor;

            detailTitleText = CreateText("DetailTitle", header, "32 种简易打法明细 (5号位 -> 1号位)", 15, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(detailTitleText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 0f), new Vector2(-94f, 0f));
            detailTitleText.fontStyle = FontStyle.Bold;

            var closeDetailBtn = CreateRoundedButton("CloseDetailBtn", header, "关闭", DangerRedColor, Color.white, 13, () =>
            {
                CancelDetailQuery();
                if (detailOverlay != null)
                    detailOverlay.SetActive(false);
            });
            PlaceRect(closeDetailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-84f, -14f), new Vector2(-12f, 14f));

            // 5-unit portrait strip in detail header so users see exact 5->1 positions
            var teamStrip = CreateRegion("DetailTeamStrip", modalRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -108f), new Vector2(-12f, -48f));
            ApplyRoundedSprite(teamStrip.gameObject.AddComponent<Image>(), nativePanelSprite, CardBgColor);
            AddOutline(teamStrip.gameObject, CardBorderColor, 1f);

            var stripRow = CreateHorizontalRow("StripRow", teamStrip, 10f);
            PlaceRect(stripRow.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(16f, 4f), new Vector2(-16f, -4f));
            detailTeamSlots.Clear();
            for (int i = 0; i < TeamSize; i++)
            {
                var slot = CreateSlotPortraitView(stripRow.transform, showBadge: false, iconSize: 34f);
                EnsureLayoutElement(slot.Root, flexibleWidth: 1f, minHeight: 50f);
                detailTeamSlots.Add(slot);
            }

            detailStatusText = CreateText("DetailStatus", modalRect, "正在查询 32 种打法...", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(detailStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -134f), new Vector2(-14f, -112f));

            detailScrollRect = CreateScrollView("DetailScroll", modalRect, ScrollViewportBgColor, out detailListContent);
            PlaceRect(detailScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -138f));
            AddOutline(detailScrollRect.gameObject, CardBorderColor, 1f);

            var dLayout = detailListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            dLayout.spacing = 4f;
            dLayout.padding = new RectOffset(4, 4, 4, 4);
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
                if (fixedSeedToggle != null)
                    fixedSeedToggle.SetIsOnWithoutNotify(useFixedSeed);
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
            bossInfoText.text = $"目标: {bossName}   |   战斗时限: {limitTime}s";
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
            unitIconSprites.Clear();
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

                var talentList = rarityData.detailData.talent_id != null
                    ? new List<int>(rarityData.detailData.talent_id)
                    : new List<int>();

                var entry = new UnitCandidateEntry
                {
                    UnitId = unitId,
                    DisplayName = displayName,
                    SearchBlob = string.Join("|", names.Distinct()).ToUpperInvariant(),
                    PinyinBlob = string.Join("|", pinyins.Where(p => !string.IsNullOrEmpty(p)).Distinct()),
                    SearchAreaWidth = rarityData.detailData.searchAreaWidth,
                    PositionType = rarityData.unitPositionType,
                    TalentIds = talentList,
                    PrimaryTalentId = talentList.Count > 0 ? talentList[0] : 0,
                    MaxRarity = maxRarity
                };

                allCandidates.Add(entry);
                candidateMap[unitId] = entry;
                var iconSprite = TryGetUnitIcon(unitId, maxRarity);
                if (iconSprite != null)
                    unitIconSprites[unitId] = iconSprite;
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

            var borderImg = cardObj.GetComponent<Image>();
            ApplyRoundedSprite(borderImg, nativeButtonSprite, CardBorderColor);

            var innerObj = new GameObject("Inner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            innerObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(innerObj.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            var innerImg = innerObj.GetComponent<Image>();
            ApplyRoundedSprite(innerImg, nativeButtonSprite, CardBgColor);
            innerImg.raycastTarget = false;

            var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(iconObj.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-32f, -68f), new Vector2(32f, -4f));
            var iconImg = iconObj.GetComponent<Image>();
            iconImg.raycastTarget = false;
            if (unitIconSprites.TryGetValue(entry.UnitId, out var sprite) && sprite != null)
            {
                iconImg.sprite = sprite;
                iconImg.color = Color.white;
            }
            else
            {
                iconImg.color = new Color(0.84f, 0.88f, 0.94f, 1f);
            }

            // Official element corner icon when available
            Image talentIcon = null;
            if (entry.PrimaryTalentId >= 1 &&
                guildManager != null &&
                guildManager.TalentSprites != null &&
                entry.PrimaryTalentId <= guildManager.TalentSprites.Count &&
                guildManager.TalentSprites[entry.PrimaryTalentId - 1] != null)
            {
                var tObj = new GameObject("TalentBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                tObj.transform.SetParent(cardObj.transform, false);
                PlaceRect(tObj.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(5f, -23f), new Vector2(23f, -5f));
                talentIcon = tObj.GetComponent<Image>();
                talentIcon.sprite = guildManager.TalentSprites[entry.PrimaryTalentId - 1];
                talentIcon.preserveAspect = true;
                talentIcon.raycastTarget = false;
            }

            var nameText = CreateText("Name", cardObj.transform, entry.DisplayName, 11, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(nameText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(3f, 2f), new Vector2(-3f, 24f));
            nameText.resizeTextForBestFit = true;
            nameText.resizeTextMinSize = 8;
            nameText.resizeTextMaxSize = 11;
            nameText.raycastTarget = false;

            // Crisp selected check pill in top-right corner
            var badgeObj = new GameObject("SelectedBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            badgeObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(badgeObj.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -22f), new Vector2(-4f, -4f));
            ApplyRoundedSprite(badgeObj.GetComponent<Image>(), nativeButtonSprite, SelectedBorderColor);
            badgeObj.GetComponent<Image>().raycastTarget = false;
            var checkText = CreateText("Check", badgeObj.transform, "✓", 12, TextAnchor.MiddleCenter, Color.white);
            StretchFull(checkText.rectTransform);
            checkText.fontStyle = FontStyle.Bold;
            checkText.raycastTarget = false;
            badgeObj.SetActive(false);

            int capturedId = entry.UnitId;
            var button = cardObj.GetComponent<Button>();
            button.targetGraphic = innerImg;
            button.onClick.AddListener(() => ToggleUnitSelection(capturedId));

            return new UnitCardView
            {
                UnitId = entry.UnitId,
                Root = cardObj,
                Border = borderImg,
                Background = innerImg,
                TalentIcon = talentIcon,
                SelectedBadge = badgeObj
            };
        }

        private Sprite GetOrLoadUnitIcon(int unitId)
        {
            if (unitIconSprites.TryGetValue(unitId, out var cached) && cached != null)
                return cached;

            int maxRarity = candidateMap.TryGetValue(unitId, out var entry) ? entry.MaxRarity : 6;
            var loaded = TryGetUnitIcon(unitId, maxRarity);
            if (loaded != null)
                unitIconSprites[unitId] = loaded;
            return loaded;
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
            if (showSelectedOnly)
                RefreshUnitGridVisibility();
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

        private void ToggleSelectedOnlyFilter()
        {
            showSelectedOnly = !showSelectedOnly;
            RefreshFilterButtonVisuals();
            RefreshUnitGridVisibility();
        }

        private void RefreshFilterButtonVisuals()
        {
            for (int i = 0; i < talentFilterButtons.Count; i++)
            {
                bool active = i == activeTalentFilter;
                var img = talentFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = active ? TalentFilterColors[Mathf.Clamp(i, 0, TalentFilterColors.Length - 1)] : SecondaryButtonColor;
                if (i < talentFilterLabels.Count && talentFilterLabels[i] != null)
                    talentFilterLabels[i].color = active ? Color.white : TextPrimaryColor;
            }

            for (int i = 0; i < positionFilterButtons.Count; i++)
            {
                bool active = i == activePositionFilter;
                var img = positionFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = active ? PrimaryBlueColor : SecondaryButtonColor;
                if (i < positionFilterLabels.Count && positionFilterLabels[i] != null)
                    positionFilterLabels[i].color = active ? Color.white : TextPrimaryColor;
            }

            if (selectedOnlyButton != null)
            {
                var img = selectedOnlyButton.GetComponent<Image>();
                if (img != null)
                    img.color = showSelectedOnly ? SelectedBorderColor : SecondaryButtonColor;
                if (selectedOnlyLabel != null)
                {
                    selectedOnlyLabel.color = showSelectedOnly ? Color.white : TextPrimaryColor;
                    selectedOnlyLabel.text = showSelectedOnly ? "显示全部" : "仅看已选";
                }
            }
        }

        private bool MatchesFilters(UnitCandidateEntry entry)
        {
            if (showSelectedOnly && !selectedUnitIds.Contains(entry.UnitId))
                return false;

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
            if (unitGridScrollRect != null)
                unitGridScrollRect.verticalNormalizedPosition = 1f;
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
            view.Background.color = isSelected ? SelectedCardColor : CardBgColor;
            view.Border.color = isSelected ? SelectedBorderColor : CardBorderColor;
            view.SelectedBadge.SetActive(isSelected);
        }

        private void RefreshPoolFormulaText()
        {
            int count = selectedUnitIds.Count;
            if (selectedCountBadgeText != null)
                selectedCountBadgeText.text = $"已选 {count} 人";

            if (poolCountText == null)
                return;

            if (count < TeamSize)
            {
                poolCountText.text = $"还需至少 {TeamSize - count} 名角色（总计至少 {TeamSize} 名不同角色）";
                poolCountText.color = DangerRedColor;
                return;
            }

            long comb = SimpleStrategyHelper.CountCombinations(count, TeamSize);
            long battles = comb == long.MaxValue || comb > long.MaxValue / 32 ? long.MaxValue : comb * 32L;
            poolCountText.text = comb == long.MaxValue
                ? $"组合估算：C({count},5) 超过可显示上限"
                : $"组合估算：C({count}, 5) = {comb:N0} 支队伍  ×  32 种打法  =  {battles:N0} 场";
            poolCountText.color = new Color(0.145f, 0.502f, 0.294f, 1f);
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
            if (showSelectedOnly)
                RefreshUnitGridVisibility();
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
            if (showSelectedOnly)
                RefreshUnitGridVisibility();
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

        private void OnFixedSeedToggleChanged(bool isOn)
        {
            if (isEnumerating)
            {
                if (fixedSeedToggle != null)
                    fixedSeedToggle.SetIsOnWithoutNotify(useFixedSeed);
                return;
            }

            useFixedSeed = isOn;
            RefreshConfigVisuals();
        }

        private void RefreshConfigVisuals()
        {
            if (growthModeLabel != null)
                growthModeLabel.text = useMaxGrowth ? "练度: 上限拉满(默认)" : "练度: 已保存Box";

            if (enhanceModeLabel != null)
            {
                enhanceModeLabel.text = enhanceMode switch
                {
                    EnhanceMode.AutoGlobalFirst => "属性: 默认(全局优先)",
                    EnhanceMode.GlobalOnly => "属性: 全局配置",
                    EnhanceMode.CurrentTeamOnly => "属性: 当前队伍",
                    _ => "属性: 默认(全局优先)"
                };
            }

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
                    $"   |   EX节点:{config.talentSkill.Count}  队技:{config.teamSkill.Count}  职介:{config.roleMastery.Count}";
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
                if (progressPercentText != null)
                    progressPercentText.text = "已取消";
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

            currentPage = 0;
            currentResults.Clear();
            RefreshLeaderboard(resetScroll: true);
            RefreshBossHeader();

            isEnumerating = true;
            if (progressFill != null)
                progressFill.fillAmount = 0f;
            if (progressPercentText != null)
                progressPercentText.text = "0.0%";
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
                    if (progressPercentText != null)
                        progressPercentText.text = "失败";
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
                    if (progressPercentText != null)
                        progressPercentText.text = "失败";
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

                RefreshLeaderboard(resetScroll: false);

                float pct = totalTeams > 0 ? (float)completedTeams / totalTeams : 1f;
                if (progressFill != null)
                    progressFill.fillAmount = pct;
                if (progressPercentText != null)
                    progressPercentText.text = $"{pct * 100f:F1}%";
                if (statusText != null)
                    statusText.text = $"进度: {completedTeams}/{totalTeams} 队  |  已跑 {totalSimulations:N0} 场  |  已用 {stopwatch.Elapsed.TotalSeconds:F1}s";
            }

            stopwatch.Stop();
            isEnumerating = false;
            DisposeActiveSimulator();

            if (!token.IsCancellationRequested)
            {
                string seedSummary = lastUsedSeeds.Count > 3
                    ? $"{string.Join(",", lastUsedSeeds.Take(3))}..."
                    : string.Join(",", lastUsedSeeds);
                if (progressPercentText != null)
                    progressPercentText.text = "100% 完成";
                if (statusText != null)
                    statusText.text = $"完成: {currentResults.Count:N0} 队 · {totalSimulations:N0} 场 · 耗时 {stopwatch.Elapsed.TotalSeconds:F1}s · 种子 [{seedSummary}]";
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

        private int GetTotalPages()
        {
            if (currentResults.Count == 0)
                return 0;
            return (currentResults.Count + ResultsPerPage - 1) / ResultsPerPage;
        }

        private void GoToPage(int targetPage)
        {
            int totalPages = GetTotalPages();
            if (totalPages == 0)
            {
                currentPage = 0;
                return;
            }

            currentPage = Mathf.Clamp(targetPage, 0, totalPages - 1);
            RefreshLeaderboard(resetScroll: true);
        }

        private void RefreshLeaderboard(bool resetScroll)
        {
            int total = currentResults.Count;
            int totalPages = GetTotalPages();
            if (totalPages == 0)
                currentPage = 0;
            else
                currentPage = Mathf.Clamp(currentPage, 0, totalPages - 1);

            int startIdx = currentPage * ResultsPerPage;
            int pageCount = total > 0 ? Mathf.Min(ResultsPerPage, total - startIdx) : 0;

            while (resultRowPool.Count < pageCount)
                resultRowPool.Add(CreateResultRow(resultRowPool.Count));

            for (int i = 0; i < resultRowPool.Count; i++)
            {
                var row = resultRowPool[i];
                if (i >= pageCount)
                {
                    row.Root.SetActive(false);
                    continue;
                }

                row.Root.SetActive(true);
                BindResultRow(row, currentResults[startIdx + i], i);
            }

            if (resetScroll && resultScrollRect != null)
                resultScrollRect.verticalNormalizedPosition = 1f;

            if (pageSummaryText != null)
            {
                if (total == 0)
                {
                    pageSummaryText.text = "暂无结果，完成计算后可翻页浏览全部队伍或导出 CSV";
                }
                else
                {
                    int endRank = startIdx + pageCount;
                    pageSummaryText.text = $"共 {total:N0} 支队伍 · 当前显示 #{startIdx + 1}–#{endRank}（全胜高返秒优先，伤害降序）";
                }
            }

            if (pageIndicatorText != null)
                pageIndicatorText.text = totalPages > 0 ? $"{currentPage + 1}/{totalPages}" : "0/0";

            RefreshControlsState();
        }

        private ResultRowView CreateResultRow(int index)
        {
            var rowObj = new GameObject($"ResultRow_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rowObj.transform.SetParent(resultListContent, false);
            rowObj.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 58f);
            EnsureLayoutElement(rowObj, minHeight: 58f);

            var bg = rowObj.GetComponent<Image>();
            ApplyRoundedSprite(bg, nativeButtonSprite, RowEvenColor);

            var rankText = CreateText("Rank", rowObj.transform, "#1", 14, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(rankText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(2f, 2f), new Vector2(44f, -2f));
            rankText.fontStyle = FontStyle.Bold;

            // 5 unit mini portraits + O/A badges container
            var slotsHost = CreateHorizontalRow("SlotsHost", rowObj.transform, 2f);
            PlaceRect(slotsHost.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(46f, 3f), new Vector2(-312f, -3f));
            slotsHost.childAlignment = TextAnchor.MiddleCenter;

            var view = new ResultRowView
            {
                Root = rowObj,
                Background = bg,
                RankText = rankText
            };

            for (int i = 0; i < TeamSize; i++)
            {
                var slot = CreateSlotPortraitView(slotsHost.transform, showBadge: true, iconSize: 33f);
                EnsureLayoutElement(slot.Root, flexibleWidth: 1f, minHeight: 52f);
                view.Slots.Add(slot);
            }

            // Damage + return seconds
            var damageText = CreateText("Damage", rowObj.transform, "0", 14, TextAnchor.LowerRight, new Color(0.706f, 0.325f, 0.035f, 1f));
            PlaceRect(damageText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 1f), new Vector2(-308f, -2f), new Vector2(-186f, -4f));
            damageText.fontStyle = FontStyle.Bold;

            var subStatusText = CreateText("SubStatus", rowObj.transform, string.Empty, 11, TextAnchor.UpperRight, TextSecondaryColor);
            PlaceRect(subStatusText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-308f, 4f), new Vector2(-186f, 0f));

            // Strategy pill badge
            var stratPillObj = new GameObject("StrategyPill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            stratPillObj.transform.SetParent(rowObj.transform, false);
            PlaceRect(stratPillObj.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-180f, -14f), new Vector2(-112f, 14f));
            ApplyRoundedSprite(stratPillObj.GetComponent<Image>(), nativeButtonSprite, TableHeaderBgColor);

            var strategyText = CreateText("Strategy", stratPillObj.transform, "OAOAO", 13, TextAnchor.MiddleCenter, TextPrimaryColor);
            StretchFull(strategyText.rectTransform);
            strategyText.fontStyle = FontStyle.Bold;

            var detailBtn = CreateRoundedButton("DetailBtn", rowObj.transform, "32打法", PrimaryBlueColor, Color.white, 11, null);
            PlaceRect(detailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-106f, -14f), new Vector2(-54f, 14f));

            var applyBtn = CreateRoundedButton("ApplyBtn", rowObj.transform, "套用", PrimaryGreenColor, Color.white, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-50f, -14f), new Vector2(-4f, 14f));
            applyBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;

            view.DamageText = damageText;
            view.SubStatusText = subStatusText;
            view.StrategyText = strategyText;
            view.DetailButton = detailBtn;
            view.ApplyButton = applyBtn;
            return view;
        }

        private SlotPortraitView CreateSlotPortraitView(Transform parent, bool showBadge, float iconSize)
        {
            var slotObj = new GameObject("Slot", typeof(RectTransform));
            slotObj.transform.SetParent(parent, false);

            float half = iconSize * 0.5f;
            var iconBox = new GameObject("PortraitBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconBox.transform.SetParent(slotObj.transform, false);
            var iconRect = iconBox.GetComponent<RectTransform>();
            PlaceRect(iconRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-half, -(iconSize + 1f)), new Vector2(half, -1f));

            var portraitImg = iconBox.GetComponent<Image>();
            portraitImg.color = Color.white;
            portraitImg.raycastTarget = false;

            Image badgeBg = null;
            Text badgeText = null;
            if (showBadge)
            {
                var badgeObj = new GameObject("OABadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                badgeObj.transform.SetParent(iconBox.transform, false);
                PlaceRect(badgeObj.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-14f, -1f), new Vector2(2f, 15f));
                badgeBg = badgeObj.GetComponent<Image>();
                ApplyRoundedSprite(badgeBg, nativeButtonSprite, AutoBlueColor);
                badgeBg.raycastTarget = false;

                badgeText = CreateText("OA", badgeObj.transform, "A", 10, TextAnchor.MiddleCenter, Color.white);
                StretchFull(badgeText.rectTransform);
                badgeText.fontStyle = FontStyle.Bold;
                badgeText.raycastTarget = false;
            }

            var nameText = CreateText("UnitName", slotObj.transform, string.Empty, 11, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(nameText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-1f, 16f));
            nameText.resizeTextForBestFit = true;
            nameText.resizeTextMinSize = 8;
            nameText.resizeTextMaxSize = 11;
            nameText.raycastTarget = false;

            return new SlotPortraitView
            {
                Root = slotObj,
                Portrait = portraitImg,
                ModeBadgeBg = badgeBg,
                ModeBadgeText = badgeText,
                NameText = nameText
            };
        }

        private void BindResultRow(ResultRowView row, SimpleTeamBestResult item, int rowIndex)
        {
            row.Background.color = item.Rank == 1
                ? Rank1RowColor
                : (rowIndex % 2 == 0 ? RowEvenColor : RowOddColor);

            row.RankText.text = $"#{item.Rank}";
            row.RankText.color = item.Rank == 1
                ? new Color(0.80f, 0.45f, 0.02f, 1f)
                : (item.Rank <= 3 ? PrimaryBlueColor : TextPrimaryColor);

            var unitIds = item.UnitIds;
            var unitNames = item.UnitNames;
            string strategy = item.BestStrategy ?? string.Empty;

            for (int i = 0; i < row.Slots.Count; i++)
            {
                var slot = row.Slots[i];
                bool hasUnit = unitIds != null && i < unitIds.Count;
                slot.Root.SetActive(hasUnit);
                if (!hasUnit)
                    continue;

                var sprite = GetOrLoadUnitIcon(unitIds[i]);
                if (sprite != null)
                {
                    slot.Portrait.sprite = sprite;
                    slot.Portrait.color = Color.white;
                }
                else
                {
                    slot.Portrait.sprite = null;
                    slot.Portrait.color = TableHeaderBgColor;
                }

                slot.NameText.text = unitNames != null && i < unitNames.Count ? unitNames[i] : unitIds[i].ToString();

                char modeChar = i < strategy.Length ? strategy[i] : 'A';
                bool isSet = modeChar == 'O';
                if (slot.ModeBadgeBg != null)
                    slot.ModeBadgeBg.color = isSet ? SetOrangeColor : AutoBlueColor;
                if (slot.ModeBadgeText != null)
                    slot.ModeBadgeText.text = isSet ? "O" : "A";
            }

            bool isWin = item.BestResult == Elements.eBattleResult.WIN && item.BestBackTimeSeconds > 0;
            row.DamageText.text = $"{item.BestDamage:N0}";
            row.DamageText.color = isWin
                ? new Color(0.02f, 0.46f, 0.74f, 1f)
                : new Color(0.68f, 0.34f, 0.03f, 1f);

            row.SubStatusText.text = isWin
                ? $"击杀 · 返{item.BestBackTimeSeconds}s"
                : (item.BestResult == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
            row.SubStatusText.color = isWin
                ? new Color(0.02f, 0.50f, 0.80f, 1f)
                : (item.BestResult == Elements.eBattleResult.LOSE ? DangerRedColor : TextSecondaryColor);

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
            detailTitleText.text = $"32 打法明细：{teamNames}";
            detailStatusText.text = "正在加载全部 32 种 O/A 打法明细（左->右对应 5号位->1号位，O=SET / A=AUTO）...";

            for (int i = 0; i < detailTeamSlots.Count; i++)
            {
                var slot = detailTeamSlots[i];
                bool hasUnit = item.UnitIds != null && i < item.UnitIds.Count;
                slot.Root.SetActive(hasUnit);
                if (!hasUnit)
                    continue;

                var sprite = GetOrLoadUnitIcon(item.UnitIds[i]);
                if (sprite != null)
                {
                    slot.Portrait.sprite = sprite;
                    slot.Portrait.color = Color.white;
                }
                else
                {
                    slot.Portrait.sprite = null;
                    slot.Portrait.color = TableHeaderBgColor;
                }

                string uName = item.UnitNames != null && i < item.UnitNames.Count ? item.UnitNames[i] : item.UnitIds[i].ToString();
                slot.NameText.text = $"{item.UnitIds.Count - i}号 {uName}";
            }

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
            detailStatusText.text = $"共 {outcomes.Count} 种打法（5号位->1号位，O=SET 橙 / A=AUTO 蓝；采样 {lastSampleCount} 次）";

            while (detailRows.Count < outcomes.Count)
                detailRows.Add(CreateDetailRow(detailRows.Count));

            for (int i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                var row = detailRows[i];
                row.Root.SetActive(true);
                row.Background.color = i == 0
                    ? Rank1RowColor
                    : (i % 2 == 0 ? RowEvenColor : RowOddColor);
                row.RankText.text = $"#{i + 1}";
                row.RankText.color = i == 0 ? new Color(0.80f, 0.45f, 0.02f, 1f) : TextPrimaryColor;
                row.StrategyText.text = FormatColoredStrategyCode(outcome.Strategy);
                row.DamageText.text = $"{outcome.Damage:N0}";
                row.StatusText.text = outcome.Result == Elements.eBattleResult.WIN
                    ? $"击杀 (返{outcome.BackTimeSeconds}s)"
                    : (outcome.Result == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
                row.StatusText.color = outcome.Result == Elements.eBattleResult.WIN
                    ? new Color(0.02f, 0.46f, 0.74f, 1f)
                    : (outcome.Result == Elements.eBattleResult.LOSE ? DangerRedColor : TextSecondaryColor);

                var capturedToggles = outcome.SetToggles;
                string capturedCode = outcome.Strategy;
                row.ApplyButton.onClick.RemoveAllListeners();
                row.ApplyButton.onClick.AddListener(() =>
                {
                    detailOverlay.SetActive(false);
                    ApplyTeamResult(frontToBackIds, capturedToggles, capturedCode);
                });
            }

            if (detailScrollRect != null)
                detailScrollRect.verticalNormalizedPosition = 1f;
        }

        private DetailRowView CreateDetailRow(int index)
        {
            var rowObj = new GameObject($"DetailRow_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rowObj.transform.SetParent(detailListContent, false);
            EnsureLayoutElement(rowObj, minHeight: 32f);

            var bg = rowObj.GetComponent<Image>();
            ApplyRoundedSprite(bg, nativeButtonSprite, RowEvenColor);

            var rank = CreateText("Rank", rowObj.transform, "#1", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(rank.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(8f, 0f), new Vector2(56f, 0f));
            rank.fontStyle = FontStyle.Bold;

            var stratPillObj = new GameObject("StrategyPill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            stratPillObj.transform.SetParent(rowObj.transform, false);
            PlaceRect(stratPillObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(68f, -12f), new Vector2(180f, 12f));
            ApplyRoundedSprite(stratPillObj.GetComponent<Image>(), nativeButtonSprite, TableHeaderBgColor);

            var strategy = CreateText("Strategy", stratPillObj.transform, "OAOAO", 14, TextAnchor.MiddleCenter, TextPrimaryColor);
            StretchFull(strategy.rectTransform);
            strategy.fontStyle = FontStyle.Bold;

            var dmg = CreateText("Damage", rowObj.transform, "0", 14, TextAnchor.MiddleRight, new Color(0.68f, 0.34f, 0.03f, 1f));
            PlaceRect(dmg.rectTransform, new Vector2(0f, 0f), new Vector2(0.62f, 1f), new Vector2(190f, 0f), new Vector2(-12f, 0f));
            dmg.fontStyle = FontStyle.Bold;

            var status = CreateText("Status", rowObj.transform, "打满时限", 12, TextAnchor.MiddleCenter, TextSecondaryColor);
            PlaceRect(status.rectTransform, new Vector2(0.62f, 0f), new Vector2(1f, 1f), new Vector2(6f, 0f), new Vector2(-78f, 0f));

            var applyBtn = CreateRoundedButton("Apply", rowObj.transform, "套用", PrimaryGreenColor, Color.white, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-68f, -12f), new Vector2(-8f, 12f));
            applyBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;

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

        private void DisposeActiveSimulator()
        {
            if (activeSimulator != null)
            {
                try { activeSimulator.Dispose(); } catch { }
                activeSimulator = null;
            }
        }

        private void DisposeDetailSimulator()
        {
            if (detailSimulator != null)
            {
                try { detailSimulator.Dispose(); } catch { }
                detailSimulator = null;
            }
        }

        private void RefreshControlsState()
        {
            if (startCancelImage != null)
                startCancelImage.color = isEnumerating ? DangerRedColor : PrimaryGreenColor;
            if (startCancelLabel != null)
                startCancelLabel.text = isEnumerating ? "取消计算" : "开始穷举";
            if (exportCsvButton != null)
                exportCsvButton.interactable = !isEnumerating && currentResults.Count > 0;
            if (fixedSeedToggle != null)
                fixedSeedToggle.interactable = !isEnumerating;
            if (seedInput != null)
                seedInput.interactable = !isEnumerating && useFixedSeed;
            if (sampleCountInput != null)
                sampleCountInput.interactable = !isEnumerating;
            if (growthModeButton != null)
                growthModeButton.interactable = !isEnumerating;
            if (enhanceModeButton != null)
                enhanceModeButton.interactable = !isEnumerating;

            int totalPages = GetTotalPages();
            bool hasPrev = totalPages > 0 && currentPage > 0;
            bool hasNext = totalPages > 0 && currentPage < totalPages - 1;
            if (firstPageButton != null)
                firstPageButton.interactable = hasPrev;
            if (prevPageButton != null)
                prevPageButton.interactable = hasPrev;
            if (nextPageButton != null)
                nextPageButton.interactable = hasNext;
            if (lastPageButton != null)
                lastPageButton.interactable = hasNext;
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
                    sb.Append("<color=#D9620B>O</color>");
                else if (ch == 'A')
                    sb.Append("<color=#1E6BC4>A</color>");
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

        private static void ApplyRoundedSprite(Image image, Sprite sprite, Color color)
        {
            if (image == null)
                return;
            image.color = color;
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Sliced;
            }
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

        private static GameObject CreatePanelBox(string name, Transform parent, float width, float height, Color color, Sprite roundedSprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
            ApplyRoundedSprite(go.GetComponent<Image>(), roundedSprite, color);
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

        private Button CreateRoundedButton(string name, Transform parent, string label, Color bgColor, Color textColor, int fontSize, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            ApplyRoundedSprite(image, nativeButtonSprite, bgColor);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.95f, 0.96f, 0.98f, 1f);
            colors.pressedColor = new Color(0.84f, 0.86f, 0.90f, 1f);
            colors.disabledColor = new Color(0.85f, 0.87f, 0.90f, 0.55f);
            button.colors = colors;
            if (onClick != null)
                button.onClick.AddListener(onClick);

            var text = CreateText("Label", go.transform, label, fontSize, TextAnchor.MiddleCenter, textColor);
            StretchFull(text.rectTransform);
            text.raycastTarget = false;
            return button;
        }

        private Button CreateIconLabelButton(string name, Transform parent, string label, Sprite icon, Color bgColor, Color textColor, int fontSize, out Text textComp, UnityEngine.Events.UnityAction onClick)
        {
            var button = CreateRoundedButton(name, parent, string.Empty, bgColor, textColor, fontSize, onClick);
            var oldText = button.GetComponentInChildren<Text>(true);
            if (oldText != null)
                Destroy(oldText.gameObject);

            if (icon != null)
            {
                var contentRow = CreateHorizontalRow("Content", button.transform, 3f);
                PlaceRect(contentRow.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
                contentRow.childAlignment = TextAnchor.MiddleCenter;
                contentRow.childControlWidth = false;
                contentRow.childControlHeight = false;
                contentRow.childForceExpandHeight = false;

                var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                iconObj.transform.SetParent(contentRow.transform, false);
                iconObj.GetComponent<RectTransform>().sizeDelta = new Vector2(16f, 16f);
                var iconImg = iconObj.GetComponent<Image>();
                iconImg.sprite = icon;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;

                textComp = CreateText("Label", contentRow.transform, label, fontSize, TextAnchor.MiddleLeft, textColor);
                textComp.rectTransform.sizeDelta = new Vector2(20f, 20f);
                textComp.horizontalOverflow = HorizontalWrapMode.Overflow;
                textComp.verticalOverflow = VerticalWrapMode.Overflow;
                textComp.raycastTarget = false;
            }
            else
            {
                textComp = CreateText("Label", button.transform, label, fontSize, TextAnchor.MiddleCenter, textColor);
                StretchFull(textComp.rectTransform);
                textComp.raycastTarget = false;
            }

            return button;
        }

        private InputField CreateNativeInputField(string name, Transform parent, string placeholderText, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var bg = go.GetComponent<Image>();
            ApplyRoundedSprite(bg, nativeInputSprite ?? nativeButtonSprite, Color.white);
            if (nativeInputSprite == null)
                AddOutline(go, CardBorderColor, 1f);

            var placeholder = CreateText("Placeholder", go.transform, placeholderText, fontSize, TextAnchor.MiddleLeft, TextMutedColor);
            PlaceRect(placeholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            placeholder.supportRichText = false;

            var textComp = CreateText("Text", go.transform, string.Empty, fontSize, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(textComp.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            textComp.supportRichText = false;

            var input = go.GetComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = textComp;
            input.placeholder = placeholder;
            return input;
        }

        private Toggle CreateNativeCheckbox(string name, Transform parent, string label, bool initialValue, UnityEngine.Events.UnityAction<bool> onValueChanged)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Toggle));
            go.transform.SetParent(parent, false);

            var bgObj = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bgObj.transform.SetParent(go.transform, false);
            PlaceRect(bgObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, -9f), new Vector2(20f, 9f));
            var bgImg = bgObj.GetComponent<Image>();
            ApplyRoundedSprite(bgImg, nativeCheckboxBgSprite ?? nativeButtonSprite, Color.white);
            if (nativeCheckboxBgSprite == null)
                AddOutline(bgObj, CardBorderColor, 1f);

            var checkObj = new GameObject("Checkmark", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            checkObj.transform.SetParent(bgObj.transform, false);
            PlaceRect(checkObj.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            var checkImg = checkObj.GetComponent<Image>();
            if (nativeCheckmarkSprite != null)
            {
                checkImg.sprite = nativeCheckmarkSprite;
                checkImg.color = PrimaryBlueColor;
            }
            else
            {
                ApplyRoundedSprite(checkImg, nativeButtonSprite, PrimaryBlueColor);
            }

            var lbl = CreateText("Label", go.transform, label, 12, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(24f, 0f), Vector2.zero);

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = bgImg;
            toggle.graphic = checkImg;
            toggle.isOn = initialValue;
            if (onValueChanged != null)
                toggle.onValueChanged.AddListener(onValueChanged);
            return toggle;
        }

        private ScrollRect CreateScrollView(string name, Transform parent, Color bgColor, out RectTransform contentRect)
        {
            var scrollGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(parent, false);
            var scrollBg = scrollGo.GetComponent<Image>();
            ApplyRoundedSprite(scrollBg, nativePanelSprite, bgColor);

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = viewportGo.GetComponent<RectTransform>();
            PlaceRect(viewportRect, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-12f, 0f));
            viewportGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.005f);

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            contentRect = contentGo.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0f, 1f);
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;
            contentRect.localScale = Vector3.one;

            // Vertical Scrollbar
            var sbGo = new GameObject("Scrollbar Vertical", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
            sbGo.transform.SetParent(scrollGo.transform, false);
            var sbRect = sbGo.GetComponent<RectTransform>();
            PlaceRect(sbRect, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-11f, 2f), new Vector2(-1f, -2f));
            ApplyRoundedSprite(sbGo.GetComponent<Image>(), nativeScrollTrackSprite ?? nativeButtonSprite, new Color(0.87f, 0.90f, 0.95f, 1f));

            var slidingArea = new GameObject("Sliding Area", typeof(RectTransform));
            slidingArea.transform.SetParent(sbGo.transform, false);
            PlaceRect(slidingArea.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1f, 2f), new Vector2(-1f, -2f));

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            handleGo.transform.SetParent(slidingArea.transform, false);
            var handleRect = handleGo.GetComponent<RectTransform>();
            StretchFull(handleRect);
            var handleImg = handleGo.GetComponent<Image>();
            ApplyRoundedSprite(handleImg, nativeScrollHandleSprite ?? nativeButtonSprite, new Color(0.58f, 0.66f, 0.78f, 1f));

            var scrollbar = sbGo.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.targetGraphic = handleImg;
            scrollbar.handleRect = handleRect;

            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 38f;
            return scroll;
        }

        #endregion
    }
}
#endif
