using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Display only, after the existing Applied check and the location-only
    // renderer. The queue is neither refreshed nor modified by this method.
    private static string SameNameReplacementNote(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,
        SettlementCompleteState last,DistrictCompleteState was,DistrictCompleteState now,HexTileCompleteState end)
    {
        const string native="OrderBuyoutConstructionAt";
        // Bind to the observed pair and the native receipt. The engine already adjudicated the order.
        static bool BaseDistrict(string? name)
        {
            const string prefix="Extension_Base_";
            return name is {Length:<=120} && name.Length>prefix.Length &&
                name.StartsWith(prefix,StringComparison.Ordinal) &&
                name[prefix.Length..].All(char.IsAsciiLetterOrDigit);
        }
        var item=now.DefinitionName;
        var a=before.Meta;var b=after.Meta;
        if(cmd.ActionType!="buyout_construction" || !BaseDistrict(was.DefinitionName) || !BaseDistrict(item) ||
           was.DefinitionName==item || was.DistrictGuid==0 || was.DistrictGuid!=now.DistrictGuid ||
           was is not {DistrictType:"Extension",InactiveFlags:"None",ExtractResource:false} ||
           now is not {DistrictType:"Extension",InactiveFlags:"None",ExtractResource:false} ||
           ticket.ObservedBuyout is not {OrderType:native,MoneyPaidExact:>0m,
               CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null,Project:null} proof || proof.DefinitionName!=item ||
           !BuyoutPaymentGuard.Bound(cmd,proof) || !BoundNativeChange(cmd,ticket,native,before,after) ||
           ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
           cmd.Parameters is not {Count:4} p || p.GetValueOrDefault("currency")!="Money" ||
           p.GetValueOrDefault("constructionIndex")!="0" ||
           p.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("constructionId")!=proof.ConstructionId.ToString(CultureInfo.InvariantCulture) ||
           a.BridgeVersion!="0.6.20" || a.WorldWidth<=0 || a.WorldHeight<=0 || !a.IsAlive || !b.IsAlive || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
           a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
           a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
           a.SeatObservationSequence>=b.SeatObservationSequence || end.TerritoryIndex<0 ||
           first.ConstructionQueue is not {Count:>=2} prior || last.ConstructionQueue is not {Count:>0} later ||
           prior.Count!=later.Count+1 || first.ObservedConstructionQueueLength!=prior.Count ||
           last.ObservedConstructionQueueLength!=later.Count || QueueIdentity.For(before,first.SettlementGuid)==null ||
           QueueIdentity.For(after,last.SettlementGuid)==null)return "";
        var bought=prior[0];var next=later[0];
        if(bought.ConstructionId!=proof.ConstructionId || bought.DefinitionName!=item ||
           bought.TargetTileIndex!=end.TileIndex || bought.TargetColumn!=end.Column || bought.TargetRow!=end.Row ||
           bought.BuyoutMoneyExact!=proof.MoneyPaidExact || next.DefinitionName!=item ||
           next.TargetTileIndex<0 || next.TargetTileIndex==end.TileIndex || next.TargetTileIndex/a.WorldWidth>=a.WorldHeight ||
           next.TargetColumn!=next.TargetTileIndex%a.WorldWidth || next.TargetRow!=next.TargetTileIndex/a.WorldWidth ||
           !Quoted(bought,before) || !Quoted(next,after) ||
           before.Economy.MoneyStockExact-after.Economy.MoneyStockExact!=proof.MoneyPaidExact)return "";
        for(int i=0;i<later.Count;i++){
            var left=prior[i+1];var right=later[i];
            if(left.QueueIndex!=i+1 || right.QueueIndex!=i || left.ConstructionId!=right.ConstructionId ||
               left.DefinitionName!=right.DefinitionName || left.Category!=right.Category ||
               left.TargetTileIndex!=right.TargetTileIndex || left.TargetColumn!=right.TargetColumn ||
               left.TargetRow!=right.TargetRow)return "";
        }
        if(!Bound(before,was,false) || !Bound(after,now,true))return "";
        return FormattableString.Invariant($"\nPaid for constructionId={bought.ConstructionId}. The new head has the same name. Its quote is for constructionId={next.ConstructionId}.");

        static bool Quoted(QueuedConstructionDto q,EmpireCompleteHumanView view)=>
            q is {Category:"ExtensionDistrict",QueueIndex:0,FailureFlags:"None",
                Presentation:{MoneyAllowed:true,Frozen:false,FailureFlags:"None"}} &&
            q.BuyoutMoneyExact is decimal cost && cost>0 && cost<int.MaxValue &&
            BalanceReading.Consistent(q.BuyoutMoneyCost,cost) &&
            view.Economy is {FixedPointScale:1000,MoneyStockRaw:>=0,MoneyStockExact:>=0m} e &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) &&
            q.Presentation.MoneyAffordable==(e.MoneyStockExact>=cost);

        bool Bound(EmpireCompleteHumanView v,DistrictCompleteState d,bool final)
        {
            if(v.Map?.ExploredHexTiles is not {} tiles || tiles.Any(t=>t==null) ||
               tiles.Count(t=>t.TileIndex==end.TileIndex || t.VisibleDistrictGuid==d.DistrictGuid)!=1 ||
               FieldIdentity.Visible(v,end.TileIndex) is not {} cell || cell.VisibleDistrictGuid!=d.DistrictGuid ||
               cell.DistrictName!=d.DefinitionName || cell.TerritoryIndex!=end.TerritoryIndex ||
               v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==cell.TerritoryIndex).Take(2).ToArray() is not [var region] ||
               region.OwnerEmpireIndex!=a.EmpireIndex || region.SettlementGuid!=proof.SettlementGuid ||
               region.SettlementCenterTileIndex!=first.TileIndex)return false;
            int locations=0,paidRows=0,successors=0;
            foreach(var city in v.Settlements){
                if(city?.Districts==null || city.ConstructionQueue==null)return false;
                foreach(var district in city.Districts){
                    if(district==null)return false;
                    if(district.DistrictGuid==d.DistrictGuid || district.TileIndex==end.TileIndex)locations++;
                }
                foreach(var q in city.ConstructionQueue){
                    if(q==null)return false;
                    if(q.ConstructionId==bought.ConstructionId || q.TargetTileIndex==end.TileIndex)paidRows++;
                    if(q.ConstructionId==next.ConstructionId || q.TargetTileIndex==next.TargetTileIndex)successors++;
                }
            }
            return locations==1 && paidRows==(final?0:1) && successors==1;
        }
    }
}
