using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Adds only facts from the same player's paired views to a completed order.
// A processor charge is independent of changes to totals in the two views.
internal static class ObservedExtractor
{
    private sealed record Observation(ulong? District,decimal Produced,decimal Access,decimal Money,decimal Influence);
    private static string N(decimal x)=>x.ToString("G29",CultureInfo.InvariantCulture);

    private static Observation? At(EmpireCompleteHumanView v,ulong site,DepositDevelopmentOptionDto selected,bool complete)
    {
        int tile=selected.TileIndex,width=v.Meta.WorldWidth;
        if(width<=0 || tile<0 || tile/width>=v.Meta.WorldHeight || tile%width!=selected.Column || tile/width!=selected.Row ||
            v.Map is not {HexTilesIncluded:true} map || v.UnavailableSections?.Count!=0 ||
            map.ExploredHexTiles==null || map.ExploredTerritories==null || v.Settlements==null ||
            map.ExploredHexTiles.Where(h=>h?.TileIndex==tile).Take(2).ToArray() is not [var cell] ||
            cell.Row!=selected.Row || cell.Column!=selected.Column || cell.TerritoryIndex!=selected.TerritoryIndex ||
            cell.ResourceDepositIndex!=selected.DepositIndex || cell.ResourceDepositName!=selected.ResourceName ||
            cell.VisibilityState is not ("LiveVisible" or "ExploredFogged") ||
            map.ExploredTerritories.Where(t=>t?.TerritoryIndex==cell.TerritoryIndex).Take(2).ToArray() is not [var region] ||
            region.OwnerEmpireIndex!=v.Meta.EmpireIndex || region.SettlementGuid!=site ||
            v.Settlements.Where(c=>c?.SettlementGuid==site).Take(2).ToArray() is not [var home] ||
            region.SettlementCenterTileIndex!=home.TileIndex || home.Status is not ("Camp" or "City") ||
            home.DepositDevelopmentOptions==null || home.Districts==null ||
            home.DepositDevelopmentOptions.Where(d=>d!=null && (d.TileIndex==tile || d.DepositIndex==selected.DepositIndex))
                .Take(2).ToArray() is not [var resource] || resource.DepositIndex!=selected.DepositIndex || resource.TileIndex!=tile ||
            resource.Column!=selected.Column || resource.Row!=selected.Row || resource.TerritoryIndex!=cell.TerritoryIndex ||
            resource.ResourceName!=selected.ResourceName || resource.NormalizedResourceId!=selected.NormalizedResourceId ||
            resource.ExtractorDefinitionName!=selected.ExtractorDefinitionName || resource.IsStrategic!=selected.IsStrategic ||
            resource.AlreadyExtracted!=complete || resource.ExtractionUnlocked!=true || home.Districts.Any(d=>d==null))return null;
        ulong? district=null;
        if(!complete){
            if(home.Districts.Any(d=>d.TileIndex==tile && d.ExtractResource==true))return null;
        }else{
            if(cell.VisibilityState!="LiveVisible" || cell.VisibleDistrictGuid is not ulong guid || guid==0 ||
                cell.DistrictName!=selected.ExtractorDefinitionName ||
                home.Districts.Where(d=>d.TileIndex==tile || d.DistrictGuid==guid).Take(2).ToArray() is not [var d] ||
                d.TileIndex!=tile || d.Column!=cell.Column || d.Row!=cell.Row || d.DistrictGuid!=guid ||
                d.DefinitionName!=cell.DistrictName || d.ExtractResource!=true || d.InactiveFlags!="None" ||
                !string.IsNullOrEmpty(d.ExtractorResourceName) && d.ExtractorResourceName!=selected.ResourceName &&
                d.ExtractorResourceName!=selected.NormalizedResourceId)return null;
            district=guid;
        }
        var eco=v.Economy;
        if(eco?.Resources==null || eco.FixedPointScale is not >0 || eco.MoneyStockExact is not decimal money ||
            eco.MoneyStockRaw is not int raw || raw/(decimal)eco.FixedPointScale.Value!=money ||
            eco.InfluenceStockExact is not decimal influence || eco.InfluenceStockRaw is not int stock ||
            stock/(decimal)eco.FixedPointScale.Value!=influence ||
            eco.Resources.Where(r=>r!=null && (r.Name==selected.NormalizedResourceId || r.MapResourceName==selected.ResourceName))
                .Take(2).ToArray() is not [var access] || access.Name!=selected.NormalizedResourceId ||
            access.MapResourceName!=selected.ResourceName || access.IsStrategic!=selected.IsStrategic ||
            !access.IsDiscovered || access.IsExtractionUnlocked!=true || access.TotalAccessCountExact is not decimal count ||
            count<0 || access.TotalAccessCount!=(float)count || access.ProducedAccessCount is not decimal own || own<0)return null;
        return new(district,own,count,money,influence);
    }

    internal static string QueuedLedger(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,OwnBuyoutCompletionDto proof,ulong district)
    {
        // Queue membership, not the catalogue for fresh placements, controls
        // a queued purchase. The receipt and both district rosters were bound above.
        if(proof.TileIndex is not int tile || old.DepositDevelopmentOptions?.Where(d=>d?.TileIndex==tile)
                .Take(2).ToArray() is not [var selected] ||
            selected.DepositIndex<0 || selected.ExtractorDefinitionName!=proof.DefinitionName ||
            selected.NormalizedResourceId is not {Length:>0 and <=64} name || !name.All(char.IsAsciiLetterOrDigit) ||
            selected.IsStrategic is not bool strategic || !name.StartsWith(strategic?"Strategic":"Luxury",StringComparison.Ordinal) ||
            string.IsNullOrEmpty(selected.ResourceName) || before.Economy?.FixedPointScale!=after.Economy?.FixedPointScale ||
            At(before,old.SettlementGuid,selected,false) is not {} a ||
            At(after,old.SettlementGuid,selected,true) is not {} b || b.District!=district)return "";
        return $" | {name} produced access {N(a.Produced)} -> {N(b.Produced)}, total access {N(a.Access)} -> {N(b.Access)}";
    }

    internal static string Detail(GameActionCommandDto command,OwnBuyoutCompletionDto proof,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(proof==null || proof.OrderType!="OrderBuyoutAvailableConstruction" || proof.FailureFlags!="None" ||
            proof.Project!=null || proof.ConstructionId==0 || string.IsNullOrWhiteSpace(command?.ActionId) ||
            command?.ActionType!="buyout_available_construction" || command.Parameters is not {Count:5} p ||
            p.GetValueOrDefault("currency") is not ("Influence" or "Money") ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            before.Meta.EmpireIndex<0 || before.Meta.Turn<=0 || before.Meta.SandboxFrame<0 || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Economy?.FixedPointScale!=after.Economy?.FixedPointScale ||
            OutpostPurchase.Match(before,p,out ulong id) is not {} d || proof.SettlementGuid!=id ||
            proof.ViewerEmpireIndex!=before.Meta.EmpireIndex || proof.Turn!=before.Meta.Turn || proof.GameId!=before.Meta.GameId ||
            proof.LoadId!=before.Meta.LoadId || proof.ActionId!=command.ActionId || proof.TileIndex!=d.TileIndex ||
            !BuyoutPaymentGuard.Bound(command,proof) || proof.DefinitionName!=d.ExtractorDefinitionName ||
            proof.MoneyPaidExact==null || proof.InfluencePaidExact==null || proof.OrderCurrencyType!=p["currency"] ||
            proof.HasBeenBuyWith!=p["currency"] || proof.HasBeenBoughtOut!=true || proof.Completed!=true ||
            d.NormalizedResourceId is not {Length:>0 and <=64} name || !name.All(char.IsAsciiLetterOrDigit) ||
            d.IsStrategic is not bool strategic || d.IsInSettlementCatalog!=true ||
            !name.StartsWith(strategic?"Strategic":"Luxury",StringComparison.Ordinal) ||
            (p["currency"]=="Influence" ? d.CanBuyWithInfluence!=true || d.CanAffordInfluence!=true :
                d.CanBuyWithMoney!=true || d.CanAffordMoney!=true) ||
            d.IsAvailable!=true || d.IsPlacementValid!=true || d.FailureFlags!="None" || d.FullFailureFlags!="None" ||
            d.PlacementFailureFlags!="None" || d.CatalogMatchCount!=1 || d.SimulationCatalogMatchCount!=1 ||
            before.Settlements is not {} old || after.Settlements is not {} fresh ||
            old.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is not [var first] ||
            fresh.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is not [var last] ||
            HumankindArena.CliHost.DepositPermission.Read(first,d).Currency(p["currency"])!=true ||
            first.Status!=last.Status || first.TileIndex!=last.TileIndex ||
            At(before,id,d,false) is not {} a || At(after,id,d,true) is not {} b)return "";
        return $" Observed {name} at ({d.Column},{d.Row}) districtId={b.District}. "+
            $"F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} produced access {N(a.Produced)} -> {N(b.Produced)}, "+
            $"total access {N(a.Access)} -> {N(b.Access)}. Empire balances (all changes) "+
            $"Influence {N(a.Influence)} -> {N(b.Influence)}, Money {N(a.Money)} -> {N(b.Money)}.";
    }
}
