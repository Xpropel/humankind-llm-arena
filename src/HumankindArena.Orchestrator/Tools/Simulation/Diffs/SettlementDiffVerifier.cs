using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (bool VerifiedOk, string Feedback)? TryVerifySettlementDiff(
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
            case "detach_territory_from_city":
            {
                ulong.TryParse(p.GetValueOrDefault("citySettlementGuid"), out ulong cGuid);
                int.TryParse(p.GetValueOrDefault("territoryIndex"), out int tIdx);
                var bCity = before.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
                var aCity = after.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
                var newCamp = after.Settlements.FirstOrDefault(s => s.MainTerritoryIndex == tIdx && !s.Status.Equals("City", StringComparison.OrdinalIgnoreCase));
                if ((aCity != null && bCity != null && aCity.AttachedTerritoryIndices.Count < bCity.AttachedTerritoryIndices.Count) ||
                    after.Settlements.Count > before.Settlements.Count ||
                    newCamp != null)
                {
                    string campInfo = newCamp != null
                        ? $" Detached Outpost is now `outpostId={newCamp.SettlementGuid}` (`Status={newCamp.Status}`, UpgradeToCity: Available=`{newCamp.EvolveCityAction?.IsAvailable}`, Cost=`{ExpansionQuote.Price(newCamp.EvolveCityAction?.CostExact, newCamp.EvolveCityAction?.Cost)}` Inf)."
                        : string.Empty;
                    return (true, $"Detached Terr#{tIdx} from {MapIdentity.Name(aCity?.Name)}. Parent City StabilityTarget=`{aCity?.StabilityTarget:F0}%`.{campInfo}");
                }
                return (false, $"Detaching Terr#{tIdx} was rejected by Sandbox (cannot detach MainTerritoryIndex or while besieged).");
            }

            case "buyout_available_construction":
            {
                int.TryParse(p.GetValueOrDefault("tileIndex"), out int depTile);
                string cDef = p.GetValueOrDefault("constructibleName") ?? "unknown";
                bool builtOnTile = after.Settlements.SelectMany(s => s.Districts).Any(d => d.TileIndex == depTile && !before.Settlements.SelectMany(bs => bs.Districts).Any(bd => bd.TileIndex == depTile));
                bool infSpent = after.Economy.InfluenceStock < before.Economy.InfluenceStock - 0.5f;
                bool accessGained = after.Economy.ExtractedStrategicsCount > before.Economy.ExtractedStrategicsCount ||
                                    after.Economy.ExtractedLuxuriesCount > before.Economy.ExtractedLuxuriesCount;
                if (builtOnTile || infSpent || accessGained)
                {
                    return (true, $"Outpost Influence buyout (`OrderBuyoutAvailableConstruction`) completed `{cDef}`! Influence=`{before.Economy.InfluenceStock:F1} -> {after.Economy.InfluenceStock:F1}`.");
                }
                return (false, $"Outpost Influence buyout of `{cDef}` was rejected by Sandbox (verify Outpost is completed `Camp`, extraction technology is unlocked, tile is unextracted & visible, and Influence covers `BuyoutWithInfluenceCost`).");
            }

            case "invest_resource_deposit":
            {
                int.TryParse(p.GetValueOrDefault("tileIndex"), out int depTile);
                bool isMerchant = string.Equals(before.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
                bool wantsBuyout = string.Equals(p.GetValueOrDefault("buyout"), "true", StringComparison.OrdinalIgnoreCase);
                bool builtOnTile = after.Settlements.SelectMany(s => s.Districts).Any(d => d.TileIndex == depTile && !before.Settlements.SelectMany(bs => bs.Districts).Any(bd => bd.TileIndex == depTile));
                bool moneyGained = after.Economy.MoneyStock > before.Economy.MoneyStock + 0.5f;
                bool infSpent = after.Economy.InfluenceStock < before.Economy.InfluenceStock - 0.5f;
                bool resChanged = builtOnTile ||
                                  infSpent ||
                                  moneyGained ||
                                  after.Economy.MoneyStock < before.Economy.MoneyStock - 0.5f ||
                                  after.Economy.ExtractedStrategicsCount > before.Economy.ExtractedStrategicsCount ||
                                  after.Economy.ExtractedLuxuriesCount > before.Economy.ExtractedLuxuriesCount;
                if (resChanged)
                {
                    if (isMerchant)
                    {
                        decimal? moneyDelta = (BalanceReading.Money(after.Economy)-BalanceReading.Money(before.Economy));
                        string modeLabel = wantsBuyout
                            ? "Merchant Power Investor (`OrderResourceDepositInvestmentBuyout`) instantly built Extractor"
                            : "Merchant Power Investor (`OrderResourceDepositInvestment`) invested in extracted deposit";
                        string moneyDeltaTag = moneyDelta is <0 or >0 ? $" (`{moneyDelta:+0.0##;-0.0##}`)" : string.Empty;
                        string cdTag = after.EraAndCulture.AffinityStatus != null &&
                                       after.EraAndCulture.AffinityStatus.TryGetValue("CooldownTurns", out string? cdAfter) &&
                                       int.TryParse(cdAfter, out int cdInt) && cdInt > 0
                            ? $" | Affinity Cooldown now `{cdInt}` turns (1 Power Investor activation per cooldown cycle)"
                            : string.Empty;
                        return (true, $"{modeLabel}! Influence=`{before.Economy.InfluenceStock:F1} -> {after.Economy.InfluenceStock:F1}`, Money=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`{moneyDeltaTag}{cdTag}.");
                    }
                    return (true, $"Outpost resource extractor started! Remaining Influence=`{after.Economy.InfluenceStock:F1}`, Money=`{after.Economy.MoneyStock:F1}`.");
                }
                if (isMerchant)
                    return (false, "Merchant Power Investor rejected by Sandbox (verify cooldown is 0, sufficient Influence stock, deposit is explored/revealed & in an own/peaceful-Major/contacted-Minor territory, and extraction tech is unlocked if unextracted).");
                return (false, "Outpost deposit development rejected (check Influence cost for Outpost extractor investment, verify extraction technology is completed, or if inside a City territory use `city_queue`).");
            }

            case "buyout_construction":
            {
                ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid);
                // A missing index is unknown. Do not silently inspect queue head (index 0),
                // since that can attach a real item label to an otherwise malformed receipt.
                int qIdx = int.TryParse(p.GetValueOrDefault("constructionIndex"), out int qi) ? qi : -1;
                var bCity = before.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                var aCity = after.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid);
                bool changed = after.Economy.MoneyStock < before.Economy.MoneyStock - 0.1f ||
                               (aCity != null && bCity != null && (aCity.ConstructionQueue.Count < bCity.ConstructionQueue.Count || aCity.Population < bCity.Population));
                if (changed && aCity != null)
                {
                    var boughtItem = bCity != null && qIdx >= 0 && qIdx < bCity.ConstructionQueue.Count
                        ? bCity.ConstructionQueue[qIdx]
                        : null;
                    string coordPart = string.Empty;
                    if (boughtItem != null && boughtItem.TargetTileIndex >= 0)
                    {
                        int bx = boughtItem.TargetColumn >= 0 ? boughtItem.TargetColumn : (worldW > 0 ? boughtItem.TargetTileIndex % worldW : -1);
                        int by = boughtItem.TargetRow >= 0 ? boughtItem.TargetRow : (worldW > 0 ? boughtItem.TargetTileIndex / worldW : -1);
                        if (bx >= 0 && by >= 0)
                            coordPart = $" @ ({bx},{by})";
                    }
                    string itemTag = boughtItem != null
                        ? $" (`{OfficialEnglishLocalization.FormatDefinitionLabel(boughtItem.LocalizedName, boughtItem.DefinitionName)}`{coordPart})"
                        : string.Empty;
                    decimal? moneyPaid=BalanceReading.Money(before.Economy)-BalanceReading.Money(after.Economy);
                    decimal? popPaid = bCity != null ? CityReadings.Population(bCity) - CityReadings.Population(aCity) : null;
                    bool isPopBuyout = string.Equals(p.GetValueOrDefault("currency"), "Population", StringComparison.OrdinalIgnoreCase);
                    float quotedMoneyCost = !isPopBuyout && boughtItem != null && boughtItem.BuyoutMoneyCost > 0.5f
                        ? boughtItem.BuyoutMoneyCost.Value
                        : 0f;
                    decimal? netStockDrop=moneyPaid;
                    decimal? concurrentDelta=quotedMoneyCost>0 ? (decimal)quotedMoneyCost-netStockDrop : null;
                    string costTag;
                    if (p.GetValueOrDefault("currency")=="Influence" && boughtItem?.Presentation is { } ui)
                    {
                        costTag=$"Quoted Influence=`{ui.InfluenceCost:0.###}` | Net Influence=`{before.Economy.InfluenceStock:0.###} -> {after.Economy.InfluenceStock:0.###}`";
                    }
                    else if (!isPopBuyout && quotedMoneyCost > 0.5f && (concurrentDelta is >1.5m or <-1.5m))
                    {
                        decimal? netDelta = (BalanceReading.Money(after.Economy)-BalanceReading.Money(before.Economy));
                        costTag = $"BuyoutPrice=`{quotedMoneyCost:F0}` Money (exact engine buyout cost) | NetTreasury=`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}` (net `{netDelta:+0.0;-0.0;0.0}`; includes `{concurrentDelta:+0.0;-0.0;0.0}` concurrent simultaneous-turn treasury inflow/outflow between snapshots, e.g. trade license revenue), Pop=`{CityReadings.PopulationText(aCity)}`";
                    }
                    else if (!isPopBuyout && moneyPaid>0m)
                    {
                        costTag = $"Paid=`{moneyPaid:F1}` Money (`{before.Economy.MoneyStock:F1} -> {after.Economy.MoneyStock:F1}`), Pop=`{CityReadings.PopulationText(aCity)}`";
                    }
                    else if (isPopBuyout && popPaid > 0m)
                    {
                        costTag = $"Paid=`{popPaid:0.###}` Pop (`{CityReadings.Text(CityReadings.Population(bCity!))} -> {CityReadings.PopulationText(aCity)}`), Remaining Money=`{after.Economy.MoneyStock:F1}`";
                    }
                    else
                    {
                        costTag = $"Remaining Money=`{after.Economy.MoneyStock:F1}`, Pop=`{CityReadings.PopulationText(aCity)}`";
                    }
                    var cityDeltas = new List<string>();
                    if (bCity != null)
                    {
                        if (CityReadings.Changed(CityReadings.Capacity(bCity), CityReadings.Capacity(aCity)))
                            cityDeltas.Add($"PopCap=`{CityReadings.Text(CityReadings.Capacity(bCity))} -> {CityReadings.Text(CityReadings.Capacity(aCity))}`");
                        if (CityReadings.Changed(CityReadings.Growth(bCity), CityReadings.Growth(aCity)))
                            cityDeltas.Add($"EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(bCity))} -> {CityReadings.Signed(CityReadings.Growth(aCity))}/t`");
                        if (CityReadings.Changed(CityReadings.Industry(bCity), CityReadings.Industry(aCity)))
                            cityDeltas.Add($"Ind=`{CityReadings.Text(CityReadings.Industry(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`");
                        if (CityReadings.Changed(CityReadings.Money(bCity), CityReadings.Money(aCity)))
                            cityDeltas.Add($"Money=`{CityReadings.Signed(CityReadings.Money(bCity))} -> {CityReadings.Signed(CityReadings.Money(aCity))}/t`");
                        if (CityReadings.Changed(CityReadings.Science(bCity), CityReadings.Science(aCity)))
                            cityDeltas.Add($"Sci=`{CityReadings.Text(CityReadings.Science(bCity), "+0.0##;-0.0##;+0.0")} -> {CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`");
                        if (aCity.Yields.Influence is float ai && bCity.Yields.Influence is float bi && ai!=bi)
                            cityDeltas.Add($"Inf=`{bi:0.###} -> {ai:0.###}/t`");
                        if (CityReadings.Changed(CityReadings.Target(bCity), CityReadings.Target(aCity)))
                            cityDeltas.Add($"StabilityTarget=`{CityReadings.Text(CityReadings.Target(bCity))}% -> {CityReadings.Text(CityReadings.Target(aCity))}%`");
                        if (bCity.Workplaces != null && aCity.Workplaces != null)
                        {
                            foreach (var aWp in aCity.Workplaces)
                            {
                                var bWp = bCity.Workplaces.FirstOrDefault(w =>
                                    string.Equals(w.WorkplaceType, aWp.WorkplaceType, StringComparison.OrdinalIgnoreCase));
                                if (bWp != null &&
                                    (aWp.MaxSlots != bWp.MaxSlots || aWp.AssignedPopulation != bWp.AssignedPopulation))
                                {
                                    string fullTag = aWp.MaxSlots > 0 && aWp.AssignedPopulation >= aWp.MaxSlots ? " [FULL]" : string.Empty;
                                    cityDeltas.Add($"{aWp.WorkplaceType}Slots=`{bWp.AssignedPopulation:F0}/{bWp.MaxSlots:F0} -> {aWp.AssignedPopulation:F0}/{aWp.MaxSlots:F0}`{fullTag}");
                                }
                            }
                        }
                    }
                    string cityDeltaTag = cityDeltas.Count > 0 ? $" | CityDeltas: [{string.Join(", ", cityDeltas)}]" : string.Empty;
                    var empireRewards = new List<string>();
                    var priorFame = TreasuryReading.Amount(before.Meta.OwnFame, before.Meta.OwnFameExact);
                    var currentFame = TreasuryReading.Amount(after.Meta.OwnFame, after.Meta.OwnFameExact);
                    if (CityReadings.Changed(priorFame, currentFame))
                        empireRewards.Add($"Fame=`{priorFame:0.###} -> {currentFame:0.###}` (`{currentFame - priorFame:+0.###;-0.###}`)");
                    var priorInfluence = TreasuryReading.InfluenceNet(before.Economy);
                    var currentInfluence = TreasuryReading.InfluenceNet(after.Economy);
                    if (CityReadings.Changed(priorInfluence, currentInfluence))
                        empireRewards.Add($"InfNet=`{CityReadings.Signed(priorInfluence)} -> {CityReadings.Signed(currentInfluence)}/t`");
                    var priorScience = TreasuryReading.Science(before.Economy);
                    var currentScience = TreasuryReading.Science(after.Economy);
                    if (CityReadings.Changed(priorScience, currentScience))
                        empireRewards.Add($"SciNet=`{CityReadings.Signed(priorScience)} -> {CityReadings.Signed(currentScience)}/t`");
                    string empireRewardTag = empireRewards.Count > 0 ? $" | EmpireRewards: [{string.Join(", ", empireRewards)}]" : string.Empty;
                    var starDeltas = new List<string>();
                    if (before.EraAndCulture?.EraStars != null && after.EraAndCulture?.EraStars != null)
                    {
                        foreach (var aStar in after.EraAndCulture.EraStars)
                        {
                            var bStar = before.EraAndCulture.EraStars.FirstOrDefault(s =>
                                string.Equals(s.DefinitionName, aStar.DefinitionName, StringComparison.OrdinalIgnoreCase));
                            if (bStar != null &&
                                (CityReadings.Changed(EraProgress.Score(aStar), EraProgress.Score(bStar)) || aStar.UnlockedLevel != bStar.UnlockedLevel))
                            {
                                string sName = !string.IsNullOrWhiteSpace(aStar.Orientation) ? aStar.Orientation : aStar.DefinitionName;
                                string threshPart = EraProgress.Target(aStar) is decimal nextGoal
                                    ? $"/{nextGoal:0.###}"
                                    : " (MAXED)";
                                starDeltas.Add($"{sName} `{EraProgress.ScoreText(bStar)} -> {EraProgress.ScoreText(aStar)}{threshPart}` (Lvl `{aStar.UnlockedLevel}/{aStar.MaxLevel}`)");
                            }
                        }
                    }
                    string starDeltaTag = starDeltas.Count > 0 ? $" | EraStars: [{string.Join(", ", starDeltas)}]" : string.Empty;
                    return (true, $"Buyout completed in {MapIdentity.Name(aCity.Name)}{itemTag}! {costTag}{cityDeltaTag}{empireRewardTag}{starDeltaTag}.\n{EditableQueueToolHandler.FormatLiveCityQueueTimeline(aCity, after)}");
                }
                return (false, "Buyout rejected by Sandbox (insufficient Money/Pop or item cannot be bought out).");
            }


            case "found_outpost":
            {
                int settleTile = int.TryParse(p.GetValueOrDefault("tileIndex"), out int st) ? st : -1;
                ulong.TryParse(p.GetValueOrDefault("armyGuid"), out ulong founderGuid);
                int? targetTerrIdx = settleTile >= 0
                    ? (before.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == settleTile)?.TerritoryIndex ??
                       after.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == settleTile)?.TerritoryIndex)
                    : null;
                var afterTerr = targetTerrIdx is int aTid && aTid >= 0
                    ? after.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == aTid)
                    : null;
                var beforeTerr = targetTerrIdx is int bTid && bTid >= 0
                    ? before.Map.ExploredTerritories.FirstOrDefault(t => t.TerritoryIndex == bTid)
                    : null;
                bool terrNowOurs = afterTerr != null &&
                                   afterTerr.OwnerEmpireIndex == empireIndex &&
                                   (beforeTerr == null || beforeTerr.OwnerEmpireIndex != empireIndex);
                bool founded = after.Settlements.Count > before.Settlements.Count ||
                               after.Economy.InfluenceStock < before.Economy.InfluenceStock - 1f ||
                               terrNowOurs;
                if (founded)
                {
                    var newest = (targetTerrIdx is int nTid && nTid >= 0
                        ? after.Settlements.FirstOrDefault(s => s.MainTerritoryIndex == nTid)
                        : null) ?? (after.Settlements.Count > before.Settlements.Count ? after.Settlements.LastOrDefault() : null);

                    string statusLabel = !string.IsNullOrWhiteSpace(newest?.Status)
                        ? newest!.Status
                        : (!string.IsNullOrWhiteSpace(afterTerr?.SettlementStatus) &&
                           !afterTerr!.SettlementStatus.Equals("None", StringComparison.OrdinalIgnoreCase)
                            ? afterTerr.SettlementStatus
                            : "BeingSettled");

                    string settleTimerPart = string.Empty;
                    var evolveItem = newest?.ConstructionQueue?.FirstOrDefault();
                    if (evolveItem != null && statusLabel.Equals("BeingSettled", StringComparison.OrdinalIgnoreCase))
                    {
                        var estimate = ConstructionQueueTiming.For(evolveItem, newest!, after);
                        settleTimerPart = $", OutpostCreation=`{estimate.Progress}` Prod (~`{estimate.Duration}`t to `Camp`)";
                    }

                    string founderNote = string.Empty;
                    if (founderGuid > 0)
                    {
                        var bArmy = before.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == founderGuid);
                        var aArmy = after.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == founderGuid);
                        if (aArmy != null)
                        {
                            float? mpLeft = HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(aArmy) * aArmy.MovementSpeed;
                            int bUnits = bArmy?.Units.Count ?? aArmy.Units.Count;
                            string unitNote = aArmy.Units.Count == bUnits
                                ? $"remains intact (`{aArmy.Units.Count}` unit(s), not consumed)"
                                : $"now `{aArmy.Units.Count}/{bUnits}` unit(s)";
                            founderNote = $" Founding `armyId={aArmy.ArmyGuid}` @ `({aArmy.Column},{aArmy.Row})` {unitNote} with MP=`{mpLeft:0.0}/{aArmy.MovementSpeed:0.0}`.";
                        }
                    }

                    if (newest != null)
                        return (true, $"Outpost founded! `outpostId={newest.SettlementGuid}` @ `({newest.Column},{newest.Row})` in Terr#{newest.MainTerritoryIndex} (`Status={statusLabel}`{settleTimerPart}). Remaining Influence=`{after.Economy.InfluenceStock:F1}`.{founderNote}");
                    string coordStr = settleTile >= 0 && after.Meta.WorldWidth > 0
                        ? $" @ `({settleTile % after.Meta.WorldWidth},{settleTile / after.Meta.WorldWidth})`"
                        : string.Empty;
                    string terrLabel = targetTerrIdx.HasValue
                        ? $"Terr#{targetTerrIdx.Value.ToString(CultureInfo.InvariantCulture)}"
                        : "Terr#unknown";
                    return (true, $"Outpost founded{coordStr} in {terrLabel} (`Status={statusLabel}`). Remaining Influence=`{after.Economy.InfluenceStock:F1}`.{founderNote}");
                }
                return (false, "No new outpost was verified. Recheck the selected army's position and native action menu before deciding.");
            }

            case "evolve_outpost_to_city":
            {
                ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid);
                var bOutpost = before.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == sGuid);
                var aCity = after.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == sGuid);
                if (aCity != null && aCity.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                {
                    return (true,
                        $"Outpost `{sGuid}` upgraded into City **{MapIdentity.Name(aCity.Name)}** (`cityId={aCity.SettlementGuid}`)! Cities=`{after.Economy.CityCountingTowardCap}/{after.Economy.CityCap}` (CityCapUpkeep=`{after.Economy.CulturalInfluenceCityCapUpkeep:0.#}` Inf/t), Remaining Influence=`{after.Economy.InfluenceStock:F1}`, Industry=`{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`. Queue is currently EMPTY — call `city_queue` before `end_turn`!\n{EnginePanelInspector.FormatCitySelectableBuildMenu(aCity, after, maxCandidatesPerDistrict: 5)}");
                }
                var details = new List<string>(4);
                var observed = aCity ?? bOutpost;
                if (observed == null)
                    return (false, $"Outpost `{sGuid}` could not be upgraded (settlement not found in before/after snapshots).");
                details.Add($"Status={observed.Status}");
                if (bOutpost?.EvolveCityAction is { } evolveAct)
                {
                    details.Add($"Available={evolveAct.IsAvailable}");
                    if (!string.IsNullOrWhiteSpace(evolveAct.FailureFlags) &&
                        !evolveAct.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                        details.Add($"FailureFlags={evolveAct.FailureFlags}");
                    if (evolveAct.CostExact.HasValue || evolveAct.Cost.HasValue)
                    {
                        string curr = !string.IsNullOrWhiteSpace(evolveAct.CurrencyType)
                            ? evolveAct.CurrencyType
                            : "currency-unknown";
                        details.Add($"Cost={ExpansionQuote.Price(evolveAct.CostExact, evolveAct.Cost)} {curr}");
                    }
                }
                if (bridgeRes?.EngineFailureFlags is { Count: > 0 } eFlags)
                    details.Add($"EngineFailureFlags={string.Join(",", eFlags)}");
                return (false, $"Outpost `{sGuid}` was not upgraded to a City ({string.Join("; ", details)}).");
            }

            case "attach_territory_to_city":
            {
                ulong.TryParse(p.GetValueOrDefault("citySettlementGuid"), out ulong cGuid);
                string? campParam = p.GetValueOrDefault("campSettlementGuid");
                if (string.IsNullOrWhiteSpace(campParam))
                    campParam = p.GetValueOrDefault("outpostSettlementGuid");
                ulong.TryParse(campParam, out ulong oGuid);
                var bCity = before.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
                var aCity = after.Settlements.FirstOrDefault(s => s.SettlementGuid == cGuid);
                bool countIncreased = aCity != null && bCity != null && aCity.AttachedTerritoryIndices.Count > bCity.AttachedTerritoryIndices.Count;
                bool outpostMerged = oGuid > 0 &&
                                     before.Settlements.Any(s => s.SettlementGuid == oGuid) &&
                                     after.Settlements.All(s => s.SettlementGuid != oGuid) &&
                                     after.Economy.InfluenceStock < before.Economy.InfluenceStock - 0.5f;
                if (aCity != null && (countIncreased || outpostMerged))
                    return (true, $"Attached territory to {MapIdentity.Name(aCity.Name)}! Territories=[{string.Join(",", aCity.AttachedTerritoryIndices)}], StabilityTarget=`{CityReadings.Text(CityReadings.Target(aCity))}%`, Remaining Influence=`{after.Economy.InfluenceStock:F1}`.");
                return (false, "Territory attachment rejected by Sandbox (check Influence cost or Outpost completion status).");
            }


            case "adjust_workplace_population":
            {
                if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid) || sGuid==0 ||
                    before.Settlements.Count(s=>s.SettlementGuid==sGuid)!=1 || after.Settlements.Count(s=>s.SettlementGuid==sGuid)!=1)
                    return (false,"The selected city cannot be confirmed.");
                var bCity=before.Settlements.Single(s=>s.SettlementGuid==sGuid);
                var aCity=after.Settlements.Single(s=>s.SettlementGuid==sGuid);
                if (aCity != null)
                {
                    string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
                    int? totalPop = CityReadings.Residents(aCity);
                    if (CityReadings.Workforce(bCity.Workplaces) is not {} beforeWorkforce ||
                        CityReadings.Workforce(aCity.Workplaces) is not {} workforce)
                        return (false,"The latest workplace counts are incomplete. Refresh the city before another change.");
                    int assignedTotal = workforce.Assigned;
                    int? idlePop = totalPop.HasValue ? Math.Max(0, totalPop.Value - assignedTotal) : null;
                    string wpSummary = string.Join(", ", aCity.Workplaces.Select(w => $"{w.WorkplaceType} `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`"));
                    // Other specialists can move under automatic assignment during the same frame.
                    // Verify exact integer headcount deltas on both requested source and destination slots,
                    // and reject impossible assigned-total drift when city population and slot capacity are unchanged.
                    string? src = p.GetValueOrDefault("workplace");
                    string? dest = p.GetValueOrDefault("toWorkplace");
                    if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dest) ||
                        string.Equals(src, dest, StringComparison.OrdinalIgnoreCase) ||
                        !int.TryParse(p.GetValueOrDefault("delta"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int requested) ||
                        requested<=0)
                        return (false, $"Requested specialist change in {cName} is unconfirmed. Observed jobs=[{wpSummary}]. Recheck the workforce panel before another adjustment.");
                    var beforeSrcSlot = bCity.Workplaces.SingleOrDefault(w => string.Equals(w.WorkplaceType, src, StringComparison.OrdinalIgnoreCase));
                    var afterSrcSlot = aCity.Workplaces.SingleOrDefault(w => string.Equals(w.WorkplaceType, src, StringComparison.OrdinalIgnoreCase));
                    var beforeDstSlot = bCity.Workplaces.SingleOrDefault(w => string.Equals(w.WorkplaceType, dest, StringComparison.OrdinalIgnoreCase));
                    var afterDstSlot = aCity.Workplaces.SingleOrDefault(w => string.Equals(w.WorkplaceType, dest, StringComparison.OrdinalIgnoreCase));
                    if (beforeSrcSlot?.AssignedPopulation is not float bSrcRaw || afterSrcSlot?.AssignedPopulation is not float aSrcRaw ||
                        beforeDstSlot?.AssignedPopulation is not float bDstRaw || afterDstSlot?.AssignedPopulation is not float aDstRaw)
                        return (false, $"Requested specialist change in {cName} is unconfirmed. Observed jobs=[{wpSummary}]. Recheck the workforce panel before another adjustment.");
                    int srcDelta = (int)aSrcRaw - (int)bSrcRaw;
                    int dstDelta = (int)aDstRaw - (int)bDstRaw;
                    int totalAssignedDelta = workforce.Assigned - beforeWorkforce.Assigned;
                    int? beforePop = CityReadings.Residents(bCity);
                    bool headcountDriftUnexplained = totalAssignedDelta != 0 &&
                        workforce.Slots == beforeWorkforce.Slots &&
                        beforePop.HasValue && totalPop.HasValue && beforePop.Value == totalPop.Value;
                    if (srcDelta != -requested || dstDelta != requested || headcountDriftUnexplained)
                        return (false, $"Requested specialist change in {cName} is unconfirmed (expected `{src}` `{-requested:+0;-0;0}` and `{dest}` `{requested:+0;-0;0}`, observed `{src}` `{srcDelta:+0;-0;0}`, `{dest}` `{dstDelta:+0;-0;0}`, TotalAssigned `{beforeWorkforce.Assigned}->{workforce.Assigned}`). Observed jobs=[{wpSummary}]. Recheck the workforce panel before another adjustment.");
                    var slotDiffs = new List<string>();
                    if (bCity != null)
                    {
                        foreach (var aw in aCity.Workplaces)
                        {
                            var bw = bCity.Workplaces.FirstOrDefault(x => x.WorkplaceType.Equals(aw.WorkplaceType, StringComparison.OrdinalIgnoreCase));
                            if (bw != null && aw.AssignedPopulation-bw.AssignedPopulation is float change && Math.Abs(change)>=0.5f)
                                slotDiffs.Add($"{aw.WorkplaceType}: `{bw.AssignedPopulation:F0}->{aw.AssignedPopulation:F0}`");
                        }
                    }
                    string changePart = slotDiffs.Count > 0 ? $" Changes=[{string.Join(", ", slotDiffs)}] |" : string.Empty;
                    if (bCity!=null)changePart=FilledJobNote(cmd,bridgeRes,before,after,bCity,aCity,src,dest,requested)+changePart;
                    string yieldDelta = bCity != null
                        ? $"EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(bCity))}->{CityReadings.Signed(CityReadings.Growth(aCity))}/t`, Industry=`{CityReadings.Text(CityReadings.Industry(bCity), "+0.0##;-0.0##;+0.0")}->{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`, Money=`{CityReadings.Signed(CityReadings.Money(bCity))}->{CityReadings.Signed(CityReadings.Money(aCity))}/t`, Science=`{CityReadings.Text(CityReadings.Science(bCity), "+0.0##;-0.0##;+0.0")}->{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`"
                        : $"EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(aCity))}/t`, Industry=`{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`, Money=`{CityReadings.Signed(CityReadings.Money(aCity))}/t`, Science=`{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`";
                    return (true,
                        $"Updated specialists in **{cName}** (`cityId={aCity.SettlementGuid}`, Assigned=`{assignedTotal}/{totalPop?.ToString() ?? "?"}`, Idle=`{idlePop?.ToString() ?? "?"}`):{changePart} Workplaces=[{wpSummary}] | City Yields: {yieldDelta} | Empire Totals: Science=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Science(after))}/t`, MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t`."+WorkforcePolicy.Receipt(aCity));
                }
                return (false,"The selected city cannot be confirmed.");
            }

            case "set_assignment_policy":
            {
                ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong sGuid);
                var bCity = sGuid > 0
                    ? before.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid)
                    : before.Settlements.FirstOrDefault(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase));
                var aCity = sGuid > 0
                    ? after.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuid)
                    : after.Settlements.FirstOrDefault(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase));
                string requestedPriority = (p.GetValueOrDefault("priorityOrder") ?? string.Empty).Trim();
                string requestedPolicy = (p.GetValueOrDefault("policyName") ?? string.Empty).Trim();
                string policyLabel = !string.IsNullOrWhiteSpace(requestedPriority)
                    ? $"Expert priority `{requestedPriority}`"
                    : (!string.IsNullOrWhiteSpace(requestedPolicy)
                        ? $"Policy `{requestedPolicy}`"
                        : "Policy `Default`");
                if (aCity == null || bCity == null)
                    return (false, $"Cannot confirm assignment policy update to {policyLabel}: City `{sGuid}` was not observed in both snapshots.");
                if (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) &&
                    (after.Meta.SandboxFrame <= before.Meta.SandboxFrame || after.UnavailableSections.Count != 0))
                    return (false, $"Fresh simulation frame not yet observed for `set_assignment_policy` on City `{aCity.SettlementGuid}`.");

                string cName = MapIdentity.Name(aCity.Name, $"City_{aCity.SettlementGuid}");
                int? totalPop = CityReadings.Residents(aCity);
                if (CityReadings.Workforce(aCity.Workplaces) is not {} workforce)
                    return (false,"The latest workplace counts are incomplete. Refresh the city before another change.");
                int assignedTotal = workforce.Assigned;
                int totalMaxSlots = workforce.Slots;
                int? idlePop = totalPop.HasValue ? Math.Max(0, totalPop.Value - assignedTotal) : null;
                int freeSlots = workforce.Vacancies;
                int? assignableIdle = idlePop.HasValue ? Math.Min(idlePop.Value, freeSlots) : null;
                int? overCap = idlePop.HasValue ? Math.Max(0, idlePop.Value - freeSlots) : null;
                string idleStr = overCap > 0 ? $"AssignableIdle=`{assignableIdle}`, OverCap=`+{overCap}`" : $"Idle=`{idlePop?.ToString() ?? "?"}`";
                string wpSummary = string.Join(", ", aCity.Workplaces.Select(w =>
                    $"{w.WorkplaceType} `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`{(w.MaxSlots > 0.5f && w.AssignedPopulation >= w.MaxSlots - 0.01f ? " [FULL]" : "")}"));
                var slotDiffs = new List<string>();
                foreach (var aw in aCity.Workplaces)
                {
                    var bw = bCity.Workplaces.FirstOrDefault(x => x.WorkplaceType.Equals(aw.WorkplaceType, StringComparison.OrdinalIgnoreCase));
                    if (bw != null && aw.AssignedPopulation-bw.AssignedPopulation is float change && Math.Abs(change)>=0.5f)
                        slotDiffs.Add($"{aw.WorkplaceType}: `{bw.AssignedPopulation:F0}->{aw.AssignedPopulation:F0}`");
                }
                static string ObservedPolicy(SettlementCompleteState city) =>
                    !string.IsNullOrWhiteSpace(city.PopulationAssignmentPolicyName)
                        ? city.PopulationAssignmentPolicyName.Trim()
                        : (city.AssignmentPolicyName ?? string.Empty).Trim();
                static List<string> ObservedPriority(SettlementCompleteState city) =>
                    (city.WorkplacePriorityOrder ?? new List<string>())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Select(x => x.Trim())
                        .ToList();
                string bPolicy = ObservedPolicy(bCity);
                string aPolicy = ObservedPolicy(aCity);
                var bOrder = ObservedPriority(bCity);
                var aOrder = ObservedPriority(aCity);
                var reqTokens = requestedPriority.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                bool policyMatchesAfter = !string.IsNullOrWhiteSpace(requestedPolicy) &&
                                          !string.IsNullOrWhiteSpace(aPolicy) &&
                                          string.Equals(aPolicy, requestedPolicy, StringComparison.OrdinalIgnoreCase);
                bool policyChanged = policyMatchesAfter &&
                                     (!string.Equals(bPolicy, aPolicy, StringComparison.OrdinalIgnoreCase) ||
                                      (bOrder.Count > 0 && aOrder.Count == 0));
                bool priorityMatchesAfter = reqTokens.Length > 0 &&
                                            aOrder.Count == reqTokens.Length &&
                                            aOrder.SequenceEqual(reqTokens, StringComparer.OrdinalIgnoreCase);
                bool priorityChanged = priorityMatchesAfter &&
                                       (!bOrder.SequenceEqual(aOrder, StringComparer.OrdinalIgnoreCase) ||
                                        (!string.IsNullOrWhiteSpace(bPolicy) && !string.Equals(bPolicy, aPolicy, StringComparison.OrdinalIgnoreCase)));
                bool rankEvidence=bCity.Workplaces.Any(x=>x.AssignmentPriority.HasValue) ||
                    aCity.Workplaces.Any(x=>x.AssignmentPriority.HasValue);
                bool contradicted = rankEvidence && (!WorkplaceRanks.Complete(aCity) ||
                    reqTokens.Length>0 && (!priorityMatchesAfter || !WorkplaceRanks.Expert(aCity)) ||
                    !string.IsNullOrWhiteSpace(requestedPolicy) && !policyMatchesAfter) ||
                    (!string.IsNullOrWhiteSpace(requestedPolicy) && !string.IsNullOrWhiteSpace(aPolicy) && !policyMatchesAfter) ||
                    (reqTokens.Length > 0 && aOrder.Count > 0 && !priorityMatchesAfter);
                if (contradicted || (!policyChanged && !priorityChanged && slotDiffs.Count == 0))
                {
                    return (false,
                        $"Assignment policy update to {policyLabel} in **{cName}** (`cityId={aCity.SettlementGuid}`) produced no observed policy, priority-order, or workplace reassignment change (ObservedPolicy=`{(string.IsNullOrWhiteSpace(aPolicy) ? "none" : aPolicy)}`, PriorityOrder=`[{(aOrder.Count > 0 ? string.Join(",", aOrder) : "empty")}]`).");
                }

                string priorWpSummary = string.Join(", ", bCity.Workplaces.Select(w =>
                    $"{w.WorkplaceType} `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`"));
                string priorPolicyLabel = string.IsNullOrWhiteSpace(bPolicy) ? "none" : bPolicy;
                string priorOrderLabel = bOrder.Count > 0 ? string.Join(",", bOrder) : "empty";
                string changePart = slotDiffs.Count > 0
                    ? $" Reassigned=[{string.Join(", ", slotDiffs)}] |"
                    : " Reassigned=[none — workers already matched policy] |";
                string yieldDelta =
                    $"EngineNetFoodGrowth=`{CityReadings.Signed(CityReadings.Growth(bCity))}->{CityReadings.Signed(CityReadings.Growth(aCity))}/t`, Industry=`{CityReadings.Text(CityReadings.Industry(bCity), "+0.0##;-0.0##;+0.0")}->{CityReadings.Text(CityReadings.Industry(aCity), "+0.0##;-0.0##;+0.0")}/t`, Money=`{CityReadings.Signed(CityReadings.Money(bCity))}->{CityReadings.Signed(CityReadings.Money(aCity))}/t`, Science=`{CityReadings.Text(CityReadings.Science(bCity), "+0.0##;-0.0##;+0.0")}->{CityReadings.Text(CityReadings.Science(aCity), "+0.0##;-0.0##;+0.0")}/t`";
                return (true,
                    $"Updated assignment policy in **{cName}** (`cityId={aCity.SettlementGuid}`) to {policyLabel} (PriorPolicy=`{priorPolicyLabel}`, PriorOrder=`[{priorOrderLabel}]`, PriorWorkplaces=[{priorWpSummary}], no engine dry-run; SlotsFilled=`{assignedTotal}/{totalMaxSlots}`, Assigned=`{assignedTotal}/{totalPop?.ToString() ?? "?"}`, {idleStr}):{changePart} Workplaces=[{wpSummary}] | City Yields: {yieldDelta} | Empire Totals: Science=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Science(after))}/t`, MoneyNet=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Money(after))}/t`."+WorkforcePolicy.Receipt(aCity));
            }


            default:
                return null;
        }
    }

    // The native validator checks active claims and construction, not a lifetime
    // turn counter. Keep the one-claim guard until this player's exact release
    // has been witnessed and a new native claim button is positively available.
    internal static bool RecheckWonderClaim(HashSet<string> consumed,int seat,GameActionCommandDto command,
        GameActionResultDto result,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (!consumed.Contains("claim_wonder") || command.ActionType!="unclaim_wonder" ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) ||
            result.OutcomeKind!=OrderOutcomeKind.Applied || !BoundNativeChange(command,result,"OrderUnclaimArtificialWonder",before,after) ||
            VerifyProjectRelease(seat,command,result,before,after).Outcome!=OrderOutcomeKind.Applied)return false;
        string name=command.Parameters["wonderName"];
        var previous=ExactWonder(before,name);
        var current=ExactWonder(after,name);
        if (previous?.UnclaimFailureFlags!="None" || previous.CurrentEmpireIndex!=seat ||
            current==null || current.CurrentEmpireIndex>=0 || after.WondersAndProjects.ClaimInfluenceExact is not >=0 ||
            after.Economy.InfluenceStockExact is not decimal balance || balance<after.WondersAndProjects.ClaimInfluenceExact ||
            !BalanceReading.Matches(after.Economy.InfluenceStock,after.Economy.InfluenceStockExact,balance) ||
            !after.WondersAndProjects.ArtificialWonders.Any(w=>w.ClaimCheckKnown==true && w.CanClaimNow &&
                w.ClaimFailureFlags=="None" && w.Status=="Unclaimed" && !w.IsClaimedByViewer &&
                w.ClaimerEmpireIndex is not >=0 && w.ClaimedByEmpireIndex is not >=0 && w.CurrentEmpireIndex is not >=0 &&
                !w.IsBuilt && !w.IsInConstruction && w.BuiltTileIndex<0 && !string.IsNullOrWhiteSpace(w.DefinitionName) &&
                ExactWonder(after,w.DefinitionName)==w))return false;
        return consumed.Remove("claim_wonder");
    }

    // A submitted release can race with placement, completion or a change of save.
    // Require a ticket for this exact tool call, then verify the named project in a newer frame.
    // Note: unclaim_wonder enforces zero Influence refund (Claimed=1 only; InConstruction=2 fails with
    // ArtificialWonderTooLateToUnclaim=1024; MissingTechnology=2048).
    private static (OrderOutcomeKind Outcome,string Feedback) VerifyProjectRelease(int seat,
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (IsTimeoutResult(ticket))return (OrderOutcomeKind.PendingOrUnverified,FormatTimeoutPending(cmd,ticket));
        if (!ticket.Succeeded)return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,ticket));
        bool release=cmd.ActionType=="unclaim_wonder";
        // Non-Wonder branch is harness-only (see comment below); LLM player matches block OrderCancelEmpireWideConstruction.
        string expected=release?"OrderUnclaimArtificialWonder":"OrderCancelEmpireWideConstruction";
        string name=cmd.Parameters.GetValueOrDefault(release?"wonderName":"constructibleName")??"";
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "The requested release is unconfirmed. Inspect the current wonders and projects before another order.");
        if (before?.Meta == null || after?.Meta == null ||
            ticket.OrderType!=expected || string.IsNullOrWhiteSpace(name) || cmd.Parameters.Count!=1 ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
            !PlayerViewBoundary.SameFrameScope(before,after) || seat!=before.Meta.EmpireIndex ||
            string.IsNullOrEmpty(before.Meta.LoadId) || string.IsNullOrEmpty(before.Meta.GameId) ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.UnavailableSections==null || after.UnavailableSections==null ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0 ||
            ValidateCityAdminOpPreflight(cmd,before,cmd.Parameters,cmd.ActionType)!=null)
            return pending;
        if (release)
        {
            var now=ExactWonder(after,name);
            if (now==null || now.Status!="Unclaimed" || now.ClaimerEmpireIndex>=0 || now.ClaimedByEmpireIndex>=0 ||
                now.IsClaimedByViewer || now.IsInConstruction || now.IsBuilt || now.BuiltTileIndex>=0 ||
                after.WondersAndProjects?.EmpireWideConstructions==null ||
                after.WondersAndProjects.EmpireWideConstructions.Any(p=>p!=null && p.EmpireIndex==seat && p.DefinitionName==name))
                return pending;
            // Zero-refund invariant: UnclaimArtificialWonder refunds 0 Influence; report observed net delta only.
            string balance=before.Economy.InfluenceStockExact is decimal prior && after.Economy.InfluenceStockExact is decimal held
                ? $" Net Influence change {held-prior:G29} ({prior:G29} to {held:G29}).":"";
            return (OrderOutcomeKind.Applied,$"Released the claim on {name}. The wonder is unclaimed.{balance}"+
                UnclaimQuote(cmd,ticket,before,after,name));
        }
        // Harness-only branch: OrderCancelEmpireWideConstruction is debug-overlay-only and blocked in LLM player
        // matches per docs/NativeOrders17.md:12 (players must use leave_shared_project / city_queue remove per city).
        var old=ExactOwnProject(before,name);
        if (old==null || old.TileIndex<0 || old.PoolAllocationIndex<0 || after.WondersAndProjects?.EmpireWideConstructions==null || after.Settlements==null) return pending;
        var current=after.WondersAndProjects.EmpireWideConstructions.Where(p=>
            p!=null && p.EmpireIndex==seat && (p.DefinitionName==name || p.PoolAllocationIndex==old.PoolAllocationIndex)).Take(2).ToArray();
        if (current.Length>1 || current.Length==1 && (current[0].Status!="Cancelled" ||
            current[0].DefinitionName!=name || current[0].TileIndex!=old.TileIndex ||
            current[0].PoolAllocationIndex!=old.PoolAllocationIndex)) return pending;
        if (!string.IsNullOrEmpty(old.ParticipationDefinitionName) &&
            after.Settlements.Any(c=>c?.ConstructionQueue!=null && c.ConstructionQueue.Any(q=>q!=null && q.DefinitionName==old.ParticipationDefinitionName)))
            return pending;
        return (OrderOutcomeKind.Applied,$"Cancelled non-Wonder shared project {name} at tile {old.TileIndex}.");
    }
}
