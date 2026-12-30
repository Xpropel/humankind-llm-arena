using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.OverlayHud;

public enum InspectorTabKind
{
    EmpireState = 0,
    Reasoning = 1,
    CommandDiagnostics = 2,
    MemoryAndDiplomacy = 3,
    RawPromptAndResponse = 4
}

public sealed class EmpireTurnInspectorBundle
{
    public int EmpireIndex { get; init; }
    public int Turn { get; init; }
    public string HeaderSubtitle { get; init; } = string.Empty;
    public Dictionary<InspectorTabKind, string> TabTexts { get; init; } = new();
}

/// <summary>
/// Loads detailed per-empire turn snapshots (live HTTP Bridge or archived human_view.json.gz),
/// full reasoning traces, command audit diagnostics, memory scratchpad, diplomatic telegrams,
/// and raw LLM prompts/responses for the interactive Inspector Drawer.
/// </summary>
public sealed class EmpireInspectorService
{
    private static int _inspectorErrorCount;
    private static string? _lastInspectorError;
    public static int InspectorErrorCount => System.Threading.Volatile.Read(ref _inspectorErrorCount);
    public static string? LastInspectorError => System.Threading.Volatile.Read(ref _lastInspectorError);

    private static void RecordInspectorError(string site, Exception ex)
    {
        System.Threading.Interlocked.Increment(ref _inspectorErrorCount);
        System.Threading.Volatile.Write(ref _lastInspectorError, $"{site}:{ex.GetType().Name}");
    }

    internal const int MaxGzipHumanViewBytes = 64 * 1024 * 1024;

    internal static async Task<byte[]> ReadGzipBytesBoundedAsync(Stream rawStream, int maxUncompressedBytes, CancellationToken ct)
    {
        if (maxUncompressedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxUncompressedBytes));
        await using var gz = new GZipStream(rawStream, CompressionMode.Decompress, leaveOpen: true);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[65536];
        int total = 0;
        while (true)
        {
            int toRead = Math.Min(buffer.Length, (maxUncompressedBytes - total) + 1);
            int n = await gz.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (n <= 0) break;
            total += n;
            if (total > maxUncompressedBytes)
                throw new InvalidDataException($"Decompressed GZip payload exceeded safety limit ({maxUncompressedBytes} bytes).");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    internal static string ResolveSafeCallArtifactPath(string runDir, string empTurnDir, string? relativePath, string fallbackFileName)
    {
        if (!string.IsNullOrEmpty(runDir) && !string.IsNullOrWhiteSpace(relativePath))
        {
            string trimmed = relativePath.Trim();
            if (!Path.IsPathRooted(trimmed))
            {
                string candidate = Path.Combine(runDir, trimmed);
                if (IsSafeRegularFile(candidate, runDir))
                    return candidate;
            }
        }
        return !string.IsNullOrEmpty(empTurnDir)
            ? Path.Combine(empTurnDir, fallbackFileName)
            : string.Empty;
    }

    private readonly LiveArenaStateTracker _tracker;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly object _liveCacheLock = new();
    private int _cachedLiveEmpire = -1;
    private int _cachedLiveTurn = -1;
    private DateTime _cachedLiveAtUtc = DateTime.MinValue;
    private EmpireCompleteHumanView? _cachedLiveView;

    public EmpireInspectorService(LiveArenaStateTracker tracker)
    {
        _tracker = tracker;
    }

    public Task<EmpireTurnInspectorBundle> LoadBundleAsync(int empireIndex, int turn, bool preferLiveBridge) =>
        LoadBundleAsync(empireIndex, turn, preferLiveBridge, CancellationToken.None);

    internal async Task<EmpireTurnInspectorBundle> LoadBundleAsync(int empireIndex, int turn, bool preferLiveBridge, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var snap = _tracker.GetSnapshot();
        string runDir = snap.ActiveRunDirectory;

        EmpireCompleteHumanView? view = await LoadHumanViewAsync(empireIndex, turn, preferLiveBridge && snap.BridgeConnected && snap.IsInGame, runDir, ct)
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var calls = _tracker.GetEmpireLlmCalls(empireIndex, turn);
        var turnActions = _tracker.GetEmpireAuditedActions(empireIndex, turn);
        var allEmpireActions = _tracker.GetEmpireAuditedActions(empireIndex, null);
        var telegrams = _tracker.GetEmpireTelegrams(empireIndex);
        var actionStats = _tracker.GetEmpireActionStats(empireIndex);

        string empTurnDir = !string.IsNullOrEmpty(runDir)
            ? Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{empireIndex}")
            : string.Empty;

        string cultureName = view != null
            ? ActionSummaryFormatter.FormatFactionDisplay(view.EraAndCulture.CurrentFactionName, view.EraAndCulture.CurrentFactionLocalizedName, view.EraAndCulture.CurrentEraIndex)
            : (snap.Empires.FirstOrDefault(e => e.EmpireIndex == empireIndex)?.FactionDisplay ?? $"帝国E{empireIndex}");

        int? era = view?.EraAndCulture.CurrentEraIndex
            ?? snap.Empires.FirstOrDefault(e => e.EmpireIndex == empireIndex)?.EraIndex;
        string eraLabel = era is int e ? $"时代 E{e}" : "时代 未知";

        var tabs = new Dictionary<InspectorTabKind, string>
        {
            [InspectorTabKind.EmpireState] = BuildEmpireStateText(empireIndex, turn, view, snap),
            [InspectorTabKind.Reasoning] = BuildReasoningText(empireIndex, turn, calls, empTurnDir, runDir),
            [InspectorTabKind.CommandDiagnostics] = BuildCommandDiagnosticsText(empireIndex, turn, turnActions, allEmpireActions, actionStats, runDir),
            [InspectorTabKind.MemoryAndDiplomacy] = BuildMemoryAndDiplomacyText(empireIndex, turn, view, telegrams, runDir),
            [InspectorTabKind.RawPromptAndResponse] = BuildRawIoText(empireIndex, turn, calls, empTurnDir, runDir)
        };

        return new EmpireTurnInspectorBundle
        {
            EmpireIndex = empireIndex,
            Turn = turn,
            HeaderSubtitle = $"E{empireIndex} {cultureName} ({eraLabel}) · 第 {turn} 回合",
            TabTexts = tabs
        };
    }

    private async Task<EmpireCompleteHumanView?> LoadHumanViewAsync(int empireIndex, int turn, bool tryLive, string runDir, CancellationToken ct = default)
    {
        if (tryLive)
        {
            lock (_liveCacheLock)
            {
                if (_cachedLiveView != null &&
                    _cachedLiveEmpire == empireIndex &&
                    _cachedLiveTurn == turn &&
                    (DateTime.UtcNow - _cachedLiveAtUtc).TotalSeconds < 2.2)
                {
                    return _cachedLiveView;
                }
            }

            try
            {
                string url = LiveArenaStateTracker.BuildObserverPollUrl(
                    _tracker.BridgeBaseUrl, $"/api/v1/empires/{empireIndex}/human-view?includeHexes=false");
                var live = await _tracker.HttpClient
                    .GetFromJsonAsync<EmpireCompleteHumanView>(url, JsonOpts, ct)
                    .ConfigureAwait(false);
                if (live != null && live.Meta != null && live.Meta.EmpireIndex == empireIndex && (live.Meta.Turn == turn || turn <= 0))
                {
                    lock (_liveCacheLock)
                    {
                        _cachedLiveEmpire = empireIndex;
                        _cachedLiveTurn = live.Meta.Turn;
                        _cachedLiveAtUtc = DateTime.UtcNow;
                        _cachedLiveView = live;
                    }
                    return live;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Fall back to archived human_view.json.gz
                RecordInspectorError("liveHumanView", ex);
            }
        }

        if (!string.IsNullOrEmpty(runDir) && turn > 0)
        {
            string gzPath = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{empireIndex}", "human_view.json.gz");
            if (IsSafeRegularFile(gzPath, runDir))
            {
                try
                {
                    await using var fs = new FileStream(gzPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    byte[] utf8Bytes = await ReadGzipBytesBoundedAsync(fs, MaxGzipHumanViewBytes, ct).ConfigureAwait(false);
                    return JsonSerializer.Deserialize<EmpireCompleteHumanView>(utf8Bytes, JsonOpts);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    RecordInspectorError("archivedHumanView", ex);
                    return null;
                }
            }
        }

        return null;
    }

    internal static string BuildEmpireStateText(int empireIndex, int turn, EmpireCompleteHumanView? view, OverlaySnapshot snap)
    {
        var sb = new StringBuilder(2048);

        if (view == null)
        {
            var row = snap.Empires.FirstOrDefault(e => e.EmpireIndex == empireIndex);
            sb.AppendLine($"[提示] 第 {turn} 回合的完整帝国快照尚未归档或暂不可用，以下为概览数据：");
            if (row != null)
            {
                sb.AppendLine($"文明: E{row.EmpireIndex} {row.FactionDisplay} (时代 E{row.EraIndex}) | 名望: {row.Fame:F0} (#{row.FameRank})");
                sb.AppendLine($"城市: {row.CityCount}/{row.CityCap} | 领土: {row.TerritoryCount} | 军队: {row.ArmyCount}");
                sb.AppendLine($"国库: 金 {row.MoneyStock:F0} ({row.MoneyNet:+0.#;-0.#;0}/T) | 影响力 {row.InfluenceStock:F0} ({row.InfluenceNet:+0.#;-0.#;0}/T) | 科研 +{row.ResearchNet:F1}/T | 稳定度 {(row.Stability is float stability?$"{stability:F0}%":"未知")}");
            }
            return sb.ToString();
        }

        var m = view.Meta;
        var era = view.EraAndCulture;
        var eco = view.Economy;
        static string Amount(float? value,decimal? exact=null) =>
            exact?.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture) ??
            (value is float n && float.IsFinite(n) ? n.ToString("R",System.Globalization.CultureInfo.InvariantCulture) : "未知");
        static string Eta(float? t) => t is >=0 and <int.MaxValue ? Amount(t)+" 回合" : "工期未知";
        string faction = ActionSummaryFormatter.FormatFactionDisplay(era.CurrentFactionName, era.CurrentFactionLocalizedName, era.CurrentEraIndex);

        sb.AppendLine($"■ 帝国总览 — E{empireIndex} {faction} ({era.AffinityOrientation}) | 第 {m.Turn} 回合");
        sb.AppendLine($"  名望 {Amount(m.OwnFame,m.OwnFameExact)}（{(m.OwnFameRank>=0 ? $"第 {m.OwnFameRank + 1} 名" : "排名未知")}） | 时代 E{era.CurrentEraIndex} {era.CurrentEraName} | 时代星 ★{era.EraStarsEarned}/{era.EraStarsRequired} {(era.IsNextEraUnlocked==true ? "[已解锁下一时代]" : "")}");
        sb.AppendLine($"  状态: {(m.IsAlive ? "存活" : "已淘汰")} | 交战中: {(m.IsInBattle==true ? "是" : m.IsInBattle==false ? "否" : "未知")} | 强制阻塞项(P0): {m.MandatoryTurnBlockers.Count}");
        sb.AppendLine();

        sb.AppendLine("■ 财政、产出与人口");
        sb.AppendLine($"  金钱 {Amount(eco.MoneyStock,eco.MoneyStockExact)}（净收入 {Amount(eco.MoneyNet,eco.MoneyNetExact)}/回合，军费 {Amount(eco.UnitCollectionUpkeep,eco.UnitCollectionUpkeepExact)}）");
        sb.AppendLine($"  影响力 {Amount(eco.InfluenceStock,eco.InfluenceStockExact)}（每回合 {Amount(eco.InfluenceNet,eco.InfluenceNetExact)}）");
        sb.AppendLine($"  每回合科研 {Amount(eco.ResearchNet,eco.ResearchNetExact)} | 信仰 {Amount(eco.FaithTotal,eco.FaithTotalExact)} | 稳定度 {(eco.Stability.HasValue ? Amount(eco.Stability)+"%" : "未知")} | 城市上限 {eco.CityCountingTowardCap}/{eco.CityCap}");
        sb.AppendLine($"  人口: 城市 {eco.TotalCitiesPopulation} / 军队 {eco.TotalArmiesPopulation} | 战略资源 {eco.ExtractedStrategicsCount} / 奢侈品 {eco.ExtractedLuxuriesCount}");
        sb.AppendLine();

        var activeStars = era.EraStars;
        sb.AppendLine("■ 时代星进度明细");
        if (activeStars.Count == 0)
        {
            sb.AppendLine("  (暂无时代星数据)");
        }
        else
        {
            foreach (var st in activeStars)
            {
                string name = !string.IsNullOrWhiteSpace(st.LocalizedName) ? st.LocalizedName : st.Orientation;
                bool full=st.MaxLevel>0 && st.UnlockedLevel>=st.MaxLevel;
                string next=full ? "已满级" :
                    $"下阶 {Amount(st.NextThreshold,st.NextThresholdExact)}，奖励 {(st.FameRewardKnown==true ? Amount(st.FameReward,st.FameRewardExact)+" 名望" : "未知")}";
                sb.AppendLine($"  · {name,-10} 等级 {st.UnlockedLevel}/{st.MaxLevel}  当前 {Amount(st.CurrentScore,st.CurrentScoreExact)}，{next}");
            }
        }
        sb.AppendLine();

        sb.AppendLine($"■ 城市与前哨据点 ({view.Settlements.Count})");
        if (view.Settlements.Count == 0)
        {
            sb.AppendLine("  (尚未建立城市或前哨)");
        }
        else
        {
            foreach (var s in view.Settlements)
            {
                string capTag = s.IsCapital ? "[首都]" : "";
                sb.AppendLine($"  · {s.Name} {capTag} ({s.Status}) GUID={s.SettlementGuid} | 领土#{s.MainTerritoryIndex} (附属领土:{s.AttachedTerritoryIndices.Count}) | 人口 {s.Population:F0}/{s.PopulationLimit:F0} | 稳定 {s.StabilityCurrent:F0}%→{s.StabilityTarget:F0}%");
                sb.AppendLine($"    产出: 粮{s.Yields.Food:F0} 产{s.Yields.Industry:F0} 金{s.Yields.Money:F0} 科{s.Yields.Science:F0} 影{s.Yields.Influence:F0} | 区域:{s.Districts.Count} 设施:{s.BuiltInfrastructures.Count}");
                if (s.ConstructionQueue.Count > 0)
                {
                    var q0 = s.ConstructionQueue[0];
                    string qName = !string.IsNullOrWhiteSpace(q0.LocalizedName) ? q0.LocalizedName : ActionSummaryFormatter.FormatEntityName(q0.DefinitionName);
                    sb.AppendLine($"    正在建造 {qName}（{Amount(q0.InvestedProduction,q0.InvestedProductionExact)}/{Amount(q0.ProductionCost,q0.ProductionCostExact)}，{Eta(q0.TurnsRemainingEstimate)}） | 队列共 {s.ConstructionQueue.Count} 项");
                }
                else
                {
                    sb.AppendLine("    建造队列: [空闲]");
                }
            }
        }
        sb.AppendLine();

        sb.AppendLine($"■ 科技研究（已完成 {view.Technology.CompletedCount} 项，当前科研 {Amount(eco.ResearchNet,eco.ResearchNetExact)}/回合）");
        if (view.Technology.Queue.Count > 0)
        {
            foreach (var q in view.Technology.Queue.Take(3))
            {
                string tName = !string.IsNullOrWhiteSpace(q.LocalizedName) ? q.LocalizedName : ActionSummaryFormatter.FormatEntityName(q.DefinitionName);
                sb.AppendLine($"  · #{q.QueueIndex + 1} {tName}（{Amount(q.InvestedScience,q.InvestedScienceExact)}/{Amount(q.Cost,q.CostExact)}，{Eta(q.TurnsRemainingEstimate)}）");
            }
        }
        else
        {
            sb.AppendLine("  · 科技队列: [空闲]");
        }
        sb.AppendLine();

        sb.AppendLine($"■ 军事兵团 ({view.Military.OwnArmies.Count} 支 | 总战力 {view.Military.TotalCombatStrength:F0})");
        if (view.Military.OwnArmies.Count == 0)
        {
            sb.AppendLine("  (无现役军队)");
        }
        else
        {
            foreach (var a in view.Military.OwnArmies)
            {
                string mode = a.IsAutoExplore == true ? "自动探索" : (a.GoToDestinationTileIndex >= 0 ? $"行军→格#{a.GoToDestinationTileIndex}" : a.IsAutoExplore == false ? "待命" : "状态未知");
                string units = string.Join(", ", a.Units.Select(u => !string.IsNullOrWhiteSpace(u.LocalizedName) ? u.LocalizedName : ActionSummaryFormatter.FormatEntityName(u.DefinitionName)));
                sb.AppendLine($"  · 军#{a.ArmyGuid} | 格#{a.TileIndex} (领土#{a.TerritoryIndex}) | 战力 {a.CombatStrength:F0} | 血量 {a.HealthRatio * 100:F0}% | {mode}");
                if (!string.IsNullOrEmpty(units))
                    sb.AppendLine($"    编制({a.Units.Count}): {units}");
            }
        }

        if (view.Military.ActiveBattles.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"■ 进行中战场 ({view.Military.ActiveBattles.Count})");
            static string FormatBattleSide(int idx) => idx >= 0 ? $"E{idx}" : "?";
            foreach (var b in view.Military.ActiveBattles)
            {
                sb.AppendLine($"  · 战场#{b.BattleGuid} ({b.BattleType}, {b.BattleState}) 攻{FormatBattleSide(b.AttackerEmpireIndex)} vs 守{FormatBattleSide(b.DefenderEmpireIndex)} | 第 {b.CurrentRound}/{b.MaximumRoundCount} 轮");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"■ 外交关系 (战争:{view.Diplomacy.NumberOfWars} / 同盟:{view.Diplomacy.NumberOfAlliances})");
        if (view.Diplomacy.MajorRelations.Count == 0)
        {
            sb.AppendLine("  (尚未与其他大帝国建交)");
        }
        else
        {
            foreach (var rel in view.Diplomacy.MajorRelations)
            {
                string otherCult = ActionSummaryFormatter.FormatFactionDisplay(rel.OtherFactionName, rel.OtherEmpireName, rel.OtherEraIndex);
                sb.AppendLine($"  · E{rel.OtherEmpireIndex} {otherCult}: {rel.DiplomaticState} | 战争支持 我方 {rel.MyWarSupport?.ToString("R") ?? "未知"} / 对方 {(rel.TheirWarSupportKnown==true ? rel.TheirWarSupport?.ToString("R") : null) ?? "未知"} | 条约: {rel.ActiveAgreements}");
            }
        }

        if (m.MandatoryTurnBlockers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"■ 当前强制回合阻塞项 P0 ({m.MandatoryTurnBlockers.Count})");
            foreach (var bl in m.MandatoryTurnBlockers)
            {
                sb.AppendLine($"  · [{bl.Category}] {bl.ReferenceId}: {bl.Description}");
            }
        }

        return sb.ToString();
    }

    private static string BuildReasoningText(int empireIndex, int turn, List<LlmCallHistoryEntry> calls, string empTurnDir, string runDir)
    {
        var sb = new StringBuilder(4096);
        if (calls.Count == 0)
        {
            sb.AppendLine($"第 {turn} 回合中，E{empireIndex} 尚未完成模型思考返回（可能正在深度推理中，或该回合未发起调用）。");
            sb.AppendLine("可点击上方 [◀ 上一回合] 查看上一回合的完整深度思考过程。");
            return sb.ToString();
        }

        foreach (var call in calls)
        {
            sb.AppendLine($"══════════════════════════════════════════════");
            sb.AppendLine($"■ 工具交互轮次 #{call.CallIndexWithinTurn} (阶段 {call.SubPhase}) | 模型: {call.RequestedModel} ({call.ReasoningEffort})");
            sb.AppendLine($"  耗时: {call.TotalElapsedMs / 1000.0:F2}s | Prompt: {call.PromptTokens:N0} (缓存 {call.CachedTokens:N0}) | 输出: {call.CompletionTokens:N0} (思考 {call.ReasoningTokens:N0})");
            if (call.EstimatedBasePromptTokens > 0)
            {
                sb.AppendLine($"  主提示词四层 Token 分解: [L1 宪章={call.Layer1CharterTokens:N0} | L2 状态={call.Layer2StateAndFeedTokens:N0} | L3 外交={call.Layer3DiplomacyAndNotesTokens:N0} | L4 记忆={call.Layer4MemoryAndActionsTokens:N0}] (EstBase={call.EstimatedBasePromptTokens:N0})");
            }
            if (call.ActiveToolCount > 0 || call.ActiveTools.Count > 0)
            {
                int activeCount = call.ActiveToolCount > 0 ? call.ActiveToolCount : call.ActiveTools.Count;
                sb.AppendLine($"  动态挂载工具面板 ({activeCount} 激活 / {call.ExcludedToolCount} 条件裁剪): {string.Join(", ", call.ActiveTools)}");
            }
            sb.AppendLine($"  协议解析: {(call.ParseSucceeded ? "成功" : $"失败({call.ParseError})")} | 本轮工具/指令数: {call.CommandCount}");
            if (call.ConsultedTopics.Count > 0)
                sb.AppendLine($"  主动查阅规则手册 (read_manual): {string.Join(", ", call.ConsultedTopics)}");
            sb.AppendLine();
            sb.AppendLine($"【回合决策摘要 (TurnSummary)】");
            sb.AppendLine(string.IsNullOrWhiteSpace(call.TurnSummary) ? "(无摘要)" : call.TurnSummary);
            sb.AppendLine();

            string reasoningPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, call.RelativeReasoningPath, $"call_{call.CallIndexWithinTurn:D2}_reasoning.md");
            sb.AppendLine("【模型深度思考链路 (reasoning_content)】");
            if (!string.IsNullOrEmpty(reasoningPath) && !string.IsNullOrEmpty(runDir) && IsSafeRegularFile(reasoningPath, runDir))
            {
                string content = ReadAllTextSharedSafe(reasoningPath, runDir);
                sb.AppendLine(string.IsNullOrWhiteSpace(content) ? "(本次调用未返回思考链路)" : content);
            }
            else
            {
                sb.AppendLine("(未找到本地 reasoning.md 文件)");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string BuildCommandDiagnosticsText(
        int empireIndex,
        int turn,
        List<AuditedActionHistoryEntry> turnActions,
        List<AuditedActionHistoryEntry> allEmpireActions,
        (int total, int succeeded, int pendingVerification, int failed) stats,
        string runDir)
    {
        var sb = new StringBuilder(3072);
        sb.AppendLine($"■ E{empireIndex} 全场沙盒动作执行统计（不含 end_turn / 只读查询工具）");
        sb.AppendLine($"  总计: {stats.total} 条 | ✓明确成功: {stats.succeeded} | ?待核验: {stats.pendingVerification} | ✗失败未执行: {stats.failed}");
        sb.AppendLine("  说明: [?待核验] 表示票据回执超时或结果未获证实，需以刷新后的沙盒状态核验；");
        sb.AppendLine("        [✗失败] 表示该条指令被参数校验或引擎规则拦截，【未在该回合生效】。");
        sb.AppendLine();

        AppendNativeToolCallsSection(sb, runDir, empireIndex, turn);

        sb.AppendLine($"■ 第 {turn} 回合底层引擎指令明细 ({turnActions.Count} 条)");
        if (turnActions.Count == 0)
        {
            sb.AppendLine("  (本回合尚未记录已执行的动作批次，可能模型仍在思考中)");
        }
        else
        {
            int idx = 1;
            foreach (var a in turnActions)
            {
                string pJson = JsonSerializer.Serialize(a.Parameters);
                sb.AppendLine($"  {idx++}. [{a.CategoryTag}] {a.FormattedDescription}   {a.OutcomeLabel}  ({a.DurationMs:F1}ms)");
                sb.AppendLine($"     ActionType: {a.ActionType} | OrderType: {(string.IsNullOrEmpty(a.OrderType) ? "(未生成订单)" : a.OrderType)} | Response: {a.OrderResponse}");
                sb.AppendLine($"     参数: {pJson}");
                sb.AppendLine($"     诊断: {ActionSummaryFormatter.ExplainActionAuditDetail(a.ActionType, a.Parameters, a.Succeeded, a.OrderResponse, a.Message)}");
                sb.AppendLine();
            }
        }

        var recentFails = allEmpireActions
            .Where(a => a.Outcome == ActionOutcomeKind.Failed)
            .TakeLast(8)
            .Reverse()
            .ToList();

        if (recentFails.Count > 0)
        {
            sb.AppendLine($"■ E{empireIndex} 最近失败指令速查（最新 {recentFails.Count} 条）");
            foreach (var f in recentFails)
            {
                sb.AppendLine($"  · T{f.Turn} [{f.ActionType}] {f.FormattedDescription}");
                sb.AppendLine($"    → {ActionSummaryFormatter.ExplainActionAuditDetail(f.ActionType, f.Parameters, f.Succeeded, f.OrderResponse, f.Message)}");
            }
        }

        return sb.ToString();
    }

    private static void AppendNativeToolCallsSection(StringBuilder sb, string runDir, int empireIndex, int turn)
    {
        if (string.IsNullOrEmpty(runDir) || turn <= 0)
            return;

        string toolCallsPath = Path.Combine(runDir, "tool_calls.jsonl");
        if (!IsSafeRegularFile(toolCallsPath, runDir))
            return;

        var matched = new List<string>();
        try
        {
            using var fs = new FileStream(toolCallsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                int t = r.TryGetProperty("Turn", out var tp) && tp.ValueKind == JsonValueKind.Number ? tp.GetInt32() : -1;
                int e = r.TryGetProperty("EmpireIndex", out var ep) && ep.ValueKind == JsonValueKind.Number ? ep.GetInt32() : -1;
                if (t != turn || e != empireIndex) continue;

                int round = r.TryGetProperty("Round", out var rp) && rp.ValueKind == JsonValueKind.Number ? rp.GetInt32() : 0;
                string tool = r.TryGetProperty("ToolName", out var np) && np.ValueKind == JsonValueKind.String ? (np.GetString() ?? "") : "";
                bool ok = r.TryGetProperty("Succeeded", out var sp) && sp.ValueKind == JsonValueKind.True;
                bool degraded = r.TryGetProperty("DegradedSoftGatePass", out var dp) && dp.ValueKind == JsonValueKind.True;
                string err = r.TryGetProperty("ErrorCode", out var erp) && erp.ValueKind == JsonValueKind.String ? (erp.GetString() ?? "") : "";
                double ms = r.TryGetProperty("DurationMs", out var msp) && msp.ValueKind == JsonValueKind.Number ? msp.GetDouble() : 0;
                string diff = r.TryGetProperty("StateDiffSummary", out var dfp) && dfp.ValueKind == JsonValueKind.String ? (dfp.GetString() ?? "") : "";
                string args = r.TryGetProperty("ArgumentsJson", out var agp) && agp.ValueKind == JsonValueKind.String ? (agp.GetString() ?? "{}") : "{}";
                if (args.Length > 140) args = args[..140] + "...";

                string badge = ok
                    ? (degraded ? "[✓软门禁降级放行]" : "[✓成功]")
                    : $"[✗拒绝:{err}]";
                matched.Add($"  · [R{round}] {tool} {badge} ({ms:F1}ms) args={args}{(string.IsNullOrWhiteSpace(diff) ? "" : $" | diff={diff}")}");
            }
        }
        catch (Exception ex)
        {
            // Ignore mid-write parse failures
            RecordInspectorError("nativeToolCalls", ex);
        }

        if (matched.Count > 0)
        {
            sb.AppendLine($"■ 第 {turn} 回合原生 Tool Calls 轨迹 ({matched.Count} 次调用)");
            foreach (string m in matched)
                sb.AppendLine(m);
            sb.AppendLine();
        }
    }

    private static string BuildMemoryAndDiplomacyText(
        int empireIndex,
        int turn,
        EmpireCompleteHumanView? view,
        List<DiplomaticTelegramDto> telegrams,
        string runDir)
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine($"■ E{empireIndex} 跨回合多章节战略笔记本 [L4.1–L4.6]（模型自我维护 · 第 {turn} 回合视图）");

        string notebookMdPath = !string.IsNullOrEmpty(runDir)
            ? Path.Combine(runDir, "memory", $"empire_{empireIndex}_memory.md")
            : string.Empty;

        if (!string.IsNullOrEmpty(notebookMdPath) && IsSafeRegularFile(notebookMdPath, runDir))
        {
            string notebookMd = ReadAllTextSharedSafe(notebookMdPath, runDir);
            if (!string.IsNullOrWhiteSpace(notebookMd))
            {
                sb.AppendLine(notebookMd.Trim());
                sb.AppendLine();
                sb.AppendLine($"■ 外交电报往来 ({telegrams.Count} 封)");
                AppendTelegramList(sb, telegrams);
                return sb.ToString();
            }
        }

        var pad = view?.MemoryScratchpad;
        if (pad == null || (string.IsNullOrWhiteSpace(pad.StrategicGoals) && string.IsNullOrWhiteSpace(pad.GrudgeAndPromiseLedger) && pad.RecentTurnNotes.Count == 0))
        {
            sb.AppendLine("  (当前尚无已归档的战略笔记本文件，开赛后模型通过 save_notes / end_turn 实时写入)");
        }
        else
        {
            sb.AppendLine($"  上次更新回合: T{pad.UpdatedTurn}");
            sb.AppendLine();
            sb.AppendLine("【长期战略目标 (StrategicGoals)】");
            sb.AppendLine(string.IsNullOrWhiteSpace(pad.StrategicGoals) ? "  (空)" : pad.StrategicGoals);
            sb.AppendLine();
            sb.AppendLine("【外交恩怨与承诺账本 (GrudgeAndPromiseLedger)】");
            sb.AppendLine(string.IsNullOrWhiteSpace(pad.GrudgeAndPromiseLedger) ? "  (空)" : pad.GrudgeAndPromiseLedger);
            sb.AppendLine();
            sb.AppendLine($"【近期回合笔记 ({pad.RecentTurnNotes.Count} 条)】");
            foreach (string note in pad.RecentTurnNotes)
            {
                sb.AppendLine($"  · {note}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"■ 外交电报往来 ({telegrams.Count} 封)");
        AppendTelegramList(sb, telegrams);

        return sb.ToString();
    }

    private static void AppendTelegramList(StringBuilder sb, List<DiplomaticTelegramDto> telegrams)
    {
        if (telegrams.Count == 0)
        {
            sb.AppendLine("  (目前尚未收到或发出外交电报——需在地图上接触其他大帝国后方可互通电报)");
            return;
        }

        foreach (var tg in telegrams.Take(20))
        {
            string to = tg.IsPublicBroadcast || tg.RecipientEmpireIndex < 0 ? "全体广播" : $"E{tg.RecipientEmpireIndex}";
            sb.AppendLine($"  · [T{tg.Turn}] E{tg.SenderEmpireIndex} → {to} | 主题: {tg.Subject}");
            sb.AppendLine($"    {tg.Message}");
        }
    }

    private static string BuildRawIoText(int empireIndex, int turn, List<LlmCallHistoryEntry> calls, string empTurnDir, string runDir)
    {
        var sb = new StringBuilder(4096);
        if (calls.Count == 0 || string.IsNullOrEmpty(empTurnDir) || string.IsNullOrEmpty(runDir))
        {
            sb.AppendLine($"第 {turn} 回合 E{empireIndex} 暂无归档的原始提示词/响应文件。");
            return sb.ToString();
        }

        var lastCall = calls[^1];
        string respPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, lastCall.RelativeResponsePath, $"call_{lastCall.CallIndexWithinTurn:D2}_response.txt");
        string promptPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, lastCall.RelativePromptPath, $"call_{lastCall.CallIndexWithinTurn:D2}_prompt.md");
        string respName = !string.IsNullOrEmpty(respPath) ? Path.GetFileName(respPath) : $"call_{lastCall.CallIndexWithinTurn:D2}_response.txt";
        string promptName = !string.IsNullOrEmpty(promptPath) ? Path.GetFileName(promptPath) : $"call_{lastCall.CallIndexWithinTurn:D2}_prompt.md";

        sb.AppendLine($"■ 原始 JSON 响应 ({respName})");
        sb.AppendLine(IsSafeRegularFile(respPath, runDir) ? ReadAllTextSharedSafe(respPath, runDir) : "(文件不存在)");
        sb.AppendLine();
        sb.AppendLine($"══════════════════════════════════════════════");
        sb.AppendLine($"■ 输入提示词全文 ({promptName})");
        if (IsSafeRegularFile(promptPath, runDir))
        {
            string prompt = ReadAllTextSharedSafe(promptPath, runDir);
            // Keep UI super snappy even for huge prompts
            sb.AppendLine(prompt.Length > 28000 ? prompt[..28000] + "\r\n... (提示词较长已截断显示，完整文件见本地 runs 目录)" : prompt);
        }
        else
        {
            sb.AppendLine("(文件不存在)");
        }

        return sb.ToString();
    }

    internal static bool ShouldApplyLoadedBundle(
        long requestGeneration,
        long currentGeneration,
        int? selectedEmpireIndex,
        int inspectedTurn,
        int loadedEmpireIndex,
        int loadedTurn) =>
        requestGeneration == currentGeneration &&
        selectedEmpireIndex == loadedEmpireIndex &&
        inspectedTurn == loadedTurn;

    internal static bool IsSafeRegularFile(string path, string? boundaryDir = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;
        try
        {
            string fullPath = Path.GetFullPath(path);
            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            if (!string.IsNullOrEmpty(boundaryDir))
            {
                string boundCanonical = Path.GetFullPath(boundaryDir);
                string boundTrim = boundCanonical.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string boundCheck = boundTrim.Length == 2 && boundTrim[1] == ':'
                    ? boundTrim + Path.DirectorySeparatorChar
                    : boundTrim;
                if (string.IsNullOrEmpty(boundCheck) || !Directory.Exists(boundCheck))
                    return false;
                if ((File.GetAttributes(boundCheck) & FileAttributes.ReparsePoint) != 0)
                    return false;
                string boundPrefix = boundCheck.EndsWith(Path.DirectorySeparatorChar)
                    ? boundCheck
                    : boundCheck + Path.DirectorySeparatorChar;
                if (!fullPath.StartsWith(boundPrefix, StringComparison.OrdinalIgnoreCase))
                    return false;

                string? cur = Path.GetDirectoryName(fullPath);
                while (!string.IsNullOrEmpty(cur))
                {
                    string curTrim = cur.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string curCheck = curTrim.Length == 2 && curTrim[1] == ':'
                        ? curTrim + Path.DirectorySeparatorChar
                        : curTrim;
                    if ((File.GetAttributes(curCheck) & FileAttributes.ReparsePoint) != 0)
                        return false;
                    if (string.Equals(curCheck, boundCheck, StringComparison.OrdinalIgnoreCase))
                        break;
                    if (!curCheck.StartsWith(boundPrefix, StringComparison.OrdinalIgnoreCase))
                        return false;
                    cur = Path.GetDirectoryName(curCheck);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            RecordInspectorError("isSafeRegularFile", ex);
            return false;
        }
    }

    private static string ReadAllTextSharedSafe(string path, string? boundaryDir = null)
    {
        if (!IsSafeRegularFile(path, boundaryDir))
            return "(已跳过不可用或符号链接文件)";
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            return sr.ReadToEnd();
        }
        catch (Exception ex)
        {
            return $"(读取失败: {ex.Message})";
        }
    }
}
