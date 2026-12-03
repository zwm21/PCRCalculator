using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Elements;
using Elements.Battle;
using Microsoft.AspNetCore.Mvc;
using PCRCaculator;
using PCRCaculator.Guild;
using UnityEngine;

namespace PCRCalculatorServer
{
    [ApiController]
    public sealed class GuildEnumerateController : ControllerBase
    {
        private const int DefaultMaxCombinations = 5000;
        private const int MaxSupportedTeamSize = 5;

        private readonly struct SampleResult
        {
            public bool Success { get; init; }
            public string ErrorMessage { get; init; }
            public long Damage { get; init; }
            public eBattleResult Result { get; init; }
            public int BattleFrames { get; init; }
        }

        [HttpPost("/guild/enumerate")]
        public async Task<ActionResult<SimpleStrategyEnumerateResponse>> Enumerate(
            SimpleStrategyEnumerateRequest request,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var controller = ApiController.SharedController;

            if (MainManager.Instance == null || !MainManager.Instance.LoadFinished)
            {
                return StatusCode(503, new { message = "服务端数据尚未加载完成，请稍后重试。" });
            }

            if (request == null)
            {
                return BadRequest(new { message = "请求体不能为空。" });
            }

            int teamSize = request.TeamSize <= 0 ? SimpleStrategyHelper.DefaultTeamSize : request.TeamSize;
            if (teamSize < 1 || teamSize > MaxSupportedTeamSize)
            {
                return BadRequest(new { message = $"TeamSize 必须在 1 到 {MaxSupportedTeamSize} 之间。" });
            }

            int sampleCount = request.SampleCount <= 0 ? 1 : request.SampleCount;
            if (sampleCount > 200)
            {
                return BadRequest(new { message = "SampleCount 不能超过 200。" });
            }

            if (!Enum.IsDefined(typeof(SimpleStrategyScope), request.StrategyScope))
            {
                return BadRequest(new { message = "StrategyScope 无效，仅支持 0(AutoOn32)、1(AutoOff31)、2(Full63)。" });
            }

            if (!TryValidateEnemies(request, out string enemyError))
            {
                return BadRequest(new { message = enemyError });
            }

            if (!TryResolveTeams(request, teamSize, out var teams, out int totalCombinations, out string teamError))
            {
                return BadRequest(new { message = teamError });
            }

            if (teams.Count == 0)
            {
                return Ok(new SimpleStrategyEnumerateResponse
                {
                    Success = true,
                    Message = "无可模拟队伍组合。",
                    TotalTeams = 0,
                    TotalCombinations = totalCombinations,
                    TotalSimulations = 0,
                    SampleCount = sampleCount,
                    UsedSeeds = SimpleStrategyHelper.ResolveSeeds(request.Settings, sampleCount, request.Seeds),
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                    Results = new List<SimpleTeamBestResult>()
                });
            }

            var teamEnhance = SimpleStrategyHelper.ResolveTeamEnhance(
                request.TalentSkillLevels,
                request.TalentSkillNodeLevels,
                request.MasterSkillNodeLevels,
                request.RoleMastery,
                MainManager.Instance.PlayerSetting,
                null,
                out _);

            var usedSeeds = SimpleStrategyHelper.ResolveSeeds(request.Settings, sampleCount, request.Seeds);
            int battleTime = request.BattleTime > 0 ? request.BattleTime : 90;
            int maxFrames = Math.Max(1, battleTime * 60);

            int totalSimulations = 0;
            var teamResults = new List<SimpleTeamBestResult>(teams.Count);
            var waveSize = Math.Max(1, Math.Min(teams.Count, Math.Max(4, Environment.ProcessorCount * 2)));

            try
            {
                for (int offset = 0; offset < teams.Count; offset += waveSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int count = Math.Min(waveSize, teams.Count - offset);
                    var waveTeams = teams.GetRange(offset, count);
                    var (waveResults, waveSims) = await EvaluateWaveAsync(
                        controller,
                        request,
                        waveTeams,
                        teamEnhance,
                        usedSeeds,
                        battleTime,
                        maxFrames,
                        cancellationToken);

                    totalSimulations += waveSims;
                    teamResults.AddRange(waveResults);
                }
            }
            catch (OperationCanceledException)
            {
                return StatusCode(499, new { message = "穷举计算已取消。" });
            }
            catch (InvalidOperationException ex)
            {
                return StatusCode(500, new { message = ex.Message });
            }

            teamResults.Sort((left, right) => CompareTeamResults(left, right, sampleCount));
            for (int i = 0; i < teamResults.Count; i++)
            {
                teamResults[i].Rank = i + 1;
            }

            stopwatch.Stop();
            return Ok(new SimpleStrategyEnumerateResponse
            {
                Success = true,
                Message = $"完成 {teamResults.Count} 支队伍、共 {totalSimulations} 场简易打法模拟",
                TotalTeams = teamResults.Count,
                TotalCombinations = totalCombinations,
                TotalSimulations = totalSimulations,
                SampleCount = sampleCount,
                UsedSeeds = usedSeeds,
                ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                Results = teamResults
            });
        }

        private static bool TryValidateEnemies(SimpleStrategyEnumerateRequest request, out string error)
        {
            if (request.IsGuildBattle)
            {
                if (request.GuildEnemyList == null || request.GuildEnemyList.Count == 0)
                {
                    error = "公会战模式下必须提供至少一个 GuildEnemyList 敌人 ID。";
                    return false;
                }

                foreach (int enemyId in request.GuildEnemyList)
                {
                    if (!MainManager.Instance.TryGetEnemyParameter(enemyId, out _))
                    {
                        error = $"找不到指定的敌人 ID：{enemyId}。";
                        return false;
                    }
                }

                error = null;
                return true;
            }

            if (request.EnemyList == null || request.EnemyList.Count == 0)
            {
                error = "非公会战模式下必须提供至少一个 EnemyList 敌方角色。";
                return false;
            }

            foreach (var enemy in request.EnemyList)
            {
                if (enemy == null || !MainManager.Instance.UnitRarityDic.ContainsKey(enemy.unitId))
                {
                    error = $"找不到指定的敌方角色 ID：{enemy?.unitId ?? 0}。";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private static bool TryResolveTeams(
            SimpleStrategyEnumerateRequest request,
            int teamSize,
            out List<List<PCRCaculator.UnitData>> teams,
            out int totalCombinations,
            out string error)
        {
            teams = null;
            totalCombinations = 0;
            var rarityDic = MainManager.Instance.UnitRarityDic;

            if (request.TeamsUnits != null && request.TeamsUnits.Count > 0)
            {
                teams = new List<List<PCRCaculator.UnitData>>(request.TeamsUnits.Count);
                foreach (var rawTeam in request.TeamsUnits)
                {
                    if (!TryNormalizeExplicitTeam(rawTeam, teamSize, rarityDic, out var normalizedTeam, out error))
                        return false;
                    teams.Add(normalizedTeam);
                }

                totalCombinations = teams.Count;
                error = null;
                return true;
            }

            var unitLookup = BuildRosterLookup(request);
            int defaultBattleMode = request.IsGuildBattle
                ? (request.GuildEnemyList != null && request.GuildEnemyList.Count > 0 && request.GuildEnemyList[0] / 100000000 == 4 ? 0 : 1)
                : 2;

            if (request.Teams != null && request.Teams.Count > 0)
            {
                teams = new List<List<PCRCaculator.UnitData>>(request.Teams.Count);
                foreach (var rawIds in request.Teams)
                {
                    if (rawIds == null || rawIds.Count == 0)
                    {
                        error = "Teams 中包含空队伍。";
                        return false;
                    }

                    var units = rawIds.Select(id => ResolveUnitData(id, unitLookup, request.ToMaxUnitAttr, defaultBattleMode)).ToList();
                    if (!TryNormalizeExplicitTeam(units, teamSize, rarityDic, out var normalizedTeam, out error))
                        return false;
                    teams.Add(normalizedTeam);
                }

                totalCombinations = teams.Count;
                error = null;
                return true;
            }

            var candidates = ResolveDistinctCandidates(request, unitLookup, defaultBattleMode);
            if (candidates.Count < teamSize)
            {
                error = $"可选角色数量不足：当前 {candidates.Count} 名，至少需要 {teamSize} 名不同角色。";
                return false;
            }

            foreach (var candidate in candidates)
            {
                if (!rarityDic.ContainsKey(candidate.unitId))
                {
                    error = $"找不到角色 ID：{candidate.unitId}。";
                    return false;
                }
            }

            var sortedCandidates = SimpleStrategyHelper.SortTeamFrontToBack(candidates, rarityDic);
            long combCount = SimpleStrategyHelper.CountCombinations(sortedCandidates.Count, teamSize);
            int maxCombinations = request.MaxCombinations ?? DefaultMaxCombinations;
            if (request.TeamLimit == null && combCount > maxCombinations)
            {
                error = $"组合数量过大：C({sortedCandidates.Count},{teamSize})={combCount} 队（当前上限 {maxCombinations}），请缩小角色范围或分片请求。";
                return false;
            }

            if (combCount > int.MaxValue)
            {
                error = "组合数量超出支持范围，请缩小角色范围。";
                return false;
            }

            totalCombinations = (int)combCount;
            int offset = Math.Max(0, request.TeamOffset ?? 0);
            int limit = request.TeamLimit.HasValue ? Math.Max(0, request.TeamLimit.Value) : totalCombinations;
            if (offset >= totalCombinations || limit == 0)
            {
                teams = new List<List<PCRCaculator.UnitData>>();
                error = null;
                return true;
            }

            var allCombinations = SimpleStrategyHelper.GenerateCombinations(sortedCandidates, teamSize);
            int takeCount = Math.Min(limit, allCombinations.Count - offset);
            teams = allCombinations.GetRange(offset, takeCount);
            error = null;
            return true;
        }

        private static bool TryNormalizeExplicitTeam(
            List<PCRCaculator.UnitData> rawTeam,
            int maxTeamSize,
            IReadOnlyDictionary<int, UnitRarityData> rarityDic,
            out List<PCRCaculator.UnitData> normalizedTeam,
            out string error)
        {
            normalizedTeam = null;
            if (rawTeam == null || rawTeam.Count == 0 || rawTeam.Count > maxTeamSize)
            {
                error = $"每个队伍的角色数量必须在 1 到 {maxTeamSize} 之间。";
                return false;
            }

            var seen = new HashSet<int>();
            foreach (var unit in rawTeam)
            {
                if (unit == null || !rarityDic.ContainsKey(unit.unitId))
                {
                    error = $"找不到角色 ID：{unit?.unitId ?? 0}。";
                    return false;
                }

                if (!seen.Add(unit.unitId))
                {
                    error = $"队伍中存在重复角色 ID：{unit.unitId}。";
                    return false;
                }
            }

            normalizedTeam = SimpleStrategyHelper.SortTeamFrontToBack(rawTeam, rarityDic);
            error = null;
            return true;
        }

        private static Dictionary<int, PCRCaculator.UnitData> BuildRosterLookup(SimpleStrategyEnumerateRequest request)
        {
            var lookup = new Dictionary<int, PCRCaculator.UnitData>();
            if (request.RosterUnits == null)
                return lookup;

            foreach (var unit in request.RosterUnits)
            {
                if (unit != null && unit.unitId > 0 && !lookup.ContainsKey(unit.unitId))
                    lookup[unit.unitId] = unit;
            }
            return lookup;
        }

        private static List<PCRCaculator.UnitData> ResolveDistinctCandidates(
            SimpleStrategyEnumerateRequest request,
            IReadOnlyDictionary<int, PCRCaculator.UnitData> unitLookup,
            int defaultBattleMode)
        {
            var seen = new HashSet<int>();
            var candidates = new List<PCRCaculator.UnitData>();

            if (request.RosterUnits != null && request.RosterUnits.Count > 0)
            {
                foreach (var unit in request.RosterUnits)
                {
                    if (unit != null && unit.unitId > 0 && seen.Add(unit.unitId))
                        candidates.Add(unit);
                }
            }

            if (request.Roster != null)
            {
                foreach (int unitId in request.Roster)
                {
                    if (unitId > 0 && seen.Add(unitId))
                        candidates.Add(ResolveUnitData(unitId, unitLookup, request.ToMaxUnitAttr, defaultBattleMode));
                }
            }

            return candidates;
        }

        private static PCRCaculator.UnitData ResolveUnitData(
            int unitId,
            IReadOnlyDictionary<int, PCRCaculator.UnitData> unitLookup,
            bool toMaxUnitAttr,
            int defaultBattleMode)
        {
            if (unitLookup != null && unitLookup.TryGetValue(unitId, out var provided))
                return provided.Clone();

            if (!toMaxUnitAttr)
            {
                if (MainManager.Instance?.unitDataDic != null &&
                    MainManager.Instance.unitDataDic.TryGetValue(unitId, out var saved) &&
                    saved != null)
                {
                    return saved.Clone();
                }

                var fallback = new PCRCaculator.UnitData(unitId);
                if (MainManager.Instance?.UnitRarityDic != null &&
                    MainManager.Instance.UnitRarityDic.ContainsKey(unitId))
                {
                    fallback.SetMax(defaultBattleMode, true);
                    fallback.SetMaxLove();
                }
                return fallback;
            }

            return new PCRCaculator.UnitData(unitId);
        }

        private static async Task<(List<SimpleTeamBestResult> Results, int SimulationCount)> EvaluateWaveAsync(
            ThreadController controller,
            SimpleStrategyEnumerateRequest request,
            List<List<PCRCaculator.UnitData>> waveTeams,
            TeamEnhanceConfiguration teamEnhance,
            List<int> seeds,
            int battleTime,
            int maxFrames,
            CancellationToken cancellationToken)
        {
            int sampleCount = seeds.Count;
            var teamSpecs = new List<SimpleStrategySpec>[waveTeams.Count];
            int totalTasks = 0;
            for (int t = 0; t < waveTeams.Count; t++)
            {
                var specs = SimpleStrategyHelper.BuildStrategySpecs(waveTeams[t].Count, request.StrategyScope);
                teamSpecs[t] = specs;
                totalTasks += specs.Count * sampleCount;
            }

            var outcomes = new SampleResult[totalTasks];
            int remaining = totalTasks;
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));

            int cursor = 0;
            var teamOffsets = new int[waveTeams.Count];
            for (int teamIdx = 0; teamIdx < waveTeams.Count; teamIdx++)
            {
                teamOffsets[teamIdx] = cursor;
                var team = waveTeams[teamIdx];
                var specs = teamSpecs[teamIdx];

                for (int specIdx = 0; specIdx < specs.Count; specIdx++)
                {
                    var spec = specs[specIdx];
                    for (int sampleIdx = 0; sampleIdx < sampleCount; sampleIdx++)
                    {
                        int slot = cursor++;
                        var simRequest = BuildSimulationRequest(
                            request,
                            team,
                            spec.SetToggles,
                            spec.IsAutoMode,
                            teamEnhance,
                            seeds[sampleIdx],
                            battleTime);

                        controller.DispatchTask(
                            simRequest,
                            () =>
                            {
                                try
                                {
                                    outcomes[slot] = new SampleResult
                                    {
                                        Success = true,
                                        Damage = GuildCalculator.Instance.GetTotalDamage(),
                                        Result = BattleManager.Instance.battleResult,
                                        BattleFrames = BattleHeaderController.CurrentFrameCount
                                    };
                                }
                                catch (Exception ex)
                                {
                                    outcomes[slot] = new SampleResult
                                    {
                                        Success = false,
                                        ErrorMessage = $"读取模拟结果失败：{ex.Message}"
                                    };
                                }
                                finally
                                {
                                    if (Interlocked.Decrement(ref remaining) == 0)
                                        tcs.TrySetResult(true);
                                }
                            },
                            ex =>
                            {
                                outcomes[slot] = new SampleResult
                                {
                                    Success = false,
                                    ErrorMessage = ex is OperationCanceledException
                                        ? "模拟已取消"
                                        : $"模拟执行失败：{ex.Message}"
                                };
                                if (Interlocked.Decrement(ref remaining) == 0)
                                    tcs.TrySetResult(true);
                            },
                            cancellationToken);
                    }
                }
            }

            await tcs.Task;
            cancellationToken.ThrowIfCancellationRequested();

            var results = new List<SimpleTeamBestResult>(waveTeams.Count);
            for (int teamIdx = 0; teamIdx < waveTeams.Count; teamIdx++)
            {
                results.Add(AggregateTeamResult(
                    waveTeams[teamIdx],
                    teamSpecs[teamIdx],
                    outcomes,
                    teamOffsets[teamIdx],
                    sampleCount,
                    maxFrames,
                    request.IncludeAllStrategies));
            }

            return (results, totalTasks);
        }

        private static BattleSimulationRequest BuildSimulationRequest(
            SimpleStrategyEnumerateRequest source,
            List<PCRCaculator.UnitData> team,
            List<bool> setToggles,
            bool isAutoMode,
            TeamEnhanceConfiguration teamEnhance,
            int seed,
            int battleTime)
        {
            var settings = CloneRandomData(source.Settings);
            settings.UseFixedRandomSeed = true;
            settings.RandomSeed = seed;

            return new BattleSimulationRequest
            {
                CalcStats = 0,
                PlayerList = team.Select(u => u.Clone()).ToList(),
                EnemyList = source.IsGuildBattle ? null : source.EnemyList?.Select(u => u.Clone()).ToList(),
                GuildEnemyList = source.IsGuildBattle ? source.GuildEnemyList?.ToList() : null,
                IsGuildBattle = source.IsGuildBattle,
                BattleTime = battleTime,
                WaveGroupId = source.WaveGroupId,
                IsTalentQuest = source.IsTalentQuest,
                TalentFullInfo = true,
                ToMaxUnitAttr = source.ToMaxUnitAttr,
                IsAutoMode = isAutoMode,
                IsSetMode = false,
                IsSemanMode = false,
                UseSequenceUB = false,
                IsSkipping = true,
                NeedOnceResult = false,
                SetToggles = setToggles.ToList(),
                Settings = settings,
                TalentSkillLevels = new Dictionary<int, int>(teamEnhance.talentLevel),
                TalentSkillNodeLevels = new Dictionary<int, int>(teamEnhance.talentSkill),
                MasterSkillNodeLevels = new Dictionary<int, int>(teamEnhance.teamSkill),
                RoleMastery = new Dictionary<int, (int slotLevel, int enhanceLevel)>(teamEnhance.roleMastery),
                EnemyTalentSkillLevels = source.EnemyTalentSkillLevels != null ? new Dictionary<int, int>(source.EnemyTalentSkillLevels) : null,
                EnemyTalentSkillNodeLevels = source.EnemyTalentSkillNodeLevels != null ? new Dictionary<int, int>(source.EnemyTalentSkillNodeLevels) : null,
                EnemyMasterSkillNodeLevels = source.EnemyMasterSkillNodeLevels != null ? new Dictionary<int, int>(source.EnemyMasterSkillNodeLevels) : null,
                EnemyRoleMastery = source.EnemyRoleMastery != null ? new Dictionary<int, (int slotLevel, int enhanceLevel)>(source.EnemyRoleMastery) : null,
                LabyrinthEnhancedNodeIds = source.LabyrinthEnhancedNodeIds?.ToList() ?? new List<int>(),
                LabyrinthRelicIds = source.LabyrinthRelicIds?.ToList() ?? new List<int>(),
                LabyrinthOwnedUnitIds = source.LabyrinthOwnedUnitIds?.ToList() ?? new List<int>(),
                LabyrinthOwnedUnitsCount = source.LabyrinthOwnedUnitsCount,
                LabyrinthOwnedUnitRoleCounts = source.LabyrinthOwnedUnitRoleCounts != null ? new Dictionary<int, int>(source.LabyrinthOwnedUnitRoleCounts) : null,
                LabyrinthOwnedUnitTalentCounts = source.LabyrinthOwnedUnitTalentCounts != null ? new Dictionary<int, int>(source.LabyrinthOwnedUnitTalentCounts) : null,
                LabyrinthAlphaRupee = source.LabyrinthAlphaRupee,
                LabyrinthQuestId = source.LabyrinthQuestId,
                LabyrinthDifficulty = source.LabyrinthDifficulty
            };
        }

        private static GuildRandomData CloneRandomData(GuildRandomData source)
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

        private static SimpleTeamBestResult AggregateTeamResult(
            List<PCRCaculator.UnitData> team,
            List<SimpleStrategySpec> specs,
            SampleResult[] outcomes,
            int teamOffset,
            int sampleCount,
            int maxFrames,
            bool includeAllStrategies)
        {
            var strategyOutcomes = new List<SimpleStrategyOutcome>(specs.Count);

            for (int i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                int baseIndex = teamOffset + i * sampleCount;

                long sumDamage = 0;
                long minDamage = long.MaxValue;
                long maxDamage = long.MinValue;
                int winCount = 0;
                int loseCount = 0;
                double sumWinRemainingFrames = 0;

                for (int s = 0; s < sampleCount; s++)
                {
                    var sample = outcomes[baseIndex + s];
                    if (!sample.Success)
                        throw new InvalidOperationException(sample.ErrorMessage ?? "模拟执行失败。");

                    sumDamage += sample.Damage;
                    if (sample.Damage < minDamage) minDamage = sample.Damage;
                    if (sample.Damage > maxDamage) maxDamage = sample.Damage;

                    if (sample.Result == eBattleResult.WIN)
                    {
                        winCount++;
                        sumWinRemainingFrames += Math.Max(0, maxFrames - sample.BattleFrames);
                    }
                    else if (sample.Result == eBattleResult.LOSE)
                    {
                        loseCount++;
                    }
                }

                double avgDamage = (double)sumDamage / sampleCount;
                double avgWinRemainingFrames = winCount > 0 ? sumWinRemainingFrames / winCount : 0.0;
                int backTimeSeconds = winCount > 0
                    ? Mathf.CeilToInt((float)(avgWinRemainingFrames / 60.0)) + 20
                    : 0;

                eBattleResult summaryResult = winCount == sampleCount
                    ? eBattleResult.WIN
                    : (loseCount == sampleCount ? eBattleResult.LOSE : eBattleResult.TIME_OVER);

                strategyOutcomes.Add(new SimpleStrategyOutcome
                {
                    Strategy = spec.StrategyCode,
                    IsAutoMode = spec.IsAutoMode,
                    SetToggles = spec.SetToggles.ToList(),
                    Damage = (long)Math.Round(avgDamage),
                    AverageDamage = avgDamage,
                    MinDamage = minDamage,
                    MaxDamage = maxDamage,
                    WinCount = winCount,
                    Result = summaryResult,
                    BackTimeSeconds = backTimeSeconds,
                    RemainingFrames = avgWinRemainingFrames
                });
            }

            strategyOutcomes.Sort((a, b) => SimpleStrategyHelper.CompareOutcomes(a, b, sampleCount));
            var best = strategyOutcomes[0];

            var frontToBackIds = team.Select(u => u.unitId).ToList();
            var displayIds = frontToBackIds.AsEnumerable().Reverse().ToList();
            var displayNames = displayIds.Select(SimpleStrategyHelper.GetDisplayUnitName).ToList();

            return new SimpleTeamBestResult
            {
                UnitIds = displayIds,
                UnitNames = displayNames,
                FrontToBackUnitIds = frontToBackIds,
                BestStrategy = best.Strategy,
                BestIsAutoMode = best.IsAutoMode,
                BestSetToggles = best.SetToggles,
                BestDamage = best.Damage,
                BestAverageDamage = best.AverageDamage,
                BestMinDamage = best.MinDamage,
                BestMaxDamage = best.MaxDamage,
                BestWinCount = best.WinCount,
                BestResult = best.Result,
                BestBackTimeSeconds = best.BackTimeSeconds,
                BestRemainingFrames = best.RemainingFrames,
                Strategies = includeAllStrategies ? strategyOutcomes : null
            };
        }

        private static int CompareTeamResults(SimpleTeamBestResult left, SimpleTeamBestResult right, int sampleCount)
        {
            var leftOutcome = ToBestOutcome(left);
            var rightOutcome = ToBestOutcome(right);
            int cmp = SimpleStrategyHelper.CompareOutcomes(leftOutcome, rightOutcome, sampleCount);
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

        private static SimpleStrategyOutcome ToBestOutcome(SimpleTeamBestResult item)
        {
            if (item == null)
                return null;

            return new SimpleStrategyOutcome
            {
                Strategy = item.BestStrategy,
                IsAutoMode = item.BestIsAutoMode,
                SetToggles = item.BestSetToggles,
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
    }
}
