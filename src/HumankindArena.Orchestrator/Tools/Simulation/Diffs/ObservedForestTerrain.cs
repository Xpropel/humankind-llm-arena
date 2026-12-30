using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The ticket covers the purchase. These are separate player-map observations,
    // not a claim about the cause of a terrain change or a pollution benefit.
    internal static string ObservedForestTerrain(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        const string item="Extension_Base_Reforestation", order="OrderBuyoutAvailableConstruction";
        if(cmd is not {ActionType:"buyout_available_construction",Parameters:{Count:4} p} ||
           ticket?.ObservedBuyout is not {DefinitionName:item,OrderType:order,Project:null,ConstructionId:>0,
               SettlementGuid:>0,TileIndex:int tile,Completed:true,HasBeenBoughtOut:true,FailureFlags:"None",
               HasBeenBuyWith:"Money",OrderCurrencyType:"Money",MoneyPaidExact:>0m,InfluencePaidExact:0m,
               PopulationInvested:null,CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null} proof ||
           proof.ActionId!=cmd.ActionId || !BuyoutPaymentGuard.Bound(cmd,proof) || !ConsistentNativeResult(ticket) ||
           ticket.ValidationStatus!=null || ticket.ValidationFrame!=null || ticket.ValidationReadings!=null ||
           p.Keys.Any(k=>k is not ("settlementGuid" or "constructibleName" or "currency" or "tileIndex")) ||
           p.GetValueOrDefault("constructibleName")!=item || p.GetValueOrDefault("currency")!="Money" ||
           p.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture))return "";

        if(before?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,
               EmpireGuid:>0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} a ||
           after?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0} b ||
           !BoundNativeChange(cmd,ticket,order,before,after) || !IdentifiedObservation(before) ||
           proof.GameId!=a.GameId || proof.LoadId!=a.LoadId || proof.Turn!=a.Turn || proof.ViewerEmpireIndex!=a.EmpireIndex ||
           a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires<=a.EmpireIndex || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
           b.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           (long)a.WorldWidth*a.WorldHeight>int.MaxValue || tile<0 || tile>=a.WorldWidth*a.WorldHeight)return "";

        var id=proof.SettlementGuid;
        if(!ValidBuyoutWallet(before.Economy) || !ValidBuyoutWallet(after.Economy) ||
           before.Economy.MoneyStockExact-after.Economy.MoneyStockExact!=proof.MoneyPaidExact ||
           before.Economy.InfluenceStockExact!=after.Economy.InfluenceStockExact ||
           !HasCompleteBuyoutView(before,id,out var left,out _) || left==null ||
           !HasCompleteBuyoutView(after,id,out var right,out _) || right==null ||
           !EditableQueueToolHandler.ConstructionLocations(before,after,id) ||
           left.ConstructionQueue.Count!=right.ConstructionQueue.Count ||
           left.ConstructionQueue.Count!=left.ObservedConstructionQueueLength ||
           right.ConstructionQueue.Count!=right.ObservedConstructionQueueLength)return "";
        var seen=new HashSet<ulong>();
        for(int i=0;i<left.ConstructionQueue.Count;i++){
            var u=left.ConstructionQueue[i];var z=right.ConstructionQueue[i];
            if(u.QueueIndex!=i || z.QueueIndex!=i || u.ConstructionId==0 || !seen.Add(u.ConstructionId) ||
               u.ConstructionId==proof.ConstructionId || u.ConstructionId!=z.ConstructionId || u.TargetTileIndex==tile ||
               u.TargetTileIndex!=z.TargetTileIndex || string.IsNullOrWhiteSpace(u.DefinitionName) ||
               u.DefinitionName!=z.DefinitionName || string.IsNullOrWhiteSpace(u.Category) || u.Category!=z.Category)return "";
        }

        int x=tile%a.WorldWidth,y=tile/a.WorldWidth;
        bool At(int index,int col,int row)=>index==tile || col==x && row==y;
        (int Area,ulong District,string Terrain)? Read(EmpireCompleteHumanView v,SettlementCompleteState city,bool prior)
        {
            if(city is not {Status:"City",IsAbleToProduce:true,CityFlags:"None",AttachedTerritoryIndices:{}} ||
               !RouteDisclosure.CurrentCell(v,tile) || !SiteObservation(v,city) ||
               FieldIdentity.Visible(v,tile) is not {DistrictName:"",VisibleDistrictGuid:null,IsWater:false,TerritoryIndex:>=0} h ||
               v.Map.ExploredHexTiles.Count(t=>At(t.TileIndex,t.Column,t.Row))!=1 ||
               v.Map.ExploredTerritories?.Where(t=>t==null || t.TerritoryIndex==h.TerritoryIndex).Take(2).ToArray()
                   is not [{IsOwnedByCity:true,SettlementStatus:"City"} area] ||
               area.SettlementGuid!=id || area.OwnerEmpireIndex!=a.EmpireIndex || area.SettlementCenterTileIndex!=city.TileIndex ||
               h.TerritoryIndex!=city.MainTerritoryIndex && city.AttachedTerritoryIndices.Count(i=>i==h.TerritoryIndex)!=1 ||
               v.Settlements.Any(c=>At(c.TileIndex,c.Column,c.Row) || c.Districts==null || c.Districts.Any(d=>d==null) ||
                   c.SettlementGuid!=id && (c.ConstructionQueue==null || c.ConstructionQueue.Any(q=>q==null ||
                       q.ConstructionId==proof.ConstructionId || At(q.TargetTileIndex,q.TargetColumn,q.TargetRow)))) ||
               city.Districts.Where(d=>At(d.TileIndex,d.Column,d.Row)).Take(2).ToArray()
                   is not [{DistrictGuid:>0,DefinitionName:"Exploitation",DistrictType:"Exploitation",ConstructibleType:"ExploitationDistrict",
                       Status:"None",InactiveFlags:"None",IsMainBorough:false,ExtractResource:null} district] ||
               district.TileIndex!=tile || district.Column!=x || district.Row!=y ||
               v.Map.ExploredHexTiles.Any(t=>t.VisibleDistrictGuid==district.DistrictGuid) ||
               v.Settlements.SelectMany(c=>c.Districts).Count(d=>d.DistrictGuid==district.DistrictGuid ||
                   At(d.TileIndex,d.Column,d.Row))!=1)return null;

            if(city.AvailableConstructions?.Where(c=>c==null || item.Equals(c.DefinitionName,StringComparison.OrdinalIgnoreCase))
                   .Take(2).ToArray() is not [{DefinitionName:item,Category:"Terraformation",IsAvailable:true,IsPositionable:true,
                       IsSharedParticipation:false,IsEmpireWideConstruction:false,IsArtificialWonder:false,ProviderEmpireIndex:-1,
                       FailureFlags:"None",FullFailureFlags:"None",CanAffordMoneyBuyout:true,CanBeBoughtOutWithMoney:null,
                       MoneyInstantExact:0m,ValidPlacementTileOrder:"EngineTerritoryOrder",ValidPlacementTilesLimit:null,
                       ValidPlacementTilesTruncated:false,ValidPlacementTiles:{} sites} menu] ||
               menu.BuyoutMoneyExact!=proof.MoneyPaidExact || menu.OrderMoneyBuyoutExact!=proof.MoneyPaidExact ||
               menu.ValidPlacementTilesTotalCount!=sites.Count ||
               sites.Any(t=>t==null || t.TileIndex<0 || t.TileIndex>=a.WorldWidth*a.WorldHeight ||
                   t.Column!=t.TileIndex%a.WorldWidth || t.Row!=t.TileIndex/a.WorldWidth) ||
               sites.Select(t=>t.TileIndex).Distinct().Count()!=sites.Count)return null;
            var selected=sites.Where(t=>At(t.TileIndex,t.Column,t.Row)).ToArray();
            if(prior){
                if(selected is not [{OverbuiltDistrictDefinitionName:null} option] ||
                   option.Showable==false || option.TerritoryIndex!=h.TerritoryIndex)return null;
            }else if(selected.Length!=0)return null;
            return (h.TerritoryIndex,district.DistrictGuid,h.TerrainType);
        }

        if(Read(before,left,true) is not {} start || Read(after,right,false) is not {} end ||
           start.Area!=end.Area || start.District!=end.District || end.Terrain!="TerrainType_Forest" ||
           start.Terrain is not ("TerrainType_RockyField" or "TerrainType_StoneField" or "TerrainType_Prairie" or "TerrainType_DryGrass"))return "";
        string text=FormattableString.Invariant($"Tile ({x},{y}) F{a.SandboxFrame} {start.Terrain} -> F{b.SandboxFrame} {end.Terrain}");
        return text.Length+3<=96 ? text : ""; // Includes the existing " | " separator.
    }
}
