using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): <c>city_admin</c> per-op legality pre-flights backed by the extracted
/// <see cref="SettlementCompleteState.SettlementActionSummaries"/> (engine <c>SettlementActionInfo</c>
/// mirrors + L1 department predicates), <see cref="SettlementCompleteState.AbsorbableCities"/>,
/// <see cref="SettlementCompleteState.PurchasableTerritories"/> and the wonder/EWC DTO lifecycle.
/// Fail-closed: unknown summary rows never fabricate a rejection; only engine-proven blockers are echoed.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    /// <summary>Maps Bridge action type -> <see cref="SettlementActionSummaryDto.OperationName"/>.</summary>
    internal static readonly IReadOnlyDictionary<string, string> CityAdminActionToSummaryOp =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["settlement_procession"] = "procession",
            ["settlement_inquisition"] = "inquisition",
            ["settlement_banish"] = "banish",
            ["settlement_sacrifice"] = "sacrifice",
            ["merge_city"] = "merge_city",
            ["buy_neighbour_territory"] = "buy_territory",
            ["liberate_settlement"] = "liberate",
            ["change_capital"] = "change_capital",
            ["set_assignment_policy"] = "policy",
            ["unclaim_wonder"] = "unclaim_wonder",
        };

    internal static SettlementCompleteState? FindOwnSettlement(EmpireCompleteHumanView view, string guidText) =>
        ulong.TryParse(guidText, out ulong guid)
            ? view.Settlements.FirstOrDefault(s => s.SettlementGuid == guid)
            : null;

    private static bool FlagIndicatesDetachAllFailure(string? failureFlags) =>
        !string.IsNullOrWhiteSpace(failureFlags) &&
        (failureFlags.Contains("CanDetachAllTerritories", StringComparison.OrdinalIgnoreCase) ||
         failureFlags.Contains("CannotDetachAllTerritories", StringComparison.OrdinalIgnoreCase) ||
         failureFlags.Contains("DetachAll", StringComparison.OrdinalIgnoreCase));

    internal static SettlementActionSummaryDto? FindActionSummary(SettlementCompleteState? settlement, string operationName) =>
        settlement?.SettlementActionSummaries?.FirstOrDefault(s =>
            string.Equals(s.OperationName, operationName, StringComparison.OrdinalIgnoreCase));

    internal static string FormatActionSummaryEcho(SettlementActionSummaryDto? summary)
    {
        if (summary == null) return string.Empty;
        var parts = new List<string>(6);
        if (summary.AvailabilityKnown == false) parts.Add("CanDoNow=unknown");
        else if (!summary.CanDoNow) parts.Add("CanDoNow=False");
        if (!string.IsNullOrWhiteSpace(summary.ActionName)) parts.Add($"Action={summary.ActionName}");
        if (!string.IsNullOrWhiteSpace(summary.FailureFlags)) parts.Add($"FailureFlags={summary.FailureFlags}");
        if (summary.RemainingCooldown > 0) parts.Add($"Cooldown={summary.RemainingCooldown}t");
        if (!string.IsNullOrWhiteSpace(summary.UnlockRequirement)) parts.Add($"Unlock={summary.UnlockRequirement}");
        if (ConstructionDuration.ObservedAmount(summary.CostExact,summary.Cost) is decimal cost && summary.CurrencyType is "Money" or "Influence" or "Population")
            parts.Add($"Cost={cost:0.###} {summary.CurrencyType}");
        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
    }

    private static ArtificialWonderDto? ExactWonder(EmpireCompleteHumanView view,string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var matches=view.WondersAndProjects.ArtificialWonders.Where(w=>w.DefinitionName==name).Take(2).ToArray();
        return matches.Length==1 ? matches[0] : null;
    }

    private static EmpireWideConstructionDto? ExactOwnProject(EmpireCompleteHumanView view,string name)
    {
        int seat=view.Meta.EmpireIndex;
        if (seat<0 || string.IsNullOrWhiteSpace(name))return null;
        var matches=view.WondersAndProjects.EmpireWideConstructions
            .Where(p=>p.EmpireIndex==seat && p.DefinitionName==name).Take(2).ToArray();
        return matches.Length==1 ? matches[0] : null;
    }

    internal static (string? Currency, bool Mismatch) ResolveMergeCityCurrency(
        EmpireCompleteHumanView view,
        SettlementCompleteState? src)
    {
        string? summaryCurrency = FindActionSummary(src, "merge_city")?.CurrencyType?.Trim();
        if (summaryCurrency is not ("Money" or "Influence"))
            summaryCurrency = null;

        string? flagCurrency = null;
        bool flagConflict = false;
        foreach (var settlement in view.Settlements)
        {
            if (settlement?.AttachableTerritories == null) continue;
            foreach (var attach in settlement.AttachableTerritories)
            {
                string? c = attach?.AttachCurrency?.Trim();
                if (c is not ("Money" or "Influence")) continue;
                if (flagCurrency == null) flagCurrency = c;
                else if (!string.Equals(flagCurrency, c, StringComparison.Ordinal))
                {
                    flagConflict = true;
                    break;
                }
            }
            if (flagConflict) break;
        }
        if (flagConflict) return (null, true);
        if (summaryCurrency != null && flagCurrency != null &&
            !string.Equals(summaryCurrency, flagCurrency, StringComparison.Ordinal))
            return (null, true);
        return (summaryCurrency ?? flagCurrency, false);
    }

    internal static string FormatMergeCityB9Note(
        EmpireCompleteHumanView view,
        SettlementCompleteState? src,
        MatchRulesSnapshotDto? matchRules)
    {
        var (currency, mismatch) = ResolveMergeCityCurrency(view, src);
        if (mismatch)
            return " [CurrencyMismatch: merge_city summary currency conflicts with BuyOutpostWithMoney (2097152) attach currency; refresh cities before merging.]";
        if (matchRules?.GameSpeed is { MoneyInstantCostMultiplier: decimal mMult, InfluenceInstantCostMultiplier: decimal iMult } &&
            mMult != iMult &&
            string.Equals(currency, "Influence", StringComparison.Ordinal))
        {
            return FormattableString.Invariant(
                $" [B9: GetMergeCityIntoCityCost scales Influence merge quotes by MoneyInstantCostMultiplier={mMult:0.###} instead of InfluenceInstantCostMultiplier={iMult:0.###} (BuyOutpostWithMoney=2097152 unset).]");
        }
        return string.Empty;
    }

    internal static string? ValidateCityAdminOpPreflight(
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        string act) =>
        ValidateCityAdminOpPreflight(cmd, view, p, act, matchRules: null);

    internal static string? ValidateCityAdminOpPreflight(
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        string act,
        MatchRulesSnapshotDto? matchRules)
    {
        switch (act)
        {
            case "merge_city":
            {
                string srcText = p.GetValueOrDefault("cityToMergeGuid") ?? string.Empty;
                string dstText = p.GetValueOrDefault("targetCityGuid") ?? string.Empty;
                var src = FindOwnSettlement(view, srcText);
                var dst = FindOwnSettlement(view, dstText);
                if (src == null)
                    return $"ERROR [InvalidCityId]: `cityId={srcText}` (City to merge) not found among your settlements.";
                if (dst == null)
                    return $"ERROR [InvalidTargetCityId]: `targetCityId={dstText}` (absorbing City) not found among your settlements.";
                if (src.SettlementGuid == dst.SettlementGuid)
                    return "ERROR [SameCityMerge]: `cityId` and `targetCityId` are the same City.";
                if (!src.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [MergeSourceNotCity]: `cityId={srcText}` has `Status={src.Status}` — only a City (`Status=City`) can be absorbed into another City.";
                if (!dst.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [MergeTargetNotCity]: `targetCityId={dstText}` has `Status={dst.Status}` — the absorbing settlement must be a City (`Status=City`).";
                var currencyInfo = ResolveMergeCityCurrency(view, src);
                if (currencyInfo.Mismatch)
                    return $"ERROR [MergeCurrencyMismatch]: {MapIdentity.Name(src.Name)} `merge_city` summary currency conflicts with `BuyOutpostWithMoney (2097152)` attach currency. Refresh cities before merging.";
                if (src.AbsorbableCities != null && src.AbsorbableCities.Count > 0)
                {
                    var quotes = src.AbsorbableCities.Where(c => c.TargetCityGuid == dst.SettlementGuid).Take(2).ToArray();
                    if (quotes.Length>1)
                        return "ERROR [MergeQuoteAmbiguous] Refresh the source city's merge options. No unique target quote.";
                    if (quotes.Length==0)
                    {
                        string list = string.Join(", ", src.AbsorbableCities.Select(c =>
                            $"{MapIdentity.Name(c.TargetCityName, "City")}({c.TargetCityGuid}, CanMerge={c.CanMergeNow}, Flags={c.FailureFlags})"));
                        return $"ERROR [MergeTargetNotEligible]: {MapIdentity.Name(dst.Name)} (`{dst.SettlementGuid}`) is not a legal absorb target for {MapIdentity.Name(src.Name)}. Live merge candidates: [{list}].";
                    }
                    var candidate=quotes[0];
                    if (!candidate.CanMergeNow)
                    {
                        string currencyLabel = currencyInfo.Currency != null ? $" {currencyInfo.Currency}" : string.Empty;
                        string b9Note = FormatMergeCityB9Note(view, src, matchRules);
                        return $"ERROR [MergeUnavailable]: Cannot merge {MapIdentity.Name(src.Name)} into {MapIdentity.Name(dst.Name)} now — EngineFailureFlags=`{candidate.FailureFlags}` (`Cost={ExpansionQuote.Price(candidate.CostExact,candidate.Cost)}{currencyLabel}`). {(string.IsNullOrWhiteSpace(candidate.FailureFlags) ? "Check both cities' status (capital, siege, being settled) in view_panel(tab=\"cities\")." : "Fix the blocked condition first; OrderMergeCityIntoCity has no partial execution.")}{b9Note}";
                    }
                }
                break;
            }

            case "liberate_settlement":
            {
                string text = p.GetValueOrDefault("settlementGuid") ?? string.Empty;
                var settlement = FindOwnSettlement(view, text);
                if (settlement == null)
                    return $"ERROR [InvalidCityId]: `cityId={text}` not found among your settlements.";
                if (!settlement.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [LiberateNeedsCity]: `cityId={text}` has `Status={settlement.Status}` — only an own non-capital, non-captured City (`Status=City`) can be liberated.";
                if (settlement.OriginalEmpireIndex >= 0 || OccupationReading.Captured(settlement))
                    return "ERROR [SettlementCaptured]: Captured/occupied cities cannot be liberated (SettlementCaptured); liberate releases an own non-capital, non-captured City into a peaceful Independent People.";
                if (settlement.IsCapital)
                    return $"ERROR [CannotLiberateCapital]: {MapIdentity.Name(settlement.Name)} is your capital — liberate releases an own non-capital, non-captured City into a peaceful Independent People.";
                bool detachAll = bool.TryParse(p.GetValueOrDefault("detachAllTerritories"), out bool parsedDetach) && parsedDetach;
                var summary = FindActionSummary(settlement, "liberate");
                bool detachFlagged = summary != null && !string.IsNullOrWhiteSpace(summary.FailureFlags) &&
                    FlagIndicatesDetachAllFailure(summary.FailureFlags);
                if (summary != null && !summary.CanDoNow && !string.IsNullOrWhiteSpace(summary.FailureFlags))
                {
                    string detachNote = detachAll && detachFlagged
                        ? " `CanDetachAllTerritories` failed while `detachAllTerritories=true` (retry with `detachAllTerritories=false` only if keeping territories attached is intended)."
                        : string.Empty;
                    return $"ERROR [LiberateUnavailable]: Cannot liberate {MapIdentity.Name(settlement.Name)} now — EngineFailureFlags=`{summary.FailureFlags}` ({FormatActionSummaryEcho(summary)}).{detachNote}";
                }
                if (detachAll && detachFlagged && summary != null)
                    return $"ERROR [LiberateDetachAllUnavailable]: Cannot liberate {MapIdentity.Name(settlement.Name)} with `detachAllTerritories=true` — `CanDetachAllTerritories` failed (`EngineFailureFlags={summary.FailureFlags}`, {FormatActionSummaryEcho(summary)}).";
                break;
            }

            case "change_capital":
            {
                string text = p.GetValueOrDefault("settlementGuid") ?? string.Empty;
                var settlement = FindOwnSettlement(view, text);
                if (settlement == null)
                    return $"ERROR [InvalidCityId]: `cityId={text}` not found among your settlements.";
                if (!settlement.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [NotACity]: {MapIdentity.Name(settlement.Name)} (`{text}`) has `Status={settlement.Status}` — only a City can become the capital.";
                if (settlement.IsCapital)
                    return $"ERROR [AlreadyCapital]: {MapIdentity.Name(settlement.Name)} is already your capital — pass a different City (`IsCapital=False`).";
                if (settlement.ActiveSiege != null && !EnginePanelInspector.IsBridgeV063ZombieSiege(settlement.ActiveSiege, view))
                    return $"ERROR [CapitalBesieged]: {MapIdentity.Name(settlement.Name)} is under siege — the capital cannot be moved to a besieged City.";
                var summary = FindActionSummary(settlement, "change_capital");
                if (summary != null && !summary.CanDoNow && !string.IsNullOrWhiteSpace(summary.FailureFlags))
                    return $"ERROR [ChangeCapitalUnavailable]: Cannot move the capital to {MapIdentity.Name(settlement.Name)} now — EngineFailureFlags=`{summary.FailureFlags}` ({FormatActionSummaryEcho(summary)}).";
                break;
            }

            case "set_assignment_policy":
            {
                string text = p.GetValueOrDefault("settlementGuid") ?? string.Empty;
                var settlement = FindOwnSettlement(view, text);
                if (settlement == null)
                    return $"ERROR [InvalidCityId]: `cityId={text}` not found among your settlements.";
                if (!settlement.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                    return $"ERROR [NotACity]: {MapIdentity.Name(settlement.Name)} (`{text}`) has `Status={settlement.Status}` — population assignment policies exist only in Cities.";
                bool hasPriorityOrder = TryGetNonEmpty(p, "priorityOrder", out _);
                bool hasPolicy = TryGetNonEmpty(p, "policyName", out string policyName);
                if (!hasPriorityOrder && !hasPolicy)
                    return "ERROR [MissingPolicyTarget]: `set_assignment_policy` requires either `policyName` or `priorityOrder`.";
                if (hasPolicy && !string.IsNullOrWhiteSpace(settlement.PopulationAssignmentPolicyName) &&
                    string.Equals(settlement.PopulationAssignmentPolicyName, policyName, StringComparison.OrdinalIgnoreCase))
                {
                    return $"ERROR [PolicyAlreadyActive]: {MapIdentity.Name(settlement.Name)} already uses `PopulationAssignmentPolicy={settlement.PopulationAssignmentPolicyName}` — passing it again is a no-op. Use `priorityOrder` to change the expert assignment order, or pick a different policy.";
                }
                var summary = FindActionSummary(settlement, "policy");
                if (summary != null && summary.ItemName?.Length > 0 && hasPolicy)
                {
                    // Summary carries the currently active policy; kept as informational echo only (no rejection).
                }
                break;
            }

            case "change_revolution_state":
                return "ERROR [ReadOnlyRevolution]: The game resolves revolutions at turn end.";

            case "unclaim_wonder":
            {
                string name = p.GetValueOrDefault("wonderName") ?? "";
                if (string.IsNullOrWhiteSpace(name)) return "ERROR [MissingWonderName] Choose your claimed wonder.";
                var wonder = ExactWonder(view,name);
                int seat = view.Meta.EmpireIndex;
                if (wonder==null || seat<0 || wonder.ClaimedByEmpireIndex!=seat ||
                    wonder.ClaimerEmpireIndex>=0 && wonder.ClaimerEmpireIndex!=seat ||
                    PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                        (!wonder.IsClaimedByViewer || wonder.ClaimerEmpireIndex!=seat))
                    return "ERROR [WonderNotClaimedByYou] The exact wonder is not confirmed as your claim.";
                if (wonder.IsInConstruction || wonder.Status=="InConstruction")
                {
                    var project = ExactOwnProject(view,name);
                    string hint = project==null || string.IsNullOrWhiteSpace(project.ParticipationDefinitionName)
                        ? "Inspect the active project for its exact ParticipationDefinitionName."
                        : $"Check city membership before using `city_queue(cityId, op=\"shared\", item=\"{project.ParticipationDefinitionName}\")`.";
                    return $"ERROR [WonderAlreadyInConstruction] {name} is already placed. {hint}";
                }
                if (wonder.IsBuilt || wonder.Status!="Claimed" || wonder.BuiltTileIndex>=0 ||
                    view.WondersAndProjects.EmpireWideConstructions.Any(e=>e.EmpireIndex==seat && e.DefinitionName==name && e.IsAllocated))
                    return $"ERROR [WonderCannotBeUnclaimed] {name} requires an unplaced claim. Status={wonder.Status}.";
                if (!wonder.CanUnclaimNow || !wonder.UnclaimAvailabilityKnown && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                    return $"ERROR [WonderUnclaimBlocked] Release of {name} is unavailable or unconfirmed. Engine flags {wonder.UnclaimFailureFlags}.";
                break;
            }
        }
        return null;
    }

    /// <summary>
    /// Batch 2: adds the Batch 2 <c>SettlementActionSummaries</c> evidence (cooldown / unlock / cost / flags)
    /// to the Batch 1 settlement-action error messages without changing their existing wording.
    /// </summary>
    internal static string AppendSettlementActionSummaryEcho(
        EmpireCompleteHumanView view,
        GameActionCommandDto cmd,
        string message)
    {
        if (cmd?.Parameters == null || string.IsNullOrEmpty(message)) return message;
        if (!CityAdminActionToSummaryOp.TryGetValue(cmd.ActionType ?? string.Empty, out string? opName)) return message;
        string guidText = cmd.Parameters.GetValueOrDefault("settlementGuid")
                          ?? cmd.Parameters.GetValueOrDefault("campGuid")
                          ?? cmd.Parameters.GetValueOrDefault("cityToMergeGuid")
                          ?? string.Empty;
        var settlement = FindOwnSettlement(view, guidText);
        var summary = FindActionSummary(settlement, opName);
        string echo = FormatActionSummaryEcho(summary);
        if (string.IsNullOrEmpty(echo) || message.Contains(echo, StringComparison.Ordinal)) return message;
        return $"{message} [CityAdmin op={opName}: {echo}]";
    }
}
