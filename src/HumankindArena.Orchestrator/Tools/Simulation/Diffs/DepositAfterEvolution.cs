using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

// A camp quotation stays in earlier messages after it becomes a city. Rebind
// the selected resource from the player's own menu. Explored fog does not
// establish anything about live buildings or other players on that tile.
internal static class DepositAfterEvolution
{
    private static bool Offers(EmpireCompleteHumanView v,SettlementCompleteState town)
    {
        return BuyoutAsOf.Current(v) && town.SettlementGuid!=0 && town.TileIndex>=0 &&
            v.Settlements?.Where(c=>c?.SettlementGuid==town.SettlementGuid).Take(2).ToArray() is [var own] &&
            ReferenceEquals(own,town) && !v.Settlements.Any(c=>c==null) &&
            town.DepositDevelopmentOptions is {} deposits && !deposits.Any(d=>d==null) &&
            town.AvailableConstructions is {} catalog && !catalog.Any(c=>c==null) &&
            town.ConstructionQueue is {} queue && queue.Count==town.ObservedConstructionQueueLength &&
            !queue.Any(q=>q==null) && v.Map is {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} land} &&
            !cells.Any(c=>c==null) && !land.Any(t=>t==null) && !OccupationReading.Captured(town);
    }

    private static string? Visibility(EmpireCompleteHumanView v,SettlementCompleteState town,DepositDevelopmentOptionDto d)
    {
        if(d is not {AlreadyExtracted:false,ExtractionUnlocked:true,IsAvailable:true,IsInSettlementCatalog:true,
            IsPlacementValid:true,CatalogMatchCount:1,SimulationCatalogMatchCount:1,DepositIndex:>=0,TerritoryIndex:>=0,
            FailureFlags:"None",FullFailureFlags:"None",PlacementFailureFlags:"None",PurchaseChecks:{Captured:false} flags} ||
            flags.SettlementStatus!=town.Status ||
            d.ExtractorDefinitionName is not {Length:>0 and <=120} key || key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            d.NormalizedResourceId is not {Length:>0 and <=64} name || !name.All(char.IsAsciiLetterOrDigit) ||
            d.IsStrategic is not bool strategic || !name.StartsWith(strategic?"Strategic":"Luxury",StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(d.ResourceName) || d.Column<0 || d.Row<0 ||
            d.Column>=v.Meta.WorldWidth || d.Row>=v.Meta.WorldHeight || d.TileIndex!=d.Column+(long)v.Meta.WorldWidth*d.Row ||
            town.DepositDevelopmentOptions.Count(x=>x.TileIndex==d.TileIndex || x.DepositIndex==d.DepositIndex)!=1 ||
            town.ConstructionQueue.Any(q=>q.TargetTileIndex==d.TileIndex) ||
            v.Map.ExploredTerritories.Where(t=>t.TerritoryIndex==d.TerritoryIndex).Take(2).ToArray() is not [var t] ||
            t.SettlementGuid!=town.SettlementGuid || t.SettlementCenterTileIndex!=town.TileIndex ||
            t.OwnerEmpireIndex!=v.Meta.EmpireIndex || t.SettlementStatus!=town.Status ||
            v.Map.ExploredHexTiles.Where(h=>h.TileIndex==d.TileIndex).Take(2).ToArray() is not [var h] ||
            h.VisibilityState is not ("LiveVisible" or "ExploredFogged") || h.Column!=d.Column || h.Row!=d.Row ||
            h.TerritoryIndex!=d.TerritoryIndex || h.ResourceDepositIndex!=d.DepositIndex ||
            h.ResourceDepositName!=d.ResourceName)return null;
        return h.VisibilityState;
    }

    private static string? At(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState camp,SettlementCompleteState city,DepositDevelopmentOptionDto d)
    {
        if(Visibility(after,city,d) is not {} seen ||
            camp.DepositDevelopmentOptions.Where(x=>x.TileIndex==d.TileIndex).Take(2).ToArray() is not [var prior] ||
            Visibility(before,camp,prior)==null || prior.DepositIndex!=d.DepositIndex || prior.TerritoryIndex!=d.TerritoryIndex ||
            prior.ResourceName!=d.ResourceName || prior.NormalizedResourceId!=d.NormalizedResourceId ||
            prior.ExtractorDefinitionName!=d.ExtractorDefinitionName || prior.IsStrategic!=d.IsStrategic ||
            !DepositPermission.Read(camp,prior).Usable(prior,"Influence",true) ||
            !ActionAvailabilityEvaluator.DepositChoices(before,camp,prior).Any(s=>s.Contains("currency=\"Influence\"")) ||
            city.AvailableConstructions.Where(x=>x.DefinitionName==d.ExtractorDefinitionName).Take(2).ToArray()
                is not [{IsPositionable:true,IsAvailable:true,FailureFlags:"None",FullFailureFlags:"None"} item])return null;
        var routes=ActionAvailabilityEvaluator.DepositChoices(after,city,d).ToArray();
        var permit=DepositPermission.Read(city,d);
        static string N(decimal x)=>x.ToString("G29",CultureInfo.InvariantCulture);
        var choices=new List<string>();
        if(city.IsAbleToProduce==true && item.ProductionCostExact is decimal price && price>=0 &&
            item.ProductionCost==(float)price && routes.Any(s=>s.StartsWith("city_queue(",StringComparison.Ordinal)))
            choices.Add("city_queue "+N(price)+" Industry");
        bool Valid(string name)=>permit.Usable(d,name,true) &&
            routes.Any(s=>s.StartsWith("develop_deposit(",StringComparison.Ordinal) && s.Contains("currency=\""+name+"\""));
        if(Valid("Money") && d.MoneyTotalExact is decimal fee && fee>=0 && d.MoneyTotalCost==(float)fee &&
            d.PopulationInstantCost==0 && d.InfluenceInstantCost==0 &&
            after.Economy is {MoneyStockExact:{} funds,MoneyStockRaw:not null,FixedPointScale:>0} e && fee<=funds &&
            BalanceReading.Consistent(e.MoneyStock,funds,e.MoneyStockRaw,e.FixedPointScale))
            choices.Add("develop_deposit "+N(fee)+" Money");
        if(Valid("Population") && d.PopulationCost is float pop && float.IsFinite(pop) && pop>=0 && pop<int.MaxValue &&
            MathF.Truncate(pop)==pop && d.MoneyInstantCost==0 && d.InfluenceInstantCost==0 && d.PopulationInstantCost==0 &&
            CityReadings.Population(city) is decimal people && people>=(decimal)pop)
            choices.Add("develop_deposit "+N((decimal)pop)+" Population");
        if(choices.Count==0)return null;
        string label=seen=="ExploredFogged"?"explored, fogged":"visible";
        return $"({d.Column},{d.Row}) {d.NormalizedResourceId} {d.ExtractorDefinitionName} ({label}) "+
            string.Join(" or ",choices)+(permit.Influence==false?". Influence unavailable.":".");
    }

    internal static string Note(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState camp,SettlementCompleteState city)
    {
        if(camp is not {Status:"Camp"} || city is not {Status:"City"} || camp.SettlementGuid!=city.SettlementGuid ||
            !Offers(before,camp) || !Offers(after,city) || camp.TileIndex!=city.TileIndex ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.WorldWidth!=after.Meta.WorldWidth ||
            before.Meta.WorldHeight!=after.Meta.WorldHeight || before.Meta.SandboxFrame>=after.Meta.SandboxFrame ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence)return "";
        var sites=city.DepositDevelopmentOptions.Select(d=>At(before,after,camp,city,d))
            .Where(text=>text!=null).Take(4).ToArray();
        if(sites.Length==0)return "";
        string extra=sites.Length>3?" Check the city for more sites.":"";
        return $" F{after.Meta.SandboxFrame} cityId={city.SettlementGuid}. Earlier camp deposit quotes expired. City options by site, each priced separately. "+
            string.Join(" ",sites.Take(3))+extra;
    }
}
