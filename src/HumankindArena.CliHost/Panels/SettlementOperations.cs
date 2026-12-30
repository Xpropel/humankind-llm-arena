using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class SettlementOperations
{
    private static string N(float? x)=>x is float f && float.IsFinite(f)
        ? f.ToString("0.###",CultureInfo.InvariantCulture) : "?";
    private static string Ratio(float? x)=>x is >=0 and <=1?N(100*x)+"%":"?";
    private static string Flag(string? flag)=>string.IsNullOrWhiteSpace(flag)||flag=="None"?"":flag.Trim();

    public static string Read(EmpireCompleteHumanView view,IReadOnlyList<SettlementCompleteState> list,string tab) =>
        Read(view, list, tab, null);

    public static string Read(EmpireCompleteHumanView view,IReadOnlyList<SettlementCompleteState> list,string tab,MatchRulesSnapshotDto? rules)
    {
        if(list.Count!=1 || list[0].SettlementGuid==0)return
            "Choose one current settlement from view_panel(tab=\"cities\") and use <cityId>:"+tab+".";
        var s=list[0];
        string name=MapIdentity.Name(s.Name,"Settlement");
        var text=new StringBuilder($"## {name} | {s.Status} cityId={s.SettlementGuid} | T{view.Meta.Turn}\n");
        if(OccupationReading.Captured(s))
            return text.Append(OccupationReading.City(view,s)).ToString();
        if(s.FoundationTurn>=0 && s.FoundationTurn<=view.Meta.Turn)text.Append($"Founded T{s.FoundationTurn} | ");
        text.AppendLine($"Port={s.HasHarbour} | Airport={s.HasAirport} | Fortification={CityReadings.Text(CityReadings.Fortification(s))} | Militia={s.MilitiaCount}");
        if(tab=="actions")AppendActions(text,view,s,rules);
        else AppendSites(text,view,s,tab=="damage");
        return V065RenderFacts.SanitizeWithWarning(text.ToString().TrimEnd());
    }

    // IL-verified zero-currency engine orders:
    // - liberate: DepartmentOfTheInterior.ProcessOrderLiberateSettlement
    // - change_capital: DepartmentOfTheInterior.ProcessOrderChangeCapital (cooldown-gated, 0 currency)
    // - policy: DepartmentOfTheInterior.ProcessOrderSetAssignmentPolicyDefinition / Expert
    // - revolution: read-only RevolutionState row (StartRevolution / StopRevolution spend 0 currency)
    // - unclaim_wonder: ArtificialWonderManager.UnclaimArtificialWonder (0 cost, 0 refund)
    private static bool IsNoResourceCostOperation(string? op) =>
        op is "liberate" or "change_capital" or "policy" or "revolution" or "unclaim_wonder";

    private static string FormatRevolutionActionStatus(
        EmpireCompleteHumanView v, SettlementCompleteState s, SettlementActionSummaryDto a, out bool suppressItemName)
    {
        suppressItemName = false;
        string revState = !string.IsNullOrWhiteSpace(v.Meta?.RevolutionState)
            ? v.Meta.RevolutionState.Trim()
            : (a.ItemName ?? string.Empty).Trim();
        var revDetails = v.LateSocietyEconomy != null &&
                         (!v.LateSocietyEconomy.ViewerEmpireIndex.HasValue ||
                          (v.Meta != null && v.LateSocietyEconomy.ViewerEmpireIndex.Value == v.Meta.EmpireIndex))
            ? v.LateSocietyEconomy.RevolutionDetails
            : null;
        decimal? revStock = revDetails?.RevolutionPointStockExact ?? CityReadings.Value(null, v.Economy?.RevolutionPointStock);
        decimal? revNet = revDetails?.RevolutionPointNetExact ?? CityReadings.Value(null, v.Economy?.RevolutionPointNet);
        bool? isInRev = revDetails?.IsInRevolution ??
            (revState.Length > 0 ? (bool?)string.Equals(revState, "InRevolution", StringComparison.OrdinalIgnoreCase) : null);
        decimal? stab = CityReadings.Stability(s);
        string orderState = !string.IsNullOrWhiteSpace(s.CurrentPublicOrderState) ? s.CurrentPublicOrderState.Trim() : string.Empty;

        if (revState.Length == 0 && !isInRev.HasValue && !revStock.HasValue && !revNet.HasValue && !stab.HasValue && orderState.Length == 0)
            return "unknown";

        suppressItemName = true;
        string stateLabel = isInRev == true || string.Equals(revState, "InRevolution", StringComparison.OrdinalIgnoreCase)
            ? "ACTIVE (InRevolution)"
            : string.Equals(revState, "PostRevolution", StringComparison.OrdinalIgnoreCase)
                ? "PostRevolution"
                : ((revStock.HasValue && revStock.Value > 0m) ||
                   (revNet.HasValue && revNet.Value > 0m) ||
                   string.Equals(revState, "WarningRevolution", StringComparison.OrdinalIgnoreCase))
                    ? "ACTIVE / escalating"
                    : "inactive";

        var metrics = new List<string>(5);
        if (revStock.HasValue) metrics.Add($"RevolutionStock={CityReadings.Text(revStock)}");
        if (revNet.HasValue) metrics.Add($"RevolutionNet={CityReadings.Text(revNet, "+0.###;-0.###;0")}/t");
        if (stab.HasValue) metrics.Add($"Stability={CityReadings.Text(stab)}%");
        if (orderState.Length > 0) metrics.Add($"Order={orderState}");
        if (revState.Length > 0 && !string.Equals(revState, "None", StringComparison.OrdinalIgnoreCase) &&
            !stateLabel.Contains(revState, StringComparison.OrdinalIgnoreCase))
            metrics.Add($"State={revState}");
        return metrics.Count > 0 ? $"{stateLabel} ({string.Join(", ", metrics)})" : stateLabel;
    }

    private static string FormatUnclaimWonderActionStatus(
        EmpireCompleteHumanView v, SettlementActionSummaryDto a, out bool suppressItemName)
    {
        suppressItemName = false;
        int? seat = v.Meta?.EmpireIndex;
        var wp = v.WondersAndProjects;
        var allWonders = wp?.ArtificialWonders;
        bool wondersObserved = (allWonders != null && allWonders.Count > 0) || (wp?.ClaimableWondersTotalCount >= 0);

        if (!wondersObserved && a.AvailabilityKnown != true)
            return "unknown";

        if (wondersObserved && seat is int seatIdx && seatIdx >= 0 && allWonders != null)
        {
            static bool IsOwnedByViewer(ArtificialWonderDto w, int viewerSeat) =>
                w.ClaimerEmpireIndex >= 0 ? w.ClaimerEmpireIndex == viewerSeat
                : w.ClaimedByEmpireIndex >= 0 ? w.ClaimedByEmpireIndex == viewerSeat
                : w.IsClaimedByViewer;

            var claimedUnbuilt = allWonders.Where(w =>
                w != null && !w.IsBuilt &&
                !string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(w.Status, "Unclaimed", StringComparison.OrdinalIgnoreCase) &&
                IsOwnedByViewer(w, seatIdx)).ToList();

            suppressItemName = true;
            if (claimedUnbuilt.Count == 0)
                return "unavailable (0 claimed unbuilt wonders)";

            var unclaimable = claimedUnbuilt.Where(w => w.UnclaimAvailabilityKnown && w.CanUnclaimNow).ToList();
            if (unclaimable.Count > 0)
            {
                string names = string.Join(", ", unclaimable.Select(w => string.IsNullOrWhiteSpace(w.DefinitionName) ? "unknown" : w.DefinitionName));
                return $"available ({unclaimable.Count} claimed unbuilt wonder(s): {names})";
            }

            var blocked = claimedUnbuilt.Where(w => w.UnclaimAvailabilityKnown && !w.CanUnclaimNow).ToList();
            if (blocked.Count == claimedUnbuilt.Count)
            {
                string desc = string.Join(", ", blocked.Select(w =>
                {
                    string name = string.IsNullOrWhiteSpace(w.DefinitionName) ? "unknown" : w.DefinitionName;
                    string fl = Flag(w.UnclaimFailureFlags);
                    string st = !string.IsNullOrWhiteSpace(w.Status) ? w.Status : string.Empty;
                    string reason = fl.Length > 0 && st.Length > 0 ? $"{st}, {fl}" : (fl.Length > 0 ? fl : st);
                    return reason.Length > 0 ? $"{name} [{reason}]" : name;
                }));
                return $"unavailable ({blocked.Count} claimed unbuilt wonder(s), none unclaimable: {desc})";
            }

            string pendingNames = string.Join(", ", claimedUnbuilt.Select(w => string.IsNullOrWhiteSpace(w.DefinitionName) ? "unknown" : w.DefinitionName));
            return $"unknown ({claimedUnbuilt.Count} claimed unbuilt wonder(s), unclaim check unobserved: {pendingNames})";
        }

        return a.AvailabilityKnown == true ? (a.CanDoNow ? "available" : "unavailable") : "unknown";
    }

    private static void AppendActions(StringBuilder text,EmpireCompleteHumanView v,SettlementCompleteState s,MatchRulesSnapshotDto? rules)
    {
        string Cost(string? op, decimal? money,decimal? influence,decimal? people)
        {
            var parts=new List<string>();
            if(money>0)parts.Add(CityReadings.Text(money)+" Money");
            if(influence>0)parts.Add(CityReadings.Text(influence)+" Influence");
            if(people>0)parts.Add(CityReadings.Text(people)+" Population");
            if(parts.Count>0)return " | "+string.Join(" + ",parts);
            if(money==0 && influence==0 && people==0)return " | cost 0";
            if(!money.HasValue && !influence.HasValue && !people.HasValue && IsNoResourceCostOperation(op))
                return op == "revolution" ? " | read-only status (no resource cost)" : " | no resource cost";
            return " | cost unknown";
        }
        string Duration(int? left,int? duration) => left is >= 0 and < int.MaxValue || duration is >= 0 and < int.MaxValue
            ? $" | cooldown {(left is >= 0 and < int.MaxValue ? left.ToString() : "?")} left"+
              (duration is >= 0 and < int.MaxValue ? $" / {duration}" : "") : "";
        string Detail(string? op, string? fail,string? warning,string? unlock)
        {
            string f=Flag(fail),w=Flag(warning),u=Flag(unlock);
            if (string.Equals(op, "sacrifice", StringComparison.OrdinalIgnoreCase) && f.Length > 0)
            {
                // IL-verified (DepartmentOfTheInterior.CanSettlementSacrificePopulation):
                // checks DoesSettlementHaveSacrificialDistrict / CanSettlementBuildSacrificialDistrict
                // against SacrificialDistrictDefinition — generic Holy Sites do NOT satisfy this prerequisite.
                if (f.Contains("CannotBuildRequiredDistrict", StringComparison.OrdinalIgnoreCase))
                    f += " (requires a Sacrificial district — SacrificialDistrictDefinition, not a generic Holy Site; none built or buildable here)";
                else if (f.Contains("MissingRequiredDistrict", StringComparison.OrdinalIgnoreCase))
                    f += " (requires a built Sacrificial district — SacrificialDistrictDefinition, not a generic Holy Site; buildable in catalog)";
            }
            return (f==""?"":" | "+f)+(w==""?"":" | warning "+w)+(u==""?"":" | needs "+u);
        }
        string mode=s.ScienceModeActive?"Science":s.IndustryModeActive?"Industry":s.MoneyModeActive?"Money":"none active";
        string active=mode!="none active" && s.UiInputs?.AffinityModeRemainingActiveDuration is int turns && turns is >= 0 and < int.MaxValue ?$" | active duration left {turns}":"";
        text.AppendLine($"Mode={mode}{active} | Culture affinity={v.EraAndCulture.AffinityOrientation}");
        var quoteSet=v.EraAndCulture.AffinityTargets;
        if (quoteSet!=null && AffinityChoices.Field(quoteSet.Ability)=="settlementGuid" && AffinityChoices.Scoped(v))
        {
            var action=quoteSet.Targets.Find(x=>x.TargetId==s.SettlementGuid);
            if(action!=null)text.AppendLine("use_affinity "+quoteSet.Ability+" | "+AffinityChoicePanel.Describe(v,action));
        }
        else if (s.Status=="City" && s.RaiseReservistAction is {} levy &&
            v.EraAndCulture.AffinityOrientation?.ToLowerInvariant() is "militarist" or "warmonger")
        {
            var population = CityReadings.Population(s);
            var popCost = ConstructionDuration.ObservedAmount(levy.PopulationCostExact, levy.PopulationCost);
            string state = !levy.IsAvailable || levy.RemainingCooldown > 0 || Flag(levy.FailureFlags) != "" ? "unavailable"
                : !popCost.HasValue ? "cost unknown"
                : !population.HasValue && popCost > 0 ? "population unknown"
                : popCost > population ? "insufficient population"
                : "available per city";
            string popAfter = popCost.HasValue && population.HasValue
                ? (population.Value < popCost.Value
                    ? $" (short by {CityReadings.Text(popCost.Value - population.Value)})"
                    : $" -> {CityReadings.Text(population.Value - popCost.Value)} remaining after levy")
                : (!popCost.HasValue ? " (Population levy cost unknown)" : string.Empty);
            text.AppendLine($"use_affinity militarist_raise_militia | {state} | one-shot levy | population now {CityReadings.Text(population)}{popAfter}"+
                Cost("militarist_raise_militia", ConstructionDuration.ObservedAmount(levy.MoneyCostExact, levy.MoneyCost),
                    ConstructionDuration.ObservedAmount(levy.InfluenceCostExact, levy.InfluenceCost),
                    popCost)+Duration(levy.RemainingCooldown,levy.CooldownDuration)+
                Detail("militarist_raise_militia", levy.FailureFlags,levy.WarningFlags,levy.UnlockRequirement));
        }
        if(s.Status=="Camp" && s.EvolveCityAction is {} evolve)
            text.AppendLine($"upgrade_outpost | city action valid={evolve.IsAvailable}"+
                Cost("upgrade_outpost", ConstructionDuration.ObservedAmount(evolve.MoneyCostExact, evolve.MoneyCost),
                    ConstructionDuration.ObservedAmount(evolve.InfluenceCostExact, evolve.InfluenceCost),
                    ConstructionDuration.ObservedAmount(evolve.PopulationCostExact, evolve.PopulationCost))+
                Detail("upgrade_outpost", evolve.FailureFlags,evolve.WarningFlags,evolve.UnlockRequirement)+CampUpgradeQuote.Advice(v,s));
        text.AppendLine("City actions. A target marked available may still require your selection. Check the overview for names and prerequisites.");
        var adminRows = SettlementAdminProjection.Read(v, s);
        string? mergeCurrency = adminRows
            .FirstOrDefault(x => string.Equals(x?.OperationName, "merge_city", StringComparison.OrdinalIgnoreCase))
            ?.CurrencyType;
        if(s.AbsorbableCities.Count>0)
        {
            text.AppendLine(ExpansionQuote.Merge(s, mergeCurrency, rules));
            var dirs = s.AbsorbableCities
                .Where(mc => mc != null && mc.TargetCityGuid != 0)
                .Select(mc => $"merge src={s.SettlementGuid} INTO target={mc.TargetCityGuid}")
                .ToList();
            if (dirs.Count > 0)
                text.AppendLine("  Direction (cityId absorbed -> targetCityId survives): " + string.Join("; ", dirs));
        }
        if(s.DetachOptions.Count>0)text.AppendLine(ExpansionQuote.Detach(s, v));
        foreach(var a in adminRows)
        {
            string op=a.OperationName;
            if(string.IsNullOrWhiteSpace(op) || op=="merge_city" && s.AbsorbableCities.Count>0)continue;
            var quote=CityActionQuote.Read(v,s,op);
            var direct=CityActionQuote.For(s,op);
            bool suppressItemName = false;
            var valid = op == "revolution"
                ? FormatRevolutionActionStatus(v, s, a, out suppressItemName)
                : op == "unclaim_wonder"
                    ? FormatUnclaimWonderActionStatus(v, a, out suppressItemName)
                    : (a.AvailabilityKnown == true ? (a.CanDoNow ? "available" : "unavailable") : "unknown");
            if(quote is {Failure.Length:>0})valid="blocked";
            var costs=quote==null ? Cost(op, ConstructionDuration.ObservedAmount(a.MoneyCostExact, a.MoneyCost),
                    ConstructionDuration.ObservedAmount(a.InfluenceCostExact, a.InfluenceCost),
                    ConstructionDuration.ObservedAmount(a.PopulationCostExact, a.PopulationCost)) : " | "+quote.Costs;
            string item=suppressItemName || string.IsNullOrWhiteSpace(a.ItemName)?"":" | "+a.ItemName;
            text.Append($"- {op} | {valid}{item}{costs}");
            text.Append(Duration(direct?.RemainingCooldown??a.RemainingCooldown,direct?.CooldownDuration??a.CooldownDuration));
            if(direct?.IsToggledOn==true || a.IsToggledOn)text.Append(" | active");
            text.Append(Detail(op, a.FailureFlags,a.WarningFlags,a.UnlockRequirement));
            if(quote is {Failure.Length:>0})text.Append(" | "+quote.Failure+" "+quote.Detail);
            if(quote is {TimedEffect.Length:>0})text.Append(" | "+quote.TimedEffect);
            if(op=="merge_city" && ExpansionQuote.FormatMergeCityB9Warning(a.CurrencyType, rules) is { Length: > 0 } b9Warn)
                text.Append(" | " + b9Warn);
            if(op=="buy_territory" && !(a.FailureFlags?.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase) ?? false))
                text.Append(" | " + ExpansionQuote.BuyTerritoryGrievanceNotice);
            if(op=="unclaim_wonder" && LiveSocietyReadout.Current(v))text.Append(" | Empire action. Use item only and omit cityId.");
            text.AppendLine();
        }
    }

    private static void AppendSites(StringBuilder text,EmpireCompleteHumanView v,SettlementCompleteState s,bool damage)
    {
        if (!v.Map.HexTilesIncluded || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0)
        {
            text.AppendLine("Full current map unavailable. No site details.");return;
        }
        var owned=v.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==v.Meta.EmpireIndex &&
            t.SettlementGuid==s.SettlementGuid).Select(t=>t.TerritoryIndex).ToHashSet();
        var cells=v.Map.ExploredHexTiles.Where(h=>owned.Contains(h.TerritoryIndex) &&
                h.VisibilityState is "LiveVisible" or "Detected" or "ExploredFogged")
            .Select(h=>h.TileIndex).ToHashSet();
        bool Damaged(DistrictCompleteState d)=>d.HealthRatio is >=0 and <1 ||
            d.RansackHealthRatio is >=0 and <1 || Flag(d.InactiveFlags)!="";
        var visible=s.Districts.Where(d=>d.TileIndex>=0 && cells.Contains(d.TileIndex) &&
            d.TileIndex<(long)v.Meta.WorldWidth*v.Meta.WorldHeight && d.Column==d.TileIndex%v.Meta.WorldWidth &&
            d.Row==d.TileIndex/v.Meta.WorldWidth).ToList();
        var rows=visible.Where(d=>!damage||Damaged(d)).OrderByDescending(Damaged)
            .ThenByDescending(d=>d.IsAdministrative).ThenByDescending(d=>d.DistrictType=="Extension").ThenBy(d=>d.TileIndex).ToList();
        int visibleExtensions = visible.Count(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase));
        int visibleExploitations = visible.Count - visibleExtensions;
        text.AppendLine(
            $"Non-admin built quarters={(s.OwnDistrictsTotalCount is int built && built>=0 ? built.ToString(CultureInfo.InvariantCulture) : "?")} | " +
            $"all Extension districts (incl. plazas)={s.ExtensionDistrictsCount.ToString(CultureInfo.InvariantCulture)} | " +
            $"explored settlement district tiles={visible.Count.ToString(CultureInfo.InvariantCulture)} ({visibleExtensions.ToString(CultureInfo.InvariantCulture)} Extension + {visibleExploitations.ToString(CultureInfo.InvariantCulture)} Exploitation) | " +
            $"damaged or inactive={visible.Count(Damaged).ToString(CultureInfo.InvariantCulture)}");
        if(rows.Count==0){text.AppendLine("No matching current sites to show.");return;}
        bool pollutionDisabled = EnginePanelInspector.IsPollutionDisabledInMatch(v);
        text.AppendLine(pollutionDisabled
            ? "F/I/M/S, influence and faith are per-site yields. Public order is a separate reading. ? means unavailable."
            : "F/I/M/S, influence and faith are per-site yields. Public order and pollution are separate readings. ? means unavailable.");
        foreach(var d in rows)
        {
            string key=string.IsNullOrWhiteSpace(d.DefinitionName)?d.DistrictType:
                OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName,d.DefinitionName);
            text.Append($"- ({d.Column},{d.Row}) {key}");
            if(d.IsAdministrative)text.Append(" | administrative");
            if(d.IsMainBorough)text.Append(" | main borough");
            if(d.AllowsBoroughExtension.HasValue)text.Append(" | extends borough="+d.AllowsBoroughExtension.Value);
            if(!string.IsNullOrEmpty(d.Unicity) && d.Unicity!="Any")text.Append(" | "+d.Unicity);
            if(Flag(d.Status)!="")text.Append(" | "+d.Status);
            if(Flag(d.InactiveFlags)!="")text.Append(" | inactive "+d.InactiveFlags);
            if(d.IsFortified)text.Append(" | fortified "+(d.FortificationLevel>=0?N(d.FortificationLevel):"?"));
            if(d.StealthDetection>0)text.Append(" | detection "+N(d.StealthDetection));
            if(d.DistrictType=="Extension" || Damaged(d))
                text.Append($" | HP={Ratio(d.HealthRatio)} | ransack resistance={Ratio(d.RansackHealthRatio)}");
            var y=d.Yields;
            text.Append($" | F/I/M/S={N(y?.Food)}/{N(y?.Industry)}/{N(y?.Money)}/{N(y?.Science)} | influence={N(y?.Influence)}"+
                $" | faith={N(y?.Faith)} | order={N(d.PublicOrderNet)}");
            if(!pollutionDisabled && (v.Economy.PollutionEnabled == true || d.PollutionNet!=null || d.PollutionHealingNet!=null))
                text.Append($" | pollution={N(d.PollutionNet)} | healing={N(d.PollutionHealingNet)}");
            text.AppendLine();
        }
    }
}
