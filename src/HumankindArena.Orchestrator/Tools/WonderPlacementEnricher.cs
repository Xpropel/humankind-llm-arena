using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// v0.6.5 (P0-3 / DTO-002 / ACT-02 / RND-003): per-turn "view enrichment" that moves the read-only wonder
/// placement pre-check from an on-demand bridge tool into the Round-1 view preparation phase.
///
/// For every <c>CanClaimNow</c> wonder of the viewer (at most <see cref="MaxWondersPerTurn"/>) the existing
/// read-only bridge endpoint <c>POST /api/v1/empires/{i}/wonder-placement-preview</c> (via
/// <see cref="BridgeApiClient.TryPreviewWonderPlacementAsync"/>, implemented by the Batch-2
/// <c>WonderPlacementPreviewOrders</c>; <c>SettlementGuid = 0</c> evaluates every own settlement exactly like the
/// human claim/placement cursor) is queried and the result is written back onto
/// <see cref="ArtificialWonderDto"/>:
/// <c>ValidPlacementSitesKnown / ValidPlacementSiteCount / ValidPlacementCityCount</c>.
/// This makes the already-existing fail-closed consumers effective BEFORE the model can spend Influence:
/// the <c>claim_wonder</c> palette gate (<c>ActionAvailabilityEvaluator</c>), the
/// <c>WonderNoValidPlacementSite</c> claim pre-check (<c>MilitaryAndSocietyValidator</c>), the <c>[L2.8]</c>
/// prompt row (<c>PlacementPreCheck=READY(n)/BLOCKED(0)</c>), the wonders panel and <c>map_city</c> warnings.
///
/// Guarantees (viewer-safe, deterministic, fairness-neutral):
///  - fail-closed: no bridge / older bridge (404) / timeout / engine rejection keeps missing values unknown (never a
///    fabricated count); <see cref="ArtificialWonderDto"/> defaults are never overwritten with a guess;
///  - at most ONE preview request per (run directory, turn, empire, wonder definition). The per-turn cache is
///    invalidated as soon as the owned settlement/territory set changes (v0.6.7 / O-H5: a mid-turn city foundation or
///    annexation must never keep a stale 0-site verdict hiding <c>claim_wonder</c>), and Bridge FAILURES are never
///    cached for the turn (a transient outage must recover across wake-up/enrichment passes);
///  - bounded latency/concurrency: per-call timeout <see cref="PerCallTimeoutMs"/> is aligned ABOVE the Bridge
///    wonder-placement main-thread queue timeout (2,500 ms) so a queued preview receives the Bridge's fail-closed
///    response instead of racing the client; whole-turn budget <see cref="TotalBudgetMs"/>; global in-flight cap
///    <see cref="MaxConcurrentPreviewRequests"/> (4 empires starting a turn together can no longer flood the single
///    Unity main-thread order queue); fail-fast breaker <see cref="FailFastAfterConsecutiveFailures"/> failures;
///  - no game orders, no Influence spend, no claim-state mutation (pure read); only viewer-owned data.
///
/// This file also hosts <see cref="ContinuationPromptBudget"/> (in-turn continuation-context budget helper).
/// </summary>
internal static partial class WonderPlacementEnricher
{
    /// <summary>Hard cap on per-turn wonder placement previews (fairness/action-budget parity for all empires).</summary>
    internal const int MaxWondersPerTurn = 8;

    /// <summary>
    /// v0.6.7 (O-H5): per-wonder HTTP timeout. The Bridge executes this read-only preview on the Unity main thread and
    /// queues each request for up to <c>WonderPlacementPreviewOrders.TimeoutMs = 2,500 ms</c> before it fail-closes.
    /// v0.6.6 used 900 ms here, i.e. the client gave up ~1.6 s BEFORE the Bridge could answer; under turn-start
    /// contention (4 empires × up to 8 wonders each hitting the single main-thread queue) that produced client-side
    /// cancellations/circuit-breaks and cached the failure for the whole turn. The client timeout must stay ABOVE the
    /// Bridge queue timeout so a queued preview receives the Bridge's own fail-closed response instead of racing it.
    /// </summary>
    internal const int PerCallTimeoutMs = 3_000;

    /// <summary>
    /// v0.6.8 (V67-H5): per-empire active execution latency budget across wonder previews (EXCLUDING fleet semaphore
    /// queue wait time). Raised from 4,000 ms to 15,000 ms so all 4 parallel empires fairly evaluate their claimable
    /// wonders without a 1.4 s starvation window, while still capping worst-case stall via the fail-fast breaker.
    /// </summary>
    internal const int TotalBudgetMs = 15_000;

    /// <summary>
    /// Clean cumulative cap on waiting for <see cref="PreviewConcurrencyGate"/> across one empire's enrichment pass
    /// (separate from <see cref="TotalBudgetMs"/> so turn-start semaphore queuing does not starve later empires'
    /// execution window, while still bounding total wall-clock wait).
    /// </summary>
    private const int MaxQueueWaitMs = 15_000;

    /// <summary>
    /// Minimum time worth STARTING one preview call with. Keeping this ABOVE the Bridge's 2,500 ms main-thread queue
    /// timeout guarantees every actually-issued preview call is allowed to wait for the Bridge's own fail-closed answer
    /// (never a shorter client-side cancellation), even near the end of the whole-turn budget.
    /// </summary>
    private const int MinPerCallTimeoutMs = 2_600;

    /// <summary>Consecutive bridge failures after which the remaining wonders are skipped for this turn.</summary>
    internal const int FailFastAfterConsecutiveFailures = 2;

    /// <summary>
    /// v0.6.7 (O-H5): global cap on concurrently in-flight wonder-placement preview requests across ALL empires.
    /// Four empires start their turn at the same time (plus wake-up sub-phases) and each may preview up to eight
    /// wonders; without this cap dozens of HTTP calls can pile onto the single Unity main-thread order queue at once.
    /// Per-empire previews are already sequential — this bounds the fleet-wide fan-in.
    /// </summary>
    internal const int MaxConcurrentPreviewRequests = 2;

    private static readonly SemaphoreSlim PreviewConcurrencyGate =
        new(MaxConcurrentPreviewRequests, MaxConcurrentPreviewRequests);

    private readonly record struct PlacementSites(bool Known, int Sites, int Cities, WonderPlacementPreviewDto? Source = null);

    private sealed class EmpireTurnCache
    {
        public int Turn;
        public int SandboxFrame;
        public long? ObservationSequence;

        /// <summary>
        /// Fingerprint of the current owner, territory identities, activities, occupied tiles and
        /// wonder status. When it changes mid-turn the cached placement verdicts are stale and are dropped.
        /// </summary>
        public string PlacementSignature = string.Empty;

        public readonly Dictionary<string, PlacementSites> ByDefinition = new(StringComparer.Ordinal);
    }

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, EmpireTurnCache> CacheByRunEmpire = new(StringComparer.Ordinal);

    /// <summary>Per-turn enrichment telemetry/console summary (also used by offline unit tests).</summary>
    internal readonly record struct EnrichmentSummary(
        int ClaimableWonders,
        int Evaluated,
        int Known,
        int BlockedZeroSites,
        int Failed,
        bool BudgetExhausted,
        string SkipReason,
        long ElapsedMs)
    {
        internal string ToLogLine() =>
            $"claimable={ClaimableWonders}, evaluated={Evaluated}, known={Known} (blocked0={BlockedZeroSites}), failed={Failed}, " +
            $"elapsed={ElapsedMs}ms" +
            (BudgetExhausted ? ", budgetExhausted=true" : string.Empty) +
            (string.IsNullOrEmpty(SkipReason) ? string.Empty : $", skip={SkipReason}");
    }

    // EnrichAsync, BuildPlacementSignature, and BuildSites live in WonderPlacementEnricher.Execution.cs
    // so both partial files stay comfortably <= 650 lines.

    /// <summary>
    /// Pure, unit-testable write-back of one placement preview onto a wonder DTO. Returns true only when the
    /// preview genuinely succeeded and the engine tile count is known; failure keeps the DTO fail-closed defaults.
    /// </summary>
    internal static bool ApplyPreviewResult(ArtificialWonderDto? wonder, WonderPlacementPreviewDto? preview, int turn = -1)
    {
        if (wonder == null || preview == null || !preview.Succeeded || preview.ValidTileCount is null or <0)
            return false;
        ApplySites(wonder, BuildSites(preview));
        if (turn >= 0 && preview.EmpireIndex >= 0 && !string.IsNullOrWhiteSpace(wonder.DefinitionName))
            WonderPlacementSiteRegistry.RecordFromPreview(preview.EmpireIndex, turn, wonder.DefinitionName, preview);
        return true;
    }

    /// <summary>Writes a cached/fresh <see cref="PlacementSites"/> onto the DTO (fail-closed when unknown).</summary>
    private static void ApplySites(ArtificialWonderDto wonder, PlacementSites sites)
    {
        wonder.ValidPlacementSitesKnown = sites.Known ? true : null;
        wonder.ValidPlacementSiteCount = sites.Known && sites.Sites>=0 ? sites.Sites : null;
        wonder.ValidPlacementCityCount = sites.Known && sites.Cities>=0 ? sites.Cities : null;
    }

    /// <summary>
    /// Runs one read-only placement preview under the fleet-wide in-flight cap. Returns <c>null</c> when the whole-turn
    /// budget is exhausted before/while acquiring a bridge slot (not a bridge failure), otherwise the parsed result
    /// (unknown/failed stays fail-closed as <c>Known=false</c>).
    /// </summary>
    private static async Task<PlacementSites?> PreviewOneAsync(
        BridgeApiClient bridge,
        EmpireCompleteHumanView view,
        int empireIndex,
        int turn,
        string definitionName,
        Stopwatch execStopwatch,
        Stopwatch waitStopwatch,
        CancellationToken ct)
    {
        int remainingExecMs = TotalBudgetMs - (int)execStopwatch.ElapsedMilliseconds;
        if (remainingExecMs < MinPerCallTimeoutMs)
            return null;
        int remainingWaitMs = MaxQueueWaitMs - (int)waitStopwatch.ElapsedMilliseconds;
        if (remainingWaitMs <= 0)
            return null;

        bool acquired = false;
        try
        {
            waitStopwatch.Start();
            try
            {
                acquired = await PreviewConcurrencyGate
                    .WaitAsync(TimeSpan.FromMilliseconds(remainingWaitMs), ct)
                    .ConfigureAwait(false);
            }
            finally
            {
                waitStopwatch.Stop();
            }
            if (!acquired)
                return null; // queue wait cap spent waiting for the shared bridge slot

            execStopwatch.Start();
            remainingExecMs = TotalBudgetMs - (int)execStopwatch.ElapsedMilliseconds;
            if (remainingExecMs < MinPerCallTimeoutMs)
                return null;
            int timeoutMs = Math.Min(remainingExecMs, PerCallTimeoutMs);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            WonderPlacementPreviewDto? preview;
            try
            {
                preview = await bridge.TryPreviewWonderPlacementAsync(
                    empireIndex,
                    new WonderPlacementPreviewRequestDto { DefinitionName=definitionName, SettlementGuid=0,LoadId=view.Meta.LoadId,ExpectedTurn=view.Meta.Turn },
                    cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                return new PlacementSites(false,-1,-1);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [WonderEnrich] Preview unavailable ({ex.GetType().Name}).");
                preview = null;
            }

            if (preview == null || !preview.Succeeded || preview.ValidTileCount is null or <0)
                return new PlacementSites(false, -1, -1);
            if (preview.EmpireIndex != empireIndex || !string.Equals(preview.DefinitionName, definitionName, StringComparison.Ordinal))
                return new PlacementSites(false, -1, -1);
            if (turn != view.Meta.Turn || !PlayerViewBoundary.WonderSitesInScope(view, preview))
                return new PlacementSites(false, -1, -1);
            return BuildSites(preview) with { Source = preview };
        }
        finally
        {
            execStopwatch.Stop();
            if (acquired) PreviewConcurrencyGate.Release();
        }
    }

    private static string CacheKey(string? runDirectory, int empireIndex) => $"{runDirectory ?? string.Empty}|E{empireIndex}";

    /// <summary>
    /// Re-applies the already-cached per-turn placement pre-check onto a refreshed/synthesised view WITHOUT any bridge
    /// call. The coordinator calls this after mid-turn live view refreshes (or mutating-tool view updates) so the
    /// claim_wonder palette gate / validator / panel data source keeps the same turn-stable placement evidence instead
    /// of silently falling back to "not evaluated". Cheap dictionary lookups only; never overwrites bridge-provided data;
    /// never throws. Returns the number of wonders enriched from cache.
    /// </summary>
    internal static int ApplyCachedResults(EmpireCompleteHumanView? view, int empireIndex, int turn, string? runDirectory)
    {
        try
        {
            var wonders = view?.WondersAndProjects?.ArtificialWonders;
            if (wonders == null || PlayerViewBoundary.SupportsLiveOrders(view?.Meta?.BridgeVersion)) return 0;
            if (view?.Meta == null) return 0;
            int sandboxFrame = view.Meta.SandboxFrame;
            long? obsSeq = view.Meta.ObservationSequence;
            string signature = BuildPlacementSignature(view, empireIndex);
            int applied = 0;
            lock (CacheLock)
            {
                if (!CacheByRunEmpire.TryGetValue(CacheKey(runDirectory, empireIndex), out var cache) || cache.Turn != turn)
                    return 0;
                bool obsChanged = obsSeq.HasValue && cache.ObservationSequence != obsSeq;
                if (obsChanged || !string.Equals(cache.PlacementSignature, signature, StringComparison.Ordinal))
                {
                    // v0.6.7 (O-H5) / SR-23r2 (E25): the owned settlement/territory set or observation
                    // sequence changed mid-turn (SandboxFrame alone is permitted for archived caches per
                    // PlayerFreshnessTests). Same-turn verdicts are stale — drop them instead of re-applying.
                    // Also reset any same-turn known flag this cache previously wrote onto the DTO: it is our evidence,
                    // not fresh bridge/extractor evidence, so it must not survive the invalidation as "trusted".
                    cache.ByDefinition.Clear();
                    cache.SandboxFrame = sandboxFrame;
                    cache.ObservationSequence = obsSeq;
                    cache.PlacementSignature = signature;
                    WonderPlacementSiteRegistry.ClearEmpireTurn(empireIndex, turn);
                    foreach (var wonder in wonders)
                    {
                        if (wonder == null || wonder.ValidPlacementSitesKnown!=true) continue;
                        wonder.ValidPlacementSitesKnown = null;
                        wonder.ValidPlacementSiteCount = null;
                        wonder.ValidPlacementCityCount = null;
                    }
                    return 0;
                }
                foreach (var wonder in wonders)
                {
                    if (wonder == null || !wonder.CanClaimNow || wonder.ValidPlacementSitesKnown==true || string.IsNullOrWhiteSpace(wonder.DefinitionName))
                        continue;
                    if (cache.ByDefinition.TryGetValue(wonder.DefinitionName.Trim(), out var sites))
                    {
                        ApplySites(wonder, sites);
                        applied++;
                    }
                }
            }
            return applied;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [WonderEnrich] Cache unavailable ({ex.GetType().Name}).");
            return 0;
        }
    }

    /// <summary>Test hook: clears the per-turn cache so tests are order-independent.</summary>
    internal static void ClearCacheForTesting()
    {
        lock (CacheLock) CacheByRunEmpire.Clear();
        WonderPlacementSiteRegistry.ClearAllForTesting();
    }
}

/// <summary>
/// v0.6.5 (P1-8 / TEL-017): deterministic in-turn continuation-context budget for the native tool-calling loop.
///
/// The Round-1 user prompt is already capped by <c>PromptBudget</c> (≤80,000 chars) and stays byte-identical for
/// every empire, but the *continuation* context (assistant tool calls + accumulated tool results) used to grow
/// unbounded — live telemetry measured continuation prompts up to 252,847 chars / 128,982 prompt tokens, with a
/// single <c>view_panel</c> tool result at 128,924 chars. This helper bounds the continuation-only context
/// (everything after the system message and the Round-1 user prompt) to <see cref="BudgetChars"/> characters after
/// every round, using a fixed, no-randomness, no-timestamp policy:
///
///  - the most recent <see cref="RecentToolResultsKeptFull"/> tool results are preserved first (up to a fixed
///    per-level allowance), older tool results are replaced by an error-preserving deterministic summary;
///  - decision-critical lines (ERROR / FAILED / REJECTED / BLOCKED / MANDATORY / HARD LOCK / DEFERRED / TIMEOUT / …)
///    are always retained inside every compacted summary, and <c>end_turn</c> gate feedback is never compacted
///    below 4,000 chars at the early levels;
///  - v0.6.7 (O-H2): the NEWEST round's <c>reasoning_content</c> is ALWAYS kept byte-identical (DeepSeek/OpenAI
///    thinking-mode tool chains pass the latest reasoning back verbatim); only older reasoning is capped/replaced by
///    the non-empty <c>"[compacted]"</c> marker, and the newest messages are rewritten as little as possible;
///  - v0.6.7 (O-H2): historical tool-call ARGUMENTS are never replaced by a foreign <c>{"_elided":…}</c> key (that is
///    JSON-Schema-invalid: required fields disappear). Arguments keep their original valid-JSON values; only when the
///    normal levels cannot converge does the final fallback apply SEMANTICALLY SAFE compression (same object keys /
///    array shapes / scalar types, over-long string values trimmed with an in-string marker — still valid JSON);
///  - levels escalate deterministically until the continuation context fits, with a no-progress-guarded fallback that
///    strictly shrinks the largest remaining payload each iteration and stops instead of spinning (v0.6.7 / O-C1:
///    the v0.6.6 fallback re-assigned <c>"[compacted]"</c> forever and only ever looked at <c>ToolCalls[^1]</c>).
///
/// Nothing is dropped from the game model: every compaction prints a re-query pointer, and the same policy is
/// applied identically for every empire and model (fairness/determinism).
/// </summary>
internal static partial class ContinuationPromptBudget
{
    /// <summary>Maximum continuation-only context (system message + Round-1 user prompt are budgeted separately).</summary>
    internal const int BudgetChars = 80_000;

    /// <summary>Number of newest tool results kept at full length before older ones are summarised.</summary>
    internal const int RecentToolResultsKeptFull = 6;

    /// <summary>Continuation metrics recorded in <c>llm_calls.jsonl</c> (per call) and <c>turn_metrics.jsonl</c>.</summary>
    internal readonly record struct BudgetMetrics(int RawChars, int Chars, int EstimatedTokens, int CompactedEntries)
    {
        internal int SavedChars => Math.Max(0, RawChars - Chars);

        internal string ToLogLine() =>
            $"raw={RawChars:N0}, budgeted={Chars:N0} (saved={SavedChars:N0}, compacted={CompactedEntries}), estTokens={EstimatedTokens:N0}";
    }

    private static readonly string[] CriticalMarkers =
    {
        "ERROR", "FAILED", "REJECT", "BLOCK", "DENIED", "MANDATORY", "HARD LOCK", "DEFERRED",
        "TIMEOUT", "CRITICAL", "INVALID", "MUST ", "CANNOT", "PENDING",
        "RoundCapNotice", "FINAL ROUND", "AUTO-FINALIZATION"
    };

    /// <summary>
    /// Applies the continuation budget to <paramref name="messages"/> in place (index 0 = system, index 1 = Round-1
    /// user prompt). Returns the measured metrics. Deterministic for a given message list.
    /// </summary>
    internal static BudgetMetrics MeasureIntact(List<LlmChatMessage> messages)
    {
        int n = MeasureChars(messages);
        return new BudgetMetrics(n,n,EstimateTokens(messages),0);
    }

    internal static BudgetMetrics Apply(List<LlmChatMessage>? messages)
    {
        if (messages == null || messages.Count <= 2)
            return new BudgetMetrics(0, 0, 0, 0);

        int rawChars = MeasureChars(messages);
        if (rawChars <= BudgetChars)
            return new BudgetMetrics(rawChars, rawChars, EstimateTokens(messages), 0);

        // Snapshot original payloads so escalating levels can re-summarise from the full text (idempotent).
        var originalToolContents = new Dictionary<int, string>();
        var originalReasoning = new Dictionary<int, string>();
        var originalAssistantContents = new Dictionary<int, string>();
        int newestAssistantIndex = -1;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (IsTool(m) && !string.IsNullOrEmpty(m.Content))
                originalToolContents[i] = m.Content!;
            if (IsAssistant(m))
            {
                newestAssistantIndex = i; // last assistant message = newest round (its reasoning is never compacted)
                if (!string.IsNullOrEmpty(m.ReasoningContent))
                    originalReasoning[i] = m.ReasoningContent!;
                if (!string.IsNullOrEmpty(m.Content))
                    originalAssistantContents[i] = m.Content!;
            }
        }
        var toolIndices = new List<int>(originalToolContents.Keys);
        toolIndices.Sort();
        var assistantIndices = new List<int>(originalReasoning.Keys);
        assistantIndices.Sort();

        // Match 6 Patrol #27 (FB#33): Compact older rounds' history FIRST and water-fill remaining 80K headroom
        // across freshly returned current-round tool results before falling back to uniform Levels 1..6.
        if (TryCompactHistoricalAndWaterFillCurrentRound(
                messages, toolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                out int preCompacted, out int preFinalChars))
        {
            return new BudgetMetrics(rawChars, preFinalChars, EstimateTokens(messages), preCompacted);
        }

        int compacted = 0;
        int finalChars = rawChars;
        for (int level = 1; level <= 6; level++)
        {
            compacted = ApplyLevel(messages, toolIndices, assistantIndices, originalToolContents, originalReasoning, newestAssistantIndex, level);
            finalChars = MeasureChars(messages);
            if (finalChars <= BudgetChars)
                break;
        }

        // v0.6.7 (O-C1): guaranteed-convergence fallback with a hard no-progress guard. Each iteration must strictly
        // reduce the measured continuation size; targets are tried largest-first and skipped when they cannot shrink
        // (reasoning already at the "[compacted]" marker, tool args that are not valid JSON, …). If no target can make
        // real progress the loop BREAKS instead of spinning 200 times like the v0.6.6 implementation (which kept
        // re-assigning "[compacted]" and never looked past ToolCalls[^1]).
        finalChars = TrimLargestContinuationPayloads(messages, finalChars, newestAssistantIndex, ref compacted);

        return new BudgetMetrics(rawChars, finalChars, EstimateTokens(messages), compacted);
    }

    private static int ApplyLevel(
        List<LlmChatMessage> messages,
        List<int> toolIndices,
        List<int> assistantIndices,
        Dictionary<int, string> originalToolContents,
        Dictionary<int, string> originalReasoning,
        int newestAssistantIndex,
        int level)
    {
        int oldToolCap = level switch { 1 => 900, 2 => 700, 3 => 500, 4 => 350, 5 => 250, _ => 160 };
        int recentToolAllowance = level switch { 1 => 40_000, 2 => 24_000, 3 => 16_000, 4 => 10_000, 5 => 6_000, _ => 4_000 };
        int oldReasoningCap = level switch { 1 => 1_200, 2 => 800, 3 => 400, 4 => 300, 5 => 0, _ => 0 };
        // -1 = keep verbatim. Only the TWO newest assistant reasoning blocks can be verbatim; the newest one is ALWAYS
        // kept verbatim regardless of level (v0.6.7 / O-H2: never truncate the latest thinking-mode pass-back block).
        int recentReasoningCap = level >= 5 ? 0 : (level >= 4 ? 300 : -1);
        int oldAssistantContentCap = level switch { 1 => 0, 2 => 4_000, 3 => 2_000, 4 => 1_000, 5 => 600, _ => 300 };
        int recentToolCount = Math.Min(RecentToolResultsKeptFull, toolIndices.Count);
        int recentToolCap = recentToolCount > 0
            ? Math.Clamp(recentToolAllowance / recentToolCount, 400, 12_000)
            : 0;

        int compacted = 0;
        int recentStartIndex = toolIndices.Count - recentToolCount;
        for (int k = 0; k < toolIndices.Count; k++)
        {
            int messageIndex = toolIndices[k];
            var m = messages[messageIndex];
            bool isRecent = k >= recentStartIndex;
            string original = originalToolContents[messageIndex];
            int cap = isRecent ? recentToolCap : oldToolCap;
            if (cap <= 0 || original.Length <= cap)
                continue;
            // end_turn gate feedback is decision-critical: keep a larger head even under later levels.
            if (string.Equals(m.Name, "end_turn", StringComparison.OrdinalIgnoreCase))
                cap = Math.Max(cap, Math.Min(4_000, original.Length));
            string summary = BuildToolSummary(original, cap, m.Name);
            if (!string.Equals(summary, original, StringComparison.Ordinal))
            {
                m.Content = summary;
                compacted++;
            }
        }

        int verbatimAssistantCount = level >= 4 ? 1 : 2;
        int verbatimFrom = Math.Max(0, assistantIndices.Count - verbatimAssistantCount);
        for (int k = 0; k < assistantIndices.Count; k++)
        {
            int messageIndex = assistantIndices[k];
            if (messageIndex == newestAssistantIndex)
                continue; // v0.6.7 (O-H2): the newest round's reasoning_content stays byte-identical
            var m = messages[messageIndex];
            string original = originalReasoning[messageIndex];
            int cap = k >= verbatimFrom ? recentReasoningCap : oldReasoningCap;
            if (cap < 0)
                continue; // keep verbatim
            if (cap == 0)
            {
                // v0.6.6: keep a non-empty reasoning marker instead of null (streaming clients omit
                // null keys; thinking-mode tool chains may reject missing reasoning_content).
                m.ReasoningContent = "[compacted]";
                compacted++;
                continue;
            }
            if (original.Length <= cap)
                continue;
            m.ReasoningContent = original[..cap] + "\n[reasoning truncated to fit the 80K in-turn continuation budget]";
            compacted++;
        }

        if (oldAssistantContentCap > 0)
        {
            for (int i = 2; i < messages.Count; i++)
            {
                var m = messages[i];
                if (i == newestAssistantIndex || !IsAssistant(m) || string.IsNullOrEmpty(m.Content))
                    continue;
                if (m.Content!.Length > oldAssistantContentCap)
                {
                    m.Content = m.Content[..oldAssistantContentCap] + "…[assistant text trimmed to the continuation budget]";
                    compacted++;
                }
            }
        }

        // NOTE (v0.6.7 / O-H2): there is deliberately NO tool-call-arguments rewrite at any level any more. v0.6.6
        // level 6 replaced historical argument JSON with {"_elided": …} — JSON-Schema-invalid (required fields vanish) and
        // enough to get the next request rejected. Arguments are only semantically compressed (same keys/types, still
        // valid JSON) by the last-resort TrimLargestContinuationPayloads fallback.

        return compacted;
    }

    private const string ReasoningMarker = "[compacted]";
    private const string HardContentTrimSuffix = "\n…[hard continuation-budget trim]";
    private const int MaxFallbackRounds = 200;
    private const int MinTrimmableContentChars = 120;
    private const int MinTrimmableArgumentsChars = ContinuationArgumentCompaction.MinCompressibleChars;

    /// <summary>
    /// v0.6.7 (O-C1) guaranteed-convergence fallback: while the continuation context is still over budget, strictly
    /// shrink the largest remaining payload. Returns the (possibly still over-budget, pathological-input) size.
    /// </summary>
    private static int TrimLargestContinuationPayloads(
        List<LlmChatMessage> messages,
        int chars,
        int newestAssistantIndex,
        ref int compacted) =>
        TrimLargestContinuationPayloads(messages, chars, newestAssistantIndex, BudgetChars, ref compacted, allowReasoningMutation: true);

    private static int TrimLargestContinuationPayloads(
        List<LlmChatMessage> messages,
        int chars,
        int newestAssistantIndex,
        int budgetChars,
        ref int compacted,
        bool allowReasoningMutation = true)
    {
        int rounds = 0;
        int maxRounds = budgetChars > BudgetChars
            ? Math.Clamp(messages.Count * 4, MaxFallbackRounds, 2_000)
            : MaxFallbackRounds;
        bool allowNewestReasoning = false; // O-H2 primary rule: never touch the newest reasoning unless the hard cap still cannot be met
        while (chars > budgetChars && rounds++ < maxRounds)
        {
            int before = chars;
            if (!allowReasoningMutation)
            {
                if (!TrimOneLargestNonReasoningContinuationPayload(messages, newestAssistantIndex, ref compacted))
                    break;
            }
            else if (!TrimOneLargestContinuationPayload(messages, newestAssistantIndex, allowNewestReasoning, ref compacted))
            {
                if (!allowNewestReasoning)
                {
                    // A realistic history always converges without touching the latest thinking block; if nothing else is
                    // shrinkable the 80K hard cap still wins (open "hard last resort" once) rather than sending an
                    // unbounded continuation prompt.
                    allowNewestReasoning = true;
                    continue;
                }
                break; // no target can shrink any further: stop instead of spinning
            }
            chars = MeasureChars(messages);
            if (chars >= before)
                break; // no-progress guard: every accepted iteration MUST strictly reduce the measured size
        }
        return chars;
    }

    // TrimOneLargestContinuationPayload lives in WonderPlacementEnricher.Execution.cs.

    private static bool TryTrimMessagePayload(
        LlmChatMessage m,
        int index,
        int newestAssistantIndex,
        bool allowNewestReasoning,
        ref int compacted,
        bool allowReasoningMutation = true)
    {
        // (a) tool/assistant text: keep the head (ERROR lines / JSON preamble) and mark the trim; guaranteed shorter.
        if (m.Content != null && m.Content.Length > MinTrimmableContentChars)
        {
            string trimmed = HardTrimContent(m.Content);
            if (trimmed.Length < m.Content.Length)
            {
                m.Content = trimmed;
                compacted++;
                return true;
            }
        }

        // (b) historical reasoning_content: never null (OpenAI clients omit null keys and DeepSeek thinking mode can
        // reject the pass-back). The newest round's reasoning is only touched when allowNewestReasoning (hard last resort).
        if (allowReasoningMutation && (allowNewestReasoning || index != newestAssistantIndex) && m.ReasoningContent != null &&
            m.ReasoningContent.Length > ReasoningMarker.Length &&
            !string.Equals(m.ReasoningContent, ReasoningMarker, StringComparison.Ordinal))
        {
            m.ReasoningContent = ReasoningMarker;
            compacted++;
            return true;
        }

        // (c) tool-call arguments: ONLY semantically-safe, still-valid-JSON compression (same keys/types, long string
        // values trimmed in-string). This also covers the O-C1 "largest un-elided ArgumentsJson" target, not just [^1].
        if (m.ToolCalls != null)
        {
            foreach (var call in m.ToolCalls)
            {
                if (call?.ArgumentsJson == null || call.ArgumentsJson.Length <= MinTrimmableArgumentsChars)
                    continue;
                if (ContinuationArgumentCompaction.TryCompressArgumentsJson(call.ArgumentsJson, out string compressed))
                {
                    call.ArgumentsJson = compressed;
                    compacted++;
                    return true;
                }
            }
        }
        return false;
    }

    // HardTrimContent, MeasureChars, EstimateTokens, AppendCapped, IsCriticalLine, IsTool, IsAssistant
    // live in WonderPlacementEnricher.Execution.cs.
}
