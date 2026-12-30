using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// v0.6.5 (P0-5 / P1-7): Bridge <see cref="GameActionResultDto.EngineFailureFlags"/> /
/// <see cref="GameActionResultDto.FailureCode"/> consumption + live city-queue / wonder-state echo for the
/// queue/buyout/participation/transfer failure paths (the Bridge now backfills read-only engine flags for orders
/// whose only pre-v0.6.5 feedback was a bare <c>Invalid</c>).
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal static bool IsQueueFailureRefreshAction(string? actionType)
    {
        string act = (actionType ?? string.Empty).Trim();
        return act is "enqueue_construction" or "participate_shared_project" or "buyout_construction"
            or "buyout_available_construction";
    }

    internal static bool IsTransferFailureRefreshAction(string? actionType) =>
        string.Equals((actionType ?? string.Empty).Trim(), "transfer_units", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Echoes the Bridge-side engine flags (raw read-only engine names) plus the aggregate failure code with one
    /// concrete next-step per code. Returns "" when the Bridge backfilled nothing (fail-closed).
    /// </summary>
    internal static string FormatBridgeEngineFlagsEcho(
        GameActionResultDto? bridgeResult,
        string actionType,
        Dictionary<string, string>? p)
    {
        if (bridgeResult == null) return string.Empty;
        var flags = (bridgeResult.EngineFailureFlags ?? new List<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f) && !f.Equals("None", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        string code = (bridgeResult.FailureCode ?? string.Empty).Trim();
        if (flags.Count == 0 && code.Length == 0) return string.Empty;

        var sb = new StringBuilder(220);
        sb.Append(" [EngineDiagnostics: FailureCode=").Append(code.Length == 0 ? "unknown" : code);
        if (flags.Count > 0) sb.Append(", EngineFailureFlags=").Append(string.Join(", ", flags));
        string next = BridgeFailureGuidance(code, flags, actionType, p);
        if (next.Length > 0) sb.Append("; NextStep=").Append(next);
        sb.Append(']');
        return sb.ToString();
    }

    private static string BridgeFailureGuidance(
        string code,
        List<string> flags,
        string actionType,
        Dictionary<string, string>? p)
    {
        string all = (code + " " + string.Join(" ", flags)).ToLowerInvariant();
        bool Has(string token) => all.Contains(token, StringComparison.Ordinal);
        int index = -1;
        if (p != null && int.TryParse(p.GetValueOrDefault("constructionIndex"), out int parsedIndex)) index = parsedIndex;

        if (Has("constructioninsidebattle") || Has("blockedbyactivebattle") || Has("settlementbesieged"))
            return "the City is inside an active Battle/Siege arena (engine pauses construction/buyout there) — resolve the battle/siege first (battle_command/siege_command), then retry after the next simulation tick/turn.";
        if (Has("queueindexinvalid") || Has("queueindexoutofrange"))
            return $"the queue changed since your snapshot — re-read the live City queue (view_panel(tab=\"cities\") / map_city) and use the CURRENT index{(index >= 0 ? $" (requested index was {index})" : string.Empty)} or item+(x,y).";
        if (Has("insufficientmoney") || Has("insufficientfunds") || Has("notenoughmoney") || Has("insufficientinfluence") || Has("notenoughinfluence"))
            return "not enough Money/Influence/Population for this buyout/placement — compare the live cost with Treasury/Influence/Population in the City panel, then gather resources or pick a cheaper action.";
        if (Has("notenoughpopulation") || Has("needmorepopulation") || Has("insufficientpopulation"))
            return "the City does not have enough Population for this Population buyout (or the placement needs more Population) — use Money/Industry instead or grow the City first.";
        if (Has("unitcannotusepopulationbuyout") || Has("cannotbeboughtoutwithpopulation"))
            return "military Units can never use Population buyout (Forced Labor) — use currency=\"Money\".";
        if (Has("moneybuyoutnotavailable") || Has("cannotbeboughtoutwithmoney") || Has("influencebuyoutnotavailable") || Has("cannotbeboughtoutwithinfluence") || Has("buyoutnotallowed"))
            return "this row/currency combination is not buyout-able (shared-project participation rows reject Money buyout; some constructibles only allow one currency) — contribute Industry or switch currency.";
        if (Has("constructiblelocked") || Has("lockedbytechnology") || Has("lockedbycivic") || Has("lockedbyera") || Has("lockedbynationalproject") || Has("unknownconstructible") || Has("constructibleunavailable"))
            return "the item is not in the City's live build menu (unknown definition name, or era/tech/civic-era/resource prerequisite) — copy the exact definitionName from view_panel(tab=\"cities\") and unlock the prerequisite first.";
        if (Has("nowonderplacement") || Has("novalidwonderplacementsite") || Has("novalidtileinregion") || Has("wonderplacementtileinvalid") || Has("positionnotvalid"))
            return "the requested wonder/placement tile is not engine-valid — use one of the live ValidSitesSample / map_city placement candidates, or free a matching terrain/region site in one of your Cities.";
        if (Has("wondernotclaimed"))
            return "claim_wonder first — a Wonder extension can only be placed after your empire owns the claim.";
        if (Has("wonderclaimedbyother"))
            return "another empire claimed this Cultural Wonder — pick a different Wonder.";
        if (Has("claimedwondernotplaced") || Has("empirewideconstructionnotstarted") || Has("sharedprojectnotstarted"))
            return "Place the shared project via `city_queue(cityId=\"<id>\", op=\"start_shared\", item=\"<id>\", x=..., y=...)`. Refresh the shared-project panel to see whether your city is contributing.";
        if (Has("wonderalreadystarted") || Has("alreadystarted") || Has("sharedprojectinprogress"))
            return "this Wonder/shared project is already under construction — contribute Industry to it via `city_queue(cityId=\"<id>\", op=\"shared\", item=\"<participationDefinitionName>\")` instead of starting/claiming it again.";
        if (Has("sharedprojectfrozen") || Has("empirewideconstructionfrozen"))
            return "the shared project is frozen by the engine — resolve the blocking condition (e.g. territory/siege state) first.";
        if (Has("wonderalreadybuilt") || Has("alreadyfinished"))
            return "this Wonder/project is already finished — no further action is needed.";
        if (Has("alreadyinqueue") || Has("uniqueconstructibleinconstruction"))
            return "this project is already queued in the City — adjust that queue row instead of adding a duplicate.";
        if (Has("targetarmystackexceeded") || Has("toomanyunitsselected"))
            return "the target army would exceed ArmyMaximumSize — move/split units out of the target army first, or transfer fewer units.";
        if (Has("waterlandtransferblocked") || Has("embarkationmismatch"))
            return "the two armies are on different domains (land vs water/embarked) — disembark/embark so both armies share one domain, then retry.";
        if (Has("armiesnotadjacent") || Has("notargetaround"))
            return "the two armies are not adjacent — move them next to each other (distance=1) first.";
        if (Has("nomovementpoints") || Has("notenoughmovement"))
            return "the transferring army has no Movement Points left — end_turn to refill MP, then retry.";
        if (Has("armylocked") || Has("armylockedbybattle"))
            return "one of the armies is locked (battle/siege) — resolve the battle first or wait until the lock clears.";
        if (Has("isrented") || Has("armyisrented"))
            return "rented mercenary armies cannot transfer/receive units — use one of your own armies.";
        if (Has("notowned") || Has("notsameempire") || Has("targetarmynotowned"))
            return "the transfer target/source is not your own army — pass own armyIds only.";
        if (Has("sciencelock") || Has("sciencemodeblocksnewconstruction"))
            return "the City has Scientist ScienceMode active (all Industry → Science) which freezes new queue items — toggle ScienceMode off via use_affinity first.";
        if (Has("citymodealreadyactive"))
            return "that city mode is already active in this City — toggle it off before re-applying.";
        if (Has("citymodeconflict"))
            return "another city mode is active in this City — toggle it off first.";
        if (Has("affinitytargetinvalid") || Has("territory") && Has("notyours"))
            return "the affinity target is not legal for this ability (own territory/adjacency/sphere/cooldown) — pick one of the legal targets listed in the ability panel.";
        if (Has("actionnotready") || Has("cooldown"))
            return "the ability/action is on cooldown — wait for the listed cooldown turns to elapse.";
        if (Has("settlementnotlive") || Has("settlementnotvalid"))
            return "the target City/Settlement no longer exists in the live Sandbox (captured/destroyed mid-turn) — re-read the fresh view before retrying.";
        return ExtendedBridgeFailureGuidance(all, actionType, p);
    }

    /// <summary>
    /// Live city-queue / wonder / shared-project echo appended on a definitively failed queue-family order. The
    /// turn-start snapshot can be stale in simultaneous play, so this describes the freshly re-read state.
    /// </summary>
    internal static string FormatLiveQueueActionEcho(GameActionCommandDto cmd, EmpireCompleteHumanView view)
    {
        if (cmd == null || view == null) return string.Empty;
        string act = (cmd.ActionType ?? string.Empty).Trim().ToLowerInvariant();
        if (act.Length == 0) return string.Empty;
        var p = cmd.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong cityGuid) || cityGuid == 0UL)
            return string.Empty;
        var city = view.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == cityGuid);
        if (city == null)
            return " [LiveQueueState: the target City is no longer in the fresh viewer snapshot (captured/destroyed mid-turn) — re-read view_panel(tab=\"cities\") before retrying]";

        string item = (p.GetValueOrDefault("constructibleName") ?? p.GetValueOrDefault("item") ?? string.Empty).Trim();
        var parts = new List<string>(10)
        {
            $"City={MapIdentity.Name(city.Name)}({cityGuid})",
            $"Status={city.Status}"
        };
        if (act == "buyout_construction")
        {
            int qIdx = int.TryParse(p.GetValueOrDefault("constructionIndex"), out int qi) ? qi : -1;
            parts.Add($"CurrentQueue={FormatLiveQueueRows(city, 8, view)}");
            if (qIdx >= 0 && city.ConstructionQueue != null)
            {
                if (qIdx < city.ConstructionQueue.Count)
                {
                    var row = city.ConstructionQueue[qIdx];
                    parts.Add($"Row[{qIdx}]={FormatQueueRow(row, view)}");
                    if (!string.IsNullOrWhiteSpace(row.FailureFlags))
                        parts.Add($"RowFailureFlags={row.FailureFlags}");
                }
                else
                {
                    parts.Add($"RequestedIndex={qIdx} is OUT OF RANGE (live queue length={city.ConstructionQueue.Count})");
                }
            }
        }
        else
        {
            var candidates=city.AvailableConstructions?.Where(c=>c!=null && c.DefinitionName==item).Take(2).ToList();
            if (candidates is {Count:>1})parts.Add("BuildMenu=ambiguous providers");
            else if (candidates is {Count:1})
            {
                var ac=candidates[0];
                parts.Add($"BuildMenuAvailable={ac.IsAvailable}");
                if(ac.ProviderEmpireIndex==-1)parts.Add("Provider=local");
                else if(DiplomaticViewerRules.KnowsMajor(view.Meta,ac.ProviderEmpireIndex))
                    parts.Add($"Provider=E{ac.ProviderEmpireIndex}");
                if (!string.IsNullOrWhiteSpace(ac.FailureFlags)) parts.Add($"FailureFlags={ac.FailureFlags}");
                if (!string.IsNullOrWhiteSpace(ac.FullFailureFlags)) parts.Add($"FullFailureFlags={ac.FullFailureFlags}");
                if (ac.ValidPlacementTilesTotalCount >= 0) parts.Add($"ValidPlacementTiles={ac.ValidPlacementTilesTotalCount}");
            }
            else if (!string.IsNullOrEmpty(item))
            {
                parts.Add($"BuildMenuAvailable=False Requested={item}");
            }
            parts.Add($"CurrentQueue={FormatLiveQueueRows(city, 8, view)}");
            if (!string.IsNullOrEmpty(item))
            {
                var queued=city.ConstructionQueue?.Where(q=>q!=null && q.DefinitionName==item);
                if (queued!=null)
                    foreach (var entry in queued)parts.Add($"AlreadyQueued[index={entry.QueueIndex}]");
            }
            string wonderParent = ResolveWonderParentName(view, item);
            if (!string.IsNullOrEmpty(wonderParent))
            {
                var wonder = view.WondersAndProjects?.ArtificialWonders?.FirstOrDefault(w =>
                    w != null && (string.Equals(w.DefinitionName, wonderParent, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(w.DefinitionName, item, StringComparison.OrdinalIgnoreCase)));
                if (wonder != null)
                {
                    parts.Add($"Wonder=(Status={wonder.Status}, Claimer={(wonder.ClaimerEmpireIndex is >=0 ? "E"+wonder.ClaimerEmpireIndex : "unreported")}, CanPlaceNow={wonder.CanPlaceNow?.ToString()??"unknown"}, "+
                        EditableQueueToolHandler.FormatWonderPlacementSiteState(wonder)+")");
                }
            }
        }

        if (act == "participate_shared_project")
        {
            string parent = ResolveEmpireWideParentName(view, item);
            if (string.IsNullOrEmpty(parent)) parent = item;
            var ewc = view.WondersAndProjects?.EmpireWideConstructions?.FirstOrDefault(e =>
                e != null && e.EmpireIndex == view.Meta.EmpireIndex &&
                (string.Equals(e.ParticipationDefinitionName, item, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(e.DefinitionName, parent, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(e.DefinitionName, item, StringComparison.OrdinalIgnoreCase)));
            if (ewc != null)
                parts.Add($"SharedProject=(Status={ewc.Status}, Invested={ewc.Invested:F0}/{ewc.Cost:F0}, Frozen={ewc.IsFrozen?.ToString() ?? "unknown"}, Flags={ewc.FailureFlags}, Tile={ewc.TileIndex})");
            else
                parts.Add($"SharedProject={parent} is NOT active for your empire in the fresh state (place/start it first)");
        }
        return " [LiveQueueState: " + string.Join(", ", parts) + "]";
    }

    private static string FormatLiveQueueRows(SettlementCompleteState city, int max, EmpireCompleteHumanView? view)
    {
        if (city?.ConstructionQueue == null || city.ConstructionQueue.Count == 0) return "empty";
        var sb = new StringBuilder();
        for (int i = 0; i < city.ConstructionQueue.Count && i < max; i++)
        {
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append(FormatQueueRow(city.ConstructionQueue[i], view));
        }
        if (city.ConstructionQueue.Count > max) sb.Append(" | +").Append(city.ConstructionQueue.Count - max).Append(" more");
        return sb.ToString();
    }

    private static string FormatQueueRow(QueuedConstructionDto? row, EmpireCompleteHumanView? view)
    {
        if (row == null) return "null";
        string tile = row.TargetTileIndex >= 0 ? $"@tile{row.TargetTileIndex}" : string.Empty;
        string cost = BuyoutLedger.HasMoneyPrice(row, view)
            ? $",MoneyBuyout={ConstructionQueueTiming.Amount(ConstructionDuration.ObservedAmount(row.BuyoutMoneyExact, row.BuyoutMoneyCost))}" : "";
        if (CatalogBuyoutInputs.IsSharedParticipation(row))
        {
            string Exact(decimal? n)=>n is >=0m ? n.Value.ToString("G29",CultureInfo.InvariantCulture) : "?";
            return $"[{row.QueueIndex}] {row.DefinitionName}{tile} (SharedProjectTotalInd={Exact(row.InvestedProductionExact)}/{Exact(row.ProductionCostExact)}{cost})";
        }
        string invested = ConstructionQueueTiming.Amount(ConstructionDuration.ObservedAmount(row.InvestedProductionExact, row.InvestedProduction));
        string total = ConstructionQueueTiming.Amount(ConstructionDuration.ObservedAmount(row.ProductionCostExact, row.ProductionCost));
        return $"[{row.QueueIndex}] {row.DefinitionName}{tile} (Invested={invested}/{total}{cost})";
    }

    private static string ResolveWonderParentName(EmpireCompleteHumanView? view, string item)
    {
        if (string.IsNullOrEmpty(item)) return string.Empty;
        var liveEwc = view?.WondersAndProjects?.EmpireWideConstructions?.FirstOrDefault(e =>
            e != null && string.Equals(e.ParticipationDefinitionName, item, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(e.DefinitionName));
        if (liveEwc != null) return liveEwc.DefinitionName;
        var liveWonder = view?.WondersAndProjects?.ArtificialWonders?.FirstOrDefault(w =>
            w != null && (string.Equals(w.ParticipationDefinitionName, item, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(w.DefinitionName, item, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(w.DefinitionName));
        if (liveWonder != null) return liveWonder.DefinitionName;
        // Fallback prefix rewrite only when the live list lacks the participation entry.
        if (item.StartsWith("Extension_ArtificialWonderParticipation_", StringComparison.OrdinalIgnoreCase))
            return "Extension_ArtificialWonder_" + item.Substring("Extension_ArtificialWonderParticipation_".Length);
        if (item.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase)) return item;
        return string.Empty;
    }

    private static string ResolveEmpireWideParentName(EmpireCompleteHumanView? view, string item)
    {
        if (string.IsNullOrEmpty(item)) return string.Empty;
        var liveEwc = view?.WondersAndProjects?.EmpireWideConstructions?.FirstOrDefault(e =>
            e != null && string.Equals(e.ParticipationDefinitionName, item, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(e.DefinitionName));
        if (liveEwc != null) return liveEwc.DefinitionName;
        var liveWonder = view?.WondersAndProjects?.ArtificialWonders?.FirstOrDefault(w =>
            w != null && string.Equals(w.ParticipationDefinitionName, item, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(w.DefinitionName));
        if (liveWonder != null) return liveWonder.DefinitionName;
        // Fallback prefix rewrite only when the live list lacks the participation entry.
        if (item.StartsWith("Extension_ArtificialWonderParticipation_", StringComparison.OrdinalIgnoreCase))
            return "Extension_ArtificialWonder_" + item.Substring("Extension_ArtificialWonderParticipation_".Length);
        if (item.StartsWith("EmpireWideConstructionParticipation_", StringComparison.OrdinalIgnoreCase))
            return "Extension_" + item.Substring("EmpireWideConstructionParticipation_".Length);
        return item;
    }
}
