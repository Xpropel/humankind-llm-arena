using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The buyout processor establishes the payment. The two own frames can
    // additionally establish an extension on a previously empty, visible tile.
    private static string ObservedCampExtension(GameActionCommandDto command,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        const string native="OrderBuyoutAvailableConstruction";
        var a=before.Meta;var b=after.Meta;
        if(command.ActionType!="buyout_available_construction" ||
            !BoundNativeChange(command,result,native,before,after) || result.PostOrderResponseValue!=1 ||
            HasEngineFailureFlags(result) || !string.IsNullOrEmpty(result.FailureCode) ||
            a.BridgeVersion!="0.6.20" || !a.IsAlive || !b.IsAlive || a.EmpireIndex<0 || a.Turn<=0 ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.WorldWidth<=0 || a.WorldHeight<=0 ||
            a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight || a.WorldWrap!=b.WorldWrap ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            result.ObservedBuyout is not {Project:null,SettlementGuid:>0,ConstructionId:>0,TileIndex:int tile,OrderType:native,
                HasBeenBoughtOut:true,Completed:true,FailureFlags:"None",OrderCurrencyType:"Influence",HasBeenBuyWith:"Influence",
                MoneyPaidExact:0m,InfluencePaidExact:>0m,PopulationInvested:null,
                CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null} receipt ||
            receipt.ViewerEmpireIndex!=a.EmpireIndex || receipt.GameId!=a.GameId || receipt.LoadId!=a.LoadId ||
            receipt.Turn!=a.Turn || receipt.ActionId!=command.ActionId || !BuyoutPaymentGuard.Bound(command,receipt) ||
            tile<0 || tile>=(long)a.WorldWidth*a.WorldHeight || command.Parameters is not {Count:4} args ||
            args.GetValueOrDefault("settlementGuid")!=receipt.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("currency")!="Influence" || args.GetValueOrDefault("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("constructibleName")!=receipt.DefinitionName ||
            receipt.DefinitionName is not {Length:>0 and <=128} item || !item.StartsWith("Extension_",StringComparison.Ordinal) ||
            item.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c=='_')))return "";
        ulong home=receipt.SettlementGuid;
        if(!HasCompleteBuyoutView(before,home,out var left,out _) || !HasCompleteBuyoutView(after,home,out var right,out _) ||
            left is not {Status:"Camp",ConstructionQueue.Count:0,ObservedConstructionQueueLength:0} ||
            right is not {Status:"Camp",ConstructionQueue.Count:0,ObservedConstructionQueueLength:0} ||
            !CampLedger(before,out var funds,out var money) || !CampLedger(after,out var remaining,out var cash) ||
            before.Economy.FixedPointScale!=after.Economy.FixedPointScale || funds<receipt.InfluencePaidExact ||
            left.TileIndex!=right.TileIndex || left.TileIndex==tile || left.TileIndex<0 ||
            left.TileIndex>=(long)a.WorldWidth*a.WorldHeight || left.AvailableConstructions==null ||
            left.AvailableConstructions.Where(c=>c==null || c.DefinitionName==item).Take(2).ToArray() is not
            [{IsPositionable:true,IsAvailable:true,Category:"ExtensionDistrict",FailureFlags:"None",FullFailureFlags:"None",
                CanAffordInfluenceBuyout:true,ValidPlacementTilesTruncated:false,MoneyInstantExact:0m,PopulationInstantExact:0m,
                InfluenceInstantExact:0m,OrderInfluenceBuyoutExact:decimal price} option] ||
            price!=receipt.InfluencePaidExact || option.InfluenceTotalExact!=price || option.BuyoutInfluenceExact!=price ||
            option.ValidPlacementTiles==null || option.ValidPlacementTiles.Count!=option.ValidPlacementTilesTotalCount ||
            option.ValidPlacementTiles.Where(p=>p==null || p.TileIndex==tile).Take(2).ToArray() is not [{} spot] ||
            spot.Column!=tile%a.WorldWidth || spot.Row!=tile/a.WorldWidth || spot.TerritoryIndex<0 ||
            !string.IsNullOrEmpty(spot.OverbuiltDistrictDefinitionName))return "";
        bool Seen(EmpireCompleteHumanView view,SettlementCompleteState camp,ulong? expected)
        {
            if(view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles?.Where(h=>h==null || h.TileIndex==tile)
                .Take(2).ToArray() is not [{VisibilityState:"LiveVisible"} hex] ||
                hex.Column!=spot.Column || hex.Row!=spot.Row || hex.TerritoryIndex!=spot.TerritoryIndex ||
                view.Map.ExploredTerritories?.Where(t=>t==null || t.TerritoryIndex==spot.TerritoryIndex).Take(2).ToArray() is not [{} land] ||
                land.OwnerEmpireIndex!=a.EmpireIndex || land.SettlementGuid!=home || land.SettlementCenterTileIndex!=camp.TileIndex ||
                hex.VisibleDistrictGuid!=expected)return false;
            return expected==null?string.IsNullOrEmpty(hex.DistrictName):hex.DistrictName==item;
        }
        if(left.Districts==null || right.Districts==null || left.Districts.Any(d=>d==null || d.TileIndex==tile) ||
            right.Districts.Where(d=>d==null || d.TileIndex==tile).Take(2).ToArray() is not
                [{DistrictType:"Extension",InactiveFlags:"None",ExtractResource:false,DistrictGuid:>0} asset] ||
            asset.DefinitionName!=item || asset.Column!=spot.Column || asset.Row!=spot.Row ||
            left.Districts.Any(d=>d.DistrictGuid==asset.DistrictGuid) ||
            right.Districts.Count(d=>d.DistrictGuid==asset.DistrictGuid)!=1 ||
            !Seen(before,left,null) || !Seen(after,right,asset.DistrictGuid))return "";
        static string N(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        return $"\nOwn campId={home} F{a.SandboxFrame} -> F{b.SandboxFrame} | Extension ({spot.Column},{spot.Row}) {item} "+
            $"districtId={asset.DistrictGuid} | Completed constructionId={receipt.ConstructionId} | "+
            $"Observed influence {N(funds)} -> {N(remaining)}, money {N(money)} -> {N(cash)}.";
    }

    private static bool CampLedger(EmpireCompleteHumanView view,out decimal influence,out decimal money)
    {
        influence=money=0;
        if(view.Economy is not {FixedPointScale:>0,InfluenceStockRaw:int i,MoneyStockRaw:int m} e ||
            i is int.MinValue or int.MaxValue || m is int.MinValue or int.MaxValue)return false;
        influence=i/(decimal)e.FixedPointScale.Value;
        money=m/(decimal)e.FixedPointScale.Value;
        return e.InfluenceStockExact==influence && e.MoneyStockExact==money;
    }
}
