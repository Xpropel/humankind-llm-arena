using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    private static string BuildCoreAndEconomySections(HudPromptContext ctx)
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
        // [L2.1] MANDATORY TURN DECISIONS (SINGLE SOURCE OF TRUTH: MandatoryDecisionService)
        // =====================================================================
        sb.AppendLine("## [L2.1] Mandatory Turn Decisions (`end_turn` Gatekeeper)");
        if (!mandatoryItems.Any(x => x.IsHardEngineLock))
            sb.AppendLine("- None currently blocking `end_turn`.");
        foreach (var item in mandatoryItems.OrderByDescending(x => x.IsHardEngineLock))
            sb.AppendLine($"- {item.ShortPromptLine}");
        sb.AppendLine("- *Snapshot note: `[L2.1]` is captured at turn start; in simultaneous-turn play, mid-turn incoming treaty (`EndWar`/etc.), agreement, gift, surrender, or demand proposals appear in `view_panel(tab=\"diplomacy\")` and enforce as hard locks before `end_turn`.*");

        string elimination=OccupationReading.Alert(view);
        if (elimination.Length!=0)sb.AppendLine("- "+elimination);

        var multiTurnNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNoticesForPolicy(view, ctx.BudgetPolicy);
        foreach (var mtNotice in multiTurnNotices)
            sb.AppendLine($"- {mtNotice}");

        // Batch 1 (P0-A) T7: battle telemetry supplement inside [L2.1]. The hard-lock lines above already
        // gate `end_turn`; this line only adds engine-real Round / battlefield coordinate / CanHumanInstantResolve
        // and the viewer-visible deployed BattleUnits (no foreign private fields, no fabricated 0/0 round).
        // Batch 3 (P12 guard): at guard level >=2 only the first 2 battles keep their full telemetry line.
        int maxBattleTelemetry = ctx.BudgetPolicy.ResolveMaxBattleTelemetry(v.Level);
        if (view.Military.ActiveBattles.Count > 0)
        {
            foreach (var battle in view.Military.ActiveBattles.Take(maxBattleTelemetry))
            {
                string title=BattleTurnPause.Current(view,battle) ? "Paused battle (recheck next turn)" : TacticalGuard.Participant(battle,m.EmpireIndex)
                    ? "Active Battle Telemetry (`battle_command`)" : EnginePanelInspector.ObservedThirdPartyBattle(view,battle)
                    ? "Observed battle (third party, no control)" : "Visible battle (control unconfirmed)";
                sb.AppendLine($"- **{title}** {EnginePanelInspector.FormatBattleTelemetryLine(battle, view, ctx.BudgetPolicy.IsHighCapacity)}{V065FollowupRenderFacts.FormatBattleReportPromptSuffix(battle, m.EmpireIndex)}");
            }
            if (view.Military.ActiveBattles.Count > maxBattleTelemetry)
                sb.AppendLine($"- *(+{view.Military.ActiveBattles.Count - maxBattleTelemetry} more active battle(s) — call `view_panel(tab=\"military\")`)*");
        }

        // Batch 2 (P0-B): viewer-participating / currently visible sieges get compact engine telemetry here so
        // `siege_command` has same-frame facts; a third party only sees the public siege summary. Sieges on
        // unseen tiles are absent from the DTO entirely (no under-fog count leak).
        var activeSieges = LiveMapDatabase.GetSafeActiveSieges(view);
        int maxSiegeTelemetry = ctx.BudgetPolicy.ResolveMaxSiegeTelemetry(v.Level);
        if (activeSieges != null && activeSieges.Count > 0)
        {
            int siegeShown = 0;
            foreach (var siege in activeSieges)
            {
                if (siege == null) continue;
                if (siegeShown >= maxSiegeTelemetry) break;
                string siegeLabel = !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16) ||
                    EnginePanelInspector.EvaluateLiveSiegeDecision(siege,view).AllowedSiegeCommands.Count!=0
                    ? "Active Siege Telemetry (`siege_command`)" : "Active Siege Telemetry";
                sb.AppendLine($"- **{siegeLabel}** {FormatActiveSiegeTelemetryLine(siege)}");
                siegeShown++;
            }
            if (activeSieges.Count > siegeShown)
                sb.AppendLine($"- *(+{activeSieges.Count - siegeShown} more visible siege(s) — call `view_panel(tab=\"military\")`)*");
        }

        // Round 14 (OPT 3.5): Deduplicate tool tutorials already in the System Prompt & OpenAI tool schemas.
        // Keep only the concise conditional `battle_preview` selector pointer when hostile targets/sieges are visible.
        if ((view.Military.VisibleForeignArmies != null && view.Military.VisibleForeignArmies.Count > 0) ||
            (activeSieges != null && activeSieges.Count > 0))
        {
            sb.AppendLine("- **Pre-Battle Preview**: `battle_preview(armyId=<ownArmyId>, targetArmyId=<visible hostile armyId>)` (or `targetCityId` for the city center / `targetX,targetY`). Direct from an adjacent tile, multi-turn approach via `maxTurns`. Read-only.");
        }

        if (previousTurnRejections != null && previousTurnRejections.Count > 0)
        {
            var boundedRejections = FormatBoundedPreviousTurnRejections(previousTurnRejections, maxItems: 8, maxItemChars: 180);
            if (boundedRejections.Count > 0)
                sb.AppendLine("- **Previous Turn Unresolved Tool Errors (Avoid Repeating)**: " + string.Join(" | ", boundedRejections));
        }

        // Batch 2 (P0-B) [L2.1]: compact pruned-tool summary (≤6 entries / ≤600 chars, reason → next step).
        // The caller (Orchestrator turn session) passes the dynamic palette exclusion reasons; when absent this
        // is a no-op so legacy prompt output stays byte-identical.
        string toolAvailabilitySummary = FormatToolAvailabilitySummary(ctx.ExcludedTools, view, ctx.BudgetPolicy);
        if (!string.IsNullOrEmpty(toolAvailabilitySummary))
            sb.AppendLine(toolAvailabilitySummary);
        sb.AppendLine();

        // =====================================================================
        // [L2.2] RECENT TURN NOTIFICATIONS
        // =====================================================================
        // Batch 3 (P8/P12): natural verbosity keeps up to 10 compact one-line notifications; guard level >=2
        // keeps only the 3 most recent (the full payload is always in the panels / [L2.1] hard locks).
        int maxNotifications = ctx.BudgetPolicy.ResolveMaxNotifications(v.Level);
        var (recentNotifLines, totalGroupedNotifs, totalNativeNotifs) = EnginePanelInspector.FormatPromptRecentNotificationLines(view, maxNotifications);
        if (recentNotifLines.Count > 0)
        {
            sb.AppendLine("## [L2.2] Recent Turn Notifications");
            if (totalNativeNotifs > recentNotifLines.Count || totalGroupedNotifs > recentNotifLines.Count)
                sb.AppendLine($"Showing {recentNotifLines.Count}/{totalGroupedNotifs} grouped alert rows ({totalNativeNotifs} native notices) — full list: `view_panel(tab=\"notifications\")`.");
            foreach (string line in recentNotifLines)
                sb.AppendLine(line);
            sb.AppendLine();
        }

        // =====================================================================
        // [L2.3] EMPIRE TOP-BAR: FAME, ERA STARS, TRAITS, ECONOMY & BREAKDOWNS
        // =====================================================================
        sb.AppendLine("## [L2.3] Empire Top-Bar: Fame, Era Stars, Active Traits & Macro Economy");
        var (endGameStatus, isLastTurn, isGameOver, endGameCauseTag) = ResolveEffectiveEndGameState(view);
        string turnLimitSuffix = ctx.MatchMaxTurns > 0 ? $" / {ctx.MatchMaxTurns}" : string.Empty;
        string turnClockPart = isLastTurn
            ? $"Turn=`{m.Turn}{turnLimitSuffix}`, **TurnsRemaining=`0` (FINAL TURN{endGameCauseTag} — match ends immediately at the end of THIS turn; highest cumulative Fame wins!)**"
            : (isGameOver
                ? $"Turn=`{m.Turn}{turnLimitSuffix}`, **MATCH ENDED (`EndGame`)**"
                : (ctx.MatchMaxTurns > 0
                    ? $"Turn=`{m.Turn} / {ctx.MatchMaxTurns}`, TurnsRemaining=`{Math.Max(0, ctx.MatchMaxTurns - m.Turn)}`"
                    : $"Turn=`{m.Turn}`"));
        string statusMeaning = isLastTurn
            ? $"**FINAL PLAYABLE TURN**{endGameCauseTag} — no subsequent turns remain after Turn {m.Turn}; match ends at end of this turn and highest cumulative Fame wins"
            : (isGameOver
                ? "match ended (`SandboxState_GameOver`)"
                : "`NotEnded` = match ongoing, even after `EndGameApproaching` advance warnings; flips to `LastTurn` [1 final playable turn] -> `EndGame` once a trigger actually completes");
        string? currentRules = !string.IsNullOrWhiteSpace(m.EndGame?.ActiveDefinitionName)
            ? m.EndGame.ActiveDefinitionName : m.EndGame?.DefinitionName;
        bool hasRuleList = m.EndGame?.Conditions?.Any(c => c != null && !c.IsHidden) == true;
        string endGameRulesDesc = currentRules == "EndGameDefinition_LastHumanStanding"
            ? "EndGameRules=`Last Human Standing`"
            : !string.IsNullOrWhiteSpace(currentRules) ? $"EndGameRules=`{currentRules}`" : "EndGameRules=unknown";
        int? effectiveEraLimit = m.EndGameEraLimit > 0 ? m.EndGameEraLimit
            : m.EndGame?.Conditions?.FirstOrDefault(c => c != null && !c.IsHidden && c.IsEnabled != false && c.EraLimit > 0)?.EraLimit;
        if (effectiveEraLimit.HasValue) endGameRulesDesc += $" | EndGameEraLimit=`Era {effectiveEraLimit.Value}`";
        endGameRulesDesc += hasRuleList ? " (see enabled conditions below)" : " (active conditions unknown)";
        string speed = m.GameSpeedMultiplier is float speedReading && speedReading>0 && float.IsFinite(speedReading) ?
            $"x{m.GameSpeedMultiplier:0.########}" : "unknown";
        sb.AppendLine($"- **Match Clock & End-Game Status**: {turnClockPart} | {endGameRulesDesc}, GameSpeed=`{speed}`, GlobalEndGameStatus=`{endGameStatus}` ({statusMeaning})");

        // Batch 2 (P0-B) [L2.3]: engine-truth end-game rules/status/progress (allowed EndGameSnapshot + read-only
        // L1 EndGameController). Enabled conditions are rule switches, never progress; rankings/FinalFame are only
        // rendered once the engine status is exactly `EndGame` (no early outcome leak). Empty for legacy bridges,
        // in which case the configuration-string fallback above remains the only end-game line.
        string endGameEngineLine = FormatEndGameEngineRulesLine(view, ctx.BudgetPolicy);
        if (!string.IsNullOrEmpty(endGameEngineLine))
            sb.AppendLine(endGameEngineLine);
        string endGameRankingsLine = FormatEndGameFinalRankingsLine(m.EndGame);
        if (!string.IsNullOrEmpty(endGameRankingsLine))
            sb.AppendLine(endGameRankingsLine);
        // Mercury always numbers Fame ranks from zero, even if the leading empire is unmet.
        const int rankOffset = 1;
        string ownRank1Based = (m.OwnFameRank + rankOffset)?.ToString() ?? "unknown";
        string standings = string.Join(" | ", (m.KnownFameStandings ?? new()).Where(s => s != null).OrderBy(s => s.Rank).Select(s =>
        {
            string eLabel = s.IsSelf
                ? $"YOU(E{s.EmpireIndex})"
                : string.IsNullOrWhiteSpace(s.EmpireName) ? $"E{s.EmpireIndex}"
                : s.EmpireName.Contains("Unknown", StringComparison.OrdinalIgnoreCase) ? $"Unmet(E{s.EmpireIndex})"
                : $"E{s.EmpireIndex} {OfficialEnglishLocalization.ToPureEnglishName(s.EmpireName)}";
            string starPart = string.Empty;
            if (ctx.PublicFameEraStars != null && ctx.PublicFameEraStars.TryGetValue(s.EmpireIndex, out var pubStars))
            {
                if (pubStars.EraStarsRequired > 0)
                {
                    bool nextUnl = s.IsSelf && ec.IsNextEraUnlocked==true;
                    starPart = $", EraStars `{HumankindArena.CliHost.EraDisplay.StarProgress(pubStars.EraStarsCount,pubStars.EraStarsRequired)}`{(nextUnl ? " [NextEraUnlocked]" : "")}";
                }
                else
                {
                    starPart = $", EraStars `{pubStars.EraStarsCount}`";
                }
            }
            else if (s.IsSelf && ec.EraStarsRequired > 0)
            {
                starPart = $", EraStars `{HumankindArena.CliHost.EraDisplay.StarProgress(ec.EraStarsEarned,ec.EraStarsRequired)}`{(ec.IsNextEraUnlocked==true ? " [NextEraUnlocked]" : "")}";
            }
            return $"#{(s.Rank + rankOffset)?.ToString() ?? "unknown"} {eLabel}: `{CityReadings.Text(TreasuryReading.Amount(s.Fame,s.FameExact))}` Fame (Era {s.EraIndex}{starPart}{(s.IsAlive ? "" : ", Eliminated")})";
        }));
        sb.AppendLine($"- **Fame & Standings**: OwnFame=`{CityReadings.Text(TreasuryReading.Amount(m.OwnFame,m.OwnFameExact))}` (Rank `#{ownRank1Based}`, FameBonus=`{m.FameGainBonus?.ToString("+0.###%;-0.###%;0%") ?? "unknown"}`) | {standings} | Details: `view_panel(tab=\"empire\")`");
        // Patrol #108 (FB#70): Native top-bar Treasury & Macro Economy (MoneyStock/Net, InfluenceStock/Net,
        // Science, Faith, Stability, Pollution & CityCap) ALWAYS render right under Fame & Standings BEFORE
        // the optional Next-Era Culture roster so PromptBudget MaxL23Chars compaction NEVER clips stocks!
        var shownTradeUpkeep = EnginePanelInspector.ExactTotalTradeUpkeep(view);
        string tradeUpkeepPart = shownTradeUpkeep.HasValue ? $", TradeUpkeep=`{EnginePanelInspector.TradeUpkeepText(shownTradeUpkeep)}/t`" : string.Empty;
        string bankruptFlag = TreasuryReading.BalanceBadge(view);
        string oldDebt = !TreasuryReading.PlayerLedger(view) && e.ConsecutiveTurnsInMoneyDeficit is int ended ?
            $", ConsecutiveBankruptTurns=`{ended}`" : "";
        string infEra0Note = ec.CurrentEraIndex == 0 && e.CityCounts?.SettlementCount is not > 0 ? ", Era 0: gained via Curiosities/Events" : "";
        string era0TribeFoodSummary = ec.CurrentEraIndex == 0
            ? EnginePanelInspector.FormatNeolithicOwnTribeFoodSummary(view)
            : string.Empty;
        string control=OccupationReading.Status(view);
        if (control.Length!=0)sb.AppendLine("- "+control);
        string zeroSettYieldNote = CityControlVisibility.Bound(view) && e.CityCounts?.SettlementCount==0 && ec.CurrentEraIndex>0
            ? " [0 controlled settlements. Use the current empire totals and the separate city-control counts.]"
            : (ec.CurrentEraIndex == 0
                ? (!string.IsNullOrEmpty(era0TribeFoodSummary)
                    ? $" | Neolithic Tribe Food (per nomadic army toward spawning an extra Tribe unit; no City Food/t in Era 0): {era0TribeFoodSummary}"
                    : (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 9)
                        ? " | Neolithic Tribe Food: accumulates per nomadic army from Food Curiosities/hunts toward spawning an extra Tribe unit (no per-army GrowthStock currently reported)"
                        : " | Neolithic Tribe Food: accumulates per nomadic army from Food Curiosities/hunts toward spawning an extra Tribe unit (no City Food/t in Era 0; per-army GrowthStock readout scheduled for Bridge v0.6.9)"))
                : string.Empty);
        string pollutionDisabledTag = EnginePanelInspector.IsPollutionEndGameDisabledWithActiveAtmosphere(view)
            ? " [EndGame trigger DISABLED; Atmosphere tiers active]"
            : (EnginePanelInspector.IsPollutionDisabledInMatch(view) ? " [DISABLED in this match]" : string.Empty);
        string occupiedStabilityNote = EnginePanelInspector.StabilityScope(view);
        sb.AppendLine($"- **Macro Yields & Stocks**: Money=`{TreasuryReading.Stock(BalanceReading.Money(e))}`{bankruptFlag} (`{TreasuryReading.Rate(TreasuryReading.MoneyNet(e))}/t`, ArmyUpkeep=`{TreasuryReading.UnitExpense(view)}/t`{tradeUpkeepPart}{oldDebt}) | Influence=`{TreasuryReading.Stock(BalanceReading.Influence(e))}` (`{TreasuryReading.Rate(TreasuryReading.InfluenceNet(e))}/t`{infEra0Note}) | Science=`{TreasuryReading.Rate(TreasuryReading.Science(e))}/t` | Faith={EnginePanelInspector.FormatEmpireFaithSummary(view)} (spread pressure only — no Faith stock) | Sway=`{CityReadings.Text(TreasuryReading.Amount(e.SwayStock,e.SwayStockExact))}` | EmpireStability=`{EnginePanelInspector.Reading(e.Stability)}%` ({occupiedStabilityNote}{EnginePanelInspector.OrderThresholdText(view)}, RevPoints=`{EnginePanelInspector.Reading(e.RevolutionPointStock)}` `{EnginePanelInspector.Reading(e.RevolutionPointNet,true)}/t`) | Pollution: Empire=`{EnginePanelInspector.Reading(e.EmpirePollutionNet, true, e.EmpirePollutionNetExact)}/t` (`{EnginePanelInspector.Reading(e.EmpirePollutionStock, false, e.EmpirePollutionStockExact)}`), Global=`{EnginePanelInspector.Reading(e.GlobalPollutionStock, false, e.GlobalPollutionStockExact)}/{EnginePanelInspector.Reading(e.GlobalEndGamePollutionThreshold, false, e.GlobalEndGamePollutionThresholdExact)}` (`{EnginePanelInspector.Reading(e.GlobalPollutionNet, true, e.GlobalPollutionNetExact)}/t`){pollutionDisabledTag}{zeroSettYieldNote}");
        EnginePanelInspector.AppendEmpireMoneyReconciliation(sb, view, deferTailOverflow: true);
        decimal? totalEmpirePop = EnginePanelInspector.ResolveNativeTotalPopulation(view);
        decimal? nativeUnits = EnginePanelInspector.ResolveNativeUnitsCount(view);
        bool modernPop = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20) || e.TotalPopulationAndUnitsExact.HasValue;
        string popPart = modernPop
            ? (nativeUnits.HasValue
                ? $"TotalPop=`{EnginePanelInspector.FormatPopulationReading(totalEmpirePop)}` (Units=`{EnginePanelInspector.FormatPopulationReading(nativeUnits)}`)"
                : $"TotalPop=`{EnginePanelInspector.FormatPopulationReading(totalEmpirePop)}`")
            : $"TotalPop=`{EnginePanelInspector.FormatPopulationReading(totalEmpirePop)}` (Cities=`{e.TotalCitiesPopulation}`, Armies=`{EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(view)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}`)";
        string occupiedCapNote=CityControlVisibility.Bound(view) && e.CityCounts is { } counts
            ? " | "+EnginePanelInspector.FormatCityCounts(counts)
            : " | UI occupation and capture counts unavailable.";
        sb.AppendLine($"- **Cities & City Cap Parameters**: `CityCountingTowardCap = {e.CityCountingTowardCap} / {e.CityCap}`{occupiedCapNote} | Live `CulturalInfluenceCityCapUpkeep = {EnginePanelInspector.Reading(e.CulturalInfluenceCityCapUpkeep)}` Influence/turn (ExtraCityTurns=`{e.ConsecutiveTurnsWithExtraCities}`) | {popPart} | CanAttachOutposts=`{e.CanAttachCamps}`");
        // v0.6.5 follow-up (P1-6 / SRC-050): viewer-owned EmpireInfo UI facts (agents / research stock /
        // resource access / stability / capital / unlocks). Conditional on non-default values (≤3 lines);
        // an empty legacy DTO renders nothing.
        foreach (string empireInfoLine in V065FollowupRenderFacts.BuildEmpireInfoExtraLines(m.EmpireInfo, compact: true, view, ctx.BudgetPolicy.IsHighCapacity))
            sb.AppendLine(empireInfoLine);
        var validStars = ec.EraStars
            .Where(EraProgress.Visible)
            .ToList();
        int categoryStarsEarned = validStars.Sum(st => st.UnlockedLevel);
        bool isFinalEra = CurrentRulesPanel.IsFinalEraReached(view, null);
        var catchupStarsEarned = EraProgress.CatchUpLevel(view);
        string catchupHeaderTag = catchupStarsEarned > 0
            ? (categoryStarsEarned + catchupStarsEarned == ec.EraStarsEarned
                ? $" (CategoryStars=`{categoryStarsEarned}` + Competitive Spirit Catch-Up=`+{catchupStarsEarned}`)"
                : $" (Visible category stars=`{categoryStarsEarned}`, Competitive Spirit Catch-Up=`+{catchupStarsEarned}`)")
            : (!isFinalEra && ec.CurrentEraIndex >= 1 && ec.IsNextEraUnlocked==false
                ? $" (CatchUp=`{catchupStarsEarned?.ToString() ?? "unknown"}` held — {EraCatchUp.Describe(m)})" : string.Empty);
        string affGuide = LiveSocietyReadout.Current(view) ? AffinityChoicePanel.Guide(view) :
            FormatAffinityOrientationGuide(ec.AffinityOrientation, ec.AffinityStatus);
        var advance = ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", view);
        string nextChoiceTag = advance.IsAvailable
            ? " (mirrors `advance_era` — no separate faction evolution action)"
            : string.Empty;
        string starProgressText = isFinalEra && ec.EraStarsEarned >= 0
            ? $"{ec.EraStarsEarned} earned (final era — no further era evolution)"
            : HumankindArena.CliHost.EraDisplay.StarProgress(ec.EraStarsEarned, ec.EraStarsRequired);
        // A final-era description alone does not disclose the numeric requirement.
        string requiredTag = isFinalEra && m.BridgeVersion == "0.6.20" &&
            ec.EraStarsEarned >= 0 && ec.EraStarsRequired == 0 && ec.IsNextEraUnlocked == false
            ? $" | EraStarsRequired=`{ec.EraStarsRequired}`" : string.Empty;
        sb.AppendLine($"- **Culture & Era Status**: {curCulture} (Affinity=`{ec.AffinityOrientation}`{(string.IsNullOrEmpty(affGuide) ? "" : $" [{affGuide}]")}, AffinityStarFameMult=`x{CityReadings.Text(CityReadings.Value(ec.CulturalEraStarFameMultiplierExact, ec.CulturalEraStarFameMultiplier))}`) | EraStars=`{starProgressText}`{requiredTag}{catchupHeaderTag} | NextEraUnlocked=`{ec.IsNextEraUnlocked?.ToString() ?? "unknown"}` | NextFactionChosen=`{ec.HasChosenNextFaction}`{nextChoiceTag}{(string.IsNullOrWhiteSpace(ec.NextFactionName) ? "" : $" (`{ec.NextFactionName}`)")}");

        // R23 (P1-2): Hoist Strategic & Luxury Resource Ledger ABOVE Era Star Categories so Oil/Aluminium/Uranium
        // are never silently chopped off by MaxL23Chars compaction in Era 5-6 matches with maxed stars.
        var visibleResources = e.Resources.Where(r => ResourceLedger.Visible(view, r))
            .OrderByDescending(r => r.IsStrategic).ToList();
        if (visibleResources.Count > 0)
        {
            string resSummary = string.Join("; ", visibleResources.Select(r =>
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName) ?? r.Name;
                var offers = ResourceLedger.Offers(view, r);
                string bought = offers.Bought is int quantity ? $", Bought=`{quantity}`" : "";
                string supply = offers.OpenCapacity is int supplyCount ? $", OpenOfferCapacity=`{supplyCount}` before budget" : "";
                string extraction = r.IsExtractionUnlocked switch { true => "", false => "[Extraction locked]", _ => "[Extraction unknown]" };
                string receipts = EnginePanelInspector.ResourceReceiptText(view, r, compact: true);
                return $"{title}({r.Name},{(r.IsStrategic ? "Strat" : "Lux")}): Access=`{ResourceLedger.Total(r)}`, " +
                    EnginePanelInspector.FormatOwnResourceAccessSummary(view, r, compact: true) + bought + receipts + extraction + supply +
                    V065FollowupRenderFacts.FormatResourceAvailabilityTag(r, compact: true);
            }));
            const string ledgerHeader = "- **Empire Strategic & Luxury Resource Ledger** (`Access` = TotalAccessCount, `OwnAccesses` = district / owned access units, `Bought` = licenses, receipts can differ, `view_panel(tab=\"economy\")`): ";
            int fullLedgerBudget = ctx.BudgetPolicy.ResolveMaxResourceLedgerChars() - ledgerHeader.Length;
            if (resSummary.Length > Math.Max(360, fullLedgerBudget))
            {
                int stratCount = visibleResources.Count(r => r.IsStrategic);
                int maxResources = Math.Min(visibleResources.Count, Math.Max(4, stratCount + 2));
                var shown = visibleResources.Take(maxResources).Select(r =>
                {
                    string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName) ?? r.Name;
                    string received = EnginePanelInspector.ResourceReceiptText(view, r, compact: true);
                    return $"{rTitle}({r.Name}): Access=`{ResourceLedger.Total(r)}`{received}" +
                        (r.IsExtractionUnlocked == false ? "[Extraction locked]" : "") +
                        (r.IsResourceUnlocked == false ? "[UnlockPending]" : "") + (r.IsWondrous == true ? "[Wondrous]" : "");
                });
                resSummary = string.Join("; ", shown) + (visibleResources.Count > maxResources ? $"; +{visibleResources.Count - maxResources} more (full ledger: `view_panel(tab=\"economy\")`)" : string.Empty);
            }
            sb.AppendLine(ledgerHeader + resSummary);
        }

        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);

        // R24 (C-P0-2): Hoist Era Star Categories + ERA TRANSITION UNLOCKED + use_affinity ahead of
        // Permanent Legacy Traits and deferred upkeep/license tail overflow so Guard 0 & Guard 2 never clip them.
        if (validStars.Count > 0)
        {
            var ownCityTerrIds = view.Settlements
                .Where(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                .SelectMany(s =>
                {
                    var ids = new List<int>(s.AttachedTerritoryIndices ?? new List<int>());
                    if (s.MainTerritoryIndex >= 0) ids.Add(s.MainTerritoryIndex);
                    return ids;
                })
                .Distinct()
                .OrderBy(id => id)
                .ToList();

            bool isEra0Neolithic = ec.CurrentEraIndex == 0;
            string starStrip = string.Join("; ", validStars.Select(st =>
            {
                bool isPrehistoricStar = isEra0Neolithic || (st.DefinitionName?.Contains("Prehistoric", StringComparison.OrdinalIgnoreCase) ?? false);
                string catLabel = isPrehistoricStar
                    ? EnginePanelInspector.FormatEra0NeolithicStarShortLabel(st)
                    : (!string.IsNullOrWhiteSpace(st.LocalizedOrientation)
                        ? st.LocalizedOrientation.Trim()
                        : OfficialEnglishLocalization.ToPureEnglishName(st.Orientation, st.DefinitionName));
                string affBadge = EnginePanelInspector.IsAffinityEraStar(st, ec.AffinityOrientation) ? " [AFFINITY]" : string.Empty;
                bool expBelowPeak = string.Equals(st.Orientation, "Expansionist", StringComparison.OrdinalIgnoreCase) &&
                                    ownCityTerrIds.Count > 0 &&
                                    EraProgress.Score(st) is decimal expScore &&
                                    ownCityTerrIds.Count < expScore;
                string expPeakNote = expBelowPeak
                    ? $" [LiveCityTerrs=`{ownCityTerrIds.Count}` ({string.Join(",", ownCityTerrIds.Select(id => $"#{id}"))}); PeakHighWater=`{EraProgress.ScoreText(st)}` — live City territories must exceed `{EraProgress.ScoreText(st)}` to increment]"
                    : string.Empty;
                bool isMaxed = st.MaxLevel > 0 && st.UnlockedLevel >= st.MaxLevel;
                if (!isMaxed && st.IsLocked==true)
                    return $"{catLabel}{affBadge} Lvl {st.UnlockedLevel}/{st.MaxLevel} (Score={EraProgress.ScoreText(st)}, LOCKED){expPeakNote}";
                if (isMaxed)
                {
                    string overflowNote = EraProgress.Score(st) is < 0m
                        ? " — native FixedPoint Int32 wraparound; star remains MAXED"
                        : string.Empty;
                    return $"{catLabel}{affBadge}: Lvl `{st.UnlockedLevel}/{st.MaxLevel}` (Score=`{EraProgress.ScoreText(st)}`, MAXED{overflowNote}){expPeakNote}";
                }

                string extraTiers = string.Empty;
                if (st.AllThresholds != null && st.AllThresholds.Count > st.UnlockedLevel + 1)
                {
                    var remTiers = new List<string>();
                    for (int ti = st.UnlockedLevel + 1; ti < st.AllThresholds.Count; ti++)
                        remTiers.Add($"L{ti + 1}:{CityReadings.Text(EraProgress.Threshold(st, ti))}");
                    if (remTiers.Count > 0)
                        extraTiers = $" | {string.Join(", ", remTiers)}";
                }
                string needTag;
                if (expBelowPeak && EraProgress.Target(st) is decimal expTgt && ownCityTerrIds.Count < expTgt)
                {
                    decimal liveNeed = Math.Max(0m, expTgt - ownCityTerrIds.Count);
                    string liveNeedTxt = liveNeed.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    string tgtTxt = expTgt.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    needTag = $" [need +{liveNeedTxt} live City terrs to reach {tgtTxt}]";
                }
                else
                {
                    var remNeed = EraProgress.Target(st) - EraProgress.Score(st);
                    needTag = remNeed > 0 ? $" [need `+{remNeed:0.###}`]" : string.Empty;
                }
                return $"{catLabel}{affBadge}: Lvl `{st.UnlockedLevel}/{st.MaxLevel}` (`{EraProgress.ScoreText(st)}/{EraProgress.TargetText(st)}`{extraTiers}, NextFame=`{EraProgress.Reward(st)}`){needTag}{expPeakNote}";
            }));
            if (catchupStarsEarned > 0)
            {
                starStrip += $"; **Competitive Spirit [Catch-Up]**: `+{catchupStarsEarned}` star(s) earned (Fame not reported), {EraCatchUp.Describe(m)}";
            }
            if (isEra0Neolithic)
            {
                sb.AppendLine($"- **Neolithic Era Stars**: {EraProgress.OpeningObjectives(view)} {starStrip}");
            }
            else
            {
                if (LiveEraReadout.Current(view))
                {
                        sb.AppendLine($"- **Era Star Categories** (current observations; `Merchant` accrues positive `MoneyNet` income ONLY per turn at turn start — lump-sum Money gains credit `MoneyStock` only and do NOT increment the `Merchant` Era Star; spending Money Stock never subtracts) {starStrip}");
                    if(EraProgress.InfluenceNote(view) is {Length:>0} influence)
                        sb.AppendLine("- "+influence);
                }
                else
                    sb.AppendLine($"- **Era Star Categories** (counters are match-cumulative / live totals with thresholds raised above your Era-entry baseline — strict engine values; every unmaxed `NextFame` is an active current-Era tier reward (not a placeholder — actual reachability depends on your empire's progress before match end); `NextFame` = exact Fame awarded for reaching the next single tier `L{{lvl+1}}`, **already multiplied by `(1 + FameGainBonus)`** [additive percentage points — do not re-multiply; NOT cumulative; the engine applies category modifiers, then `x (1 + FameGainBonus)`]; `Merchant` accrues positive `MoneyNet` income ONLY per turn at turn start (`SimulationEvent_NewTurnBegin` -> `AccumulateIfPositive(MoneyNet)`) — lump-sum Money gains (Power Investor, one-time trade sales, curiosities, ransacks, events) credit `MoneyStock` only and do NOT increment the `Merchant` Era Star; spending Money Stock never subtracts): {starStrip}");
            }
        }

        if (LiveEraReadout.Transition(view) is {Length:>0} transition)sb.AppendLine("- "+transition);
        if (advance.IsAvailable)
        {
            sb.AppendLine("- **ERA TRANSITION UNLOCKED (`advance_era` tool active) — Available Next-Era Cultures** *(simultaneous turns: another empire may claim a culture earlier in the same turn before you confirm)*:");
            // Batch 3 (P5/P12): bounded option list (the full roster is always in view_panel(tab="cultures")).
            var availableCultureOptions = ec.NextEraCultureOptions.Where(x => x.IsAvailable &&
                         !string.Equals(x.FactionName, ec.CurrentFactionName, StringComparison.OrdinalIgnoreCase)).ToList();
            int maxCultureOptions = ctx.BudgetPolicy.ResolveMaxCultureOptions(v.Level);
            foreach (var c in availableCultureOptions.Take(maxCultureOptions))
            {
                string traitStr;
                if (c.LegacyTraits is { Count: > 0 })
                {
                    var nativeEffects = (c.LegacyTraitEffects ?? new List<string>())
                        .Select(OfficialEnglishLocalization.SanitizeLiveEffectLine)
                        .Where(l => !string.IsNullOrWhiteSpace(l))
                        .Select(l => l!)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (c.LegacyTraits.Count == 1 && nativeEffects.Count > 0)
                    {
                        string fxJoined = EnginePanelInspector.TruncateWonderTextAtWordBoundary(string.Join("; ", nativeEffects), 360);
                        traitStr = $"{CultureCardText.Title(c.LegacyTraits[0])} ({fxJoined})";
                    }
                    else
                    {
                        traitStr = string.Join(", ", c.LegacyTraits.Select(t => CultureCardText.Summary(t, allowLegacyDb: !live0620)));
                    }
                }
                else
                {
                    traitStr = !string.IsNullOrWhiteSpace(c.LegacyTraitName)
                        ? c.LegacyTraitName + (c.LegacyTraitEffects is { Count: > 0 } ? " (" + string.Join(", ", c.LegacyTraitEffects) + ")" : "")
                        : "unknown";
                }
                string eqStr = c.EmblematicQuarters is {Count:>0}
                    ? " | EQ "+string.Join(", ", c.EmblematicQuarters.Select(CultureCardText.Title))
                    : !string.IsNullOrWhiteSpace(c.EmblematicQuarterName) ? " | EQ "+c.EmblematicQuarterName : "";
                string euStr = c.EmblematicUnitNames.Count > 0
                    ? $" | EU: {string.Join(", ", c.EmblematicUnitNames.Select(u => OfficialEnglishLocalization.FormatDefinitionLabel(null, u)))}"
                    : "";
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.FactionName)} [`{c.Orientation}`] | Trait {traitStr}{eqStr}{euStr} | id=`{c.FactionName}`");
            }
            if (availableCultureOptions.Count > maxCultureOptions)
                sb.AppendLine($"  - *(+{availableCultureOptions.Count - maxCultureOptions} more available Culture(s) — full roster in `view_panel(tab=\"cultures\")`)*");
            var claimedCultures = ec.NextEraCultureOptions
                .Where(x => !x.IsAvailable &&
                            !string.Equals(x.FactionName, ec.CurrentFactionName, StringComparison.OrdinalIgnoreCase) &&
                            (x.Status ?? string.Empty).Contains("LockedByOthers", StringComparison.OrdinalIgnoreCase))
                .Select(x => OfficialEnglishLocalization.FormatDefinitionLabel(x.LocalizedName, x.FactionName))
                .ToList();
            if (claimedCultures.Count > 0)
            {
                sb.AppendLine($"  - **Already Claimed by Other Empires (unselectable)**: {string.Join(", ", claimedCultures)}");
            }
            if (ec.NextEraCultureOptions.Any(c => c.IsAvailable && string.Equals(c.FactionName, ec.CurrentFactionName, StringComparison.OrdinalIgnoreCase)))
                sb.AppendLine($"  - **Transcendence Option**: `advance_era(transcend=true)` retains your current Culture {curCulture}.");
        }
        else if (ec.IsNextEraUnlocked==true && !ec.HasChosenNextFaction)
        {
            sb.AppendLine($"- **Era transition unavailable** ({advance.Reason}).");
        }

        if (LiveSocietyReadout.Current(view))
        {
            var targets=AffinityChoicePanel.OverviewForPolicy(view, ctx.BudgetPolicy, v.Level >= 2 ? 4 : 8);
            var activeMode = ec.AffinityTargets?.Targets.FirstOrDefault(t => t != null && t.ToggledOn == true);
            string activeModeNote = activeMode != null
                ? $" | **ActiveModeCity=`{activeMode.TargetId}`** (max 1 city empire-wide; post-off cooldown=`{activeMode.CooldownDuration?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}t`)"
                : string.Empty;
            var affEval = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
            string affGateNote = !affEval.IsAvailable && !string.IsNullOrWhiteSpace(affEval.Reason)
                ? $" — *`use_affinity` unavailable (`{affEval.Reason}`)*"
                : string.Empty;
            if (targets.Length>0 || activeModeNote.Length>0 || affGateNote.Length>0)
                sb.AppendLine($"- **`use_affinity` Target Legality** (`{ec.AffinityOrientation}`) {targets}{activeModeNote}{affGateNote}");
        }
        else if (ec.AffinityStatus.Count > 0)
        {
            bool isMerchantAff = string.Equals(ec.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
            bool isToggledModeAffinity = string.Equals(ec.AffinityOrientation, "Builder", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(ec.AffinityOrientation, "Scientist", StringComparison.OrdinalIgnoreCase);
            bool isToggledModeActive = ec.AffinityStatus.TryGetValue("IsToggledOn", out string? togVal) &&
                                       string.Equals(togVal, "True", StringComparison.OrdinalIgnoreCase);
            ec.AffinityStatus.TryGetValue("CooldownDuration", out string? rawTotalDur);
            int parsedTotalDur = 0;
            bool hasTotalDur = !string.IsNullOrWhiteSpace(rawTotalDur) && int.TryParse(rawTotalDur.Trim(), out parsedTotalDur) && parsedTotalDur > 0;
            int parsedActRem = 0;
            bool hasActRem = ec.AffinityStatus.TryGetValue("ActiveTurnsRemaining", out string? rawActRem) &&
                             !string.IsNullOrWhiteSpace(rawActRem) && int.TryParse(rawActRem.Trim(), out parsedActRem) && parsedActRem > 0;
            bool hasCooldownTurnsKey = ec.AffinityStatus.ContainsKey("CooldownTurns");
            var activeModeCity = view.Settlements.FirstOrDefault(s =>
                s.IndustryModeActive || s.ScienceModeActive ||
                (!string.IsNullOrWhiteSpace(s.CityFlags) &&
                 (s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase) ||
                  s.CityFlags.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase))));
            var cleanAff = ec.AffinityStatus
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && !kv.Value.StartsWith("Amplitude.", StringComparison.Ordinal))
                .Where(kv=>ec.AffinityTargets==null || kv.Key is not ("CityEligibility" or "FailureFlags" or "CanAffordPop"))
                .Where(kv => !(hasTotalDur && hasCooldownTurnsKey && kv.Key.Equals("CooldownDuration", StringComparison.OrdinalIgnoreCase)))
                .Select(kv =>
                {
                    if (kv.Key.Equals("CityEligibility", StringComparison.OrdinalIgnoreCase))
                    {
                        if (isToggledModeAffinity && isToggledModeActive && activeModeCity != null)
                        {
                            string activeGuidStr = activeModeCity.SettlementGuid.ToString();
                            var parts = kv.Value.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                .Select(raw =>
                                {
                                    string p = raw.Trim();
                                    int colon = p.IndexOf(':');
                                    if (colon <= 0) return p;
                                    string cid = p[..colon].Trim();
                                    string st = p[(colon + 1)..].Trim();
                                    if (!string.Equals(cid, activeGuidStr, StringComparison.OrdinalIgnoreCase) &&
                                        st.Contains("ActionAlreadyPerformed", StringComparison.OrdinalIgnoreCase))
                                    {
                                        return $"{cid}:SlotHeldByOtherCity(active=cityId:{activeGuidStr}; raw=ActionAlreadyPerformed)";
                                    }
                                    if (string.Equals(cid, activeGuidStr, StringComparison.OrdinalIgnoreCase) &&
                                        st.Equals("Ready", StringComparison.OrdinalIgnoreCase))
                                    {
                                        return $"{cid}:Ready[ActiveModeCity—ToggleOFF]";
                                    }
                                    return $"{cid}:{V065RenderFacts.HumanizeAffinityFailureFlags(st, view, compact: true)}";
                                });
                            return $"CityEligibility=`{string.Join("; ", parts)}`";
                        }
                        return $"CityEligibility=`{V065RenderFacts.HumanizeAffinityCityEligibility(kv.Value, view, compact: true)}`";
                    }
                    if (kv.Key.Equals("FailureFlags", StringComparison.OrdinalIgnoreCase))
                        return $"FailureFlags=`{V065RenderFacts.HumanizeAffinityFailureFlags(kv.Value, view, compact: true)}`";
                    if (isMerchantAff && kv.Key.Equals("MoneyCost", StringComparison.OrdinalIgnoreCase))
                        return $"InfluenceCost=`{kv.Value}`";
                    if (isMerchantAff && kv.Key.Equals("Ability", StringComparison.OrdinalIgnoreCase))
                        return "Ability=`merchant_power_investor` · choose one current investment quote by x,y. A new extractor and an existing extractor have different effects." ;
                    if (isMerchantAff && kv.Key.Equals("OwnDepositMoneyGain", StringComparison.OrdinalIgnoreCase))
                        return $"OwnDepositPayout=`+{kv.Value}` Money";
                    if (kv.Key.Equals("CooldownTurns", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(kv.Value.Trim(), out int cdRem))
                    {
                        if (isToggledModeActive)
                        {
                            // Engine IL (DepartmentOfTheInterior.GetCityModeRemainingCooldownDuration) + live T311->T312 proof:
                            // Turning the mode OFF (either manual toggle-off or auto-expiry) resets turnToggleCityMode = Sandbox.Turn,
                            // starting the FULL CooldownDuration (e.g. 10t) AFTER deactivation — NOT concurrently!
                            if(!hasTotalDur)return "PostDeactivationCooldown=unreported. Inspect the active city for timers.";
                            int postCd = parsedTotalDur;
                            if (hasActRem)
                            {
                                int expireTurn = m.Turn + parsedActRem;
                                return $"PostDeactivationCooldown=`{postCd}t` (starts AFTER mode turns off — if left until auto-expiry Turn `{expireTurn}`, next activation Ready Turn `{expireTurn + postCd}`; if toggled off now, Ready Turn `{m.Turn + postCd}`)";
                            }
                            return $"PostDeactivationCooldown=`{postCd}t` (starts AFTER mode turns off — full `{postCd}`-turn cooldown begins upon deactivation/auto-expiry)";
                        }
                        string durTag = hasTotalDur
                            ? (isToggledModeAffinity ? $" of {parsedTotalDur}t post-deactivation cooldown" : $" of {parsedTotalDur}t full cycle")
                            : string.Empty;
                        if (cdRem > 0)
                        {
                            int readyTurn = m.Turn + cdRem;
                            return hasTotalDur
                                ? $"CooldownRemaining=`{cdRem} turn(s) until ready{durTag}` (Ready Turn `{readyTurn}`)"
                                : $"CooldownRemaining=`{cdRem} turn(s) until ready` (CooldownTurns=`{cdRem}`) [remaining turns until ready, NOT full cooldown cycle] (Ready Turn `{readyTurn}`)";
                        }
                        if(ec.AffinityTargets!=null)return "CooldownRemaining=`0`. Check target eligibility.";
                        return hasTotalDur
                            ? (isToggledModeAffinity
                                ? $"CooldownRemaining=`0` (Ready; `{parsedTotalDur}t` post-deactivation cooldown after mode turns off)"
                                : $"CooldownRemaining=`0` (Ready; full cycle `{parsedTotalDur}t`)")
                            : "CooldownRemaining=`0` (Ready)";
                    }
                    if (kv.Key.Equals("ActiveTurnsRemaining", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(kv.Value.Trim(), out int actRem) && actRem > 0)
                    {
                        return $"ActiveTurnsRemaining=`{actRem}` (auto-expires Turn `{m.Turn + actRem}`)";
                    }
                    return $"{kv.Key}=`{kv.Value}`";
                })
                .ToList();
            if (cleanAff.Count > 0)
            {
                var (affAvail, affReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", view);
                string affStateTag = !affAvail && ec.CurrentEraIndex >= 1
                    ? (affReason.StartsWith("BridgeV063DepositIndexUnavailable", StringComparison.Ordinal)
                        ? " — *`use_affinity` (`merchant_power_investor`) intentionally unmounted on Bridge v0.6.3: `OrderResourceDepositInvestmentBuyout` requires global engine `DepositIndex`, which Bridge v0.6.3 omitted (`ResourceDepositIndex=-1`); build/buyout extractors via `city_queue` / `city_buyout` instead*"
                        : $" — *`use_affinity` dynamically hidden (`{affReason}`)*")
                    : string.Empty;
                string modeCapNote = activeModeCity != null
                    ? (affAvail
                        ? $" | **ActiveModeCity=`{MapIdentity.Name(activeModeCity.Name, $"City_{activeModeCity.SettlementGuid}")}` (`cityId={activeModeCity.SettlementGuid}` — max 1 City at a time empire-wide; `use_affinity` on `cityId={activeModeCity.SettlementGuid}` toggles it OFF early [starting full post-deactivation cooldown], while other Cities stay blocked until turned off)**"
                        : $" | **ActiveModeCity=`{MapIdentity.Name(activeModeCity.Name, $"City_{activeModeCity.SettlementGuid}")}` (`cityId={activeModeCity.SettlementGuid}` — max 1 City at a time empire-wide; cannot activate on another City until toggled off)**")
                    : string.Empty;
                sb.AppendLine($"- **Culture Affinity Ability (`use_affinity`)**: {string.Join(", ", cleanAff)}{modeCapNote}{affStateTag}");
                // v0.6.5 (P1-7 / ACT-01): explicit legal-target + budget/cooldown echo for the affinity
                // ability, so the model targets a legal own City/territory/army on the first try.
                string affinityTargetLine = V065RenderFacts.FormatAffinityTargetAvailability(view);
                if (!string.IsNullOrEmpty(affinityTargetLine))
                {
                    sb.AppendLine($"  - **`use_affinity` Target Legality** (`{ec.AffinityOrientation}`): {affinityTargetLine}");
                    if (ec.AffinityTargets != null)
                    {
                        string guide = AffinityChoicePanel.Guide(view);
                        if (!string.IsNullOrEmpty(guide))
                            sb.AppendLine($"  - {guide}");
                    }
                }
            }
        }

        foreach (var legacy in EraProgress.LegacyChoices(view, detailed: false)) sb.AppendLine(legacy);
        if (ec.LegacyTraitNames.Count > 0)
        {
            string traits = string.Join("; ", ec.LegacyTraitNames.Select(lt =>
            {
                string lbl = OfficialEnglishLocalization.FormatDefinitionLabel(null, lt);
                string? desc = live0620
                    ? OfficialEnglishLocalization.ResolveOfficialLocalizationText(lt, 95)
                    : OfficialEnglishLocalization.ResolveOfficialDescription(lt, 95);
                return string.IsNullOrWhiteSpace(desc) ? lbl : $"{lbl}: {desc}";
            }));
            // Batch 3 (P5): long trait stacks keep every trait name but fold effect prose into view_panel(economy).
            if (v.Level >= 2 || traits.Length > ctx.BudgetPolicy.ResolveMaxLegacyTraitsChars())
            {
                string traitNames = string.Join(", ", ec.LegacyTraitNames.Select(lt => OfficialEnglishLocalization.FormatDefinitionLabel(null, lt)));
                sb.AppendLine($"- **Permanent Legacy Traits** ({ec.LegacyTraitNames.Count}, all active; full effect text in `view_panel(tab=\"economy\")` / `read_manual(\"01\")`): {traitNames}");
            }
            else
            {
                sb.AppendLine($"- **Permanent Legacy Traits**: {traits}");
            }
        }

        if (ctx.BudgetPolicy.IsHighCapacity && TreasuryReading.PlayerLedger(view))
        {
            string topUpkeep = TreasuryReading.FormatTopMilitaryUpkeepRollup(view, maxEntries: null, highCapacity: true);
            if (topUpkeep.Length > 0) sb.AppendLine(topUpkeep);
            EnginePanelInspector.AppendShortSuppliedForeignLicensesSummary(sb, view);
        }
        else TreasuryReading.AppendDeferredMoneyTail(sb, view);

        // Batch 3 (P5): bounded Top-N + Other=N breakdowns (aggregate reconciles to the engine total); the full
        // modifier list is always in view_panel(economy). Small fixture lists are unchanged.
        int empireBreakdownTopN = PromptBudget.ResolveEmpireBreakdownTopN(v, ctx.BudgetPolicy);
        AppendBreakdownLineIfPresent(sb, "Engine Money Breakdown", TreasuryReading.OtherMoneyLines(view), empireBreakdownTopN, "view_panel(tab=\"economy\")");
        AppendBreakdownLineIfPresent(sb, "Engine Influence Breakdown", e.InfluenceBreakdown, empireBreakdownTopN, "view_panel(tab=\"economy\")");
        AppendBreakdownLineIfPresent(sb, "Engine Science Breakdown", e.ScienceBreakdown, empireBreakdownTopN, "view_panel(tab=\"economy\")");
        AppendBreakdownLineIfPresent(sb, "Engine Faith Breakdown", e.FaithBreakdown, empireBreakdownTopN, "view_panel(tab=\"economy\")");
        sb.AppendLine();

        return sb.ToString().TrimEnd();
    }

    internal static List<string> FormatBoundedPreviousTurnRejections(
        IReadOnlyList<string> rejections,
        int maxItems = 8,
        int maxItemChars = 180)
    {
        var uniqueReversed = new List<string>(Math.Min(maxItems, rejections.Count));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = rejections.Count - 1; i >= 0 && uniqueReversed.Count < maxItems; i--)
        {
            string? raw = rejections[i];
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string singleLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (singleLine.Length == 0) continue;
            string bounded = singleLine;
            if (bounded.Length > maxItemChars)
            {
                int cut = Math.Max(0, maxItemChars - 3);
                if (cut > 0 && char.IsHighSurrogate(bounded[cut - 1]))
                    cut--;
                bounded = bounded[..cut].TrimEnd() + "...";
            }
            if (seen.Add(bounded))
                uniqueReversed.Add(bounded);
        }
        uniqueReversed.Reverse();
        return uniqueReversed;
    }
}
