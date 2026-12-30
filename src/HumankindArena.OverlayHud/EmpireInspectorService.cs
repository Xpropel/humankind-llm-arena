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
            : (snap.Empires.FirstOrDefault(e => e.EmpireIndex == empireIndex)?.FactionDisplay ?? "Unknown culture");

        int? era = view?.EraAndCulture.CurrentEraIndex
            ?? snap.Empires.FirstOrDefault(e => e.EmpireIndex == empireIndex)?.EraIndex;
        string eraLabel = era is int e ? $"Era {e}" : "Era unknown";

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
            HeaderSubtitle = $"E{empireIndex} {cultureName} · {eraLabel} · Turn {turn}",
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
            sb.AppendLine($"Full empire view unavailable for turn {turn}.");
            if (row != null)
            {
                string latest = snap.CurrentTurn > 0 ? $" (T{snap.CurrentTurn})" : string.Empty;
                sb.AppendLine($"Latest overview{latest} · E{row.EmpireIndex} {row.FactionDisplay} · Era {row.EraIndex}");
                sb.AppendLine($"  Fame {row.Fame?.ToString("F0") ?? "unknown"} | Rank {row.FameRank?.ToString() ?? "unknown"}");
                sb.AppendLine($"  Cities {row.CityCount}/{row.CityCap} | Territories {row.TerritoryCount} | Armies {row.ArmyCount}");
                sb.AppendLine($"  Money {row.MoneyStock?.ToString("F0") ?? "unknown"} ({row.MoneyNet?.ToString("+0.#;-0.#;0") ?? "?"}/turn) | Influence {row.InfluenceStock?.ToString("F0") ?? "unknown"} ({row.InfluenceNet?.ToString("+0.#;-0.#;0") ?? "?"}/turn)");
                sb.AppendLine($"  Science {row.ResearchNet?.ToString("F1") ?? "?"}/turn | Stability {(row.Stability is float stability ? $"{stability:F0}%" : "unknown")}");
            }
            return sb.ToString();
        }

        var m = view.Meta;
        var era = view.EraAndCulture;
        var eco = view.Economy;
        static string Amount(float? value,decimal? exact=null) =>
            exact?.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture) ??
            (value is float n && float.IsFinite(n) ? n.ToString("R",System.Globalization.CultureInfo.InvariantCulture) : "unknown");
        static string Eta(float? t) => t is >= 0 and < int.MaxValue
            ? t == 1 ? "est. 1 turn" : $"est. {Amount(t)} turns"
            : "ETA unknown";
        string faction = ActionSummaryFormatter.FormatFactionDisplay(era.CurrentFactionName, era.CurrentFactionLocalizedName, era.CurrentEraIndex);

        sb.AppendLine($"■ E{empireIndex} {faction} ({era.AffinityOrientation}) · Turn {m.Turn}");
        string stars = era.EraStarsRequired > 0 ? $"{era.EraStarsEarned}/{era.EraStarsRequired}" : $"{era.EraStarsEarned}";
        sb.AppendLine($"  Fame {Amount(m.OwnFame,m.OwnFameExact)} ({(m.OwnFameRank >= 0 ? $"rank {m.OwnFameRank + 1}" : "rank unknown")}) | Era {era.CurrentEraIndex} {era.CurrentEraName} | Era Stars ★{stars}{(era.IsNextEraUnlocked == true ? " [next era unlocked]" : "")}");
        sb.AppendLine($"  {(m.IsAlive ? "Active" : "Eliminated")} | In battle: {(m.IsInBattle == true ? "yes" : m.IsInBattle == false ? "no" : "unknown")} | Turn blockers: {m.MandatoryTurnBlockers.Count}");
        sb.AppendLine();

        sb.AppendLine("■ Economy and population");
        sb.AppendLine($"  Money {Amount(eco.MoneyStock,eco.MoneyStockExact)} (net {Amount(eco.MoneyNet,eco.MoneyNetExact)}/turn, unit upkeep {Amount(eco.UnitCollectionUpkeep,eco.UnitCollectionUpkeepExact)})");
        sb.AppendLine($"  Influence {Amount(eco.InfluenceStock,eco.InfluenceStockExact)} (net {Amount(eco.InfluenceNet,eco.InfluenceNetExact)}/turn)");
        sb.AppendLine($"  Science {Amount(eco.ResearchNet,eco.ResearchNetExact)}/turn | Faith {Amount(eco.FaithTotal,eco.FaithTotalExact)} | Stability {(eco.Stability.HasValue ? Amount(eco.Stability)+"%" : "unknown")} | City cap {eco.CityCountingTowardCap}/{eco.CityCap}");
        sb.AppendLine($"  Population in cities {eco.TotalCitiesPopulation} / in armies {eco.TotalArmiesPopulation} | Strategic resources {eco.ExtractedStrategicsCount} / luxuries {eco.ExtractedLuxuriesCount}");
        sb.AppendLine();

        var activeStars = era.EraStars;
        sb.AppendLine("■ Era Star progress");
        if (activeStars.Count == 0)
        {
            sb.AppendLine("  No Era Star data available.");
        }
        else
        {
            foreach (var st in activeStars)
            {
                string name = !string.IsNullOrWhiteSpace(st.LocalizedName) ? st.LocalizedName : st.Orientation;
                bool full=st.MaxLevel>0 && st.UnlockedLevel>=st.MaxLevel;
                string next = full ? "max level" :
                    $"next at {Amount(st.NextThreshold,st.NextThresholdExact)}, reward {(st.FameRewardKnown == true ? Amount(st.FameReward,st.FameRewardExact)+" Fame" : "unknown")}";
                sb.AppendLine($"  · {name} | Level {st.UnlockedLevel}/{st.MaxLevel} | Score {Amount(st.CurrentScore,st.CurrentScoreExact)}, {next}");
            }
        }
        sb.AppendLine();

        sb.AppendLine($"■ Cities and outposts ({view.Settlements.Count})");
        if (view.Settlements.Count == 0)
        {
            sb.AppendLine("  No cities or outposts listed.");
        }
        else
        {
            foreach (var s in view.Settlements)
            {
                string capTag = s.IsCapital ? " [Capital]" : "";
                sb.AppendLine($"  · {s.Name}{capTag} ({s.Status}) GUID={s.SettlementGuid} | Territory #{s.MainTerritoryIndex} | Attached territories: {s.AttachedTerritoryIndices.Count}");
                sb.AppendLine($"    Population {s.Population:F0}/{s.PopulationLimit:F0} | Stability {s.StabilityCurrent:F0}% → {s.StabilityTarget:F0}% | Districts {s.Districts.Count} | Infrastructure {s.BuiltInfrastructures.Count}");
                sb.AppendLine($"    Food {s.Yields.Food:F0} · Industry {s.Yields.Industry:F0} · Money {s.Yields.Money:F0} · Science {s.Yields.Science:F0} · Influence {s.Yields.Influence:F0}");
                if (s.ConstructionQueue.Count > 0)
                {
                    var q0 = s.ConstructionQueue[0];
                    string qName = !string.IsNullOrWhiteSpace(q0.LocalizedName) ? q0.LocalizedName : ActionSummaryFormatter.FormatEntityName(q0.DefinitionName);
                    sb.AppendLine($"    Queue head · {qName} ({Amount(q0.InvestedProduction,q0.InvestedProductionExact)}/{Amount(q0.ProductionCost,q0.ProductionCostExact)}, {Eta(q0.TurnsRemainingEstimate)}) | Queue length {s.ConstructionQueue.Count}");
                }
                else
                {
                    sb.AppendLine("    Construction queue empty.");
                }
            }
        }
        sb.AppendLine();

        sb.AppendLine($"■ Research · {view.Technology.CompletedCount} completed | {Amount(eco.ResearchNet,eco.ResearchNetExact)} Science/turn");
        if (view.Technology.Queue.Count > 0)
        {
            foreach (var q in view.Technology.Queue.Take(3))
            {
                string tName = !string.IsNullOrWhiteSpace(q.LocalizedName) ? q.LocalizedName : ActionSummaryFormatter.FormatEntityName(q.DefinitionName);
                sb.AppendLine($"  · #{q.QueueIndex + 1} {tName} ({Amount(q.InvestedScience,q.InvestedScienceExact)}/{Amount(q.Cost,q.CostExact)}, {Eta(q.TurnsRemainingEstimate)})");
            }
        }
        else
        {
            sb.AppendLine("  Research queue empty.");
        }
        sb.AppendLine();

        sb.AppendLine($"■ Armies ({view.Military.OwnArmies.Count}) | Total combat strength {view.Military.TotalCombatStrength:F0}");
        if (view.Military.OwnArmies.Count == 0)
        {
            sb.AppendLine("  No active armies listed.");
        }
        else
        {
            foreach (var a in view.Military.OwnArmies)
            {
                string mode = a.IsAutoExplore == true ? "Auto-explore on" : (a.GoToDestinationTileIndex >= 0 ? $"Destination tile #{a.GoToDestinationTileIndex}" : a.IsAutoExplore == false ? "Auto-explore off" : "Status unknown");
                string units = string.Join(", ", a.Units.Select(u => !string.IsNullOrWhiteSpace(u.LocalizedName) ? u.LocalizedName : ActionSummaryFormatter.FormatEntityName(u.DefinitionName)));
                sb.AppendLine($"  · Army #{a.ArmyGuid} | Tile #{a.TileIndex} (territory #{a.TerritoryIndex}) | Strength {a.CombatStrength:F0} | HP {a.HealthRatio * 100:F0}% | {mode}");
                if (!string.IsNullOrEmpty(units))
                    sb.AppendLine($"    Units ({a.Units.Count}): {units}");
            }
        }

        if (view.Military.ActiveBattles.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"■ Active battles ({view.Military.ActiveBattles.Count})");
            static string FormatBattleSide(int idx) => idx >= 0 ? $"E{idx}" : "?";
            foreach (var b in view.Military.ActiveBattles)
            {
                sb.AppendLine($"  · Battle #{b.BattleGuid} ({b.BattleType}, {b.BattleState}) | Attacker {FormatBattleSide(b.AttackerEmpireIndex)} vs. defender {FormatBattleSide(b.DefenderEmpireIndex)} | Round {b.CurrentRound}/{b.MaximumRoundCount}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"■ Diplomacy | Wars {view.Diplomacy.NumberOfWars} · Alliances {view.Diplomacy.NumberOfAlliances}");
        if (view.Diplomacy.MajorRelations.Count == 0)
        {
            sb.AppendLine("  No relations with major empires listed.");
        }
        else
        {
            foreach (var rel in view.Diplomacy.MajorRelations)
            {
                string otherCult = ActionSummaryFormatter.FormatFactionDisplay(rel.OtherFactionName, rel.OtherEmpireName, rel.OtherEraIndex);
                sb.AppendLine($"  · E{rel.OtherEmpireIndex} {otherCult} · {rel.DiplomaticState} | War Support E{empireIndex} {rel.MyWarSupport?.ToString("R") ?? "unknown"} / E{rel.OtherEmpireIndex} {(rel.TheirWarSupportKnown == true ? rel.TheirWarSupport?.ToString("R") : null) ?? "unknown"} | Agreements: {rel.ActiveAgreements}");
            }
        }

        if (m.MandatoryTurnBlockers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"■ Mandatory turn blockers (P0) · {m.MandatoryTurnBlockers.Count}");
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
            sb.AppendLine($"No response recorded for E{empireIndex} on turn {turn}. The model may still be thinking.");
            sb.AppendLine("Select ◀ to check the previous turn.");
            return sb.ToString();
        }

        foreach (var call in calls)
        {
            sb.AppendLine($"══════════════════════════════════════════════");
            sb.AppendLine($"■ Call #{call.CallIndexWithinTurn} (phase {call.SubPhase}) · {call.RequestedModel} ({call.ReasoningEffort})");
            sb.AppendLine($"  {call.TotalElapsedMs / 1000.0:F2}s | Input {call.PromptTokens:N0} tokens ({call.CachedTokens:N0} cached) | Output {call.CompletionTokens:N0} ({call.ReasoningTokens:N0} reasoning)");
            if (call.EstimatedBasePromptTokens > 0)
            {
                sb.AppendLine($"  Estimated prompt tokens · L1 rules {call.Layer1CharterTokens:N0} | L2 state and feed {call.Layer2StateAndFeedTokens:N0} | L3 diplomacy and notes {call.Layer3DiplomacyAndNotesTokens:N0} | L4 memory and actions {call.Layer4MemoryAndActionsTokens:N0} | Base {call.EstimatedBasePromptTokens:N0}");
            }
            if (call.ActiveToolCount > 0 || call.ActiveTools.Count > 0)
            {
                int activeCount = call.ActiveToolCount > 0 ? call.ActiveToolCount : call.ActiveTools.Count;
                sb.AppendLine($"  Tools ({activeCount} active, {call.ExcludedToolCount} excluded): {string.Join(", ", call.ActiveTools)}");
            }
            sb.AppendLine($"  Response parsing: {(call.ParseSucceeded ? "OK" : $"failed ({call.ParseError})")} | Commands: {call.CommandCount}");
            if (call.ConsultedTopics.Count > 0)
                sb.AppendLine($"  Manual topics (read_manual): {string.Join(", ", call.ConsultedTopics)}");
            sb.AppendLine();
            sb.AppendLine("Turn summary (TurnSummary)");
            sb.AppendLine(string.IsNullOrWhiteSpace(call.TurnSummary) ? "(No summary)" : call.TurnSummary);
            sb.AppendLine();

            string reasoningPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, call.RelativeReasoningPath, $"call_{call.CallIndexWithinTurn:D2}_reasoning.md");
            sb.AppendLine("Model reasoning (reasoning_content)");
            if (!string.IsNullOrEmpty(reasoningPath) && !string.IsNullOrEmpty(runDir) && IsSafeRegularFile(reasoningPath, runDir))
            {
                string content = ReadAllTextSharedSafe(reasoningPath, runDir);
                sb.AppendLine(string.IsNullOrWhiteSpace(content) ? "(No reasoning returned for this call)" : content);
            }
            else
            {
                sb.AppendLine("(No local reasoning file available)");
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
        sb.AppendLine($"■ E{empireIndex} · Action history (excluding end_turn and read-only queries)");
        sb.AppendLine($"  Total {stats.total} | ✓ Success {stats.succeeded} | ? Unverified {stats.pendingVerification} | ✗ Failed {stats.failed}");
        sb.AppendLine("  Unverified actions may still have taken effect. Check the latest state before acting.");
        sb.AppendLine("  Failed actions did not pass validation or game rules.");
        sb.AppendLine();

        AppendNativeToolCallsSection(sb, runDir, empireIndex, turn);

        sb.AppendLine($"■ Turn {turn} · Action records ({turnActions.Count})");
        if (turnActions.Count == 0)
        {
            sb.AppendLine("  No actions recorded for this turn.");
        }
        else
        {
            int idx = 1;
            foreach (var a in turnActions)
            {
                string pJson = JsonSerializer.Serialize(a.Parameters);
                sb.AppendLine($"  {idx++}. [{a.CategoryTag}] {a.FormattedDescription}   {a.OutcomeLabel}  ({a.DurationMs:F1}ms)");
                sb.AppendLine($"     ActionType: {a.ActionType} | OrderType: {(string.IsNullOrEmpty(a.OrderType) ? "(none)" : a.OrderType)} | Response: {a.OrderResponse}");
                sb.AppendLine($"     Parameters: {pJson}");
                sb.AppendLine($"     Details: {ActionSummaryFormatter.ExplainActionAuditDetail(a.ActionType, a.Parameters, a.Succeeded, a.OrderResponse, a.Message)}");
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
            sb.AppendLine($"■ E{empireIndex} · Recent failures ({recentFails.Count})");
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
                    ? (degraded ? "[✓ Soft gate pass (degraded)]" : "[✓ Success]")
                    : $"[✗ Rejected: {err}]";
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
            sb.AppendLine($"■ Turn {turn} · Tool calls ({matched.Count})");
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
        sb.AppendLine($"■ E{empireIndex} · Strategic notebook [L4.1–L4.6] · Viewing turn {turn}");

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
                sb.AppendLine($"■ Telegrams · Showing {Math.Min(20, telegrams.Count)} of {telegrams.Count}");
                AppendTelegramList(sb, telegrams);
                return sb.ToString();
            }
        }

        var pad = view?.MemoryScratchpad;
        if (pad == null || (string.IsNullOrWhiteSpace(pad.StrategicGoals) && string.IsNullOrWhiteSpace(pad.GrudgeAndPromiseLedger) && pad.RecentTurnNotes.Count == 0))
        {
            sb.AppendLine("  No notebook available. The model can add notes with save_notes or end_turn.");
        }
        else
        {
            sb.AppendLine($"  Last updated on turn {pad.UpdatedTurn}");
            sb.AppendLine();
            sb.AppendLine("Long-term goals (StrategicGoals)");
            sb.AppendLine(string.IsNullOrWhiteSpace(pad.StrategicGoals) ? "  (Empty)" : pad.StrategicGoals);
            sb.AppendLine();
            sb.AppendLine("Grievances and promises (GrudgeAndPromiseLedger)");
            sb.AppendLine(string.IsNullOrWhiteSpace(pad.GrudgeAndPromiseLedger) ? "  (Empty)" : pad.GrudgeAndPromiseLedger);
            sb.AppendLine();
            sb.AppendLine($"Recent turn notes ({pad.RecentTurnNotes.Count})");
            foreach (string note in pad.RecentTurnNotes)
            {
                sb.AppendLine($"  · {note}");
            }
        }

        sb.AppendLine();
                sb.AppendLine($"■ Telegrams · Showing {Math.Min(20, telegrams.Count)} of {telegrams.Count}");
        AppendTelegramList(sb, telegrams);

        return sb.ToString();
    }

    private static void AppendTelegramList(StringBuilder sb, List<DiplomaticTelegramDto> telegrams)
    {
        if (telegrams.Count == 0)
        {
            sb.AppendLine("  No telegrams recorded.");
            return;
        }

        foreach (var tg in telegrams.Take(20))
        {
            string to = tg.IsPublicBroadcast || tg.RecipientEmpireIndex < 0 ? "Broadcast" : $"E{tg.RecipientEmpireIndex}";
            sb.AppendLine($"  · [T{tg.Turn}] E{tg.SenderEmpireIndex} → {to} | Subject: {tg.Subject}");
            sb.AppendLine($"    {tg.Message}");
        }
    }

    private static string BuildRawIoText(int empireIndex, int turn, List<LlmCallHistoryEntry> calls, string empTurnDir, string runDir)
    {
        var sb = new StringBuilder(4096);
        if (calls.Count == 0 || string.IsNullOrEmpty(empTurnDir) || string.IsNullOrEmpty(runDir))
        {
            sb.AppendLine($"No archived prompt or response for E{empireIndex} on turn {turn}.");
            return sb.ToString();
        }

        var lastCall = calls[^1];
        string respPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, lastCall.RelativeResponsePath, $"call_{lastCall.CallIndexWithinTurn:D2}_response.txt");
        string promptPath = ResolveSafeCallArtifactPath(runDir, empTurnDir, lastCall.RelativePromptPath, $"call_{lastCall.CallIndexWithinTurn:D2}_prompt.md");
        string respName = !string.IsNullOrEmpty(respPath) ? Path.GetFileName(respPath) : $"call_{lastCall.CallIndexWithinTurn:D2}_response.txt";
        string promptName = !string.IsNullOrEmpty(promptPath) ? Path.GetFileName(promptPath) : $"call_{lastCall.CallIndexWithinTurn:D2}_prompt.md";

        sb.AppendLine($"■ Raw JSON response ({respName})");
        sb.AppendLine(IsSafeRegularFile(respPath, runDir) ? ReadAllTextSharedSafe(respPath, runDir) : "(File unavailable)");
        sb.AppendLine();
        sb.AppendLine($"══════════════════════════════════════════════");
        sb.AppendLine($"■ Prompt ({promptName})");
        if (IsSafeRegularFile(promptPath, runDir))
        {
            string prompt = ReadAllTextSharedSafe(promptPath, runDir);
            // Keep UI super snappy even for huge prompts
            sb.AppendLine(prompt.Length > 28000 ? prompt[..28000] + "\r\n… (Preview truncated. See the local runs folder for the full prompt.)" : prompt);
        }
        else
        {
            sb.AppendLine("(File unavailable)");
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
            return "(Skipped an unavailable file or symbolic link)";
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            return sr.ReadToEnd();
        }
        catch (Exception ex)
        {
            return $"(Read failed: {ex.Message})";
        }
    }
}
