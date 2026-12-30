using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 2 (P0-B) [L2.8] prompt formatters: artificial-wonder lifecycle (engine cost/Fame/progress/frozen/
/// placement-site warning), empire-wide construction own-progress and completion Fame (engine AddFame when
/// available, legacy fallback only for pre-Batch-2 snapshots) and national-project lifecycle rows.
/// Split out of <c>Batch2PromptFormatters.cs</c> to keep every source file ≤1,000 lines. Same purity and
/// conditional-rendering contract as the rest of the partial class.
/// </summary>
public static partial class TurnPromptAssembler
{
    private const string WonderEngineCostSourceL1Ewc = "L1Ewc";

    /// <summary>[L2.8] Engine-production-cost tag; empty when the extractor did not fill engine cost data.</summary>
    internal static string FormatWonderEngineCostTag(ArtificialWonderDto? wonder)
    {
        if (wonder == null || string.IsNullOrEmpty(wonder.ProductionCostSource)) return string.Empty;
        var (amount, exact) = OfficialEnglishLocalization.ResolveWonderIndustryCost(wonder);
        if (!amount.HasValue) return ", Cost=Unknown (engine cost unavailable)";
        string source = string.Equals(wonder.ProductionCostSource, WonderEngineCostSourceL1Ewc, StringComparison.OrdinalIgnoreCase)
            ? "engine EWC pool"
            : "engine definition";
        string exactness = exact ? string.Empty : ", base value";
        return $", Cost=`{amount:0.###}` Ind ({source}{exactness})";
    }

    /// <summary>[L2.8] Engine completion-Fame tag; empty when the extractor did not fill the engine Fame surface.</summary>
    internal static string FormatWonderEngineFameTag(ArtificialWonderDto? wonder)
    {
        string live=EnginePanelInspector.FirstOwnerFameLabel(wonder);
        if (live.Length!=0)return ", "+live;
        if (wonder == null || string.IsNullOrEmpty(wonder.FameSource)) return string.Empty;
        if (wonder.FameOnFirstCompletion is not >= 0f) return ", Fame=Unknown (engine AddFame unavailable)";
        return wonder.FameOnFirstCompletion == 0f
            ? ", CompletionFame=`0` (engine)"
            : $", **`+{wonder.FameOnFirstCompletion:0.###}` Fame** (engine)";
    }

    /// <summary>
    /// [L2.8] Viewer-owned wonder lifecycle tag: progress %, remaining turns, frozen state, EWC failure flags,
    /// placement site, and the on-demand 0-valid-placement-site warning. Foreign wonders never enter here.
    /// </summary>
    internal static string FormatWonderLifecycleTag(ArtificialWonderDto? wonder, EmpireCompleteHumanView? view = null)
    {
        if (wonder == null || EnginePanelInspector.IsWonderCompletedOrDestroyed(wonder)) return string.Empty;
        var parts = new List<string>(6);
        if (wonder.IsClaimedByViewer)
        {
            if (wonder.ProgressLabel() is string progress) parts.Add(progress);
            else if (wonder.IsInConstruction) parts.Add("Progress=Unknown");
            if (wonder.TimerState()=="Frozen" || wonder.RemainingTurns == -2) parts.Add("**FROZEN**");
            else if (wonder.TimerState()=="NoFiniteEstimate" || wonder.RemainingTurns==int.MaxValue) parts.Add("No finite ETA");
            else if (wonder.RemainingTurns >= 0) parts.Add($"~`{wonder.RemainingTurns}`t left");
            if (!string.IsNullOrWhiteSpace(wonder.EwcFailureFlags) && !IsNoneFlag(wonder.EwcFailureFlags))
                parts.Add($"FailureFlags=`{ShortFailureFlags(wonder.EwcFailureFlags)}`");
            if (!string.IsNullOrWhiteSpace(wonder.PlacementSettlementName))
                parts.Add($"Site=`{MapIdentity.Name(wonder.PlacementSettlementName)}`");
            if (wonder.PlacementSettlementGuid != 0UL)
                parts.Add($"SettlementId=`{wonder.PlacementSettlementGuid}`");
            if (wonder.CanUnclaimNow) parts.Add("CanUnclaim=`True`");
            else if (!string.IsNullOrWhiteSpace(wonder.UnclaimFailureFlags) && !IsNoneFlag(wonder.UnclaimFailureFlags))
                parts.Add($"Unclaim=BLOCKED(`{ShortFailureFlags(wonder.UnclaimFailureFlags)}`)");
            // v0.6.5 (P0-3/ACT-03): a claimed-but-unplaced Wonder is NOT a normal city-queue constructible.
            // Placement runs through the empire-wide construction order (`OrderStartEmpireWideConstruction`)
            // and the Industry is then contributed via the matching participation/shared project. Spell the
            // whole workflow out here so the model never retries an UnknownConstructible city_queue call.
            if (wonder.CanPlaceNow==true && !wonder.IsInConstruction &&
                !string.Equals(wonder.Status, "Built", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(EnginePanelInspector.ClaimedWonderPlacementCue(view,wonder) is {} cue
                    ? "**UNPLACED**. "+cue
                    : $"**UNPLACED**. Select a site from `map_city(cityId, previewItem=\"{wonder.DefinitionName}\")`. Place it via `city_queue(cityId, op=\"start_shared\", item=\"{wonder.DefinitionName}\", x, y)`. Check the queue before funding.");
            }
        }
        // Canonical engine placement-site gate (shared with map/availability vocabulary): known 0 sites is a
        // hard claim/placement block, a positive count is READY. Unknown/not-evaluated stays hidden here to
        // avoid repeating the on-demand explanation on every wonder row.
        if (wonder.ValidPlacementSitesKnown==true)
            parts.Add(ActionAvailabilityEvaluator.FormatWonderPlacementPreviewTag(wonder, view));
        return parts.Count == 0 ? string.Empty : " | " + string.Join(", ", parts);
    }

    /// <summary>[L2.8] Global claim rejection flags (engine CanClaimAnyArtificialWonder).</summary>
    internal static string FormatWonderClaimGlobalBlockLine(WondersAndProjectsState? wonders)
    {
        string flags = wonders?.ClaimAnyWonderFailures?.Trim() ?? string.Empty;
        if (flags.Length == 0 || IsNoneFlag(flags)) return string.Empty;
        return $"- **Wonder Claim Global Block (`claim_wonder`)**: `ClaimAnyWonderFailures=`{ShortFailureFlags(flags)}` — the engine currently rejects every Wonder claim for your empire; check the active-Wonder slot / Influence threshold / placement sites above before retrying.";
    }

    /// <summary>
    /// v0.6.7 (C-H4): invested/cost fallback for an EWC row. FOREIGN rows never render progress numbers
    /// (FoW: only owner/status/tile are public) and are labelled <c>Progress=Unknown</c> instead of being
    /// filled with a legacy 0/unmirrored cost; an own row whose canonical engine invested amount is unknown
    /// also stays <c>Unknown</c> rather than fabricating 0.
    /// </summary>
    internal static string FormatEwcInvestedOrUnknownTag(EmpireWideConstructionDto? ewc, int viewerEmpireIndex)
    {
        if (ewc == null) return string.Empty;
        if (ewc.EmpireIndex != viewerEmpireIndex)
            return ", Progress=Unknown (foreign row, FoW)";
        var cost = ConstructionDuration.ProjectCost(ewc);
        var invested = ConstructionDuration.ProjectInvestment(ewc);
        if (!invested.HasValue)
            return cost.HasValue ? ", Progress=Unknown" : ", Progress=Unknown (cost unknown)";
        return $", `{invested:0.###}/{cost?.ToString("0.###") ?? "Unknown"}` Ind";
    }

    /// <summary>
    /// [L2.8] Own-EWC progress tag (progress %, invested/cost, gain per turn, remaining turns, frozen,
    /// failure flags, participating own cities). Foreign rows never match the viewer index and return "".
    /// </summary>
    internal static string FormatEwcOwnProgressTag(EmpireWideConstructionDto? ewc, EmpireCompleteHumanView? view)
    {
        if (ewc == null || view == null || ewc.EmpireIndex != view.Meta.EmpireIndex) return string.Empty;
        var parts = new List<string>(6);
        if (ewc.ProgressLabel() is string progress) parts.Add(progress);
        var cost = ConstructionDuration.ProjectCost(ewc);
        var invested = ConstructionDuration.ProjectInvestment(ewc);
        if (invested.HasValue && cost.HasValue) parts.Add($"`{invested:0.###}/{cost:0.###}` Ind");
        else if (cost.HasValue) parts.Add($"Cost=`{cost:0.###}` Ind");
        if (ewc.ProductionGainRatio.HasValue) parts.Add($"Gain fraction/t=`{ewc.ProductionGainRatio:0.###}`");
        if (ewc.ProductionGainPerTurn >= 0f) parts.Add($"+`{ewc.ProductionGainPerTurn:0.###}` Ind/t");
        if (ewc.TimerState()=="Frozen" || ewc.RemainingTurns == -2) parts.Add("**FROZEN**");
        else if (ewc.TimerState()=="NoFiniteEstimate" || ewc.RemainingTurns==int.MaxValue) parts.Add("No finite ETA");
        else if (ewc.RemainingTurns >= 0) parts.Add($"~`{ewc.RemainingTurns}`t left");
        if (!string.IsNullOrWhiteSpace(ewc.FailureFlags) && !IsNoneFlag(ewc.FailureFlags))
            parts.Add($"FailureFlags=`{ShortFailureFlags(ewc.FailureFlags)}`");

        if (ewc.ParticipatingSettlementGuids != null && ewc.ParticipatingSettlementGuids.Count > 0)
        {
            var names = new List<string>(4);
            foreach (ulong guid in ewc.ParticipatingSettlementGuids)
            {
                if (names.Count >= 3) break;
                var settlement = view.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == guid);
                if (settlement == null) continue;
                string name = MapIdentity.Name(settlement.Name, $"City_{settlement.SettlementGuid}");
                if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
            }
            string namesPart = names.Count > 0 ? $" [{string.Join(", ", names)}{(ewc.ParticipatingSettlementGuids.Count > names.Count ? ", ..." : "")}]" : string.Empty;
            parts.Add($"Cities=`{ewc.ParticipatingSettlementGuids.Count}`{namesPart}");
        }
        return parts.Count == 0 ? string.Empty : " | " + string.Join(", ", parts);
    }

    /// <summary>
    /// [L2.8] Completion-Fame tag for an empire-wide construction row. Uses the engine wonder AddFame amount
    /// when a matching viewer wonder row exists; falls back to the legacy text only for legacy snapshots that
    /// carry no engine Fame surface (keeps the Batch 1 prompt assertions intact).
    /// </summary>
    internal static string FormatEwcCompletionFameTag(EmpireWideConstructionDto? ewc, WondersAndProjectsState? wonders)
    {
        if (ewc == null || string.IsNullOrWhiteSpace(ewc.DefinitionName)) return string.Empty;
        var matches = wonders?.ArtificialWonders?.Where(w => w.DefinitionName == ewc.DefinitionName).Take(2).ToArray();
        if (matches?.Length != 1) return ", CompletionFame=Unknown";
        string live=EnginePanelInspector.FirstOwnerFameLabel(matches[0],
            ewc.VisibleSiteOnly==false && matches[0].IsClaimedByViewer && ewc.EmpireIndex==matches[0].ClaimerEmpireIndex);
        if (live.Length!=0)return ", "+live;
        var amount = EnginePanelInspector.ResolveWonderFameValue(matches[0]);
        return amount.HasValue ? $", CompletionFame=`+{amount:0.###}` (engine)" : ", CompletionFame=Unknown";
    }

    /// <summary>
    /// [L2.8] Compact national-project rows (viewer-own only; the extractor never emits foreign rows).
    /// Renders engine lifecycle fields when present, legacy Family/Level/Tile otherwise.
    /// </summary>
    internal static string FormatNationalProjectLines(WondersAndProjectsState? wonders, EmpireCompleteHumanView? view) =>
        FormatNationalProjectLinesForPolicy(wonders, view, null);

    internal static string FormatNationalProjectLinesForPolicy(
        WondersAndProjectsState? wonders,
        EmpireCompleteHumanView? view,
        PromptBudgetPolicy? policy)
    {
        if (view==null || wonders!=view.WondersAndProjects)return "";
        return EnginePanelInspector.NationalProjectsOverviewForPolicy(view,compact:true,policy);
    }
}
