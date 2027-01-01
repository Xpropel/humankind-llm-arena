using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 2 (P0-B) panel helpers: renders the DTO truth extracted by the Bridge (siege full fields,
/// army upgrade/heal legality, 13 city_admin op summaries, per-deposit develop diagnostics,
/// construction legality / true placement counts, wonder lifecycle/cost/Fame/progress/claim pre-check,
/// shared-project progress/participants, national projects, end-game rules).
/// <para>
/// Hard rules honoured here:
/// <list type="bullet">
/// <item>NO heuristic values: the old hardcoded <c>+100</c> wonder Fame, the Era-based Industry cost
/// table and the name-&gt;terrain placement guesses are gone. Unknown DTO values render as
/// <c>Unknown</c> instead of a fabricated number.</item>
/// <item>Foreign rows stay Fog-of-War safe: foreign shared constructions never show progress or
/// participants, third-party sieges only show the public summary fields, and final end-game rankings
/// only appear once the engine actually reached <c>EndGame</c>.</item>
/// <item>Existing (Batch 1) rendering text is preserved: every new line/tag is conditional on the new
/// DTO fields being populated, so legacy / archived views keep their historical output.</item>
/// </list>
/// </para>
/// </summary>
public static partial class EnginePanelInspector
{
    // =====================================================================================
    // Small shared formatting utilities
    // =====================================================================================

    private static bool HasEngineFlagText(string? flags)
    {
        return !string.IsNullOrWhiteSpace(flags)
            && !flags.Trim().Equals("None", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatActor(EmpireCompleteHumanView? view, int empireIndex)
    {
        if (empireIndex < 0) return "Unknown";
        if (view == null) return $"E{empireIndex}";
        try { return OfficialEnglishLocalization.FormatEmpireActorLabel(view, empireIndex); }
        catch { return $"E{empireIndex}"; }
    }

    private static string FormatCoord(int worldWidth, int tileIndex, int column, int row)
    {
        if (column >= 0 && row >= 0) return $"({column},{row})";
        if (tileIndex >= 0 && worldWidth > 0) return $"({tileIndex % worldWidth},{tileIndex / worldWidth})";
        return "(unknown)";
    }

    private static string TrimForPanel(string? text, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string trimmed = text.Trim();
        return trimmed.Length <= maxChars ? trimmed : trimmed.Substring(0, Math.Max(0, maxChars - 1)) + "…";
    }

    // =====================================================================================
    // Bridge capability gate (engine-truth vs legacy/heuristic degradation)
    // =====================================================================================

    /// <summary>
    /// True when the attached Bridge populates the Batch 2 wonder/EWC engine fields (Bridge &gt;= 0.6.1).
    /// On a legacy bridge / archived human_view the new DTO fields are all at their fail-closed defaults:
    /// the panel then keeps the historical Batch 1 heuristic wording (the recon-documented degradation
    /// gate) instead of printing "Unknown" everywhere. New bridge = engine truth only (no heuristics).
    /// </summary>
    public static bool SupportsWonderEngineFields(EmpireCompleteHumanView? view)
    {
        if (view == null) return false;
        string bridgeVersion = view.Meta?.BridgeVersion?.Trim() ?? string.Empty;
        if (bridgeVersion.Length > 0 && Version.TryParse(bridgeVersion, out var parsed) && parsed >= new Version(0, 6, 1))
            return true;
        var wp = view.WondersAndProjects;
        if (wp == null) return false;
        // DTO evidence (also covers synthetic/unit-test views that populate only the new fields).
        if (wp.ArtificialWonders != null && wp.ArtificialWonders.Any(w => w != null &&
                (!string.IsNullOrEmpty(w.FameSource)
                 || !string.IsNullOrEmpty(w.ProductionCostSource)
                 || w.EraIndex >= 1
                 || w.ValidPlacementSitesKnown==true
                 || w.ProgressLabel()!=null)))
            return true;
        if (wp.EmpireWideConstructions != null && wp.EmpireWideConstructions.Any(ew => ew != null &&
                (ew.ProgressLabel()!=null
                 || ew.Invested >= 0f
                 || ew.RemainingTurns.HasValue && ew.RemainingTurns != -1
                 || ew.ProductionGainPerTurn >= 0f
                 || (ew.ParticipatingSettlementGuids != null && ew.ParticipatingSettlementGuids.Count > 0))))
            return true;
        return !string.IsNullOrEmpty(wp.ClaimAnyWonderFailures);
    }

    // =====================================================================================
    // Active sieges (viewer = besieger / defender = full fields; third party = public summary only)
    // The full FormatSiegeLine implementation lives in Batch2PanelRendering.Siege.cs (file-size split).
    // =====================================================================================

    /// <summary>
    /// <c>### Active Sieges</c> block for <c>view_panel(military)</c>: participant-full fields first, then
    /// third-party-visible public rows. Empty when the viewer has no visible siege.
    /// </summary>
    public static string FormatActiveSiegesSection(EmpireCompleteHumanView? view)
    {
        var ordered = LiveMapDatabase.GetSafeActiveSieges(view)
            .OrderByDescending(s => string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleBesieger, StringComparison.Ordinal))
            .ThenByDescending(s => string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleDefender, StringComparison.Ordinal))
            .ToList();
        if (ordered.Count == 0) return string.Empty;
        var sb = new StringBuilder(512);
        sb.AppendLine($"### Active Sieges (`siege_command` | visible={ordered.Count}, participant={ordered.Count(s => OwnSiegeRole(s,view))})");
        foreach (var siege in ordered)
            sb.AppendLine(FormatSiegeLine(siege, view));
        sb.AppendLine("- *Siege Strength Note: `Besiegers` / `Defenders` Strength is the engine's raw combined unit combat-strength sum; city wall `Fortification` (`+Fortification` defensive bonus behind walls), wall breaches, elevation/terrain, ranged focus-fire, and walled Militia deployments are separate combat modifiers NOT folded into that raw sum.*");
        if (ordered.Any(s => !OwnSiegeRole(s,view)))
            sb.AppendLine("- *Third-party visible sieges are Fog-of-War public info only (works/fatigue/strength); attack/sortie/assault availability is participant-only and never leaked.*");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Compact own-settlement siege tag for the cities panel (participant rows only).</summary>
    public static string FormatSettlementSiegeTag(SiegeSummaryDto? siege, EmpireCompleteHumanView? view, int worldWidth)
    {
        if (siege == null || IsBridgeV063ZombieSiege(siege, view)) return string.Empty;
        bool full = OwnSiegeRole(siege,view);
        string coords = FormatCoord(worldWidth, siege.TileIndex, siege.Column, siege.Row);
        var parts = new List<string>
        {
            $"State=`{(string.IsNullOrWhiteSpace(siege.SiegeState) ? "Unknown" : siege.SiegeState)}`",
            $"Besieger={FormatActor(view, siege.BesiegerEmpireIndex)}",
            $"Defender={FormatActor(view, siege.DefenderEmpireIndex)}"
        };
        if (siege.SiegeWorksMax >= 0f || siege.SiegeWorksStock >= 0f)
        {
            if (siege.SiegeWorksStock == 0f && siege.SiegeWorksMax == 0f)
            {
                parts.Add(V065RenderFacts.FormatZeroSiegeWorksTag(siege, full));
            }
            else if (siege.SiegeWorksMax >= 0f)
            {
                string worksStock = siege.SiegeWorksStock >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksStock, "0.#") : "Unknown";
                string worksMax = V065RenderFacts.FormatEngineNumber(siege.SiegeWorksMax, "0.#");
                string worksNet = V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet)
                    ? string.Empty
                    : $"net `{V065RenderFacts.FormatEngineNumber(siege.SiegeWorksNet, "+0.#;-0.#;0")}/t`, ";
                parts.Add($"Works=`{worksStock}` ({worksNet}max `{worksMax}`)");
            }
        }
        if (siege.BesiegersCombatStrength >= 0f)
            parts.Add($"Strength: Besiegers=`{ViewerUnitFacts.Measure(full?siege.BesiegersCombatStrengthExact:null,siege.BesiegersCombatStrength)}` vs Defenders=`{ViewerUnitFacts.Measure(full?siege.DefendersCombatStrengthExact:null,siege.DefendersCombatStrength)}`");
        string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(siege);
        if (militiaTag.Length > 0)
            parts.Add(militiaTag);
        if (full)
        {
            string enginesTag = V065RenderFacts.FormatSiegeEnginesTag(siege);
            if (enginesTag.Length > 0)
                parts.Add(enginesTag);
            string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(siege);
            if (fatigueTag.Length > 0)
                parts.Add(fatigueTag);
        }
        string fortificationNameTag = V065RenderFacts.FormatSiegeFortificationNameTag(siege);
        if (fortificationNameTag.Length > 0)
            parts.Add(fortificationNameTag);
        string provenanceTag = V065RenderFacts.FormatSiegeProvenanceTag(siege);
        if (provenanceTag.Length > 0)
            parts.Add(provenanceTag);
        if (full)
        {
            parts.Add($"CanAssault=`{siege.CanLaunchAssault?.ToString() ?? "Unknown"}`, CanSortie=`{siege.CanLaunchSortie?.ToString() ?? "Unknown"}`");
            parts.Add($"WaitingForBesiegerFirstAction=`{siege.WaitingForBesiegerFirstAction?.ToString() ?? "Unknown"}`");
            if (HasEngineFlagText(siege.SiegeEngineFailureFlags))
                parts.Add($"SiegeEngineFailureFlags=`{siege.SiegeEngineFailureFlags}`");
        }
        if (full && siege.BattleGuid!=0UL) parts.Add($"battleId=\"{siege.BattleGuid}\". {FormatCurrentSiegeOptions(siege,view)}");
        return $"- **Active Siege {coords}** " + string.Join(", ", parts);
    }

    /// <summary>
    /// Which command tool resolves one active battle: sieges must go through <c>siege_command</c> (the engine
    /// rejects <c>battle_command</c> for them), other battles through <c>battle_command</c>. Allowed actions
    /// come from the shared Contracts <see cref="BattleActionPolicy"/>; third parties can command neither.
    /// </summary>
    public static string FormatBattleCommandRoutingHint(BattleCompleteState? battle, EmpireCompleteHumanView? view)
    {
        if (battle == null || view == null) return string.Empty;
        int viewer = view.Meta.EmpireIndex;
        bool participant = TacticalGuard.Participant(battle,viewer);
        if (!participant)
        {
            if (TacticalGuard.AllyReinforcementCandidate(battle, viewer))
                return $"Ally reinforcement candidate (not yet a participant; optional — no order required): `battle_command` / `siege_command` cannot command this battle yet; inspect `battle:{battle.BattleGuid}:join:<armyId>:<tile>` or use `army_upkeep(op=\"reinforce\", armyId=..., battleId={battle.BattleGuid})` (or `op=\"move_reinforce\"` with `x, y, maxTurns` to approach a reinforcement edge).";
            return "Third-party observer (no order required): only the public battle telemetry above is visible; `battle_command` / `siege_command` cannot command this battle.";
        }
        if (!battle.IsFinished && IsSiegeWaitingBattleState(battle.BattleState))
        {
            if (TacticalGuard.VerifiedReinforcement(battle,viewer))return "Siege decisions belong to the two leaders.";
            if (battle.BattleState == BattleActionPolicy.StateSiegeContinued)
                return "SiegeContinued. No further siege input in this phase.";
            var matchingSiege = LiveMapDatabase.GetSafeActiveSieges(view)
                .FirstOrDefault(s => s.BattleGuid == battle.BattleGuid);
            return matchingSiege == null ? "Siege options unavailable. Refresh the military panel."
                : FormatCurrentSiegeOptions(matchingSiege,view);
        }
        if (battle.ViewerTurn == null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            return "Own battle inputs unavailable. Refresh the military panel.";
        var decision = EvaluateLiveBattleDecision(battle, viewer, siegeCommandAvailable: true);
        if (decision.ReasonTag=="NativeResultAcknowledgement")
            return BattleActionPolicy.NativeResultText+
                (decision.AllowedBattleCommands.Contains(BattleActionPolicy.BattleCommandAutoDeploy)
                    ? " The optional auto_deploy control changes your empire preference only." : "");
        if (decision.AllowedBattleCommands.Count == 0)
            return BattleTurnPause.Current(view,battle) ? BattleTurnPause.Routing : decision.ReasonTag == "ViewerAlreadyConfirmed"
                ? "Your confirmation has been recorded. No further confirmation needed."
                : $"No `battle_command` available ({decision.ReasonTag}).";
        string battleAllowed = string.Join("|", decision.AllowedBattleCommands);
        string confirmNote = string.Equals(decision.ReasonTag, "ViewerAlreadyConfirmed", StringComparison.Ordinal)
            ? " (your side already confirmed. Wait for the opponent or check the next phase.)"
            : string.Empty;
        string controls = decision.AllowedBattleCommands.Any(x => x is "ai" or "auto_deploy")
            ? " For control toggles, explicitly set `enabled`." : "";
        return $"Options via `battle_command(battleId=\"{battle.BattleGuid}\", action=<{battleAllowed}>)`{confirmNote}.{controls}";
    }

    /// <summary>
    /// Patrol #103 (FB#48): Detects the Bridge v0.6.3 <c>SettlementLegalityFacts</c> artifact where
    /// <c>ReferenceCollection&lt;Unit&gt; as IList</c> evaluates null, producing <c>Ready=0, Candidates=0,
    /// UpgradeFailureFlags=NoMilitaryUnits</c> on a non-empty army whose <c>Units</c> list is populated.
    /// </summary>
    public static bool IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(ArmyCompleteState? army)
    {
        if (army == null || army.Units == null || army.Units.Count == 0) return false;
        if (army.CanUpgradeAnyNow == true || army.UpgradeReadyUnitCount > 0 || army.UpgradeCandidateUnitCount > 0) return false;
        return !string.IsNullOrWhiteSpace(army.UpgradeFailureFlags) &&
               army.UpgradeFailureFlags.Contains("NoMilitaryUnits", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Patrol #103 (FB#42): Guards against HUMANKIND FixedPoint sentinel / overflow values when no trade link exists.</summary>
    public static bool IsSaneTradeUpkeep(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;

    /// <summary>Patrol #103 (FB#42) + Patrol #107 (FB#68): True when partner trade link is closed/uncontacted so forecast upkeep figures are invalid. Note: Road=None with LuxuryAllowed/StrategicAllowed=True is a valid unestablished link whose engine IncreaseResourceUpkeep/BuyAllUpkeep are exact pre-purchase forecasts.</summary>
    public static bool IsTradeLinkDisabled(TradePartnerStateDto? et)
    {
        if (et == null) return true;
        if (et.HasUpkeepPreview.HasValue)return !et.HasUpkeepPreview.Value;
        // Archived frames have no raw availability marker.
        string flags = et.TradeFailureFlags ?? string.Empty;
        if (flags.Contains("NoContactWithEmpire", StringComparison.OrdinalIgnoreCase) ||
            flags.Contains("ForbidNewTrade", StringComparison.OrdinalIgnoreCase))
            return true;
        return !et.IsLuxuryTradeAllowed && !et.IsStrategicTradeAllowed &&
            DiplomacyNumbers.Upkeep(et.CurrentUpkeepExact,et.CurrentUpkeep)==0m;
    }

    /// <summary>Patrol #103 (FB#50): Only Proposed/Countered bilateral proposals await a live response (never Refused/Accepted/Cancelled).</summary>
    public static bool IsActivePendingAgreementStatus(string? status) =>
        string.Equals(status, "Proposed", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(status, "Countered", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Patrol #103 (FB#43/#45): 100% FoW-safe line listing any Major Empire already sighted on explored
    /// territories or visible foreign armies that is NOT yet formally met in <c>MajorRelations</c>
    /// (e.g. <c>PartialyKnown</c>), clarifying that <c>diplomacy</c> actions are not yet unlocked.
    /// </summary>
    public static string FormatVisibleUnmetMajorEmpiresLine(EmpireCompleteHumanView? view)
    {
        if (view?.Meta == null || view.Diplomacy == null) return string.Empty;
        int majorCap = view.Meta.NumberOfMajorEmpires;
        if (majorCap <= 0) return string.Empty;
        var metIds = view.Diplomacy.MajorRelations.Select(r => r.OtherEmpireIndex).ToHashSet();
        var sightedUnmet = new SortedSet<int>();
        if (view.Military?.VisibleForeignArmies != null)
        {
            foreach (var fa in view.Military.VisibleForeignArmies)
            {
                if (fa.OwnerEmpireIndex >= 0 && fa.OwnerEmpireIndex < majorCap &&
                    fa.OwnerEmpireIndex != view.Meta.EmpireIndex && !metIds.Contains(fa.OwnerEmpireIndex))
                    sightedUnmet.Add(fa.OwnerEmpireIndex);
            }
        }
        // Only legacy recordings inferred contact from border colours.
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) && view.Map?.ExploredTerritories != null)
        {
            foreach (var t in view.Map.ExploredTerritories)
            {
                if (t.OwnerEmpireIndex is int owner && owner >= 0 && owner < majorCap &&
                    owner != view.Meta.EmpireIndex && !metIds.Contains(owner))
                    sightedUnmet.Add(owner);
            }
        }
        if (sightedUnmet.Count == 0) return string.Empty;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            return "- A foreign force is visible without a corresponding diplomatic relation. Contact status is unknown.";
        string list = string.Join(", ", sightedUnmet.Select(id => $"Empire #{id}"));
        return $"- **Partially-Known / Unmet Major Empires (sighted on map, `Contact=PartialyKnown` — formal `diplomacy` actions including `IntroduceYourself` are NOT yet available until formal first contact completes in `MajorRelations`)**: {list}";
    }

    /// <summary>
    /// <c>, Upgrade=READY(n/N units, TotalCost=...)` / <c>, Upgrade=LOCKED(flags[, Cost])` suffix for the
    /// own-army line. Empty when the Bridge did not extract upgrade diagnostics (legacy view).
    /// </summary>
    public static string FormatArmyUpgradeStatusTag(ArmyCompleteState? army)
    {
        if (army == null) return string.Empty;
        if (IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(army))
        {
            var candUnits = army.Units.Where(u => u != null && (u.HasUpgrade == true || !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName))).ToList();
            if (candUnits.Count == 0) return string.Empty;
            if (army.HasUpgradeRightHere == false)
                return ", Upgrade=LOCKED(`UpgradeUnavailableAtPosition` — move into friendly/allied territory with upgrade rights)";
            float? estCost = candUnits.All(u => u.UpgradeCost >= 0f) ? candUnits.Sum(u => u.UpgradeCost) : null;
            return $", Upgrade=CANDIDATES ({candUnits.Count} unit(s), Cost=`{V065RenderFacts.FormatEngineNumber(estCost)}` Money — requires sufficient Money + target unit's Strategic resource access)";
        }
        // v0.6.5 (P1-7/RND-005): SAME aggregation as the [L2.9] prompt line (army-level engine flags first,
        // per-unit UpgradeFailureFlags/UpgradeBlockedReason joined, per-unit cost summed). Never fabricates
        // "no engine upgrade candidate / no diagnostics" when the units actually carry a readable blocker.
        var facts = V065RenderFacts.EvaluateArmyUpgrade(army);
        if (!facts.HasEngineDiagnostics && facts.CandidateUnits <= 0)
            return string.Empty;

        var parts = new List<string>();
        if (facts.IsReady)
        {
            int ready = Math.Max(0, facts.ReadyUnits);
            int candidates = Math.Max(ready, facts.CandidateUnits);
            string cost = facts.SummedUnitCost >= 0f ? V065RenderFacts.FormatEngineNumber(facts.SummedUnitCost) : "Unknown";
            string budget = army.UpgradeBudgetLimited == true ? " individually affordable, subset only, FullSetCost" : ", TotalCost";
            parts.Add($"READY ({ready}/{candidates} units{budget}=`{cost}` Money{(army.HasUpgradeRightHere == true ? "" : ", position-unknown")})");
        }
        else
        {
            var lockParts = new List<string>();
            string flags = facts.BlockFlags.Length > 0 ? facts.BlockFlags : facts.UnitBlockers;
            if (flags.Length > 0) lockParts.Add($"`{flags}`");
            if (facts.SummedUnitCost >= 0f) lockParts.Add($"Cost=`{V065RenderFacts.FormatEngineNumber(facts.SummedUnitCost)}` Money");
            if (facts.CandidateUnits > 0 && facts.ReadyUnits > 0)
                lockParts.Add($"ready={facts.ReadyUnits}/{facts.CandidateUnits}");
            if (lockParts.Count == 0)
                lockParts.Add("no readable blocker — check per-unit upgrade flags in [L2.9] / `view_panel(tab=\"military\")`");
            parts.Add("LOCKED(" + string.Join(", ", lockParts) + ")");
        }
        return ", Upgrade=" + string.Join("; ", parts);
    }

    /// <summary>Compact per-unit blocked marker used by <see cref="FormatArmyUnitRoster"/>.</summary>
    public static string FormatUnitUpgradeBlockedTag(UnitCompleteState? unit, bool compact)
    {
        if (unit == null || unit.HasUpgrade != true || unit.CanUpgradeNow == true) return string.Empty;
        string reason = !string.IsNullOrWhiteSpace(unit.UpgradeBlockedReason)
            ? unit.UpgradeBlockedReason
            : unit.UpgradeFailureFlags;
        if (string.IsNullOrWhiteSpace(reason)) return string.Empty;
        // "NoUpgradeAvailable" just means this unit has no further upgrade target; keep the roster clean.
        if (reason.IndexOf("NoUpgradeAvailable", StringComparison.OrdinalIgnoreCase) >= 0) return string.Empty;
        reason = TrimForPanel(reason, compact ? 40 : 160);
        return compact ? $",UpgradeBlocked={reason}" : $", **UpgradeBlocked=`{reason}`**";
    }

    // =====================================================================================
    // 13 city_admin op availability / cost / failure flags / cooldown summary
    // =====================================================================================

    private static readonly string[] CityAdminSummaryOrder =
    {
        "procession", "inquisition", "banish", "sacrifice", "merge_city", "buy_territory",
        "liberate", "change_capital", "policy", "revolution", "unclaim_wonder"
    };

    private static string FormatSummaryCost(SettlementActionSummaryDto summary)
    {
        var parts = new List<string>(3);
        var money = ConstructionDuration.ObservedAmount(summary.MoneyCostExact, summary.MoneyCost);
        var influence = ConstructionDuration.ObservedAmount(summary.InfluenceCostExact, summary.InfluenceCost);
        var population = ConstructionDuration.ObservedAmount(summary.PopulationCostExact, summary.PopulationCost);
        if (money > 0) parts.Add($"Money={money:0.###}");
        if (influence > 0) parts.Add($"Inf={influence:0.###}");
        if (population > 0) parts.Add($"Pop={population:0.###}");
        var price = ConstructionDuration.ObservedAmount(summary.CostExact, summary.Cost);
        if (parts.Count == 0 && price.HasValue)
            parts.Add($"{price:0.###} {(string.IsNullOrWhiteSpace(summary.CurrencyType) ? "Cost" : summary.CurrencyType)}");
        return parts.Count == 0 ? string.Empty : string.Join("/", parts);
    }

    /// <summary>
    /// One compact line with the 13 <c>city_admin</c> op availability summary for an own City/Camp.
    /// Every op is rendered from the extracted engine summary; <c>unknown</c> means the engine exposes no
    /// viewer-safe predicate (never fabricated as "available"). Returns empty for legacy views.
    /// </summary>
    public static string FormatCityAdminActionSummaryLine(SettlementCompleteState? city, EmpireCompleteHumanView? view)
    {
        var summaries = SettlementAdminProjection.Read(view,city);
        if (summaries == null || summaries.Count == 0) return string.Empty;

        // Engine-global action locks (zero-reflection AI snapshot) are the real cause of the classic
        // "15/15 buy_territory ActionLocked" trap: not a price problem, the empire action is locked.
        string globalBuyLock = string.Empty;
        var blocked = view?.Meta?.BlockedEmpireActions;
        if (blocked != null)
        {
            var row = blocked.FirstOrDefault(b => string.Equals(b.ActionTypeName, "BuyNeighbourSettlementWithMoney", StringComparison.OrdinalIgnoreCase));
            if (row != null && HasEngineFlagText(row.FailureFlags)) globalBuyLock = row.FailureFlags;
        }

        var opParts = new List<string>(13);
        foreach (string op in CityAdminSummaryOrder)
        {
            if (op=="unclaim_wonder" && view!=null && LiveSocietyReadout.Current(view))continue;
            var summary = summaries.FirstOrDefault(s => s != null &&
                string.Equals(s.OperationName, op, StringComparison.OrdinalIgnoreCase));
            if (summary == null) continue;

            string token;
            if (op == "revolution")
                token = $"revolution=State=`{(!string.IsNullOrEmpty(summary.ItemName) ? summary.ItemName : summary.IsToggledOn ? "InRevolution" : "unknown")}` (automatic)";
            else if (op == "policy" && summary.AvailabilityKnown.HasValue)
                token = $"policy={(summary.CanDoNow ? "READY" : summary.AvailabilityKnown.Value ? "unavailable" : "unknown")}, Current=`{(string.IsNullOrEmpty(summary.ItemName) ? "unknown" : summary.ItemName)}`";
            else if (op == "unclaim_wonder" && summary.AvailabilityKnown.HasValue)
                token = FormatAdminTargetSummary(summary);
            else if (summary.CanDoNow && CityActionQuote.Read(view,city,op) is {Failure.Length:>0} check)
                token=$"{op}=LOCKED(`{check.Failure}`, {check.Costs}, {check.Detail})";
            else if (summary.CanDoNow)
            {
                string cost = FormatSummaryCost(summary);
                token = $"{op}=READY{(cost.Length > 0 ? "(" + cost + ")" : "")}";
            }
            else if (HasEngineFlagText(summary.FailureFlags))
            {
                string extras = string.Empty;
                if (!string.IsNullOrWhiteSpace(summary.UnlockRequirement))
                    extras += $", unlock=`{TrimForPanel(summary.UnlockRequirement, 64)}`";
                bool actionLocked = summary.FailureFlags.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase);
                string cost = FormatSummaryCost(summary);
                if (cost.Length > 0)
                    extras += actionLocked ? ", price unevaluated while ActionLocked" : ", " + cost;
                if (summary.RemainingCooldown > 0)
                    extras += $", cooldown={summary.RemainingCooldown}/{(summary.CooldownDuration>=0?summary.CooldownDuration.ToString():"?")}t";
                token = $"{op}=LOCKED(`{summary.FailureFlags}`{extras})";
            }
            else
            {
                switch (op)
                {
                    case "policy":
                        string currentPolicy = !string.IsNullOrWhiteSpace(summary.ItemName)
                            ? summary.ItemName
                            : (WorkforcePolicy.Name(city!,false) is {Length:>0} active ? active : "Unknown");
                        token = $"policy=Current=`{currentPolicy}` (setter availability unknown)";
                        break;
                    case "unclaim_wonder":
                        token = FormatLegacyAdminTarget(view, op);
                        break;
                    default:
                        token = $"{op}=unknown";
                        break;
                }
            }
            if (string.Equals(op, "buy_territory", StringComparison.OrdinalIgnoreCase) && globalBuyLock.Length > 0)
                token += $"[empireAction `BuyNeighbourSettlementWithMoney`={globalBuyLock} — global unlock, NOT a price shortfall]";
            if (HasEngineFlagText(summary.WarningFlags))token+=$" Warning={summary.WarningFlags}";
            opParts.Add(token);
        }
        if (opParts.Count == 0) return string.Empty;
        return "- **City Admin Op Availability (`city_admin`; READY = engine-proven usable now, LOCKED = engine FailureFlags, unknown = no viewer-safe predicate)**: "
               + string.Join("; ", opParts);
    }

    // =====================================================================================
    // Currency-specific validation for every disclosed tile. An explicit row limit is
    // presentation-only. The selected city's map lens includes every observed row.
    public static string FormatDepositDevelopmentOptionsLines(SettlementCompleteState? city,int maxRows=int.MaxValue)=>
        FormatDepositDevelopmentOptionsLines(city,null,maxRows);

    public static string FormatDepositDevelopmentOptionsLines(SettlementCompleteState? city,EmpireCompleteHumanView? view,
        int maxRows=int.MaxValue)
    {
        if (city?.DepositDevelopmentOptions is not { Count:>0 } rows)return "";
        var sb=new StringBuilder();
        sb.AppendLine($"- **Deposit Development** · {rows.Count} options · develop_deposit op=buyout with cityId={city.SettlementGuid}, item, x, y and currency. See city_queue for construction.");
        foreach (var row in rows.Take(maxRows))sb.AppendLine("  - "+ActionAvailabilityEvaluator.DepositLine(city,row,false,view));
        if (rows.Count>maxRows)sb.Append($"  - {rows.Count-Math.Max(0,maxRows)} more in map_city for {city.SettlementGuid}");
        return sb.ToString().TrimEnd();
    }

    // =====================================================================================
    // AvailableConstruction legality / true placement counts
    // =====================================================================================

    /// <summary>
    /// Compact legality suffix for a build-menu construction row: raw engine <c>FullFailureFlags</c>,
    /// resource prerequisites, minimal population and Influence total cost (all only when populated).
    /// </summary>
    public static string FormatAvailableConstructionLegalityTag(AvailableConstructionDto? construction, EmpireCompleteHumanView? view=null)
    {
        if (construction == null) return string.Empty;
        var parts = new List<string>(4);
        string fullFlags = construction.FullFailureFlags ?? string.Empty;
        string maskedFlags = construction.FailureFlags ?? string.Empty;
        if (HasEngineFlagText(fullFlags) && !string.Equals(fullFlags, maskedFlags, StringComparison.Ordinal))
            parts.Add($"EngineFlags=`{fullFlags}`");
        if(view!=null)
        {
            string access=CatalogQuote.Access(view,construction);
            if(access!="")parts.Add(access);
            string funds=CatalogFunding.Read(view,construction,"Money",compact:true);
            if(funds!="")parts.Add(funds);
        }
        else if (construction.RequiredResources != null && construction.RequiredResources.Count > 0)
        {
            var allReq = construction.RequiredResources
                .Where(r => r != null)
                .Select(r => !string.IsNullOrWhiteSpace(r.ResourceName) ? r.ResourceName : r.ResourceDefinitionName)
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .ToList();
            if (allReq.Count > 0)
            {
                string reqMore = allReq.Count > 4 ? $",+{allReq.Count - 4} more" : string.Empty;
                parts.Add($"Req=[{string.Join(",", allReq.Take(4))}{reqMore}]");
            }
        }
        if (construction.MinimalPopulation > 0)
            parts.Add($"MinPop=`{construction.MinimalPopulation}`");
        string influence=CatalogQuote.Influence(construction,false);
        if(influence!="")parts.Add(influence);
        if(construction.MoneyInstantCost>0 && BuyoutLedger.ValidPrice(construction.MoneyInstantCost))
            parts.Add($"MoneyStart=`{construction.MoneyInstantCost:0.###}`");
        return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
    }

    /// <summary>
    /// True-total / truncation tag for a district/wonder placement line. The Batch 1 list is capped at 64
    /// tiles; while <c>ValidPlacementTilesTruncated</c> is true "not in the emitted list" is never a
    /// legality proof, which this tag states explicitly.
    /// </summary>
    public static string FormatPlacementCountsTag(AvailableConstructionDto? construction, int resolvedHexCount = -1)
    {
        if (construction == null || construction.ValidPlacementTilesTotalCount is not >=0) return string.Empty;
        if (construction.ValidPlacementTilesTotalCount == 0 && resolvedHexCount > 0)
        {
            return $"; resolvedFromRevealedDeposits=`{resolvedHexCount}` (unextracted revealed deposit hex(es); call `map_city` to inspect live engine breakdown)";
        }
        var parts = new List<string>(3)
        {
            $"engineValidTotal=`{construction.ValidPlacementTilesTotalCount}`"
        };
        if (!construction.ValidPlacementTilesTruncated.HasValue)
            parts.Add($"emitted=`{construction.ValidPlacementTiles?.Count}`");
        else if (construction.ValidPlacementTilesTruncated==true)
        {
            parts.Add($"emitted=`{(construction.ValidPlacementTiles != null ? construction.ValidPlacementTiles.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}` truncated=True (list cap `{(construction.ValidPlacementTilesLimit is >0 ? construction.ValidPlacementTilesLimit.ToString() : "unknown")}`; NOT-in-list is NOT illegal)");
        }
        else
        {
            parts.Add($"emitted=`{(construction.ValidPlacementTiles != null ? construction.ValidPlacementTiles.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}` truncated=False");
        }
        if (resolvedHexCount >= 0 && construction.ValidPlacementTiles != null && resolvedHexCount < construction.ValidPlacementTiles.Count)
        {
            int excluded = construction.ValidPlacementTiles.Count - resolvedHexCount;
            parts.Add($"freeUnqueuedShown=`{resolvedHexCount}` (`{excluded}` already-queued/excluded from snapshot list)");
        }
        if (!string.IsNullOrWhiteSpace(construction.ValidPlacementTileOrder))
            parts.Add($"order=`{construction.ValidPlacementTileOrder}`");
        return "; " + string.Join(", ", parts) + "; call `map_city` for engine `ReplacesBuilt` overbuild candidates";
    }

    // IsProvidingFameOnBuild is a flag. The eventual amount belongs to the live
    // district property. Only an independently evaluated award supplies a number.
    public static string FormatDistrictBuildFameTag(EmpireCompleteHumanView? view, string? definitionName,
        bool? providesFame = null, bool compact = false)
    {
        if (string.IsNullOrWhiteSpace(definitionName)) return string.Empty;
        var wonder = FindWonderForDefinition(view, definitionName);
        string live=FirstOwnerFameLabel(wonder);
        if(live.Length!=0)return compact ? $"[{live}]" : ", "+live;
        var amount = ResolveWonderFameValue(wonder);
        if (amount.HasValue)
            return compact ? $"[+{amount:0.###} Fame on Build]" : $", **`+{amount:0.###}` Fame on Build**";
        if (providesFame == true)
            return compact ? "[Fame on Build, amount unknown]" : ", **Fame on Build** (amount unknown)";
        return wonder == null ? "" : compact ? "[Fame=Unknown]" : ", **Fame=Unknown** (engine AddFame unavailable)";
    }

    // =====================================================================================
    // Cultural wonders (lifecycle / real cost / Fame / placement / progress / claim pre-check)
    // =====================================================================================

    public static decimal? ClaimThreshold(WondersAndProjectsState? wp) =>
        ConstructionDuration.ObservedAmount(wp?.ClaimInfluenceExact, wp?.WonderClaimInfluenceThreshold);

    public static string WonderPrice(decimal? amount, string format = "0.###") =>
        amount?.ToString(format, System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

    public static float? ResolveWonderFameValue(ArtificialWonderDto? wonder)
    {
        if (wonder == null) return null;
        var amount = wonder.FameOnFirstCompletion ?? wonder.FameReward;
        return amount is float n && n >= 0f && float.IsFinite(n) ? n : null;
    }

    public static ArtificialWonderDto? FindWonderForDefinition(EmpireCompleteHumanView? view, string? definitionName)
    {
        if (view?.WondersAndProjects?.ArtificialWonders == null || string.IsNullOrWhiteSpace(definitionName)) return null;
        var matches = view.WondersAndProjects.ArtificialWonders.Where(w => w != null &&
            string.Equals(w.DefinitionName, definitionName, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    public static string FirstOwnerFameLabel(ArtificialWonderDto? wonder,bool includeViewer=true)
    {
        if (wonder?.FirstOwnerFameBaseAmount is not int amount || amount<0 || amount==int.MaxValue)return string.Empty;
        string label=$"Base first-owner Fame=`{amount}`";
        if (!includeViewer || amount==0 || IsWonderCompletedOrDestroyed(wonder) ||
            !wonder.IsClaimedByViewer && (wonder.ClaimCheckKnown!=true || !wonder.CanClaimNow || wonder.IsInConstruction ||
                wonder.ClaimerEmpireIndex>=0 || wonder.CurrentEmpireIndex>=0))return label;
        return wonder.ViewerFameAtCurrentBonusExact is decimal quote && quote>=0
            ? label+$", your current-bonus estimate=`{quote.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)}` (may change before completion)"
            : label;
    }

    public static string FormatWonderFameTag(ArtificialWonderDto? wonder)
    {
        string live=FirstOwnerFameLabel(wonder);
        if (live.Length!=0)return " | "+live;
        var fame = ResolveWonderFameValue(wonder);
        if (fame >= 0f) return $" | **`+{fame:0.###}` Fame**";
        return " | Fame=`Unknown`";
    }

    public static string FormatWonderCostTag(ArtificialWonderDto? wonder)
    {
        if (wonder == null) return string.Empty;
        // Patrol #107 (FB#64): Bridge v0.6.3 reused-EWC-slot bug can copy another active wonder's L1Ewc cost onto a Built wonder.
        if (IsWonderCompletedOrDestroyed(wonder) &&
            string.Equals(wonder.ProductionCostSource, "L1Ewc", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var (cost, exact) = OfficialEnglishLocalization.ResolveWonderIndustryCost(wonder);
        if (!cost.HasValue) return ", Cost=`Unknown`";
        string sourceLabel = string.IsNullOrWhiteSpace(wonder.ProductionCostSource) ||
                             wonder.ProductionCostSource.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : wonder.ProductionCostSource.Equals("L1Ewc", StringComparison.OrdinalIgnoreCase)
                ? "LiveEmpireCost"
                : wonder.ProductionCostSource;
        string source = sourceLabel.Length > 0 ? $", CostSource=`{sourceLabel}`" : string.Empty;
        return exact
            ? $", Cost=`{cost:0.###}` Ind{source}"
            : $", BaseCost=`{cost:0.###}` Ind (Normal-speed base before Empire `%` cost modifiers & GameSpeed)";
    }

    /// <summary>Engine-structured placement requirements only; no name-&gt;terrain heuristics.</summary>
    public static string FormatWonderPlacementTag(ArtificialWonderDto? wonder)
    {
        if (wonder == null) return string.Empty;
        var parts = new List<string>(6);
        if (wonder.Prerequisites!=null || wonder.PlacementRulesKnown.HasValue)return ActionAvailabilityEvaluator.FormatWonderEngineRequirements(wonder);
        string summary = wonder.TerrainRequirementSummary?.Trim() ?? string.Empty;
        if (summary.Length > 0) parts.Add(summary);
        // The structured flags are added only when the readable summary does not already mention them
        // (the extractor writes both, so a naive concat would duplicate e.g. "Luxury Resource Deposit").
        void AddIfMissing(bool condition, string phrase, string keyword)
        {
            if (!condition) return;
            if (summary.Length > 0 && summary.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) return;
            parts.Add(phrase);
        }
        AddIfMissing(wonder.RequiresRiver, "Requires River hex", "River");
        AddIfMissing(wonder.RequiresMountain, "Requires Mountain hex", "Mountain");
        AddIfMissing(wonder.RequiresCoastalWater == true, "Requires Coastal Water / Lake hex", "Coastal");
        AddIfMissing(wonder.RequiresLuxuryDeposit, "Requires Luxury Resource Deposit", "Luxury");
        if (wonder.ExtractResource && !string.IsNullOrWhiteSpace(wonder.ProvidedResourceName))
            parts.Add($"Extracts {OfficialEnglishLocalization.FormatDefinitionLabel(null, wonder.ProvidedResourceName)}");
        if (wonder.IsHolySite) parts.Add("Holy Site");
        if (wonder.ProvidedAccessCount >= 0 && !string.IsNullOrWhiteSpace(wonder.ProvidedResourceName))
            parts.Add($"Provides {wonder.ProvidedAccessCount} access(es)");
        if (parts.Count == 0) return " | Placement=`Unknown` (engine structure not extracted)";
        return " | Placement: " + string.Join("; ", parts.Distinct());
    }

    /// <summary>Patrol #107 (FB#64): Built/Destroyed wonders must never inherit a reused EWC pool slot's live progress.</summary>
    public static bool IsWonderCompletedOrDestroyed(ArtificialWonderDto? wonder) =>
        wonder != null &&
        (wonder.IsBuilt ||
         string.Equals(wonder.Status, "Built", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(wonder.Status, "Destroyed", StringComparison.OrdinalIgnoreCase));

    /// <summary>Own-build progress / remaining turns / frozen / EWC failure flags for a claimed wonder.</summary>
    public static string FormatWonderProgressTag(EmpireCompleteHumanView? view, ArtificialWonderDto? wonder)
    {
        if (wonder == null || !wonder.IsClaimedByViewer || IsWonderCompletedOrDestroyed(wonder)) return string.Empty;
        var parts = new List<string>(5);
        if (wonder.ProgressLabel() is string progress) parts.Add(progress);
        if (wonder.TimerState()=="NoFiniteEstimate" || wonder.NumberOfRemainingProductionTurns==int.MaxValue || wonder.RemainingTurns==int.MaxValue) parts.Add("Remaining=`no finite ETA`");
        else if (wonder.RemainingTurns == -2) parts.Add("Remaining=`FROZEN/never`");
        else if (wonder.TimerState()=="Frozen") parts.Add("Remaining=`FROZEN`");
        else if (wonder.RemainingTurns >= 0) parts.Add($"Remaining=`~{wonder.RemainingTurns}t`");
        else if (wonder.NumberOfRemainingProductionTurns >= 0) parts.Add($"Remaining=`~{wonder.NumberOfRemainingProductionTurns}t`");
        if (wonder.IsFrozen==true) parts.Add("**FROZEN**");
        if (HasEngineFlagText(wonder.EwcFailureFlags)) parts.Add($"EwcFlags=`{wonder.EwcFailureFlags}`");
        if (wonder.PlacementSettlementGuid != 0UL)
        {
            string sName = MapIdentity.Name(wonder.PlacementSettlementName, wonder.PlacementSettlementGuid.ToString());
            parts.Add($"PlacedIn=`{sName}`");
        }
        return parts.Count == 0 ? string.Empty : " | " + string.Join(", ", parts);
    }

    internal static string? ClaimedWonderPlacementCue(EmpireCompleteHumanView? view,ArtificialWonderDto wonder)
    {
        if(view?.Meta is not {BridgeVersion:"0.6.20",EmpireIndex:>=0} m ||
           wonder is not {IsClaimedByViewer:true,Status:"Claimed",CanPlaceNow:true,PlacementCheckKnown:true,
               IsBuilt:false,IsInConstruction:false} || wonder.ClaimerEmpireIndex!=m.EmpireIndex ||
           wonder.ClaimedByEmpireIndex!=m.EmpireIndex)return null;
        return $"Empire CanPlaceNow=true. Check the city's availability and listed sites with `map_city(cityId, previewItem=\"{wonder.DefinitionName}\")` "+
            $"before `city_queue(cityId, op=\"start_shared\", item=\"{wonder.DefinitionName}\", x, y)`. Check participation after placement.";
    }
    /// <summary>
    /// Claim/unclaim diagnostics for one wonder row: engine claim flags, global claim-any reason,
    /// unclaim availability and the on-demand placement pre-check result (0 valid sites = claim must be
    /// blocked; this is the A5 "claim then 0 placement sites" root fix surfaced in the panel).
    /// </summary>
    public static string FormatWonderClaimDiagnosticsTag(EmpireCompleteHumanView? view, ArtificialWonderDto? wonder)
    {
        if (wonder == null || IsWonderCompletedOrDestroyed(wonder)) return string.Empty;
        var parts = new List<string>(4);
        if (wonder.ClaimCheckKnown==false)parts.Add("Claim eligibility unavailable");
        if (wonder.PlacementCheckKnown!=true && wonder.IsClaimedByViewer)parts.Add("Placement eligibility unavailable");
        if (wonder.ClaimedByEmpireIndex >= 0)
        {
            // Unclaim/place diagnostics are viewer-only: a foreign claim never surfaces the viewer's own
            // "not claimed by you" flag as if it were a usable action.
            if (wonder.IsClaimedByViewer)
            {
                if (wonder.CanUnclaimNow) parts.Add("Unclaim=READY (no Influence refund; only valid before placement)");
                else if (HasEngineFlagText(wonder.UnclaimFailureFlags)) parts.Add($"Unclaim=LOCKED(`{wonder.UnclaimFailureFlags}`)");
                if (wonder.Status.Equals("Claimed", StringComparison.OrdinalIgnoreCase) && wonder.CanPlaceNow==true)
                {
                    parts.Add(ClaimedWonderPlacementCue(view,wonder) ??
                        $"Place=READY via `city_queue(cityId, op=\"start_shared\", item=\"{wonder.DefinitionName}\", x, y)`. Choose an empire-wide construction site from `map_city(cityId, previewItem=\"{wonder.DefinitionName}\")`. Check the refreshed project and queue for participation.");
                }
            }
        }
        else
        {
            string globalAny = view?.WondersAndProjects?.ClaimAnyWonderFailures ?? string.Empty;
            if (HasEngineFlagText(globalAny) && !wonder.CanClaimNow)
                parts.Add($"ClaimAny=LOCKED(`{globalAny}`)");
        }
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            return parts.Count==0 ? string.Empty : " | "+string.Join(", ",parts);
        if (wonder.ValidPlacementSitesKnown==true && wonder.ValidPlacementSiteCount is int sites && sites>=0)
        {
            string cities = wonder.ValidPlacementCityCount >= 0 ? $", cities=`{wonder.ValidPlacementCityCount}`" : string.Empty;
            if (sites == 0)
                parts.Add("**[0 ENGINE-VALID PLACEMENT SITES — check the claim flags separately. Construction cannot start on these sites.]**");
            else if (sites > 0)
            {
                string citySites = WonderPlacementSiteRegistry.FormatEngineSiteBreakdown(view, wonder, includeCoords: true);
                parts.Add(citySites.Length > 0
                    ? $"ValidSites=`{sites}`{cities}, EligibleOwnCities=[{citySites}]"
                    : $"ValidSites=`{sites}`{cities}");
            }
        }
        else if (wonder.CanClaimNow || (wonder.IsClaimedByViewer && wonder.CanPlaceNow==true))
        {
            parts.Add("PlacementPreCheck=NotEvaluated (inspect placement separately before spending Influence)");
        }
        return parts.Count == 0 ? string.Empty : " | " + string.Join(", ", parts);
    }

    // =====================================================================================
    // Empire-wide constructions (own progress / participants; foreign rows FoW-only)
    // =====================================================================================

    /// <summary>
    /// Engine progress tag for an own EWC row (<c>ProgressPercent</c>/<c>InvestedPercent</c> 0..1 ratio,
    /// <c>RemainingTurns</c>, <c>IsFrozen</c>, <c>FailureFlags</c>). Foreign rows always return empty:
    /// their progress is not viewer-safe in Batch 2 (only owner/status/tile are public).
    /// </summary>
    public static string FormatEwcProgressTag(EmpireCompleteHumanView? view, EmpireWideConstructionDto? ewc)
    {
        if (ewc == null || view == null || ewc.EmpireIndex != view.Meta.EmpireIndex) return string.Empty;
        var parts = new List<string>(6);
        string progress=ewc.ProgressLabel() ?? "Progress=`Unknown`";
        string invested = ConstructionDuration.ProjectInvestment(ewc)?.ToString("0.###") ?? "Unknown";
        string cost = ConstructionDuration.ProjectCost(ewc)?.ToString("0.###") ?? "Unknown";
        parts.Add($"{progress} (`{invested}/{cost}` Ind)");
        if (ewc.TimerState()=="NoFiniteEstimate" || ewc.NumberOfRemainingProductionTurns==int.MaxValue || ewc.RemainingTurns==int.MaxValue) parts.Add("Remaining=`no finite ETA`");
        else if (ewc.RemainingTurns == -2) parts.Add("Remaining=`FROZEN/never`");
        else if (ewc.TimerState()=="Frozen") parts.Add("Remaining=`FROZEN`");
        else if (ewc.RemainingTurns >= 0) parts.Add($"Remaining=`~{ewc.RemainingTurns}t`");
        if (ewc.ProductionGainRatio.HasValue) parts.Add($"Gain fraction/t=`{ewc.ProductionGainRatio:0.###}`");
        if (ewc.ProductionGainPerTurn >= 0f) parts.Add($"Gain=`+{ewc.ProductionGainPerTurn:0.###}/t`");
        if (ewc.IsFrozen==true) parts.Add("**FROZEN**");
        if (HasEngineFlagText(ewc.FailureFlags)) parts.Add($"FailureFlags=`{ewc.FailureFlags}`");
        return string.Join(", ", parts);
    }

    /// <summary>Own participant cities resolved from the L1 <c>SettlementParticipations</c> GUID list.</summary>
    public static string FormatEwcParticipantsFromGuids(EmpireCompleteHumanView? view, EmpireWideConstructionDto? ewc, int maxNames = 6)
    {
        if (view?.Settlements == null || ewc == null || ewc.EmpireIndex != view.Meta.EmpireIndex) return string.Empty;
        var guids = ewc.ParticipatingSettlementGuids;
        if (guids == null || guids.Count == 0) return string.Empty;
        var names = new List<string>(guids.Count);
        foreach (ulong guid in guids)
        {
            var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == guid);
            names.Add(city != null
                ? MapIdentity.Name(city.Name, $"City_{guid}")
                : $"cityId={guid}");
            if (names.Count >= maxNames) break;
        }
        return $", Participants=[{string.Join(", ", names)}] (L1 SettlementParticipations, {guids.Count} own {(guids.Count == 1 ? "city" : "cities")})";
    }

    // =====================================================================================
    // National projects
    // =====================================================================================

    /// <summary>Family history. Neither the counter nor a missing site identifies a buildable definition.</summary>
    public static string FormatNationalProjectLine(NationalProjectDto? project, int worldWidth)
    {
        if (project?.EmpireIndex is not >=0 || string.IsNullOrWhiteSpace(project.Family))return "";
        var sb=new StringBuilder($"- **{project.Family}** (Owner=E{project.EmpireIndex}");
        if (project.Level>=0)sb.Append($", Level=`{project.Level}`");
        if (project.IterationCount>=0)sb.Append($", Iteration=`{project.IterationCount}`");
        if (project.IsPlacedOnTerrain!=false && (project.CurrentTileIndex??project.TileIndex) is int tile && tile>=0 && worldWidth>0)
            sb.Append($", Site={FormatCoord(worldWidth,tile,-1,-1)}");
        if (project.LastCompletionTileIndex is int last && last>=0 && worldWidth>0 && project.IterationCount!=0)
            sb.Append($", LastCompleted={FormatCoord(worldWidth,last,-1,-1)}");
        sb.Append($", Placed=`{project.IsPlacedOnTerrain?.ToString()??"unknown"}`");
        if (project.ExclusionRadius>=0)sb.Append($", ExclusionRadius=`{project.ExclusionRadius}`");
        if (project.IsPlacedOnTerrain==true && project.DistrictGuid>0)sb.Append($", DistrictGuid=`{project.DistrictGuid}`");
        if (project.Guid>0)sb.Append($", Guid=`{project.Guid}`");
        return sb.Append(')').ToString();
    }

    // =====================================================================================
    // End-game rules / Last-Human-Standing public progress (no early rankings leak)
    // =====================================================================================

    /// <summary>
    /// <c>### End-Game</c> block: engine status / definition / turn limit / enabled condition switches
    /// (activation is a RULE SWITCH, never progress), Last-Human-Standing public derived progress and final
    /// rankings ONLY when the engine actually reached <c>EndGame</c>. Empty for legacy views.
    /// </summary>
    public static string FormatEndGameStatusLine(EmpireCompleteHumanView? view)
    {
        var end = view?.Meta?.EndGame;
        if (end == null) return string.Empty;
        bool anyData = !string.IsNullOrWhiteSpace(end.EndGameStatus)
                       || !string.IsNullOrWhiteSpace(end.DefinitionName)
                       || !string.IsNullOrWhiteSpace(end.ActiveDefinitionName)
                       || end.Conditions.Any(c => c != null && !c.IsHidden)
                       || end.FinalRankingsAvailable;
        if (!anyData) return string.Empty;

        var sb = new StringBuilder(512);
        sb.AppendLine($"### End-Game (engine rules & public progress | Status=`{(string.IsNullOrWhiteSpace(end.EndGameStatus) ? "Unknown" : end.EndGameStatus)}`)");
        var head = new List<string>(5);
        string defName = !string.IsNullOrWhiteSpace(end.ActiveDefinitionName) ? end.ActiveDefinitionName
            : (!string.IsNullOrWhiteSpace(end.DefinitionName) ? end.DefinitionName : "Unknown");
        bool hasPublicConditions = end.Conditions.Any(c => c != null && !c.IsHidden);
        if (hasPublicConditions)
        {
            var enabledNames = end.Conditions
                .Where(c => c != null && !c.IsHidden && c.IsEnabled == true)
                .Select(c => !string.IsNullOrWhiteSpace(c.TypeName) ? c.TypeName : (!string.IsNullOrWhiteSpace(c.DefinitionName) ? c.DefinitionName : "Unknown"))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            bool anyUnknownSwitch = end.Conditions.Any(c => c != null && !c.IsHidden && !c.IsEnabled.HasValue);
            string enabledSummary = enabledNames.Count > 0
                ? string.Join(", ", enabledNames)
                : (anyUnknownSwitch ? "unknown" : "none");
            head.Add($"Definition=`{defName}` (ruleset preset container; active match-end triggers: enabled=[{enabledSummary}])");
        }
        else
        {
            head.Add($"Definition=`{defName}`");
        }
        if (EndGameVisibility.HasPublicTurnLimit(end)) head.Add($"TurnLimit=`{end.TurnLimit}`");
        if (end.IsEndless.HasValue) head.Add($"IsEndless=`{end.IsEndless}`");
        if (end.IsInPostEndGame.HasValue) head.Add($"IsInPostEndGame=`{end.IsInPostEndGame}`");
        if (end.BlockContinueGame.HasValue) head.Add($"BlockContinueGame=`{end.BlockContinueGame}`");
        if (EndGameVisibility.HasPublicTrigger(end)) head.Add($"Triggered=`{end.TriggeredConditionType}`");
        sb.AppendLine("- **Status**: " + string.Join(", ", head));

        if (end.Conditions.Any(c => c != null && !c.IsHidden))
        {
            var archived=EndGameVisibility.ArchivedPollution(view);
            var rules = end.Conditions
                .Where(c => c != null && !c.IsHidden)
                .Select(c =>
                {
                    string type = !string.IsNullOrWhiteSpace(c.TypeName) ? c.TypeName : c.DefinitionName;
                    if (string.IsNullOrWhiteSpace(type)) type = "Unknown";
                    var paramsPart = new List<string>(2);
                    if (c.TurnLimit >= 0) paramsPart.Add($"BaseTurnLimit={c.TurnLimit}");
                    bool isPollCond = string.Equals(c.TypeName, "Pollution", StringComparison.OrdinalIgnoreCase) ||
                                      (c.DefinitionName != null && c.DefinitionName.IndexOf("Pollution", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (isPollCond && c.IsEnabled==true && ConstructionDuration.ObservedAmount(archived?.GlobalPollutionThresholdExact, archived?.GlobalPollutionThreshold) is decimal limit)
                    {
                        paramsPart.Add($"EndGameThreshold={limit:0.###}");
                    }
                    else if (ConstructionDuration.ObservedAmount(c.ValueThresholdExact, c.ValueThreshold) is decimal target)
                    {
                        paramsPart.Add($"Threshold={target:0.###}{(string.IsNullOrWhiteSpace(c.ThresholdType) ? "" : " " + c.ThresholdType)}");
                    }
                    if (c.EraLimit >= 0) paramsPart.Add($"EraLimit={c.EraLimit}");
                    if (c.IsEnabled == true && c.EraStarLevelThresholdByCategory > 0)
                        paramsPart.Add($"StarLevelPerCategory={c.EraStarLevelThresholdByCategory}");
                    if (c.RequiredTechnologies is { Count: > 0 })
                    {
                        var reqTechs = c.RequiredTechnologies.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        if (reqTechs.Count > 0)
                            paramsPart.Add($"RequiredTechnologies=[{string.Join(", ", reqTechs)}]");
                    }
                    string progress=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) || c.TypeName=="EmpireEliminated" ?
                        EndGameViewerProgress.Counter(view,c) : (c.ProgressText??"");
                    if (progress.Length>0)paramsPart.Add(progress);
                    string suffix = paramsPart.Count > 0 ? "(" + string.Join(",", paramsPart) + ")" : string.Empty;
                    return $"{type}{suffix}[enabled={c.IsEnabled?.ToString() ?? "Unknown"}{(c.IsTriggered == true ? ", TRIGGERED" : "")}]";
                })
                .ToList();
            sb.AppendLine("- **Condition Rules (engine activation switch — NOT progress / NOT \"already met\")**: " + string.Join("; ", rules));
            string? sessionOverrideLine = EndGameEffectiveTriggers.FormatViewSessionOverridesLine(view);
            if (!string.IsNullOrEmpty(sessionOverrideLine)) sb.AppendLine(sessionOverrideLine);
        }

        var explanation = EndGameRuleText.Describe(end);
        if (explanation.Length > 0) sb.AppendLine("- " + explanation);
        string summary=EndGameVisibility.VisibleSummary(view);
        if (summary.Length>0) sb.AppendLine("- **Public Progress**: "+summary);

        if (end.FinalRankingsAvailable && end.RankedEmpires.Count > 0 &&
            BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus))
        {
            sb.AppendLine("- **Final Rankings (engine-authoritative, only available after EndGame)**: " + string.Join("; ",
                end.RankedEmpires.Select(r =>
                    $"#{r.Rank} E{r.EmpireIndex}{(string.IsNullOrWhiteSpace(r.EmpireName) ? "" : " " + r.EmpireName)}{(r.IsSelf ? "(You)" : "")} Fame=`{(ConstructionDuration.ObservedAmount(r.FinalFameExact, r.FinalFame)?.ToString("0.###") ?? "Unknown")}`{(r.IsAlive == false ? " [eliminated]" : "")}")));
        }
        else
        {
            sb.AppendLine("- *Final rankings & Final Fame are withheld until the engine reaches `EndGame` (no early outcome leak).*");
        }
        return sb.ToString().TrimEnd();
    }
}
