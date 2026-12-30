using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): <c>city_admin</c> parameter contract + <c>develop_deposit</c> DTO-driven translation.
/// All participants use the same tool schema. Revolution state is read-only.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal static readonly IReadOnlyList<string> CityAdminOps = new[]
    {
        "procession", "inquisition", "banish", "sacrifice", "merge_city", "buy_territory",
        "liberate", "change_capital", "unclaim_wonder", "policy", "remove_improvement"
    };

    /// <summary>Ops that act on <c>cityId</c> as a City settlement GUID.</summary>
    private static readonly HashSet<string> CityAdminCityOps = new(StringComparer.OrdinalIgnoreCase)
    {
        "procession", "inquisition", "banish", "sacrifice", "merge_city", "buy_territory",
        "liberate", "change_capital", "policy", "remove_improvement"
    };

    internal static readonly string CityAdminItemSemanticsHelp =
        "Use the Wonder definition for unclaim_wonder and the population assignment policy definition for policy (or use priorityOrder). remove_improvement needs one current built definition and confirm=true. Other operations do not accept item.";

    internal static readonly string CityAdminOpTargetsHelp =
        "Target fields: cityId (City settlementGuid), targetCityId (merge_city absorbing city), " +
        "territoryId (buy_territory), item (wonder/policy/improvement), priorityOrder (policy expert order), confirm (removal).";

    private static (string? Error, string? BridgeAction) TranslateCityAdminCommand(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p)
    {
        string op = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
        string cityId = (args.GetValueOrDefault("cityId") ?? string.Empty).Trim();
        string item = (args.GetValueOrDefault("item") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(op))
            return ($"ERROR [MissingCityAdminOp]: `op` is required for `city_admin`. Valid ops: `{string.Join("`, `", CityAdminOps)}`.", null);
        if (!CityAdminOps.Contains(op))
            return ($"ERROR [InvalidCityAdminOp]: Unsupported `city_admin` op `{op}`. Valid ops: `{string.Join("`, `", CityAdminOps)}`.", null);

        if (CityAdminCityOps.Contains(op) && string.IsNullOrEmpty(cityId))
        {
            string paramHint = op == "merge_city" ? "cityId + targetCityId" : "cityId";
            return ($"ERROR [MissingCityId]: `city_admin(op=\"{op}\")` requires `{paramHint}` ({CityAdminOpTargetsHelp}).", null);
        }

        if (op == "unclaim_wonder" && string.IsNullOrWhiteSpace(item))
            return ("ERROR [MissingWonderItem] Use only op=unclaim_wonder and item=WonderDefinitionName. Omit cityId.",null);
        if (op == "unclaim_wonder" &&
            (args.Keys.Any(key=>key is not ("op" or "item")) || args.TryGetValue("item",out var exact) && exact!=item))
            return ("ERROR [UnexpectedAdminParameter] Omit cityId. Pass only op=unclaim_wonder and item=WonderDefinitionName from the wonders panel.",null);
        if (op == "remove_improvement")
        {
            var reason = SettlementOrderSelection.Check("city_admin",args,view);
            if (reason != null) return (reason,null);
            if (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
                !ulong.TryParse(cityId,out ulong id) ||
                InfrastructureSelection.Bind(view,id,item) is not string proof || proof.Length == 0)
                return ("ERROR [ImprovementUnavailable] Refresh this city's completed improvements.",null);
            p["settlementGuid"] = cityId;
            p["improvementName"] = item;
            p["confirm"] = "true";
            p[InfrastructureSelection.Field] = proof;
            return (null,"remove_settlement_improvement");
        }
        if (args.ContainsKey("confirm") || args.ContainsKey("item") && op is not ("unclaim_wonder" or "policy") ||
            args.ContainsKey("detachAllTerritories") && op!="liberate" || args.ContainsKey("priorityOrder") && op!="policy" ||
            args.ContainsKey("territoryId") && op!="buy_territory" || args.ContainsKey("targetCityId") && op!="merge_city" ||
            !CityAdminCityOps.Contains(op) && args.ContainsKey("cityId"))
            return ("ERROR [UnexpectedAdminParameter] Specify only arguments used by the selected operation.",null);
        switch (op)
        {
            case "procession":
                p["settlementGuid"] = cityId;
                return (null, "settlement_procession");
            case "inquisition":
                p["settlementGuid"] = cityId;
                return (null, "settlement_inquisition");
            case "banish":
                p["settlementGuid"] = cityId;
                return (null, "settlement_banish");
            case "sacrifice":
                p["settlementGuid"] = cityId;
                return (null, "settlement_sacrifice");

            case "merge_city":
            {
                string targetCityId = (args.GetValueOrDefault("targetCityId")
                                       ?? args.GetValueOrDefault("targetId")
                                       ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(targetCityId))
                    return ($"ERROR [MissingTargetCityId]: `city_admin(op=\"merge_city\")` requires `targetCityId` (the absorbing City); `cityId` is the City that gets absorbed (its `cityId` must be MERGED INTO `targetCityId`).", null);
                p["cityToMergeGuid"] = cityId;
                p["targetCityGuid"] = targetCityId;
                return (null, "merge_city");
            }

            case "buy_territory":
            {
                string territoryId = (args.GetValueOrDefault("territoryId")
                                      ?? args.GetValueOrDefault("territoryIndex")
                                      ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(territoryId))
                    return ("ERROR [MissingTerritoryId]: `city_admin(op=\"buy_territory\")` requires integer `territoryId` of an adjacent foreign non-main territory (see `PurchasableTerritories` in `[L2.4]`/`view_panel(tab=\"cities\")`).", null);
                if (!int.TryParse(territoryId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrIdx) || terrIdx < 0)
                    return ($"ERROR [InvalidTerritoryId]: `buy_territory` requires an INTEGER `territoryId` (got `{territoryId}`).", null);
                p["settlementGuid"] = cityId;
                p["territoryIndex"] = terrIdx.ToString(CultureInfo.InvariantCulture);
                return (null, "buy_neighbour_territory");
            }

            case "liberate":
                if (!bool.TryParse(args.GetValueOrDefault("detachAllTerritories"),out var detach))
                    return ("ERROR [DetachChoiceRequired] Choose detachAllTerritories=true or false.",null);
                p["detachAllTerritories"]=detach?"true":"false";
                p["settlementGuid"] = cityId;
                return (null, "liberate_settlement");

            case "change_capital":
                p["settlementGuid"] = cityId;
                return (null, "change_capital");

            case "unclaim_wonder":
                p["wonderName"] = item;
                return (null, "unclaim_wonder");

            case "policy":
            {
                bool hasPriorityOrder = TryGetNonEmpty(args, "priorityOrder", out string priorityOrder);
                bool hasPolicyItem = !string.IsNullOrEmpty(item);
                if (hasPriorityOrder && hasPolicyItem)
                    return ("ERROR [AmbiguousPolicyTarget]: `city_admin(op=\"policy\")` accepts EITHER `priorityOrder` (expert workplace order, e.g. `\"Food,Industry,Science,Money\"`) OR `item` (PopulationAssignmentPolicy DefinitionName) — not both. Drop one of them.", null);
                if (hasPriorityOrder)
                {
                    var (normalized, orderErr) = NormalizeWorkplacePriorityOrder(priorityOrder);
                    if (orderErr != null) return (orderErr, null);
                    p["settlementGuid"] = cityId;
                    p["priorityOrder"] = normalized;
                    return (null, "set_assignment_policy");
                }
                if (hasPolicyItem)
                {
                    p["settlementGuid"] = cityId;
                    p["policyName"] = item;
                    return (null, "set_assignment_policy");
                }
                return ("ERROR [MissingPolicyTarget]: `city_admin(op=\"policy\")` requires either `item` (a PopulationAssignmentPolicy DefinitionName, current value shown as `AssignmentPolicy` in `[L2.4]`) or `priorityOrder` (e.g. `\"Food,Industry,Science,Money\"`).", null);
            }

        }

        return ($"ERROR [InvalidCityAdminOp]: Unsupported `city_admin` op `{op}`.", null);
    }

    /// <summary>
    /// Validates/normalizes a comma-separated workplace priority order. The engine expert order is a full
    /// permutation of the four workplaces; unknown tokens are rejected instead of silently falling back to
    /// Industry (which previously produced a wrong assignment with a bogus success echo).
    /// </summary>
    internal static (string Normalized, string? Error) NormalizeWorkplacePriorityOrder(string raw)
    {
        var tokens = (raw ?? string.Empty)
            .Split(new[] { ',', '>', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (tokens.Count == 0)
            return (string.Empty, "ERROR [EmptyPriorityOrder]: `priorityOrder` must list workplaces in priority order, e.g. `\"Food,Industry,Science,Money\"`.");

        var canonical = new List<string>(tokens.Count);
        foreach (string token in tokens)
        {
            string normalized = token.Trim().ToLowerInvariant() switch
            {
                "food" or "farmer" or "farmers" => "Food",
                "industry" or "worker" or "workers" or "production" => "Industry",
                "money" or "trader" or "traders" or "trade" => "Money",
                "science" or "researcher" or "researchers" or "scientist" or "scientists" => "Science",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(normalized))
            {
                return (string.Empty,
                    $"ERROR [InvalidPriorityOrderToken]: `{token}` is not a valid workplace priority token. Legal tokens (aliases accepted): `Food`/`Farmer`, `Industry`/`Worker`, `Money`/`Trader`, `Science`/`Researcher`.");
            }
            if (canonical.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                return (string.Empty, $"ERROR [DuplicatePriorityOrderToken]: workplace `{normalized}` appears more than once in `priorityOrder` — pass each of the 4 workplaces exactly once.");
            canonical.Add(normalized);
        }

        if (canonical.Count != 4)
        {
            return (string.Empty,
                $"ERROR [IncompletePriorityOrder]: `priorityOrder` must contain all 4 workplaces exactly once (Food, Industry, Money, Science) — got `{canonical.Count}` (`{string.Join(",", canonical)}`). The engine expert assignment policy requires a full 4-slot permutation.");
        }
        return (string.Join(",", canonical), null);
    }

    // =========================================================================================
    // develop_deposit (Batch 2: DTO-driven ExtractorDefinitionName / currency verdicts / costs)
    // =========================================================================================

    /// <summary>
    /// Finds the viewer's own settlement carrying a Batch 2 per-deposit diagnostic row for the target tile
    /// (only own camps/cities emit <see cref="SettlementCompleteState.DepositDevelopmentOptions"/>).
    /// </summary>
    internal static DepositDevelopmentOptionDto? FindDepositDevelopmentOption(
        EmpireCompleteHumanView view,
        int tileIndex,
        out SettlementCompleteState? owningSettlement)
    {
        owningSettlement = null;
        if (view?.Settlements == null || tileIndex < 0) return null;
        foreach (var settlement in view.Settlements)
        {
            var options = settlement.DepositDevelopmentOptions;
            if (options == null || options.Count == 0) continue;
            var match = options.FirstOrDefault(o => o.TileIndex == tileIndex);
            if (match == null) continue;
            owningSettlement = settlement;
            return match;
        }
        return null;
    }

    internal static string FormatDepositOptionDiagnostics(DepositDevelopmentOptionDto? option)
    {
        if (option == null) return string.Empty;
        var parts = new List<string>(6);
        if (ActionAvailabilityEvaluator.IsArchivedDeposit(option) && !string.IsNullOrEmpty(option.BlockReason)) parts.Add($"BlockReason={option.BlockReason}");
        if (!string.IsNullOrEmpty(option.FullFailureFlags)) parts.Add($"FailureFlags={option.FullFailureFlags}");
        if (!string.IsNullOrEmpty(option.PlacementFailureFlags)) parts.Add($"PlacementFlags={option.PlacementFailureFlags}");
        if (!string.IsNullOrEmpty(option.ExtractorDefinitionName)) parts.Add($"Extractor={option.ExtractorDefinitionName}");
        if (ConstructionDuration.ObservedAmount(option.InfluenceTotalExact, option.InfluenceTotalCost) is decimal total)
            parts.Add($"InfluenceTotal={total:0.###}");
        if (option.AlreadyExtracted==true) parts.Add("AlreadyExtracted=True");
        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
    }
}
