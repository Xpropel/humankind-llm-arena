using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    internal static string Reading(float? value, bool rate = false, decimal? exact = null) =>
        CityReadings.Value(exact, value)?.ToString(rate ? "+0.0##;-0.0##;0.0" : "0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

    public const int DefaultEconomyModifierSampleLimit = 10;

    public static string RenderEconomyPanelForPolicy(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules = null, PromptBudgetPolicy? policy = null) =>
        RenderEconomyPanel(view, liveRules, highCapacity: policy?.IsHighCapacity == true);

    private static string RenderEconomyPanel(EmpireCompleteHumanView view) => RenderEconomyPanel(view, null, highCapacity: false);
    private static string RenderEconomyPanel(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules) => RenderEconomyPanel(view, liveRules, highCapacity: false);
    private static string RenderEconomyPanel(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules, bool highCapacity)
    {
        EconomyAndResourcesState economy = view.Economy;
        StringBuilder stringBuilder = new StringBuilder(4096);
        stringBuilder.AppendLine($"## Empire Economy, City Cap & Resource Ledger (Turn {view.Meta.Turn})");
        var total = ExactTotalTradeUpkeep(view);
        string value = total.HasValue ? $" | ForeignTradeUpkeep=`{TradeUpkeepText(total)}/t`" :
            KnownTradeSubtotal(view) is decimal subtotal ?
                $" | ForeignTradeUpkeep=unknown | KnownPartnerSubtotal=`{TradeUpkeepText(subtotal)}/t`" : string.Empty;
        bool playerLedger=TreasuryReading.PlayerLedger(view);
        string value2 = TreasuryReading.BalanceBadge(view);
        string legacyDeficitTag = !playerLedger && economy.ConsecutiveTurnsInMoneyDeficit is int legacyDeficit
            ? $" | ConsecutiveBankruptTurns=`{legacyDeficit}`"
            : string.Empty;
        stringBuilder.AppendLine($"- **Money**: Stock=`{TreasuryReading.Stock(BalanceReading.Money(economy))}`{value2} | Net=`{TreasuryReading.Rate(TreasuryReading.MoneyNet(economy))}/t` | UnitUpkeep=`{TreasuryReading.UnitExpense(view)}/t`{value}{legacyDeficitTag}");
        AppendEmpireMoneyReconciliation(stringBuilder, view, deferTailOverflow: false, liveRules: liveRules, highCapacity: highCapacity);
        stringBuilder.AppendLine($"- **Influence & City Cap**: Stock=`{TreasuryReading.Stock(BalanceReading.Influence(economy))}` | Net=`{TreasuryReading.Rate(TreasuryReading.InfluenceNet(economy))}/t` | **Cities=`{economy.CityCountingTowardCap} / {economy.CityCap}`** | **Current Over-Cap Upkeep=`{Reading(economy.CulturalInfluenceCityCapUpkeep)} Inf/t`** (ExtraCityTurns=`{economy.ConsecutiveTurnsWithExtraCities}`, CanAttachCamps=`{economy.CanAttachCamps}`)");
        if (TreasuryReading.FormatInfluenceDeficitEscalationWarning(BalanceReading.Influence(economy), TreasuryReading.TryReadConsecutiveDeficitTurns(liveRules, view, "ConsecutiveTurnEndedInInfluenceDeficit")) is { Length: > 0 } infEsc)
            stringBuilder.AppendLine($"  - {infEsc}");
        OccupationReading.AppendPanel(stringBuilder,view);
        stringBuilder.AppendLine($"- **Influence Sink Rule**: Only Over-Cap City Upkeep (`CulturalInfluenceCityCapUpkeep`) deducts Influence per turn; Civic enactments/repeals (`EnactCost={LiveSocietyReadout.Price(view.CultureAndCivics)}` Inf), Wonder claims (`WonderClaimThreshold={WonderPrice(ClaimThreshold(view.WondersAndProjects))}` Inf), Outpost founding/upgrades, Territory attachments, and Diplomatic/Osmosis payments are one-time instant deductions from `InfluenceStock`.");
        stringBuilder.AppendLine($"- **Current Legal Influence Sinks**: {ActionAvailabilityEvaluator.FormatLegalInfluenceSinksSummary(view)}");
        stringBuilder.AppendLine($"- **Science & Faith**: Science=`{TreasuryReading.Rate(TreasuryReading.Science(economy))}/t` | Faith={FormatEmpireFaithSummary(view)} (spread pressure only — no Faith stock) | Sway=`{economy.SwayStock:F1}`");
        if (view.EraAndCulture.CurrentEraIndex == 0)
        {
            string tribeFoodList = FormatNeolithicOwnTribeFoodSummary(view);
            if (!string.IsNullOrEmpty(tribeFoodList))
            {
                stringBuilder.AppendLine($"- **Era 0 Neolithic Food Note**: No City Food/t exists in Era 0 — Food Curiosities and animal hunts accumulate **per-Army** Tribe Food (`Army.GrowthStock` -> `GrowthLimit`, spawning an extra Tribe unit when full and incrementing the `Growth Star`): {tribeFoodList} (also shown per nomadic army in `[L2.9]` and `view_panel(tab=\"military\")`).");
            }
            else
            {
                stringBuilder.AppendLine("- **Era 0 Neolithic Food Note**: No City Food/t exists in Era 0 — Food Curiosities and animal hunts accumulate **per-Army** Tribe Food (`Army.GrowthStock` -> `GrowthLimit`, spawning an extra Tribe unit when full and incrementing the `Growth Star`). Per-army `GrowthStock` is unavailable for your current nomadic armies in this snapshot; live Tribe Pop is tracked in `[L2.3]` `Growth Star` and `view_panel(tab=\"military\")`.");
            }
        }
        string warStabilityPenaltyTag = CityReadings.Value(economy.AllOutWarStabilityPenaltyExact, economy.AllOutWarStabilityPenalty) is decimal warPenalty && warPenalty != 0m
            ? $" | AllOutWarStabilityPenalty=`{warPenalty:+0.###;-0.###;0}`"
            : string.Empty;
        stringBuilder.AppendLine($"- **Stability & Thresholds**: EmpireAvg=`{Reading(economy.Stability)}%` | {StabilityScope(view)}{OrderThresholdText(view)} | RevolutionStock=`{Reading(economy.RevolutionPointStock)}` (`{Reading(economy.RevolutionPointNet, true)}/t`){warStabilityPenaltyTag}");
        // v0.6.5 follow-up (P1-6 / SRC-050): viewer-owned EmpireInfo UI facts (agents / research / access /
        // stability / capital / unlocks). Conditional on non-default values; empty DTO adds nothing.
        foreach (string empireInfoLine in V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view))
            stringBuilder.AppendLine(ResolveCapitalSettlementLabel(empireInfoLine, view));
        if (string.Equals(view.Meta.EmpireInfo?.EmpireStabilityDefinitionName, "EmpireStability_Stable", StringComparison.OrdinalIgnoreCase))
            stringBuilder.AppendLine("  - *Stability Label Note*: `\"Strained\"` is Humankind's official English bundle wording for `EmpireStability_Stable` (native title kept verbatim; `VeryStable` = `\"Settled\"`, `Unstable` = `\"Mutinous\"`).");
        bool currentClimate=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        bool lateSocSeatOk = view.LateSocietyEconomy is {} late && (currentClimate
            ? late.ViewerEmpireIndex==view.Meta.EmpireIndex && late.Turn==view.Meta.Turn && late.SandboxFrame==view.Meta.SandboxFrame
            : !late.ViewerEmpireIndex.HasValue || late.ViewerEmpireIndex.Value==view.Meta.EmpireIndex);
        bool atmospherePollutionDisabled = lateSocSeatOk && view.LateSocietyEconomy!.ClimateAndTimeline?.IsPollutionDisabled == true;
        bool atmosphereActive = lateSocSeatOk && IsAtmospherePollutionActive(view.LateSocietyEconomy!.ClimateAndTimeline);
        bool hasActiveNonZeroPollution = (CityReadings.Value(economy.GlobalPollutionStockExact, economy.GlobalPollutionStock) is decimal gStock && gStock != 0m) ||
            (CityReadings.Value(economy.GlobalPollutionNetExact, economy.GlobalPollutionNet) is decimal gNet && gNet != 0m) ||
            (CityReadings.Value(economy.EmpirePollutionStockExact, economy.EmpirePollutionStock) is decimal eStock && eStock != 0m) ||
            (CityReadings.Value(economy.EmpirePollutionNetExact, economy.EmpirePollutionNet) is decimal eNet && eNet != 0m);
        bool endGamePollutionDisabled = atmospherePollutionDisabled || economy.PollutionEnabled == false;
        bool pollutionDisabledInMatch = !atmosphereActive && (atmospherePollutionDisabled || (economy.PollutionEnabled==false &&
            (currentClimate ? !lateSocSeatOk || view.LateSocietyEconomy!.ClimateAndTimeline?.IsPollutionDisabled==null : !hasActiveNonZeroPollution)));
        bool hasPollutionReadings = economy.PollutionEnabled == true || atmosphereActive || economy.EmpirePollutionNet.HasValue || economy.EmpirePollutionNetExact.HasValue ||
            economy.EmpirePollutionStock.HasValue || economy.EmpirePollutionStockExact.HasValue ||
            economy.GlobalPollutionStock.HasValue || economy.GlobalPollutionStockExact.HasValue ||
            economy.GlobalPollutionNet.HasValue || economy.GlobalPollutionNetExact.HasValue ||
            economy.GlobalPollutionParticipants?.Count > 0;
        if (pollutionDisabledInMatch)
        {
            bool hasGlobalSummary = economy.GlobalPollutionStock.HasValue || economy.GlobalPollutionStockExact.HasValue || economy.GlobalEndGamePollutionThreshold.HasValue || economy.GlobalEndGamePollutionThresholdExact.HasValue;
            string disabledSummary = hasGlobalSummary
                ? $"Global=`{Reading(economy.GlobalPollutionStock, false, economy.GlobalPollutionStockExact)}/{Reading(economy.GlobalEndGamePollutionThreshold, false, economy.GlobalEndGamePollutionThresholdExact)}` (Pollution Disabled in this match)"
                : "**Pollution Disabled in this match**";
            disabledSummary+=$" — does NOT trigger endgame. WorldNet={Reading(economy.GlobalPollutionNet,true,economy.GlobalPollutionNetExact)}/t | OwnStock={Reading(economy.EmpirePollutionStock,false,economy.EmpirePollutionStockExact)} | OwnNet={Reading(economy.EmpirePollutionNet,true,economy.EmpirePollutionNetExact)}/t";
            stringBuilder.AppendLine($"- **Pollution & Climate**: {disabledSummary}");
        }
        else if (hasPollutionReadings)
        {
            // v0.6.7 (C-H7): TopPolluter must follow the SAME FoW rule as GlobalPolluters below — an unmet
            // empire is rendered as `Unknown Empire` (never E{index}, which would reverse-engineer its identity).
            string topPolluterLabel = FormatPolluterActorLabel(view, economy.TopPolluterEmpireIndex);
            bool endGameDisabledWithAtmo = atmosphereActive && endGamePollutionDisabled;
            string globalPart = endGameDisabledWithAtmo
                ? $"Global=`{Reading(economy.GlobalPollutionStock, false, economy.GlobalPollutionStockExact)}` | EndGamePollutionThreshold={Reading(economy.GlobalEndGamePollutionThreshold, false, economy.GlobalEndGamePollutionThresholdExact)} (inactive) | PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active)"
                : $"Global=`{Reading(economy.GlobalPollutionStock, false, economy.GlobalPollutionStockExact)}/{Reading(economy.GlobalEndGamePollutionThreshold, false, economy.GlobalEndGamePollutionThresholdExact)}`";
            stringBuilder.AppendLine($"- **Pollution**: Empire=`{Reading(economy.EmpirePollutionStock, false, economy.EmpirePollutionStockExact)}` (`{Reading(economy.EmpirePollutionNet, true, economy.EmpirePollutionNetExact)}/t`) | {globalPart} (`{Reading(economy.GlobalPollutionNet, true, economy.GlobalPollutionNetExact)}/t`, LowThreshold=`{Reading(economy.GlobalLowPollutionThreshold, false, economy.GlobalLowPollutionThresholdExact)}`, TopPolluter=`{topPolluterLabel}`){(endGameDisabledWithAtmo ? " [EndGame trigger DISABLED; Atmosphere tiers active]" : string.Empty)}");
            var pollutingCities = view.Settlements.Where(s => s.Yields.Pollution.HasValue).ToList();
            if (pollutingCities.Count > 0)
            {
                string cityPollParts = string.Join("; ", pollutingCities.Select(s =>
                    $"{MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}")}: `{s.Yields.Pollution:+0.0##;-0.0##;0.0}/t`"));
                stringBuilder.AppendLine($"  - *Empire Pollution by City*: {cityPollParts} (*call `view_panel(tab=\"cities\")` for per-source Pollution Breakdown*)");
            }
            if (economy.GlobalPollutionParticipants != null && economy.GlobalPollutionParticipants.Count > 0)
            {
                string participantParts = string.Join("; ", economy.GlobalPollutionParticipants.Select(p =>
                {
                    string actorLbl = FormatPolluterActorLabel(view, p.EmpireIndex);
                    string topTag = p.IsTopPolluter ? " [TopPolluter]" : string.Empty;
                    return $"{actorLbl}: `{Reading(p.PollutionStock)}` (`{Reading(p.PollutionNet,true)}/t`){topTag}";
                }));
                stringBuilder.AppendLine($"  - *Global Polluters (Native Top-Bar Tooltip)*: {participantParts}");
            }
            AppendEconomyPollutionLadderAndTerritories(stringBuilder, view, lateSocSeatOk);
            AppendEconomyPollutionRulesNote(stringBuilder, view);
        }
        var moneyCities = view.Settlements.Where(s => s != null && s.Status == "City").ToArray();
        decimal? controlledCityMoneySum = moneyCities.Length > 0 && moneyCities.All(s => CityReadings.Money(s).HasValue)
            ? moneyCities.Sum(CityReadings.Money)
            : null;
        decimal? standingArmyUpkeep = TreasuryReading.Upkeep(economy) is decimal rawUpkeep && rawUpkeep != decimal.MinValue
            ? Math.Abs(rawUpkeep)
            : (decimal?)null;
        // Matching an amount to a generic empire modifier cannot establish its source.
        AppendCompactPanelBreakdown(stringBuilder, "Money Breakdown", TreasuryReading.OtherMoneyLines(view),
            controlledCityMoneySum, playerLedger ? null : standingArmyUpkeep, playerLedger ? null : total);
        AppendCompactPanelBreakdown(stringBuilder, "Influence Breakdown", economy.InfluenceBreakdown);
        var infSettlements = view.Settlements
            .Where(s => InfluenceReading(s) != null)
            .ToList();
        if (infSettlements.Count > 0)
        {
            string infCityParts = string.Join("; ", infSettlements.Select(s =>
                $"{MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}")}: `{InfluenceReading(s)}/t`"));
            stringBuilder.AppendLine($"  - *Empire Influence by Settlement*: {infCityParts} (*call `view_panel(tab=\"cities\")` for per-source Influence Breakdown*)");
        }
        AppendCompactPanelBreakdown(stringBuilder, "Science Breakdown", economy.ScienceBreakdown);
        AppendCompactPanelBreakdown(stringBuilder, "Faith Breakdown", economy.FaithBreakdown);
        stringBuilder.AppendLine("### Discovered & Accessible Strategic / Luxury Resources");
        stringBuilder.AppendLine("Use `resource:<ResourceId>` or `resource:<MapId>` for one ledger and its suppliers. Use `prop:list` for empire property names.");
        var visibleResources = economy.Resources.Where(r => ResourceLedger.Visible(view, r)).ToList();
        var zeroActivity = visibleResources.Where(r => IsZeroActivityResource(view, r)).ToList();
        bool collapseZeroActivity = zeroActivity.Count >= 4;
        var zeroSet = collapseZeroActivity ? new HashSet<EmpireResourceStateDto>(zeroActivity) : null;
        var expandedResources = (collapseZeroActivity
            ? visibleResources.Where(r => !zeroSet!.Contains(r)) : visibleResources).ToList();
        bool compactManyResources = expandedResources.Count >= 8;
        stringBuilder.AppendLine(compactManyResources
            ? "`TotalAccess` = empire `TotalAccessCount`. `OwnAccesses` = `OwnTerrAccessUnits(AI)` (`Extracted/Deposits`; AI territory access units, may differ from map `Known own deposits`). `Produced` = own output. Omitted `BoughtFromForeign`/`Shared`/`OpenOfferCapacity` = `0`; omitted `ExtractionUnlocked` = `True`; omitted `Received` zero channels = `0` (`unknown` is shown explicitly). These values overlap."
            : "`TotalAccess` = empire `TotalAccessCount`. `OwnAccesses` = `OwnTerrAccessUnits(AI)` (AI territory deposit access units `Extracted/Deposits`; may differ from map `Known own deposits`). `Produced` = own output. `OpenOfferCapacity` = remaining units in enabled offers before budget. Omitted `BoughtFromForeign`/`Shared` = `0` (`unknown` is shown explicitly). These values overlap.");
        if (FormatOwnExtractedDepositsSummary(economy) is string extractedSummary)
            stringBuilder.AppendLine(extractedSummary);
        string value3 = FormatRevealedResourceAccessProgress(view);
        if (!string.IsNullOrEmpty(value3))
            stringBuilder.AppendLine($"- **Own Revealed-Resource Type Access Summary (FoW-Safe)**: {value3}");
        var (sharedManuTech, sharedReqShare) = DetectSharedLuxuryManufactoryMetadata(view, expandedResources);
        if (!string.IsNullOrEmpty(sharedManuTech) || !string.IsNullOrEmpty(sharedReqShare) || compactManyResources)
        {
            var sharedParts = new List<string>(3);
            if (!string.IsNullOrEmpty(sharedManuTech)) sharedParts.Add(sharedManuTech);
            if (!string.IsNullOrEmpty(sharedReqShare)) sharedParts.Add(sharedReqShare);
            if (compactManyResources) sharedParts.Add("Full unbuilt manufactory effects: `view_panel(tab=\"economy\", targetId=\"resource:<ResourceId>\")` or `inspect_definition`");
            stringBuilder.AppendLine($"- **Shared Luxury Manufactory Rules** (applies to unowned map luxuries below unless overridden): {string.Join(" | ", sharedParts)}");
        }
        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        bool bridgePopulatedResourceEffects = live0620 || economy.Resources.Any(r => r?.EffectLines is { Count: > 0 });
        bool bridgePopulatedWondrousEffects = live0620 || economy.Resources.Any(r => r?.WondrousEffectLines is { Count: > 0 });
        foreach (var item in expandedResources)
        {
            string value4 = item.IsStrategic ? "Strategic" : "Luxury";
            string text2 = item.Name;
            string? text3 = FormatLuxuryResourceEffectsForEconomy(item, bridgePopulatedResourceEffects, allowLegacyDb: !live0620);
            string value5 = FormatOwnResourceAccessSummary(view, item, compact: false, omitLegends: true, omitDuplicateExtracted: true);
            var offers=ResourceLedger.Offers(view,item);
            bool zeroObservedMarket = !offers.Bought.HasValue && !offers.Shared.HasValue && !offers.OpenCapacity.HasValue &&
                HasObservedEmptyForeignMarket(view, item);
            int? boughtDisplay = zeroObservedMarket ? 0 : offers.Bought;
            int? sharedDisplay = zeroObservedMarket ? 0 : offers.Shared;
            int? openCapacityDisplay = zeroObservedMarket ? 0 : offers.OpenCapacity;
            string value7 = string.Empty;
            if (!boughtDisplay.HasValue || boughtDisplay.Value != 0)
                value7 += $" | BoughtFromForeign=`{ResourceLedger.Text(boughtDisplay)}` licenses";
            if (!sharedDisplay.HasValue || sharedDisplay.Value != 0)
                value7 += $" | Shared=`{ResourceLedger.Text(sharedDisplay)}`";
            string value8 = ResourceReceiptText(view,item,compact:false,omitZeroChannels:compactManyResources);
            string openCapacityPart = compactManyResources && openCapacityDisplay == 0
                ? string.Empty
                : $" | OpenOfferCapacity=`{ResourceLedger.Text(openCapacityDisplay)}`{(zeroObservedMarket ? " (0 observed foreign offers)" : string.Empty)}";
            string wondrousTag = string.Empty;
            if (!item.IsStrategic && item.HasAppeared)
            {
                string wDef = ReferenceEquals(item, WondrousResource(item.WondrousDefinitionName, view))
                    ? item.WondrousDefinitionName : "";
                bool hasWondrousOwner = item.IsWondrous == true ||
                    item.WondrousOwnerEmpireIndex == view.Meta!.EmpireIndex ||
                    (item.WondrousOwnerEmpireIndex is int o && DiplomaticViewerRules.KnowsMajor(view.Meta, o));
                bool hasSupremacyEvidence = item.HasResourceSupremacy.HasValue || item.WorldTotalDepositsCount.HasValue ||
                    item.SupremacyRequiredCount.HasValue || item.SupremacyConstructionMinimum.HasValue;
                if (string.IsNullOrWhiteSpace(wDef) && !hasWondrousOwner && !hasSupremacyEvidence)
                {
                    if (string.IsNullOrWhiteSpace(item.WondrousDefinitionName))
                        wondrousTag = ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)?" | Manufactory link unavailable":" | No Wondrous Manufactory";
                }
                else
                {
                    string id = wDef.Length > 0 ? $" (`{wDef}`)" : "";
                    string? wFx = wDef.Length > 0 || item.WondrousEffectLines is { Count: > 0 }
                        ? ResolveCleanWondrousEffect(item, wDef, bridgePopulatedWondrousEffects, allowLegacyDb: !live0620)
                        : null;
                    bool manufactoryOwned = false;
                    bool noMapDeposits = false;
                    if (item.WondrousOwnerEmpireIndex == view.Meta!.EmpireIndex)
                    {
                        wondrousTag = $" | WondrousManufactory=`OWNED BY YOU`{id}";
                        manufactoryOwned = true;
                    }
                    else if (item.WondrousOwnerEmpireIndex is int owner && DiplomaticViewerRules.KnowsMajor(view.Meta,owner))
                    {
                        wondrousTag = $" | WondrousManufactory=`Owned by E{item.WondrousOwnerEmpireIndex}`{id}";
                        manufactoryOwned = true;
                    }
                    else if (item.IsWondrous == true)
                    {
                        wondrousTag = $" | WondrousManufactory=`ACTIVE`{id}";
                        manufactoryOwned = true;
                    }
                    else
                    {
                        decimal? requiredCount = ResourceLedger.Required(view, item);
                        int? worldAccess = ResourceLedger.WorldAccess(view, item);
                        string source=ResourceLedger.NativeRequirement(view,item).HasValue ? "native supremacy requirement" :
                            item.SupremacyRequiredCount.HasValue ? "recorded" :
                            requiredCount.HasValue ? "construction minimum" : "minimum unavailable";
                        noMapDeposits = worldAccess == 0 && item.HasResourceSupremacy != true;
                        if (noMapDeposits)
                        {
                            wondrousTag = " | No map deposits (0 world access)";
                        }
                        else if (hasSupremacyEvidence)
                        {
                            string producedText = ResourceLedger.Text(item.ProducedAccessCount);
                            if (item.HasResourceSupremacy == true && !requiredCount.HasValue)
                            {
                                string metDetail = item.WorldTotalDepositsCount == 0
                                    ? "manufactured / no map deposits; supremacy met"
                                    : "supremacy met; world total omitted by native UI";
                                wondrousTag = $" | Supremacy=`{producedText}` ({metDetail}) | SupremacyMet=`True`";
                            }
                            else
                            {
                                wondrousTag = $" | Supremacy=`{producedText}/{ResourceLedger.Text(requiredCount)}`";
                                if (worldAccess is int world)
                                    wondrousTag += $" ({source}, world access units=`{world}`)";
                                if (worldAccess>0 && item.SupremacyConstructionOptimal is decimal optimal)
                                    wondrousTag += $" | Construction optimal=`{ResourceLedger.Text(optimal)}`";
                                if (item.HasResourceSupremacy is bool met)
                                    wondrousTag += $" | SupremacyMet=`{met}`";
                            }
                        }
                        if (!noMapDeposits && (wDef.Length>0 || item.WondrousTechnologyResearched.HasValue || item.WondrousTechnologyKnown.HasValue))
                        {
                            string knownTag = item.WondrousTechnologyKnown.HasValue
                                ? $" known={item.WondrousTechnologyKnown.Value}"
                                : string.Empty;
                            string techClause = $"ManufactoryTech={item.WondrousTechnologyName??"unknown"}" +
                                $"{knownTag} researched={item.WondrousTechnologyResearched?.ToString()??"unknown"}";
                            if (!string.Equals(techClause, sharedManuTech, StringComparison.Ordinal))
                                wondrousTag += " | " + techClause;
                        }
                    }
                    if (!manufactoryOwned && !noMapDeposits && ResourceLedger.Ratio(item) is decimal ratio)
                    {
                        string shareClause = $"Required share={ratio * 100m:G29}%";
                        if (!string.Equals(shareClause, sharedReqShare, StringComparison.Ordinal))
                            wondrousTag += " | " + shareClause;
                    }
                    if (!noMapDeposits)
                    {
                        bool showWondrousFx = !compactManyResources || manufactoryOwned || item.HasResourceSupremacy == true;
                        if (showWondrousFx && !string.IsNullOrWhiteSpace(wFx))
                            wondrousTag += $" | Manufactory{id}: {wFx}";
                        else if (wDef.Length > 0 && !wondrousTag.Contains(id, StringComparison.Ordinal))
                            wondrousTag += $" | Manufactory{id}";
                    }
                }
            }
            string idPart = compactManyResources
                ? (string.IsNullOrWhiteSpace(item.MapResourceName) ? $" (`{text2}`)" : $" (`{text2}`/`{item.MapResourceName}`)")
                : $" | ResourceId=`{text2}`" + (string.IsNullOrWhiteSpace(item.MapResourceName) ? "" : $" | MapId=`{item.MapResourceName}`");
            string extPart = compactManyResources && item.IsExtractionUnlocked == true
                ? string.Empty
                : $" | ExtractionUnlocked=`{item.IsExtractionUnlocked?.ToString()??"unknown"}`";
            string title=OfficialEnglishLocalization.ResolveOfficialTitle(text2,item.LocalizedName) ?? text2;
            stringBuilder.AppendLine($"- **{title}** [{value4}]{idPart}" +
                $" | TotalAccess=`{ResourceLedger.Total(item)}` | {value5}{value7}{value8}{openCapacityPart}{extPart}" +
                (string.IsNullOrWhiteSpace(text3)?"":" | "+text3)+wondrousTag+
                V065FollowupRenderFacts.FormatResourceAvailabilityTag(item, compact:compactManyResources));
        }
        if (collapseZeroActivity)
            AppendInactiveResourcesSummary(stringBuilder, view, zeroActivity);
        AppendEconomyDepositSummary(stringBuilder, view);
        // v0.6.5 follow-up (P1-6 / SRC-011): viewer-party mercenary contracts from GameSnapshot.Data.MercenaryInfo.
        var mercenaryLines = V065FollowupRenderFacts.BuildMercenaryLines(economy, view.Meta!.EmpireIndex);
        if (mercenaryLines.Count > 0)
        {
            stringBuilder.AppendLine("### Mercenary Contracts (viewer empire is renter/lender; engine `MercenaryInfo`)");
            foreach (string mercenaryLine in mercenaryLines)
                stringBuilder.AppendLine(mercenaryLine);
        }
        string lateSocLine = LateTelemetryInlineSummaries.FormatEconomyLateSocietySummary(view);
        if (lateSocLine.Length > 0)
            stringBuilder.AppendLine(lateSocLine);
        stringBuilder.AppendLine(EmpireNativeBreakdownPanels.FormatEconomyNativePreviewPointer(view, pollutionDisabledInMatch));
        return stringBuilder.ToString().TrimEnd();
    }

    public static string ResolveCapitalSettlementLabel(string line, EmpireCompleteHumanView? view)
    {
        int? capIdx = view?.Meta?.EmpireInfo?.CapitalSettlementIndex;
        if (capIdx is not int capIdxVal || capIdxVal < 0 || string.IsNullOrEmpty(line)) return line;
        string rawToken = $"CapitalSettlement=#{capIdxVal}";
        if (!line.Contains(rawToken, StringComparison.Ordinal)) return line;
        var capitals = (view?.Settlements ?? new List<SettlementCompleteState>())
            .Where(s => s != null && s.IsCapital && s.SettlementGuid > 0UL)
            .ToList();
        if (capitals.Count != 1) return line;
        var cap = capitals[0];
        string capName = MapIdentity.Name(cap.Name, $"Settlement_{cap.SettlementGuid}");
        return line.Replace(rawToken, $"CapitalSettlement={capName} (`cityId={cap.SettlementGuid}`)", StringComparison.Ordinal);
    }

    internal static string FormatNeolithicOwnTribeFoodSummary(EmpireCompleteHumanView? view)
    {
        if (view?.Military?.OwnArmies == null || view.Military.OwnArmies.Count == 0)
            return string.Empty;
        float? maxArmySize = view.Military.ArmyMaximumSize;
        var entries = view.Military.OwnArmies
            .Where(a => a != null && a.IsNomadic && a.NomadicGrowthStock >= 0f && a.NomadicGrowthLimit > 0f)
            .Select(a =>
            {
                bool hasUnits = a.UnitsTotalCount >= 0 || a.Units != null;
                int unitCount = a.UnitsTotalCount >= 0 ? a.UnitsTotalCount : (a.Units != null ? a.Units.Count : 0);
                bool atMax = a.NomadicGrowthStock == 0f && hasUnits && maxArmySize is float max && max > 0f && unitCount >= max;
                return $"Army `{a.ArmyGuid}`: `TribeFood={a.NomadicGrowthStock:0.#}/{a.NomadicGrowthLimit:0.#}`{(atMax ? " [max army size]" : string.Empty)}";
            })
            .ToList();
        return entries.Count > 0 ? string.Join(", ", entries) : string.Empty;
    }

    /// <summary>
    /// v0.6.7 (C-H7): one FoW-safe actor label for every pollution field/panel row. The viewer is `E{n} (You)`,
    /// a MET major empire keeps `E{n} (Name)`, and an unmet empire is masked as `Unknown Empire` so no panel
    /// row can reverse-engineer a not-yet-met empire's identity (top-bar tooltip parity).
    /// </summary>
    public static string FormatPolluterActorLabel(EmpireCompleteHumanView? view, int empireIndex)
    {
        if (view == null || empireIndex < 0)
            return "Unknown";
        if (empireIndex == view.Meta.EmpireIndex)
            return $"E{empireIndex} (You)";
        var metRel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == empireIndex);
        return metRel != null
            ? $"E{empireIndex} ({OfficialEnglishLocalization.ToPureEnglishName(metRel.OtherEmpireName, $"Empire_{empireIndex}")})"
            : "Unknown Empire";
    }

    public static string FormatRevealedResourceAccessProgress(EmpireCompleteHumanView? view)
    {
        if (view?.Economy?.Resources == null || view.Economy.Resources.Count == 0) return string.Empty;
        var rows=view.Economy.Resources.Where(r=>ResourceLedger.Visible(view,r)).ToList();
        if (rows.Count==0)return string.Empty;
        var missing=rows.Where(r=>ResourceLedger.Access(r)==0).ToList();
        var unknown=rows.Where(r=>ResourceLedger.Access(r)==null).ToList();
        string Progress(IEnumerable<EmpireResourceStateDto> items)=>$"{items.Count(r=>ResourceLedger.Access(r)>0)}/{items.Count()}";
        string Labels(List<EmpireResourceStateDto> items)=>string.Join(", ",items.Select(r=>
            $"{OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName)??r.Name} (`{r.Name}`)"));
        return $"Accessed=`{Progress(rows)}` revealed types (Strategic `{Progress(rows.Where(r=>r.IsStrategic))}`, "+
            $"Luxury `{Progress(rows.Where(r=>!r.IsStrategic))}`)" +
            (missing.Count>0?$" | Missing among revealed types ({missing.Count}): [{Labels(missing)}]":"")+
            (unknown.Count>0?$" | Access unknown ({unknown.Count}): [{Labels(unknown)}]":"")+
            (missing.Count==0 && unknown.Count==0?" | All currently revealed resource types accessed":"");
    }

    public static string FormatOwnResourceAccessSummary(
        EmpireCompleteHumanView view, EmpireResourceStateDto r, bool compact,
        bool omitLegends = false, bool omitDuplicateExtracted = false)
    {
        if (!ResourceLedger.Visible(view,r))return string.Empty;
        string legend = omitLegends ? string.Empty : (compact ? " (OwnTerrAccessUnits(AI))" : " (OwnTerrAccessUnits(AI): extracted/owned; may differ from Known own deposits)");
        string extractedPart = omitDuplicateExtracted ? string.Empty : $" | OwnExtracted=`{ResourceLedger.Text(r.ExtractedInOwnTerritories)}`";
        string text=$"OwnAccesses=`{ResourceLedger.Text(r.ExtractedInOwnTerritories)}/{ResourceLedger.Text(r.DepositsInOwnTerritories)}`{legend}"+
            extractedPart+$" | Produced=`{ResourceLedger.Text(r.ProducedAccessCount)}`";
        text+=TerritoryResourceNotice.Compare(view,r);
        if (view.Map?.ExploredTerritories==null || string.IsNullOrWhiteSpace(r.MapResourceName) ||
            view.Economy.Resources.Count(row=>ResourceLedger.Revealed(row) && row.MapResourceName==r.MapResourceName)!=1)
            return text;
        int me=view.Meta.EmpireIndex;
        var own=view.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==me && t.TerritoryIndex>=0)
            .SelectMany(t=>(t.ExploredResourceDeposits??[]).Where(d=>d!=null && d.OwnerEmpireIndex==me &&
                d.TerritoryIndex==t.TerritoryIndex && d.DepositIndex>=0 && d.TileIndex>=0 &&
                (d.ResourceName==r.MapResourceName || d.ResourceName==r.Name))).ToList();
        if (own.Count==0 || own.Select(x=>x.TileIndex).Distinct().Count()!=own.Count ||
            own.Select(x=>x.DepositIndex).Distinct().Count()!=own.Count)return text;
        int with=own.Count(x=>x.ExtractorStateKnown && x.HasExtractor==true);
        int without=own.Count(x=>x.ExtractorStateKnown && x.HasExtractor==false);
        int unknown=own.Count(x=>!x.ExtractorStateKnown || !x.HasExtractor.HasValue);
        return text+$" | Known own deposits={own.Count} (extractor={with}, absent={without}, unknown={unknown})";
    }

    public static string FormatSettlementNaturalWonderTag(SettlementCompleteState s, EmpireCompleteHumanView view)
    {
        if (s == null || view?.Map?.ExploredTerritories == null) return string.Empty;
        HashSet<int> ownedTerrs = new HashSet<int>(s.AttachedTerritoryIndices);
        if (s.MainTerritoryIndex >= 0) ownedTerrs.Add(s.MainTerritoryIndex);
        List<string> list = (from t in view.Map.ExploredTerritories
            where ownedTerrs.Contains(t.TerritoryIndex) && t.NaturalWonderCount > 0
            orderby t.TerritoryIndex
            select $"Terr#{t.TerritoryIndex} `{MapIdentity.Name(t.Name)}` (NaturalWonders=`{t.NaturalWonderCount}`)").ToList();
        return (list.Count > 0) ? (" | NaturalWonders=[" + string.Join(", ", list) + "]") : string.Empty;
    }

    private readonly record struct VisibleTradeLink(int OtherEmpireIndex, string? OtherEmpireName, TradePartnerStateDto ExternalTrade);

    private static bool HasSaneTradeLinkUpkeep(TradePartnerStateDto? et) =>
        et != null && (et.CurrentUpkeepExact.HasValue
            ? et.CurrentUpkeepExact.Value >= 0m && (!et.CurrentUpkeep.HasValue || IsSaneTradeUpkeep(et.CurrentUpkeep.Value))
            : et.CurrentUpkeep is float rate && IsSaneTradeUpkeep(rate));

    private static IEnumerable<VisibleTradeLink> VisibleTradeLinks(EmpireCompleteHumanView view)
    {
        if (view?.Meta == null || view.Diplomacy == null) yield break;
        if (view.Diplomacy.MajorRelations != null)
        {
            foreach (var rel in view.Diplomacy.MajorRelations)
                if (rel?.ExternalTrade != null && rel.OtherEmpireIndex != view.Meta.EmpireIndex &&
                    DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex) &&
                    HasSaneTradeLinkUpkeep(rel.ExternalTrade))
                    yield return new VisibleTradeLink(rel.OtherEmpireIndex, rel.OtherEmpireName, rel.ExternalTrade);
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var minor in view.Diplomacy.KnownMinorFactions)
                if (minor?.ExternalTrade != null && minor.MinorEmpireIndex != view.Meta.EmpireIndex &&
                    DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex) &&
                    HasSaneTradeLinkUpkeep(minor.ExternalTrade))
                    yield return new VisibleTradeLink(minor.MinorEmpireIndex, minor.Name, minor.ExternalTrade);
        }
    }

    /// <summary>@native-sentinel Returns -1f when partner trade upkeep is unavailable.</summary>
    public static float PartnerTradeUpkeep(EmpireCompleteHumanView view, int partner)
    {
        var link = VisibleTradeLinks(view).FirstOrDefault(r => r.OtherEmpireIndex == partner);
        if (link.ExternalTrade == null) return -1f;
        if (link.ExternalTrade.CurrentUpkeep is float rate) return rate;
        return link.ExternalTrade.CurrentUpkeepExact is decimal exact ? (float)exact : -1f;
    }

    public static string TradeUpkeepText(float cost, bool signedZero = false) =>
        !float.IsFinite(cost) || cost < 0 ? "unknown" : cost == 0 && !signedZero ? "0"
        : cost > 0f && cost < 0.1f ? $"-{cost:0.###}" : $"-{cost:0.0}";

    public static string TradeUpkeepText(decimal? amount, bool signedZero=false) =>
        !amount.HasValue || amount<0 ? "unknown" : amount==0 && !signedZero ? "0" : TreasuryReading.Expense(amount);

    public static decimal? ExactTotalTradeUpkeep(EmpireCompleteHumanView view)
    {
        var e=view?.Economy;
        if (e?.TradeUpkeepExact is decimal amount) return amount>=0 ? amount : null;
        return e?.TradeUpkeep is float n && float.IsFinite(n) && n>=0 ? BalanceReading.Value(n) : null;
    }

    public static decimal? KnownTradeSubtotal(EmpireCompleteHumanView view)
    {
        var links=VisibleTradeLinks(view).Select(r=>r.ExternalTrade).ToList();
        if (links.Count==0) return null;
        decimal sum=0;
        foreach (var row in links)
        {
            if (TreasuryReading.Amount(row.CurrentUpkeep,row.CurrentUpkeepExact) is not decimal value || value<0) return null;
            sum+=value;
        }
        return sum;
    }

    /// <summary>Legacy float wrapper returning <c>-1f</c> (native unknown sentinel, NOT income) when unavailable. Prefer <see cref="ExactTotalTradeUpkeep"/> (<c>decimal?</c>).</summary>
    public static float ComputeTotalForeignTradeUpkeep(EmpireCompleteHumanView view)
        => ExactTotalTradeUpkeep(view) is decimal n ? (float)n : -1f;

    public static void AppendEmpireMoneyReconciliation(StringBuilder sb, EmpireCompleteHumanView view, bool deferTailOverflow = false) =>
        AppendEmpireMoneyReconciliation(sb, view, deferTailOverflow, null, highCapacity: false);
    public static void AppendEmpireMoneyReconciliation(StringBuilder sb, EmpireCompleteHumanView view, bool deferTailOverflow, EmpireLiveRulesDto? liveRules) =>
        AppendEmpireMoneyReconciliation(sb, view, deferTailOverflow, liveRules, highCapacity: false);
    public static void AppendEmpireMoneyReconciliation(StringBuilder sb, EmpireCompleteHumanView view, bool deferTailOverflow, EmpireLiveRulesDto? liveRules, bool highCapacity)
    {
        EconomyAndResourcesState economy = view.Economy;
        var upkeep=TreasuryReading.Upkeep(economy);
        var trade=ExactTotalTradeUpkeep(view);
        var net=TreasuryReading.MoneyNet(economy);
        if (upkeep.HasValue) upkeep=Math.Abs(upkeep.Value);
        var links=new List<string>();
        if (trade>0)
        {
            var known=view.Economy.Resources.Where(r=>r.HasAppeared && r.IsDiscovered && !string.IsNullOrEmpty(r.Name))
                .Select(r=>OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var rel in VisibleTradeLinks(view))
            {
                var t=rel.ExternalTrade;
                var cost=TreasuryReading.Amount(t.CurrentUpkeep,t.CurrentUpkeepExact);
                if (!(cost>0))continue;
                string name=OfficialEnglishLocalization.ToPureEnglishName(rel.OtherEmpireName,$"E{rel.OtherEmpireIndex}");
                var bought=(t.Offers ?? new()).Where(x=>x.PurchasedCount>0 && !string.IsNullOrEmpty(x.ResourceName) &&
                        known.Contains(OfficialEnglishLocalization.NormalizeInternalResourceId(x.ResourceName)))
                    .Select(x=>$"{OfficialEnglishLocalization.ResolveOfficialTitle(x.ResourceName,x.LocalizedName) ?? x.LocalizedName}({x.ResourceType})x{x.PurchasedCount}").ToList();
                string purchases=bought.Count==0 ? "" : " [Bought: "+string.Join(", ",bought)+"]";
                links.Add($"E{rel.OtherEmpireIndex} {name}: `{TradeUpkeepText(cost)}/t`{purchases}");
            }
        }
        var cities=view.Settlements.Where(s=>s.Status=="City").ToArray();
        if (TreasuryReading.PlayerLedger(view))
        {
            if (!deferTailOverflow && links.Count>0)sb.AppendLine("- Visible trade links (part of total upkeep) | "+string.Join(", ",links));
            foreach (var city in cities.Where(c=>c.IndustryModeActive || c.ScienceModeActive))
                sb.AppendLine($"- City #{city.SettlementGuid} | Industry mode={city.IndustryModeActive} | Science mode={city.ScienceModeActive} | Money={TreasuryReading.Rate(CityReadings.Money(city))}/t");
            TreasuryReading.AppendPlayerLedger(sb, view, includeTopMilitaryUpkeep: !deferTailOverflow, liveRules: liveRules, highCapacity: highCapacity);
            if (!deferTailOverflow) AppendShortSuppliedForeignLicensesSummary(sb, view);
            return;
        }
        // Keep the two observations separate. A city yield is not an empire
        // modifier. The typed source and the native operation select eligible lines.
        var recorded=(economy.MoneyBreakdown ?? new()).Where(l=>l?.SourceType=="Settlement" &&
            l.Operation is "Add" or "Sub").ToArray();
        decimal? income=recorded.Length>0 && recorded.All(l=>TreasuryReading.Amount(l.Gain,l.GainExact).HasValue) ?
            recorded.Sum(l=>TreasuryReading.Amount(l.Gain,l.GainExact)) : null;
        var namedSettlementLines = recorded.Where(l => !IsAnonymousSettlementAddLine(l) && !(ModifierGain(l) == 0m)).ToArray();
        decimal? subtotal=cities.Length>0 && cities.All(s=>CityReadings.Money(s).HasValue) ?
            cities.Sum(CityReadings.Money) : null;
        var converted=cities.Where(s=>s.IndustryModeActive || s.ScienceModeActive).Select(s=>
            $"{MapIdentity.Name(s.Name,$"City_{s.SettlementGuid}")} " +
            $"(`{(s.IndustryModeActive ? "IndustryMode" : "ScienceMode")}`, `{TreasuryReading.Rate(CityReadings.Money(s))}/t`)").ToList();
        if (trade>0 || converted.Count>0 || net<0 || economy.MoneyBreakdown?.Count>0)
        {
            var items=new List<string>
            {
                income.HasValue ? $"SettlementsIncome=`{TreasuryReading.Rate(income)}/t` (engine modifier sum)" : "SettlementsIncome=unknown",
                $"StandingArmyUpkeep=`{TreasuryReading.Expense(upkeep)}/t`"
            };
            if (subtotal.HasValue && subtotal!=income)
                items.Add($"ControlledCityYieldSum=`{TreasuryReading.Rate(subtotal)}/t`");
        if (FormatNamedSettlementModifiersItem(namedSettlementLines, income, subtotal, maxModifiers: highCapacity ? (int?)null : DefaultEconomyModifierSampleLimit, highCapacity: highCapacity) is string namedSettlementItem)
            items.Add(namedSettlementItem);
            if (trade.HasValue) items.Add($"ForeignTradeLicenseUpkeep=`{TradeUpkeepText(trade)}/t`" +
                (links.Count==0 ? "" : " ["+string.Join(", ",links)+"]"));
            if (net-(income-upkeep-trade) is decimal residual && residual!=0)
            {
                var allMoneyLines = economy.MoneyBreakdown ?? new List<PropertyBreakdownLineDto>();
                static bool IsSettlementLine(PropertyBreakdownLineDto? l) =>
                    l?.SourceType == "Settlement" && l.Operation is "Add" or "Sub";
                static bool IsPercentLine(PropertyBreakdownLineDto? l) =>
                    l != null && !string.IsNullOrEmpty(l.Operation) &&
                    l.Operation.Contains("Percent", StringComparison.OrdinalIgnoreCase);
                static bool IsTagEmpireMajorUpkeepSubLine(PropertyBreakdownLineDto? l) =>
                    l != null &&
                    (string.Equals(l.DescriptorName, "Tag_Empire_Major", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(l.Label?.Trim(), "Tag_Empire_Major", StringComparison.OrdinalIgnoreCase)) &&
                    (string.Equals(l.Operation, "Sub", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(l.Operation, "Add", StringComparison.OrdinalIgnoreCase) ||
                     string.IsNullOrEmpty(l.Operation)) &&
                    ModifierGain(l) is decimal g && g < 0m;

                var percentLines = allMoneyLines.Where(IsPercentLine).ToList();
                var upkeepSubLines = allMoneyLines.Where(IsTagEmpireMajorUpkeepSubLine).ToList();
                var otherModifierLines = allMoneyLines.Where(l =>
                    l != null &&
                    !IsSettlementLine(l) &&
                    !IsPercentLine(l) &&
                    !IsTagEmpireMajorUpkeepSubLine(l) &&
                    ModifierGain(l) != 0m).ToList();

                bool hasPercentModifiers = percentLines.Count > 0;
                string residualNote = hasPercentModifiers
                    ? "net minus settlement modifiers plus recorded upkeeps; includes un-itemized [Percent] / empire-level scaling"
                    : "net minus settlement modifiers plus recorded upkeeps";
                var (percentDetail, percentSum, percentAllKnown) = hasPercentModifiers
                    ? FormatPercentModifiersReconciliationTag(percentLines)
                    : (string.Empty, (decimal?)null, true);
                string otherDetail = FormatNonSettlementModifierReconciliationTag(
                    otherModifierLines, residual, percentSum, percentAllKnown, upkeepSubLines, upkeep, trade,
                    maxModifiers: highCapacity ? (int?)null : DefaultEconomyModifierSampleLimit, highCapacity: highCapacity);
                items.Add($"UnitemizedDifference=`{TreasuryReading.Rate(residual)}/t` ({residualNote}){percentDetail}{otherDetail}");
            }
            if (converted.Count>0) items.Add("DivertedByAffinityMode=["+string.Join("; ",converted)+"]");
            sb.AppendLine("- **Empire Money Ledger Breakdown**: "+string.Join(" | ",items));
        }
        AppendShortSuppliedForeignLicensesSummary(sb, view);
        decimal? stock = CityReadings.Value(economy.MoneyStockExact, economy.MoneyStock);
        if (net<0 || stock<0 || economy.ConsecutiveTurnsInMoneyDeficit>0)
            sb.AppendLine("- "+TreasuryReading.Explain(view, liveRules));
        string topMilitaryUpkeep = TreasuryReading.FormatTopMilitaryUpkeepRollup(
            view,
            maxEntries: highCapacity ? (int?)null : TreasuryReading.DefaultTopMilitaryUpkeepLimit,
            highCapacity: highCapacity);
        if (topMilitaryUpkeep.Length > 0)
            sb.AppendLine(topMilitaryUpkeep);
    }

    private static (string Tag, decimal? ExactSum, bool AllKnown) FormatPercentModifiersReconciliationTag(List<PropertyBreakdownLineDto> percentLines)
    {
        decimal sum = 0m;
        int knownCount = 0;
        int unknownCount = 0;
        bool overflow = false;
        foreach (var l in percentLines)
        {
            if (ModifierGain(l) is decimal val)
            {
                knownCount++;
                try { sum += val; }
                catch (OverflowException) { overflow = true; }
            }
            else
            {
                unknownCount++;
            }
        }
        if (overflow)
            return ($" [[Percent] modifier sum=unavailable across {percentLines.Count} modifier(s)]", null, false);
        if (knownCount == 0)
            return ($" [{percentLines.Count} [Percent] modifier(s) with unknown value]", null, false);
        string sumText = sum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture);
        string unknownPart = unknownCount > 0 ? $", +{unknownCount} unknown" : string.Empty;
        return ($" [[Percent] modifier sum=`{sumText}` across {percentLines.Count} modifier(s){unknownPart}]", sum, unknownCount == 0);
    }

    private static string FormatNonSettlementModifierReconciliationTag(
        List<PropertyBreakdownLineDto> otherLines,
        decimal residual,
        decimal? percentSum,
        bool percentAllKnown,
        List<PropertyBreakdownLineDto> upkeepSubLines,
        decimal? upkeep,
        decimal? trade,
        int? maxModifiers = null,
        bool highCapacity = false)
    {
        decimal otherSum = 0m;
        int knownCount = 0;
        int unknownCount = 0;
        bool overflow = false;
        var grouped = new Dictionary<string, (int Count, decimal Sum)>(StringComparer.Ordinal);
        foreach (var l in otherLines)
        {
            if (ModifierGain(l) is decimal val)
            {
                knownCount++;
                try
                {
                    otherSum += val;
                    string lbl = l.BaseValueCode.HasValue ? l.Label : FormatBreakdownModifierLabel(l.Label);
                    string opSuffix = string.IsNullOrEmpty(l.Operation) ? string.Empty : $" [{l.Operation}]";
                    string key = $"{lbl}{opSuffix}";
                    if (grouped.TryGetValue(key, out var acc))
                        grouped[key] = (acc.Count + 1, acc.Sum + val);
                    else
                        grouped[key] = (1, val);
                }
                catch (OverflowException) { overflow = true; }
            }
            else
            {
                unknownCount++;
            }
        }

        decimal? upkeepLineGap = null;
        if (upkeepSubLines.Count > 0 && upkeep.HasValue && trade.HasValue)
        {
            decimal subSum = 0m;
            bool subOk = true;
            foreach (var u in upkeepSubLines)
            {
                if (ModifierGain(u) is decimal uv)
                {
                    try { subSum += uv; }
                    catch (OverflowException) { subOk = false; break; }
                }
                else { subOk = false; break; }
            }
            if (subOk)
            {
                try
                {
                    decimal gap = subSum + upkeep.Value + trade.Value;
                    if (gap != 0m) upkeepLineGap = gap;
                }
                catch (OverflowException) { subOk = false; upkeepLineGap = null; }
            }
        }

        bool hasUpkeepAdd = upkeepSubLines.Any(u => string.Equals(u.Operation, "Add", StringComparison.OrdinalIgnoreCase));
        bool hasUpkeepSub = upkeepSubLines.Any(u => string.Equals(u.Operation, "Sub", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(u.Operation));
        string upkeepOpTag = hasUpkeepAdd && hasUpkeepSub ? "Add/Sub" : (hasUpkeepAdd ? "Add" : "Sub");

        if (otherLines.Count == 0)
        {
            if (percentAllKnown && percentSum.HasValue)
            {
                decimal gap = residual - percentSum.Value;
                if (gap != 0m)
                {
                    string gapText = gap.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture);
                    if (upkeepLineGap.HasValue && upkeepLineGap.Value == gap)
                        return $" [Tag_Empire_Major [{upkeepOpTag}] vs recorded army+trade upkeep delta=`{gapText}/t`]";
                    return $" [Remaining non-[Percent] delta=`{gapText}/t` (outside itemized non-settlement modifiers)]";
                }
            }
            return string.Empty;
        }

        if (overflow)
            return $" [Non-settlement non-[Percent] modifier sum=unavailable across {otherLines.Count} modifier(s)]";
        if (knownCount == 0)
            return $" [{otherLines.Count} non-settlement non-[Percent] modifier(s) with unknown value]";

        string sumText = otherSum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture);
        string unknownPart = unknownCount > 0 ? $", +{unknownCount} unknown" : string.Empty;
        var ordered = grouped
            .OrderByDescending(kv => Math.Abs(kv.Value.Sum))
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();
        int? modifierCap = (maxModifiers is int mm && mm > 0) ? mm : (highCapacity ? (int?)null : DefaultEconomyModifierSampleLimit);
        var topParts = (modifierCap is int cap ? ordered.Take(cap) : ordered).Select(kv =>
        {
            string cnt = kv.Value.Count > 1 ? $" x{kv.Value.Count}" : string.Empty;
            return $"{kv.Key}{cnt}: `{kv.Value.Sum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}`";
        }).ToList();
        string moreSuffix = modifierCap is int shownCap && ordered.Count > shownCap ? $", +{ordered.Count - shownCap} more" : string.Empty;
        string detailList = topParts.Count > 0 ? ": " + string.Join(", ", topParts) + moreSuffix : string.Empty;

        string gapSuffix = string.Empty;
        if (unknownCount == 0 && percentAllKnown)
        {
            try
            {
                decimal explained = (percentSum is decimal ps ? ps : 0m) + otherSum;
                decimal rem = residual - explained;
                if (rem == 0m)
                    gapSuffix = "; reconciles to MoneyNet";
                else if (upkeepLineGap.HasValue && upkeepLineGap.Value == rem)
                    gapSuffix = $"; Tag_Empire_Major [{upkeepOpTag}] vs recorded army+trade upkeep delta=`{rem.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}/t`";
                else
                    gapSuffix = $"; remaining unexplained=`{rem.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}/t`";
            }
            catch (OverflowException) { gapSuffix = "; reconciliation overflow"; }
        }

        return $" [Non-settlement non-[Percent] modifier sum=`{sumText}` across {otherLines.Count} modifier(s){unknownPart}{detailList}{gapSuffix}]";
    }

}
