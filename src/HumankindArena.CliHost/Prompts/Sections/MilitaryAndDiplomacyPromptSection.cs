using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    private static string BuildMilitaryAndDiplomacySection(HudPromptContext ctx)
    {
        var sb = new StringBuilder(16384);
        var view = ctx.View;
        var m = view.Meta;
        var ec = view.EraAndCulture;
        var e = view.Economy;
        var appearedResources = ctx.AppearedResources;
        var previousTurnRejections = ctx.PreviousTurnRejections;
        var selfName = ctx.SelfName;
        var curCulture = ctx.CurCulture;
        var mandatoryItems = ctx.MandatoryItems;
        var v = ctx.Level;
        _ = (m, ec, e, appearedResources, previousTurnRejections, selfName, curCulture, mandatoryItems);

        // =====================================================================
        // [L2.9] SPATIAL INDEX, FULL ARMY UNIT ROSTERS & COMPREHENSIVE DIPLOMACY
        // =====================================================================
        sb.AppendLine("## [L2.9] Spatial Orientation, Full Military Rosters & Comprehensive Diplomacy");
        // Cycle 3E (P1-3): Hoist urgent late-game threats (Nuclear Strikes, Active Ransacks, Active
        // Infiltrations) and Air Force summary ABOVE spatial/army rosters so militarySubBudget clipping
        // can NEVER silently chop off incoming nukes or covert raids in large late-game wars.
        var liveNukes = view.Military.ActiveNuclearStrikes.Where(ActionAvailabilityEvaluator.IsAllocatedNuclearStrike).ToList();
        foreach (var ns in liveNukes)
            sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ?
                EnginePanelInspector.NuclearStatusLine(view,ns,true) :
                $"- **[NUCLEAR STRIKE IN PROGRESS]** E{ns.InstigatorEmpireIndex} -> E{ns.TargetEmpireIndex} @ ({ns.TargetColumn},{ns.TargetRow}) Radius=`{ns.Radius}` (Triggers T{ns.TurnToTrigger})");
        RetainedBattleResults.Append(sb,view,true);
        var liveRansacks = view.Military.ActiveRansacks.Where(ActionAvailabilityEvaluator.IsAllocatedRansack).ToList();
        if (liveRansacks.Count > 0)
        {
            sb.AppendLine("- **Active Ransacks**: " + string.Join("; ", liveRansacks.Select(rk =>
                ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? EnginePanelInspector.CompactRansack(view,rk) :
                $"Army `{rk.ArmyGuid}` (E{rk.ArmyEmpireIndex}) vs E{rk.TargetEmpireIndex} `{rk.DistrictDefinitionName}`@({rk.Column},{rk.Row}) [{rk.RemainingTurns}t left]")));
        }
        var liveInfs = view.Military.ActiveInfiltrations.Where(ActionAvailabilityEvaluator.IsAllocatedInfiltration).ToList();
        if (liveInfs.Count > 0)
        {
            sb.AppendLine("- **Own Active Infiltrations (`agent_action`)**: " + string.Join("; ", liveInfs.Select(inf =>
                $"Army `{inf.ArmyGuid}` `{inf.InfiltrationType}` vs {EnginePanelInspector.InfiltrationTarget(inf)}@({inf.Column},{inf.Row}) [Setup:{inf.InfiltrationTurnsRemaining}t, Fx:{inf.EffectTurnsRemaining}t]")));
        }
        if (view.Military.OwnSquadrons.Count > 0 || view.Military.MissileSiloTileIndices.Count > 0 || view.Military.AirportTileIndices.Count > 0)
        {
            string airUnitsPart = view.Military.OwnSquadrons.Count > 0
                ? $", {EnginePanelInspector.FormatAirUnitBreakdown(view.Military.OwnSquadrons)}"
                : string.Empty;
            sb.AppendLine($"- **Air Force & Strategic Infrastructure (`air_command`)**: OwnSquadrons=`{view.Military.OwnSquadrons.Count}`{airUnitsPart}, {EnginePanelInspector.FormatAirInfrastructureCounts(view)}, MissileSilos=`{view.Military.MissileSiloTileIndices.Count}`, TrainStations=`{view.Military.TrainStationTileIndices.Count}` (`military/air`)");
            int sqLimit = v.Level >= 2 && !ctx.BudgetPolicy.IsHighCapacity ? 2 : view.Military.OwnSquadrons.Count;
            foreach (var sq in view.Military.OwnSquadrons.Take(sqLimit))
            {
                string sqUnitsTag = sq.UnitCount < 0
                    ? "unknown"
                    : (sq.Units != null && sq.Units.Count < sq.UnitCount
                        ? $"{sq.UnitCount} (observed={sq.Units.Count}/{sq.UnitCount})"
                        : sq.UnitCount.ToString());
                string sqVerifyNote = sq.OwnRosterVerified == false ? " [unverified]" : string.Empty;
                sb.AppendLine($"  - Own Squadron `squadronId=\"{sq.SquadronGuid}\"` @ ({sq.Column},{sq.Row}) | State=`{EnginePanelInspector.FormatSquadronStateWithPatrol(sq)}`, Str=`{ViewerUnitFacts.Measure(sq.CombatStrengthExact,sq.CombatStrength)}`, Range=`{ViewerUnitFacts.Number(sq.AttackRange)}`, Move=`{ViewerUnitFacts.Measure(sq.MovementRatioExact*100m,sq.MovementRatio*100f)}%`, Units=`{sqUnitsTag}`{sqVerifyNote}");
            }
            if (view.Military.OwnSquadrons.Count > sqLimit)
                sb.AppendLine($"  - *(+{view.Military.OwnSquadrons.Count - sqLimit} more squadron(s) in `view_panel(tab=\"military\", targetId=\"air\")`)*");
        }
        // R23 (P1-2): Reserve placeholder position for the deduplicated spatial summary so its
        // VisibleForeign (+N more) count is synchronized with the actual shown foreign army count below.
        int spatialInsertPos = sb.Length;
        int spatialBudgetOverhead = BuildCompactSpatialIndexForPrompt(view, 0).Length + 24;

        var allUnclaimedLand = MapIdentity.ExploredLand(view).Where(MapIdentity.Unclaimed)
            .OrderBy(t => t.TerritoryIndex)
            .ToList();
        int unclaimedCap = ctx.BudgetPolicy.ResolveMaxUnclaimedTerritoriesShown(v.Level);
        var unclaimedLand = allUnclaimedLand.Take(unclaimedCap).ToList();
        if (unclaimedLand.Count > 0)
        {
            string uncStr = string.Join("; ", unclaimedLand.Select(t =>
            {
                var revDeps = (t.ExploredResourceDeposits ?? new List<ResourceDepositDto>())
                    .Where(d => LiveMapDatabase.IsResourceRevealed(d.ResourceName, appearedResources))
                    .Select(d => OfficialEnglishLocalization.ResolveOfficialTitle(d.ResourceName, d.LocalizedResourceName) ?? d.ResourceName);
                string depNote = revDeps.Any() ? $", Deposits=[{string.Join(",", revDeps)}]" : "";
                string center = t.VisualCenterColumn >= 0 && t.VisualCenterRow >= 0
                    ? $"({t.VisualCenterColumn},{t.VisualCenterRow})" : "unexplored";
                return $"Terr#{t.TerritoryIndex} `{MapIdentity.Name(t.Name)}` (Center={center}{depNote})";
            }));
            string uncMore = allUnclaimedLand.Count > unclaimedLand.Count
                ? $" (+{allUnclaimedLand.Count - unclaimedLand.Count} more in `map_atlas`)"
                : string.Empty;
            sb.AppendLine($"- **Explored Unclaimed Land** (`map_atlas(scope=\"unclaimed\")`/`map_hex` for borders; `actions:army:<armyId>` for camp eligibility/price): {uncStr}{uncMore}");
        }

        string mission=PlayerMissionReports.Summary(view);
        if (mission.Length>0)sb.AppendLine(mission);
        if (view.Military.OwnArmies.Any(a=>a.IsLocked == false && a.Units.Count!=0 && a.Units.All(x=>x.MovementRatio>0)) &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
            sb.AppendLine("- Visible movement range for a given number of turns · view_panel(tab=\"military\", targetId=\"range:<armyId>:<turns>\").");
        bool anyUnlocked = view.Military.OwnArmies.Any(a => a.IsLocked == false);
        bool allUnlockedSpent=view.Military.OwnArmies.Where(a=>a.IsLocked==false)
            .All(a=>a.Units.Count>0 && a.Units.All(u=>u.MovementRatio==0));
        string mpPaletteNote = (anyUnlocked && allUnlockedSpent)
            ? " | *All unlocked armies have `0.0` MP. An adjacent attack can still be legal; `move_army` remains available to queue/redirect next-turn `MultiTurnGoTo` (movement may spend refreshed MP. Check at turn start).*"
            : (view.Military.OwnArmies.Count > 0 && view.Military.OwnArmies.All(a=>a.IsLocked==true)
                ? (view.Military.OwnArmiesTotalCount>view.Military.OwnArmies.Count
                    ? " | All listed armies report Locked=True."
                    : " | All own armies are currently `Locked=True`.") +
                    " Check individual battle locks and your participation in the military panel."
                : string.Empty);
        // v0.6.5 (P1-7 / RND-001/RND-007): list totals are rendered next to every capped roster so a
        // truncated list can never be mistaken for the full enemy/own order of battle.
        int ownArmiesTotal = V065RenderFacts.ResolveTotalCount(view.Military.OwnArmiesTotalCount, view.Military.OwnArmies.Count);
        bool foreignArmiesUnknown = view.Military.VisibleForeignArmies.Count == 0 &&
            (view.Military.VisibleForeignArmiesTotalCount < 0 || view.Military.VisibleForeignArmyCount < 0);
        int foreignArmiesTotal = V065RenderFacts.ResolveTotalCount(
            view.Military.VisibleForeignArmiesTotalCount, view.Military.VisibleForeignArmies.Count);
        int foreignObservedUnits = view.Military.VisibleForeignArmies.Sum(fa => fa != null && fa.Units != null ? fa.Units.Count : 0);
        bool anyUnknownForeignArmyUnits = view.Military.VisibleForeignArmies.Any(
            fa => fa == null || fa.UnitsTotalCount < 0 || (fa.UnitsTotalCount == 0 && (fa.Units == null || fa.Units.Count == 0)));
        int? foreignUnitsTotal = !anyUnknownForeignArmyUnits && view.Military.ForeignArmyUnitsTotalCount >= 0
            ? (int?)view.Military.ForeignArmyUnitsTotalCount
            : (!anyUnknownForeignArmyUnits && view.Military.VisibleForeignArmies.Count > 0
                ? (int?)view.Military.VisibleForeignArmies.Sum(fa => fa.UnitsTotalCount > 0 ? fa.UnitsTotalCount : (fa.Units != null ? fa.Units.Count : 0))
                : null);
        string foreignUnitsHeaderLabel = foreignUnitsTotal.HasValue
            ? (foreignUnitsTotal.Value > 0 && foreignObservedUnits > 0 && foreignObservedUnits < foreignUnitsTotal.Value
                ? $"`{foreignUnitsTotal.Value}` (observed=`{foreignObservedUnits}/{foreignUnitsTotal.Value}`)"
                : $"`{foreignUnitsTotal.Value}`")
            : (foreignObservedUnits > 0 ? $"`unknown` (observed=`{foreignObservedUnits}`)" : "`unknown`");
        string foreignUnitsBodyLabel = foreignUnitsTotal.HasValue
            ? (foreignUnitsTotal.Value > 0 && foreignObservedUnits > 0 && foreignObservedUnits < foreignUnitsTotal.Value
                ? $"{foreignUnitsTotal.Value} (observed={foreignObservedUnits}/{foreignUnitsTotal.Value})"
                : foreignUnitsTotal.Value.ToString())
            : (foreignObservedUnits > 0 ? $"unknown (observed={foreignObservedUnits})" : "unknown");
        string reinforceCapTag = view.Military.ArmyReinforcementCap > 0.5f && !V065RenderFacts.IsEngineSentinel(view.Military.ArmyReinforcementCap)
            ? $", ReinforceCap=`{view.Military.ArmyReinforcementCap:F0}`"
            : string.Empty;
        // v0.6.7 (C-M10): the header prints SHOWN-then-TOTAL (`<rendered>/<true total>`), never total/shown
        // (the v0.6.5 wording was reported as an inverted numerator/denominator).
        int ownArmiesShown = view.Military.OwnArmies.Count;
        string rosterTotalTag = view.Military.VisibleForeignArmies.Count > 0
            ? $", OwnArmies=`{ownArmiesShown}/{ownArmiesTotal}`, VisibleForeign=`{foreignArmiesTotal}`, ForeignUnits={foreignUnitsHeaderLabel}"
            : (foreignArmiesUnknown
                ? $", OwnArmies=`{ownArmiesShown}/{ownArmiesTotal}`, VisibleForeign=`unknown`, ForeignUnits={foreignUnitsHeaderLabel}"
                : $", OwnArmies=`{ownArmiesShown}/{ownArmiesTotal}`");
        sb.AppendLine($"### Military Forces (`move_army`, `auto_explore`, `attack`, `army_transfer`, `army_upkeep` | detail: `view_panel(tab=\"military\")` | TotalStrength=`{view.Military.TotalCombatStrength:F0}`, MaxStackSize=`{view.Military.ArmyMaximumSize:F0}`{reinforceCapTag}{rosterTotalTag}{mpPaletteNote}){EnginePanelInspector.OwnStrengthNote(view)}");
        // v0.6.7 (C-C3): [L2.9] is split into a bounded military/spatial chunk (top) and the
        // diplomacy/trade/proposals chunk (bottom). Each chunk gets its OWN guard-level budget
        // (Guard 2: 2,200 + 2,200; Guard 3: 1,200 + 1,200; natural: 4,600 + 4,000), so a huge late-game
        // army roster can NEVER push the war-support / treaty / trade-proposal intelligence out of the prompt.
        var (militarySubBudget, diplomacySubBudget) = PromptBudget.ResolveL29SubBudgets(v.Level);
        if (ctx.BudgetPolicy.IsHighCapacity) (militarySubBudget, diplomacySubBudget) = ctx.BudgetPolicy.ResolveL29SubBudgets(v.Level);
        var prioritizedForeign = OrderVisibleForeignArmiesForPrompt(view);
        int foreignSubBudget = prioritizedForeign.Count == 0
            ? 0
            : (militarySubBudget >= 12_000 ? militarySubBudget * 35 / 100 : (militarySubBudget >= 3_500 ? 1_850 : (militarySubBudget >= 2_000 ? 960 : 560)));
        int rosterTailReserve = prioritizedForeign.Count > 0 ? foreignSubBudget + 160 : 320;
        int effectiveMilCap = Math.Max(420, militarySubBudget - spatialBudgetOverhead);
        int ownLineCap = Math.Max(360, effectiveMilCap - Math.Min(rosterTailReserve, effectiveMilCap * 55 / 100));
        int availableOwnChars = Math.Max(300, ownLineCap - sb.Length);
        var routeChecks=new List<(string Row,string Cue)>();
        var atGoalChecks=new List<(string Row,string Cue)>();
        var ownFullLines = new List<string>(view.Military.OwnArmies.Count * 3);
        var ownCompactLines = new List<string>(view.Military.OwnArmies.Count);
        foreach (var a in view.Military.OwnArmies)
        {
            float? mpRatio = EnginePanelInspector.RemainingMovement(a);
            string goTo=ArmyReadinessOptions.Destination(a,m.WorldWidth,m.WorldHeight);
            // Batch 3 (P7/P12): with large late-game rosters the compact per-unit encoding is used so the
            // diplomacy/trade/proposal half of [L2.9] stays inside the layer cap (full detail: view_panel(military)).
            string unitsDetail = EnginePanelInspector.FormatArmyUnitRoster(a, compact: v.Level >= 2 || view.Military.OwnArmies.Count > 6,
                live: ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17));
            string seaTag = EnginePanelInspector.FormatArmySeaRiskTag(a, view);
            string embarkedTag = EnginePanelInspector.FormatArmyEmbarkedTag(a);
            string healTag = EnginePanelInspector.FormatArmyHealStatusTag(a, view);
            string goToEta = EnginePanelInspector.ArmyPathTime(view,a)+EnginePanelInspector.ListedRouteNote(view,a);
            string overtimeTag = ArmyActionTime.OwnAnnexation(view,a) is { } pin
                ? $", Annexation=`{pin.Display}`"
                : ArmyActionTime.NativeRemaining(a) is int left ? $", ActionTurnsLeft=`{left}`" : "";
            string zeroMpReason=ArmyReadinessOptions.MovementNotice(a,mpRatio);
            // v0.6.5 follow-up (P1-6 / SRC-011): mercenary contract length mirrored onto own armies.
            string mercenaryTag = V065FollowupRenderFacts.FormatArmyMercenaryTag(a);
            string tribeFoodTag = a.IsNomadic && a.NomadicGrowthStock >= 0f && a.NomadicGrowthLimit > 0f
                ? $", TribeFood=`{a.NomadicGrowthStock:0.#}/{a.NomadicGrowthLimit:0.#}`"
                : string.Empty;
            string waterFlags = (!a.CanMoveOnWater ? ", CanWater=`False`" : string.Empty) +
                (a.IsOnWater ? ", OnWater=`True`" : string.Empty) + seaTag;
            string autoExploreFlag = a.IsAutoExplore == false ? string.Empty : $", AutoExplore=`{a.IsAutoExplore?.ToString() ?? "Unknown"}`";
            string lockedFlag = a.IsLocked == false ? string.Empty : $", Locked=`{a.IsLocked?.ToString() ?? "Unknown"}`";
            string goToFlag = string.Equals(goTo, "None", StringComparison.OrdinalIgnoreCase) && goToEta.Length == 0
                ? string.Empty : $", GoTo=`{goTo}`{goToEta}";
            string armyLine = $"**Own Army `armyId=\"{a.ArmyGuid}\"`** @ **({a.Column},{a.Row})** Terr#{a.TerritoryIndex} | MP={EnginePanelInspector.FormatArmyMpDisplay(mpRatio, a.MovementSpeed)}, Str=`{ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}`{embarkedTag}{tribeFoodTag}, Upkeep=`{ViewerUnitFacts.Measure(a.UpkeepExact,a.Upkeep)}/t`{waterFlags}{autoExploreFlag}{lockedFlag}{EnginePanelInspector.OwnBattleLock(view,a)}{healTag}{goToFlag}{overtimeTag}{zeroMpReason}{mercenaryTag}";
            // Batch 2 (P0-B) [L2.9]: real engine upgrade/heal legality (own armies only). Rendered only when
            // there is an upgrade decision or a blocked heal to expose; legacy snapshots add nothing.
            string upgradeHealDiagnostics = FormatArmyUpgradeHealDiagnosticsLine(a, view);
            CollectRouteChecks(view, a, mpRatio, armyLine, routeChecks, atGoalChecks);
            ownFullLines.Add($"- {armyLine}");
            ownFullLines.Add($"  - Units ({a.Units.Count}): {unitsDetail}");
            if (!string.IsNullOrEmpty(upgradeHealDiagnostics))
                ownFullLines.Add($"  - {upgradeHealDiagnostics}");
            int unitsTotal = V065RenderFacts.ResolveTotalCount(a.UnitsTotalCount, a.Units.Count);
            string unitsCountTag = unitsTotal > a.Units.Count ? $" (total={unitsTotal})" : string.Empty;
            string compactCareRaw = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17)
                ? EnginePanelInspector.FormatCompactOverviewCareTag(a, view, upgrade: true).TrimStart(',', ' ')
                : upgradeHealDiagnostics;
            string compactDiagnostics = string.IsNullOrEmpty(compactCareRaw) ? string.Empty : $" | {ShortenCompactDiagnostics(compactCareRaw)}";
            ownCompactLines.Add($"- {armyLine} | Units={a.Units.Count}{unitsCountTag}{compactDiagnostics}");
        }
        int ownFullLength = ownFullLines.Sum(l => l.Length + 1);
        bool useCompactOwn = ownFullLength > availableOwnChars;
        var ownLines = useCompactOwn ? ownCompactLines : ownFullLines;
        int omittedOwnArmies = 0;
        int shownOwnLines = 0;
        for (int i = 0; i < ownLines.Count; i++)
        {
            bool fits = sb.Length + ownLines[i].Length + 1 <= ownLineCap || shownOwnLines == 0;
            if (!fits)
            {
                omittedOwnArmies = useCompactOwn
                    ? ownLines.Count - shownOwnLines
                    : view.Military.OwnArmies.Count - CountOwnArmiesRendered(ownLines, shownOwnLines);
                break;
            }
            sb.AppendLine(ownLines[i]);
            shownOwnLines++;
        }
        if (view.Military.OwnArmies.Count == 0)
            sb.AppendLine("- **Own Armies**: None currently deployed.");
        if (omittedOwnArmies > 0)
        {
            var omittedIds = view.Military.OwnArmies.Skip(view.Military.OwnArmies.Count - omittedOwnArmies)
                .Select(a => $"armyId={a.ArmyGuid}@({a.Column},{a.Row})");
            sb.AppendLine($"- *{V065RenderFacts.FormatOmittedSuffix(omittedOwnArmies, view.Military.OwnArmies.Count, "own army line(s)", "view_panel(tab=\"military\")")}: {string.Join(", ", omittedIds)}*");
        }

        int foreignShown = 0;
        if (prioritizedForeign.Count > 0)
        {
            int maxForeignShown = ctx.BudgetPolicy.ResolveMaxForeignArmiesShown();
            bool compactForeign = prioritizedForeign.Count > 5 || v.Level >= 2;
            int minGuaranteedForeign = Math.Min(prioritizedForeign.Count, v.Level >= 3 ? 3 : 5);
            int foreignMaxEnd = effectiveMilCap;
            sb.AppendLine($"- **Visible Foreign / Minor Armies** (total={foreignArmiesTotal}, foreign units total={foreignUnitsBodyLabel}):");
            var omittedForeignIds = new List<string>(8);
            foreach (var fa in prioritizedForeign)
            {
                if (foreignShown >= maxForeignShown)
                {
                    foreach (var skipped in ctx.BudgetPolicy.IsHighCapacity ? prioritizedForeign.Skip(foreignShown) : prioritizedForeign.Skip(foreignShown).Take(5))
                        omittedForeignIds.Add($"targetId={skipped.ArmyGuid}@({skipped.Column},{skipped.Row})");
                    break;
                }
                int observedInArmy = fa.Units != null ? fa.Units.Count : 0;
                int unitsShown = fa.Units != null ? Math.Min(fa.Units.Count, ctx.BudgetPolicy.ResolveMaxForeignUnitsShown(compactForeign)) : 0;
                string fUnits = string.Join(", ", (fa.Units ?? new List<UnitCompleteState>()).Take(unitsShown)
                    .Select(u => OfficialEnglishLocalization.ResolveOfficialTitle(u.DefinitionName, u.LocalizedName) ?? u.DefinitionName));
                if (fa.UnitsTotalCount >= 0 && fa.UnitsTotalCount > unitsShown)
                    fUnits += $" (+{fa.UnitsTotalCount - unitsShown} more)";
                else if (fa.UnitsTotalCount < 0 && observedInArmy > unitsShown)
                    fUnits += $" (+{observedInArmy - unitsShown} more observed)";
                string unitCountTag = fa.UnitsTotalCount > 0 || (fa.UnitsTotalCount == 0 && observedInArmy > 0)
                    ? $" (n={fa.UnitsTotalCount})"
                    : (observedInArmy > 0
                        ? (compactForeign ? $" (obs={observedInArmy}/?)" : $" (observed={observedInArmy}, total=unknown)")
                        : " (n=unknown)");
                string preflightTag = V065RenderFacts.FormatAttackPreflightTag(fa);
                string domainTag = !compactForeign && !string.IsNullOrWhiteSpace(fa.Domain) ? $", Domain=`{fa.Domain.Trim()}`" : string.Empty;
                string lockedTag = fa.IsLocked == true ? ", Locked=True" : string.Empty;
                string foreignLine = compactForeign
                    ? $"  - `targetId=\"{fa.ArmyGuid}\"` ({OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex)}) @ ({fa.Column},{fa.Row}) T#{fa.TerritoryIndex} | Str=`{ViewerUnitFacts.Measure(fa.CombatStrengthExact, fa.CombatStrength)}`, HP=`{ViewerUnitFacts.Number(fa.HealthRatio * 100f)}%`, [{fUnits}]{unitCountTag}{lockedTag}{EnginePanelInspector.ForeignBattleLink(view, fa)}{(preflightTag.Length > 0 ? $", {preflightTag}" : string.Empty)}"
                    : $"  - `targetId=\"{fa.ArmyGuid}\"` (Owner={OfficialEnglishLocalization.FormatEmpireActorLabel(view, fa.OwnerEmpireIndex)}) @ **({fa.Column},{fa.Row})** Terr#{fa.TerritoryIndex} | Str=`{ViewerUnitFacts.Measure(fa.CombatStrengthExact, fa.CombatStrength)}`, HP=`{ViewerUnitFacts.Number(fa.HealthRatio * 100f)}%`, Units=[{fUnits}]{unitCountTag}{domainTag}{lockedTag}{EnginePanelInspector.ForeignBattleLink(view, fa)}{(preflightTag.Length > 0 ? $", {preflightTag}" : string.Empty)}";
                int omittedTailReserve = 220;
                if (foreignShown >= minGuaranteedForeign && sb.Length + foreignLine.Length + omittedTailReserve > foreignMaxEnd)
                {
                    foreach (var skipped in ctx.BudgetPolicy.IsHighCapacity ? prioritizedForeign.Skip(foreignShown) : prioritizedForeign.Skip(foreignShown).Take(5))
                        omittedForeignIds.Add($"targetId={skipped.ArmyGuid}@({skipped.Column},{skipped.Row})");
                    break;
                }
                sb.AppendLine(foreignLine);
                foreignShown++;
            }
            if (foreignShown < prioritizedForeign.Count || foreignArmiesTotal > foreignShown)
            {
                int omittedForeign = Math.Max(foreignArmiesTotal, prioritizedForeign.Count) - foreignShown;
                if (omittedForeign > 0)
                {
                    if (omittedForeignIds.Count == 0 && foreignShown < prioritizedForeign.Count)
                    {
                        foreach (var skipped in ctx.BudgetPolicy.IsHighCapacity ? prioritizedForeign.Skip(foreignShown) : prioritizedForeign.Skip(foreignShown).Take(5))
                            omittedForeignIds.Add($"targetId={skipped.ArmyGuid}@({skipped.Column},{skipped.Row})");
                    }
                    string idTag = omittedForeignIds.Count > 0 ? $", omitted: {string.Join(", ", omittedForeignIds)}" : string.Empty;
                    sb.AppendLine($"  - *{V065RenderFacts.FormatOmittedSuffix(omittedForeign, foreignArmiesTotal, "visible foreign army(ies)", "map_hex / view_panel(tab=\"military\")")}{idTag}*");
                }
            }
        }

        if (view.Military.OwnArmies.Any(a => FieldOperationRules.HasAgent(a) || a.Units.Any(u => u.Operations != null)))
            sb.AppendLine("- For own agents, ranged support and ongoing operations open view_panel(tab=\"military\",targetId=\"operations\").");

        // Synchronize Spatial Orientation Index VisibleForeign (+N more) math with actual foreignShown rendered above.
        string spatialSummary = BuildCompactSpatialIndexForPrompt(view, foreignShown) + Environment.NewLine;
        sb.Insert(spatialInsertPos, spatialSummary);

        // Batch 3 (P7/P12) + R20: [L2.9] is split into an independently capped military/spatial chunk (top)
        // and a priority-ordered diplomacy/trade/proposals/minors chunk (bottom) where urgent items
        // (Surrender Terms, Pending Gifts, Pending Proposals, Demands, Congress, Active Grievances) are hoisted
        // ABOVE verbose MajorRelations dumps and omitted-relations / omitted-minors index lines are reserved
        // inside diplomacySubBudget so Independent Peoples & Surrender Terms are never silently tail-dropped.
        int diplomacyStart = sb.Length;

        var dip = view.Diplomacy;
        var dipHeaderSb = new StringBuilder(1024);
        if (MapPingPanel.Summary(view) is {Length:>0} pings) dipHeaderSb.AppendLine(pings);
        dipHeaderSb.AppendLine($"### Diplomacy, Trade, Grievances & Independent Peoples (`diplomacy`, `grievance`, `trade_buy`, `minor_action`, `send_message` | Wars=`{dip.NumberOfWars}`, Alliances=`{dip.NumberOfAlliances}`)");
        string participants = EnginePanelInspector.WarParticipation(view);
        if (participants.Length != 0) dipHeaderSb.AppendLine(participants);
        var reputation = EnginePanelInspector.ReputationLine(view, compact: true);
        if (reputation.Length > 0) dipHeaderSb.AppendLine(reputation);
        string liegeVassalLine = EnginePanelInspector.FormatLiegeVassalStatusLine(dip);
        if (!string.IsNullOrEmpty(liegeVassalLine))
            dipHeaderSb.AppendLine(liegeVassalLine);

        // 1) Urgent Diplomacy Block (hoisted ABOVE verbose MajorRelations action & trade dumps)
        var urgentSb = new StringBuilder(2048);
        var liveSurrenders = dip.SurrenderPropositions.Where(sp => sp != null &&
            DiplomaticViewerRules.CanReadSurrender(view.Meta.EmpireIndex, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status)).ToList();
        if (liveSurrenders.Count > 0)
        {
            if (liveSurrenders.Count > 1)
                urgentSb.AppendLine($"- **Multiple Surrender Slots (`{liveSurrenders.Count}` separate slots — distinct bilateral wars/drafts; do not merge totals)**");
            for (int si = 0; si < liveSurrenders.Count; si++)
            {
                var sp = liveSurrenders[si];
                int spPeer = sp.WinnerEmpireIndex == m.EmpireIndex ? sp.LoserEmpireIndex : sp.WinnerEmpireIndex;
                string slotTag = liveSurrenders.Count > 1
                    ? $"[Slot {si + 1}/{liveSurrenders.Count} vs E{spPeer}{(sp.EditorSlot != null ? $", EditorSlot={sp.EditorSlot}, ReceivesEdits={sp.ReceivesEdits?.ToString() ?? "unknown"}" : ", submitted")}] "
                    : string.Empty;
                urgentSb.AppendLine($"- **Active Surrender Terms (`surrender_terms`)**: {slotTag}{EnginePanelInspector.SurrenderIdentity(sp)}, WarScore=`{DiplomacyNumbers.Amount(sp.WinnerWarScoreExact,sp.WinnerWarScore,true)}`, DemandCost=`{DiplomacyNumbers.Amount(sp.OverallDemandCostExact,sp.OverallDemandCost)}`, IncludedDemandCost=`{DiplomacyNumbers.Amount(sp.IncludedDemandCostExact,sp.IncludedDemandCost)}`, TerritoriesCost=`{DiplomacyNumbers.Amount(sp.IncludedTerritoriesCostExact,sp.IncludedTerritoriesCost)}`, Included territories=`{sp.TerritoryTerms.Count(t=>t.Included)}` (call `view_panel(tab=\"diplomacy\")` to review terms)");
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
                    urgentSb.AppendLine("  " + SurrenderBalance.Explain(sp, view.Meta.EmpireIndex, view.Economy.MoneyStock, view.Economy.MoneyStockExact));
            }
        }

        // Pending Gifts (incoming/outgoing gift metadata)
        foreach (string giftLine in V065FollowupRenderFacts.BuildPendingGiftPromptLines(dip, view))
            urgentSb.AppendLine(giftLine);

        // Hoisted Pending Proposals (Agreement / Treaty / Consulate) across all known major relations
        var visibleRelations = new List<MajorDiplomaticRelationDto>(dip.MajorRelations.Count);
        foreach (var r in dip.MajorRelations)
        {
            if (r == null) continue;
            if (dip.GrievanceViewerEmpireIndex >= 0 &&
                (dip.GrievanceViewerEmpireIndex != view.Meta.EmpireIndex ||
                 !DiplomaticViewerRules.KnowsMajor(view.Meta, r.OtherEmpireIndex))) continue;
            visibleRelations.Add(r);

            if (r.PendingAgreementProposition != null &&
                EnginePanelInspector.IsActivePendingAgreementStatus(r.PendingAgreementProposition.Status))
            {
                var prop = r.PendingAgreementProposition;
                bool isCountered = string.Equals(prop.Status, "Countered", StringComparison.OrdinalIgnoreCase);
                bool viewerIsAgrSigner = prop.SignerEmpireIndex == m.EmpireIndex;
                string bribePart = $", {EnginePanelInspector.FormatPropositionMoneyClause(prop.Status, prop.Bribe, viewerIsAgrSigner, canCounter: !isCountered, exact: prop.BribeExact)}";
                if (prop.SignerEmpireIndex == m.EmpireIndex)
                {
                    string respActs = EnginePanelInspector.ProposalReplyHint(view.Meta.EmpireIndex, r, treaty: false);
                    string tag = isCountered ? "COUNTERED AGREEMENT PROPOSAL" : "INCOMING AGREEMENT PROPOSAL";
                    string verb = isCountered ? "countered" : "proposed";
                    urgentSb.AppendLine($"- **[{tag}]** (Same-Turn Mandatory) Empire #{r.OtherEmpireIndex} {verb} `{prop.Category}` (`Status={prop.Status}`{bribePart}) => {respActs}{PendingAgreementLevel.Hint(view,r)}");
                }
                else if (prop.InitiatorEmpireIndex == m.EmpireIndex)
                {
                    urgentSb.AppendLine($"- **[OUTBOUND AGREEMENT PROPOSAL]** You proposed `{prop.Category}` (`Status={prop.Status}`{bribePart}, awaiting Empire #{prop.SignerEmpireIndex}'s same-turn response before Turn End; does NOT block your `end_turn`).");
                }
                else
                {
                    urgentSb.AppendLine($"- **[AGREEMENT PROPOSAL — Respondability=unknown/unlinked]** `{prop.Category}` (`Status={prop.Status}`, Initiator={SurrenderBalance.FormatEmpireSeat(prop.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(prop.SignerEmpireIndex)}{bribePart} — does not match your seat; refresh diplomacy panel).");
                }
            }
            if (r.PendingTreatyPropositions != null && r.PendingTreatyPropositions.Count > 0)
            {
                foreach (var tp in r.PendingTreatyPropositions)
                {
                    bool incomingTreaty = tp.SignerEmpireIndex == m.EmpireIndex;
                    string tTerms = EnginePanelInspector.FormatTreatyTermsSummary(tp.TreatyType, tp.Bribe, tp.PropositionStatus, incomingTreaty, tp.BribeExact);
                    string legalActs = EnginePanelInspector.ProposalReplyHint(view.Meta.EmpireIndex, r, treaty: true);
                    string tLine = incomingTreaty
                        ? $"- **[INCOMING TREATY PROPOSITION — Same-Turn Mandatory]** `{tp.TreatyType}` (`Status=`{tp.PropositionStatus}``, From E{tp.InitiatorEmpireIndex}, Proposed T{tp.TurnProposed} | {tTerms}) => {legalActs}"
                        : (tp.InitiatorEmpireIndex == m.EmpireIndex && tp.SignerEmpireIndex >= 0
                            ? $"- **[OUTBOUND TREATY PROPOSITION]** You proposed `{tp.TreatyType}` (`Status=`{tp.PropositionStatus}``, awaiting Empire #{tp.SignerEmpireIndex}'s same-turn response; does NOT block your `end_turn` | {tTerms})."
                            : $"- **[TREATY PROPOSITION — Respondability=unknown/unlinked]** `{tp.TreatyType}` (`Status=`{tp.PropositionStatus}``, Initiator={SurrenderBalance.FormatEmpireSeat(tp.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(tp.SignerEmpireIndex)} | {tTerms} — refresh diplomacy panel).");
                    urgentSb.AppendLine(tLine);
                }
            }
            if (!LiveSocietyReadout.Current(view) && (r.PendingTreatyPropositions == null || r.PendingTreatyPropositions.Count == 0) &&
                (EnginePanelInspector.CanAnswerProposal(view.Meta.EmpireIndex, r, "SignTreaty") ||
                 EnginePanelInspector.CanAnswerProposal(view.Meta.EmpireIndex, r, "IgnoreTreaty")))
            {
                string treatyKey = string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase) ? "EndWar" : "Alliance";
                string tKind = treatyKey == "EndWar" ? "End-War Peace Treaty" : "Alliance Treaty";
                string tTerms = EnginePanelInspector.FormatTreatyTermsSummary(treatyKey, 0f, "Proposed", viewerIsSigner: true);
                string tActs = EnginePanelInspector.ProposalReplyHint(view.Meta.EmpireIndex, r, treaty: true);
                urgentSb.AppendLine($"- **[INCOMING TREATY PROPOSAL — Same-Turn Mandatory]** Empire #{r.OtherEmpireIndex} has a pending **{tKind}** (ProposalType=unconfirmed; native list empty) ({tTerms}) => {tActs}");
            }
            string consulate = EnginePanelInspector.ConsulateProposalLine(view, r);
            if (consulate.Length > 0) urgentSb.AppendLine("- " + consulate);
        }

        // Demands, International Congress, Active Grievances
        var demandRows = EnginePanelInspector.ViewerDemandRows(view).ToList();
        if (demandRows.Count > 0)
        {
            string dmStr = string.Join("; ", demandRows.Select(d =>
                EnginePanelInspector.FormatActiveDemandSummaryLine(view, d, panelFormat: false)));
            urgentSb.AppendLine($"- **Demand terms and status**: {dmStr}");
        }
        CongressPanel.Append(urgentSb, view, true);
        var ownGrievances = dip.Grievances
            .Where(g => DiplomaticViewerRules.CanReadGrievance(view, g) &&
                        g.Renounced != true &&
                        !string.Equals(g.Status, "Renounced", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (ownGrievances.Count > 0)
        {
            string grStr = string.Join("; ", ownGrievances.Select(g =>
            {
                string lockSuffix = g.AggrievedEmpireIndex == m.EmpireIndex &&
                                    string.Equals(g.Status, "Active", StringComparison.OrdinalIgnoreCase) &&
                                    !ActionAvailabilityEvaluator.IsGrievanceActionableNow(view, g, out string gBlk, out _)
                    ? $", **LOCKED=`{gBlk}`**"
                    : string.Empty;
                return $"grievanceId={g.Index} (HeldBy=E{g.AggrievedEmpireIndex} vs Offender=E{g.OffenderEmpireIndex}, `{g.GrievanceType}`, Status=`{g.Status}`, {EnginePanelInspector.FormatGrievanceOrDemandGainSummary(g.TargetGainType, g.TargetGainParamName, g.TargetTerritoryIndex, g.MoneyValue, view, moneyValueExact: g.MoneyValueExact)}, {EnginePanelInspector.GrievanceTiming(g)}{lockSuffix})";
            }));
            urgentSb.AppendLine($"- **Active Grievances (`grievance`)**: {grStr}");
        }

        // 2) Met Major Empires blocks (prioritize War/Crisis/Vassal empires; fold unbought trade offers when >= 3)
        var orderedRelations = OrderMajorRelationsForPrompt(view, dip, visibleRelations, liveSurrenders);
        bool tradePricingLegendRendered = false;
        bool foldUnboughtTradeToCount = dip.MajorRelations.Count >= 3;
        bool compactDipOptions = orderedRelations.Count >= 2 || v.Level >= 1;
        var relationBlocks = new List<(string Block, string CompactBlock, string IndexEntry)>(orderedRelations.Count);
        foreach (var r in orderedRelations)
        {
            var rSb = new StringBuilder(768);
            string rName = OfficialEnglishLocalization.ToPureEnglishName(r.OtherEmpireName, $"Empire_{r.OtherEmpireIndex}");
            string rCult = OfficialEnglishLocalization.FormatDefinitionLabel(null, r.OtherFactionName);
            string warScoreMeaningTag = EnginePanelInspector.WarScoreLabel(r);
            string warSupportDetailTag = EnginePanelInspector.FormatWarSupportCompactTag(r);
            string permissions = EnginePanelInspector.FormatEmbassyAccess(view, r, compact: true);
            if (permissions.Length > 0) warSupportDetailTag += ", " + permissions;
            string liegeVassalTag = EnginePanelInspector.FormatLiegeVassalRelationTag(dip, r.OtherEmpireIndex);
            string leverageTag = dip.ExpansionActive == false
                ? string.Empty
                : $", Leverage=`{ConsulateChoice.LeverageStock(r)?.ToString() ?? "unknown"}`";
            rSb.AppendLine($"- **Empire #{r.OtherEmpireIndex} `{rName}`** ({rCult}, Era {r.OtherEraIndex?.ToString() ?? "Unknown"}){EnginePanelInspector.PeerLifeLabel(view,r)} | Contact=`{EnginePanelInspector.ContactLabel(r)}`{EnginePanelInspector.ContactNote(r)}, State=`{r.DiplomaticState}`, IsAtWar=`{r.IsAtWar?.ToString() ?? "Unknown"}`{(r.TurnWhenStateBegun is int since && since>=0 ? $" (since T{since})" : "")} | WarSupport: **Mine=`{DiplomacyNumbers.Support(r.MyWarSupport)}` / Theirs=`{EnginePanelInspector.OtherSupport(r)}`** (WarScore=`{EnginePanelInspector.CurrentWarScore(r)}`{warScoreMeaningTag}{leverageTag}{warSupportDetailTag}) | ActiveTreaties=`[{r.ActiveAgreements}]`{liegeVassalTag}");
            string conflict = EnginePanelInspector.ConflictLine(view,r,false);
            if (conflict.Length>0) rSb.AppendLine(conflict);
            var badges = EnginePanelInspector.ReputationLine(view,r,compact:true);
            if (badges.Length>0) rSb.AppendLine("  "+badges);
            string embassyOptions = V065FollowupRenderFacts.FormatDiplomacyEmbassyOptionsForCapacity(r, verbose: false, view, highCapacity: ctx.BudgetPolicy.IsHighCapacity);
            if (dip.ExpansionActive == false)
            {
                string baseOptions = FilterEmbassyOptionsWithoutExpansion(embassyOptions);
                if (baseOptions.Length > 0)
                    rSb.AppendLine($"  - **Embassy Bribe / Grievance Options** (check current proposals for payment terms): {baseOptions}");
            }
            else if (embassyOptions.Length > 0)
            {
                rSb.AppendLine($"  - **Embassy Leverage / Bribe / Grievance Options** (`consulate_action(op=\"leverage\")` | check current proposals for payment terms): {embassyOptions}");
            }

            foreach (string demandLine in EnginePanelInspector.FormatPerEmpireDemandsLines(view, r, "  - ", compact: true))
                rSb.AppendLine(demandLine);

            var availDipActs = r.AvailableActions
                .Where(a => ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, r, a))
                .ToList();
            if (GiftOfferRules.CanReview(view,r))
                rSb.AppendLine(r.GiftDraft.CancelOnly?"  - Private gift draft requires cancellation with CancelGift.":
                    "  - Private gift draft open. Inspect diplomacy before SetGiftAmount, SetGiftEntity, CancelGift or ProposeGift.");
            else if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) && GiftOfferRules.CanStart(view,r))
                rSb.AppendLine("  - OpenGift available (Money/Influence <= 16777.216 or own City/Camp/Army; 3-step: OpenGift -> SetGiftAmount/SetGiftEntity -> ProposeGift; details in diplomacy panel).");
            else if (GiftOfferRules.CanStart(view, r))
                rSb.AppendLine("  - ProposeGift available. For recipient-specific giftEntityId options see view_panel(tab='diplomacy').");
            if (availDipActs.Count > 0)
            {
                bool useCompactActs = compactDipOptions || availDipActs.Count >= 4;
                string actsStr = string.Join("; ", availDipActs.Select(a =>
                {
                    string fxHint = EnginePanelInspector.CurrentAgreementHint(view, r, a.Action, compact: useCompactActs);
                    string moneyClause = EnginePanelInspector.FormatDiplomaticMoneyClause(a, r, quoted: true, view: view);
                    string destTag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(a, compact: useCompactActs);
                    bool displayAfford = a.CanAfford &&
                        !(DiplomacyNumbers.Read(a.InfluenceCostExact, a.InfluenceCost) is decimal ic && ic > 0m &&
                          DiplomacyNumbers.Read(view.Economy?.InfluenceStockExact, view.Economy?.InfluenceStock) is decimal stk && stk < ic);
                    if (useCompactActs)
                    {
                        string infStr = DiplomacyNumbers.Amount(a.InfluenceCostExact, a.InfluenceCost);
                        string wsStr = EnginePanelInspector.DiplomaticSupport(a);
                        string wsPart = wsStr != "0" && wsStr != "unknown" ? $",MyWS=`{wsStr}`" : string.Empty;
                        return $"`{a.Action}`({moneyClause}Inf=`{infStr}`{wsPart},CanAfford=`{displayAfford}`{destTag}{fxHint})";
                    }
                    return $"`{a.Action}`({moneyClause}Inf=`{DiplomacyNumbers.Amount(a.InfluenceCostExact, a.InfluenceCost)}`,MyWS=`{EnginePanelInspector.DiplomaticSupport(a)}`,CanAfford=`{displayAfford}`{destTag}{fxHint})";
                }));
                rSb.AppendLine($"  - Actionable `diplomacy` Options: {actsStr}");
            }

            string forceSurrenderPromptLine = EnginePanelInspector.FormatBridgeV063ForceSurrenderStatusLine(view, r, "  - ");
            if (forceSurrenderPromptLine.Length > 0)
                rSb.AppendLine(forceSurrenderPromptLine);

            bool blockedByOwnDemand = r.AvailableActions.Any(a =>
                a.Action.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) &&
                !a.IsAvailable &&
                a.FailureFlags.Contains("OwnerHasDemand", StringComparison.OrdinalIgnoreCase));
            bool blockedByTheirDemand = EnginePanelInspector.HasIncomingProposalLock(r);
            if ((blockedByOwnDemand || blockedByTheirDemand) && EnginePanelInspector.IsRelationAtWar(r))
            {
                string freezeCode = blockedByOwnDemand ? "GrievanceLockedAtWar" : "WrongDiplomaticAction";
                rSb.AppendLine($"  - *Wartime Demand Freeze (`{freezeCode}`)*: Pending demand(s) with E{r.OtherEmpireIndex} are frozen while AT WAR (`WrongDiplomaticAction`); resolve via War Score & `surrender_terms` or `ProposeEndWarTreaty`.");
            }
            else
            {
                if (blockedByOwnDemand)
                {
                    bool canWithdraw = r.AvailableActions.Any(a =>
                        EnginePanelInspector.IsDemandActionReady(r, a) && a.Action.Equals("WithdrawDemands", StringComparison.OrdinalIgnoreCase));
                    string withdrawNote = canWithdraw
                        ? $" (`WithdrawDemands` available to clear)"
                        : " (`WithdrawDemands` unavailable)";
                    rSb.AppendLine($"  - *Treaty Lock (`OwnerHasDemand`)*: Normal proposals locked while your Demand against E{r.OtherEmpireIndex} stands{withdrawNote}.");
                }
                if (blockedByTheirDemand)
                {
                    var state = EnginePanelInspector.InspectIncomingDemandResponseState(r);
                    if (state.IsAlreadyRefused && !state.CanRefuse)
                        rSb.AppendLine($"  - *Treaty Lock (`PendingDemand` — Already Refused)*: E{r.OtherEmpireIndex} retains its claim; refusal does NOT clear `OtherHasDemand`.");
                    else
                        rSb.AppendLine($"  - *Treaty Lock (`PendingDemand`)*: E{r.OtherEmpireIndex} holds a demand blocking proposals (`OtherHasDemand`)." +
                            (state.CanRefuse ? " `RefuseDemands` declines without clearing `OtherHasDemand`." : string.Empty));
                }
            }

            if (r.ExternalTrade != null)
            {
                var et = r.ExternalTrade;
                bool tradePurchasePossible =
                    !string.Equals(et.RoadStatus, "Suspended", StringComparison.OrdinalIgnoreCase) &&
                    (et.IsLuxuryTradeAllowed || et.IsStrategicTradeAllowed);
                string offersShort;
                string pricingLegend;
                if (foldUnboughtTradeToCount)
                {
                    var boughtOffers = et.Offers.Where(o => o.PurchasedCount > 0).ToList();
                    int unboughtCount = et.Offers.Count - boughtOffers.Count;
                    var parts = new List<string>(boughtOffers.Count + 1);
                    foreach (var o in boughtOffers)
                    {
                        string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.LocalizedName;
                        parts.Add($"{rTitle}({o.ResourceType}): Avail={o.AvailableCount}, **Bought={o.PurchasedCount}**{TradeReceiptSummary(o)}, OneTimePrice={DiplomacyNumbers.UnitPrice(o)} [{TradeOfferTerms(view,r.OtherEmpireIndex,et,o)}]");
                    }
                    if (unboughtCount > 0)
                        parts.Add($"UnboughtOffers=`{unboughtCount}` (inspect `view_panel(tab=\"diplomacy\", targetId=\"{r.OtherEmpireIndex}\")`)");
                    offersShort = parts.Count > 0 ? string.Join("; ", parts) : "None";
                    if (et.Offers.Count > 0 && tradePurchasePossible && !tradePricingLegendRendered)
                    {
                        pricingLegend = " | _OneTimePrice=instant per-copy fee. CurrentUpkeep=partner link upkeep per turn. Bought and Received can differ. To buy one resource choose op=buy and a new TOTAL count or buyAllAffordable=true. Open `view_panel(tab=\"diplomacy\")` for `ForecastLinkUpkeep`._";
                        tradePricingLegendRendered = true;
                    }
                    else
                    {
                        pricingLegend = string.Empty;
                    }
                }
                else
                {
                    bool compactTrade = et.Offers.Count > 12 || v.Level >= 2;
                    if (compactTrade)
                    {
                        bool showLegend = et.Offers.Count > 0 && tradePurchasePossible && !tradePricingLegendRendered;
                        offersShort = BuildCompactTradeOffersSummary(
                            view,r.OtherEmpireIndex,et,
                            includePricingLegend: showLegend,
                            maxBoughtRows: ctx.BudgetPolicy.ResolveTradeOfferSummaryLimits(compact: true).MaxBought,
                            maxUnboughtRows: ctx.BudgetPolicy.ResolveTradeOfferSummaryLimits(compact: true).MaxUnbought);
                        if (showLegend)
                            tradePricingLegendRendered = true;
                        pricingLegend = string.Empty;
                    }
                    else
                    {
                        if (et.Offers.Count > 0)
                        {
                            var boughtOffers = et.Offers.Where(o => o.PurchasedCount > 0).ToList();
                            var unboughtOffers = et.Offers.Where(o => o.PurchasedCount <= 0).Take(ctx.BudgetPolicy.ResolveMaxTradeUnboughtShown()).ToList();
                            var shownOffers = boughtOffers.Concat(unboughtOffers).ToList();
                            int omittedCount = Math.Max(0, et.Offers.Count - shownOffers.Count);
                            offersShort = string.Join("; ", shownOffers.Select(o =>
                            {
                                string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.LocalizedName;
                                string boughtTag = o.PurchasedCount > 0 ? $"**Bought={o.PurchasedCount}**" : "Bought=0";
                                boughtTag += TradeReceiptSummary(o);
                                return $"{rTitle}({o.ResourceType}): Avail={o.AvailableCount}, {boughtTag}, OneTimePrice={DiplomacyNumbers.UnitPrice(o)} [{TradeOfferTerms(view,r.OtherEmpireIndex,et,o)}]";
                            }));
                            if (omittedCount > 0)
                                offersShort += $"; ... (+{omittedCount} more — inspect `view_panel(tab=\"diplomacy\")`)";
                        }
                        else
                        {
                            offersShort = "None";
                        }
                        if (et.Offers.Count > 0 && tradePurchasePossible && !tradePricingLegendRendered)
                        {
                            pricingLegend = " | _OneTimePrice=instant per-copy fee. CurrentUpkeep=partner link upkeep per turn. Bought and Received can differ. To buy one resource choose op=buy and a new TOTAL count or buyAllAffordable=true. Open `view_panel(tab=\"diplomacy\")` for `ForecastLinkUpkeep`._";
                            tradePricingLegendRendered = true;
                        }
                        else
                        {
                            pricingLegend = string.Empty;
                        }
                    }
                }
                int sold = et.Offers.Sum(o => o.OtherPurchasedCount);
                int shared = et.Offers.Sum(o => o.SharedCount);
                string outbound = sold > 0 || shared > 0
                    ? $", SoldLicenses={sold}, Shared={shared} [view_panel(tab=\"trade\", targetId=\"{r.OtherEmpireIndex}\")]"
                    : "";
                string upkeepPart = LiveSocietyReadout.Current(view)
                    ? $", CurrentUpkeep=`{DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact,et.CurrentUpkeep))}`"
                    : et.CurrentUpkeep > 0.05f ? $", CurrentUpkeep=`-{et.CurrentUpkeep:0.0}/t`" : string.Empty;
                rSb.AppendLine($"  - External Trade (`trade_buy` | Road=`{et.RoadStatus}`, LinkFlags=`{et.TradeFailureFlags}`, LuxAllowed=`{et.IsLuxuryTradeAllowed}`, StratAllowed=`{et.IsStrategicTradeAllowed}`{upkeepPart}{outbound}{pricingLegend}): {offersShort}");
            }
            else if (!LiveSocietyReadout.Current(view) && r.TradeResourcesSummary is { Count: > 0 })
            {
                rSb.AppendLine($"  - Buyable Trade Licenses (`trade_buy`): {string.Join("; ", r.TradeResourcesSummary)}");
            }
            if (r.ConsulateAgreements.Count > 0 && (!LiveSocietyReadout.Current(view) ||
                ConsulateChoice.ScopedAgreements(view.Meta,r,view.Diplomacy.ExpansionActive)))
            {
                rSb.AppendLine($"  - Consulate Agreements (`consulate_action`): {string.Join(", ", r.ConsulateAgreements.Select(ca => $"{ca.AgreementType}[{ca.State}]"))}");
            }

            var cSb = new StringBuilder(384);
            string warScoreTag = EnginePanelInspector.IsRelationAtWar(r) ? $", WarScore=`{EnginePanelInspector.CurrentWarScore(r)}`" : string.Empty;
            cSb.AppendLine($"- **Empire #{r.OtherEmpireIndex} `{rName}`** ({rCult}, Era {r.OtherEraIndex?.ToString() ?? "Unknown"}){EnginePanelInspector.PeerLifeLabel(view,r)} | State=`{r.DiplomaticState}`{(r.IsAtWar == true ? " [WAR]" : "")} | WS=`{DiplomacyNumbers.Support(r.MyWarSupport)}/{EnginePanelInspector.OtherSupport(r)}`{warScoreTag} | Treaties=`[{r.ActiveAgreements}]`{liegeVassalTag}");
            if ((blockedByOwnDemand || blockedByTheirDemand) && EnginePanelInspector.IsRelationAtWar(r))
            {
                string freezeCode = blockedByOwnDemand ? "GrievanceLockedAtWar" : "WrongDiplomaticAction";
                cSb.AppendLine($"  - *Wartime Demand Freeze (`{freezeCode}`)*: demands frozen at war; resolve via `surrender_terms` / `ProposeEndWarTreaty`.");
            }
            else
            {
                if (blockedByOwnDemand)
                    cSb.AppendLine($"  - *Treaty Lock (`OwnerHasDemand`)*: own Demand blocks proposals (`WithdrawDemands` to clear).");
                if (blockedByTheirDemand)
                {
                    var st = EnginePanelInspector.InspectIncomingDemandResponseState(r);
                    cSb.AppendLine(st.IsAlreadyRefused && !st.CanRefuse
                        ? $"  - *Treaty Lock (`PendingDemand` — Already Refused)*: refusal does NOT clear `OtherHasDemand`."
                        : $"  - *Treaty Lock (`PendingDemand`)*: E{r.OtherEmpireIndex} holds demand (`OtherHasDemand`).{(st.CanRefuse ? " `RefuseDemands` declines without clearing `OtherHasDemand`." : "")}");
                }
            }
            if (availDipActs.Count > 0)
            {
                string cActs = string.Join(", ", availDipActs.Select(a =>
                {
                    string infStr = DiplomacyNumbers.Amount(a.InfluenceCostExact, a.InfluenceCost);
                    string costBit = infStr != "0" && infStr != "unknown" ? $"(Inf={infStr})" : string.Empty;
                    return $"`{a.Action}`{costBit}";
                }));
                cSb.AppendLine($"  - Actionable: {cActs}");
            }
            if (r.ExternalTrade != null)
            {
                var et = r.ExternalTrade;
                var boughtList = et.Offers.Where(o => o.PurchasedCount > 0).ToList();
                int unbought = et.Offers.Count - boughtList.Count;
                var tParts = new List<string>(5);
                if (boughtList.Count > 0)
                {
                    int maxBoughtInline = ctx.BudgetPolicy.ResolveTradeOfferSummaryLimits(compact: false).MaxBought;
                    string bStr = string.Join(", ", boughtList.Take(maxBoughtInline).Select(o =>
                        $"{OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.LocalizedName}({o.ResourceType})x{o.PurchasedCount}"));
                    if (boughtList.Count > maxBoughtInline) bStr += $", +{boughtList.Count - maxBoughtInline} more";
                    tParts.Add($"Bought=[{bStr}]");
                }
                if (unbought > 0) tParts.Add($"UnboughtOffers=`{unbought}`");
                string upkeepCompact = LiveSocietyReadout.Current(view)
                    ? DiplomacyNumbers.Forecast(DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact, et.CurrentUpkeep))
                    : (et.CurrentUpkeep > 0.05f ? $"-{et.CurrentUpkeep:0.0}/t" : "0/t");
                string detailPart = tParts.Count > 0 ? ": " + string.Join("; ", tParts) : "";
                cSb.AppendLine($"  - Trade (Road=`{et.RoadStatus}`, Lux=`{et.IsLuxuryTradeAllowed}`, Strat=`{et.IsStrategicTradeAllowed}`, Upkeep=`{upkeepCompact}`){detailPart}");
            }

            string relIndex = $"E{r.OtherEmpireIndex} `{rName}`({r.DiplomaticState}, WS={DiplomacyNumbers.Support(r.MyWarSupport)}/{EnginePanelInspector.OtherSupport(r)})";
            relationBlocks.Add((rSb.ToString().TrimEnd(), cSb.ToString().TrimEnd(), relIndex));
        }

        string unmetMajorLine = EnginePanelInspector.FormatVisibleUnmetMajorEmpiresLine(view);

        // 3) Independent Peoples blocks (with guaranteed omitted-minors index inside diplomacySubBudget)
        var minorCampLines = new List<string>();
        var minorBlocks = new List<(string Line, string IndexEntry)>(dip.KnownMinorFactions.Count);
        if (dip.KnownMinorFactions.Count > 0)
        {
            foreach (var ask in dip.KnownMinorFactions.SelectMany(mf => mf.CampRequests))
                if (MinorArmyRules.Choices(view, ask).Count > 0)
                    minorCampLines.Add($"  - Camp requested by minorId={ask.MinorEmpireIndex}, armyId={ask.ArmyGuid}. Check the diplomacy panel before transferring a camp.");
            int maxMinorFactions = ctx.BudgetPolicy.ResolveMaxMinorFactionsShown(v.Level, dip.KnownMinorFactions.Count);
            for (int mi = 0; mi < dip.KnownMinorFactions.Count; mi++)
            {
                var mf = dip.KnownMinorFactions[mi];
                string mName = EnginePanelInspector.FormatMinorNameTrimmed(mf);
                string line = FormatMinorPromptLine(mf, mName, ctx.BudgetPolicy.IsHighCapacity);
                string minorIdx = $"minorId={mf.MinorEmpireIndex} {mName}({mf.Status}, Stock={DiplomacyNumbers.Amount(mf.MyPatronageStockExact, mf.MyPatronageStock, true)})";
                minorBlocks.Add((mi < maxMinorFactions ? line : string.Empty, minorIdx));
            }
        }

        // Assemble diplomacyChunk strictly inside diplomacySubBudget:
        // Header + Urgent block first -> Met Major Empires (reserving room for omitted-relations & minors index) -> Independent Peoples.
        var dipSb = new StringBuilder(diplomacySubBudget + 256);
        dipSb.Append(dipHeaderSb);
        if (urgentSb.Length > 0)
            dipSb.Append(urgentSb);

        // Reserve guaranteed space for Independent Peoples index line so verbose MajorRelations can NEVER drop all Minors.
        string allMinorsIndexFallback = minorBlocks.Count > 0
            ? $"- **Known Independent Peoples (`{minorBlocks.Count}` — `view_panel(tab=\"diplomacy\")`)**: {string.Join("; ", minorBlocks.Select(x => x.IndexEntry))}"
            : string.Empty;
        int reservedMinorsFloor = allMinorsIndexFallback.Length > 0
            ? Math.Min(allMinorsIndexFallback.Length + 4, Math.Max(180, diplomacySubBudget / 5))
            : 0;

        if (dip.MajorRelations.Count == 0)
        {
            dipSb.AppendLine("- **Met Major Empires**: None met yet.");
        }
        else if (relationBlocks.Count > 0)
        {
            int omittedRelStart = relationBlocks.Count;
            for (int i = 0; i < relationBlocks.Count; i++)
            {
                int remRels = relationBlocks.Count - (i + 1);
                int reservedCompactRemaining = 0;
                int reservedRelIndex = 0;
                if (remRels > 0)
                {
                    reservedRelIndex = 100;
                    for (int j = i + 1; j < relationBlocks.Count; j++)
                    {
                        reservedCompactRemaining += relationBlocks[j].CompactBlock.Length + 2;
                        reservedRelIndex += relationBlocks[j].IndexEntry.Length + 2;
                    }
                }
                if (dipSb.Length + relationBlocks[i].Block.Length + 2 + reservedCompactRemaining + reservedMinorsFloor <= diplomacySubBudget)
                {
                    dipSb.AppendLine(relationBlocks[i].Block);
                }
                else if (dipSb.Length + relationBlocks[i].CompactBlock.Length + 2 + Math.Min(reservedCompactRemaining, reservedRelIndex) + reservedMinorsFloor <= diplomacySubBudget)
                {
                    dipSb.AppendLine(relationBlocks[i].CompactBlock);
                }
                else
                {
                    omittedRelStart = i;
                    break;
                }
            }
            if (omittedRelStart < relationBlocks.Count)
            {
                int omittedCount = relationBlocks.Count - omittedRelStart;
                string omittedRels = string.Join("; ", relationBlocks.Skip(omittedRelStart).Select(x => x.IndexEntry));
                dipSb.AppendLine($"- **Omitted contacts (`{omittedCount}` — check `view_panel(tab=\"diplomacy\")`)**: {omittedRels}");
            }
        }

        if (!string.IsNullOrEmpty(unmetMajorLine) &&
            dipSb.Length + unmetMajorLine.Length + 2 + reservedMinorsFloor <= diplomacySubBudget)
        {
            dipSb.AppendLine(unmetMajorLine);
        }

        if (minorBlocks.Count > 0)
        {
            const string minorSectionHeader = "- **Known Independent Peoples (`minor_action`)**:";
            int firstReservedMinorIdx = 0;
            if (minorBlocks.Count > 1)
            {
                firstReservedMinorIdx = 95;
                for (int j = 1; j < minorBlocks.Count; j++)
                    firstReservedMinorIdx += minorBlocks[j].IndexEntry.Length + 2;
            }
            int headerAndFirstMinor = minorSectionHeader.Length + 2 +
                (minorCampLines.Count > 0 ? minorCampLines.Sum(l => l.Length + 2) : 0) +
                (minorBlocks[0].Line.Length > 0 ? minorBlocks[0].Line.Length + 2 : 0) +
                firstReservedMinorIdx;
            if (minorBlocks[0].Line.Length > 0 && dipSb.Length + headerAndFirstMinor <= diplomacySubBudget)
            {
                dipSb.AppendLine(minorSectionHeader);
                foreach (string campLine in minorCampLines)
                {
                    if (dipSb.Length + campLine.Length + 2 <= diplomacySubBudget)
                        dipSb.AppendLine(campLine);
                }
                int omittedMinorStart = minorBlocks.Count;
                for (int i = 0; i < minorBlocks.Count; i++)
                {
                    if (minorBlocks[i].Line.Length == 0)
                    {
                        omittedMinorStart = i;
                        break;
                    }
                    int remMinors = minorBlocks.Count - (i + 1);
                    int reservedMinorIdx = 0;
                    if (remMinors > 0)
                    {
                        reservedMinorIdx = 95;
                        for (int j = i + 1; j < minorBlocks.Count; j++)
                            reservedMinorIdx += minorBlocks[j].IndexEntry.Length + 2;
                    }
                    if (dipSb.Length + minorBlocks[i].Line.Length + 2 + reservedMinorIdx > diplomacySubBudget)
                    {
                        omittedMinorStart = i;
                        break;
                    }
                    dipSb.AppendLine(minorBlocks[i].Line);
                }
                if (omittedMinorStart < minorBlocks.Count)
                {
                    int omittedCount = minorBlocks.Count - omittedMinorStart;
                    string omittedMinorStr = string.Join("; ", minorBlocks.Skip(omittedMinorStart).Select(x => x.IndexEntry));
                    dipSb.AppendLine($"  - *Omitted Independent Peoples (+{omittedCount} — full list: `view_panel(tab=\"diplomacy\")`)*: {omittedMinorStr}");
                }
            }
            else
            {
                // Guaranteed compact 1-line Independent Peoples index so Minors are NEVER silently tail-dropped.
                dipSb.AppendLine(allMinorsIndexFallback);
            }
        }

        sb.Append(dipSb.ToString().TrimEnd());
        string sectionText = sb.ToString();
        // Reserve separate budgets so military guidance cannot displace diplomacy.
        string militaryChunk = CapTextAtLineBoundary(sectionText[..diplomacyStart].TrimEnd(),
            militarySubBudget, "view_panel(tab=\"military\") / map_atlas / map_hex");
        militaryChunk = FitMilitaryRoutes(view, militaryChunk, militarySubBudget, routeChecks, atGoalChecks);
        string diplomacyChunk = CapTextAtLineBoundary(sectionText[diplomacyStart..].TrimEnd(),
            diplomacySubBudget, "view_panel(tab=\"diplomacy\")");
        return (militaryChunk + "\n" + DiplomaticTargets.WithPartialContactNote(view,visibleRelations,diplomacyChunk,diplomacySubBudget)).TrimEnd();
    }
}
