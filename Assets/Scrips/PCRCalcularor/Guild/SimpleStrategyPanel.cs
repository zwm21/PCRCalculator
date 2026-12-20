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
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCRCaculator.Guild
{
    /// <summary>
    /// Brute-force UI panel for GuildScene that enumerates 5-unit team combinations and simple
    /// SET ('O') / AUTO ('A') / UB-disabled ('X', global AUTO off) strategies via PCRCalculatorServer.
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

        private enum StrategyRunMode
        {
            Funnel = 0,
            Standard32 = 1,
            Full63 = 2
        }

        private sealed class EnumerationProgressState
        {
            public System.Diagnostics.Stopwatch Stopwatch;
            public int TotalTeams;
            public int CompletedTeams;
            public long TotalTargetSimulations;
            public long CompletedSimulations;
            public double EmaSimsPerSec;
            public double LastChunkMarkSeconds;
            public double LastUiTickSeconds = -0.3d;
            public string StageLabel;
            public bool Failed;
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
            public RectTransform BackgroundRect;
            public Image TalentIcon;
            public GameObject SelectedBadge;
            public GameObject LockedBadge;
        }

        private sealed class UnitCardPointerHandler : MonoBehaviour, IPointerClickHandler
        {
            public Action OnRightClick;

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData != null && eventData.button == PointerEventData.InputButton.Right)
                    OnRightClick?.Invoke();
            }
        }

        private sealed class SlotPortraitView
        {
            public GameObject Root;
            public Image Portrait;
            public Image ModeBadgeBg;
            public Text ModeBadgeText;
            public Text NameText;
        }

        private sealed class StrategyChipView
        {
            public Image Background;
            public Image Border;
            public Text Label;
        }

        private sealed class ResultRowView
        {
            public GameObject Root;
            public Image Background;
            public Image Border;
            public Image RankBadgeBg;
            public Image RankBadgeBorder;
            public Text RankText;
            public readonly List<SlotPortraitView> Slots = new List<SlotPortraitView>(TeamSize);
            public Text DamageText;
            public Text SubStatusText;
            public readonly List<StrategyChipView> StrategyChips = new List<StrategyChipView>(TeamSize);
            public Button DetailButton;
            public Text DetailButtonLabel;
            public Button ApplyButton;
        }

        private sealed class DetailRowView
        {
            public GameObject Root;
            public Image Background;
            public Image Border;
            public Image RankBadgeBg;
            public Image RankBadgeBorder;
            public Text RankText;
            public readonly List<StrategyChipView> StrategyChips = new List<StrategyChipView>(TeamSize);
            public Text DamageText;
            public Text StatusText;
            public Button ApplyButton;
        }

        private sealed class CachedPanelState
        {
            public List<SimpleTeamBestResult> Results = new List<SimpleTeamBestResult>();
            public HashSet<string> Full63EvaluatedTeamKeys = new HashSet<string>();
            public Dictionary<int, UnitData> EvaluatedUnits = new Dictionary<int, UnitData>();
            public StrategyRunMode SelectedRunMode;
            public StrategyRunMode RunMode;
            public int SampleCount = 1;
            public List<int> UsedSeeds = new List<int>();
            public GuildRandomData RandomSettings;
            public TeamEnhanceConfiguration TeamEnhance;
            public List<int> GuildEnemyList;
            public int BattleTime = 90;
            public int WaveGroupId;
            public bool IsTalentQuest;
            public GuildPlayerGroupData LabyrinthSnapshot;
            public int CurrentPage;
            public string StatusText;
            public float ProgressValue;
            public string ProgressLabel;
            public Color ProgressColor = ProgressDoneColor;
        }

        private const int TeamSize = SimpleStrategyHelper.DefaultTeamSize;
        private const int ChunkTeamCount = 4;
        private const int FunnelTopTeamCount = 30;
        private const int ConfirmTeamThreshold = 500;
        private const int ResultsPerPage = 50;

        // Clean PCRGuildCalculator light theme palette
        private static readonly Color ModalBackdropColor = new Color(0.05f, 0.08f, 0.14f, 0.56f);
        private static readonly Color WindowBgColor = new Color(0.941f, 0.953f, 0.976f, 1f);
        private static readonly Color HeaderBgColor = new Color(0.184f, 0.369f, 0.635f, 1f);
        private static readonly Color HeaderBottomLineColor = new Color(0.125f, 0.275f, 0.494f, 1f);
        private static readonly Color HeaderBadgeBgColor = new Color(0.133f, 0.294f, 0.525f, 1f);
        private static readonly Color HeaderBadgeBorderColor = new Color(0.322f, 0.522f, 0.800f, 0.85f);
        private static readonly Color CardBgColor = Color.white;
        private static readonly Color CardBorderColor = new Color(0.839f, 0.871f, 0.922f, 1f);
        private static readonly Color ControlBorderColor = new Color(0.796f, 0.839f, 0.902f, 1f);
        private static readonly Color SubtleSurfaceColor = new Color(0.957f, 0.969f, 0.988f, 1f);
        private static readonly Color TableHeaderBgColor = new Color(0.914f, 0.941f, 0.980f, 1f);
        private static readonly Color ScrollViewportBgColor = new Color(0.925f, 0.945f, 0.976f, 1f);

        private static readonly Color TextPrimaryColor = new Color(0.157f, 0.192f, 0.247f, 1f);
        private static readonly Color TextSecondaryColor = new Color(0.380f, 0.435f, 0.522f, 1f);
        private static readonly Color TextMutedColor = new Color(0.545f, 0.600f, 0.682f, 1f);

        private static readonly Color SelectedCardColor = new Color(1f, 0.969f, 0.882f, 1f);
        private static readonly Color SelectedBorderColor = new Color(0.914f, 0.569f, 0.086f, 1f);
        private static readonly Color LockedCardColor = new Color(0.953f, 0.929f, 1f, 1f);
        private static readonly Color LockedBorderColor = new Color(0.471f, 0.275f, 0.855f, 1f);
        private static readonly Color LockedSoftBgColor = new Color(0.937f, 0.906f, 0.996f, 1f);
        private static readonly Color LockedSoftBorderColor = new Color(0.796f, 0.714f, 0.965f, 1f);
        private static readonly Color LockedTextColor = new Color(0.388f, 0.192f, 0.745f, 1f);
        private static readonly Color Rank1RowColor = new Color(1f, 0.976f, 0.902f, 1f);
        private static readonly Color Rank1BorderColor = new Color(0.937f, 0.812f, 0.486f, 1f);
        private static readonly Color RowEvenColor = Color.white;
        private static readonly Color RowOddColor = new Color(0.973f, 0.980f, 0.996f, 1f);
        private static readonly Color RowBorderColor = new Color(0.878f, 0.906f, 0.949f, 1f);

        private static readonly Color FormulaOkBgColor = new Color(0.918f, 0.973f, 0.937f, 1f);
        private static readonly Color FormulaOkBorderColor = new Color(0.725f, 0.894f, 0.784f, 1f);
        private static readonly Color FormulaOkTextColor = new Color(0.118f, 0.478f, 0.275f, 1f);
        private static readonly Color FormulaWarnBgColor = new Color(0.992f, 0.933f, 0.937f, 1f);
        private static readonly Color FormulaWarnBorderColor = new Color(0.945f, 0.745f, 0.757f, 1f);

        private static readonly Color PrimaryGreenColor = new Color(0.176f, 0.616f, 0.361f, 1f);
        private static readonly Color PrimaryBlueColor = new Color(0.212f, 0.467f, 0.784f, 1f);
        private static readonly Color SecondaryButtonColor = new Color(0.933f, 0.949f, 0.976f, 1f);
        private static readonly Color DangerRedColor = new Color(0.847f, 0.282f, 0.314f, 1f);
        private static readonly Color SetOrangeColor = new Color(0.918f, 0.459f, 0.110f, 1f);
        private static readonly Color SetChipBgColor = new Color(1f, 0.929f, 0.859f, 1f);
        private static readonly Color SetChipBorderColor = new Color(0.949f, 0.686f, 0.451f, 1f);
        private static readonly Color SetChipTextColor = new Color(0.816f, 0.349f, 0.031f, 1f);
        private static readonly Color AutoBlueColor = new Color(0.165f, 0.494f, 0.863f, 1f);
        private static readonly Color AutoChipBgColor = new Color(0.898f, 0.949f, 1f, 1f);
        private static readonly Color AutoChipBorderColor = new Color(0.592f, 0.769f, 0.957f, 1f);
        private static readonly Color AutoChipTextColor = new Color(0.106f, 0.396f, 0.769f, 1f);
        private static readonly Color DisabledXColor = new Color(0.353f, 0.396f, 0.467f, 1f);
        private static readonly Color XChipBgColor = new Color(0.925f, 0.937f, 0.957f, 1f);
        private static readonly Color XChipBorderColor = new Color(0.710f, 0.749f, 0.812f, 1f);
        private static readonly Color XChipTextColor = new Color(0.282f, 0.325f, 0.396f, 1f);

        private static readonly Color ProgressTrackColor = new Color(0.902f, 0.929f, 0.969f, 1f);
        private static readonly Color ProgressRunningColor = new Color(0.345f, 0.808f, 0.514f, 1f);
        private static readonly Color ProgressDoneColor = new Color(0.243f, 0.733f, 0.435f, 1f);
        private static readonly Color ProgressCanceledColor = new Color(0.914f, 0.612f, 0.243f, 1f);
        private static readonly Color ProgressFailedColor = new Color(0.867f, 0.365f, 0.388f, 1f);

        private static readonly Color[] TalentFilterColors =
        {
            new Color(0.212f, 0.467f, 0.784f, 1f), // 全部
            new Color(0.867f, 0.318f, 0.286f, 1f), // 火
            new Color(0.188f, 0.549f, 0.890f, 1f), // 水
            new Color(0.208f, 0.635f, 0.376f, 1f), // 风
            new Color(0.878f, 0.588f, 0.114f, 1f), // 光
            new Color(0.518f, 0.345f, 0.863f, 1f), // 暗
        };

        private static SimpleStrategyPanel instance;
        private static CachedPanelState cachedState;

        private GuildManager guildManager;
        private Text fontTemplate;
        private Sprite cardFillSprite;
        private Sprite cardBorderSprite;
        private Sprite pillFillSprite;
        private Sprite pillBorderSprite;
        private Sprite circleFillSprite;
        private readonly List<UnityEngine.Object> generatedAssets = new List<UnityEngine.Object>();

        private bool uiBuilt;
        private bool catalogInitialized;
        private bool hasInitializedDefaultPool;

        private GameObject panelRoot;
        private Text bossInfoText;
        private InputField searchInput;
        private readonly List<Button> talentFilterButtons = new List<Button>();
        private readonly List<Image> talentFilterBorders = new List<Image>();
        private readonly List<Text> talentFilterLabels = new List<Text>();
        private readonly List<Button> positionFilterButtons = new List<Button>();
        private readonly List<Image> positionFilterBorders = new List<Image>();
        private readonly List<Text> positionFilterLabels = new List<Text>();
        private Button selectedOnlyButton;
        private Image selectedOnlyBorder;
        private Text selectedOnlyLabel;
        private Button lockModeButton;
        private Image lockModeBorder;
        private Text lockModeLabel;
        private Image lockedCountBadgeBg;
        private Image lockedCountBadgeBorder;
        private Text lockedCountBadgeText;
        private Text selectedCountBadgeText;
        private Image poolCountBg;
        private Image poolCountBorder;
        private Text poolCountText;
        private ScrollRect unitGridScrollRect;
        private RectTransform unitGridContent;

        private Button growthModeButton;
        private Text growthModeLabel;
        private Button enhanceModeButton;
        private Text enhanceModeLabel;
        private Button strategyModeButton;
        private Text strategyModeLabel;
        private Toggle fixedSeedToggle;
        private Image fixedSeedBoxBg;
        private Image fixedSeedBoxBorder;
        private InputField seedInput;
        private InputField sampleCountInput;
        private Text enhanceSummaryText;

        private Button startCancelButton;
        private Image startCancelImage;
        private Text startCancelLabel;
        private Button exportCsvButton;
        private RectTransform progressFillRect;
        private Image progressFillImage;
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
        private readonly HashSet<int> lockedUnitIds = new HashSet<int>();
        private readonly Dictionary<int, List<string>> aliasByUnitId = new Dictionary<int, List<string>>();
        private readonly Dictionary<int, List<string>> pinyinByUnitId = new Dictionary<int, List<string>>();

        private readonly List<ResultRowView> resultRowPool = new List<ResultRowView>();
        private readonly List<SimpleTeamBestResult> currentResults = new List<SimpleTeamBestResult>();
        private readonly HashSet<string> full63EvaluatedTeamKeys = new HashSet<string>();
        private readonly Dictionary<int, UnitData> lastEvaluatedUnits = new Dictionary<int, UnitData>();

        private int activeTalentFilter;
        private int activePositionFilter;
        private bool showSelectedOnly;
        private bool isLockMode;
        private bool useMaxGrowth = true;
        private EnhanceMode enhanceMode = EnhanceMode.AutoGlobalFirst;
        private StrategyRunMode strategyRunMode = StrategyRunMode.Funnel;
        private StrategyRunMode lastRunMode = StrategyRunMode.Funnel;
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

        private long lastProgressTotalSimulations;
        private long lastProgressCompletedSimulations;
        private double lastProgressElapsedSeconds;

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
        /// Opens (or builds and opens) the brute-force enumeration panel for the given GuildManager.
        /// </summary>
        public static void Open(GuildManager manager)
        {
            if (manager == null)
                return;

            bool createdPanel = false;
            if (instance == null)
            {
                Transform hostParent = BaseBackManager.Instance != null && BaseBackManager.Instance.latestUIback != null
                    ? BaseBackManager.Instance.latestUIback.transform
                    : manager.transform.root;

                var host = new GameObject("SimpleStrategyPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(SimpleStrategyPanel));
                host.transform.SetParent(hostParent, false);
                var hostRect = host.GetComponent<RectTransform>();
                // Slight bleed absorbs GuildScene's 1px offset on latestUIback without leaving outer edges.
                PlaceRect(hostRect, Vector2.zero, Vector2.one, new Vector2(-4f, -4f), new Vector2(4f, 4f));

                var backdropImage = host.GetComponent<Image>();
                backdropImage.color = WindowBgColor;
                backdropImage.raycastTarget = true;

                instance = host.GetComponent<SimpleStrategyPanel>();
                instance.panelRoot = host;
                instance.guildManager = manager;
                instance.CacheNativeSceneTemplates(manager);
                instance.EnsureProceduralSprites();
                instance.BuildUI();
                createdPanel = true;
            }

            instance.guildManager = manager;
            instance.fontTemplate = manager.BossText != null ? manager.BossText : manager.version;
            instance.gameObject.SetActive(true);
            instance.transform.SetAsLastSibling();
            instance.RefreshOnOpen();
            if (createdPanel)
                instance.RestoreCachedState();
        }

        private void OnDestroy()
        {
            bool wasEnumerating = isEnumerating;
            CancelEnumeration();
            CancelDetailQuery();
            cachedState = currentResults.Count > 0 ? CaptureState() : null;
            if (wasEnumerating && cachedState != null)
            {
                cachedState.StatusText = $"场景切换，穷举已取消；保留 {currentResults.Count:N0} 支队伍结果。";
                cachedState.ProgressLabel = $"已取消 ({cachedState.ProgressValue * 100f:F1}%)";
                cachedState.ProgressColor = ProgressCanceledColor;
            }
            for (int i = 0; i < generatedAssets.Count; i++)
            {
                if (generatedAssets[i] != null)
                    Destroy(generatedAssets[i]);
            }
            generatedAssets.Clear();
            if (instance == this)
                instance = null;
        }

        private CachedPanelState CaptureState()
        {
            return new CachedPanelState
            {
                Results = new List<SimpleTeamBestResult>(currentResults),
                Full63EvaluatedTeamKeys = new HashSet<string>(full63EvaluatedTeamKeys),
                EvaluatedUnits = new Dictionary<int, UnitData>(lastEvaluatedUnits),
                SelectedRunMode = strategyRunMode,
                RunMode = lastRunMode,
                SampleCount = lastSampleCount,
                UsedSeeds = lastUsedSeeds != null ? new List<int>(lastUsedSeeds) : new List<int>(),
                RandomSettings = lastRandomSettings,
                TeamEnhance = lastTeamEnhance,
                GuildEnemyList = lastGuildEnemyList != null ? new List<int>(lastGuildEnemyList) : null,
                BattleTime = lastBattleTime,
                WaveGroupId = lastWaveGroupId,
                IsTalentQuest = lastIsTalentQuest,
                LabyrinthSnapshot = lastLabyrinthSnapshot,
                CurrentPage = currentPage,
                StatusText = statusText != null ? statusText.text : null,
                ProgressValue = progressFillRect != null ? progressFillRect.anchorMax.x : 0f,
                ProgressLabel = progressPercentText != null ? progressPercentText.text : null,
                ProgressColor = progressFillImage != null ? progressFillImage.color : ProgressDoneColor
            };
        }

        private void RestoreCachedState()
        {
            var state = cachedState;
            if (state == null)
                return;

            currentResults.AddRange(state.Results);
            full63EvaluatedTeamKeys.UnionWith(state.Full63EvaluatedTeamKeys);
            foreach (var kv in state.EvaluatedUnits)
                lastEvaluatedUnits[kv.Key] = kv.Value;
            strategyRunMode = state.SelectedRunMode;
            lastRunMode = state.RunMode;
            lastSampleCount = state.SampleCount;
            lastUsedSeeds = state.UsedSeeds != null ? new List<int>(state.UsedSeeds) : new List<int>();
            lastRandomSettings = state.RandomSettings;
            lastTeamEnhance = state.TeamEnhance;
            lastGuildEnemyList = state.GuildEnemyList != null ? new List<int>(state.GuildEnemyList) : null;
            lastBattleTime = state.BattleTime;
            lastWaveGroupId = state.WaveGroupId;
            lastIsTalentQuest = state.IsTalentQuest;
            lastLabyrinthSnapshot = state.LabyrinthSnapshot;
            currentPage = state.CurrentPage;
            if (sampleCountInput != null)
                sampleCountInput.text = lastSampleCount.ToString();
            if (statusText != null && state.StatusText != null)
                statusText.text = state.StatusText;
            if (state.ProgressLabel != null || state.ProgressValue > 0.001f)
                SetProgressBar(state.ProgressValue, state.ProgressLabel ?? string.Empty, state.ProgressColor);
            RefreshLeaderboard(resetScroll: false);
        }

        private void CacheNativeSceneTemplates(GuildManager manager)
        {
            fontTemplate = manager.BossText != null ? manager.BossText : manager.version;
        }

        private void BuildUI()
        {
            if (uiBuilt)
                return;

            var window = new GameObject("Window", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            window.transform.SetParent(transform, false);
            var windowRect = window.GetComponent<RectTransform>();
            PlaceRect(windowRect, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
            window.GetComponent<Image>().color = WindowBgColor;

            BuildHeader(windowRect);
            var body = CreateRegion("Body", windowRect, Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -56f));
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

            var bottomLine = CreateRegion("BottomAccent", header, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
            var bottomLineImg = bottomLine.gameObject.AddComponent<Image>();
            bottomLineImg.color = HeaderBottomLineColor;
            bottomLineImg.raycastTarget = false;

            var leftGroup = CreateHorizontalRow("HeaderLeft", header, 14f);
            PlaceRect(leftGroup.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(16f, 2f), new Vector2(-366f, 0f));
            leftGroup.childAlignment = TextAnchor.MiddleLeft;
            leftGroup.childControlWidth = true;
            leftGroup.childControlHeight = true;
            leftGroup.childForceExpandWidth = false;
            leftGroup.childForceExpandHeight = false;

            var title = CreateText("Title", leftGroup.transform, "简易打法伤害穷举", 18, TextAnchor.MiddleLeft, Color.white);
            title.fontStyle = FontStyle.Bold;
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.verticalOverflow = VerticalWrapMode.Overflow;
            EnsureLayoutElement(title.gameObject, minHeight: 28f, preferredHeight: 28f);

            var bossBadgeObj = new GameObject("BossBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bossBadgeObj.transform.SetParent(leftGroup.transform, false);
            ApplyRoundedSprite(bossBadgeObj.GetComponent<Image>(), pillFillSprite, HeaderBadgeBgColor);
            AddBorderOverlay(bossBadgeObj.transform, pillBorderSprite, HeaderBadgeBorderColor);
            var bossLayout = bossBadgeObj.AddComponent<HorizontalLayoutGroup>();
            bossLayout.padding = new RectOffset(12, 12, 0, 0);
            bossLayout.childAlignment = TextAnchor.MiddleCenter;
            bossLayout.childControlWidth = true;
            bossLayout.childControlHeight = true;
            bossLayout.childForceExpandWidth = false;
            bossLayout.childForceExpandHeight = true;
            EnsureLayoutElement(bossBadgeObj, minHeight: 28f, preferredHeight: 28f);

            bossInfoText = CreateText("BossInfo", bossBadgeObj.transform, "当前目标: 未选择", 13, TextAnchor.MiddleLeft, new Color(1f, 0.965f, 0.85f, 1f));
            bossInfoText.fontStyle = FontStyle.Bold;
            bossInfoText.horizontalOverflow = HorizontalWrapMode.Wrap;
            bossInfoText.verticalOverflow = VerticalWrapMode.Truncate;

            var rightGroup = CreateHorizontalRow("HeaderRight", header, 10f);
            PlaceRect(rightGroup.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-356f, 2f), new Vector2(-12f, 0f));
            rightGroup.childAlignment = TextAnchor.MiddleRight;
            rightGroup.childControlWidth = true;
            rightGroup.childControlHeight = true;
            rightGroup.childForceExpandWidth = false;
            rightGroup.childForceExpandHeight = false;

            var tagObj = new GameObject("ModeTag", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            tagObj.transform.SetParent(rightGroup.transform, false);
            ApplyRoundedSprite(tagObj.GetComponent<Image>(), pillFillSprite, HeaderBadgeBgColor);
            AddBorderOverlay(tagObj.transform, pillBorderSprite, HeaderBadgeBorderColor);
            var tagLayout = tagObj.AddComponent<HorizontalLayoutGroup>();
            tagLayout.padding = new RectOffset(8, 8, 0, 0);
            tagLayout.spacing = 4f;
            tagLayout.childAlignment = TextAnchor.MiddleCenter;
            tagLayout.childControlWidth = false;
            tagLayout.childControlHeight = false;
            EnsureLayoutElement(tagObj, minWidth: 218f, preferredWidth: 218f, minHeight: 28f, preferredHeight: 28f);

            CreateLegendChip(tagObj.transform, "O", SetOrangeColor);
            var setLbl = CreateText("SetLbl", tagObj.transform, "SET", 12, TextAnchor.MiddleLeft, new Color(0.93f, 0.96f, 1f, 1f));
            setLbl.rectTransform.sizeDelta = new Vector2(26f, 20f);
            setLbl.fontStyle = FontStyle.Bold;

            var slashLbl1 = CreateText("SlashLbl1", tagObj.transform, "/", 12, TextAnchor.MiddleCenter, new Color(0.62f, 0.76f, 0.95f, 1f));
            slashLbl1.rectTransform.sizeDelta = new Vector2(8f, 20f);
            slashLbl1.fontStyle = FontStyle.Bold;

            CreateLegendChip(tagObj.transform, "A", AutoBlueColor);
            var autoLbl = CreateText("AutoLbl", tagObj.transform, "AUTO", 12, TextAnchor.MiddleLeft, new Color(0.93f, 0.96f, 1f, 1f));
            autoLbl.rectTransform.sizeDelta = new Vector2(34f, 20f);
            autoLbl.fontStyle = FontStyle.Bold;

            var slashLbl2 = CreateText("SlashLbl2", tagObj.transform, "/", 12, TextAnchor.MiddleCenter, new Color(0.62f, 0.76f, 0.95f, 1f));
            slashLbl2.rectTransform.sizeDelta = new Vector2(8f, 20f);
            slashLbl2.fontStyle = FontStyle.Bold;

            CreateLegendChip(tagObj.transform, "X", DisabledXColor);
            var offLbl = CreateText("OffLbl", tagObj.transform, "不开", 12, TextAnchor.MiddleLeft, new Color(0.93f, 0.96f, 1f, 1f));
            offLbl.rectTransform.sizeDelta = new Vector2(28f, 20f);
            offLbl.fontStyle = FontStyle.Bold;

            var closeBtn = CreateRoundedButton("CloseBtn", rightGroup.transform, "关闭", DangerRedColor, Color.white, 13, ClosePanel);
            closeBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;
            EnsureLayoutElement(closeBtn.gameObject, minWidth: 74f, preferredWidth: 74f, minHeight: 28f, preferredHeight: 28f);
        }

        private void BuildLeftColumn(RectTransform body)
        {
            var left = CreateRegion("LeftColumn", body, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(493f, 0f));
            var leftBg = left.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(leftBg, cardFillSprite, CardBgColor);
            AddBorderOverlay(left, cardBorderSprite, CardBorderColor);

            // Title + lock mode toggle + locked/selected pills
            var sectionTitle = CreateText("LeftTitle", left, "可选角色范围", 15, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(sectionTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -36f), new Vector2(122f, -8f));
            sectionTitle.fontStyle = FontStyle.Bold;

            var headerBadges = CreateHorizontalRow("LeftHeaderBadges", left, 6f);
            PlaceRect(headerBadges.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(124f, -34f), new Vector2(-12f, -10f));
            headerBadges.childAlignment = TextAnchor.MiddleRight;
            headerBadges.childControlWidth = true;
            headerBadges.childControlHeight = true;
            headerBadges.childForceExpandWidth = false;
            headerBadges.childForceExpandHeight = true;

            lockModeButton = CreateRoundedButton("LockModeBtn", headerBadges.transform, "设必上(右键)", LockedSoftBgColor, LockedTextColor, 11, ToggleLockMode, LockedSoftBorderColor);
            lockModeBorder = FindBorderOverlay(lockModeButton.transform);
            lockModeLabel = lockModeButton.GetComponentInChildren<Text>(true);
            lockModeLabel.fontStyle = FontStyle.Bold;
            lockModeLabel.resizeTextForBestFit = true;
            lockModeLabel.resizeTextMinSize = 9;
            lockModeLabel.resizeTextMaxSize = 11;
            EnsureLayoutElement(lockModeButton.gameObject, minWidth: 92f, preferredWidth: 94f, minHeight: 24f);

            var lockedBadgeObj = new GameObject("LockedCountBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            lockedBadgeObj.transform.SetParent(headerBadges.transform, false);
            lockedCountBadgeBg = lockedBadgeObj.GetComponent<Image>();
            ApplyRoundedSprite(lockedCountBadgeBg, pillFillSprite, SubtleSurfaceColor);
            lockedCountBadgeBorder = AddBorderOverlay(lockedBadgeObj.transform, pillBorderSprite, ControlBorderColor);
            lockedCountBadgeText = CreateText("LockedCountText", lockedBadgeObj.transform, $"必上 0/{TeamSize}", 11, TextAnchor.MiddleCenter, TextSecondaryColor);
            StretchFull(lockedCountBadgeText.rectTransform);
            lockedCountBadgeText.fontStyle = FontStyle.Bold;
            EnsureLayoutElement(lockedBadgeObj, minWidth: 66f, preferredWidth: 68f, minHeight: 24f);

            var countBadgeObj = new GameObject("SelectedCountBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            countBadgeObj.transform.SetParent(headerBadges.transform, false);
            ApplyRoundedSprite(countBadgeObj.GetComponent<Image>(), pillFillSprite, new Color(0.902f, 0.945f, 1f, 1f));
            AddBorderOverlay(countBadgeObj.transform, pillBorderSprite, new Color(0.753f, 0.847f, 0.973f, 1f));
            selectedCountBadgeText = CreateText("CountText", countBadgeObj.transform, "已选 0 人", 12, TextAnchor.MiddleCenter, PrimaryBlueColor);
            StretchFull(selectedCountBadgeText.rectTransform);
            selectedCountBadgeText.fontStyle = FontStyle.Bold;
            EnsureLayoutElement(countBadgeObj, minWidth: 74f, preferredWidth: 78f, minHeight: 24f);

            // Search bar
            searchInput = CreateNativeInputField("SearchInput", left, "搜索角色名 / 别名 / 拼音 / ID...", 13);
            PlaceRect(searchInput.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -70f), new Vector2(-78f, -40f));
            searchInput.onValueChanged.AddListener(_ => RefreshUnitGridVisibility());

            var clearSearchBtn = CreateRoundedButton("ClearSearchBtn", left, "重置", SecondaryButtonColor, TextPrimaryColor, 12, () =>
            {
                if (searchInput != null)
                    searchInput.text = string.Empty;
            }, ControlBorderColor);
            PlaceRect(clearSearchBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-72f, -70f), new Vector2(-12f, -40f));

            // Talent filter row (with native element icons when available)
            var talentRow = CreateHorizontalRow("TalentRow", left, 5f);
            PlaceRect(talentRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -104f), new Vector2(-12f, -76f));
            string[] talentLabels = { "全部", "火", "水", "风", "光", "暗" };
            talentFilterButtons.Clear();
            talentFilterBorders.Clear();
            talentFilterLabels.Clear();
            for (int i = 0; i < talentLabels.Length; i++)
            {
                int talentIdx = i;
                Sprite icon = talentIdx > 0 && guildManager != null && guildManager.TalentSprites != null && talentIdx <= guildManager.TalentSprites.Count
                    ? guildManager.TalentSprites[talentIdx - 1]
                    : null;
                var btn = CreateIconLabelButton($"Talent_{i}", talentRow.transform, talentLabels[i], icon, SecondaryButtonColor, TextPrimaryColor, 12, out var lbl, out var borderImg, () => SetTalentFilter(talentIdx));
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 28f);
                talentFilterButtons.Add(btn);
                talentFilterBorders.Add(borderImg);
                talentFilterLabels.Add(lbl);
            }

            // Position filter row
            var posRow = CreateHorizontalRow("PosRow", left, 5f);
            PlaceRect(posRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -136f), new Vector2(-12f, -110f));
            string[] posLabels = { "全部站位", "前卫", "中卫", "后卫" };
            positionFilterButtons.Clear();
            positionFilterBorders.Clear();
            positionFilterLabels.Clear();
            for (int i = 0; i < posLabels.Length; i++)
            {
                int posIdx = i;
                var btn = CreateRoundedButton($"Pos_{i}", posRow.transform, posLabels[i], SecondaryButtonColor, TextPrimaryColor, 12, () => SetPositionFilter(posIdx), ControlBorderColor);
                EnsureLayoutElement(btn.gameObject, flexibleWidth: 1f, minHeight: 26f);
                positionFilterButtons.Add(btn);
                positionFilterBorders.Add(FindBorderOverlay(btn.transform));
                positionFilterLabels.Add(btn.GetComponentInChildren<Text>(true));
            }

            // Quick actions row (including 仅看已选 toggle)
            var actionRow = CreateHorizontalRow("PoolActionRow", left, 5f);
            PlaceRect(actionRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -170f), new Vector2(-12f, -142f));

            var importTeamBtn = CreateRoundedButton("ImportCurrentTeamBtn", actionRow.transform, "导入当前队", PrimaryBlueColor, Color.white, 12, ImportCurrentTeamToPool);
            EnsureLayoutElement(importTeamBtn.gameObject, flexibleWidth: 1.05f, minHeight: 28f);

            var selectFilteredBtn = CreateRoundedButton("SelectFilteredBtn", actionRow.transform, "全选筛选", PrimaryBlueColor, Color.white, 12, SelectAllFilteredUnits);
            EnsureLayoutElement(selectFilteredBtn.gameObject, flexibleWidth: 0.95f, minHeight: 28f);

            selectedOnlyButton = CreateRoundedButton("SelectedOnlyBtn", actionRow.transform, "仅看已选", SecondaryButtonColor, TextPrimaryColor, 12, ToggleSelectedOnlyFilter, ControlBorderColor);
            selectedOnlyBorder = FindBorderOverlay(selectedOnlyButton.transform);
            selectedOnlyLabel = selectedOnlyButton.GetComponentInChildren<Text>(true);
            EnsureLayoutElement(selectedOnlyButton.gameObject, flexibleWidth: 0.95f, minHeight: 28f);

            var clearPoolBtn = CreateRoundedButton("ClearPoolBtn", actionRow.transform, "清空", DangerRedColor, Color.white, 12, ClearSelectedPool);
            EnsureLayoutElement(clearPoolBtn.gameObject, flexibleWidth: 0.65f, minHeight: 28f);

            // Formula pill bar
            var formulaBar = CreateRegion("PoolFormulaBar", left, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -202f), new Vector2(-12f, -176f));
            poolCountBg = formulaBar.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(poolCountBg, pillFillSprite, FormulaOkBgColor);
            poolCountBorder = AddBorderOverlay(formulaBar, pillBorderSprite, FormulaOkBorderColor);

            poolCountText = CreateText("PoolCountText", formulaBar, "已选 0 人", 12, TextAnchor.MiddleLeft, FormulaOkTextColor);
            PlaceRect(poolCountText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            poolCountText.fontStyle = FontStyle.Bold;
            poolCountText.resizeTextForBestFit = true;
            poolCountText.resizeTextMinSize = 9;
            poolCountText.resizeTextMaxSize = 12;

            // Scrollable unit grid (4 full rows x 5 columns symmetric fit)
            unitGridScrollRect = CreateScrollView("UnitGridScroll", left, ScrollViewportBgColor, out unitGridContent);
            PlaceRect(unitGridScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -208f));

            var grid = unitGridContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(84f, 95f);
            grid.spacing = new Vector2(6f, 6f);
            grid.padding = new RectOffset(8, 8, 8, 8);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperLeft;

            var fitter = unitGridContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        private void BuildRightColumn(RectTransform body)
        {
            var right = CreateRegion("RightColumn", body, Vector2.zero, Vector2.one, new Vector2(504f, 0f), Vector2.zero);

            // Top configuration card
            var configBox = CreateRegion("ConfigBox", right, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -124f), Vector2.zero);
            var configBg = configBox.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(configBg, cardFillSprite, CardBgColor);
            AddBorderOverlay(configBox, cardBorderSprite, CardBorderColor);

            // Row 1: Growth, Enhance, Strategy mode, Fixed Seed checkbox, Seed input, Sample count
            var row1 = CreateHorizontalRow("ConfigRow1", configBox, 5f);
            PlaceRect(row1.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -38f), new Vector2(-10f, -8f));

            growthModeButton = CreateRoundedButton("GrowthModeBtn", row1.transform, "练度: 上限拉满(默认)", SubtleSurfaceColor, TextPrimaryColor, 12, ToggleGrowthMode, ControlBorderColor);
            growthModeLabel = growthModeButton.GetComponentInChildren<Text>(true);
            growthModeLabel.resizeTextForBestFit = true;
            growthModeLabel.resizeTextMinSize = 9;
            growthModeLabel.resizeTextMaxSize = 12;
            EnsureLayoutElement(growthModeButton.gameObject, minWidth: 130f, flexibleWidth: 1f, minHeight: 28f);

            enhanceModeButton = CreateRoundedButton("EnhanceModeBtn", row1.transform, "属性: 默认(全局优先)", SubtleSurfaceColor, TextPrimaryColor, 12, CycleEnhanceMode, ControlBorderColor);
            enhanceModeLabel = enhanceModeButton.GetComponentInChildren<Text>(true);
            enhanceModeLabel.resizeTextForBestFit = true;
            enhanceModeLabel.resizeTextMinSize = 9;
            enhanceModeLabel.resizeTextMaxSize = 12;
            EnsureLayoutElement(enhanceModeButton.gameObject, minWidth: 130f, flexibleWidth: 1f, minHeight: 28f);

            strategyModeButton = CreateRoundedButton("StrategyModeBtn", row1.transform, "打法: 漏斗63(默认)", SubtleSurfaceColor, TextPrimaryColor, 12, CycleStrategyMode, ControlBorderColor);
            strategyModeLabel = strategyModeButton.GetComponentInChildren<Text>(true);
            strategyModeLabel.resizeTextForBestFit = true;
            strategyModeLabel.resizeTextMinSize = 9;
            strategyModeLabel.resizeTextMaxSize = 12;
            EnsureLayoutElement(strategyModeButton.gameObject, minWidth: 142f, flexibleWidth: 1.05f, minHeight: 28f);

            fixedSeedToggle = CreateNativeCheckbox("FixedSeedToggle", row1.transform, "固定种子", useFixedSeed, OnFixedSeedToggleChanged);
            EnsureLayoutElement(fixedSeedToggle.gameObject, minWidth: 80f, minHeight: 28f);

            seedInput = CreateNativeInputField("SeedInput", row1.transform, "666", 12);
            seedInput.characterValidation = InputField.CharacterValidation.Integer;
            EnsureLayoutElement(seedInput.gameObject, minWidth: 64f, flexibleWidth: 0.3f, minHeight: 28f);

            var sampleLabel = CreateText("SampleLabel", row1.transform, "采样", 12, TextAnchor.MiddleRight, TextSecondaryColor);
            EnsureLayoutElement(sampleLabel.gameObject, minWidth: 30f, minHeight: 28f);

            sampleCountInput = CreateNativeInputField("SampleInput", row1.transform, "1", 12);
            sampleCountInput.characterValidation = InputField.CharacterValidation.Integer;
            sampleCountInput.text = "1";
            EnsureLayoutElement(sampleCountInput.gameObject, minWidth: 44f, minHeight: 28f);

            // Row 2: Live attribute enhance summary inside subtle pill strip
            var enhanceBar = CreateRegion("EnhanceSummaryBar", configBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -66f), new Vector2(-10f, -42f));
            ApplyRoundedSprite(enhanceBar.gameObject.AddComponent<Image>(), pillFillSprite, SubtleSurfaceColor);
            AddBorderOverlay(enhanceBar, pillBorderSprite, new Color(0.878f, 0.906f, 0.949f, 1f));

            enhanceSummaryText = CreateText("EnhanceSummary", enhanceBar, "属性练度加载中...", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(enhanceSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            // Row 3: Action buttons + sleek rounded progress capsule
            var row3 = CreateRegion("ControlRow", configBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -101f), new Vector2(-10f, -71f));

            startCancelButton = CreateRoundedButton("StartCancelBtn", row3, "开始穷举", PrimaryGreenColor, Color.white, 14, OnStartOrCancelClicked);
            startCancelImage = startCancelButton.GetComponent<Image>();
            startCancelLabel = startCancelButton.GetComponentInChildren<Text>(true);
            startCancelLabel.fontStyle = FontStyle.Bold;
            PlaceRect(startCancelButton.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(130f, 0f));

            exportCsvButton = CreateRoundedButton("ExportCsvBtn", row3, "导出 CSV", PrimaryBlueColor, Color.white, 13, ExportCsv);
            exportCsvButton.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;
            PlaceRect(exportCsvButton.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0f, 1f), new Vector2(138f, 0f), new Vector2(230f, 0f));

            var progressBg = CreateRegion("ProgressBg", row3, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(240f, -13f), new Vector2(0f, 13f));
            var progressBgImg = progressBg.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(progressBgImg, pillFillSprite, ProgressTrackColor);
            AddBorderOverlay(progressBg, pillBorderSprite, ControlBorderColor);

            var progressTrackInner = CreateRegion("ProgressTrackInner", progressBg, Vector2.zero, Vector2.one, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            progressFillRect = CreateRegion("ProgressFill", progressTrackInner, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
            progressFillImage = progressFillRect.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(progressFillImage, pillFillSprite, ProgressRunningColor);
            progressFillImage.gameObject.SetActive(false);

            progressPercentText = CreateText("ProgressPercent", progressBg, "就绪", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            StretchFull(progressPercentText.rectTransform);
            progressPercentText.fontStyle = FontStyle.Bold;
            progressPercentText.resizeTextForBestFit = true;
            progressPercentText.resizeTextMinSize = 10;
            progressPercentText.resizeTextMaxSize = 12;

            statusText = CreateText("StatusText", configBox, "请选择至少 5 名角色后点击「开始穷举」", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(statusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 4f), new Vector2(-12f, 22f));
            statusText.resizeTextForBestFit = true;
            statusText.resizeTextMinSize = 10;
            statusText.resizeTextMaxSize = 12;

            // Leaderboard card
            var resultBox = CreateRegion("ResultBox", right, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -134f));
            var resultBg = resultBox.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(resultBg, cardFillSprite, CardBgColor);
            AddBorderOverlay(resultBox, cardBorderSprite, CardBorderColor);

            BuildLeaderboardHeader(resultBox);

            resultScrollRect = CreateScrollView("ResultScroll", resultBox, ScrollViewportBgColor, out resultListContent);
            PlaceRect(resultScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 38f), new Vector2(-8f, -34f));

            var vLayout = resultListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 5f;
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
            var headerBar = CreateRegion("TableHeader", resultBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -32f), new Vector2(-8f, -6f));
            var headerBg = headerBar.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(headerBg, pillFillSprite, TableHeaderBgColor);
            AddBorderOverlay(headerBar, pillBorderSprite, new Color(0.824f, 0.867f, 0.929f, 1f));

            // Offset by -17px on the right to match ResultScroll viewport (-13px) + content padding (-4px)
            var inner = CreateRegion("HeaderCols", headerBar, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-17f, 0f));

            var hRank = CreateText("HRank", inner, "排名", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hRank.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(48f, 0f));
            hRank.fontStyle = FontStyle.Bold;

            var hTeam = CreateText("HTeam", inner, "阵容 (5号位 -> 1号位，角标 O/A/X)", 12, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(hTeam.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(52f, 0f), new Vector2(-344f, 0f));
            hTeam.fontStyle = FontStyle.Bold;

            var hDmg = CreateText("HDmg", inner, "最高伤害 / 返秒", 12, TextAnchor.MiddleRight, TextPrimaryColor);
            PlaceRect(hDmg.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-340f, 0f), new Vector2(-210f, 0f));
            hDmg.fontStyle = FontStyle.Bold;

            var hStrat = CreateText("HStrat", inner, "最优打法", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hStrat.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-204f, 0f), new Vector2(-114f, 0f));
            hStrat.fontStyle = FontStyle.Bold;

            var hOps = CreateText("HOps", inner, "操作", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(hOps.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 0f), new Vector2(-4f, 0f));
            hOps.fontStyle = FontStyle.Bold;
        }

        private void BuildLeaderboardFooter(RectTransform resultBox)
        {
            var footer = CreateRegion("TableFooter", resultBox, Vector2.zero, new Vector2(1f, 0f), new Vector2(8f, 6f), new Vector2(-8f, 34f));
            var footerBg = footer.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(footerBg, pillFillSprite, SubtleSurfaceColor);
            AddBorderOverlay(footer, pillBorderSprite, new Color(0.859f, 0.890f, 0.941f, 1f));

            pageSummaryText = CreateText("PageSummary", footer, "暂无结果，待计算完成后可翻页浏览全部队伍或导出 CSV", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(pageSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-244f, 0f));

            var pager = CreateHorizontalRow("Pager", footer, 4f);
            PlaceRect(pager.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-238f, -11f), new Vector2(-6f, 11f));

            firstPageButton = CreateRoundedButton("FirstPage", pager.transform, "首页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(0), ControlBorderColor);
            EnsureLayoutElement(firstPageButton.gameObject, minWidth: 42f, minHeight: 22f);

            prevPageButton = CreateRoundedButton("PrevPage", pager.transform, "上页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(currentPage - 1), ControlBorderColor);
            EnsureLayoutElement(prevPageButton.gameObject, minWidth: 42f, minHeight: 22f);

            pageIndicatorText = CreateText("PageIndicator", pager.transform, "0/0", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            pageIndicatorText.fontStyle = FontStyle.Bold;
            EnsureLayoutElement(pageIndicatorText.gameObject, minWidth: 48f, flexibleWidth: 1f, minHeight: 22f);

            nextPageButton = CreateRoundedButton("NextPage", pager.transform, "下页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(currentPage + 1), ControlBorderColor);
            EnsureLayoutElement(nextPageButton.gameObject, minWidth: 42f, minHeight: 22f);

            lastPageButton = CreateRoundedButton("LastPage", pager.transform, "末页", SecondaryButtonColor, TextPrimaryColor, 11, () => GoToPage(GetTotalPages() - 1), ControlBorderColor);
            EnsureLayoutElement(lastPageButton.gameObject, minWidth: 42f, minHeight: 22f);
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
            dim.color = ModalBackdropColor;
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

            var modal = CreatePanelBox("DetailModal", overlayObj.transform, 880f, 580f, WindowBgColor, cardFillSprite);
            var modalRect = modal.GetComponent<RectTransform>();

            // Header with top-rounded corners matching DetailModal
            var header = CreateRegion("DetailHeader", modalRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -44f), Vector2.zero);
            var headerImg = header.gameObject.AddComponent<Image>();
            ApplyRoundedSprite(headerImg, CreateTopRoundedSprite(48, 14f, 200f), HeaderBgColor);

            var headerLine = CreateRegion("DetailHeaderAccent", header, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f));
            var headerLineImg = headerLine.gameObject.AddComponent<Image>();
            headerLineImg.color = HeaderBottomLineColor;
            headerLineImg.raycastTarget = false;

            detailTitleText = CreateText("DetailTitle", header, "打法明细 (5号位 -> 1号位)", 15, TextAnchor.MiddleLeft, Color.white);
            PlaceRect(detailTitleText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 2f), new Vector2(-94f, 0f));
            detailTitleText.fontStyle = FontStyle.Bold;

            var closeDetailBtn = CreateRoundedButton("CloseDetailBtn", header, "关闭", DangerRedColor, Color.white, 13, () =>
            {
                CancelDetailQuery();
                if (detailOverlay != null)
                    detailOverlay.SetActive(false);
            });
            PlaceRect(closeDetailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-84f, -13f), new Vector2(-12f, 15f));
            closeDetailBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;

            // 5-unit portrait strip in detail header
            var teamStrip = CreateRegion("DetailTeamStrip", modalRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -116f), new Vector2(-12f, -52f));
            ApplyRoundedSprite(teamStrip.gameObject.AddComponent<Image>(), cardFillSprite, CardBgColor);
            AddBorderOverlay(teamStrip, cardBorderSprite, CardBorderColor);

            var stripRow = CreateHorizontalRow("StripRow", teamStrip, 10f);
            PlaceRect(stripRow.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(16f, 4f), new Vector2(-16f, -4f));
            detailTeamSlots.Clear();
            for (int i = 0; i < TeamSize; i++)
            {
                var slot = CreateSlotPortraitView(stripRow.transform, showBadge: false, iconSize: 36f);
                EnsureLayoutElement(slot.Root, flexibleWidth: 1f, minHeight: 54f);
                detailTeamSlots.Add(slot);
            }

            detailStatusText = CreateText("DetailStatus", modalRect, "正在查询 32 种打法...", 12, TextAnchor.MiddleLeft, TextSecondaryColor);
            PlaceRect(detailStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -142f), new Vector2(-14f, -120f));

            // Detail table header
            var dHeaderBar = CreateRegion("DetailTableHeader", modalRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -170f), new Vector2(-12f, -144f));
            ApplyRoundedSprite(dHeaderBar.gameObject.AddComponent<Image>(), pillFillSprite, TableHeaderBgColor);
            AddBorderOverlay(dHeaderBar, pillBorderSprite, new Color(0.824f, 0.867f, 0.929f, 1f));
            var dInner = CreateRegion("DetailHeaderCols", dHeaderBar, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-17f, 0f));

            var dhRank = CreateText("DHRank", dInner, "排名", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(dhRank.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(56f, 0f));
            dhRank.fontStyle = FontStyle.Bold;

            var dhStrat = CreateText("DHStrat", dInner, "打法 (5号位 -> 1号位)", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(dhStrat.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(64f, 0f), new Vector2(204f, 0f));
            dhStrat.fontStyle = FontStyle.Bold;

            var dhDmg = CreateText("DHDmg", dInner, "平均 / 单场伤害", 12, TextAnchor.MiddleRight, TextPrimaryColor);
            PlaceRect(dhDmg.rectTransform, Vector2.zero, new Vector2(1f, 1f), new Vector2(214f, 0f), new Vector2(-232f, 0f));
            dhDmg.fontStyle = FontStyle.Bold;

            var dhStat = CreateText("DHStat", dInner, "战斗结果", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(dhStat.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 0f), new Vector2(-84f, 0f));
            dhStat.fontStyle = FontStyle.Bold;

            var dhOps = CreateText("DHOps", dInner, "操作", 12, TextAnchor.MiddleCenter, TextPrimaryColor);
            PlaceRect(dhOps.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-78f, 0f), new Vector2(-6f, 0f));
            dhOps.fontStyle = FontStyle.Bold;

            detailScrollRect = CreateScrollView("DetailScroll", modalRect, ScrollViewportBgColor, out detailListContent);
            PlaceRect(detailScrollRect.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -174f));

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

            // Modal outer border placed last so it sits cleanly over the header/body edge
            AddBorderOverlay(modalRect, cardBorderSprite, new Color(0.56f, 0.65f, 0.78f, 1f));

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
            RefreshLockModeVisuals();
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
            ApplyRoundedSprite(borderImg, pillFillSprite, CardBorderColor);

            var innerObj = new GameObject("Inner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            innerObj.transform.SetParent(cardObj.transform, false);
            var innerRect = innerObj.GetComponent<RectTransform>();
            PlaceRect(innerRect, Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            var innerImg = innerObj.GetComponent<Image>();
            ApplyRoundedSprite(innerImg, pillFillSprite, CardBgColor);
            innerImg.raycastTarget = false;

            var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(iconObj.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-33f, -70f), new Vector2(33f, -4f));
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
                RequestUnitIcon(iconImg, entry.UnitId, entry.MaxRarity);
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

            // Crisp selected check circle with white halo in top-right corner
            var badgeObj = new GameObject("SelectedBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            badgeObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(badgeObj.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -22f), new Vector2(-2f, -2f));
            var badgeHalo = badgeObj.GetComponent<Image>();
            badgeHalo.sprite = circleFillSprite;
            badgeHalo.color = Color.white;
            badgeHalo.raycastTarget = false;

            var badgeCoreObj = new GameObject("Core", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            badgeCoreObj.transform.SetParent(badgeObj.transform, false);
            PlaceRect(badgeCoreObj.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1.5f, 1.5f), new Vector2(-1.5f, -1.5f));
            var badgeCore = badgeCoreObj.GetComponent<Image>();
            badgeCore.sprite = circleFillSprite;
            badgeCore.color = SelectedBorderColor;
            badgeCore.raycastTarget = false;

            var checkText = CreateText("Check", badgeCoreObj.transform, "✓", 11, TextAnchor.MiddleCenter, Color.white);
            StretchFull(checkText.rectTransform);
            checkText.fontStyle = FontStyle.Bold;
            checkText.raycastTarget = false;
            badgeObj.SetActive(false);

            // Crisp locked must-include pill ("必上") with white halo in top-right corner
            var lockBadgeObj = new GameObject("LockedBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            lockBadgeObj.transform.SetParent(cardObj.transform, false);
            PlaceRect(lockBadgeObj.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-34f, -20f), new Vector2(-2f, -2f));
            var lockHalo = lockBadgeObj.GetComponent<Image>();
            ApplyRoundedSprite(lockHalo, pillFillSprite, Color.white);
            lockHalo.raycastTarget = false;

            var lockCoreObj = new GameObject("Core", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            lockCoreObj.transform.SetParent(lockBadgeObj.transform, false);
            PlaceRect(lockCoreObj.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1.5f, 1.5f), new Vector2(-1.5f, -1.5f));
            var lockCore = lockCoreObj.GetComponent<Image>();
            ApplyRoundedSprite(lockCore, pillFillSprite, LockedBorderColor);
            lockCore.raycastTarget = false;

            var lockText = CreateText("LockTxt", lockCoreObj.transform, "必上", 10, TextAnchor.MiddleCenter, Color.white);
            StretchFull(lockText.rectTransform);
            lockText.fontStyle = FontStyle.Bold;
            lockText.raycastTarget = false;
            lockBadgeObj.SetActive(false);

            int capturedId = entry.UnitId;
            var button = cardObj.GetComponent<Button>();
            button.targetGraphic = innerImg;
            button.onClick.AddListener(() => OnUnitCardLeftClicked(capturedId));

            var pointerHandler = cardObj.AddComponent<UnitCardPointerHandler>();
            pointerHandler.OnRightClick = () => ToggleUnitLock(capturedId);

            return new UnitCardView
            {
                UnitId = entry.UnitId,
                Root = cardObj,
                Border = borderImg,
                Background = innerImg,
                BackgroundRect = innerRect,
                TalentIcon = talentIcon,
                SelectedBadge = badgeObj,
                LockedBadge = lockBadgeObj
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

        private void RequestUnitIcon(Image target, int unitId, int maxRarity)
        {
            if (target == null)
                return;

            int iconId = (unitId == UnitData.JitaUnitId && maxRarity == 6)
                ? UnitData.JitaSixStarIconId
                : (unitId >= 200000 ? unitId : maxRarity >= 6 ? unitId + 60 : unitId + 30);

            ABExTool.RequestSprites(ABExTool.SpriteType.角色图标, iconId, loaded =>
            {
                if (loaded != null)
                {
                    unitIconSprites[unitId] = loaded;
                    if (target != null)
                    {
                        target.sprite = loaded;
                        target.color = Color.white;
                    }
                    return;
                }

                if (maxRarity >= 6 && unitId < 200000)
                {
                    ABExTool.RequestSprites(ABExTool.SpriteType.角色图标, unitId + 30, fallback =>
                    {
                        if (fallback != null)
                        {
                            unitIconSprites[unitId] = fallback;
                            if (target != null)
                            {
                                target.sprite = fallback;
                                target.color = Color.white;
                            }
                        }
                    });
                }
            });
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

        private void OnUnitCardLeftClicked(int unitId)
        {
            if (isLockMode)
                ToggleUnitLock(unitId);
            else
                ToggleUnitSelection(unitId);
        }

        private void ToggleUnitSelection(int unitId)
        {
            if (isEnumerating)
                return;

            // Clicking a locked card in normal mode first unlocks it back to selected so accidental clicks don't drop it.
            if (lockedUnitIds.Remove(unitId))
            {
                RefreshSingleCardVisual(unitId);
                RefreshPoolFormulaText();
                return;
            }

            if (!selectedUnitIds.Remove(unitId))
                selectedUnitIds.Add(unitId);

            RefreshSingleCardVisual(unitId);
            if (showSelectedOnly)
                RefreshUnitGridVisibility();
            RefreshPoolFormulaText();
        }

        private void ToggleUnitLock(int unitId)
        {
            if (isEnumerating)
                return;

            if (lockedUnitIds.Remove(unitId))
            {
                RefreshSingleCardVisual(unitId);
                RefreshPoolFormulaText();
                return;
            }

            if (lockedUnitIds.Count >= TeamSize)
            {
                MainManager.Instance?.WindowMessage($"最多只能锁定 {TeamSize} 名必上角色！");
                return;
            }

            lockedUnitIds.Add(unitId);
            selectedUnitIds.Add(unitId);

            RefreshSingleCardVisual(unitId);
            if (showSelectedOnly)
                RefreshUnitGridVisibility();
            RefreshPoolFormulaText();
        }

        private void ToggleLockMode()
        {
            if (isEnumerating)
                return;

            isLockMode = !isLockMode;
            RefreshLockModeVisuals();
        }

        private void RefreshLockModeVisuals()
        {
            if (lockModeButton == null)
                return;

            var bg = lockModeButton.GetComponent<Image>();
            if (bg != null)
                bg.color = isLockMode ? LockedBorderColor : LockedSoftBgColor;
            if (lockModeBorder != null)
                lockModeBorder.color = isLockMode ? Color.clear : LockedSoftBorderColor;
            if (lockModeLabel != null)
            {
                lockModeLabel.color = isLockMode ? Color.white : LockedTextColor;
                lockModeLabel.text = isLockMode ? "锁定模式: 开" : "设必上(右键)";
            }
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
                if (i < talentFilterBorders.Count && talentFilterBorders[i] != null)
                    talentFilterBorders[i].color = active ? Color.clear : ControlBorderColor;
                if (i < talentFilterLabels.Count && talentFilterLabels[i] != null)
                    talentFilterLabels[i].color = active ? Color.white : TextPrimaryColor;
            }

            for (int i = 0; i < positionFilterButtons.Count; i++)
            {
                bool active = i == activePositionFilter;
                var img = positionFilterButtons[i].GetComponent<Image>();
                if (img != null)
                    img.color = active ? PrimaryBlueColor : SecondaryButtonColor;
                if (i < positionFilterBorders.Count && positionFilterBorders[i] != null)
                    positionFilterBorders[i].color = active ? Color.clear : ControlBorderColor;
                if (i < positionFilterLabels.Count && positionFilterLabels[i] != null)
                    positionFilterLabels[i].color = active ? Color.white : TextPrimaryColor;
            }

            if (selectedOnlyButton != null)
            {
                var img = selectedOnlyButton.GetComponent<Image>();
                if (img != null)
                    img.color = showSelectedOnly ? SelectedBorderColor : SecondaryButtonColor;
                if (selectedOnlyBorder != null)
                    selectedOnlyBorder.color = showSelectedOnly ? Color.clear : ControlBorderColor;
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

            bool isLocked = lockedUnitIds.Contains(unitId);
            bool isSelected = isLocked || selectedUnitIds.Contains(unitId);

            if (isLocked)
            {
                view.Background.color = LockedCardColor;
                view.Border.color = LockedBorderColor;
            }
            else if (isSelected)
            {
                view.Background.color = SelectedCardColor;
                view.Border.color = SelectedBorderColor;
            }
            else
            {
                view.Background.color = CardBgColor;
                view.Border.color = CardBorderColor;
            }

            if (view.BackgroundRect != null)
            {
                float inset = isSelected ? 2f : 1f;
                view.BackgroundRect.offsetMin = new Vector2(inset, inset);
                view.BackgroundRect.offsetMax = new Vector2(-inset, -inset);
            }

            if (view.SelectedBadge != null)
                view.SelectedBadge.SetActive(isSelected && !isLocked);
            if (view.LockedBadge != null)
                view.LockedBadge.SetActive(isLocked);
        }

        private long ComputeCombinationCount(out int optionalCount, out int slotsToFill)
        {
            int lockedCount = lockedUnitIds.Count;
            optionalCount = Mathf.Max(0, selectedUnitIds.Count - lockedCount);
            slotsToFill = Mathf.Max(0, TeamSize - lockedCount);
            return SimpleStrategyHelper.CountCombinations(optionalCount, slotsToFill);
        }

        private void RefreshPoolFormulaText()
        {
            int count = selectedUnitIds.Count;
            int lockedCount = lockedUnitIds.Count;
            if (selectedCountBadgeText != null)
                selectedCountBadgeText.text = $"已选 {count} 人";

            if (lockedCountBadgeText != null)
                lockedCountBadgeText.text = $"必上 {lockedCount}/{TeamSize}";
            if (lockedCountBadgeBg != null)
                lockedCountBadgeBg.color = lockedCount > 0 ? LockedSoftBgColor : SubtleSurfaceColor;
            if (lockedCountBadgeBorder != null)
                lockedCountBadgeBorder.color = lockedCount > 0 ? LockedSoftBorderColor : ControlBorderColor;
            if (lockedCountBadgeText != null)
                lockedCountBadgeText.color = lockedCount > 0 ? LockedTextColor : TextSecondaryColor;

            if (poolCountText == null)
                return;

            if (count < TeamSize)
            {
                poolCountText.text = lockedCount > 0
                    ? $"已锁 {lockedCount} 人必上，还需再选 {TeamSize - count} 名角色（总计至少 {TeamSize} 人）"
                    : $"还需至少 {TeamSize - count} 名角色（总计至少 {TeamSize} 名不同角色）";
                poolCountText.color = DangerRedColor;
                if (poolCountBg != null)
                    poolCountBg.color = FormulaWarnBgColor;
                if (poolCountBorder != null)
                    poolCountBorder.color = FormulaWarnBorderColor;
                return;
            }

            long comb = ComputeCombinationCount(out int optionalCount, out int slotsToFill);
            long battles = EstimateBattleCount(comb, 1, strategyRunMode);
            int modeStratCount = strategyRunMode == StrategyRunMode.Standard32 ? 32 : 63;
            if (comb == long.MaxValue)
            {
                poolCountText.text = lockedCount > 0
                    ? $"必上 {lockedCount} 人 · 组合估算：C({optionalCount},{slotsToFill}) 超过可显示上限"
                    : $"组合估算：C({count},5) 超过可显示上限";
            }
            else if (slotsToFill == 0)
            {
                poolCountText.text = $"已锁 {lockedCount} 人必上：固定 1 支队伍  ×  {modeStratCount} 种打法  =  {modeStratCount} 场";
            }
            else if (strategyRunMode == StrategyRunMode.Funnel)
            {
                string combExpr = lockedCount > 0
                    ? $"必上 {lockedCount} 人 · C({optionalCount}, {slotsToFill}) = {comb:N0} 队"
                    : $"组合估算：C({count}, 5) = {comb:N0} 队";
                poolCountText.text = comb <= FunnelTopTeamCount
                    ? $"{combExpr}  ×  63 打法(漏斗全测)  =  {battles:N0} 场"
                    : $"{combExpr} × 32 + Top{FunnelTopTeamCount} × 31  =  {battles:N0} 场";
            }
            else if (lockedCount == 0)
            {
                poolCountText.text = $"组合估算：C({count}, 5) = {comb:N0} 支队伍  ×  {modeStratCount} 种打法  =  {battles:N0} 场";
            }
            else
            {
                poolCountText.text = $"必上 {lockedCount} 人 · 组合估算：C({optionalCount}, {slotsToFill}) = {comb:N0} 支队伍  ×  {modeStratCount} 种打法  =  {battles:N0} 场";
            }

            poolCountText.color = FormulaOkTextColor;
            if (poolCountBg != null)
                poolCountBg.color = FormulaOkBgColor;
            if (poolCountBorder != null)
                poolCountBorder.color = FormulaOkBorderColor;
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
            lockedUnitIds.Clear();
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

        private void CycleStrategyMode()
        {
            if (isEnumerating)
                return;

            strategyRunMode = (StrategyRunMode)(((int)strategyRunMode + 1) % 3);
            RefreshConfigVisuals();
            RefreshPoolFormulaText();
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

            if (strategyModeLabel != null)
            {
                strategyModeLabel.text = strategyRunMode switch
                {
                    StrategyRunMode.Funnel => "打法: 漏斗63(默认)",
                    StrategyRunMode.Standard32 => "打法: 仅32(O/A)",
                    StrategyRunMode.Full63 => "打法: 全63(O/A+X)",
                    _ => "打法: 漏斗63(默认)"
                };
            }

            if (fixedSeedBoxBg != null)
                fixedSeedBoxBg.color = useFixedSeed ? PrimaryBlueColor : Color.white;
            if (fixedSeedBoxBorder != null)
                fixedSeedBoxBorder.color = useFixedSeed ? PrimaryBlueColor : ControlBorderColor;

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
                    $"当前生效属性 ({sourceLabel}): " +
                    $"<color=#D9483B>{names[0]}</color>{lv.GetValueOrDefault(1, 0)} / " +
                    $"<color=#2574C8>{names[1]}</color>{lv.GetValueOrDefault(2, 0)} / " +
                    $"<color=#249150>{names[2]}</color>{lv.GetValueOrDefault(3, 0)} / " +
                    $"<color=#C47F12>{names[3]}</color>{lv.GetValueOrDefault(4, 0)} / " +
                    $"<color=#784BD0>{names[4]}</color>{lv.GetValueOrDefault(5, 0)}" +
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

        private static long SafeMultiply(long a, long b)
        {
            if (a <= 0 || b <= 0)
                return 0L;
            return a > long.MaxValue / b ? long.MaxValue : a * b;
        }

        private static long EstimateBattleCount(long teamCount, int sampleCount, StrategyRunMode mode)
        {
            if (teamCount <= 0 || sampleCount <= 0)
                return 0L;
            if (teamCount == long.MaxValue)
                return long.MaxValue;

            long perTeamBattles;
            if (mode == StrategyRunMode.Funnel)
            {
                long stage1 = SafeMultiply(teamCount, 32L);
                long stage2Teams = Math.Min(FunnelTopTeamCount, teamCount);
                long stage2 = SafeMultiply(stage2Teams, 31L);
                long totalBase = (stage1 == long.MaxValue || stage2 == long.MaxValue || stage1 > long.MaxValue - stage2)
                    ? long.MaxValue
                    : stage1 + stage2;
                return SafeMultiply(totalBase, sampleCount);
            }

            perTeamBattles = mode == StrategyRunMode.Full63 ? 63L : 32L;
            return SafeMultiply(SafeMultiply(teamCount, perTeamBattles), sampleCount);
        }

        private static string BuildTeamKey(IReadOnlyList<int> frontToBackIds)
        {
            return frontToBackIds == null || frontToBackIds.Count == 0
                ? string.Empty
                : string.Join(",", frontToBackIds);
        }

        private bool IsTeamFull63Evaluated(SimpleTeamBestResult item)
        {
            if (item == null)
                return false;
            if (lastRunMode == StrategyRunMode.Full63)
                return true;
            if (lastRunMode == StrategyRunMode.Standard32)
                return false;
            if (!item.BestIsAutoMode || (!string.IsNullOrEmpty(item.BestStrategy) && item.BestStrategy.IndexOf('X') >= 0))
                return true;
            return full63EvaluatedTeamKeys.Contains(BuildTeamKey(item.FrontToBackUnitIds));
        }

        private void OnStartOrCancelClicked()
        {
            if (isEnumerating)
            {
                CancelEnumeration();
                float currentPct = progressFillRect != null ? progressFillRect.anchorMax.x : 0f;
                if (statusText != null)
                {
                    statusText.text = lastProgressTotalSimulations > 0
                        ? $"已取消: 已完成 {lastProgressCompletedSimulations:N0}/{lastProgressTotalSimulations:N0} 场  |  已用 {FormatDuration(lastProgressElapsedSeconds)}  |  保留 {currentResults.Count:N0} 支队伍结果"
                        : $"已取消穷举（保留已完成的 {currentResults.Count:N0} 支队伍结果）。";
                }
                SetProgressBar(currentPct, $"已取消 ({currentPct * 100f:F1}%)", ProgressCanceledColor);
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

            long totalTeams = ComputeCombinationCount(out _, out _);
            if (totalTeams <= 0 || totalTeams > int.MaxValue)
            {
                MainManager.Instance?.WindowMessage("可选角色过多，组合数超出支持范围，请缩小角色范围！");
                return;
            }

            int pendingSamples = 1;
            if (sampleCountInput != null && int.TryParse(sampleCountInput.text, out int parsedPending))
                pendingSamples = Mathf.Clamp(parsedPending, 1, 200);
            long totalBattles = EstimateBattleCount(totalTeams, pendingSamples, strategyRunMode);

            if (totalTeams > ConfirmTeamThreshold || totalBattles > ConfirmTeamThreshold * 32L)
            {
                MainManager.Instance?.WindowConfigMessage(
                    $"当前共需模拟 {totalTeams:N0} 支队伍（{totalBattles:N0} 场），预计耗时较长。\n确认开始穷举吗？",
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
            lastLabyrinthSnapshot = group.Clone();
            lastLabyrinthSnapshot.talentLevel = new Dictionary<int, int>(lastTeamEnhance.talentLevel);
            lastLabyrinthSnapshot.talentSkill = new Dictionary<int, int>(lastTeamEnhance.talentSkill);
            lastLabyrinthSnapshot.teamSkill = new Dictionary<int, int>(lastTeamEnhance.teamSkill);
            lastLabyrinthSnapshot.roleMastery = new Dictionary<int, (int slotLevel, int enhanceLevel)>(lastTeamEnhance.roleMastery);
            lastLabyrinthSnapshot.timeLineData = CloneRandomSettings(lastRandomSettings);
            lastLabyrinthSnapshot.selectedEnemyIDs = lastGuildEnemyList.ToArray();
            lastLabyrinthSnapshot.waveGroupId = lastWaveGroupId;

            var lockedUnits = SimpleStrategyHelper.SortTeamFrontToBack(
                lastEvaluatedUnits.Where(kv => lockedUnitIds.Contains(kv.Key)).Select(kv => kv.Value),
                mm?.UnitRarityDic);
            var optionalUnits = SimpleStrategyHelper.SortTeamFrontToBack(
                lastEvaluatedUnits.Where(kv => !lockedUnitIds.Contains(kv.Key)).Select(kv => kv.Value),
                mm?.UnitRarityDic);

            int remainingSlots = TeamSize - lockedUnits.Count;
            List<List<UnitData>> allTeams;
            if (lockedUnits.Count == 0)
            {
                allTeams = SimpleStrategyHelper.GenerateCombinations(optionalUnits, TeamSize);
            }
            else if (remainingSlots <= 0)
            {
                allTeams = new List<List<UnitData>> { lockedUnits.Take(TeamSize).ToList() };
            }
            else
            {
                var optionalCombos = SimpleStrategyHelper.GenerateCombinations(optionalUnits, remainingSlots);
                allTeams = new List<List<UnitData>>(optionalCombos.Count);
                foreach (var combo in optionalCombos)
                {
                    var combined = new List<UnitData>(TeamSize);
                    combined.AddRange(lockedUnits);
                    combined.AddRange(combo);
                    allTeams.Add(SimpleStrategyHelper.SortTeamFrontToBack(combined, mm?.UnitRarityDic));
                }
            }

            currentPage = 0;
            currentResults.Clear();
            full63EvaluatedTeamKeys.Clear();
            lastRunMode = strategyRunMode;
            RefreshLeaderboard(resetScroll: true);
            RefreshBossHeader();

            long initialBattles = EstimateBattleCount(allTeams.Count, lastSampleCount, lastRunMode);
            isEnumerating = true;
            lastProgressTotalSimulations = initialBattles;
            lastProgressCompletedSimulations = 0L;
            lastProgressElapsedSeconds = 0d;

            SetProgressBar(0f, "0.0%  ·  首组模拟中...", ProgressRunningColor);
            if (statusText != null)
                statusText.text = $"进度: 0/{allTeams.Count:N0} 队  |  场次: 0/{initialBattles:N0} (采样 {lastSampleCount} 次)  |  已用 0.0s  |  预计剩余 计算中...";

            enumerationCts = new CancellationTokenSource();
            activeSimulator = new RemoteSimulator();
            RefreshControlsState();
            enumerationCoroutine = StartCoroutine(RunEnumerationCoroutine(allTeams, lastRunMode, enumerationCts.Token));
        }

        private IEnumerator RunEnumerationCoroutine(List<List<UnitData>> allTeams, StrategyRunMode runMode, CancellationToken token)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var resultByTeamKey = new Dictionary<string, SimpleTeamBestResult>(allTeams.Count);
            long totalTargetSimulations = EstimateBattleCount(allTeams.Count, lastSampleCount, runMode);
            var progress = new EnumerationProgressState
            {
                Stopwatch = stopwatch,
                TotalTargetSimulations = totalTargetSimulations
            };

            if (runMode == StrategyRunMode.Full63)
            {
                progress.TotalTeams = allTeams.Count;
                progress.CompletedTeams = 0;
                progress.StageLabel = "全63打法";
                yield return RunStrategyPassCoroutine(
                    allTeams,
                    SimpleStrategyScope.Full63,
                    progress,
                    batchResults => MergePassResults(batchResults, resultByTeamKey, markFull63: true),
                    token);
            }
            else if (runMode == StrategyRunMode.Standard32)
            {
                progress.TotalTeams = allTeams.Count;
                progress.CompletedTeams = 0;
                progress.StageLabel = "仅32打法";
                yield return RunStrategyPassCoroutine(
                    allTeams,
                    SimpleStrategyScope.AutoOn32,
                    progress,
                    batchResults => MergePassResults(batchResults, resultByTeamKey, markFull63: false),
                    token);
            }
            else
            {
                progress.TotalTeams = allTeams.Count;
                progress.CompletedTeams = 0;
                progress.StageLabel = "漏斗1/2(O/A)";
                yield return RunStrategyPassCoroutine(
                    allTeams,
                    SimpleStrategyScope.AutoOn32,
                    progress,
                    batchResults => MergePassResults(batchResults, resultByTeamKey, markFull63: false),
                    token);

                if (!progress.Failed && !token.IsCancellationRequested && currentResults.Count > 0)
                {
                    int topCount = Mathf.Min(FunnelTopTeamCount, currentResults.Count);
                    var stage2Teams = new List<List<UnitData>>(topCount);
                    for (int i = 0; i < topCount; i++)
                    {
                        var teamUnits = ResolveFrontToBackUnits(currentResults[i].FrontToBackUnitIds);
                        if (teamUnits.Count > 0)
                            stage2Teams.Add(teamUnits);
                    }

                    if (stage2Teams.Count > 0)
                    {
                        progress.TotalTeams = stage2Teams.Count;
                        progress.CompletedTeams = 0;
                        progress.StageLabel = $"漏斗2/2(Top{stage2Teams.Count} O/X)";
                        yield return RunStrategyPassCoroutine(
                            stage2Teams,
                            SimpleStrategyScope.AutoOff31,
                            progress,
                            batchResults => MergePassResults(batchResults, resultByTeamKey, markFull63: true),
                            token);
                    }
                }
            }

            if (progress.Failed)
                yield break;

            stopwatch.Stop();
            isEnumerating = false;
            DisposeActiveSimulator();

            if (!token.IsCancellationRequested)
            {
                double totalElapsed = stopwatch.Elapsed.TotalSeconds;
                double avgSimsPerSec = progress.CompletedSimulations / Math.Max(0.001d, totalElapsed);
                string seedSummary = lastUsedSeeds.Count > 3
                    ? $"{string.Join(",", lastUsedSeeds.Take(3))}..."
                    : string.Join(",", lastUsedSeeds);
                string modeSummary = runMode switch
                {
                    StrategyRunMode.Funnel => $"漏斗63(Top{Mathf.Min(FunnelTopTeamCount, currentResults.Count)}全测)",
                    StrategyRunMode.Full63 => "全63打法",
                    _ => "仅32打法"
                };
                SetProgressBar(1f, $"100% 完成  ·  总耗时 {FormatDuration(totalElapsed)}", ProgressDoneColor);
                if (statusText != null)
                    statusText.text = $"完成({modeSummary}): {currentResults.Count:N0} 队  |  共 {progress.CompletedSimulations:N0} 场  |  平均速度: {FormatSpeed(avgSimsPerSec)}  |  总耗时 {FormatDuration(totalElapsed)}  |  种子 [{seedSummary}]";
            }

            RefreshControlsState();
        }

        private IEnumerator RunStrategyPassCoroutine(
            List<List<UnitData>> passTeams,
            SimpleStrategyScope scope,
            EnumerationProgressState progress,
            Action<List<SimpleTeamBestResult>> onBatchResults,
            CancellationToken token)
        {
            int passTotalTeams = passTeams.Count;
            for (int offset = 0; offset < passTotalTeams; offset += ChunkTeamCount)
            {
                if (token.IsCancellationRequested)
                    yield break;

                int count = Mathf.Min(ChunkTeamCount, passTotalTeams - offset);
                var chunkTeams = passTeams.GetRange(offset, count);
                var request = BuildEnumerateRequest(chunkTeams, includeAllStrategies: false, scope);

                var task = activeSimulator.EnumerateSimpleStrategiesAsync(request, token);
                while (!task.IsCompleted)
                {
                    if (token.IsCancellationRequested)
                        yield break;

                    double now = progress.Stopwatch.Elapsed.TotalSeconds;
                    if (now - progress.LastUiTickSeconds >= 0.25d)
                    {
                        progress.LastUiTickSeconds = now;
                        lastProgressElapsedSeconds = now;
                        UpdateRunningProgressDisplay(progress, now);
                    }
                    yield return null;
                }

                if (token.IsCancellationRequested || task.IsCanceled)
                    yield break;

                if (task.IsFaulted)
                {
                    FailEnumeration(progress, task.Exception?.GetBaseException().Message ?? "未知错误");
                    yield break;
                }

                var response = task.Result;
                if (response == null || !response.Success)
                {
                    FailEnumeration(progress, response?.Message ?? "服务端返回失败状态。");
                    yield break;
                }

                progress.CompletedTeams += count;
                progress.CompletedSimulations += response.TotalSimulations;
                if (response.Results != null)
                    onBatchResults?.Invoke(response.Results);

                currentResults.Sort(CompareTeamResults);
                for (int i = 0; i < currentResults.Count; i++)
                    currentResults[i].Rank = i + 1;

                RefreshLeaderboard(resetScroll: false);

                double chunkNow = progress.Stopwatch.Elapsed.TotalSeconds;
                double chunkDt = Math.Max(0.001d, chunkNow - progress.LastChunkMarkSeconds);
                double chunkSimRate = response.TotalSimulations / chunkDt;
                progress.EmaSimsPerSec = progress.EmaSimsPerSec <= 0d
                    ? chunkSimRate
                    : (0.3d * chunkSimRate + 0.7d * progress.EmaSimsPerSec);
                progress.LastChunkMarkSeconds = chunkNow;
                progress.LastUiTickSeconds = chunkNow;

                lastProgressCompletedSimulations = progress.CompletedSimulations;
                lastProgressElapsedSeconds = chunkNow;

                if (progress.CompletedSimulations < progress.TotalTargetSimulations)
                {
                    UpdateRunningProgressDisplay(progress, chunkNow);
                }
            }
        }

        private void MergePassResults(
            List<SimpleTeamBestResult> batchResults,
            Dictionary<string, SimpleTeamBestResult> resultByTeamKey,
            bool markFull63)
        {
            if (batchResults == null)
                return;

            foreach (var item in batchResults)
            {
                if (item == null)
                    continue;

                string key = BuildTeamKey(item.FrontToBackUnitIds);
                if (markFull63 && !string.IsNullOrEmpty(key))
                    full63EvaluatedTeamKeys.Add(key);

                if (string.IsNullOrEmpty(key))
                {
                    currentResults.Add(item);
                    continue;
                }

                if (!resultByTeamKey.TryGetValue(key, out var existing))
                {
                    resultByTeamKey[key] = item;
                    currentResults.Add(item);
                    continue;
                }

                if (CompareTeamResults(item, existing) < 0)
                {
                    existing.BestStrategy = item.BestStrategy;
                    existing.BestIsAutoMode = item.BestIsAutoMode;
                    existing.BestSetToggles = item.BestSetToggles != null ? new List<bool>(item.BestSetToggles) : null;
                    existing.BestDamage = item.BestDamage;
                    existing.BestAverageDamage = item.BestAverageDamage;
                    existing.BestMinDamage = item.BestMinDamage;
                    existing.BestMaxDamage = item.BestMaxDamage;
                    existing.BestWinCount = item.BestWinCount;
                    existing.BestResult = item.BestResult;
                    existing.BestBackTimeSeconds = item.BestBackTimeSeconds;
                    existing.BestRemainingFrames = item.BestRemainingFrames;
                }
            }
        }

        private void FailEnumeration(EnumerationProgressState progress, string errMsg)
        {
            progress.Failed = true;
            progress.Stopwatch?.Stop();
            isEnumerating = false;
            DisposeActiveSimulator();
            if (statusText != null)
                statusText.text = $"穷举失败: {errMsg}";
            float curPct = progressFillRect != null ? progressFillRect.anchorMax.x : 0f;
            SetProgressBar(curPct, $"失败 ({curPct * 100f:F1}%)", ProgressFailedColor);
            RefreshControlsState();
            MainManager.Instance?.WindowMessage($"穷举过程中发生错误：\n{errMsg}");
        }

        private void UpdateRunningProgressDisplay(EnumerationProgressState progress, double elapsedSeconds)
        {
            if (progress.CompletedSimulations <= 0 || progress.EmaSimsPerSec <= 0d)
            {
                SetProgressBar(0f, $"0.0%  ·  {progress.StageLabel} 首组模拟中...", ProgressRunningColor);
                if (statusText != null)
                {
                    statusText.text =
                        $"[{progress.StageLabel}] 进度: {progress.CompletedTeams:N0}/{progress.TotalTeams:N0} 队  |  " +
                        $"场次: {progress.CompletedSimulations:N0}/{progress.TotalTargetSimulations:N0} (采样 {lastSampleCount} 次)  |  " +
                        $"已用 {FormatDuration(elapsedSeconds)}  |  预计剩余 计算中...";
                }
                return;
            }

            float pct = progress.TotalTargetSimulations > 0
                ? (float)((double)progress.CompletedSimulations / progress.TotalTargetSimulations)
                : 1f;
            long remainingSims = Math.Max(0L, progress.TotalTargetSimulations - progress.CompletedSimulations);
            double remainingAtChunk = remainingSims / progress.EmaSimsPerSec;
            double sinceChunk = Math.Max(0d, elapsedSeconds - progress.LastChunkMarkSeconds);
            double etaSeconds = remainingSims == 0L ? 0d : Math.Max(0d, remainingAtChunk - sinceChunk);
            double totalEstimatedSeconds = elapsedSeconds + etaSeconds;

            string etaLabel = remainingSims == 0L ? "即将完成" : FormatEta(etaSeconds);
            SetProgressBar(pct, $"{pct * 100f:F1}%  ·  {progress.StageLabel}  ·  预计剩余 {etaLabel}  (总计约 {FormatDuration(totalEstimatedSeconds)})", ProgressRunningColor);
            if (statusText != null)
            {
                statusText.text =
                    $"[{progress.StageLabel}] {progress.CompletedTeams:N0}/{progress.TotalTeams:N0} 队  |  " +
                    $"场次: {progress.CompletedSimulations:N0}/{progress.TotalTargetSimulations:N0}  |  " +
                    $"速度: {FormatSpeed(progress.EmaSimsPerSec)}  |  " +
                    $"已用 {FormatDuration(elapsedSeconds)}  |  " +
                    $"预计剩余 {etaLabel}";
            }
        }

        private static string FormatDuration(double totalSeconds)
        {
            if (totalSeconds < 0d || double.IsNaN(totalSeconds) || double.IsInfinity(totalSeconds))
                return "0.0s";
            if (totalSeconds < 60d)
                return $"{totalSeconds:F1}s";

            long rounded = (long)Math.Round(totalSeconds);
            long hours = rounded / 3600;
            long mins = (rounded % 3600) / 60;
            long secs = rounded % 60;
            return hours > 0
                ? $"{hours}h{mins:D2}m{secs:D2}s"
                : $"{mins}m{secs:D2}s";
        }

        private static string FormatEta(double etaSeconds)
        {
            if (etaSeconds <= 0.5d)
                return "<1s";
            return FormatDuration(etaSeconds);
        }

        private static string FormatSpeed(double simsPerSec)
        {
            if (simsPerSec < 0d || double.IsNaN(simsPerSec) || double.IsInfinity(simsPerSec))
                return "0 场/s";
            return simsPerSec < 10d
                ? $"{simsPerSec:F1} 场/s"
                : $"{simsPerSec:N0} 场/s";
        }

        private SimpleStrategyEnumerateRequest BuildEnumerateRequest(
            List<List<UnitData>> teamsUnits,
            bool includeAllStrategies,
            SimpleStrategyScope strategyScope)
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
                IncludeAllStrategies = includeAllStrategies,
                StrategyScope = strategyScope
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
                    pageSummaryText.text = $"共 {total:N0} 支队伍 · 当前显示 #{startIdx + 1}-#{endRank}（全胜高返秒优先，伤害降序）";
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
            ApplyRoundedSprite(bg, pillFillSprite, RowEvenColor);
            var border = AddBorderOverlay(rowObj.transform, pillBorderSprite, RowBorderColor);

            var rankText = CreateRankBadge(rowObj.transform, 2f, 46f, 36f, 24f, 13, out var rankBadgeBg, out var rankBadgeBorder);

            // 5 unit mini portraits + O/A badges container
            var slotsHost = CreateHorizontalRow("SlotsHost", rowObj.transform, 2f);
            PlaceRect(slotsHost.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(52f, 2f), new Vector2(-344f, -2f));
            slotsHost.childAlignment = TextAnchor.MiddleCenter;

            var view = new ResultRowView
            {
                Root = rowObj,
                Background = bg,
                Border = border,
                RankBadgeBg = rankBadgeBg,
                RankBadgeBorder = rankBadgeBorder,
                RankText = rankText
            };

            for (int i = 0; i < TeamSize; i++)
            {
                var slot = CreateSlotPortraitView(slotsHost.transform, showBadge: true, iconSize: 36f);
                EnsureLayoutElement(slot.Root, flexibleWidth: 1f, minHeight: 54f);
                view.Slots.Add(slot);
            }

            // Damage + return seconds
            var damageText = CreateText("Damage", rowObj.transform, "0", 14, TextAnchor.LowerRight, new Color(0.706f, 0.325f, 0.035f, 1f));
            PlaceRect(damageText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 1f), new Vector2(-340f, -1f), new Vector2(-210f, -5f));
            damageText.fontStyle = FontStyle.Bold;

            var subStatusText = CreateText("SubStatus", rowObj.transform, string.Empty, 11, TextAnchor.UpperRight, TextSecondaryColor);
            PlaceRect(subStatusText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-340f, 5f), new Vector2(-210f, -1f));

            // 5 crisp color-coded O/A strategy mini-chips
            CreateStrategyChipStrip(
                rowObj.transform,
                new Vector2(1f, 0.5f),
                new Vector2(1f, 0.5f),
                new Vector2(-203f, -14f),
                new Vector2(-115f, 14f),
                chipWidth: 14f,
                chipHeight: 20f,
                spacing: 2f,
                view.StrategyChips);

            var detailBtn = CreateRoundedButton("DetailBtn", rowObj.transform, "32打法", PrimaryBlueColor, Color.white, 11, null);
            PlaceRect(detailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-108f, -14f), new Vector2(-54f, 14f));
            var detailBtnLabel = detailBtn.GetComponentInChildren<Text>(true);
            detailBtnLabel.fontStyle = FontStyle.Bold;

            var applyBtn = CreateRoundedButton("ApplyBtn", rowObj.transform, "套用", PrimaryGreenColor, Color.white, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-50f, -14f), new Vector2(-4f, 14f));
            applyBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;

            view.DamageText = damageText;
            view.SubStatusText = subStatusText;
            view.DetailButton = detailBtn;
            view.DetailButtonLabel = detailBtnLabel;
            view.ApplyButton = applyBtn;
            return view;
        }

        private SlotPortraitView CreateSlotPortraitView(Transform parent, bool showBadge, float iconSize)
        {
            var slotObj = new GameObject("Slot", typeof(RectTransform));
            slotObj.transform.SetParent(parent, false);

            float half = iconSize * 0.5f;
            var frameObj = new GameObject("PortraitFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            frameObj.transform.SetParent(slotObj.transform, false);
            PlaceRect(frameObj.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-(half + 1f), -(iconSize + 2f)), new Vector2(half + 1f, 0f));
            var frameImg = frameObj.GetComponent<Image>();
            frameImg.color = new Color(0.835f, 0.871f, 0.925f, 1f);
            frameImg.raycastTarget = false;

            var iconBox = new GameObject("PortraitBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconBox.transform.SetParent(frameObj.transform, false);
            PlaceRect(iconBox.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));

            var portraitImg = iconBox.GetComponent<Image>();
            portraitImg.color = Color.white;
            portraitImg.raycastTarget = false;

            Image badgeBg = null;
            Text badgeText = null;
            if (showBadge)
            {
                var haloObj = new GameObject("OABadgeHalo", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                haloObj.transform.SetParent(frameObj.transform, false);
                PlaceRect(haloObj.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-15f, -1f), new Vector2(2f, 16f));
                var haloImg = haloObj.GetComponent<Image>();
                haloImg.sprite = circleFillSprite;
                haloImg.color = Color.white;
                haloImg.raycastTarget = false;

                var badgeObj = new GameObject("OABadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                badgeObj.transform.SetParent(haloObj.transform, false);
                PlaceRect(badgeObj.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1.5f, 1.5f), new Vector2(-1.5f, -1.5f));
                badgeBg = badgeObj.GetComponent<Image>();
                badgeBg.sprite = circleFillSprite;
                badgeBg.color = AutoBlueColor;
                badgeBg.raycastTarget = false;

                badgeText = CreateText("OA", badgeObj.transform, "A", 9, TextAnchor.MiddleCenter, Color.white);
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
            if (row.Border != null)
                row.Border.color = item.Rank == 1 ? Rank1BorderColor : RowBorderColor;

            ApplyRankStyle(row.RankBadgeBg, row.RankBadgeBorder, row.RankText, item.Rank);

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

                char modeChar = i < strategy.Length ? char.ToUpperInvariant(strategy[i]) : 'A';
                ResolveStrategyCharVisuals(modeChar, out var badgeColor, out _, out _, out _, out var badgeLabel);
                if (slot.ModeBadgeBg != null)
                    slot.ModeBadgeBg.color = badgeColor;
                if (slot.ModeBadgeText != null)
                    slot.ModeBadgeText.text = badgeLabel;
            }

            bool isWin = item.BestResult == Elements.eBattleResult.WIN && item.BestBackTimeSeconds > 0;
            row.DamageText.text = $"{item.BestDamage:N0}";
            row.DamageText.color = isWin
                ? new Color(0.02f, 0.45f, 0.75f, 1f)
                : new Color(0.69f, 0.33f, 0.03f, 1f);

            row.SubStatusText.text = isWin
                ? $"击杀 · 返{item.BestBackTimeSeconds}s"
                : (item.BestResult == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
            row.SubStatusText.color = isWin
                ? new Color(0.03f, 0.50f, 0.80f, 1f)
                : (item.BestResult == Elements.eBattleResult.LOSE ? DangerRedColor : TextSecondaryColor);

            BindStrategyChipStrip(row.StrategyChips, item.BestStrategy);

            bool isFull63 = IsTeamFull63Evaluated(item);
            if (row.DetailButtonLabel != null)
                row.DetailButtonLabel.text = isFull63 ? "63打法" : "32打法";

            row.DetailButton.onClick.RemoveAllListeners();
            row.DetailButton.onClick.AddListener(() => ShowStrategyDetails(item));

            bool bestIsAuto = SimpleStrategyHelper.IsAutoModeForStrategyCode(item.BestStrategy, item.BestIsAutoMode);
            row.ApplyButton.onClick.RemoveAllListeners();
            row.ApplyButton.onClick.AddListener(() => ApplyTeamResult(item.FrontToBackUnitIds, item.BestSetToggles, bestIsAuto, item.BestStrategy));
        }

        private void ShowStrategyDetails(SimpleTeamBestResult item)
        {
            if (item == null || isLoadingDetail)
                return;

            CancelDetailQuery();
            detailOverlay.SetActive(true);
            detailOverlay.transform.SetAsLastSibling();

            bool isFull63 = IsTeamFull63Evaluated(item);
            SimpleStrategyScope detailScope = isFull63 ? SimpleStrategyScope.Full63 : SimpleStrategyScope.AutoOn32;
            int stratCount = isFull63 ? 63 : 32;
            string teamNames = item.UnitNames != null ? string.Join(" / ", item.UnitNames) : string.Empty;
            detailTitleText.text = $"{stratCount} 打法明细：{teamNames}";
            detailStatusText.text = $"正在加载全部 {stratCount} 种打法明细（左->右对应 5号位->1号位，O=SET / A=AUTO / X=不开）...";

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
            detailCoroutine = StartCoroutine(RunDetailQueryCoroutine(teamUnits, item.FrontToBackUnitIds, detailScope, detailCts.Token));
        }

        private IEnumerator RunDetailQueryCoroutine(
            List<UnitData> teamUnits,
            List<int> frontToBackIds,
            SimpleStrategyScope detailScope,
            CancellationToken token)
        {
            detailSimulator = new RemoteSimulator();
            var request = BuildEnumerateRequest(new List<List<UnitData>> { teamUnits }, includeAllStrategies: true, detailScope);
            var task = detailSimulator.EnumerateSimpleStrategiesAsync(request, token);
            while (!task.IsCompleted)
                yield return null;

            DisposeDetailSimulator();
            isLoadingDetail = false;
            if (token.IsCancellationRequested || task.IsCanceled)
                yield break;

            int expectedCount = SimpleStrategyHelper.CountStrategies(teamUnits.Count, detailScope);
            if (task.IsFaulted || task.Result == null || !task.Result.Success || task.Result.Results == null || task.Result.Results.Count == 0)
            {
                string err = task.Exception?.GetBaseException().Message ?? task.Result?.Message ?? "查询失败";
                detailStatusText.text = $"加载 {expectedCount} 打法失败: {err}";
                yield break;
            }

            var outcomes = task.Result.Results[0].Strategies ?? new List<SimpleStrategyOutcome>();
            detailStatusText.text = $"共 {outcomes.Count} 种打法（5号位->1号位，O=SET 橙 / A=AUTO 蓝 / X=不开 灰；采样 {lastSampleCount} 次）";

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
                if (row.Border != null)
                    row.Border.color = i == 0 ? Rank1BorderColor : RowBorderColor;

                ApplyRankStyle(row.RankBadgeBg, row.RankBadgeBorder, row.RankText, i + 1);
                BindStrategyChipStrip(row.StrategyChips, outcome.Strategy);

                row.DamageText.text = $"{outcome.Damage:N0}";
                row.DamageText.color = outcome.Result == Elements.eBattleResult.WIN
                    ? new Color(0.02f, 0.45f, 0.75f, 1f)
                    : new Color(0.69f, 0.33f, 0.03f, 1f);
                row.StatusText.text = outcome.Result == Elements.eBattleResult.WIN
                    ? $"击杀 (返{outcome.BackTimeSeconds}s)"
                    : (outcome.Result == Elements.eBattleResult.LOSE ? "阵亡/失败" : "打满时限");
                row.StatusText.color = outcome.Result == Elements.eBattleResult.WIN
                    ? new Color(0.03f, 0.50f, 0.80f, 1f)
                    : (outcome.Result == Elements.eBattleResult.LOSE ? DangerRedColor : TextSecondaryColor);

                var capturedToggles = outcome.SetToggles;
                string capturedCode = outcome.Strategy;
                bool capturedIsAuto = SimpleStrategyHelper.IsAutoModeForStrategyCode(capturedCode, outcome.IsAutoMode);
                row.ApplyButton.onClick.RemoveAllListeners();
                row.ApplyButton.onClick.AddListener(() =>
                {
                    detailOverlay.SetActive(false);
                    ApplyTeamResult(frontToBackIds, capturedToggles, capturedIsAuto, capturedCode);
                });
            }

            if (detailScrollRect != null)
                detailScrollRect.verticalNormalizedPosition = 1f;
        }

        private DetailRowView CreateDetailRow(int index)
        {
            var rowObj = new GameObject($"DetailRow_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rowObj.transform.SetParent(detailListContent, false);
            rowObj.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
            EnsureLayoutElement(rowObj, minHeight: 34f, preferredHeight: 34f);

            var bg = rowObj.GetComponent<Image>();
            ApplyRoundedSprite(bg, pillFillSprite, RowEvenColor);
            var border = AddBorderOverlay(rowObj.transform, pillBorderSprite, RowBorderColor);

            var rank = CreateRankBadge(rowObj.transform, 4f, 56f, 38f, 22f, 12, out var rankBadgeBg, out var rankBadgeBorder);

            var view = new DetailRowView
            {
                Root = rowObj,
                Background = bg,
                Border = border,
                RankBadgeBg = rankBadgeBg,
                RankBadgeBorder = rankBadgeBorder,
                RankText = rank
            };

            CreateStrategyChipStrip(
                rowObj.transform,
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                new Vector2(74f, -13f),
                new Vector2(194f, 13f),
                chipWidth: 19f,
                chipHeight: 20f,
                spacing: 3f,
                view.StrategyChips);

            var dmg = CreateText("Damage", rowObj.transform, "0", 14, TextAnchor.MiddleRight, new Color(0.68f, 0.34f, 0.03f, 1f));
            PlaceRect(dmg.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(214f, 0f), new Vector2(-232f, 0f));
            dmg.fontStyle = FontStyle.Bold;

            var status = CreateText("Status", rowObj.transform, "打满时限", 12, TextAnchor.MiddleCenter, TextSecondaryColor);
            PlaceRect(status.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 0f), new Vector2(-84f, 0f));

            var applyBtn = CreateRoundedButton("Apply", rowObj.transform, "套用", PrimaryGreenColor, Color.white, 11, null);
            PlaceRect(applyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-76f, -12f), new Vector2(-8f, 12f));
            applyBtn.GetComponentInChildren<Text>(true).fontStyle = FontStyle.Bold;

            view.DamageText = dmg;
            view.StatusText = status;
            view.ApplyButton = applyBtn;
            return view;
        }

        private void ApplyTeamResult(List<int> frontToBackIds, List<bool> frontToBackSetToggles, bool isAutoMode, string strategyCode)
        {
            if (guildManager == null)
                return;

            var units = ResolveFrontToBackUnits(frontToBackIds);
            if (units.Count == 0)
            {
                MainManager.Instance?.WindowMessage("套用失败：找不到队伍角色数据。");
                return;
            }

            guildManager.ApplySimpleStrategyResult(
                units,
                frontToBackSetToggles,
                isAutoMode,
                lastLabyrinthSnapshot,
                lastBattleTime,
                playerName: strategyCode);
            ClosePanel();
            string autoLabel = isAutoMode ? "开AUTO" : "关AUTO";
            MainManager.Instance?.WindowMessage($"已套用队伍、简易打法及穷举设定：{strategyCode}（{autoLabel}，5号位->1号位，O=SET / A=AUTO / X=不开）");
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
            if (strategyModeButton != null)
                strategyModeButton.interactable = !isEnumerating;
            if (lockModeButton != null)
                lockModeButton.interactable = !isEnumerating;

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

        private static SimpleStrategyOutcome ToBestOutcome(SimpleTeamBestResult item)
        {
            return new SimpleStrategyOutcome
            {
                Strategy = item.BestStrategy,
                IsAutoMode = item.BestIsAutoMode,
                Damage = item.BestDamage,
                AverageDamage = item.BestAverageDamage,
                MinDamage = item.BestMinDamage,
                MaxDamage = item.BestMaxDamage,
                WinCount = item.BestWinCount,
                Result = item.BestResult,
                BackTimeSeconds = item.BestBackTimeSeconds,
                RemainingFrames = item.BestRemainingFrames
            };
        }

        private int CompareTeamResults(SimpleTeamBestResult left, SimpleTeamBestResult right)
        {
            var leftOutcome = ToBestOutcome(left);
            var rightOutcome = ToBestOutcome(right);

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

        private void EnsureProceduralSprites()
        {
            if (cardFillSprite == null)
                cardFillSprite = CreateRoundedRectSprite(48, radiusPx: 14f, borderPx: 0f, fillInside: true, ppu: 200f, borderPad: 16f);
            if (cardBorderSprite == null)
                cardBorderSprite = CreateRoundedRectSprite(48, radiusPx: 14f, borderPx: 2f, fillInside: false, ppu: 200f, borderPad: 16f);
            if (pillFillSprite == null)
                pillFillSprite = CreateRoundedRectSprite(40, radiusPx: 10f, borderPx: 0f, fillInside: true, ppu: 200f, borderPad: 12f);
            if (pillBorderSprite == null)
                pillBorderSprite = CreateRoundedRectSprite(40, radiusPx: 10f, borderPx: 2f, fillInside: false, ppu: 200f, borderPad: 12f);
            if (circleFillSprite == null)
                circleFillSprite = CreateCircleSprite(40, ppu: 200f);
        }

        private Sprite CreateRoundedRectSprite(int size, float radiusPx, float borderPx, bool fillInside, float ppu, float borderPad, bool roundTop = true, bool roundBottom = true)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var pixels = new Color32[size * size];
            float center = size * 0.5f;
            float half = size * 0.5f - 1f;

            for (int y = 0; y < size; y++)
            {
                float py = y + 0.5f;
                bool isTop = py >= center;
                float r = (isTop && roundTop) || (!isTop && roundBottom) ? radiusPx : 0f;
                float innerHalf = half - r;

                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float dx = Mathf.Abs(px - center) - innerHalf;
                    float dy = Mathf.Abs(py - center) - innerHalf;
                    float outDist = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f));
                    float sdf = outDist + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;

                    float outerAlpha = Mathf.Clamp01(0.5f - sdf);
                    float alpha = fillInside
                        ? outerAlpha
                        : Mathf.Min(outerAlpha, Mathf.Clamp01(sdf + borderPx + 0.5f));

                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            generatedAssets.Add(tex);

            var sprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                ppu,
                0,
                SpriteMeshType.FullRect,
                new Vector4(borderPad, borderPad, borderPad, borderPad));
            generatedAssets.Add(sprite);
            return sprite;
        }

        private Sprite CreateTopRoundedSprite(int size, float radiusPx, float ppu)
        {
            return CreateRoundedRectSprite(size, radiusPx, 0f, true, ppu, Mathf.Ceil(radiusPx) + 2f, roundTop: true, roundBottom: false);
        }

        private Sprite CreateCircleSprite(int size, float ppu)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var pixels = new Color32[size * size];
            float center = size * 0.5f;
            float radius = size * 0.5f - 1f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - center;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float sdf = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - sdf) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            generatedAssets.Add(tex);

            var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            generatedAssets.Add(sprite);
            return sprite;
        }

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

        private static Image AddBorderOverlay(Transform parent, Sprite borderSprite, Color color)
        {
            var borderGo = new GameObject("BorderOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            borderGo.transform.SetParent(parent, false);
            StretchFull(borderGo.GetComponent<RectTransform>());
            var img = borderGo.GetComponent<Image>();
            ApplyRoundedSprite(img, borderSprite, color);
            img.raycastTarget = false;
            var layoutElement = borderGo.AddComponent<LayoutElement>();
            layoutElement.ignoreLayout = true;
            return img;
        }

        private static Image FindBorderOverlay(Transform parent)
        {
            var t = parent != null ? parent.Find("BorderOverlay") : null;
            return t != null ? t.GetComponent<Image>() : null;
        }

        private void SetProgressBar(float normalized, string label, Color barColor)
        {
            float clamped = Mathf.Clamp01(normalized);
            if (progressFillRect != null)
                progressFillRect.anchorMax = new Vector2(clamped, 1f);
            if (progressFillImage != null)
            {
                progressFillImage.color = barColor;
                progressFillImage.gameObject.SetActive(clamped > 0.001f);
            }
            if (progressPercentText != null)
                progressPercentText.text = label;
        }

        private void CreateLegendChip(Transform parent, string letter, Color bgColor)
        {
            var chipObj = new GameObject($"Legend_{letter}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            chipObj.transform.SetParent(parent, false);
            chipObj.GetComponent<RectTransform>().sizeDelta = new Vector2(18f, 18f);
            var img = chipObj.GetComponent<Image>();
            ApplyRoundedSprite(img, pillFillSprite, bgColor);
            img.raycastTarget = false;

            var lbl = CreateText("Txt", chipObj.transform, letter, 11, TextAnchor.MiddleCenter, Color.white);
            StretchFull(lbl.rectTransform);
            lbl.fontStyle = FontStyle.Bold;
            lbl.raycastTarget = false;
        }

        private Text CreateRankBadge(Transform parent, float left, float right, float badgeWidth, float badgeHeight, int fontSize, out Image badgeBg, out Image badgeBorder)
        {
            var container = CreateRegion("RankCol", parent, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(left, 0f), new Vector2(right, 0f));

            var badgeObj = new GameObject("RankBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            badgeObj.transform.SetParent(container, false);
            var badgeRect = badgeObj.GetComponent<RectTransform>();
            badgeRect.anchorMin = new Vector2(0.5f, 0.5f);
            badgeRect.anchorMax = new Vector2(0.5f, 0.5f);
            badgeRect.sizeDelta = new Vector2(badgeWidth, badgeHeight);
            badgeBg = badgeObj.GetComponent<Image>();
            ApplyRoundedSprite(badgeBg, pillFillSprite, Color.clear);
            badgeBg.raycastTarget = false;

            badgeBorder = AddBorderOverlay(badgeObj.transform, pillBorderSprite, Color.clear);

            var rankText = CreateText("Rank", container, "#1", fontSize, TextAnchor.MiddleCenter, TextPrimaryColor);
            StretchFull(rankText.rectTransform);
            rankText.fontStyle = FontStyle.Bold;
            rankText.raycastTarget = false;
            return rankText;
        }

        private static void ApplyRankStyle(Image badgeBg, Image badgeBorder, Text rankText, int rank)
        {
            if (rankText != null)
                rankText.text = $"#{rank}";

            if (rank == 1)
            {
                if (badgeBg != null) badgeBg.color = new Color(1f, 0.922f, 0.710f, 1f);
                if (badgeBorder != null) badgeBorder.color = new Color(0.890f, 0.706f, 0.282f, 1f);
                if (rankText != null) rankText.color = new Color(0.620f, 0.325f, 0.008f, 1f);
            }
            else if (rank == 2)
            {
                if (badgeBg != null) badgeBg.color = new Color(0.902f, 0.941f, 0.988f, 1f);
                if (badgeBorder != null) badgeBorder.color = new Color(0.663f, 0.753f, 0.875f, 1f);
                if (rankText != null) rankText.color = new Color(0.169f, 0.357f, 0.612f, 1f);
            }
            else if (rank == 3)
            {
                if (badgeBg != null) badgeBg.color = new Color(0.969f, 0.910f, 0.847f, 1f);
                if (badgeBorder != null) badgeBorder.color = new Color(0.835f, 0.651f, 0.494f, 1f);
                if (rankText != null) rankText.color = new Color(0.557f, 0.298f, 0.122f, 1f);
            }
            else
            {
                if (badgeBg != null) badgeBg.color = Color.clear;
                if (badgeBorder != null) badgeBorder.color = Color.clear;
                if (rankText != null) rankText.color = TextPrimaryColor;
            }
        }

        private void CreateStrategyChipStrip(
            Transform parent,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax,
            float chipWidth,
            float chipHeight,
            float spacing,
            List<StrategyChipView> targetList)
        {
            var capsule = CreateRegion("StrategyChips", parent, anchorMin, anchorMax, offsetMin, offsetMax);
            ApplyRoundedSprite(capsule.gameObject.AddComponent<Image>(), pillFillSprite, SubtleSurfaceColor);
            AddBorderOverlay(capsule, pillBorderSprite, new Color(0.867f, 0.898f, 0.945f, 1f));

            var row = CreateHorizontalRow("ChipRow", capsule, spacing);
            StretchFull(row.GetComponent<RectTransform>());
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childControlWidth = false;
            row.childControlHeight = false;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = false;

            targetList.Clear();
            for (int i = 0; i < TeamSize; i++)
            {
                var chipObj = new GameObject($"Chip_{i}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                chipObj.transform.SetParent(row.transform, false);
                chipObj.GetComponent<RectTransform>().sizeDelta = new Vector2(chipWidth, chipHeight);
                var bg = chipObj.GetComponent<Image>();
                ApplyRoundedSprite(bg, pillFillSprite, AutoChipBgColor);
                bg.raycastTarget = false;

                var border = AddBorderOverlay(chipObj.transform, pillBorderSprite, AutoChipBorderColor);

                var label = CreateText("Txt", chipObj.transform, "A", 11, TextAnchor.MiddleCenter, AutoChipTextColor);
                StretchFull(label.rectTransform);
                label.fontStyle = FontStyle.Bold;
                label.raycastTarget = false;

                targetList.Add(new StrategyChipView
                {
                    Background = bg,
                    Border = border,
                    Label = label
                });
            }
        }

        private static void ResolveStrategyCharVisuals(
            char ch,
            out Color badgeColor,
            out Color chipBg,
            out Color chipBorder,
            out Color chipText,
            out string label)
        {
            switch (char.ToUpperInvariant(ch))
            {
                case 'O':
                    badgeColor = SetOrangeColor;
                    chipBg = SetChipBgColor;
                    chipBorder = SetChipBorderColor;
                    chipText = SetChipTextColor;
                    label = "O";
                    break;
                case 'X':
                    badgeColor = DisabledXColor;
                    chipBg = XChipBgColor;
                    chipBorder = XChipBorderColor;
                    chipText = XChipTextColor;
                    label = "X";
                    break;
                default:
                    badgeColor = AutoBlueColor;
                    chipBg = AutoChipBgColor;
                    chipBorder = AutoChipBorderColor;
                    chipText = AutoChipTextColor;
                    label = "A";
                    break;
            }
        }

        private static void BindStrategyChipStrip(List<StrategyChipView> chips, string strategyCode)
        {
            if (chips == null)
                return;

            string code = strategyCode ?? string.Empty;
            for (int i = 0; i < chips.Count; i++)
            {
                var chip = chips[i];
                char ch = i < code.Length ? code[i] : 'A';
                ResolveStrategyCharVisuals(ch, out _, out var chipBg, out var chipBorder, out var chipText, out var label);
                if (chip.Background != null)
                    chip.Background.color = chipBg;
                if (chip.Border != null)
                    chip.Border.color = chipBorder;
                if (chip.Label != null)
                {
                    chip.Label.text = label;
                    chip.Label.color = chipText;
                }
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

        private static void EnsureLayoutElement(GameObject go, float minWidth = -1f, float minHeight = -1f, float flexibleWidth = -1f, float preferredWidth = -1f, float preferredHeight = -1f)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (minWidth >= 0f)
                le.minWidth = minWidth;
            if (minHeight >= 0f)
                le.minHeight = minHeight;
            if (flexibleWidth >= 0f)
                le.flexibleWidth = flexibleWidth;
            if (preferredWidth >= 0f)
                le.preferredWidth = preferredWidth;
            if (preferredHeight >= 0f)
                le.preferredHeight = preferredHeight;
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

        private Button CreateRoundedButton(string name, Transform parent, string label, Color bgColor, Color textColor, int fontSize, UnityEngine.Events.UnityAction onClick, Color? borderColor = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            ApplyRoundedSprite(image, pillFillSprite, bgColor);

            if (borderColor.HasValue)
                AddBorderOverlay(go.transform, pillBorderSprite, borderColor.Value);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.94f, 0.96f, 0.99f, 1f);
            colors.pressedColor = new Color(0.84f, 0.87f, 0.92f, 1f);
            colors.disabledColor = new Color(0.86f, 0.88f, 0.91f, 0.55f);
            button.colors = colors;
            if (onClick != null)
                button.onClick.AddListener(onClick);

            if (label != null)
            {
                var text = CreateText("Label", go.transform, label, fontSize, TextAnchor.MiddleCenter, textColor);
                StretchFull(text.rectTransform);
                text.raycastTarget = false;
            }
            return button;
        }

        private Button CreateIconLabelButton(string name, Transform parent, string label, Sprite icon, Color bgColor, Color textColor, int fontSize, out Text textComp, out Image borderOverlay, UnityEngine.Events.UnityAction onClick)
        {
            var button = CreateRoundedButton(name, parent, null, bgColor, textColor, fontSize, onClick, ControlBorderColor);
            borderOverlay = FindBorderOverlay(button.transform);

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
                textComp.rectTransform.sizeDelta = new Vector2(14f, 20f);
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
            ApplyRoundedSprite(bg, pillFillSprite, Color.white);
            AddBorderOverlay(go.transform, pillBorderSprite, ControlBorderColor);

            var placeholder = CreateText("Placeholder", go.transform, placeholderText, fontSize, TextAnchor.MiddleLeft, TextMutedColor);
            PlaceRect(placeholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(9f, 2f), new Vector2(-9f, -2f));
            placeholder.supportRichText = false;

            var textComp = CreateText("Text", go.transform, string.Empty, fontSize, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(textComp.rectTransform, Vector2.zero, Vector2.one, new Vector2(9f, 2f), new Vector2(-9f, -2f));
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
            fixedSeedBoxBg = bgObj.GetComponent<Image>();
            ApplyRoundedSprite(fixedSeedBoxBg, pillFillSprite, initialValue ? PrimaryBlueColor : Color.white);
            fixedSeedBoxBorder = AddBorderOverlay(bgObj.transform, pillBorderSprite, initialValue ? PrimaryBlueColor : ControlBorderColor);

            var checkText = CreateText("Checkmark", bgObj.transform, "✓", 12, TextAnchor.MiddleCenter, Color.white);
            StretchFull(checkText.rectTransform);
            checkText.fontStyle = FontStyle.Bold;
            checkText.raycastTarget = false;

            var lbl = CreateText("Label", go.transform, label, 12, TextAnchor.MiddleLeft, TextPrimaryColor);
            PlaceRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(25f, 0f), Vector2.zero);

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = fixedSeedBoxBg;
            toggle.graphic = checkText;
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
            ApplyRoundedSprite(scrollBg, cardFillSprite, bgColor);
            AddBorderOverlay(scrollGo.transform, cardBorderSprite, CardBorderColor);

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = viewportGo.GetComponent<RectTransform>();
            PlaceRect(viewportRect, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-13f, 0f));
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

            // Clean slim vertical scrollbar
            var sbGo = new GameObject("Scrollbar Vertical", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Scrollbar));
            sbGo.transform.SetParent(scrollGo.transform, false);
            var sbRect = sbGo.GetComponent<RectTransform>();
            PlaceRect(sbRect, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-11f, 3f), new Vector2(-2f, -3f));
            ApplyRoundedSprite(sbGo.GetComponent<Image>(), pillFillSprite, new Color(0.886f, 0.914f, 0.957f, 1f));

            var slidingArea = new GameObject("Sliding Area", typeof(RectTransform));
            slidingArea.transform.SetParent(sbGo.transform, false);
            PlaceRect(slidingArea.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1f, 2f), new Vector2(-1f, -2f));

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            handleGo.transform.SetParent(slidingArea.transform, false);
            var handleRect = handleGo.GetComponent<RectTransform>();
            StretchFull(handleRect);
            var handleImg = handleGo.GetComponent<Image>();
            ApplyRoundedSprite(handleImg, pillFillSprite, new Color(0.678f, 0.745f, 0.847f, 1f));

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
