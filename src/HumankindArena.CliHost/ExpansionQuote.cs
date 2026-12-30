using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ExpansionQuote
{
    public static string Price(decimal? exact, float? displayed) =>
        exact is >=0 ? exact.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) :
        displayed is >=0 && float.IsFinite(displayed.Value)
            ? displayed.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "?";

    public static bool Current(EmpireCompleteHumanView v)=>ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,16);

    private static string Currency(EmpireCompleteHumanView v,AttachableTerritoryDto row)=>
        row.AttachCurrency switch
        {
            "Money"=>"Money", "Influence"=>"Inf",
            _=>Current(v)?"unknown":"Inf"
        };

    private static decimal? Balance(EmpireCompleteHumanView v,AttachableTerritoryDto row)=>
        Currency(v,row)=="Money"?BalanceReading.Money(v.Economy):BalanceReading.Influence(v.Economy);

    public static bool AttachmentUnknown(EmpireCompleteHumanView v,AttachableTerritoryDto row)=>
        row.CanAttachNow==null || row.CanAttachNow==true && (Currency(v,row)=="unknown" ||
            !ConstructionDuration.ObservedAmount(row.AttachCostExact,row.AttachCost).HasValue);

    public static bool CanAttach(EmpireCompleteHumanView v,AttachableTerritoryDto row)=>
        row.CanAttachNow==true && Currency(v,row)!="unknown" &&
        ConstructionDuration.ObservedAmount(row.AttachCostExact,row.AttachCost) is decimal price &&
        (price==0 || Balance(v,row)>=price) &&
        (!Current(v) || row.CampSettlementGuid!=0 && v.Settlements.Count(s=>s.Status=="Camp" &&
            s.SettlementGuid==row.CampSettlementGuid && s.MainTerritoryIndex==row.TerritoryIndex)==1);

    public static bool CanEvolve(EmpireCompleteHumanView v,SettlementCompleteState s)
    {
        if(s.Status!="Camp" || s.EvolveCityAction is not {IsAvailable:true} a)return false;
        // Older snapshots can have only a merged price. A current quote
        // with native channels must agree with those channels.
        if(Current(v) && (v.Economy?.FixedPointScale.HasValue==true || a.InfluenceCost.HasValue ||
            a.InfluenceCostExact.HasValue || a.MoneyCostExact.HasValue || a.PopulationCostExact.HasValue))
            return CampUpgradeQuote.Read(v,s) is {Available:true};
        if(!string.IsNullOrWhiteSpace(a.CurrencyType) && a.CurrencyType!="Influence" && a.CurrencyType!="None" ||
            !string.IsNullOrWhiteSpace(a.FailureFlags) && a.FailureFlags!="None")return false;
        return ConstructionDuration.ObservedAmount(a.CostExact,a.Cost) is decimal price &&
            (price==0 || BalanceReading.Influence(v.Economy)>=price);
    }

    public static string Format(EmpireCompleteHumanView v,AttachableTerritoryDto row)
    {
        string currency=Currency(v,row);
        var price=ConstructionDuration.ObservedAmount(row.AttachCostExact,row.AttachCost);
        var balance=Balance(v,row);
        string budget=currency=="unknown" || !price.HasValue || price>0 && !balance.HasValue ? "quote unavailable" : price>0 && price>balance
            ? $"Stock=`{balance:0.###}`, need `+{price-balance:0.###}` {currency}" : "[AffordableNow]";
        string shown=price is >=0?price.Value.ToString("0.###"):"?";
        string flags=string.IsNullOrWhiteSpace(row.FailureFlags) || row.FailureFlags=="None" ? "" : $", Flags=`{row.FailureFlags}`";
        if (row.CanAttachNow==null)
            return $"AttachCost=`{shown}` {currency} (catalog only), CanAttach=`unknown`{flags}. Refresh this option.";
        string ready=AttachmentUnknown(v,row)?"unknown":CanAttach(v,row).ToString();
        return $"AttachCost=`{shown}` {currency} ({budget}), CanAttach=`{ready}`{flags}";
    }

    public const string MergeCityB9Warning =
        "Native cost reflects GameSpeed MoneyInstantCostMultiplier (engine quirk B9) — do not estimate using InfluenceInstantCostMultiplier.";

    public const string BuyTerritoryGrievanceNotice =
        "Note: triggers BoughtMyTerritory (10) grievance with seller.";

    public static bool ShouldEmitMergeCityB9Warning(
        string? currency,
        decimal? moneyInstantCostMultiplier,
        decimal? influenceInstantCostMultiplier) =>
        string.Equals(currency?.Trim(), "Influence", StringComparison.OrdinalIgnoreCase) &&
        moneyInstantCostMultiplier.HasValue &&
        influenceInstantCostMultiplier.HasValue &&
        moneyInstantCostMultiplier.Value != influenceInstantCostMultiplier.Value;

    public static string FormatMergeCityB9Warning(
        string? currency,
        decimal? moneyInstantCostMultiplier,
        decimal? influenceInstantCostMultiplier) =>
        ShouldEmitMergeCityB9Warning(currency, moneyInstantCostMultiplier, influenceInstantCostMultiplier)
            ? MergeCityB9Warning
            : string.Empty;

    public static string FormatMergeCityB9Warning(string? currency, MatchRulesSnapshotDto? rules) =>
        FormatMergeCityB9Warning(
            currency,
            rules?.GameSpeed?.MoneyInstantCostMultiplier,
            rules?.GameSpeed?.InfluenceInstantCostMultiplier);

    public static bool ShouldEmitMergeCityB9Warning(
        SettlementCompleteState? settlement,
        string? currency,
        MatchRulesSnapshotDto? rules)
    {
        var options = settlement?.AbsorbableCities;
        if (options != null && options.Count > 0)
        {
            if (options.Any(mc => mc?.UsesMoneySpeedMultiplierOnInfluence == true))
                return true;
            if (options.All(mc => mc?.UsesMoneySpeedMultiplierOnInfluence == false))
                return false;
        }
        return ShouldEmitMergeCityB9Warning(
            currency,
            rules?.GameSpeed?.MoneyInstantCostMultiplier,
            rules?.GameSpeed?.InfluenceInstantCostMultiplier);
    }

    public static string Merge(SettlementCompleteState s) => Merge(s, null, null);

    public static string Merge(SettlementCompleteState s, string? currency, MatchRulesSnapshotDto? rules)
    {
        if (s.AbsorbableCities.Count==0) return "";
        string line = "- **Merge this city into an adjacent city (`city_admin(op='merge_city', cityId, targetCityId)`)** " +
            string.Join("; ",s.AbsorbableCities.Select(mc =>
                $"{MapIdentity.Name(mc.TargetCityName)}(targetCityId={mc.TargetCityGuid}, " +
                $"Cost={Price(mc.CostExact,mc.Cost)}, CanMerge={mc.CanMergeNow}" +
                (string.IsNullOrWhiteSpace(mc.FailureFlags) || mc.FailureFlags=="None" ? "" : ", Flags="+mc.FailureFlags)+")"));
        return ShouldEmitMergeCityB9Warning(s, currency, rules) ? $"{line} | {MergeCityB9Warning}" : line;
    }

    public static string Detach(SettlementCompleteState s)=>s.DetachOptions.Count==0 ? "" :
        "- Separate an attached territory with `detach_territory(cityId, territoryId)`. "+
        string.Join(", ",s.DetachOptions.Select(x=>$"#{x.TerritoryIndex} "+(x.CanDetachNow switch
        {
            true => "available",
            false => string.IsNullOrWhiteSpace(x.FailureFlags) ? "unavailable" : x.FailureFlags,
            null => "unknown"
        })));

    public static string Detach(SettlementCompleteState s, EmpireCompleteHumanView? view)
    {
        if (s.DetachOptions.Count == 0) return "";
        if (view == null) return Detach(s);

        var entries = s.DetachOptions.Select(x =>
        {
            string status = x.CanDetachNow switch
            {
                true => "available",
                false => string.IsNullOrWhiteSpace(x.FailureFlags) ? "unavailable" : x.FailureFlags,
                null => "unknown"
            };
            var parts = new List<string>(4);
            if (view.Map?.ExploredTerritories?
                .Where(t => t != null && t.TerritoryIndex == x.TerritoryIndex)
                .Take(2).ToArray() is [var terr])
            {
                if (!string.IsNullOrWhiteSpace(terr.Name)) parts.Add(terr.Name.Trim());
                if (terr.NumberOfDistricts is int nd && nd >= 0) parts.Add($"Districts={nd}");
                var facs = new List<string>(6);
                if (terr.HasHarbour == true) facs.Add("Harbour");
                if (terr.HasAirport == true) facs.Add("Airport");
                if (terr.HasAirField == true) facs.Add("AirField");
                if (terr.HasTrainStation == true) facs.Add("TrainStation");
                if (terr.HasMissileSilo == true) facs.Add("MissileSilo");
                if (terr.HasMilitaryDistrict == true) facs.Add("MilitaryDistrict");
                if (facs.Count > 0) parts.Add("Facilities=" + string.Join("/", facs));
                if (terr.ExploredResourceDeposits is { Count: > 0 } deps) parts.Add($"Deposits={deps.Count}");
            }
            return parts.Count > 0
                ? $"#{x.TerritoryIndex} {status} ({string.Join(", ", parts)})"
                : $"#{x.TerritoryIndex} {status}";
        });

        string stabCur = CityReadings.Stability(s) is decimal sc ? CityReadings.Text(sc, "0.#") + "%" : "unknown";
        string stabTgt = CityReadings.Target(s) is decimal st ? CityReadings.Text(st, "0.#") + "%" : "unknown";
        string attachedText = s.AttachedTerritoryIndices != null
            ? s.AttachedTerritoryIndices.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "unknown";
        return "- Separate an attached territory with `detach_territory(cityId, territoryId)`. " +
               string.Join(", ", entries) +
               $" | Pre-detach city: Stability=`{stabCur}->{stabTgt}`, AttachedCount={attachedText}. " +
               "Note: engine does not pre-simulate post-detach StabilityTarget, city yield deltas, or future attach-back Influence cost — inspect city yields/stability and re-attach quote after detaching.";
    }
}
