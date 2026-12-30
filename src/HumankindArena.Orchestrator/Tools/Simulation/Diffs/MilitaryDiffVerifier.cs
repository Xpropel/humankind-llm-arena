using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (bool VerifiedOk, string Feedback)? TryVerifyMilitaryDiff(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p,
        string act,
        int worldW)
    {
        switch (act)
        {
            case "move_army":
            {
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid);
                int? destTile = int.TryParse(p.GetValueOrDefault("tileIndex"), out int dt) && dt >= 0 ? (int?)dt : null;
                int dx = destTile.HasValue ? destTile.Value % worldW : -1;
                int dy = destTile.HasValue ? destTile.Value / worldW : -1;

                var bArmy = aGuid > 0
                    ? before.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == aGuid && a.OwnerEmpireIndex == empireIndex)
                    : null;
                var aArmy = aGuid > 0
                    ? after.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == aGuid && a.OwnerEmpireIndex == empireIndex)
                    : null;
                if (aArmy == null)
                    return TryVerifyDisappearedMoveArmyEvidence(empireIndex, aGuid, dx, dy, bArmy, bridgeRes, before, after);

                int? prevTile = bArmy != null && bArmy.TileIndex >= 0 ? (int?)bArmy.TileIndex : null;
                bool actuallyMoved = prevTile.HasValue && aArmy.TileIndex >= 0 && aArmy.TileIndex != prevTile.Value;
                int? prevGoTo = bArmy != null && bArmy.GoToDestinationTileIndex >= 0 ? bArmy.GoToDestinationTileIndex : null;
                bool queuedGoTo = !actuallyMoved && aArmy.GoToDestinationTileIndex >= 0 &&
                                  ((destTile.HasValue && aArmy.GoToDestinationTileIndex == destTile.Value) ||
                                   !prevGoTo.HasValue || aArmy.GoToDestinationTileIndex != prevGoTo.Value);
                if (actuallyMoved || queuedGoTo)
                {
                    float? afterMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(aArmy);
                    string goToCoord = aArmy.GoToDestinationTileIndex >= 0
                        ? $"({aArmy.GoToDestinationTileIndex % worldW},{aArmy.GoToDestinationTileIndex / worldW})"
                        : "None";
                    string seaTag = aArmy.IsOnWater && aArmy.CanLostAtSea
                        ? EnginePanelInspector.FormatArmySeaRiskTag(aArmy, after)
                        : string.Empty;
                    if (queuedGoTo)
                    {
                        bool liveGoal=aArmy.OwnCondition?.HasGoToAction==true;
                        bool changed=prevGoTo.HasValue && prevGoTo.Value!=aArmy.GoToDestinationTileIndex;
                        string goToAction;
                        if(!liveGoal)
                            goToAction=$"lists destination `{goToCoord}`. "+
                                (aArmy.OwnCondition?.HasGoToAction==false?"GoTo off":"GoTo status unknown");
                        else if(changed && bArmy?.OwnCondition?.HasGoToAction==true)
                            goToAction=$"redirected `MultiTurnGoTo` from `({prevGoTo!.Value % worldW},{prevGoTo.Value / worldW})` -> `{goToCoord}`";
                        else {
                            goToAction=$"queued `MultiTurnGoTo={goToCoord}`";
                            if(changed)goToAction+=bArmy?.OwnCondition?.HasGoToAction==false?". Prior GoTo off":". Prior GoTo status unknown";
                        }
                        string zeroStepReason = liveGoal ? FormatPartialMpQueuedGoToReason(after, aArmy, aArmy.GoToDestinationTileIndex!.Value, afterMp) : "";
                        return (true, $"Army `{aGuid}` {goToAction}. No displacement observed for this order. Current MP={EnginePanelInspector.FormatArmyMpDisplay(afterMp, aArmy.MovementSpeed)}; Army remains at `({aArmy.Column},{aArmy.Row})` in Terr#{aArmy.TerritoryIndex}{seaTag}. Arrival is unconfirmed. Check the army next turn.{zeroStepReason}"+
                            QueuedExploreTransition(cmd,bridgeRes,before,after,aGuid)+
                            DeepWaterReceipt(cmd,bridgeRes,before,after));
                    }
                    // Stationary receipts do not render map pins or reveal counts.
                    int newlyRevealed = Math.Max(0, after.Map.ExploredTileCount - before.Map.ExploredTileCount);
                    int actionablePins = LiveMapDatabase.GetActionableVisibleCuriosities(after).Count;
                    string embarkTag = (bArmy != null && bArmy.IsOnWater != aArmy.IsOnWater && afterMp <= 0.0001f)
                        ? (aArmy.IsOnWater
                            ? ", Embarked Land->Water (non-Harbor embark consumes remaining turn MP)"
                            : ", Disembarked Water->Land (non-Harbor disembark consumes remaining turn MP)")
                        : string.Empty;
                    var lootParts = new List<string>();
                    decimal? dMoney = (BalanceReading.Money(after.Economy)-BalanceReading.Money(before.Economy));
                    if (dMoney is <0 or >0)
                        lootParts.Add($"Money=`{dMoney:+0.###;-0.###}` (`{before.Economy.MoneyStock:F1}->{after.Economy.MoneyStock:F1}`)");
                    decimal? dInf = (BalanceReading.Influence(after.Economy)-BalanceReading.Influence(before.Economy));
                    if (dInf is <0 or >0)
                        lootParts.Add($"Influence=`{dInf:+0.###;-0.###}` (`{before.Economy.InfluenceStock:F1}->{after.Economy.InfluenceStock:F1}`)");
                    float? dSci = ObservedScienceStockDelta(before, after);
                    if (dSci.HasValue && dSci.Value!=0f)
                        lootParts.Add($"ScienceStock=`{dSci:+0.###;-0.###}`");
                    var investment=MovementInvestment(before,after,out var priorOrder);
                    var newlyComp=MovementCompletions(before,after,priorOrder)
                        .Select(t => OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName))
                        .ToList();
                    var bTech0 = before.Technology?.Queue?.FirstOrDefault();
                    var aTech0 = after.Technology?.Queue?.FirstOrDefault();
                    if (newlyComp.Count > 0)
                    {
                        lootParts.Add($"TechsCompleted=[{string.Join(", ", newlyComp)}]");
                        if(investment!=null && priorOrder?.Count==newlyComp.Count)lootParts.Add(investment);
                        if (aTech0 != null)
                            lootParts.Add($"NowResearching=`{OfficialEnglishLocalization.FormatDefinitionLabel(aTech0.LocalizedName, aTech0.DefinitionName)} {ResearchQueueTiming.Progress(after, aTech0)}`");
                    }
                    else if ((!dSci.HasValue || dSci.Value==0f) && bTech0 != null && aTech0 != null &&
                             string.Equals(bTech0.DefinitionName, aTech0.DefinitionName, StringComparison.OrdinalIgnoreCase) &&
                             ResearchQueueTiming.Invested(aTech0) > ResearchQueueTiming.Invested(bTech0))
                    {
                        lootParts.Add($"ResearchProgress=`{OfficialEnglishLocalization.FormatDefinitionLabel(aTech0.LocalizedName, aTech0.DefinitionName)} {ResearchQueueTiming.Value(ResearchQueueTiming.Invested(bTech0))}->{ResearchQueueTiming.Progress(after, aTech0)}`");
                    }
                    var earlierFame=TreasuryReading.Amount(before.Meta.OwnFame,before.Meta.OwnFameExact);
                    var latestFame=TreasuryReading.Amount(after.Meta.OwnFame,after.Meta.OwnFameExact);
                    if (latestFame-earlierFame is decimal dFame && dFame!=0)
                        lootParts.Add($"Fame=`{dFame:+0.############################;-0.############################;0}` (`{earlierFame:G29}->{latestFame:G29}`)");
                    if (before.Military?.OwnArmies != null && after.Military?.OwnArmies != null)
                    {
                        int bUnits = 0;
                        int aUnits = 0;
                        bool bComplete = true;
                        bool aComplete = true;
                        foreach (var ba in before.Military.OwnArmies)
                        {
                            if (ba == null || ba.Units == null) { bComplete = false; break; }
                            bUnits += ba.Units.Count;
                        }
                        foreach (var aa in after.Military.OwnArmies)
                        {
                            if (aa == null || aa.Units == null) { aComplete = false; break; }
                            aUnits += aa.Units.Count;
                        }
                        if (bComplete && aComplete && aUnits != bUnits)
                            lootParts.Add($"EmpireUnits=`{bUnits}->{aUnits}`");
                    }
                    if (before.Settlements != null && after.Settlements != null)
                    {
                        var bCities = before.Settlements.Where(s => s != null && s.SettlementGuid > 0UL)
                            .GroupBy(s => s.SettlementGuid).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
                        var cityPopDeltas = new List<string>();
                        foreach (var aCity in after.Settlements.Where(s => s != null && s.SettlementGuid > 0UL))
                        {
                            if (after.Settlements.Count(x => x != null && x.SettlementGuid == aCity.SettlementGuid) != 1 ||
                                !bCities.TryGetValue(aCity.SettlementGuid, out var bCity)) continue;
                            decimal? bp = CityReadings.Population(bCity);
                            decimal? ap = CityReadings.Population(aCity);
                            var segs = new List<string>(2);
                            if (bp.HasValue && ap.HasValue && bp.Value != ap.Value)
                                segs.Add($"Pop `{CityReadings.Text(bp)}->{CityReadings.Text(ap)}`");
                            if (bCity.MilitiaCount != aCity.MilitiaCount)
                                segs.Add($"Militia `{bCity.MilitiaCount}->{aCity.MilitiaCount}`");
                            if (segs.Count > 0)
                                cityPopDeltas.Add($"{MapIdentity.Name(aCity.Name)}({string.Join(", ", segs)})");
                        }
                        if (cityPopDeltas.Count > 0)
                            lootParts.Add($"ConcurrentCityDelta=[{string.Join("; ", cityPopDeltas)}] (move_army does not report cause; check Food/growth, siege/militia, or draft notifications)");
                    }
                    if(UnitSiteReading(cmd,bridgeRes,before,after) is string collection)lootParts.Add(collection);
                    string lootTag = lootParts.Count > 0 ? $" | Observed changes during movement [{string.Join(", ", lootParts)}]" : string.Empty;
                    var (routeField,recheck)=MovedRouteReadback(cmd,bridgeRes,before,after,bArmy,aArmy,destTile,goToCoord);
                    string pauseNote="";
                    if (destTile.HasValue && aArmy.TileIndex != destTile.Value)
                        pauseNote=aArmy.GoToDestinationTileIndex == destTile.Value
                            ? $" Destination ({dx},{dy}) remains active. Arrival is unconfirmed. {recheck}"
                            : $" The current position differs from the selected destination ({dx},{dy}). Read `map_hex(armyId=\"{aGuid}\")` to check your current position";
                    string actualCost="";
                    if (bArmy!=null && bArmy.Units.Count>0 && aArmy.Units.Count>0 && bArmy.MovementSpeed>0 &&
                        bArmy.MovementSpeed==aArmy.MovementSpeed && bArmy.Units.All(u=>u.HasMovementReading()) &&
                        aArmy.Units.All(u=>u.HasMovementReading()) && bArmy.Units.Select(u=>u.UnitGuid).Order().SequenceEqual(
                            aArmy.Units.Select(u=>u.UnitGuid).Order()))
                    {
                        float? prior=EnginePanelInspector.RemainingMovement(bArmy);
                        if (prior>afterMp)
                            actualCost=$" [Observed MP {prior*aArmy.MovementSpeed:0.###} -> {afterMp*aArmy.MovementSpeed:0.###}. "+
                                "Base terrain costs alone may differ from the actual path. Check map_route before movement.]";
                    }
                    return (true, $"Army `{aGuid}` now at `({aArmy.Column},{aArmy.Row})` in Terr#{aArmy.TerritoryIndex} (MP={EnginePanelInspector.FormatArmyMpDisplay(afterMp, aArmy.MovementSpeed)}{actualCost}{seaTag}{embarkTag}, {routeField}, NewlyRevealedHexes=`+{newlyRevealed}`, LiveCuriosityPins=`{actionablePins}`){lootTag}{pauseNote}."+MarchExploreTransition(cmd,bridgeRes,before,after)+
                            DeepWaterReceipt(cmd,bridgeRes,before,after));
                }
                float? stuckMp = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(aArmy);
                string stuckMpDisplay = EnginePanelInspector.FormatArmyMpDisplay(stuckMp, aArmy.MovementSpeed);
                string stuckGoTo = aArmy.GoToDestinationTileIndex >= 0
                    ? $"({aArmy.GoToDestinationTileIndex % worldW},{aArmy.GoToDestinationTileIndex / worldW})"
                    : "None";
                var adjForeign = (after.Military?.VisibleForeignArmies ?? new List<ArmyCompleteState>())
                    .Where(fa => fa != null && LiveMapDatabase.EstimateWrappedHexDistance(aArmy.Column, aArmy.Row, fa.Column, fa.Row, worldW, after.Meta.WorldWrap) == 1)
                    .Select(fa => $"Army `{fa.ArmyGuid}` ({OfficialEnglishLocalization.FormatEmpireActorLabel(after, fa.OwnerEmpireIndex)}) @ `({fa.Column},{fa.Row})`")
                    .ToList();
                string adjForeignTag = adjForeign.Count > 0
                    ? $" Adjacent visible foreign army(ies): [{string.Join("; ", adjForeign)}]."
                    : string.Empty;
                if (stuckMp <= 0.0001f)
                {
                    string zeroMpCause = adjForeign.Count > 0
                        ? $"Army has `0.0` MP left this turn and `MultiTurnGoTo={stuckGoTo}` did not persist — when queuing a `0.0` MP route whose first step crosses an adjacent foreign-army hex, HUMANKIND's `ArmyGoToAction` immediately aborts the path (even if `map_route` previews future-turn traversal).{adjForeignTag} Pick an unobstructed adjacent step waypoint or move after next turn's MP refresh."
                        : $"Army has `0.0` MP left this turn and `MultiTurnGoTo={stuckGoTo}` did not persist toward `({dx},{dy})` (engine `ArmyGoToAction` aborted the queued path due to an obstructed departure step, ZoC, closed border, or impassable hex; call `map_route` / `map_hex` or move after next turn's MP refresh).";
                    return (false, $"Army `{aGuid}` remained at `({aArmy.Column},{aArmy.Row})` (MP={stuckMpDisplay}). {zeroMpCause}");
                }
                return (false, $"Army `{aGuid}` remained at `({aArmy.Column},{aArmy.Row})` despite remaining MP={stuckMpDisplay} (`MultiTurnGoTo={stuckGoTo}`) — movement toward `({dx},{dy})` was obstructed by terrain/cliff/water, closed border, ZoC, or an occupying army (NOT 0 MP).{adjForeignTag} Call `map_route` or `map_hex`.");
            }


            case "split_army":
            {
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong aGuid);
                var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid);
                bool splitWorked = after.Military.OwnArmies.Count > before.Military.OwnArmies.Count ||
                                   (bArmy != null && aArmy != null && aArmy.Units.Count < bArmy.Units.Count);
                if (splitWorked)
                {
                    var newArmy = after.Military.OwnArmies.FirstOrDefault(a => before.Military.OwnArmies.All(ba => ba.ArmyGuid != a.ArmyGuid));
                    string newInfo = newArmy != null
                        ? $" New split army is `armyId={newArmy.ArmyGuid}` @ `({newArmy.Column},{newArmy.Row})` (Units=`{newArmy.Units.Count}`, Str=`{ViewerUnitFacts.Measure(newArmy.CombatStrengthExact,newArmy.CombatStrength)}`)."
                        : string.Empty;
                    return (true, $"Split succeeded from Army `{aGuid}`!{newInfo}");
                }
                return (false, $"Split from Army `{aGuid}` was rejected by Sandbox (insufficient MP to enter target adjacent hex, impassable cliff/water, or destination occupied).");
            }

            case "transfer_units":
            {
                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
                    return (false, "Live `transfer_units` requires a bound native `OrderTransferUnits` receipt; refusing legacy count-drop fallback.");
                ulong.TryParse(p.GetValueOrDefault("sourceArmyGuid"), out ulong srcGuid);
                ulong.TryParse(p.GetValueOrDefault("targetArmyGuid"), out ulong dstGuid);
                var bDst = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == dstGuid);
                var aDst = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == dstGuid);
                bool merged = after.Military.OwnArmies.Count < before.Military.OwnArmies.Count ||
                              (bDst != null && aDst != null && aDst.Units.Count > bDst.Units.Count);
                if (merged && aDst != null)
                {
                    return (true, $"Merged units into Army `{dstGuid}` @ `({aDst.Column},{aDst.Row})` (Units=`{aDst.Units.Count}/{after.Military.ArmyMaximumSize:F0}`, TotalStr=`{ViewerUnitFacts.Measure(aDst.CombatStrengthExact,aDst.CombatStrength)}`).");
                }
                return (false, $"Unit merge `{srcGuid} -> {dstGuid}` was rejected by Sandbox (armies must be adjacent/unlocked, with enough MP and stack capacity <= `{after.Military.ArmyMaximumSize:F0}`).");
            }

            case "ransack_tile":
            {
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong rGuid);
                bool stopRequested = p.TryGetValue("stop", out var stopRaw) &&
                                     stopRaw.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) &&
                    (after.Meta.SandboxFrame <= before.Meta.SandboxFrame || after.UnavailableSections.Count != 0))
                    return (false, $"Fresh simulation frame not yet observed for `ransack_tile` on Army `{rGuid}`.");

                var bRansack = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == rGuid);
                var aRansack = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == rGuid);
                var priorRk = before.Military.ActiveRansacks?.FirstOrDefault(rk =>
                    ActionAvailabilityEvaluator.IsAllocatedRansack(rk) && rk.ArmyGuid == rGuid);
                var liveRk = after.Military.ActiveRansacks?.FirstOrDefault(rk =>
                    ActionAvailabilityEvaluator.IsAllocatedRansack(rk) && rk.ArmyGuid == rGuid);

                if (stopRequested)
                {
                    if (aRansack == null)
                        return (false, $"Stop-ransack could not be verified: Army `{rGuid}` was not found in the fresh snapshot.");
                    static bool IsRansackingArmy(ArmyCompleteState? army) =>
                        army != null &&
                        (string.Equals(army.State, "Ransacking", StringComparison.OrdinalIgnoreCase) ||
                         (!string.Equals(army.State, "Idle", StringComparison.OrdinalIgnoreCase) &&
                          !string.Equals(army.State, "None", StringComparison.OrdinalIgnoreCase) &&
                          army.OvertimeRemainingTurns is > 0));
                    bool stillRansacking = liveRk != null || IsRansackingArmy(aRansack);
                    if (stillRansacking)
                        return (false, $"Stop-ransack order by Army `{rGuid}` did not stop the active ransack (`State={aRansack.State}`, Remaining=`{liveRk?.RemainingTurns ?? aRansack.OvertimeRemainingTurns}t`).");
                    bool wasRansacking = priorRk != null || IsRansackingArmy(bRansack);
                    if (!wasRansacking)
                        return (false, $"Stop-ransack order by Army `{rGuid}` could not confirm a state change because no active ransack was observed before the order (`State={bRansack?.State ?? "Unknown"}`).");
                    return (true, $"Army `{rGuid}` @ `({aRansack.Column},{aRansack.Row})` stopped ransacking (State=`{aRansack.State ?? "Unknown"}`).");
                }

                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) && string.IsNullOrWhiteSpace(bridgeRes.OrderType))
                    return (false, $"Live `ransack_tile` on Army `{rGuid}` requires a bound native `OrderRansack` receipt; refusing unverified fallback.");
                if (liveRk != null)
                {
                    string distLabel = !string.IsNullOrWhiteSpace(liveRk.DistrictDefinitionName)
                        ? OfficialEnglishLocalization.FormatDefinitionLabel(null, liveRk.DistrictDefinitionName)
                        : liveRk.TargetType;
                    return (true, $"Army `{rGuid}` started ransacking {distLabel} @ ({liveRk.Column},{liveRk.Row}) (Owner=E{liveRk.TargetEmpireIndex}) — `{liveRk.RemainingTurns}/{liveRk.InitialDuration}` turn(s) remaining!");
                }
                if (aRansack != null &&
                    (string.Equals(aRansack.State, "Ransacking", StringComparison.OrdinalIgnoreCase) ||
                     (!string.Equals(aRansack.State, "Idle", StringComparison.OrdinalIgnoreCase) && aRansack.OvertimeRemainingTurns > 0)))
                {
                    string otStr = !string.IsNullOrWhiteSpace(aRansack.ActiveOvertimeAction) ? aRansack.ActiveOvertimeAction : $"{aRansack.OvertimeRemainingTurns}t";
                    return (true, $"Army `{rGuid}` @ ({aRansack.Column},{aRansack.Row}) is now `{aRansack.State}` (`{otStr}`, `{aRansack.OvertimeRemainingTurns}` turn(s) remaining)!");
                }
                return (false, $"Ransack order by Army `{rGuid}` did not start an active ransack (verify the army stands on a hostile built district, extractor, or outpost camp and is unlocked with sufficient MP).");
            }


            case "attack_target":
            {
                ulong.TryParse(p.GetValueOrDefault("attackerArmyGuid"), out ulong atkGuid);
                ulong.TryParse(p.GetValueOrDefault("targetGuid"), out ulong tgtGuid);
                var newSiege = after.Military.ActiveSieges.FirstOrDefault(s =>
                    s.BesiegerEmpireIndex == empireIndex && before.Military.ActiveSieges.All(bs => bs.BattleGuid != s.BattleGuid));
                if (newSiege != null)
                {
                    string sName = MapIdentity.Name(newSiege.SettlementName);
                    return (true, $"Siege initiated. Active siege `battleId={newSiege.BattleGuid}` at {sName}. " +
                        EnginePanelInspector.FormatCurrentSiegeOptions(newSiege,after));
                }
                var newBattle = after.Military.ActiveBattles.FirstOrDefault(b =>
                    b.AttackerEmpireIndex == empireIndex && before.Military.ActiveBattles.All(bb => bb.BattleGuid != b.BattleGuid));
                if (newBattle != null)
                {
                    bool isSiegeBattle = (newBattle.BattleType?.Contains("Siege", StringComparison.OrdinalIgnoreCase) ?? false) ||
                                         after.Military.ActiveSieges.Any(s => s.BattleGuid == newBattle.BattleGuid);
                    if (isSiegeBattle)
                    {
                        return (true, $"Siege initiated. Active siege `battleId={newBattle.BattleGuid}`. " +
                            EnginePanelInspector.FormatBattleCommandRoutingHint(newBattle,after));
                    }
                    return (true, $"Attack initiated -> Active Battle `battleId={newBattle.BattleGuid}` (`State={newBattle.BattleState}`, Attacker=E{newBattle.AttackerEmpireIndex} vs Defender=E{newBattle.DefenderEmpireIndex})! {EnginePanelInspector.FormatBattleCommandRoutingHint(newBattle,after)}");
                }
                var aAtk = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == atkGuid);
                var bAtk = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == atkGuid);
                if (bAtk != null && bAtk.IsLocked==false && aAtk != null && aAtk.IsLocked==true)
                    return (true, $"Attack by Army `{atkGuid}` engaged target `{tgtGuid}` (Army `{atkGuid}` is now locked in combat/siege — inspect `view_panel(tab=\"military\")` for active battleId/siegeId).");
                if (aAtk != null && aAtk.GoToDestinationTileIndex >= 0)
                    return (true, $"Army `{atkGuid}` advancing toward target `{tgtGuid}` (now at `({aAtk.Column},{aAtk.Row})`, MultiTurnGoTo queued).");

                var foe = tgtGuid > 0
                    ? before.Military.VisibleForeignArmies.FirstOrDefault(f => f.ArmyGuid == tgtGuid)
                    : (int.TryParse(p.GetValueOrDefault("targetTileIndex"), out int tti)
                        ? before.Military.VisibleForeignArmies.FirstOrDefault(f => f.TileIndex == tti)
                        : null);
                string edgeDiag = string.Empty;
                if (bAtk != null && foe != null)
                {
                    int dist = LiveMapDatabase.EstimateWrappedHexDistance(bAtk.Column, bAtk.Row, foe.Column, foe.Row, worldW, after.Meta.WorldWrap);
                    float? mpNow = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(bAtk) * bAtk.MovementSpeed;
                    var srcHex = before.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == bAtk.TileIndex);
                    var dstHex = before.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == foe.TileIndex);
                    bool waterPair = srcHex != null && dstHex != null && srcHex.IsWater && dstHex.IsWater;
                    bool cliffBetween=!waterPair &&
                        (srcHex?.Neighbors?.Any(n=>n.TileIndex==foe.TileIndex && n.HasRidge==true)==true ||
                         dstHex?.Neighbors?.Any(n=>n.TileIndex==bAtk.TileIndex && n.HasRidge==true)==true);
                    bool waterMismatch = srcHex != null && dstHex != null && srcHex.IsWater != dstHex.IsWater;
                    edgeDiag = $" [Diagnostics: HexDistance=`{dist}`, AttackerMP=`{ViewerUnitFacts.Number(mpNow)}/{ViewerUnitFacts.Number(bAtk.MovementSpeed)}`" +
                               (cliffBetween ? $", EdgeBlockedBy=`!CLIFF/Ridge` (`Elev {srcHex?.Elevation} -> {dstHex?.Elevation}` — move onto a ramp neighbor first)" : "") +
                               (waterMismatch ? ", Edge=`Land<->Water Transition`" : "") + "]";
                }
                return (false, $"Attack by Army `{atkGuid}` did not engage target `{tgtGuid}`.{edgeDiag} Inspect `map_hex(armyId=\"{atkGuid}\", radius=2)` for unobstructed non-cliff approach hexes.");
            }

            case "confirm_battle":
            case "instant_resolve_battle":
            case "acknowledge_battle_result":
            case "retreat_battle":
            {
                ulong.TryParse(p.GetValueOrDefault("battleGuid"), out ulong bGuid);
                var bBattle = before.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == bGuid);
                var aBattle = after.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == bGuid);
                if (aBattle == null || aBattle.IsFinished)
                {
                    var outcomeParts = new List<string>();
                    string bGuidStr = bGuid.ToString(CultureInfo.InvariantCulture);
                    var aftermathNotif = after.EventsAndNotifications.RecentNotifications
                        .LastOrDefault(n =>
                            (n.Category.Contains("BattleAftermath", StringComparison.OrdinalIgnoreCase) ||
                             n.DataType.Contains("BattleAftermath", StringComparison.OrdinalIgnoreCase)) &&
                            n.Fields.TryGetValue("BattleGUID", out string? nbg) &&
                            string.Equals(nbg, bGuidStr, StringComparison.OrdinalIgnoreCase));

                    string parsedAtkRes = string.Empty;
                    string parsedDefRes = string.Empty;
                    int? parsedAtkUnits = null, parsedAtkDead = null;
                    int? parsedDefUnits = null, parsedDefDead = null;
                    if (aftermathNotif != null && aftermathNotif.Fields.Count > 0)
                    {
                        string vType = aftermathNotif.Fields.GetValueOrDefault("VictoryType") ?? string.Empty;
                        string atkRes = aftermathNotif.Fields.GetValueOrDefault("AttackerResult") ?? string.Empty;
                        string defRes = aftermathNotif.Fields.GetValueOrDefault("DefenderResult") ?? string.Empty;
                        string atkEmp = aftermathNotif.Fields.GetValueOrDefault("AttackerEmpireIndex") ?? string.Empty;
                        string defEmp = aftermathNotif.Fields.GetValueOrDefault("DefenderEmpireIndex") ?? string.Empty;
                        string atkUnits = aftermathNotif.Fields.GetValueOrDefault("AttackerUnits") ?? string.Empty;
                        string atkDead = aftermathNotif.Fields.GetValueOrDefault("AttackerDeadUnits") ?? "unknown";
                        string defUnits = aftermathNotif.Fields.GetValueOrDefault("DefenderUnits") ?? string.Empty;
                        string defDead = aftermathNotif.Fields.GetValueOrDefault("DefenderDeadUnits") ?? "unknown";
                        parsedAtkRes = atkRes;
                        parsedDefRes = defRes;
                        if (int.TryParse(atkUnits, out int au)) parsedAtkUnits = au;
                        if (int.TryParse(atkDead, out int ad)) parsedAtkDead = ad;
                        if (int.TryParse(defUnits, out int du)) parsedDefUnits = du;
                        if (int.TryParse(defDead, out int dd)) parsedDefDead = dd;
                        if (!string.IsNullOrEmpty(atkRes) || !string.IsNullOrEmpty(vType))
                        {
                            string winnerTag = string.Equals(atkRes, "Victory", StringComparison.OrdinalIgnoreCase)
                                ? $"Attacker (E{atkEmp}) VICTORY"
                                : (string.Equals(defRes, "Victory", StringComparison.OrdinalIgnoreCase)
                                    ? $"Defender (E{defEmp}) VICTORY"
                                    : $"Attacker={atkRes}/Defender={defRes}");
                            string vPart = !string.IsNullOrEmpty(vType) && vType != "None" ? $" [{vType}]" : string.Empty;
                            outcomeParts.Add($"Outcome=`{winnerTag}{vPart}` (Casualties: Attacker `{atkDead}/{atkUnits}` killed, Defender `{defDead}/{defUnits}` killed)");
                        }
                    }

                    if (bBattle != null)
                    {
                        bool iAmAttacker = before.Meta.EmpireIndex == bBattle.AttackerEmpireIndex;
                        int foeEmpireIdx = iAmAttacker ? bBattle.DefenderEmpireIndex : bBattle.AttackerEmpireIndex;
                        ulong myMainGuid = iAmAttacker ? bBattle.AttackerMainArmyGuid : bBattle.DefenderMainArmyGuid;
                        ulong foeMainGuid = iAmAttacker ? bBattle.DefenderMainArmyGuid : bBattle.AttackerMainArmyGuid;
                        var myBefore = myMainGuid > 0 ? before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == myMainGuid) : null;
                        var foeBefore = foeMainGuid > 0 ? before.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == foeMainGuid) : null;
                        string foeResult = iAmAttacker ? parsedDefRes : parsedAtkRes;
                        int? foeTotalUnits = iAmAttacker ? parsedDefUnits : parsedAtkUnits;
                        int? foeDeadUnits = iAmAttacker ? parsedDefDead : parsedAtkDead;
                        bool foeWonPerReport = string.Equals(foeResult, "Victory", StringComparison.OrdinalIgnoreCase);
                        bool foeSurvivedPerReport = foeWonPerReport || (foeTotalUnits is int ftu && ftu > 0 && foeDeadUnits is int fdu && fdu >= 0 && fdu < ftu);
                        bool foeEliminatedPerReport = !foeWonPerReport && foeTotalUnits is int ftu2 && ftu2 > 0 && foeDeadUnits is int fdu2 && fdu2 >= ftu2;

                        if (myMainGuid > 0)
                        {
                            var myAfter = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == myMainGuid);
                            bool wasDefenderSiegeMilitia = !iAmAttacker &&
                                                           (bBattle.BattleType?.Contains("Siege", StringComparison.OrdinalIgnoreCase) ?? false) &&
                                                           myBefore == null;
                            bool settlementHeld = wasDefenderSiegeMilitia &&
                                                  after.Settlements.Count >= before.Settlements.Count &&
                                                  after.Settlements.All(s => s.ActiveSiege == null);
                            if (myAfter != null)
                            {
                                int lostUnits = myBefore != null ? Math.Max(0, myBefore.Units.Count - myAfter.Units.Count) : 0;
                                string lostPart = lostUnits > 0 ? $", Lost=`{lostUnits}`" : ", Lost=`0`";
                                string hpPart = myBefore != null
                                    ? $"`{ViewerUnitFacts.Number(myBefore.HealthRatio * 100f)}% -> {ViewerUnitFacts.Number(myAfter.HealthRatio * 100f)}%`"
                                    : $"`{ViewerUnitFacts.Number(myAfter.HealthRatio * 100f)}%`";
                                float? xpBefore=myBefore?.Units.All(u=>u.Experience.HasValue)==true?myBefore.Units.Sum(u=>u.Experience):null;
                                float? xpAfter=myAfter.Units.All(u=>u.Experience.HasValue)?myAfter.Units.Sum(u=>u.Experience):null;
                                string xpPart = (xpAfter - xpBefore) >= 0.1f ? $", XP=`+{xpAfter - xpBefore:0.#}`" : string.Empty;
                                outcomeParts.Add($"Your Army `{myMainGuid}`: SURVIVED @ `({myAfter.Column},{myAfter.Row})` Terr#{myAfter.TerritoryIndex} (Units=`{myAfter.Units.Count}`{lostPart}, HP={hpPart}, Str=`{ViewerUnitFacts.Measure(myAfter.CombatStrengthExact,myAfter.CombatStrength)}`{xpPart})");
                            }
                            else if (settlementHeld)
                            {
                                outcomeParts.Add($"Your Settlement HELD & Siege lifted! (Temporary City Garrison Militia `{myMainGuid}` demobilized back into the City)");
                            }
                            else
                            {
                                outcomeParts.Add($"Your Army `{myMainGuid}`: DESTROYED in battle");
                            }
                        }

                        if (foeMainGuid > 0)
                        {
                            var foeAfter = after.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == foeMainGuid);
                            if (foeAfter != null)
                            {
                                int foeLost = foeBefore != null ? Math.Max(0, foeBefore.Units.Count - foeAfter.Units.Count) : 0;
                                string foeLostPart = foeLost > 0 ? $", Lost=`{foeLost}`" : string.Empty;
                                outcomeParts.Add($"Opposing Army `{foeMainGuid}`: SURVIVED/Visible @ `({foeAfter.Column},{foeAfter.Row})` (Units=`{foeAfter.Units.Count}`{foeLostPart}, HP=`{ViewerUnitFacts.Number(foeAfter.HealthRatio * 100f)}%`, Str=`{ViewerUnitFacts.Measure(foeAfter.CombatStrengthExact,foeAfter.CombatStrength)}`)");
                            }
                            else if (foeSurvivedPerReport)
                            {
                                string survTag = foeTotalUnits is int sTotal && sTotal > 0 && foeDeadUnits is int sDead && sDead >= 0
                                    ? $"`{Math.Max(0, sTotal - sDead)}/{sTotal}` unit(s) remaining per battle report; currently out of live vision"
                                    : "won/survived per battle report; currently out of live vision";
                                outcomeParts.Add($"Opposing Army `{foeMainGuid}`: SURVIVED ({survTag})");
                            }
                            else if (foeEliminatedPerReport)
                            {
                                outcomeParts.Add($"Opposing Army `{foeMainGuid}`: ELIMINATED/GONE (`{foeDeadUnits}/{foeTotalUnits}` unit(s) killed)");
                            }
                            else
                            {
                                string prevUnitsTag = foeBefore != null ? $" (`{foeBefore.Units.Count}` unit(s) eliminated/retreated out of sight)" : " (eliminated or retreated out of sight)";
                                outcomeParts.Add($"Opposing Army `{foeMainGuid}`: ELIMINATED/GONE{prevUnitsTag}");
                            }
                        }

                        if (after.Settlements.Count != before.Settlements.Count)
                            outcomeParts.Add($"Settlements=`{before.Settlements.Count} -> {after.Settlements.Count}`");
                        var earlierFame=TreasuryReading.Amount(before.Meta.OwnFame,before.Meta.OwnFameExact);
                        var latestFame=TreasuryReading.Amount(after.Meta.OwnFame,after.Meta.OwnFameExact);
                        if (latestFame-earlierFame is decimal dFame && dFame!=0)
                            outcomeParts.Add($"Fame=`{earlierFame:G29} -> {latestFame:G29}` (`{dFame:+0.############################;-0.############################;0}`)");

                        var bMilStar = before.EraAndCulture?.EraStars?.FirstOrDefault(s =>
                            string.Equals(s.Orientation, "Warmonger", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(s.Orientation, "Militarist", StringComparison.OrdinalIgnoreCase));
                        var aMilStar = after.EraAndCulture?.EraStars?.FirstOrDefault(s =>
                            string.Equals(s.Orientation, "Warmonger", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(s.Orientation, "Militarist", StringComparison.OrdinalIgnoreCase));
                        if (bMilStar != null && aMilStar != null && CityReadings.Changed(EraProgress.Score(aMilStar), EraProgress.Score(bMilStar)))
                        {
                            string starMetricLabel = after.EraAndCulture?.CurrentEraIndex is int era
                                ? (era == 0 ? "HunterStar" : "MilitaristStar")
                                : "EraStar";
                            outcomeParts.Add($"{starMetricLabel}=`{EraProgress.ScoreText(bMilStar)} -> {EraProgress.ScoreText(aMilStar)}`");
                        }
                        else if (!foeSurvivedPerReport &&
                                 foeEmpireIdx >= after.Meta.NumberOfMajorEmpires &&
                                 foeBefore != null &&
                                 after.Military.VisibleForeignArmies.All(a => a.ArmyGuid != foeMainGuid))
                        {
                            outcomeParts.Add("Note: in Era 1+, neutral wildlife kills do not increment the `Militarist/Warmonger` Era Star");
                        }
                        if (after.EraAndCulture?.CurrentEraIndex == 0 && before.EraAndCulture?.EraStars != null && after.EraAndCulture?.EraStars != null)
                        {
                            void AppendEra0StarDelta(string label, params string[] orientations)
                            {
                                var bStar = before.EraAndCulture.EraStars.FirstOrDefault(s =>
                                    s != null && orientations.Any(o => string.Equals(s.Orientation, o, StringComparison.OrdinalIgnoreCase)));
                                var aStar = after.EraAndCulture.EraStars.FirstOrDefault(s =>
                                    s != null && orientations.Any(o => string.Equals(s.Orientation, o, StringComparison.OrdinalIgnoreCase)));
                                if (bStar != null && aStar != null && CityReadings.Changed(EraProgress.Score(aStar), EraProgress.Score(bStar)))
                                    outcomeParts.Add($"{label}=`{EraProgress.ScoreText(bStar)} -> {EraProgress.ScoreText(aStar)}`");
                            }
                            AppendEra0StarDelta("GrowthStar", "Growth", "Agrarian", "Farmer");
                            AppendEra0StarDelta("KnowledgeStar", "Knowledge", "Scientist");
                        }
                    }

                    string summaryBlock = outcomeParts.Count > 0 ? $" {string.Join(" | ", outcomeParts)}." : string.Empty;
                    ulong resolvedMyMainGuid = bBattle != null
                        ? (before.Meta.EmpireIndex == bBattle.AttackerEmpireIndex ? bBattle.AttackerMainArmyGuid : bBattle.DefenderMainArmyGuid)
                        : 0UL;
                    bool myArmyStillLocked = resolvedMyMainGuid > 0 &&
                                             after.Military.OwnArmies.Any(a => a.ArmyGuid == resolvedMyMainGuid && a.IsLocked==true);
                    bool anotherBattleActive = after.Military.ActiveBattles.Any(ab => ab.BattleGuid != bGuid && !ab.IsFinished);
                    string lockStatusTag = (myArmyStillLocked || anotherBattleActive)
                        ? "(Battle Closed — participating army is STILL LOCKED in another active battle!)"
                        : "(Armies Unlocked)";
                    return (true, $"Battle `{bGuid}` resolved and CLOSED {lockStatusTag}!{summaryBlock}");
                }

                if (act == "retreat_battle" && bBattle != null &&
                    string.Equals(aBattle.BattleState, bBattle.BattleState, StringComparison.OrdinalIgnoreCase) &&
                    aBattle.CurrentRound == bBattle.CurrentRound)
                {
                    string routingHint = EnginePanelInspector.FormatBattleCommandRoutingHint(aBattle, after);
                    return (false, $"Retreat order did not transition Battle `{bGuid}` out of `State={aBattle.BattleState}` (AttackerRetreatFailures=`{aBattle.AttackerRetreatFailures}`, DefenderRetreatFailures=`{aBattle.DefenderRetreatFailures}`). {routingHint}".TrimEnd());
                }

                if (act == "acknowledge_battle_result" && !aBattle.IsFinished)
                {
                    string routingHint = EnginePanelInspector.FormatBattleCommandRoutingHint(aBattle, after);
                    return (false, $"`action=\"ack\"` had no effect because Battle `{bGuid}` is still active (`State={aBattle.BattleState}`). {routingHint}".TrimEnd());
                }

                return (true,$"Recorded battle `{bGuid}` after `{act}`. Current phase `{aBattle.BattleState}`, round `{aBattle.CurrentRound}/{aBattle.MaximumRoundCount}`.");
            }

            default:
                return TryVerifyMilitaryMaintenanceOrDisbandDiff(empireIndex, bridgeRes, before, after, p, act);
        }
    }
}
