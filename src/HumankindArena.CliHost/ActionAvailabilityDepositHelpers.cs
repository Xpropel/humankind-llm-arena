using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    public static bool IsMerchantAffinity(EmpireCompleteHumanView? view) =>
        string.Equals(view?.EraAndCulture?.AffinityOrientation?.Trim(), "Merchant", StringComparison.OrdinalIgnoreCase);

    public static bool IsCityQueueableDepositOption(DepositDevelopmentOptionDto? row) =>
        row is { AlreadyExtracted:false, IsAvailable:true, IsPlacementValid:true, IsInSettlementCatalog:true,
            CatalogMatchCount:1, SimulationCatalogMatchCount:1 } &&
        !string.IsNullOrWhiteSpace(row.ExtractorDefinitionName);

    public static float? TryFindCityExtractorProductionCost(SettlementCompleteState? city,string? item)
    {
        if (string.IsNullOrWhiteSpace(item))return null;
        var rows=city?.AvailableConstructions?.FindAll(c=>c.DefinitionName==item);
        if (rows is not { Count:1 })return null;
        return rows[0].ProductionCost>=0?rows[0].ProductionCost:null;
    }

    public static string FormatCityQueueDepositCommand(SettlementCompleteState city,DepositDevelopmentOptionDto option,int worldWidth=0)
    {
        if (city.SettlementGuid==0 || string.IsNullOrWhiteSpace(option.ExtractorDefinitionName))return "";
        int x=option.Column, y=option.Row;
        if ((x<0 || y<0) && worldWidth>0 && option.TileIndex>=0)
        {
            x=option.TileIndex%worldWidth;
            y=option.TileIndex/worldWidth;
        }
        if (x<0 || y<0)return "";
        return $"city_queue(cityId=\"{city.SettlementGuid}\", op=\"add\", item=\"{option.ExtractorDefinitionName}\", x={x}, y={y})";
    }

    // Compatibility with recordings made before currency-specific verdicts.
    // Never combine old advice with a native permit, denial or placement check.
    public static bool IsArchivedDeposit(DepositDevelopmentOptionDto d) =>
        !d.CatalogMatchCount.HasValue && !d.SimulationCatalogMatchCount.HasValue &&
        d.CanDevelopNow.HasValue && d.CanBuyWithInfluence == null && d.CanBuyWithMoney == null &&
        d.CanBuyWithPopulation == null && d.FullFailureMask == null && d.FailureMask == null && d.PlacementMask == null;

    internal static bool PurchaseReady(DepositDevelopmentOptionDto d) =>
        PurchaseReady(d, null);

    internal static bool PurchaseReady(DepositDevelopmentOptionDto d, SettlementCompleteState? city)
    {
        return DepositPermission.Read(city,d).Any(d);
    }

    // Render explicit player choices. Do not reuse free-form commands stored in a recording.
    public static IEnumerable<string> DepositChoices(EmpireCompleteHumanView? v, SettlementCompleteState city,
        DepositDevelopmentOptionDto d)
    {
        if (v?.Meta == null || city.SettlementGuid==0 || d.AlreadyExtracted==true ||
            d.DepositIndex<0 || d.TileIndex<0 || d.Column<0 || d.Row<0 ||
            d.Column>=v.Meta.WorldWidth || d.Row>=v.Meta.WorldHeight ||
            (long)d.Row*v.Meta.WorldWidth+d.Column!=d.TileIndex || string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) ||
            city.DepositDevelopmentOptions.Count(other=>other.TileIndex==d.TileIndex)!=1 ||
            v.Settlements.Count(s=>s.SettlementGuid==city.SettlementGuid)!=1) yield break;
        if (v.Map.HexTilesIncluded)
        {
            var cells=v.Map.ExploredHexTiles.Where(x=>x.TileIndex==d.TileIndex).Take(2).ToArray();
            if (cells.Length!=1 || cells[0].VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected") ||
                cells[0].Column!=d.Column || cells[0].Row!=d.Row || cells[0].TerritoryIndex!=d.TerritoryIndex ||
                v.Map.ExploredTerritories.Where(t=>t.TerritoryIndex==d.TerritoryIndex).ToArray() is not [var owner] ||
                owner.OwnerEmpireIndex!=v.Meta.EmpireIndex || owner.SettlementGuid!=city.SettlementGuid) yield break;
        }
        bool captured = OccupationReading.Captured(city);
        if (city.Status=="City" && (!captured || city.IsAbleToProduce) && IsCityQueueableDepositOption(d) &&
            city.AvailableConstructions.FindAll(c=>c.DefinitionName==d.ExtractorDefinitionName) is
                [{ IsAvailable:true, IsPositionable:true, IsEmpireWideConstruction:not true, IsSharedParticipation:not true }] &&
            !city.ConstructionQueue.Any(c=>c.TargetTileIndex==d.TileIndex))
            yield return FormatCityQueueDepositCommand(city,d);

        string Choice(string currency) => FormattableString.Invariant(
            $"develop_deposit(op=\"buyout\", cityId=\"{city.SettlementGuid}\", item=\"{d.ExtractorDefinitionName}\", currency=\"{currency}\", x={d.Column}, y={d.Row})");
        var payment=DepositPermission.Read(city,d);
        if (payment.Usable(d,"Money")) yield return Choice("Money");
        if (payment.Usable(d,"Influence")) yield return Choice("Influence");
        if (payment.Usable(d,"Population")) yield return Choice("Population");
    }

    // The native ResourceDeposits slot is a world-wide identity. It remains available
    // to the local order binder. Only old recordings used that number as a display key.
    internal static bool LegacyDepositLabels(EmpireCompleteHumanView? v) =>
        v?.Meta is {} m && (Version.TryParse(m.BridgeVersion,out var version)
            ? version is { Major:0, Minor:6, Build:>=0 and <19 }
            : string.IsNullOrEmpty(m.BridgeVersion) && string.IsNullOrEmpty(m.GameId) && string.IsNullOrEmpty(m.LoadId));

    internal static string DepositLine(SettlementCompleteState city,DepositDevelopmentOptionDto d,bool shortForm,
        EmpireCompleteHumanView? view=null)
    {
        string Mark(bool? x)=>x.HasValue?(x.Value?"yes":"no"):"?";
        string Cost(decimal? exact,float? value,bool? allowed=null)=>exact?.ToString("G29",CultureInfo.InvariantCulture) ??
            (value>=0?value.Value.ToString("R",CultureInfo.InvariantCulture):(allowed==false?"n/a":"unknown"));
        string xy=d.Row>=0 && d.Column>=0?$"({d.Column},{d.Row})":$"tile#{d.TileIndex}";
        if(InactiveExtraction.Label(view,city,d) is {} status)
            return FormattableString.Invariant($"{xy} {d.ResourceName} cityId={city.SettlementGuid} | {status}");
        var text=new StringBuilder($"{xy} {d.ResourceName} {BuiltDeposit.Label(view,city,d,d.ExtractorDefinitionName)} ");
        text.Append(FormatDepositDevelopmentStatus(d, city));
        if (d.CatalogMatchCount > 1 || d.SimulationCatalogMatchCount > 1)
            text.Append($" | multiple catalog entries (snapshot={d.CatalogMatchCount?.ToString() ?? "?"}, simulation={d.SimulationCatalogMatchCount?.ToString() ?? "?"}), no unique row quote");
        if (d.AlreadyExtracted == true)
        {
            if (!shortForm)
            {
                string legacy=LegacyDepositLabels(view) && d.DepositIndex>=0 ? $"depositId={d.DepositIndex} " : "";
                text.Append($" | {legacy}cityId={city.SettlementGuid} extracted=yes");
            }
            return text.ToString();
        }
        bool capturedLine = OccupationReading.Captured(city);
        if (!IsArchivedDeposit(d))
        {
            var payment=DepositPermission.Read(city,d);
            // Older snapshots have only the site validator. On a partial or ambiguous
            // join preserve the original readings explicitly, separate from permission.
            if (d.PurchaseChecks==null && (d.CatalogMatchCount!=1 || d.SimulationCatalogMatchCount!=1) &&
                (d.CanBuyWithMoney!=payment.Money || d.CanBuyWithInfluence!=payment.Influence ||
                 d.CanBuyWithPopulation!=payment.Population))
            {
                text.Append($" | Site validator only (no purchase permission) Money={Mark(d.CanBuyWithMoney)} total={Cost(d.MoneyTotalExact,d.MoneyTotalCost)}");
                text.Append($" Influence={Mark(d.CanBuyWithInfluence)} total={Cost(d.InfluenceTotalExact,d.InfluenceTotalCost)} Population={Mark(d.CanBuyWithPopulation)}");
                text.Append(" | Effective permissions follow");
            }
            string moneyFlag = capturedLine ? $"no(blocked[CapturedCity]; native={Mark(d.PurchaseChecks?.MoneyOrder??d.CanBuyWithMoney)})" : Mark(payment.Money);
            string popFlag = capturedLine ? $"no(blocked[CapturedCity]; native={Mark(d.PurchaseChecks?.PopulationOrder??d.CanBuyWithPopulation)})" : Mark(payment.Population);
            text.Append($" | buyout Money={moneyFlag} total={Cost(d.MoneyTotalExact,d.MoneyTotalCost,payment.Money)}");
            text.Append($" Influence={Mark(payment.Influence)} total={Cost(d.InfluenceTotalExact,d.InfluenceTotalCost,payment.Influence)}");
            text.Append($" Population={popFlag} buyout={Cost(null,d.PopulationCost,payment.Population)}");
            if (city.Status is "Camp" or "BeingSettled" or "Evolving")
                text.Append($" | {city.Status} has no city production queue. Money and Population buyouts are unavailable.");
        }
        else text.Append($" | recorded InfluenceTotal={Cost(d.InfluenceTotalExact,d.InfluenceTotalCost)}");
        if (capturedLine && d.AlreadyExtracted != true)
            text.Append($" | captured=yes (direct Money/Population buyout blocked by native UI rules; IsAbleToProduce={(city.IsAbleToProduce ? "yes" : "no")})");
        if (!shortForm)
        {
            string legacy=LegacyDepositLabels(view) && d.DepositIndex>=0 ? $"depositId={d.DepositIndex} " : "";
            text.Append($" | {legacy}cityId={city.SettlementGuid} placement={Mark(d.IsPlacementValid)}");
            text.Append($" unlocked={Mark(d.ExtractionUnlocked)} catalog={Mark(d.IsInSettlementCatalog)} available={Mark(d.IsAvailable)}");
            text.Append($" extracted={Mark(d.AlreadyExtracted)} instant Money={Cost(null,d.MoneyInstantCost,d.CanBuyWithMoney)}");
            text.Append($" Influence={Cost(null,d.InfluenceInstantCost,d.CanBuyWithInfluence)} Population={Cost(null,d.PopulationInstantCost,d.CanBuyWithPopulation)}");
            if (city.Status=="City" && d.IsInSettlementCatalog==true)
            {
                var prod=TryFindCityExtractorProductionCost(city,d.ExtractorDefinitionName);
                if (prod.HasValue)text.Append($" | city_queue production={Cost(null,prod)}");
            }
            if (!string.IsNullOrWhiteSpace(d.FullFailureFlags))text.Append($" | catalog flags={d.FullFailureFlags}");
            if (!string.IsNullOrWhiteSpace(d.PlacementFailureFlags))text.Append($" | placement flags={d.PlacementFailureFlags}");
        }
        return text.ToString();
    }

    internal static void AppendMapCityDepositDevelopmentSection(StringBuilder sb,SettlementCompleteState ownSettlement,
        EmpireCompleteHumanView view,int worldWidth)
    {
        if (ownSettlement.DepositDevelopmentOptions is not { Count:>0 } rows)return;
        sb.AppendLine("### Deposit Development");
        sb.AppendLine("Use develop_deposit(op=\"buyout\", cityId, item, x, y, currency) for direct purchases. Power Investor uses op=\"invest\" and x,y.");
        foreach (var d in rows)sb.AppendLine("- "+DepositLine(ownSettlement,d,false,view));
    }
}
