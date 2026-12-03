using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using PCRCaculator;
using PCRCaculator.Guild;

namespace Elements.Battle
{
    public enum SimpleStrategyScope
    {
        AutoOn32 = 0,
        AutoOff31 = 1,
        Full63 = 2
    }

    public readonly struct SimpleStrategySpec
    {
        public SimpleStrategySpec(bool isAutoMode, List<bool> setToggles, string strategyCode)
        {
            IsAutoMode = isAutoMode;
            SetToggles = setToggles;
            StrategyCode = strategyCode;
        }

        public bool IsAutoMode { get; }
        public List<bool> SetToggles { get; }
        public string StrategyCode { get; }
    }

    [Serializable]
    public class SimpleStrategyEnumerateRequest
    {
        public List<int> Roster { get; set; }
        public List<PCRCaculator.UnitData> RosterUnits { get; set; }
        public List<List<int>> Teams { get; set; }
        public List<List<PCRCaculator.UnitData>> TeamsUnits { get; set; }
        public int TeamSize { get; set; } = 5;
        public bool ToMaxUnitAttr { get; set; } = true;

        public List<int> GuildEnemyList { get; set; }
        public List<PCRCaculator.UnitData> EnemyList { get; set; }
        public bool IsGuildBattle { get; set; } = true;
        public int BattleTime { get; set; } = 90;
        public int WaveGroupId { get; set; } = 0;
        public bool IsTalentQuest { get; set; } = false;

        public Dictionary<int, int> TalentSkillLevels { get; set; }
        public Dictionary<int, int> TalentSkillNodeLevels { get; set; }
        public Dictionary<int, int> MasterSkillNodeLevels { get; set; }
        [JsonConverter(typeof(RoleMasteryJsonConverter))]
        public Dictionary<int, (int slotLevel, int enhanceLevel)> RoleMastery { get; set; }

        public Dictionary<int, int> EnemyTalentSkillLevels { get; set; }
        public Dictionary<int, int> EnemyTalentSkillNodeLevels { get; set; }
        public Dictionary<int, int> EnemyMasterSkillNodeLevels { get; set; }
        [JsonConverter(typeof(RoleMasteryJsonConverter))]
        public Dictionary<int, (int slotLevel, int enhanceLevel)> EnemyRoleMastery { get; set; }

        public List<int> LabyrinthEnhancedNodeIds { get; set; } = new List<int>();
        public List<int> LabyrinthRelicIds { get; set; } = new List<int>();
        public List<int> LabyrinthOwnedUnitIds { get; set; } = new List<int>();
        public int? LabyrinthOwnedUnitsCount { get; set; }
        public Dictionary<int, int> LabyrinthOwnedUnitRoleCounts { get; set; }
        public Dictionary<int, int> LabyrinthOwnedUnitTalentCounts { get; set; }
        public int LabyrinthAlphaRupee { get; set; }
        public int LabyrinthQuestId { get; set; }
        public int LabyrinthDifficulty { get; set; }

        public GuildRandomData Settings { get; set; } = new GuildRandomData();
        public int SampleCount { get; set; } = 1;
        public List<int> Seeds { get; set; }
        public bool IncludeAllStrategies { get; set; } = false;
        public SimpleStrategyScope StrategyScope { get; set; } = SimpleStrategyScope.AutoOn32;
        public int? MaxCombinations { get; set; }
        public int? TeamOffset { get; set; }
        public int? TeamLimit { get; set; }
    }

    [Serializable]
    public class SimpleStrategyOutcome
    {
        public string Strategy { get; set; }
        public bool IsAutoMode { get; set; } = true;
        public List<bool> SetToggles { get; set; }
        public long Damage { get; set; }
        public double AverageDamage { get; set; }
        public long MinDamage { get; set; }
        public long MaxDamage { get; set; }
        public int WinCount { get; set; }
        public eBattleResult Result { get; set; }
        public int BackTimeSeconds { get; set; }
        public double RemainingFrames { get; set; }
    }

    [Serializable]
    public class SimpleTeamBestResult
    {
        public int Rank { get; set; }
        /// <summary>Unit IDs in display order (5->1, back-to-front / left-to-right), matching BestStrategy characters.</summary>
        public List<int> UnitIds { get; set; }
        /// <summary>Unit names in display order (5->1, back-to-front / left-to-right), matching BestStrategy characters.</summary>
        public List<string> UnitNames { get; set; }
        /// <summary>Unit IDs in battle slot order (1->5, front-to-back), matching BestSetToggles indices.</summary>
        public List<int> FrontToBackUnitIds { get; set; }
        public string BestStrategy { get; set; }
        public bool BestIsAutoMode { get; set; } = true;
        public List<bool> BestSetToggles { get; set; }
        public long BestDamage { get; set; }
        public double BestAverageDamage { get; set; }
        public long BestMinDamage { get; set; }
        public long BestMaxDamage { get; set; }
        public int BestWinCount { get; set; }
        public eBattleResult BestResult { get; set; }
        public int BestBackTimeSeconds { get; set; }
        public double BestRemainingFrames { get; set; }
        public List<SimpleStrategyOutcome> Strategies { get; set; }
    }

    [Serializable]
    public class SimpleStrategyEnumerateResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public int TotalTeams { get; set; }
        public int TotalCombinations { get; set; }
        public int TotalSimulations { get; set; }
        public int SampleCount { get; set; }
        public List<int> UsedSeeds { get; set; }
        public long ElapsedMilliseconds { get; set; }
        public List<SimpleTeamBestResult> Results { get; set; }
    }

    /// <summary>
    /// Combinatorial team generation, O/A SET/AUTO mapping, default team enhancement resolution,
    /// and outcome ranking shared between PCRCalculatorServer and the Unity client.
    /// </summary>
    public static class SimpleStrategyHelper
    {
        public const int DefaultTeamSize = 5;
        public const int TalentElementCount = 5;

        public static long CountCombinations(int n, int k)
        {
            if (k < 0 || k > n)
                return 0;
            if (k == 0 || k == n)
                return 1;
            if (k > n - k)
                k = n - k;

            long result = 1;
            for (int i = 1; i <= k; i++)
            {
                try
                {
                    checked
                    {
                        result = result * (n - k + i) / i;
                    }
                }
                catch (OverflowException)
                {
                    return long.MaxValue;
                }
            }
            return result;
        }

        public static List<List<T>> GenerateCombinations<T>(IReadOnlyList<T> items, int teamSize)
        {
            var results = new List<List<T>>();
            if (items == null || teamSize <= 0 || teamSize > items.Count)
                return results;

            var buffer = new T[teamSize];
            void Recurse(int startIndex, int depth)
            {
                if (depth == teamSize)
                {
                    results.Add(new List<T>(buffer));
                    return;
                }

                int maxStart = items.Count - (teamSize - depth);
                for (int i = startIndex; i <= maxStart; i++)
                {
                    buffer[depth] = items[i];
                    Recurse(i + 1, depth + 1);
                }
            }

            Recurse(0, 0);
            return results;
        }

        /// <summary>
        /// Builds front-to-back (slot 0..teamSize-1 = 1..5) SetToggles from a strategy bitmask.
        /// </summary>
        public static List<bool> BuildSetToggles(int strategyMask, int teamSize)
        {
            var toggles = new List<bool>(teamSize);
            for (int slot = 0; slot < teamSize; slot++)
            {
                toggles.Add(((strategyMask >> slot) & 1) != 0);
            }
            return toggles;
        }

        /// <summary>
        /// Formats front-to-back SetToggles into a left-to-right display string (5->1: backmost to frontmost),
        /// using 'O' for SET, 'A' for AUTO (isAutoMode=true), and 'X' for UB disabled (isAutoMode=false).
        /// </summary>
        public static string FormatStrategyCode(IReadOnlyList<bool> frontToBackSetToggles)
        {
            return FormatStrategyCode(frontToBackSetToggles, isAutoMode: true);
        }

        public static string FormatStrategyCode(IReadOnlyList<bool> frontToBackSetToggles, bool isAutoMode)
        {
            if (frontToBackSetToggles == null || frontToBackSetToggles.Count == 0)
                return string.Empty;

            char offChar = isAutoMode ? 'A' : 'X';
            var chars = new char[frontToBackSetToggles.Count];
            for (int i = 0; i < frontToBackSetToggles.Count; i++)
            {
                bool isSet = frontToBackSetToggles[frontToBackSetToggles.Count - 1 - i];
                chars[i] = isSet ? 'O' : offChar;
            }
            return new string(chars);
        }

        public static bool TryParseStrategyCode(string strategyCode, int expectedLength, out List<bool> frontToBackSetToggles)
        {
            return TryParseStrategyCode(strategyCode, expectedLength, out frontToBackSetToggles, out _);
        }

        public static bool TryParseStrategyCode(
            string strategyCode,
            int expectedLength,
            out List<bool> frontToBackSetToggles,
            out bool isAutoMode)
        {
            frontToBackSetToggles = null;
            isAutoMode = true;
            if (string.IsNullOrEmpty(strategyCode) || strategyCode.Length != expectedLength)
                return false;

            bool hasAuto = false;
            bool hasDisabled = false;
            var result = new List<bool>(expectedLength);
            for (int slot = 0; slot < expectedLength; slot++)
            {
                char ch = char.ToUpperInvariant(strategyCode[expectedLength - 1 - slot]);
                if (ch == 'O')
                {
                    result.Add(true);
                }
                else if (ch == 'A')
                {
                    hasAuto = true;
                    result.Add(false);
                }
                else if (ch == 'X')
                {
                    hasDisabled = true;
                    result.Add(false);
                }
                else
                {
                    return false;
                }
            }

            if (hasAuto && hasDisabled)
                return false;

            isAutoMode = !hasDisabled;
            frontToBackSetToggles = result;
            return true;
        }

        public static bool IsAutoModeForStrategyCode(string strategyCode, bool fallback = true)
        {
            if (string.IsNullOrEmpty(strategyCode))
                return fallback;

            bool hasAuto = false;
            bool hasDisabled = false;
            for (int i = 0; i < strategyCode.Length; i++)
            {
                char ch = char.ToUpperInvariant(strategyCode[i]);
                if (ch == 'X')
                    hasDisabled = true;
                else if (ch == 'A')
                    hasAuto = true;
            }

            if (hasDisabled)
                return false;
            if (hasAuto)
                return true;
            return fallback;
        }

        public static int CountStrategies(int teamSize, SimpleStrategyScope scope)
        {
            if (teamSize <= 0)
                return 0;

            int autoOnCount = 1 << teamSize;
            return scope switch
            {
                SimpleStrategyScope.AutoOn32 => autoOnCount,
                SimpleStrategyScope.AutoOff31 => autoOnCount - 1,
                SimpleStrategyScope.Full63 => autoOnCount + (autoOnCount - 1),
                _ => autoOnCount
            };
        }

        public static List<SimpleStrategySpec> BuildStrategySpecs(int teamSize, SimpleStrategyScope scope)
        {
            if (teamSize <= 0)
                return new List<SimpleStrategySpec>();

            int fullCount = 1 << teamSize;
            var specs = new List<SimpleStrategySpec>(CountStrategies(teamSize, scope));

            if (scope == SimpleStrategyScope.AutoOn32 || scope == SimpleStrategyScope.Full63)
            {
                for (int mask = 0; mask < fullCount; mask++)
                {
                    var toggles = BuildSetToggles(mask, teamSize);
                    specs.Add(new SimpleStrategySpec(true, toggles, FormatStrategyCode(toggles, isAutoMode: true)));
                }
            }

            if (scope == SimpleStrategyScope.AutoOff31 || scope == SimpleStrategyScope.Full63)
            {
                // All-SET ('OOOOO') behaves identically regardless of global AUTO, so omit mask == fullCount - 1.
                int autoOffLimit = fullCount - 1;
                for (int mask = 0; mask < autoOffLimit; mask++)
                {
                    var toggles = BuildSetToggles(mask, teamSize);
                    specs.Add(new SimpleStrategySpec(false, toggles, FormatStrategyCode(toggles, isAutoMode: false)));
                }
            }

            return specs;
        }

        public static List<PCRCaculator.UnitData> SortTeamFrontToBack(
            IEnumerable<PCRCaculator.UnitData> units,
            IReadOnlyDictionary<int, UnitRarityData> unitRarityDic)
        {
            return (units ?? Enumerable.Empty<PCRCaculator.UnitData>())
                .OrderBy(u => unitRarityDic != null && unitRarityDic.TryGetValue(u.unitId, out var rarity) && rarity?.detailData != null
                    ? rarity.detailData.searchAreaWidth
                    : int.MaxValue)
                .ThenBy(u => u.unitId)
                .ToList();
        }

        public static List<int> SortUnitIdsFrontToBack(
            IEnumerable<int> unitIds,
            IReadOnlyDictionary<int, UnitRarityData> unitRarityDic)
        {
            return (unitIds ?? Enumerable.Empty<int>())
                .OrderBy(id => unitRarityDic != null && unitRarityDic.TryGetValue(id, out var rarity) && rarity?.detailData != null
                    ? rarity.detailData.searchAreaWidth
                    : int.MaxValue)
                .ThenBy(id => id)
                .ToList();
        }

        public static List<int> ResolveSeeds(GuildRandomData settings, int sampleCount, IReadOnlyList<int> explicitSeeds = null)
        {
            int count = Math.Max(1, sampleCount);
            if (explicitSeeds != null && explicitSeeds.Count > 0)
            {
                var explicitList = explicitSeeds.Take(count).ToList();
                var fallbackRng = new System.Random(explicitList[explicitList.Count - 1]);
                while (explicitList.Count < count)
                {
                    int candidate = fallbackRng.Next();
                    if (!explicitList.Contains(candidate))
                        explicitList.Add(candidate);
                }
                return explicitList;
            }

            bool useFixed = settings?.UseFixedRandomSeed ?? true;
            int baseSeed = settings?.RandomSeed ?? 666;
            var seeds = new List<int>(count);
            var rng = useFixed ? new System.Random(baseSeed) : new System.Random();
            if (useFixed)
            {
                seeds.Add(baseSeed);
            }

            while (seeds.Count < count)
            {
                int seed = rng.Next();
                if (!seeds.Contains(seed))
                    seeds.Add(seed);
            }
            return seeds;
        }

        public static int CompareOutcomes(SimpleStrategyOutcome left, SimpleStrategyOutcome right, int sampleCount)
        {
            if (ReferenceEquals(left, right))
                return 0;
            if (left == null)
                return 1;
            if (right == null)
                return -1;

            int effectiveSamples = Math.Max(1, sampleCount);
            bool leftAllWin = left.WinCount >= effectiveSamples;
            bool rightAllWin = right.WinCount >= effectiveSamples;
            if (leftAllWin != rightAllWin)
                return leftAllWin ? -1 : 1;

            if (leftAllWin && rightAllWin)
            {
                int frameCmp = right.RemainingFrames.CompareTo(left.RemainingFrames);
                if (frameCmp != 0)
                    return frameCmp;
            }

            int dmgCmp = right.AverageDamage.CompareTo(left.AverageDamage);
            if (dmgCmp != 0)
                return dmgCmp;

            int winCmp = right.WinCount.CompareTo(left.WinCount);
            if (winCmp != 0)
                return winCmp;

            int remCmp = right.RemainingFrames.CompareTo(left.RemainingFrames);
            if (remCmp != 0)
                return remCmp;

            int minCmp = right.MinDamage.CompareTo(left.MinDamage);
            if (minCmp != 0)
                return minCmp;

            return string.CompareOrdinal(left.Strategy, right.Strategy);
        }

        public static bool HasConfiguredTeamEnhance(PlayerSetting setting)
        {
            if (setting == null)
                return false;

            return (setting.talentLevel != null && setting.talentLevel.Values.Any(v => v > 0))
                || (setting.talentSkill != null && setting.talentSkill.Values.Any(v => v > 0))
                || (setting.teamSkill != null && setting.teamSkill.Values.Any(v => v > 0))
                || (setting.roleMastery != null && setting.roleMastery.Values.Any(v => v.slotLevel > 0 || v.enhanceLevel > 0));
        }

        public static bool HasConfiguredTeamEnhance(TeamEnhanceConfiguration config)
        {
            if (config == null)
                return false;

            return (config.talentLevel != null && config.talentLevel.Values.Any(v => v > 0))
                || (config.talentSkill != null && config.talentSkill.Values.Any(v => v > 0))
                || (config.teamSkill != null && config.teamSkill.Values.Any(v => v > 0))
                || (config.roleMastery != null && config.roleMastery.Values.Any(v => v.slotLevel > 0 || v.enhanceLevel > 0));
        }

        public static Dictionary<int, int> NormalizeTalentLevels(IDictionary<int, int> source)
        {
            var normalized = new Dictionary<int, int>(TalentElementCount);
            for (int i = 1; i <= TalentElementCount; i++)
            {
                normalized[i] = source != null && source.TryGetValue(i, out int level) ? Math.Max(0, level) : 0;
            }
            return normalized;
        }

        /// <summary>
        /// Resolves attribute enhancement dictionaries with explicit override -> global PlayerSetting -> current group -> zeros.
        /// Always returns non-null dictionaries with normalized 1..5 keys in TalentSkillLevels to avoid thread-static bleed.
        /// </summary>
        public static TeamEnhanceConfiguration ResolveTeamEnhance(
            Dictionary<int, int> explicitTalentLevel,
            Dictionary<int, int> explicitTalentSkill,
            Dictionary<int, int> explicitTeamSkill,
            Dictionary<int, (int slotLevel, int enhanceLevel)> explicitRoleMastery,
            PlayerSetting globalSetting,
            TeamEnhanceConfiguration currentGroupConfig,
            out string sourceLabel)
        {
            bool hasExplicit = explicitTalentLevel != null
                || explicitTalentSkill != null
                || explicitTeamSkill != null
                || explicitRoleMastery != null;

            if (hasExplicit)
            {
                sourceLabel = "自定义";
                return new TeamEnhanceConfiguration
                {
                    talentLevel = NormalizeTalentLevels(explicitTalentLevel),
                    talentSkill = explicitTalentSkill != null ? new Dictionary<int, int>(explicitTalentSkill) : new Dictionary<int, int>(),
                    teamSkill = explicitTeamSkill != null ? new Dictionary<int, int>(explicitTeamSkill) : new Dictionary<int, int>(),
                    roleMastery = explicitRoleMastery != null
                        ? new Dictionary<int, (int slotLevel, int enhanceLevel)>(explicitRoleMastery)
                        : new Dictionary<int, (int slotLevel, int enhanceLevel)>(),
                };
            }

            if (HasConfiguredTeamEnhance(globalSetting))
            {
                sourceLabel = "全局配置";
                return new TeamEnhanceConfiguration
                {
                    talentLevel = NormalizeTalentLevels(globalSetting.talentLevel),
                    talentSkill = globalSetting.talentSkill != null ? new Dictionary<int, int>(globalSetting.talentSkill) : new Dictionary<int, int>(),
                    teamSkill = globalSetting.teamSkill != null ? new Dictionary<int, int>(globalSetting.teamSkill) : new Dictionary<int, int>(),
                    roleMastery = globalSetting.roleMastery != null
                        ? new Dictionary<int, (int slotLevel, int enhanceLevel)>(globalSetting.roleMastery)
                        : new Dictionary<int, (int slotLevel, int enhanceLevel)>(),
                };
            }

            if (HasConfiguredTeamEnhance(currentGroupConfig))
            {
                sourceLabel = "当前队伍配置";
                return new TeamEnhanceConfiguration
                {
                    talentLevel = NormalizeTalentLevels(currentGroupConfig.talentLevel),
                    talentSkill = currentGroupConfig.talentSkill != null ? new Dictionary<int, int>(currentGroupConfig.talentSkill) : new Dictionary<int, int>(),
                    teamSkill = currentGroupConfig.teamSkill != null ? new Dictionary<int, int>(currentGroupConfig.teamSkill) : new Dictionary<int, int>(),
                    roleMastery = currentGroupConfig.roleMastery != null
                        ? new Dictionary<int, (int slotLevel, int enhanceLevel)>(currentGroupConfig.roleMastery)
                        : new Dictionary<int, (int slotLevel, int enhanceLevel)>(),
                };
            }

            sourceLabel = "默认(未配置)";
            return new TeamEnhanceConfiguration
            {
                talentLevel = NormalizeTalentLevels(null),
                talentSkill = new Dictionary<int, int>(),
                teamSkill = new Dictionary<int, int>(),
                roleMastery = new Dictionary<int, (int slotLevel, int enhanceLevel)>(),
            };
        }

        public static string GetDisplayUnitName(int unitId)
        {
            var mm = MainManager.Instance;
            if (mm == null)
                return unitId.ToString();

            var nick = mm.GetUnitNickName(unitId);
            if (!string.IsNullOrWhiteSpace(nick) && nick != "???")
                return nick;

            if (mm.UnitName_cn != null && mm.UnitName_cn.TryGetValue(unitId, out var cnName) && !string.IsNullOrWhiteSpace(cnName))
                return cnName;

            if (mm.UnitRarityDic != null && mm.UnitRarityDic.TryGetValue(unitId, out var rarityData) && !string.IsNullOrWhiteSpace(rarityData?.unitName))
                return rarityData.unitName;

            return unitId.ToString();
        }
    }
}
