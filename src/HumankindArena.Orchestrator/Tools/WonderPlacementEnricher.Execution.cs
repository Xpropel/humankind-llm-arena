using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class WonderPlacementEnricher
{
    /// <summary>
    /// Enriches <paramref name="view"/>.WondersAndProjects.ArtificialWonders in place before the Round-1 prompt/panel
    /// assembly. Never throws and never blocks the turn for longer than <see cref="TotalBudgetMs"/> (+ one in-flight
    /// per-call timeout). Returns a deterministic summary for console/telemetry/tests.
    /// </summary>
    internal static async Task<EnrichmentSummary> EnrichAsync(
        EmpireCompleteHumanView? view,
        BridgeApiClient? bridge,
        int empireIndex,
        int turn,
        string? runDirectory,
        CancellationToken ct)
    {
        try
        {
            var wonders = view?.WondersAndProjects?.ArtificialWonders;
            if (view == null || wonders == null || wonders.Count == 0)
                return new EnrichmentSummary(0, 0, 0, 0, 0, false, "NoWonders", 0);

            var claimable = new List<ArtificialWonderDto>(MaxWondersPerTurn);
            foreach (var w in wonders)
            {
                if (w == null || !w.CanClaimNow || string.IsNullOrWhiteSpace(w.DefinitionName))
                    continue;
                claimable.Add(w);
                if (claimable.Count >= MaxWondersPerTurn)
                    break;
            }
            if (claimable.Count == 0)
                return new EnrichmentSummary(0, 0, 0, 0, 0, false, "NoClaimableWonder", 0);
            if (bridge == null)
            {
                Console.WriteLine($"[WonderEnrich T{turn} E{empireIndex}] skipped: no bridge client (placement pre-check stays Known=false).");
                return new EnrichmentSummary(claimable.Count, 0, 0, 0, 0, false, "NoBridge", 0);
            }

            // The live player cursor needs a selected city. Claimable cards expose rules,
            // never a pre-claim evaluation of the entire empire.
            const string CitySelectionGuidance = "Confirm your claim in view_panel(tab=\"wonders\"). Check one owned city with map_city(cityId=\"<id>\",previewItem=\"<def>\").";
            if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            {
                Console.WriteLine($"  [WonderEnrich T{turn} E{empireIndex}] skipped: CitySelectionRequired — {CitySelectionGuidance}");
                return new EnrichmentSummary(claimable.Count,0,0,0,0,false,"CitySelectionRequired",0);
            }

            // One cache entry per (run directory, empire); replaced when the turn advances. Within a turn the cache is
            // also invalidated the moment the owned settlement/territory set changes (v0.6.7 / O-H5): founding a city or
            // annexing a territory can create NEW valid placement sites, so a cached 0-site verdict must never hide
            // claim_wonder for the rest of the turn.
            string cacheKey = CacheKey(runDirectory, empireIndex);
            int sandboxFrame = view.Meta.SandboxFrame;
            long? obsSeq = view.Meta.ObservationSequence;
            string signature = BuildPlacementSignature(view, empireIndex);
            EmpireTurnCache cache;
            bool invalidated;
            lock (CacheLock)
            {
                if (!CacheByRunEmpire.TryGetValue(cacheKey, out var existing) || existing.Turn != turn)
                {
                    existing = new EmpireTurnCache { Turn = turn, SandboxFrame = sandboxFrame, ObservationSequence = obsSeq, PlacementSignature = signature };
                    CacheByRunEmpire[cacheKey] = existing;
                    WonderPlacementSiteRegistry.ClearEmpireTurn(empireIndex, turn);
                }
                bool obsChanged = obsSeq.HasValue && existing.ObservationSequence != obsSeq;
                invalidated = obsChanged || !string.Equals(existing.PlacementSignature, signature, StringComparison.Ordinal);
                if (invalidated)
                {
                    existing.ByDefinition.Clear();
                    existing.SandboxFrame = sandboxFrame;
                    existing.ObservationSequence = obsSeq;
                    existing.PlacementSignature = signature;
                }
                cache = existing;
            }
            if (invalidated)
            {
                // The DTO flags on this (possibly reused) view may still carry the now-stale same-turn verdicts this
                // cache wrote earlier. Reset them to fail-closed "not evaluated" so the loop below re-previews instead
                // of trusting stale 0-site evidence as if it were fresh bridge/extractor data.
                foreach (var w in claimable)
                {
                    if (w == null || w.ValidPlacementSitesKnown!=true) continue;
                    w.ValidPlacementSitesKnown = null;
                    w.ValidPlacementSiteCount = null;
                    w.ValidPlacementCityCount = null;
                }
                Console.WriteLine($"  [WonderEnrich T{turn} E{empireIndex}] owned settlement/territory set changed — per-turn placement cache invalidated.");
                WonderPlacementSiteRegistry.ClearEmpireTurn(empireIndex, turn);
            }

            int evaluated = 0, known = 0, blockedZero = 0, failed = 0;
            int consecutiveFailures = 0;
            bool budgetExhausted = false;
            string skipReason = string.Empty;
            var wallSw = Stopwatch.StartNew();
            var execSw = new Stopwatch();
            var waitSw = new Stopwatch();

            foreach (var wonder in claimable)
            {
                if (ct.IsCancellationRequested)
                {
                    skipReason = "Cancelled";
                    break;
                }

                string definitionName = wonder.DefinitionName.Trim();

                // A bridge extractor that already produced a real pre-check wins; never overwrite trusted data.
                if (wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount>=0)
                {
                    known++;
                    if (wonder.ValidPlacementSiteCount <= 0) blockedZero++;
                    continue;
                }

                PlacementSites cached;
                bool hasCached;
                lock (CacheLock)
                {
                    if (cache.PlacementSignature != signature) break;
                    hasCached = cache.ByDefinition.TryGetValue(definitionName, out cached);
                }
                if (hasCached)
                {
                    ApplySites(wonder, cached);
                    if (cached.Known)
                    {
                        known++;
                        if (cached.Sites <= 0) blockedZero++;
                    }
                    continue;
                }

                if (execSw.ElapsedMilliseconds >= TotalBudgetMs)
                {
                    budgetExhausted = true;
                    skipReason = "TotalBudgetExhausted";
                    break;
                }

                PlacementSites? attempted = await PreviewOneAsync(bridge, view, empireIndex, turn, definitionName, execSw, waitSw, ct).ConfigureAwait(false);
                if (attempted == null)
                {
                    // The remaining execution or queue-wait budget was exhausted; NOT a bridge failure and must not
                    // trip the circuit breaker.
                    budgetExhausted = true;
                    skipReason = "TotalBudgetExhausted";
                    break;
                }

                evaluated++;
                var sites = attempted.Value;
                if (sites.Known)
                {
                    // Cache only genuine success evidence (v0.6.7 / O-H5): a transient bridge failure is retried by
                    // the next enrichment pass instead of being locked in for the whole turn.
                    lock (CacheLock)
                    {
                        if (cache.PlacementSignature != signature || !CacheByRunEmpire.TryGetValue(cacheKey, out var current)
                            || !ReferenceEquals(cache, current)) break;
                        if (sites.Source != null)
                            WonderPlacementSiteRegistry.RecordFromPreview(empireIndex, turn, definitionName, sites.Source, view.Meta.GameId, view.Meta.LoadId);
                        sites = sites with { Source = null };
                        cache.ByDefinition[definitionName] = sites;
                    }
                    ApplySites(wonder, sites);
                    known++;
                    if (sites.Sites <= 0) blockedZero++;
                    consecutiveFailures = 0;
                }
                else
                {
                    failed++;
                    if (++consecutiveFailures >= FailFastAfterConsecutiveFailures)
                    {
                        skipReason = "BridgeUnavailableFailFast";
                        break;
                    }
                }
            }

            wallSw.Stop();
            var summary = new EnrichmentSummary(claimable.Count, evaluated, known, blockedZero, failed, budgetExhausted, skipReason, wallSw.ElapsedMilliseconds);
            Console.WriteLine($"  [WonderEnrich T{turn} E{empireIndex}] {summary.ToLogLine()}");
            return summary;
        }
        catch (Exception ex)
        {
            // Never let a read-only enrichment break a turn; missing measurements stay unknown.
            Console.WriteLine($"  [WonderEnrich T{turn} E{empireIndex}] skipped ({ex.GetType().Name}) — placement pre-check stays Known=false.");
            return new EnrichmentSummary(0, 0, 0, 0, 0, false, "Exception", 0);
        }
    }

    /// <summary>
    /// Order-insensitive for sets. Ignore frame, production stock and estimated finish
    /// dates, which change without altering availability of a site.
    /// </summary>
    private static string BuildPlacementSignature(EmpireCompleteHumanView? view, int empireIndex)
    {
        var sb = new StringBuilder(256);
        sb.Append(view?.Meta?.LoadId).Append("|").Append(view?.Meta?.GameId).Append('|').Append(empireIndex).Append("|S");
        if (view?.Settlements != null)
        {
            foreach (var s in view.Settlements.Where(x => x != null).OrderBy(x => x.SettlementGuid))
            {
                sb.Append($"|{s.SettlementGuid}:{s.Status}:{s.MainTerritoryIndex}:{s.TileIndex}:{s.CityFlags}:{s.IsAbleToProduce}:{s.ActiveSiege?.SiegeGuid}");
                sb.Append('/').AppendJoin(",", (s.AttachedTerritoryIndices ?? new()).Order());
                foreach (var d in (s.Districts ?? new()).Where(x => x != null).OrderBy(x => x.TileIndex))
                    sb.Append($"|D{d.TileIndex}:{d.DefinitionName}:{d.Status}:{d.InactiveFlags}");
                foreach (var q in (s.ConstructionQueue ?? new()).Where(x => x != null).OrderBy(x => x.TargetTileIndex).ThenBy(x => x.DefinitionName, StringComparer.Ordinal))
                    sb.Append($"|Q{q.DefinitionName}:{q.TargetTileIndex}:{q.TargetColumn}:{q.TargetRow}");
                foreach (var b in (s.BuiltInfrastructures ?? new()).Where(x => x != null).OrderBy(x => x.DefinitionName, StringComparer.Ordinal))
                    sb.Append("|B").Append(b.DefinitionName);
            }
        }
        if (view?.WondersAndProjects?.ArtificialWonders != null)
            foreach (var w in view.WondersAndProjects.ArtificialWonders.Where(x => x != null).OrderBy(x => x.DefinitionName, StringComparer.Ordinal))
                sb.Append($"|W{w.DefinitionName}:{w.Status}:{w.CanClaimNow}:{w.CanPlaceNow}:{w.BuiltTileIndex}:{w.ClaimedByEmpireIndex}:{w.IsInConstruction}");
        sb.Append("|T");
        var territories = view?.Map?.ExploredTerritories;
        if (territories != null)
        {
            var ownTerritories = new SortedSet<int>();
            foreach (var t in territories)
            {
                if (t != null && t.OwnerEmpireIndex == empireIndex) ownTerritories.Add(t.TerritoryIndex);
            }
            sb.Append(string.Join(",", ownTerritories));
            // Mid-turn vision changes invalidate the candidate counts even without a queue edit.
            if (view!.Map.HexTilesIncluded)
                foreach (var h in view.Map.ExploredHexTiles.Where(h => PlayerViewBoundary.ExploredSite(h) &&
                    ownTerritories.Contains(h.TerritoryIndex)).OrderBy(h => h.TileIndex))
                    sb.Append('|').Append(h.TileIndex).Append(':').Append(h.VisibilityState).Append(':')
                        .Append(h.TerritoryIndex).Append(':').Append(h.VisibleArmyGuid);
        }
        return sb.ToString();
    }

    private static PlacementSites BuildSites(WonderPlacementPreviewDto preview)
    {
        if (preview.ValidTileCount is not int sites || sites<0)return new PlacementSites(false,-1,-1);
        int cities;
        var perSettlement = preview.PerSettlement;
        if (perSettlement != null && perSettlement.Count > 0)
        {
            cities = 0;
            foreach (var s in perSettlement)
            {
                if (s?.ValidTileCount is not int count || count<0)return new PlacementSites(true,sites,-1);
                if (count>0) cities++;
            }
        }
        else
        {
            // The bridge always returns the per-settlement breakdown for SettlementGuid=0; if it is absent a
            // positive tile count cannot be attributed to a city, so report city count as unknown (-1).
            cities = sites == 0 ? 0 : -1;
        }
        return new PlacementSites(true, sites, cities);
    }
}

internal static partial class ContinuationPromptBudget
{
    /// <summary>
    /// Tries to shrink exactly the largest remaining continuation payload (deterministic order: message payload size
    /// descending, then message index). Older messages are compacted first; the newest assistant message is only touched
    /// as a last resort and its <c>reasoning_content</c> is never modified. Returns true only when a real, strictly
    /// smaller payload was written.
    /// </summary>
    private static bool TrimOneLargestContinuationPayload(
        List<LlmChatMessage> messages,
        int newestAssistantIndex,
        bool allowNewestReasoning,
        ref int compacted)
    {
        var candidates = new List<(int Index, int Weight)>();
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            int weight = 0;
            if (m.Content != null && m.Content.Length > MinTrimmableContentChars)
                weight += m.Content.Length;
            if ((allowNewestReasoning || i != newestAssistantIndex) && m.ReasoningContent != null &&
                m.ReasoningContent.Length > ReasoningMarker.Length &&
                !string.Equals(m.ReasoningContent, ReasoningMarker, StringComparison.Ordinal))
                weight += m.ReasoningContent.Length;
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call?.ArgumentsJson != null && call.ArgumentsJson.Length > MinTrimmableArgumentsChars)
                        weight += call.ArgumentsJson.Length;
                }
            }
            if (weight > 0) candidates.Add((i, weight));
        }
        if (candidates.Count == 0) return false;
        candidates.Sort((a, b) => b.Weight != a.Weight ? b.Weight.CompareTo(a.Weight) : a.Index.CompareTo(b.Index));

        // Pass 1: every older message (never the newest assistant's reasoning — and prefer not to rewrite newest at all).
        foreach (var (index, _) in candidates)
        {
            if (index == newestAssistantIndex) continue;
            if (TryTrimMessagePayload(messages[index], index, newestAssistantIndex, allowNewestReasoning, ref compacted))
                return true;
        }
        // Pass 2: the newest assistant message's CONTENT/ARGUMENTS (and, only as the hard last resort, its reasoning).
        foreach (var (index, _) in candidates)
        {
            if (index != newestAssistantIndex) continue;
            if (TryTrimMessagePayload(messages[index], index, newestAssistantIndex, allowNewestReasoning, ref compacted))
                return true;
        }
        return false;
    }

    private static string HardTrimContent(string content)
    {
        // Keep the head (leading HUD/JSON context incl. any ERROR line) and replace the tail with an explicit marker.
        int keep = Math.Max(40, content.Length / 2);
        string trimmed = content[..keep].TrimEnd() + HardContentTrimSuffix;
        if (trimmed.Length >= content.Length)
        {
            keep = Math.Max(20, content.Length / 4);
            trimmed = content[..keep].TrimEnd() + HardContentTrimSuffix;
        }
        return trimmed.Length < content.Length ? trimmed : content[..Math.Max(1, content.Length - 1)];
    }

    private static int MeasureChars(List<LlmChatMessage> messages)
    {
        int total = 0;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            total += m.Content?.Length ?? 0;
            total += m.ReasoningContent?.Length ?? 0;
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call.ArgumentsJson != null) total += call.ArgumentsJson.Length;
                    if (call.Name != null) total += call.Name.Length;
                    if (call.Id != null) total += call.Id.Length;
                }
            }
        }
        return total;
    }

    private static int EstimateTokens(List<LlmChatMessage> messages)
    {
        long cjk = 0L;
        long nonCjk = 0L;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (!string.IsNullOrEmpty(m.Role)) { ManualRepository.AddTokenCounts(m.Role, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.Content)) { ManualRepository.AddTokenCounts(m.Content, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.ReasoningContent)) { ManualRepository.AddTokenCounts(m.ReasoningContent, ref cjk, ref nonCjk); nonCjk++; }
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (!string.IsNullOrEmpty(call.Name)) { ManualRepository.AddTokenCounts(call.Name, ref cjk, ref nonCjk); nonCjk++; }
                    if (!string.IsNullOrEmpty(call.ArgumentsJson)) { ManualRepository.AddTokenCounts(call.ArgumentsJson, ref cjk, ref nonCjk); nonCjk++; }
                }
            }
        }
        return ManualRepository.CeilingFromCounts(cjk, nonCjk);
    }

    // BuildToolSummary + TryCompactHistoricalAndWaterFillCurrentRound live in ContinuationPromptBudget.WaterFill.cs
    // so WonderPlacementEnricher.cs stays comfortably <= 1,000 lines.

    private static void AppendCapped(StringBuilder sb, string text, int cap)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (text.Length <= cap) sb.Append(text);
        else sb.Append(text, 0, Math.Max(0, cap - 3)).Append("...");
    }

    private static bool IsCriticalLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        foreach (var marker in CriticalMarkers)
        {
            if (line.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private static bool IsTool(LlmChatMessage m) =>
        string.Equals(m.Role, "tool", StringComparison.OrdinalIgnoreCase);

    private static bool IsAssistant(LlmChatMessage m) =>
        string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase);
}
