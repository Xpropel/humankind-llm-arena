using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): unified engine failure-diagnostic backfill for <see cref="SimulationOrderToolHandler"/>.
/// <para>
/// Priority order: (1) zero-reflection viewer-empire <see cref="TurnMetaAndVictoryState.BlockedEmpireActions"/>
/// (<c>AI.Entities.MajorEmpire.ActionFailureFlags[(int)ActionType]</c>) mapped from the Bridge action type;
/// (2) Batch 2 DTO failure fields (army upgrade/heal flags, city-admin op summaries, wonder lifecycle flags,
/// civic/research/minor/diplomacy/deposit flags). A hard bridge <c>Invalid</c>/<c>Rejected</c> therefore always
/// carries the engine's own reason when the viewer snapshot has one; Timeout keeps the Batch 1 three-state
/// PendingOrUnverified semantics (this helper is only reached on definitive failures).
/// </para>
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    /// <summary>Bridge action type -> engine <c>Data.Simulation.ActionType</c> name (for BlockedEmpireActions lookup).</summary>
    private static readonly Dictionary<string, string> BridgeActionToEngineAction = new(StringComparer.OrdinalIgnoreCase)
    {
        ["settlement_procession"] = "SettlementProcession",
        ["settlement_inquisition"] = "InquisitionOnSettlement",
        ["settlement_banish"] = "BanishPopulationFromSettlement",
        ["merge_city"] = "AbsorbCity",
        ["buy_neighbour_territory"] = "BuyNeighbourSettlementWithMoney",
        ["change_capital"] = "MoveCapital",
        ["evolve_outpost_to_city"] = "EvolveOutpostToCity",
        ["ransack_tile"] = "Ransack",
        ["demilitarize_territory"] = "DemilitarizeTerritory",
        ["nuclear_strike"] = "UseNuclearWeapon",
        ["leverage_action"] = "UseLeverageAction",
        ["manipulate_city"] = "AdvancedInfiltration",
        ["disrupt_district"] = "AdvancedInfiltration",
        ["exploit_district"] = "AdvancedInfiltration",
        ["steal_trade"] = "AdvancedInfiltration"
    };

    internal static string AppendEngineDiagnostics(
        GameActionCommandDto cmd,
        string rawMsg,
        EmpireCompleteHumanView view,
        ToolSessionContext? ctx = null,
        GameActionResultDto? bridgeResult = null)
    {
        string msg = rawMsg ?? string.Empty;
        if (cmd == null || view == null) return msg;
        string act = (cmd.ActionType ?? string.Empty).Trim();
        var p = cmd.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // v0.6.5 (P0-5): Bridge read-only engine FailureFlags/FailureCode for transfer/buyout/enqueue/affinity/participate.
        msg = AppendUnique(msg, FormatBridgeEngineFlagsEcho(bridgeResult, act, p));
        msg = AppendUnique(msg, FormatBlockedEmpireActionEcho(act, p, view));

        switch (act.ToLowerInvariant())
        {
            case "enqueue_construction":
            case "participate_shared_project":
            case "buyout_construction":
                msg = AppendUnique(msg, FormatLiveQueueActionEcho(cmd, view));
                break;
            case "heal_units":
                msg = AppendUnique(msg, FormatHealFailureEcho(p, view));
                break;
            case "upgrade_units":
                msg = AppendUnique(msg, FormatUpgradeFailureEcho(p, view));
                break;
            case "disband_army":
            case "disband_units":
            case "split_army":
            case "transfer_units":
                msg = AppendUnique(msg, FormatArmyTransferFailureEcho(act, p, view));
                break;
            case "change_army_awake_state":
                msg = AppendUnique(msg, FormatArmyAwakeStateFailureEcho(p, view));
                break;
            case "attack_target":
                msg = AppendUnique(msg, FormatAttackFailureEcho(p, view));
                break;
            case "settlement_procession":
            case "settlement_inquisition":
            case "settlement_banish":
            case "settlement_sacrifice":
            case "merge_city":
            case "buy_neighbour_territory":
            case "liberate_settlement":
            case "change_capital":
            case "set_assignment_policy":
            case "unclaim_wonder":
                msg = AppendUnique(msg, FormatCityAdminFailureEcho(act, p, view));
                break;
            case "claim_wonder":
                msg = AppendUnique(msg, FormatClaimWonderFailureEcho(p, view));
                break;
            case "activate_civic":
            case "cancel_civic":
                msg = AppendUnique(msg, FormatCivicFailureEcho(act, p, view));
                break;
            case "enqueue_technology":
            case "move_technology":
            case "remove_technology":
                msg = AppendUnique(msg, FormatResearchFailureEcho(act, p, view));
                break;
            case "patronize_minor":
            case "set_patronage_levels":
            case "minor_treaty":
            case "rent_mercenary_army":
            case "give_camp_to_minor":
                msg = AppendUnique(msg, FormatMinorFailureEcho(act, p, view));
                msg = AppendUnique(msg, FormatMinorActionFailureFlagsEcho(cmd, view, rawMsg, bridgeResult));
                break;
            case "diplomatic_action":
            case "configure_gift":
                msg = AppendUnique(msg, FormatDiplomaticActionFailureEcho(cmd, view));
                msg = AppendUnique(msg, FormatHighBitDiplomaticActionFlagsEcho(cmd, view, rawMsg, bridgeResult));
                break;
            case "grievance_action":
            case "grievance_action_batch":
                msg = AppendUnique(msg, FormatGrievanceFailureEcho(act, p, view));
                break;
            case "consulate_agreement":
                msg = AppendUnique(msg, FormatConsulateAgreementFailureEcho(p, view));
                break;
            case "leverage_action":
                msg = AppendUnique(msg, FormatLeverageFailureEcho(p, view));
                break;
            case "demilitarize_territory":
                msg = AppendUnique(msg, FormatDemilitarizeFailureEcho(p, view));
                break;
            case "start_civic_vote":
            case "vote_congress":
                msg = AppendUnique(msg, FormatCongressFailureEcho(act, p, view));
                break;
            case "configure_surrender_terms":
                msg = AppendUnique(msg, FormatSurrenderTermsFailureEcho(p, view));
                msg = AppendUnique(msg, FormatHighBitDiplomaticActionFlagsEcho(cmd, view, rawMsg, bridgeResult));
                break;
            case "choose_narrative_event":
                msg = AppendUnique(msg, FormatNarrativeEventFailureEcho(p, view));
                break;
            case "resolve_osmosis_event":
                msg = AppendUnique(msg, FormatOsmosisEventFailureEcho(p, view));
                break;
            case "invest_resource_deposit":
            case "buyout_available_construction":
                msg = AppendUnique(msg, FormatDepositFailureEcho(act, p, view, ctx));
                break;
            case "trade_resource":
            case "clear_bought_trade":
                msg = AppendUnique(msg, FormatTradeFailureEcho(act, p, view));
                break;
            case "change_unit_spawn_position":
                msg = AppendUnique(msg, FormatSpawnPositionFailureEcho(p, view));
                break;
            case "adopt_culture":
            case "confirm_culture_change":
            case "cancel_culture_change":
            case "evolve_culture":
            case "transcend_culture":
                msg = AppendUnique(msg, FormatCultureTransitionFailureEcho(act, p, view));
                break;
            case "air_strike":
            case "nuclear_strike":
            case "missile_strike":
            case "fly_squadron":
            case "merge_squadron":
            case "split_squadron":
            case "toggle_squadron_patrol":
            case "disband_air_units":
                msg = AppendUnique(msg, FormatSquadronStrikeFailureEcho(act, p, view));
                break;
            case "artillery_strike":
                msg = AppendUnique(msg, FormatArtilleryStrikeFailureEcho(p, view));
                break;
            case "battle_tactical":
                msg = AppendUnique(msg, FormatBattleTacticalFailureEcho(p, view));
                break;
            case "ransack_tile":
                msg = AppendUnique(msg, FormatRansackFailureEcho(p, view));
                break;
            case "manipulate_city":
            case "disrupt_district":
            case "exploit_district":
            case "steal_trade":
            case "watch_city":
            case "disorganize_army":
            case "track_army":
            case "create_army_decoy":
                msg = AppendUnique(msg, FormatAgentOperationFailureEcho(act, p, view));
                break;
            case "reinforce_battle":
            case "join_battle":
            case "goto_and_join_battle":
                msg = AppendUnique(msg, FormatBattleJoinFailureEcho(act, p, view));
                break;
            case "set_battle_ai_control":
            case "set_battle_auto_deploy":
            case "confirm_battle":
            case "instant_resolve_battle":
            case "acknowledge_battle_result":
            case "retreat_battle":
            case "battle_surrender":
            case "manage_siege":
                msg = AppendUnique(msg, FormatBattleFailureFallbackEcho(act, p, view));
                break;
        }
        return msg;
    }

    private static string AppendUnique(string message, string addition)
    {
        if (string.IsNullOrEmpty(addition)) return message;
        if (message.Length > 0 && message.Contains(addition, StringComparison.Ordinal)) return message;
        return message.Length == 0 ? addition.TrimStart() : message + addition;
    }

    internal static string? MapEngineActionType(string bridgeAction, Dictionary<string, string> p)
    {
        string act = (bridgeAction ?? string.Empty).ToLowerInvariant();
        if (act is "buyout_construction" or "buyout_available_construction")
            return p.GetValueOrDefault("currency") switch
            {
                "Population"=>"BuyoutWithPopulation",
                "Influence"=>"BuyoutWithInfluence",
                "Money"=>"BuyoutWithMoney",
                _=>null
            };
        return BridgeActionToEngineAction.TryGetValue(act, out string? engineAction) ? engineAction : null;
    }

    internal static string FormatBlockedEmpireActionEcho(string bridgeAction, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        // Both Population validators check DepartmentOfDevelopment.IsActionAvailable.
        // Money and Influence follow separate position, cost and currency checks.
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
            (bridgeAction.ToLowerInvariant() is "buyout_available_construction" or "buyout_construction") &&
            p.GetValueOrDefault("currency")!="Population")return "";
        string? engineAction = MapEngineActionType(bridgeAction, p);
        if (string.IsNullOrEmpty(engineAction)) return string.Empty;
        var blocked = view.Meta?.BlockedEmpireActions?.FirstOrDefault(b =>
            string.Equals(b.ActionTypeName, engineAction, StringComparison.OrdinalIgnoreCase));
        if (blocked == null || string.IsNullOrWhiteSpace(blocked.FailureFlags)) return string.Empty;
        return $" [EngineDiagnostics: Action={engineAction}, FailureFlags={blocked.FailureFlags}]";
    }

    private static string SelectedCareEcho(Dictionary<string,string> p, EmpireCompleteHumanView view, bool upgrade)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("entityGuid"),out var id) ||
            FieldOperationRules.Army(view,id) is not {} army || !Selected(army,p,out var units)) return "";
        var rows = new List<string>();
        foreach (var u in units)
        {
            if (u.UnitGuid is not ulong unit || !ViewerUnitFacts.TryLocate(view,unit,out var owner,out _) || owner!=army)
                return "";
            string target = !upgrade ? "" : !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)
                ? " → " + u.UpgradeDefinitionName : " → Unknown";
            rows.Add($"{unit}{target} {EnginePanelInspector.UnitCareStatus(u,upgrade)}, "+
                $"{EnginePanelInspector.UnitCarePrice(u,upgrade)} Money");
        }
        return " [Selected units · "+string.Join(" / ",rows)+"]";
    }

    internal static string FormatHealFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)) return SelectedCareEcho(p,view,false);
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        bool brokenHealFriendly = EnginePanelInspector.IsBridgeBrokenHealDiag(army) &&
                                  EnginePanelInspector.IsArmyInOwnOrAlliedHealTerritory(army, view);
        string flags = NormalizeFlagsEcho(army.HealFailureFlags);
        string humanizedFlags = brokenHealFriendly
            ? "verify Money >= HealCost, unit Strategic Resource access, non-besieged friendly/allied tile, and unlocked state"
            : EnginePanelInspector.FormatHumanizedHealFailureReason(army, view, flags);
        var parts = new List<string>(5);
        if (!brokenHealFriendly) parts.Add($"CanHealNow={army.CanHealNow}");
        if (!string.IsNullOrEmpty(humanizedFlags)) parts.Add(brokenHealFriendly ? $"HealChecks={humanizedFlags}" : $"FailureFlags={humanizedFlags}");
        if (!brokenHealFriendly || army.HealCost > 0f) parts.Add($"HealCost={army.HealCost:F0}");
        parts.Add($"Treasury={view.Economy.MoneyStock:F1}");
        if (army.Units.Count > 0)
        {
            string damaged = string.Join(",", army.Units.Where(u => u.HealthRatio < 0.995f).Select(u => $"{u.UnitGuid}:{u.HealthRatio * 100f:F0}%").Take(6));
            if (damaged.Length > 0) parts.Add($"DamagedUnits=[{damaged}]");
        }
        return " [InstantHeal: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatUpgradeFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)) return SelectedCareEcho(p,view,true);
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        bool brokenNoUnits = EnginePanelInspector.IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(army);
        string flags = brokenNoUnits ? string.Empty : NormalizeFlagsEcho(army.UpgradeFailureFlags);
        var parts = new List<string>(8);
        if (!brokenNoUnits)
        {
            parts.Add($"CanUpgradeAnyNow={army.CanUpgradeAnyNow}");
            parts.Add($"Ready={army.UpgradeReadyUnitCount}/{army.UpgradeCandidateUnitCount}");
        }
        parts.Add($"HasUpgradeRightHere={army.HasUpgradeRightHere}");
        if (!brokenNoUnits && army.UpgradeTotalCost >= 0f) parts.Add($"TotalCost={army.UpgradeTotalCost:F0}");
        parts.Add($"Treasury={view.Economy.MoneyStock:F1}");
        if (!brokenNoUnits && !string.IsNullOrEmpty(flags)) parts.Add($"FailureFlags={flags}");
        var missingStrategics = (view.Economy?.Resources ?? new List<EmpireResourceStateDto>())
            .Where(r => r != null && r.IsStrategic && ResourceLedger.Visible(view,r) && ResourceLedger.Access(r)==0)
            .Select(r => $"{OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName) ?? r.Name}({r.Name})")
            .Distinct()
            .ToList();
        string stratNote = missingStrategics.Count > 0
            ? $"; MissingStrategicAccess=[{string.Join(", ", missingStrategics)}] (check current access and the target-specific minimum with view_panel(tab=\"military\", targetId=\"{army.ArmyGuid}\") before extracting or importing)"
            : string.Empty;
        return $" [ArmyUpgrade: {string.Join(", ", parts)}; PerUnit=[{FormatUnitUpgradeBlocks(army)}]{stratNote}]";
    }

    internal static string FormatArmyTransferFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        string unitMp = army.Units.Count > 0
            ? string.Join(",", army.Units.Take(8).Select(u => $"{u.UnitGuid}:{EnginePanelInspector.FormatUnitMovement(army, u)}MP"))
            : "none";
        var parts = new List<string>(9)
        {
            $"Army={army.ArmyGuid}",
            $"LivePos=({army.Column},{army.Row})",
            $"Units={army.Units.Count} [{unitMp}]",
            $"Locked={army.IsLocked}",
            $"Mercenary={army.IsMercenary}"
        };
        if (army.GoToDestinationTileIndex >= 0)
        {
            if (EnginePanelInspector.ListedRouteNote(view,army) is {Length:>0} note)
                parts.Add($"ListedDestination=({army.GoToDestinationTileIndex % worldW},{army.GoToDestinationTileIndex / worldW}){note}");
            else if (army.OwnCondition?.HasGoToAction == true || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                parts.Add($"ActiveMultiTurnGoTo=({army.GoToDestinationTileIndex % worldW},{army.GoToDestinationTileIndex / worldW}) [cancel via army_upkeep(op=\"cancel_move\") if still moving]");
        }
        if (act.Equals("split_army", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(p.GetValueOrDefault("tileIndex"), out int destTile) && destTile >= 0)
        {
            int dx = destTile % worldW;
            int dy = destTile / worldW;
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, dx, dy, worldW, view.Meta.WorldWrap);
            parts.Add($"RequestedDest=({dx},{dy}) DistFromLivePos={dist}");
        }
        if (act.Equals("transfer_units", StringComparison.OrdinalIgnoreCase) &&
            ulong.TryParse(p.GetValueOrDefault("targetArmyGuid"), out ulong targetGuid))
        {
            var target = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == targetGuid);
            if (target != null)
                parts.Add($"Target=(Pos {target.Column},{target.Row}, Units={target.Units.Count}, Locked={target.IsLocked}, Mercenary={target.IsMercenary})");
        }
        return $" [ArmyState: {string.Join(", ", parts)}]";
    }

    internal static string FormatArmyAwakeStateFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        string awake = !string.IsNullOrWhiteSpace(army.OwnCondition?.AwakeState) ? army.OwnCondition!.AwakeState : "unknown";
        float? remRatio = EnginePanelInspector.RemainingMovement(army);
        string mpText = remRatio.HasValue
            ? $"{remRatio.Value * army.MovementSpeed:0.#}/{army.MovementSpeed:0.#}"
            : "unknown";
        string totalUnitsText = army.Units != null ? army.Units.Count.ToString(CultureInfo.InvariantCulture) : "unknown";
        string damagedCountText = army.Units != null
            ? army.Units.Count(u => u != null && u.HealthRatio < 0.995f).ToString(CultureInfo.InvariantCulture)
            : "unknown";
        string locked = army.IsLocked?.ToString() ?? "unknown";
        if (army.OwnCondition?.IsLockedByBattle == true) locked += "(Battle)";
        return $" [ArmyAwake: Army={army.ArmyGuid}, AwakeState={awake}, MovementPoints={mpText}, DamagedUnits={damagedCountText}/{totalUnitsText}, Locked={locked}]";
    }

    internal static string FormatAttackFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("attackerArmyGuid"), out ulong attackerGuid)) return string.Empty;
        var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == attackerGuid);
        if (army == null) return string.Empty;
        // Do not turn a missing/partial own-unit movement reading into a reported zero.
        // The native panel helper preserves the distinction between 0 MP and an unavailable
        // movement sample, which is important when a battle snapshot is still settling.
        string movement = EnginePanelInspector.FormatArmyMpDisplay(
            EnginePanelInspector.RemainingMovement(army), army.MovementSpeed);
        var parts = new List<string>(7)
        {
            $"AttackerPos=({army.Column},{army.Row})",
            $"MP={movement}",
            $"Locked={army.IsLocked}"
        };
        if (!string.IsNullOrWhiteSpace(army.State) && !army.State.Equals("Idle", StringComparison.OrdinalIgnoreCase))
            parts.Add($"State={army.State}");
        if (EnginePanelInspector.IsArmyBusyWithActiveOvertimeAction(army, view))
        {
            string otTag = !string.IsNullOrWhiteSpace(army.ActiveOvertimeAction) ? army.ActiveOvertimeAction : army.State;
            string timer=ArmyActionTime.Display(view,army) is string time ? $" ({time})" : "";
            parts.Add($"BusyOvertimeAction={otTag}{timer}");
        }
        if (ulong.TryParse(p.GetValueOrDefault("targetGuid"), out ulong targetGuid))
        {
            var target = view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == targetGuid);
            if (target != null && target.OwnerEmpireIndex >= 0)
            {
                var relation = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == target.OwnerEmpireIndex);
                parts.Add($"TargetOwner=E{target.OwnerEmpireIndex}");
                parts.Add($"Relation={(relation == null ? "unknown" : relation.DiplomaticState)}");
                if (relation != null && relation.IsAtWar==true) parts.Add("AtWar=True");
            }
            else
            {
                // `targetGuid` is an army or district identity here. Never reinterpret it
                // as a settlement GUID because numeric identity collisions can fabricate a
                // target city and its owner in a failure diagnostic. Resolve the territory
                // only from the explicitly observed target tile.
                TerritoryCompleteState? fTerr = null;
                if (int.TryParse(p.GetValueOrDefault("targetTileIndex"), out int tTile) && tTile >= 0)
                {
                    var tHex = view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == tTile);
                    if (tHex != null)
                        fTerr = view.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == tHex.TerritoryIndex && t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != view.Meta.EmpireIndex);
                }
                if (fTerr != null)
                {
                    var relation = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == fTerr.OwnerEmpireIndex);
                    parts.Add($"TargetCity={MapIdentity.Name(fTerr.SettlementName)}");
                    parts.Add($"TargetOwner=E{fTerr.OwnerEmpireIndex}");
                    parts.Add($"Relation={(relation == null ? "unknown" : relation.DiplomaticState)}");
                    if (relation != null && relation.IsAtWar==true) parts.Add("AtWar=True");
                }
            }
        }
        return $" [Attack: {string.Join(", ", parts)}] (attack requires: adjacent enemy city/district [pass MainBorough/district GUID from battle_preview, settlement GUID, or adjacent city district (x,y)] OR a visible hostile army at a reachable hex, remaining MP and a legal target. Use battle_preview on an adjacent pair to check current diplomatic and domain restrictions).";
    }

    internal static string FormatCityAdminFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!CityAdminActionToSummaryOp.TryGetValue(act, out string? opName)) return string.Empty;
        string guidText = p.GetValueOrDefault("settlementGuid")
                          ?? p.GetValueOrDefault("campGuid")
                          ?? p.GetValueOrDefault("cityToMergeGuid")
                          ?? string.Empty;
        var settlement = FindOwnSettlement(view, guidText);
        if (settlement == null && act.Equals("buy_neighbour_territory", StringComparison.OrdinalIgnoreCase))
            settlement = FindOwnSettlement(view, p.GetValueOrDefault("settlementGuid") ?? string.Empty);
        var summary = FindActionSummary(settlement, opName);

        var parts = new List<string>(6) { $"op={opName}" };
        if (summary != null)
        {
            string echo = FormatActionSummaryEcho(summary);
            if (!string.IsNullOrEmpty(echo)) parts.Add(echo);
        }
        switch (opName)
        {
            case "merge_city":
                if (settlement != null && settlement.AbsorbableCities != null && settlement.AbsorbableCities.Count > 0)
                {
                    string list = string.Join(", ", settlement.AbsorbableCities.Select(c =>
                        $"{MapIdentity.Name(c.TargetCityName, "City")}({c.TargetCityGuid}, CanMerge={c.CanMergeNow}, Flags={c.FailureFlags}, Cost={ExpansionQuote.Price(c.CostExact,c.Cost)})"));
                    parts.Add($"MergeCandidates=[{list}]");
                }
                break;
            case "buy_territory":
                if (settlement != null && settlement.PurchasableTerritories != null && settlement.PurchasableTerritories.Count > 0)
                {
                    string list = string.Join(", ", settlement.PurchasableTerritories.Take(6).Select(t =>
                        $"Terr#{t.TerritoryIndex}(CanBuy={t.CanBuyNow}, Flags={t.FailureFlags}, Cost={ExpansionQuote.Price(t.CostExact,t.Cost)})"));
                    parts.Add($"Purchasable=[{list}]");
                }
                break;
            case "policy":
                if (settlement != null)
                {
                    if (!string.IsNullOrWhiteSpace(settlement.PopulationAssignmentPolicyName))
                        parts.Add($"CurrentPolicy={settlement.PopulationAssignmentPolicyName}");
                    if (settlement.WorkplacePriorityOrder != null && settlement.WorkplacePriorityOrder.Count > 0)
                        parts.Add($"Priority=[{string.Join(">", settlement.WorkplacePriorityOrder)}]");
                }
                break;
            case "liberate":
                if (settlement != null)
                {
                    int original=DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,settlement.OriginalEmpireIndex);
                    string label=original>=0?$"E{original}":"unknown";
                    parts.Add($"OriginalOwner={label}, AttachedTerrs={settlement.AttachedTerritoryIndices.Count}");
                }
                break;
            case "change_capital":
                if (settlement != null) parts.Add($"IsCapital={settlement.IsCapital}, Sieged={settlement.ActiveSiege != null}");
                break;
            case "unclaim_wonder":
            {
                string wonderName = p.GetValueOrDefault("wonderName") ?? string.Empty;
                var wonder = ExactWonder(view,wonderName);
                if (wonder != null && wonder.ClaimerEmpireIndex==view.Meta.EmpireIndex && wonder.IsClaimedByViewer)
                    parts.Add($"Wonder Status={wonder.Status}, Claimer=E{wonder.ClaimerEmpireIndex}, CanUnclaimNow={wonder.CanUnclaimNow}, Flags={wonder.UnclaimFailureFlags}");
                break;
            }
        }
        return $" [CityAdmin: {string.Join(", ", parts)}]";
    }

    internal static string FormatClaimWonderFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        string wonderName = p.GetValueOrDefault("wonderName") ?? string.Empty;
        var wonder = ExactWonder(view,wonderName);
        var parts = new List<string>(6);
        string globalFlags = view.WondersAndProjects.ClaimAnyWonderFailures ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(globalFlags) && !globalFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"ClaimAnyFailures={globalFlags}");
        if (wonder != null)
        {
            parts.Add($"Status={wonder.Status}");
            parts.Add(wonder.ClaimCheckKnown==false ? "CanClaimNow=unknown" : $"CanClaimNow={wonder.CanClaimNow}");
            if (!string.IsNullOrWhiteSpace(wonder.ClaimFailureFlags)) parts.Add($"FailureFlags={wonder.ClaimFailureFlags}");
            if (wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount>=0)
                parts.Add($"ValidSites={wonder.ValidPlacementSiteCount}" +
                    (wonder.ValidPlacementCityCount>=0 ? $" (cities={wonder.ValidPlacementCityCount})" : ""));
        }
        string threshold=view.WondersAndProjects.ClaimInfluenceExact?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";
        string balance=view.Economy.InfluenceStockExact?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";
        parts.Add($"Threshold={threshold}");
        parts.Add($"InfluenceStock={balance}");
        return " [WonderClaim: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatCivicFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        string civicName = p.GetValueOrDefault("civicName") ?? string.Empty;
        var civics = view.CultureAndCivics.Civics;
        var civic = civics.FirstOrDefault(c => c.DefinitionName.Equals(civicName, StringComparison.OrdinalIgnoreCase));
        if (civic == null) return $" [Civic: `{civicName}` not found in the live civics list]";
        if (LiveSocietyReadout.Current(view))
        {
            bool repeal=act.Equals("cancel_civic",StringComparison.OrdinalIgnoreCase);
            var cc=view.CultureAndCivics;
            string stage=repeal?$"Reversible={civic.IsReversible?.ToString() ?? "unknown"}":
                $"CanEnactNow={civic.CanEnactNow}, ActivateFlags={civic.ActivateFailureFlags}";
            return $" [Civic {civic.DefinitionName}, Status={civic.Status}, {stage}, " +
                $"cost={LiveSocietyReadout.Price(cc,repeal)} Influence, CanAfford={LiveSocietyReadout.Afford(repeal?cc.CanAffordCancelCivic:cc.CanAffordEnactCivic)}]";
        }
        var parts = new List<string>(5)
        {
            $"Status={civic.Status}",
            $"CanEnactNow={civic.CanEnactNow}"
        };
        string flags = NormalizeFlagsEcho(civic.ActivateFailureFlags);
        if (!string.IsNullOrEmpty(flags)) parts.Add($"FailureFlags={flags}");
        if (act.Equals("cancel_civic", StringComparison.OrdinalIgnoreCase))
        {
            var children = ActionAvailabilityEvaluator.GetEnactedDependentChildCivics(civic, civics);
            if (children.Count > 0)
                parts.Add($"EnactedDependentChildCivics=[{string.Join(", ", children.Select(c => c.DefinitionName))}]");
        }
        return " [Civic: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatResearchFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        string techName = p.GetValueOrDefault("technologyName")
                          ?? p.GetValueOrDefault("techName")
                          ?? p.GetValueOrDefault("technology")
                          ?? string.Empty;
        if (string.IsNullOrEmpty(techName)) return string.Empty;
        string diag = EditableQueueToolHandler.FormatTechPrerequisiteDiagnostics(view, techName);
        return string.IsNullOrEmpty(diag) ? string.Empty : $" [Research: {diag}]";
    }

    internal static ArmyCompleteState? FindOwnArmyByParams(EmpireCompleteHumanView view, Dictionary<string, string> p)
    {
        string[] keys = { "armyGuid", "entityGuid", "sourceArmyGuid", "attackerArmyGuid" };
        foreach (string key in keys)
        {
            if (!ulong.TryParse(p.GetValueOrDefault(key), out ulong guid) || guid == 0UL) continue;
            var army = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == guid);
            if (army != null) return army;
        }
        return null;
    }
}
