using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static decimal? BankedIndustry(QueuedConstructionDto row) =>
        ConstructionDuration.ObservedAmount(row.InvestedProductionExact, row.InvestedProduction);

    private static string RowProgress(QueuedConstructionDto row) =>
        ConstructionQueueTiming.Amount(BankedIndustry(row)) + "/" +
        ConstructionQueueTiming.Amount(ConstructionDuration.ObservedAmount(row.ProductionCostExact, row.ProductionCost));

    // The bridge substitutes the parent project's total on a participation row.
    // A distinct city UI field may be zero even when the pooled total is positive.
    private static string? SharedRowProgress(QueuedConstructionDto prior, QueuedConstructionDto current,
        SettlementCompleteState after)
    {
        bool was=CatalogBuyoutInputs.IsSharedParticipation(prior), now=CatalogBuyoutInputs.IsSharedParticipation(current);
        if (!was && !now) return null;
        if (!was || !now || prior.ConstructionId==0 || prior.ConstructionId!=current.ConstructionId ||
            string.IsNullOrWhiteSpace(prior.DefinitionName) || prior.DefinitionName!=current.DefinitionName ||
            prior.TargetTileIndex!=current.TargetTileIndex ||
            after.ConstructionQueue.Count(row=>row?.ConstructionId==current.ConstructionId)!=1)
            return "Shared project link unverified. City contribution unknown.";
        string Quantity(decimal? value)=>value is >=0m ? value.Value.ToString("G29",CultureInfo.InvariantCulture) : "?";
        return $"Shared project total {Quantity(prior.InvestedProductionExact)} -> {Quantity(current.InvestedProductionExact)}/{Quantity(current.ProductionCostExact)} Ind. City contribution unknown.";
    }
    /// <summary>
    /// Compares a moved queue item's InvestedProduction before and after `city_queue(op="move")`
    /// so the caller receives live proof of preserved Industry (or an explicit warning if any drop occurred).
    /// </summary>
    public static string FormatMoveInvestedIndustryEcho(
        QueuedConstructionDto movedBefore,
        SettlementCompleteState afterCity,
        int targetIndex)
    {
        if (movedBefore == null || afterCity?.ConstructionQueue == null || afterCity.ConstructionQueue.Count == 0)
            return string.Empty;

        var movedAfter = afterCity.ConstructionQueue.FirstOrDefault(q => q.QueueIndex == targetIndex &&
            q.DefinitionName == movedBefore.DefinitionName && q.TargetTileIndex == movedBefore.TargetTileIndex &&
            q.ConstructionId == movedBefore.ConstructionId);
        if (movedAfter == null)
            return string.Empty;

        if (SharedRowProgress(movedBefore,movedAfter,afterCity) is {} shared) return $" ({shared})";
        var start = BankedIndustry(movedBefore);
        var end = BankedIndustry(movedAfter);
        if (!start.HasValue || start == 0m) return string.Empty;
        if (!end.HasValue)
            return $" (InvestedInd unavailable after move, previously `{ConstructionQueueTiming.Amount(start)}` Ind)";
        if (end < start)
            return $" (**WARNING**: invested Industry on `{movedBefore.DefinitionName}` dropped `{ConstructionQueueTiming.Amount(start)} -> {ConstructionQueueTiming.Amount(end)}` Ind)";
        return $" (InvestedInd preserved: `{ConstructionQueueTiming.Amount(start)} -> {RowProgress(movedAfter)}` Ind)";
    }

    /// <summary>
    /// Compares every partially-built queue item (InvestedProduction > 0) before vs. after a
    /// city_queue edit, returning a before/after check on the same construction IDs.
    /// </summary>
    public static string FormatQueueBankedIndustryDeltaEcho(
        SettlementCompleteState beforeCity,
        SettlementCompleteState afterCity)
    {
        if (beforeCity?.ConstructionQueue == null || afterCity?.ConstructionQueue == null)
            return string.Empty;

        var bankedBefore = beforeCity.ConstructionQueue.Where(q => BankedIndustry(q) > 0m).ToList();
        if (bankedBefore.Count == 0)
            return string.Empty;

        var usedAfterIndices = new HashSet<int>();
        var parts = new List<string>();
        var projects = new List<string>();
        bool needsReview = false;
        foreach (var bq in bankedBefore)
        {
            QueuedConstructionDto? match = null;
            int? matchIdx = null;
            for (int i = 0; i < afterCity.ConstructionQueue.Count; i++)
            {
                if (usedAfterIndices.Contains(i)) continue;
                var aq = afterCity.ConstructionQueue[i];
                if (aq.DefinitionName==bq.DefinitionName && aq.ConstructionId==bq.ConstructionId && aq.TargetTileIndex==bq.TargetTileIndex)
                {
                    match = aq;
                    matchIdx = i;
                    break;
                }
            }
            if (match == null || !matchIdx.HasValue) continue;
            usedAfterIndices.Add(matchIdx.Value);

            if (SharedRowProgress(bq,match,afterCity) is {} shared)
            {
                projects.Add($" | [{match.QueueIndex}] {shared}");
                continue;
            }
            string label = OfficialEnglishLocalization.ResolveOfficialTitle(bq.DefinitionName, bq.LocalizedName) ?? bq.DefinitionName;
            var start = BankedIndustry(bq);
            var end = BankedIndustry(match);
            if (!end.HasValue)
            {
                needsReview = true;
                parts.Add($"`[{match.QueueIndex}] {label}` invested amount unavailable");
            }
            else if (end < start)
            {
                needsReview = true;
                parts.Add($"**WARNING** `[{match.QueueIndex}] {label}` dropped `{ConstructionQueueTiming.Amount(start)} -> {RowProgress(match)}` Ind");
            }
            else
            {
                parts.Add($"`[{match.QueueIndex}] {label}` `{ConstructionQueueTiming.Amount(start)} -> {RowProgress(match)}` Ind");
            }
        }

        string banked = parts.Count==0 ? string.Empty : needsReview
            ? $" | Banked Ind check: {string.Join("; ", parts)}"
            : $" | Banked Ind verified: {string.Join("; ", parts)}";
        return banked+string.Concat(projects);
    }

    public static string DescribeInvalidPlacementHexReason(
        SettlementCompleteState city,
        AvailableConstructionDto ac,
        int resolvedTile,
        string op)
    {
        var builtAtTile = city.Districts.FirstOrDefault(d =>
            d.TileIndex == resolvedTile &&
            string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase));
        if (builtAtTile != null &&
            builtAtTile.DefinitionName.Equals(ac.DefinitionName, StringComparison.OrdinalIgnoreCase))
        {
            string bTitle = OfficialEnglishLocalization.ResolveOfficialTitle(builtAtTile.DefinitionName, builtAtTile.LocalizedName) ?? builtAtTile.DefinitionName;
            return $" — **`SameDistrictAlreadyBuilt`**: hex already has a built {bTitle} (`{builtAtTile.DefinitionName}`); HUMANKIND forbids overbuilding a district with the exact same district type (only a different Quarter type can overbuild it)";
        }

        var queuedOther = city.ConstructionQueue.FirstOrDefault(q =>
            q.TargetTileIndex == resolvedTile &&
            !q.DefinitionName.Equals(ac.DefinitionName, StringComparison.OrdinalIgnoreCase));
        if (queuedOther != null)
        {
            string qLabel = OfficialEnglishLocalization.FormatDefinitionLabel(queuedOther.LocalizedName, queuedOther.DefinitionName);
            string builtNote = builtAtTile != null
                ? $" (on top of built {OfficialEnglishLocalization.ResolveOfficialTitle(builtAtTile.DefinitionName, builtAtTile.LocalizedName) ?? builtAtTile.DefinitionName})"
                : string.Empty;
            return $" — hex is currently occupied in the live queue by `[{queuedOther.QueueIndex}]` {qLabel}{builtNote}. " +
                $"To change the site, remove index {queuedOther.QueueIndex} and review the new preview before placing {ac.DefinitionName}.";
        }

        if (builtAtTile != null)
        {
            string bTitle = OfficialEnglishLocalization.ResolveOfficialTitle(builtAtTile.DefinitionName, builtAtTile.LocalizedName) ?? builtAtTile.DefinitionName;
            return $" (occupied by built {bTitle} [`{builtAtTile.DefinitionName}`]. No valid replacement was confirmed for this item. Inspect `map_city` again after a queue change or buyout. Replacing the last enabling district can change `Borough.CanBeExtended`.)";
        }

        if (ac.Category == "NationalProject")
            return "Check the current National Project `ExclusionRadius` and `CheckRadius` flags in the placement preview.";
        if (ac.IsEmpireWideConstruction == true)
            return "Use a confirmed site from the empire-wide construction preview.";
        return "The current placement preview did not confirm this site.";
    }

    // Diagnostic coverage only. Always re-evaluate a chosen site before dispatch.
    internal static bool IsPlacementListAuthoritativeForLegality(AvailableConstructionDto? ac) =>
        ac is {ValidPlacementTilesTruncated:false,ValidPlacementTilesTotalCount:>=0,ValidPlacementTiles:not null} &&
        ac.ValidPlacementTiles.Count==ac.ValidPlacementTilesTotalCount;

    internal static int? GetTruePlacementCount(AvailableConstructionDto? ac) =>
        ac?.ValidPlacementTilesTotalCount is >=0 && ac.ValidPlacementTiles?.Count<=ac.ValidPlacementTilesTotalCount
            ? ac.ValidPlacementTilesTotalCount : null;

    internal static string FormatPlacementListCoverageNote(AvailableConstructionDto? ac)
    {
        if (ac?.ValidPlacementTilesTruncated!=true || ac.ValidPlacementTiles==null)return string.Empty;
        int shown=ac.ValidPlacementTiles.Count;
        string total=GetTruePlacementCount(ac) is int n ? $"the engine reports {n} valid placement tile(s)" :
            "the total is unavailable";
        string limit=ac.ValidPlacementTilesLimit is >0 ? $" to {ac.ValidPlacementTilesLimit}" : "";
        return $" (NOT a legality proof for out-of-list hexes: {total}, snapshot truncated{limit}, showing {shown}. inspect all candidates with `map_city`.)";
    }

    public const int DefaultValidPlacementCandidatesLimit = 10;

    public static string FormatValidPlacementCandidatesSummary(
        SettlementCompleteState city,
        string definitionName,
        IReadOnlyList<DistrictPlacementOptionDto> validOpts,
        int maxShow = DefaultValidPlacementCandidatesLimit,
        AvailableConstructionDto? constructible = null) =>
        FormatValidPlacementCandidatesSummary(city, definitionName, validOpts, (int?)maxShow, constructible, highCapacity: false);

    public static string FormatValidPlacementCandidatesSummary(
        SettlementCompleteState city,
        string definitionName,
        IReadOnlyList<DistrictPlacementOptionDto> validOpts,
        int? maxShow,
        AvailableConstructionDto? constructible,
        bool highCapacity = false)
    {
        string coverage = FormatPlacementListCoverageNote(constructible);
        if (validOpts == null || validOpts.Count == 0)
            return constructible!=null && !IsPlacementListAuthoritativeForLegality(constructible)
                ? "No placement list confirmed. Review the live city preview." + coverage
                : "Valid candidates: `0`." + coverage;

        var builtByTile = city.Districts
            .Where(d => d.TileIndex >= 0 && string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());

        int freeCount = 0;
        int replacesCount = 0;
        foreach (var o in validOpts)
        {
            if (builtByTile.ContainsKey(o.TileIndex)) replacesCount++;
            else freeCount++;
        }

        int? candidateCap = (maxShow is int ms && ms >= 0)
            ? ms
            : (highCapacity ? (int?)null : DefaultValidPlacementCandidatesLimit);
        int shown = candidateCap is int cap ? Math.Min(cap, validOpts.Count) : validOpts.Count;
        IEnumerable<DistrictPlacementOptionDto> shownOpts = candidateCap is int takeCap ? validOpts.Take(takeCap) : validOpts;
        string items = string.Join(", ", shownOpts.Select(o =>
        {
            if (builtByTile.TryGetValue(o.TileIndex, out var bd))
            {
                string bTitle = OfficialEnglishLocalization.ResolveOfficialTitle(bd.DefinitionName, bd.LocalizedName) ?? bd.DefinitionName;
                return $"({o.Column},{o.Row})[Terr#{o.TerritoryIndex}, ReplacesBuilt:{bTitle}]";
            }
            return $"({o.Column},{o.Row})[Terr#{o.TerritoryIndex}, Free]";
        }));
        string truncNote = shown < validOpts.Count
            ? $" (showing {shown} of {validOpts.Count} — call `map_city(cityId=\"{city.SettlementGuid}\", previewItem=\"{definitionName}\")` for all candidates & exact yields)"
            : string.Empty;
        return $"Valid candidates (`{validOpts.Count}` total: Free=`{freeCount}`, ReplacesBuilt=`{replacesCount}`){truncNote}: {items}{coverage}";
    }

    public static string? FormatDroppedSharedParticipationWarning(
        SettlementCompleteState beforeCity,
        SettlementCompleteState afterCity,
        EmpireCompleteHumanView afterView)
    {
        bool IsSharedPart(QueuedConstructionDto q) => !string.IsNullOrWhiteSpace(q.DefinitionName) &&
            afterView.WondersAndProjects.EmpireWideConstructions.Count(p => p.EmpireIndex==afterView.Meta.EmpireIndex &&
                p.ParticipationDefinitionName==q.DefinitionName && p.Status is "InConstruction" or "Freezed")==1;

        var dropped = beforeCity.ConstructionQueue
            .Where(IsSharedPart)
            .Where(bq => !afterCity.ConstructionQueue.Any(aq =>
                string.Equals(aq.DefinitionName, bq.DefinitionName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (dropped.Count == 0)
            return null;

        string cName = MapIdentity.Name(afterCity.Name, $"City_{afterCity.SettlementGuid}");
        var warnings = new List<string>(dropped.Count);
        foreach (var dq in dropped)
        {
            string label = OfficialEnglishLocalization.FormatDefinitionLabel(dq.LocalizedName, dq.DefinitionName);
            if(ActionAvailabilityEvaluator.SupportsBridgeVersion(afterView,0,6,20))
            {
                // Removing a queue row does not itself certify the project's membership.
                var id=afterCity.SettlementGuid;
                var project=HumankindArena.PlayerScope.SharedProjectExit.Find(afterView,id,dq.DefinitionName,false);
                bool absent=project is {VisibleSiteOnly:false} && beforeCity.SettlementGuid==id &&
                    afterView.UnavailableSections is {Count:0} && afterCity.ObservedConstructionQueueLength==afterCity.ConstructionQueue.Count &&
                    afterView.Settlements.Count(s=>ReferenceEquals(s,afterCity))==1;
                warnings.Add($"{cName} no longer shows the {label} queue row. "+
                    (absent?"The current project roster also omits this city.":"Withdrawal from the project is unconfirmed.")+
                    $" Check view_panel(tab=\"wonders\") and {id}:queue before changing participation.");
                continue;
            }
            int activeCities = afterView.Settlements.Count(c=>c.ConstructionQueue.Any(q=>
                q.QueueIndex == 0 && q.DefinitionName == dq.DefinitionName));
            string poolStatus = activeCities == 0 ? "No current queue heads for this project." :
                $"Cities with this project at the head: {activeCities}.";
            string rate = dq.QueueIndex==0 ? $" Prior city rate {ConstructionQueueTiming.RateText(beforeCity)} Ind/t." : "";
            warnings.Add($"{cName} removed its participation in {label}.{rate} {poolStatus} To participate, check current eligibility for `{FormatWonderFundCommand(afterCity.SettlementGuid.ToString(CultureInfo.InvariantCulture),dq.DefinitionName)}`.");
        }
        return "\n- **WARNING [DroppedSharedParticipation]**: " + string.Join(" | ", warnings);
    }

    public static string? FormatNewlyPlacedSharedWonderNotice(
        bool newlyStartedEmpireWide,
        SettlementCompleteState beforeCity,
        SettlementCompleteState afterCity)
    {
        if (!newlyStartedEmpireWide || afterCity.ConstructionQueue.Count == 0)
            return null;

        var head = afterCity.ConstructionQueue.FirstOrDefault(q=>q.QueueIndex==0);
        if (head == null || head.Category!="EmpireWideConstructionParticipation" ||
            afterCity.ConstructionQueue.Count != beforeCity.ConstructionQueue.Count + 1 ||
            beforeCity.ConstructionQueue.Any(q => q.DefinitionName==head.DefinitionName))
            return null;
        int count = beforeCity.ConstructionQueue.Count;
        string shift = count > 0 ? $", shifting `{count}` prior queued item(s) to `[1..{count}]`" : "";
        string move = count > 0 ? $" To move it last, use `city_queue(cityId=\"{afterCity.SettlementGuid}\", op=\"move\", from=0, to={count})`." : "";
        return $"**Shared Project Auto-Inserted at `[0]`**. The engine added {head.DefinitionName} to the queue head{shift}. " +
            $"Removing this row leaves the site in place. Use `city_queue(cityId=\"{afterCity.SettlementGuid}\", op=\"remove\", index=0)` to stop this city's participation.{move}";
    }

    public static string? FormatSharedParticipationHeadShiftNotice(
        SettlementCompleteState beforeCity,
        SettlementCompleteState afterCity)
    {
        if (beforeCity?.ConstructionQueue == null || afterCity?.ConstructionQueue == null)
            return null;
        var prevHead = beforeCity.ConstructionQueue.FirstOrDefault(q => q.QueueIndex == 0);
        var newHead = afterCity.ConstructionQueue.FirstOrDefault(q => q.QueueIndex == 0);
        if (prevHead == null || newHead == null ||
            newHead.Category != "EmpireWideConstructionParticipation" ||
            afterCity.ConstructionQueue.Count != beforeCity.ConstructionQueue.Count + 1 ||
            beforeCity.ConstructionQueue.Any(q => q.DefinitionName == newHead.DefinitionName))
            return null;
        // A repeated unit name and a non-map tile do not identify the old head.
        if (beforeCity.SettlementGuid!=afterCity.SettlementGuid ||
            afterCity.ConstructionQueue.Where(q=>q.QueueIndex>=1 &&
                q.ConstructionId==prevHead.ConstructionId && q.DefinitionName==prevHead.DefinitionName &&
                q.TargetTileIndex==prevHead.TargetTileIndex).Take(2).ToArray() is not [var shifted] ||
            shifted.QueueIndex!=1)
            return null;
        string? shared = SharedRowProgress(prevHead,shifted,afterCity);
        decimal? invested = ConstructionDuration.ObservedAmount(shifted.InvestedProductionExact, shifted.InvestedProduction);
        decimal? cost = ConstructionDuration.ObservedAmount(shifted.ProductionCostExact, shifted.ProductionCost);
        string progress = shared!=null ? $" ({shared})" : invested.HasValue || cost.HasValue
            ? $" (`{ConstructionQueueTiming.Amount(invested)}/{ConstructionQueueTiming.Amount(cost)}` Ind invested)"
            : string.Empty;
        string prevLabel = OfficialEnglishLocalization.FormatDefinitionLabel(prevHead.LocalizedName, prevHead.DefinitionName);
        string headLabel = OfficialEnglishLocalization.FormatDefinitionLabel(newHead.LocalizedName, newHead.DefinitionName);
        int lastIdx = afterCity.ConstructionQueue.Count - 1;
        string pause=shared!=null ? "this city pauses participation while behind the head" : "receives `0 Ind/t` while behind `[0]`";
        return $"**Shared Participation Paused Prior Head**: Inserting {headLabel} at `[0]` shifted {prevLabel}{progress} from `[0]` to `[{shifted.QueueIndex}]` ({pause}). To resume it first, use `city_queue(cityId=\"{afterCity.SettlementGuid}\", op=\"move\", from=0, to={lastIdx})` (or `op=\"remove\", index=0` to stop this city's participation).";
    }

    public static (string ErrorCode, string Message) DiagnoseMissingCityConstructible(
        SettlementCompleteState city,
        EmpireCompleteHumanView view,
        string rawItem,
        string op,
        int batchItemIndex, int? x = null, int? y = null)
    {
        string cNameLabel = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
        string trimmed = (rawItem ?? string.Empty).Trim();
        string itemLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, trimmed);

        var built = city.BuiltInfrastructures.FirstOrDefault(b => b.DefinitionName == trimmed);
        if (built != null)
            return ("AlreadyBuiltInCity", $"{itemLabel} is ALREADY built in {cNameLabel}.");
        var queued = city.ConstructionQueue.FirstOrDefault(q => q.DefinitionName == trimmed);
        if (queued != null && queued.TargetTileIndex < 0)
            return ("AlreadyQueuedInCity", $"{itemLabel} is ALREADY queued at index [{queued.QueueIndex}] in {cNameLabel}.");

        var wonderMatch = MatchCityQueueWonder(view, trimmed);
        if (wonderMatch != null)
        {
            string targetKey = city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
            var reason = DiagnoseCityQueueWonderRequest(view, wonderMatch, city, op, cNameLabel, targetKey, batchItemIndex);
            if (reason != null) return reason.Value;
            return ("MissingCoordinates", $"Choose a current site using {FormatWonderPlacementCommandExample(targetKey, wonderMatch.Wonder.DefinitionName)}.");
        }

        // Check if an unresearched Technology in the player's own Tech Tree unlocks this item
        if (view.Technology?.AllTechnologies != null && !string.IsNullOrEmpty(trimmed))
        {
            var lockingTech = view.Technology.AllTechnologies.FirstOrDefault(t =>
                t.State != "Completed" && t.UnlockedConstructibles.Contains(trimmed, StringComparer.Ordinal));
            if (lockingTech != null)
            {
                string techLbl = OfficialEnglishLocalization.FormatDefinitionLabel(lockingTech.LocalizedName, lockingTech.DefinitionName);
                return ("TechnologyPrerequisiteLocked",
                    $"ERROR [TechnologyPrerequisiteLocked]: {itemLabel} (at items[{batchItemIndex}]) is not yet unlocked for {cNameLabel} — requires Technology {techLbl} (Era {lockingTech.EraIndex}, State=`{lockingTech.State}`).");
            }
        }

        string extractorHint = string.Empty;
        if (x.HasValue && y.HasValue)
        {
            var matching = city.DepositDevelopmentOptions.Where(o=>o.ExtractorDefinitionName==trimmed &&
                o.Column==x.Value && o.Row==y.Value &&
                CurrentSite(view,city,o.TileIndex,out int territory) && o.TerritoryIndex==territory &&
                o.TileIndex%view.Meta.WorldWidth==x.Value && o.TileIndex/view.Meta.WorldWidth==y.Value).Take(2).ToArray();
            if (matching.Length==1)
                extractorHint=$" At ({x},{y}), placement flags {matching[0].PlacementFailureFlags ?? "unknown"}, " +
                    $"catalog flags {matching[0].FullFailureFlags ?? "unknown"}.";
        }
        return ("UnknownConstructible",
            $"ERROR [UnknownConstructible]: `{trimmed}` (at items[{batchItemIndex}]) is not in {cNameLabel}'s build menu.{extractorHint}");
    }

    /// <summary>Classification of a requested city_queue item against the viewer's own wonder list.</summary>
    internal sealed record CityQueueWonderMatch(ArtificialWonderDto Wonder, bool ViaParticipationName);

    internal static string ResolveWonderParticipationName(ArtificialWonderDto? wonder) =>
        wonder?.ParticipationDefinitionName ?? string.Empty;

    internal static CityQueueWonderMatch? MatchCityQueueWonder(EmpireCompleteHumanView? view, string? rawItem)
    {
        if (string.IsNullOrWhiteSpace(rawItem) || view?.WondersAndProjects?.ArtificialWonders == null) return null;
        var matches = view.WondersAndProjects.ArtificialWonders.Where(w => w.DefinitionName == rawItem ||
            w.ParticipationDefinitionName == rawItem).Take(2).ToList();
        return matches.Count == 1 ? new(matches[0], matches[0].ParticipationDefinitionName == rawItem) : null;
    }

    /// <summary>Echoes the engine placement pre-check fields the workflow diagnosis must expose.</summary>
    internal static string FormatWonderPlacementSiteState(ArtificialWonderDto? wonder)
    {
        if (wonder == null)
            return "SiteCount=Unknown";
        string known = wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount>=0 ? "true" :
            wonder.ValidPlacementSitesKnown==false ? "false" : "unknown";
        string siteCount = wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount is int sites && sites>=0
            ? sites.ToString(CultureInfo.InvariantCulture)
            : "Unknown (not evaluated)";
        string cityCount = known=="true" && wonder.ValidPlacementCityCount >= 0
            ? $", CityCount={wonder.ValidPlacementCityCount?.ToString(CultureInfo.InvariantCulture)}"
            : string.Empty;
        string terrain = string.IsNullOrWhiteSpace(ActionAvailabilityEvaluator.FormatWonderEngineRequirements(wonder))
            ? string.Empty
            : $", TerrainRequirement=`{ActionAvailabilityEvaluator.FormatWonderEngineRequirements(wonder)}`";
        return $"ValidPlacementSitesKnown={known}, SiteCount={siteCount}{cityCount}{terrain}";
    }

}
