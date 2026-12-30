using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static float? ObservedScienceStockDelta(EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var first = ResearchQueueTiming.ObservedStock(before.Technology);
        var last = ResearchQueueTiming.ObservedStock(after.Technology);
        return first.HasValue && last.HasValue && PlayerViewBoundary.SameFrameScope(before, after)
            ? (float)(last.Value - first.Value) : null;
    }

    private static (bool VerifiedOk, string Feedback)? TryVerifySocietyAndDiplomacyDiff(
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
            case "evolve_culture":
            case "transcend_culture":
            {
                var (reserved, wasConfirmed, selection) = ResolvePendingCulture(after.EraAndCulture);
                if (!reserved || selection.Length == 0 || selection != p.GetValueOrDefault("factionName"))
                    return (false, "The selected culture was not observed.");
                if (p.GetValueOrDefault("confirm") == "false" && after.EraAndCulture.Confirmation() == false)
                    return (true, $"Reserved {selection} (unconfirmed).");
                if (wasConfirmed && p.GetValueOrDefault("confirm") != "false")
                {
                    string chosen = !string.IsNullOrWhiteSpace(after.EraAndCulture.NextFactionName)
                        ? after.EraAndCulture.NextFactionName
                        : after.EraAndCulture.CurrentFactionName;
                    int curEra = after.EraAndCulture.CurrentEraIndex;
                    string curCult = OfficialEnglishLocalization.FormatDefinitionLabel(null, after.EraAndCulture.CurrentFactionName);
                    return (true,
                        $"Era transition confirmed => **{OfficialEnglishLocalization.FormatDefinitionLabel(null, chosen)}** " +
                        $"(Confirmed=`{after.EraAndCulture.IsNextFactionConfirmed}`, EffectiveAtTurnEnd=`True`; takes effect at turn resolution). " +
                        $"Remaining actions this turn still run under your current Era `{curEra}` culture ({curCult}), affinity, and Era-Star counters/thresholds " +
                        $"(same-turn builds/kills/yields still credit Era `{curEra}` scores); the culture/affinity swap, Era `{curEra} -> {curEra + 1}` increment, " +
                        "star-tier reset, and next-Era threshold calculation execute together at Turn End (`TurnEndPass_ChangeFactionIfNecessary`).");
                }
                return (false, "Era culture selection rejected (culture may have been claimed by a rival; inspect `view_panel(tab='cultures')`).");
            }

            case "activate_civic":
            {
                string civName = p.GetValueOrDefault("civicName") ?? string.Empty;
                var aCiv = after.CultureAndCivics.Civics.FirstOrDefault(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase));
                // An enacted law can lose the choice list. The request used the pre-action menu.
                var oldCivic = before.CultureAndCivics.Civics.FirstOrDefault(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase));
                var sourceChoices = oldCivic?.Choices.Count > 0 ? oldCivic.Choices : aCiv?.Choices;
                if (aCiv != null && !string.IsNullOrWhiteSpace(aCiv.ActiveChoiceName) &&
                    (!p.TryGetValue("choiceIndex", out var requestedChoice) ||
                     (int.TryParse(requestedChoice, out int index) && sourceChoices?.Any(ch =>
                         ch.ChoiceIndex == index && ch.Name == aCiv.ActiveChoiceName) == true)))
                {
                    bool liveSociety = LiveSocietyReadout.Current(after);
                    var axisDiffs = new List<string>();
                    foreach (var aAx in after.CultureAndCivics.IdeologicalAxes)
                    {
                        var bAx = before.CultureAndCivics.IdeologicalAxes.FirstOrDefault(x => x.AxisName == aAx.AxisName);
                        if (bAx == null || bAx.Value != aAx.Value || bAx.SectionIndex != aAx.SectionIndex || bAx.IsActive != aAx.IsActive || bAx.OrientationName != aAx.OrientationName)
                        {
                            string axTitle = OfficialEnglishLocalization.ResolveOfficialTitle(aAx.AxisName, aAx.LocalizedAxisName) ?? aAx.AxisName;
                            if (aAx.Sections is { Count: > 0 })
                            {
                                int minPole = aAx.Sections.Min(s => s.Minimum);
                                int maxPole = aAx.Sections.Max(s => s.Maximum);
                                string poleNote = aAx.Value <= minPole || aAx.Value >= maxPole ? $", clamped at axis pole `[{minPole:+0;-0;0}..{maxPole:+0;-0;0}]`" : string.Empty;
                                string liveAxis = LiveSocietyReadout.Axis(aAx, detailed: false, skipLegacyFallback: liveSociety || after.CultureAndCivics.CivicEffectsPopulatedByBridge == true);
                                axisDiffs.Add($"Previous value={bAx?.Value.ToString() ?? "unknown"} -> {liveAxis} (Sections={aAx.Sections.Count}{poleNote})");
                                continue;
                            }
                            if (liveSociety || LiveSocietyReadout.UsesGameRules(after.CultureAndCivics))
                            {
                                axisDiffs.Add($"Previous value={bAx?.Value.ToString() ?? "unknown"} -> " +
                                    LiveSocietyReadout.Axis(aAx, detailed: false, skipLegacyFallback: liveSociety));
                                continue;
                            }
                            int aTier = OfficialEnglishLocalization.ComputeIdeologyTier(aAx.Value);
                            string clampNote = Math.Abs(aAx.Value) >= 10 ? ", clamped at axis pole `±10`" : string.Empty;
                            string? activeBonus = OfficialEnglishLocalization.ResolveIdeologySectionEffect(
                                aAx.AxisName, OfficialEnglishLocalization.ResolveIdeologySectionSuffix(aAx.Value));
                            string bonusPart = !string.IsNullOrWhiteSpace(activeBonus) ? $", ActiveBonus: {activeBonus}" : string.Empty;
                            string previousValue = bAx?.Value.ToString(CultureInfo.InvariantCulture) ?? "unknown";
                            string previousTier = bAx == null
                                ? "unknown"
                                : OfficialEnglishLocalization.ComputeIdeologyTier(bAx.Value).ToString(CultureInfo.InvariantCulture);
                            axisDiffs.Add($"{axTitle}: `{previousValue} -> {aAx.Value}` (`{aAx.OrientationName}`, Tier `{previousTier} -> {aTier}/2`{clampNote}{bonusPart})");
                        }
                    }
                    var activeChoice = aCiv.Choices?.FirstOrDefault(ch =>
                        string.Equals(ch.Name, aCiv.ActiveChoiceName, StringComparison.OrdinalIgnoreCase))
                        ?? oldCivic?.Choices?.FirstOrDefault(ch =>
                            string.Equals(ch.Name, aCiv.ActiveChoiceName, StringComparison.OrdinalIgnoreCase));
                    string? choiceDesc = FormatLiveCivicChoiceEffects(activeChoice);
                    bool bridgePopulatedCivics = liveSociety ||
                        after.CultureAndCivics.CivicEffectsPopulatedByBridge == true ||
                        before.CultureAndCivics.CivicEffectsPopulatedByBridge == true ||
                        after.CultureAndCivics.Civics.Any(c => c.Choices?.Any(ch => ch.EffectLines is { Count: > 0 }) == true);
                    if (string.IsNullOrWhiteSpace(choiceDesc) && !bridgePopulatedCivics)
                        choiceDesc = OfficialEnglishLocalization.ResolveOfficialDescription(aCiv.ActiveChoiceName, 140);
                    decimal? paidInf = BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy);
                    string nextCostTag = $" | Net Influence change=`{paidInf?.ToString("G29") ?? "unknown"}`, Remaining Influence=`{LiveSocietyReadout.Influence(after)}`, NextCivicEnactCost=`{LiveSocietyReadout.Price(after.CultureAndCivics)}` Inf (CanAffordAnother=`{LiveSocietyReadout.Afford(after.CultureAndCivics.CanAffordEnactCivic)}`)";
                    string axisPart = axisDiffs.Count > 0 ? $" | IdeologyShift=[{string.Join("; ", axisDiffs)}]" : "";
                    string macroDiff = $" | EmpireYields: InfNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Influence(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Influence(after))}/t`, MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t`, SciNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Science(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Science(after))}/t`, AvgStability=`{CityReadings.Text(CityReadings.Value(null, before.Economy.Stability))}% -> {CityReadings.Text(CityReadings.Value(null, after.Economy.Stability))}%`";
                    return (true, $"Enacted `{civName}` => **{OfficialEnglishLocalization.FormatDefinitionLabel(aCiv.LocalizedActiveChoiceName, aCiv.ActiveChoiceName)}**!{nextCostTag}{axisPart}{macroDiff}{(string.IsNullOrWhiteSpace(choiceDesc) ? "" : $" | ChoiceNote: {choiceDesc}")}");
                }
                return (false, $"Civic `{civName}` was not enacted.");
            }

            case "cancel_civic":
            {
                string civName = p.GetValueOrDefault("civicName") ?? string.Empty;
                var aCiv = after.CultureAndCivics.Civics.FirstOrDefault(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase));
                bool repealed = aCiv != null && string.IsNullOrWhiteSpace(aCiv.ActiveChoiceName);
                var terms=string.Empty;
                bool observed=before.Meta?.SeatObservationSequence is >0 || after.Meta?.SeatObservationSequence is >0;
                if(observed && LiveSocietyReadout.Current(after) &&
                   !RepealReadback(empireIndex,cmd,bridgeRes,before,after,p,out terms))
                    return (false,"The selected repeal could not be confirmed across both civic views. Check the current civics panel before deciding.");
                if (repealed)
                {
                    if (LiveSocietyReadout.Current(after))
                        return (true, $"Repealed civic `{civName}`. Status=`{aCiv!.Status}`, CanEnact={aCiv.CanEnactNow}, " +
                            $"flags={aCiv.ActivateFailureFlags}, affordable={LiveSocietyReadout.Afford(after.CultureAndCivics.CanAffordEnactCivic)}. " +
                            terms + $"Re-enact price {LiveSocietyReadout.Price(after.CultureAndCivics)} Influence, stock {LiveSocietyReadout.Influence(after)}. " +
                            "Inspect `view_panel(tab=\"civics\")` for this law's current choices.");
                    bool canReEnactNow = LiveSocietyReadout.UsesGameRules(after.CultureAndCivics)
                        ? aCiv!.CanEnactNow && after.CultureAndCivics.CanAffordEnactCivic == true
                        : after.Economy.InfluenceStock >= after.CultureAndCivics.EnactCivicInfluenceCost;
                    string nextStep = canReEnactNow
                        ? $"`enact_civic` is now dynamically mounted on the NEXT round of this same turn so you can enact the alternative choice (`EnactCost={after.CultureAndCivics.EnactCivicInfluenceCost:F0}` Inf, YourStock=`{after.Economy.InfluenceStock:F1}` Inf)."
                        : $"Civic is now `Status=Available` (`EnactCost={after.CultureAndCivics.EnactCivicInfluenceCost:F0}` Inf vs YourStock=`{after.Economy.InfluenceStock:F1}` Inf — `enact_civic` will mount once Influence reaches `{after.CultureAndCivics.EnactCivicInfluenceCost:F0}`).";
                    if (!canReEnactNow && LiveSocietyReadout.UsesGameRules(after.CultureAndCivics))
                        nextStep = $"Current status={aCiv!.Status}, CanEnact={aCiv.CanEnactNow}, flags={aCiv.ActivateFailureFlags}, affordable={after.CultureAndCivics.CanAffordEnactCivic}.";
                    return (true, $"Repealed Civic **{OfficialEnglishLocalization.FormatDefinitionLabel(aCiv!.LocalizedName, aCiv.DefinitionName)}** (`Status={aCiv.Status}`)! Remaining Influence=`{after.Economy.InfluenceStock:F1}`, AvgStability=`{CityReadings.Text(CityReadings.Value(null, before.Economy.Stability))}% -> {CityReadings.Text(CityReadings.Value(null, after.Economy.Stability))}%`. {nextStep}");
                }
                return (false, $"No repeal of `{civName}` confirmed. Check its active choice and current eligibility. Last reported repeal cost {LiveSocietyReadout.Price(before.CultureAndCivics, true)} Influence.");
            }

            case "resolve_osmosis_event":
            {
                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
                {
                    if (!EventCleared(cmd, bridgeRes, before, after)) return (false, "Current cultural osmosis response unconfirmed.");
                    var key = p.GetValueOrDefault("playerEventId");
                    var selected = before.CultureAndCivics.ActiveOsmosisEvents.Single(x => x.PlayerEventId == key);
                    string MoneyText(EmpireCompleteHumanView v) => BalanceReading.Money(v.Economy)?.ToString("G29", CultureInfo.InvariantCulture) ?? "unknown";
                    string choice=string.IsNullOrWhiteSpace(selected.CivicChoiceName)?"":$" `{selected.CivicChoiceName}`";
                    string research=selected.OsmosisType=="CivicsShakedown"
                        ? OsmosisCivicEvidence(cmd,bridgeRes,before,after) : OsmosisResearchEvidence(cmd,bridgeRes,before,after);
                    return (true, $"Cultural osmosis `{selected.OsmosisType}`, `{selected.ItemName}`{choice} " +
                        $"resolved via `{p.GetValueOrDefault("decision")}`. Observed changes including concurrent actions. " +
                        $"Money {MoneyText(before)} → {MoneyText(after)}, Influence {LiveSocietyReadout.Influence(before)} → {LiveSocietyReadout.Influence(after)}, " +
                        $"completed technologies {before.Technology.CompletedCount} → {after.Technology.CompletedCount}."+research);
                }
                string decision = p.GetValueOrDefault("decision") ?? "unknown";
                int bCount = before.CultureAndCivics.ActiveOsmosisEvents.Count(os => ActionAvailabilityEvaluator.IsActionableOsmosis(os, empireIndex));
                int aCount = after.CultureAndCivics.ActiveOsmosisEvents.Count(os => ActionAvailabilityEvaluator.IsActionableOsmosis(os, empireIndex));
                bool moneyChanged = (BalanceReading.Money(after.Economy) - BalanceReading.Money(before.Economy)) is < 0 or > 0;
                bool infChanged = (BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy)) is < 0 or > 0;
                bool techChanged = after.Technology.CompletedCount > before.Technology.CompletedCount;
                bool civicChanged = after.CultureAndCivics.Civics.Count(c => !string.IsNullOrWhiteSpace(c.ActiveChoiceName)) >
                                    before.CultureAndCivics.Civics.Count(c => !string.IsNullOrWhiteSpace(c.ActiveChoiceName));
                if (aCount < bCount || moneyChanged || infChanged || techChanged || civicChanged)
                {
                    var osmCityDiffs = new List<string>();
                    foreach (var aCity in after.Settlements)
                    {
                        var bCity = before.Settlements.FirstOrDefault(s => s.SettlementGuid == aCity.SettlementGuid);
                        if (bCity == null) continue;
                        string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
                        bool tgtChanged = CityReadings.Changed(CityReadings.Target(bCity), CityReadings.Target(aCity));
                        if (tgtChanged)
                            osmCityDiffs.Add($"{cName}.StabilityTarget=`{CityReadings.Text(CityReadings.Target(bCity))}% -> {CityReadings.Text(CityReadings.Target(aCity))}%`");
                        var bStDefs = (bCity.ActiveStatuses ?? new List<ActiveStatusDto>()).Select(x => x.DefinitionName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        var gainedStatuses = new List<string>();
                        foreach (var st in aCity.ActiveStatuses ?? new List<ActiveStatusDto>())
                        {
                            if (!string.IsNullOrWhiteSpace(st.DefinitionName) && !bStDefs.Contains(st.DefinitionName))
                            {
                                osmCityDiffs.Add($"{cName} gained `{st.DefinitionName}` ({st.RemainingTurns}t)");
                                gainedStatuses.Add(st.DefinitionName);
                            }
                        }
                        if (tgtChanged || gainedStatuses.Count > 0)
                        {
                            var aLines = aCity.StabilityBreakdown ?? new List<PropertyBreakdownLineDto>();
                            var bLineLabels = (bCity.StabilityBreakdown ?? new List<PropertyBreakdownLineDto>())
                                .Select(l => l.Label)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);
                            var newBreakdownLines = aLines
                                .Where(l => !string.IsNullOrWhiteSpace(l.Label) &&
                                            (!bLineLabels.Contains(l.Label) ||
                                             gainedStatuses.Any(gs => l.Label.Contains(gs, StringComparison.OrdinalIgnoreCase))))
                                .Select(l => $"`{l.Label}`={l.Gain:+0.#;-0.#;0}")
                                .ToList();
                            if (newBreakdownLines.Count > 0 || aLines.Count > 0)
                            {
                                var uncappedSum = EnginePanelInspector.ComputeUncappedStabilitySum(aCity);
                                string lineStr = newBreakdownLines.Count > 0 ? $"applied {string.Join(", ", newBreakdownLines.Order(StringComparer.Ordinal))}. " : "";
                                string clampNote = aLines.Any(l => l.Operation is "Min" or "Max" or "ClampMax" or "ClampMin" ||
                                    l.Label is "ClampMin" or "ClampMax") ? "clamped" : "reported";
                                string observed = uncappedSum.HasValue ? $"uncapped sum=`{CityReadings.Text(uncappedSum)}%` -> " : "";
                                osmCityDiffs.Add($"{cName}.StabilityBreakdown: {lineStr}{observed}{clampNote} Target=`{CityReadings.Text(CityReadings.Target(aCity))}%`");
                            }
                        }
                    }
                    string cityDelta = osmCityDiffs.Count > 0 ? $" | CityEffects=[{string.Join("; ", osmCityDiffs)}]" : string.Empty;
                    bool wasTechForSale = before.CultureAndCivics.ActiveOsmosisEvents.Any(ev =>
                        string.Equals(ev.OsmosisType, "TechnologyForSale", StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrWhiteSpace(p.GetValueOrDefault("eventIndex")) ||
                         ev.PoolAllocationIndex?.ToString(CultureInfo.InvariantCulture) == p.GetValueOrDefault("eventIndex")));
                    var bTech0 = before.Technology.Queue.FirstOrDefault();
                    var aTech0 = after.Technology.Queue.FirstOrDefault();
                    decimal? sciInvestedDelta = (bTech0 != null && aTech0 != null &&
                                              string.Equals(bTech0.DefinitionName, aTech0.DefinitionName, StringComparison.OrdinalIgnoreCase))
                        ? ResearchQueueTiming.Invested(aTech0) - ResearchQueueTiming.Invested(bTech0)
                        : null;
                    float? sciStockDelta = ObservedScienceStockDelta(before, after);
                    string techBoostNote = string.Empty;
                    if (decision.Equals("discard", StringComparison.OrdinalIgnoreCase))
                    {
                        if (techChanged)
                            techBoostNote = " (Dismissing `TechnologyForSale` triggers HUMANKIND's `Boost Research` lump-sum `+Science` grant, which finished your nearly-complete `[0]` research item!)";
                        else if (sciInvestedDelta > 0m && aTech0 != null)
                            techBoostNote = $" (`Boost Research` granted `+{sciInvestedDelta:0.###}` Science -> `{aTech0.DefinitionName}` `{ResearchQueueTiming.Value(ResearchQueueTiming.Invested(bTech0!))} -> {ResearchQueueTiming.Progress(after, aTech0)}` Sci!)";
                        else if (sciStockDelta > 0f)
                            techBoostNote = $" (`Boost Research` added `+{sciStockDelta:0.###}` Science to `CurrentResearchStock` [`{ResearchQueueTiming.Stock(before.Technology)} -> {ResearchQueueTiming.Stock(after.Technology)}`])";
                        else if (wasTechForSale)
                            techBoostNote = " (Dismissing `TechnologyForSale` triggers HUMANKIND's `Boost Research` lump-sum `+Science` grant via `DepartmentOfScience.GainResearch`; if not yet reflected in mid-turn `InvestedScience`, it commits onto your active research queue item at turn resolution — NOT a no-op.)";
                    }
                    return (true, $"Cultural Osmosis event resolved (`decision={decision}`): Money=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`, Influence=`{before.Economy.InfluenceStock:F1} -> {after.Economy.InfluenceStock:F1}`, CompletedTechs=`{before.Technology.CompletedCount} -> {after.Technology.CompletedCount}`{cityDelta}.{techBoostNote}");
                }
                return (false, $"Cultural Osmosis `{decision}` did not mutate engine state (offer expired, insufficient funds, or pool index unavailable in attached v0.3.0 bridge; note that `end_turn` does not block on inactive osmosis offers).");
            }

            case "choose_narrative_event":
            {
                ulong.TryParse(p.GetValueOrDefault("eventGuid"), out ulong eg);
                int chosenIdx = int.TryParse(p.GetValueOrDefault("choiceIndex"), out int ci) ? ci : -1;
                bool cleared = after.EventsAndNotifications.PendingNarrativeEvents.All(e => e.EventGuid != eg);
                if (!cleared)
                    return (false, $"Narrative event `{eg}` choice rejected — choose an available choice index.");

                var resolvedEv = before.EventsAndNotifications.PendingNarrativeEvents.FirstOrDefault(e => e.EventGuid == eg);
                var chosenOpt = resolvedEv?.Choices.FirstOrDefault(c => c.ChoiceIndex == chosenIdx);
                string choiceHeader = string.Empty;
                if (resolvedEv != null)
                {
                    string evTitle = !string.IsNullOrWhiteSpace(resolvedEv.Title) ? resolvedEv.Title : resolvedEv.DefinitionName;
                    string optTitle = chosenOpt != null && !string.IsNullOrWhiteSpace(chosenOpt.Title)
                        ? $" -> Choice `{chosenIdx}` (**{chosenOpt.Title}**)"
                        : (chosenIdx >= 0 ? $" -> Choice `{chosenIdx}`" : string.Empty);
                    choiceHeader = $" (**{evTitle}**{optTitle})";
                }

                var diffs = new List<string>();
                if (chosenOpt != null)
                {
                    bool current = LiveSocietyReadout.Current(before);
                    var expandedFx = NarrativeEffects.Lines(chosenOpt, current)
                        .Select(fx => current ? fx : MandatoryDecisionService.ExpandNarrativeEffectToken(fx, resolvedEv?.DefinitionName))
                        .Where(fx => !string.IsNullOrWhiteSpace(fx))
                        .ToList();
                    if (expandedFx.Count > 0)
                        diffs.Add($"ChoiceEffects=[{string.Join("; ", expandedFx)}]");
                    if (!current && !string.IsNullOrWhiteSpace(chosenOpt.IdeologyEffectSummary))
                        diffs.Add($"IdeologyShift=[{chosenOpt.IdeologyEffectSummary}]");
                }

                bool liveSocietyAfter = LiveSocietyReadout.Current(after);
                var beforeTraits = (before.EraAndCulture?.LegacyTraitNames ?? new List<string>())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var newTraits = new List<string>();
                foreach (var tr in after.EraAndCulture?.LegacyTraitNames ?? new List<string>())
                {
                    if (!string.IsNullOrWhiteSpace(tr) && !beforeTraits.Contains(tr))
                    {
                        var (nativeTitle, nativeDesc) = ResolveLiveLegacyTraitReadout(after, chosenOpt, tr);
                        string trTitle = !string.IsNullOrWhiteSpace(nativeTitle)
                            ? nativeTitle
                            : (liveSocietyAfter ? tr : (OfficialEnglishLocalization.ResolveOfficialTitle(tr) ?? tr));
                        string? trDesc = !string.IsNullOrWhiteSpace(nativeDesc)
                            ? nativeDesc
                            : (liveSocietyAfter ? null : OfficialEnglishLocalization.ResolveOfficialDescription(tr, 240));
                        newTraits.Add(!string.IsNullOrWhiteSpace(trDesc)
                            ? $"**{trTitle}** (`{tr}`: {trDesc})"
                            : $"**{trTitle}** (`{tr}`)");
                    }
                }
                if (newTraits.Count > 0)
                    diffs.Add($"PermanentLegacyTraitGained=[{string.Join("; ", newTraits)}]");

                var pastFame = DiplomacyNumbers.Read(before.Meta.OwnFameExact, before.Meta.OwnFame, true);
                var currentFame = DiplomacyNumbers.Read(after.Meta.OwnFameExact, after.Meta.OwnFame, true);
                if ((currentFame - pastFame) is < 0 or > 0)
                    diffs.Add($"Fame=`{pastFame:G29} -> {currentFame:G29}` (`{currentFame - pastFame:+0.############################;-0.############################;0}`)");
                if ((BalanceReading.Money(after.Economy) - BalanceReading.Money(before.Economy)) is < 0 or > 0)
                    diffs.Add($"Money=`{BalanceReading.Money(before.Economy):0.0###########################} -> {BalanceReading.Money(after.Economy):0.0###########################}` (`{DiplomacyNumbers.Signed(BalanceReading.Money(after.Economy) - BalanceReading.Money(before.Economy))}`)");
                if ((BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy)) is < 0 or > 0)
                    diffs.Add($"Influence=`{BalanceReading.Influence(before.Economy):0.0###########################} -> {BalanceReading.Influence(after.Economy):0.0###########################}` (`{DiplomacyNumbers.Signed(BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy))}`)");
                if ((DiplomacyNumbers.Science(after) - DiplomacyNumbers.Science(before)) is < 0 or > 0)
                    diffs.Add($"SciNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Science(before))} -> {DiplomacyNumbers.Signed(DiplomacyNumbers.Science(after))}/t`");
                if (ObservedScienceStockDelta(before, after) is float deltaStock && deltaStock != 0f)
                    diffs.Add($"ResearchStock=`{ResearchQueueTiming.Stock(before.Technology)} -> {ResearchQueueTiming.Stock(after.Technology)}`");
                if (CityReadings.Changed(CityReadings.Value(null, before.Economy.Stability), CityReadings.Value(null, after.Economy.Stability)))
                    diffs.Add($"AvgStability=`{CityReadings.Text(CityReadings.Value(null, before.Economy.Stability))}% -> {CityReadings.Text(CityReadings.Value(null, after.Economy.Stability))}%`");
                if (before.EraAndCulture?.EraStars != null && after.EraAndCulture?.EraStars != null)
                {
                    foreach (var aStar in after.EraAndCulture.EraStars)
                    {
                        var bStar = before.EraAndCulture.EraStars.FirstOrDefault(s =>
                            string.Equals(s.DefinitionName, aStar.DefinitionName, StringComparison.OrdinalIgnoreCase));
                        if (bStar != null && (CityReadings.Changed(EraProgress.Score(aStar), EraProgress.Score(bStar)) || aStar.UnlockedLevel != bStar.UnlockedLevel))
                        {
                            string sName = !string.IsNullOrWhiteSpace(aStar.Orientation) ? aStar.Orientation : aStar.DefinitionName;
                            diffs.Add($"EraStar({sName})=`{EraProgress.ScoreText(bStar)} -> {EraProgress.ScoreText(aStar)}` (Lvl `{aStar.UnlockedLevel}/{aStar.MaxLevel}`)");
                        }
                    }
                }
                foreach (var aAx in after.CultureAndCivics.IdeologicalAxes)
                {
                    var bAx = before.CultureAndCivics.IdeologicalAxes.FirstOrDefault(x => x.AxisName == aAx.AxisName);
                    if (bAx != null && bAx.Value != aAx.Value)
                        diffs.Add($"{OfficialEnglishLocalization.ResolveOfficialTitle(aAx.AxisName, aAx.LocalizedAxisName) ?? aAx.AxisName}=`{bAx.Value} -> {aAx.Value}`");
                }

                bool scoped=HumankindArena.PlayerScope.NarrativeScope.Current(before.Meta);
                var beforeArmyIds = before.Military.OwnArmies.Select(a => a.ArmyGuid).ToHashSet();
                foreach (var aArmy in after.Military.OwnArmies)
                {
                    if (!beforeArmyIds.Contains(aArmy.ArmyGuid))
                    {
                        string source=scoped?"NewOwnArmyRow":"SpawnedArmy";
                        diffs.Add($"{source}=`armyId={aArmy.ArmyGuid}` @ `({aArmy.Column},{aArmy.Row})` ({aArmy.Units.Count} unit(s), Str=`{ViewerUnitFacts.Measure(aArmy.CombatStrengthExact, aArmy.CombatStrength)}`)");
                        continue;
                    }
                    var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aArmy.ArmyGuid);
                    if (bArmy != null && aArmy.Units.Count != bArmy.Units.Count)
                        diffs.Add($"Army `{aArmy.ArmyGuid}` Units=`{bArmy.Units.Count} -> {aArmy.Units.Count}`");
                    if (bArmy != null && aArmy.Units.Count == bArmy.Units.Count &&
                        TreasuryReading.Amount(aArmy.CombatStrength, aArmy.CombatStrengthExact) is decimal currentStrength &&
                        TreasuryReading.Amount(bArmy.CombatStrength, bArmy.CombatStrengthExact) is decimal previousStrength &&
                        currentStrength != previousStrength)
                        diffs.Add($"Army `{aArmy.ArmyGuid}` Str=`{ViewerUnitFacts.Measure(bArmy.CombatStrengthExact, bArmy.CombatStrength)} -> {ViewerUnitFacts.Measure(aArmy.CombatStrengthExact, aArmy.CombatStrength)}`");
                }

                var statusCitiesByTag = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                var statusOrder = new List<string>();
                // Property modifiers and active statuses are independent player lists.
                // A new label can be the name of an ordinary district.
                var breakdownRows=new List<(string Tag,string City)>();
                void TrackProperty(PropertyBreakdownLineDto line,string property,string cityEntry)
                {
                    if(!scoped)
                    {
                        TrackCityStatus($"{line.Label} ({line.Gain:+0.#;-0.#;0} {property})",cityEntry);
                        return;
                    }
                    string amount=CityReadings.Text(CityReadings.Value(line.GainExact,line.Gain),"+0.###;-0.###;0");
                    breakdownRows.Add(($"{line.Label} ({property} gain={amount})",cityEntry));
                }
                void TrackCityStatus(string tag, string cityEntry)
                {
                    if (!statusCitiesByTag.TryGetValue(tag, out var list))
                    {
                        list = new List<string>();
                        statusCitiesByTag[tag] = list;
                        statusOrder.Add(tag);
                    }
                    if (!list.Contains(cityEntry))
                        list.Add(cityEntry);
                }

                foreach (var aCity in after.Settlements)
                {
                    var bCity = before.Settlements.FirstOrDefault(s => s.SettlementGuid == aCity.SettlementGuid);
                    if (bCity == null) continue;
                    string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
                    string cTag = $"{cName}(cityId={aCity.SettlementGuid})";
                    if (CityReadings.Changed(CityReadings.Industry(bCity), CityReadings.Industry(aCity)))
                        diffs.Add($"{cTag}.Industry=`{CityReadings.Text(CityReadings.Industry(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`");
                    if (CityReadings.Changed(CityReadings.Science(bCity), CityReadings.Science(aCity)))
                        diffs.Add($"{cTag}.Science=`{CityReadings.Text(CityReadings.Science(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`");
                    if (CityReadings.Changed(CityReadings.Money(bCity), CityReadings.Money(aCity)))
                        diffs.Add($"{cTag}.Money=`{CityReadings.Signed(CityReadings.Money(bCity))} -> {CityReadings.Signed(CityReadings.Money(aCity))}/t`");
                    if (CityReadings.Changed(CityReadings.Growth(bCity), CityReadings.Growth(aCity)))
                        diffs.Add($"{cTag}.GrowthNet=`{CityReadings.Signed(CityReadings.Growth(bCity))} -> {CityReadings.Signed(CityReadings.Growth(aCity))}/t`");
                    if (CityReadings.Changed(CityReadings.Target(bCity), CityReadings.Target(aCity)))
                        diffs.Add($"{cTag}.StabilityTarget=`{CityReadings.Text(CityReadings.Target(bCity))}% -> {CityReadings.Text(CityReadings.Target(aCity))}%`");

                    var bActDefs = (bCity.ActiveStatuses ?? new List<ActiveStatusDto>())
                        .Select(x => x.DefinitionName)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var st in aCity.ActiveStatuses ?? new List<ActiveStatusDto>())
                    {
                        if (!string.IsNullOrWhiteSpace(st.DefinitionName) && !bActDefs.Contains(st.DefinitionName))
                        {
                            string durPart = st.RemainingTurns > 0 ? $" ({st.RemainingTurns}t)" : string.Empty;
                            decimal? uncapped = EnginePanelInspector.ComputeUncappedStabilitySum(aCity);
                            string stabNote = CityReadings.Target(aCity) is decimal current && uncapped.HasValue && uncapped != current
                                ? $" [uncapped={uncapped:0.#}%->clamped {CityReadings.Text(CityReadings.Target(aCity))}%]"
                                : string.Empty;
                            TrackCityStatus($"`{st.DefinitionName}`{durPart}", $"{cTag}{stabNote}");
                        }
                    }

                    var bStabKeys = (bCity.StabilityBreakdown ?? new List<PropertyBreakdownLineDto>()).Select(x => x.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in aCity.StabilityBreakdown ?? new List<PropertyBreakdownLineDto>())
                    {
                        if (!string.IsNullOrWhiteSpace(line.Label) && !bStabKeys.Contains(line.Label))
                        {
                            decimal? uncapped = EnginePanelInspector.ComputeUncappedStabilitySum(aCity);
                            string stabNote = CityReadings.Target(aCity) is decimal current && uncapped.HasValue && uncapped != current
                                ? $" [uncapped={uncapped:0.#}%->clamped {CityReadings.Text(CityReadings.Target(aCity))}%]"
                                : string.Empty;
                            TrackProperty(line, "Stability", $"{cTag}{stabNote}");
                        }
                    }
                    var bIndKeys = (bCity.IndustryBreakdown ?? new List<PropertyBreakdownLineDto>()).Select(x => x.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in aCity.IndustryBreakdown ?? new List<PropertyBreakdownLineDto>())
                    {
                        if (!string.IsNullOrWhiteSpace(line.Label) && !bIndKeys.Contains(line.Label))
                            TrackProperty(line, "Industry", cTag);
                    }
                }
                if (statusOrder.Count > 0)
                {
                    var formattedStatuses = statusOrder.Select(tag => $"{tag} on [{string.Join(", ", statusCitiesByTag[tag])}]");
                    diffs.Add($"NewCityStatuses=[{string.Join("; ", formattedStatuses)}]");
                }
                if (breakdownRows.Count>0)
                {
                    var groups=breakdownRows.GroupBy(e=>e.Tag,StringComparer.OrdinalIgnoreCase)
                        .Select(g=>$"{g.Key} on [{string.Join(", ",g.Select(e=>e.City).Distinct())}]");
                    diffs.Add($"NewCityBreakdownRows=[{string.Join("; ",groups)}]");
                }
                string deltaSuffix = diffs.Count > 0
                    ? $" Applied Effects & Deltas: {string.Join(", ", diffs)}."
                    : $" Treasury=`{after.Economy.MoneyStock:F1}`, Influence=`{after.Economy.InfluenceStock:F1}` (no immediate numeric stock/yield delta observed; check `view_panel(tab=\"cultures\")` for permanent Legacy Traits or city/army status panels).";
                if (LiveSocietyReadout.Current(before))
                    return (true, $"Narrative event `{eg}`{choiceHeader} resolved. Listed effects and observations including concurrent changes. " + string.Join(", ", diffs));
                return (true, $"Narrative event `{eg}`{choiceHeader} resolved!{deltaSuffix}");
            }

            case "choose_religious_tenet":
            {
                string tn = p.GetValueOrDefault("tenetName") ?? string.Empty;
                var beforeRel = before.Religion.StateReligionIndex >= 0
                    ? before.Religion.KnownReligions.FirstOrDefault(r => r.ReligionIndex == before.Religion.StateReligionIndex)
                    : null;
                var afterRel = after.Religion.StateReligionIndex >= 0
                    ? after.Religion.KnownReligions.FirstOrDefault(r => r.ReligionIndex == after.Religion.StateReligionIndex)
                    : null;
                bool tierAdvanced = afterRel != null && beforeRel != null && afterRel.Tier > beforeRel.Tier;
                bool inAdoptedList = afterRel?.AdoptedTenetNames != null &&
                                     afterRel.AdoptedTenetNames.Any(a => a.Equals(tn, StringComparison.OrdinalIgnoreCase));
                bool ownerMatches = after.Religion.StateReligionIndex >= 0 &&
                                    after.Religion.Tenets.Any(t => t.DefinitionName.Equals(tn, StringComparison.OrdinalIgnoreCase) && t.OwnerReligionIndex == after.Religion.StateReligionIndex);
                bool adopted = after.Religion.StateReligionIndex >= 0 &&
                               (before.Religion.StateReligionIndex < 0 || tierAdvanced || inAdoptedList || ownerMatches);
                string totPop = EnginePanelInspector.FormatPopulationReading(EnginePanelInspector.ResolveNativeTotalPopulation(after));
                string threshold = after.Religion.FirstReligionPopulationThreshold is int n && n >= 0 ? n.ToString(CultureInfo.InvariantCulture) : "unknown";
                string unmetDetail = after.Religion.StateReligionIndex < 0
                    ? $"Total population {totPop}, founding threshold {threshold}, current eligibility " +
                        (after.Religion.CanCreateFirstReligion?.ToString() ?? "unknown") + ". Check the religion panel."
                    : "Review follower thresholds, leadership and the listed choices in view_panel(tab='religion').";
                string requestedAffinity = p.GetValueOrDefault("religionAffinity") ?? string.Empty;
                string affinityResult = requestedAffinity.Length == 0 ? string.Empty :
                    (string.Equals(after.Religion.StateReligionAffinity, requestedAffinity, StringComparison.OrdinalIgnoreCase)
                        ? $" State religion affinity confirmed as {requestedAffinity}."
                        : " Requested affinity unconfirmed. Check view_panel(tab='religion') before any further action.");
                return adopted
                    ? (true, $"Adopted Religious Tenet `{tn}` (StateReligionIndex=`{after.Religion.StateReligionIndex}`, Tier=`{afterRel?.Tier.ToString(CultureInfo.InvariantCulture) ?? "unknown"}`)!{affinityResult}"+
                        (bridgeRes.OrderType=="OrderCreateFirstReligion" && ConsistentNativeResult(bridgeRes) &&
                            FoundingRecord(before,after,p)?FoundingReadback(before,after):NextTenetReading(cmd,bridgeRes,before,after)))
                    : (false, $"Tenet `{tn}` could not be adopted now — {unmetDetail}");
            }

            case "claim_wonder":
            {
                string wn = p.GetValueOrDefault("wonderName") ?? string.Empty;
                var aw = after.WondersAndProjects.ArtificialWonders.FirstOrDefault(x => x.DefinitionName.Equals(wn, StringComparison.OrdinalIgnoreCase));
                if (aw != null && aw.ClaimedByEmpireIndex == empireIndex)
                {
                    string wFame = ClaimFamePreview(empireIndex,after,aw);
                    var beforeAw = before.WondersAndProjects?.ArtificialWonders?.FirstOrDefault(x => x.DefinitionName.Equals(wn, StringComparison.OrdinalIgnoreCase));
                    var wonderForEffects = aw.EffectLines is { Count: > 0 } ? aw : (beforeAw?.EffectLines is { Count: > 0 } ? beforeAw : aw);
                    bool bridgePopulatedWonders = LiveSocietyReadout.Current(after) ||
                        after.WondersAndProjects.ArtificialWonders.Any(x => x?.EffectLines is { Count: > 0 }) ||
                        before.WondersAndProjects?.ArtificialWonders?.Any(x => x?.EffectLines is { Count: > 0 }) == true;
                    string? wFx = EnginePanelInspector.ResolveWonderEffectDescription(
                        wonderForEffects, 160, stripFlavorParentheticals: false, bridgePopulatedAny: bridgePopulatedWonders);
                    string fxPart = string.IsNullOrWhiteSpace(wFx) ? "" : $" | Effects: {wFx}";
                    decimal? paidInf = BalanceReading.Influence(after.Economy) - BalanceReading.Influence(before.Economy);
                    string infPart = $" | Net Influence change=`{paidInf?.ToString("G29") ?? "unknown"}` (`{EnginePanelInspector.WonderPrice(BalanceReading.Influence(before.Economy), "0.0##")} -> {EnginePanelInspector.WonderPrice(BalanceReading.Influence(after.Economy), "0.0##")}`), NextWonderClaimThreshold=`{EnginePanelInspector.WonderPrice(EnginePanelInspector.ClaimThreshold(after.WondersAndProjects))}` Inf";
                    string steps=$"Inspect valid hexes via `map_city(cityId, previewItem=\"{aw.DefinitionName}\")` and place it via `city_queue(cityId, op=\"start_shared\", item=\"{aw.DefinitionName}\", x, y)`. Refresh the project and city queue before joining via `shared` with the exact ParticipationDefinitionName.";
                    if(ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20))
                    {
                        // A permission to select a site is neither a valid tile nor a construction order.
                        steps=$"No site confirmed. Check `map_city(cityId, previewItem=\"{aw.DefinitionName}\")`.";
                        if(aw.PlacementCheckKnown==true && aw.CanPlaceNow==true && !aw.IsBuilt && !aw.IsInConstruction &&
                           aw.Status=="Claimed" && aw.IsClaimedByViewer && aw.ClaimerEmpireIndex==empireIndex &&
                           aw.CurrentEmpireIndex==empireIndex && aw.BuiltTileIndex<0 &&
                           (aw.ValidPlacementSitesKnown!=true || aw.ValidPlacementSiteCount>0))
                            steps+=$" Only for a confirmed site use `city_queue(cityId, op=\"start_shared\", item=\"{aw.DefinitionName}\", x, y)`. "+
                                "Recheck the project and city queue before joining via `shared` with the exact ParticipationDefinitionName.";
                        else steps+=" Recheck placement eligibility before any construction order.";
                    }
                    return (true, $"Claimed Cultural Wonder **{OfficialEnglishLocalization.FormatDefinitionLabel(aw.LocalizedName, aw.DefinitionName)}** (Claim only. {wFame}{infPart}{fxPart})! {steps}");
                }
                return (false, $"Wonder `{wn}` claim failed.");
            }

            case "use_affinity_ability":
                return TryVerifyLegacyAffinityDiff(before, after, p, empireIndex);

            case "configure_gift":
            case "configure_surrender_terms":
            case "change_state_religion":
            case "trade_resource":
            case "patronize_minor":
            case "set_patronage_levels":
            case "minor_treaty":
            case "diplomatic_action":
            case "clear_bought_trade":
                return TryVerifyLegacyDiplomacyDiff(empireIndex, cmd, bridgeRes, before, after, p, act);

            default:
                return null;
        }
    }

    private static (string? Title, string? Description) ResolveLiveLegacyTraitReadout(
        EmpireCompleteHumanView after, NarrativeChoiceDto? chosenOpt, string traitName)
    {
        string? title = null;
        string? desc = null;
        if (chosenOpt?.Effects != null)
        {
            var matchedFx = chosenOpt.Effects
                .Where(fx => fx != null && fx.DefinitionNames != null &&
                             fx.DefinitionNames.Any(d => string.Equals(d, traitName, StringComparison.OrdinalIgnoreCase)) &&
                             !string.IsNullOrWhiteSpace(fx.LocalizedDescription))
                .Select(fx => LateTelemetryInlineSummaries.CleanNativeMarkup(fx.LocalizedDescription).Trim())
                .Where(s => s.Length > 0)
                .ToList();
            if (matchedFx.Count > 0) desc = string.Join("; ", matchedFx);
        }
        if (after.EraAndCulture?.NextEraCultureOptions != null)
        {
            foreach (var opt in after.EraAndCulture.NextEraCultureOptions)
            {
                if (opt == null) continue;
                var traitRef = opt.LegacyTraits?.FirstOrDefault(r =>
                    r != null && string.Equals(r.DefinitionName, traitName, StringComparison.OrdinalIgnoreCase));
                if (traitRef != null)
                {
                    if (string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(traitRef.LocalizedName))
                        title = LateTelemetryInlineSummaries.CleanNativeMarkup(traitRef.LocalizedName).Trim();
                    if (string.IsNullOrWhiteSpace(desc) && !string.IsNullOrWhiteSpace(traitRef.StaticDescription))
                        desc = LateTelemetryInlineSummaries.CleanNativeMarkup(traitRef.StaticDescription).Trim();
                }
                if (string.IsNullOrWhiteSpace(desc) &&
                    string.Equals(opt.LegacyTraitName, traitName, StringComparison.OrdinalIgnoreCase) &&
                    opt.LegacyTraitEffects is { Count: > 0 })
                {
                    var lines = opt.LegacyTraitEffects
                        .Select(l => LateTelemetryInlineSummaries.CleanNativeMarkup(l).Trim())
                        .Where(l => l.Length > 0)
                        .ToList();
                    if (lines.Count > 0) desc = string.Join("; ", lines);
                }
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(desc)) break;
            }
        }
        return (title, desc);
    }
}
