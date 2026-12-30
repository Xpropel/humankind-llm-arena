using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string ObservedDirectPopulationDistrict(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)=>
        DescribeCatalogDistrict(cmd,ticket,before,after,money:false);

    // A catalog purchase can convert a listed Exploitation or introduce a new
    // district without consuming the head. Keep the payment channels distinct.
    private static string DescribeCatalogDistrict(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool money)
    {
        string order=money?"OrderBuyoutAvailableConstruction":"OrderBuyoutAvailableConstructionWithPopulation";
        if(cmd.ActionType!="buyout_available_construction" || cmd.Parameters is not {Count:4} p ||
            ticket.ObservedBuyout is not {Project:null,DefinitionName:{Length:>0 and <=100} name,
                Completed:true,HasBeenBoughtOut:true,FailureFlags:"None",TileIndex:int site,
                ConstructionId:>0,SettlementGuid:>0,CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null} proof ||
            proof.OrderType!=order || (money ?
                proof is not {HasBeenBuyWith:"Money",OrderCurrencyType:"Money",MoneyPaidExact:>0m,
                    InfluencePaidExact:0m,PopulationInvested:null} :
                proof is not {HasBeenBuyWith:"Population",OrderCurrencyType:null,PopulationInvested:>0,
                    MoneyPaidExact:null,InfluencePaidExact:null}) ||
            site<0 || !name.StartsWith("Extension_",StringComparison.Ordinal) ||
            name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') || proof.ActionId!=cmd.ActionId ||
            string.IsNullOrWhiteSpace(proof.ActionId) || !ConsistentNativeResult(ticket) ||
            !BoundNativeChange(cmd,ticket,order,before,after) || !BuyoutPaymentGuard.Bound(cmd,proof) ||
            p.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("currency")!=(money?"Money":"Population") || p.GetValueOrDefault("constructibleName")!=name ||
            p.GetValueOrDefault("tileIndex")!=site.ToString(CultureInfo.InvariantCulture) ||
            before.Meta is not {EmpireIndex:>=0,EmpireGuid:>0,Turn:>0,IsAlive:true,BridgeVersion:"0.6.20",
                SeatObservationSequence:>0,WorldSeed:null,WorldWidth:>0,WorldHeight:>0} a ||
            after.Meta is not {IsAlive:true,SeatObservationSequence:>0,WorldSeed:null} b ||
            proof.ViewerEmpireIndex!=a.EmpireIndex || proof.Turn!=a.Turn || a.EmpireGuid!=b.EmpireGuid ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
            proof.GameId!=a.GameId || proof.LoadId!=a.LoadId || a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
            (long)a.WorldWidth*a.WorldHeight>int.MaxValue || a.WorldWrap!=b.WorldWrap || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            a.SeatObservationSequence>=b.SeatObservationSequence || !HasCompleteBuyoutView(before,proof.SettlementGuid,out var old,out _) ||
            old is not {Status:"City",Districts:{},AvailableConstructions:{}} ||
            !HasCompleteBuyoutView(after,proof.SettlementGuid,out var now,out _) || now is not {Status:"City",Districts:{}} ||
            old.TileIndex<0 || now.TileIndex!=old.TileIndex ||
            !RouteDisclosure.CurrentCell(before,site) || !RouteDisclosure.CurrentCell(after,site) ||
            FieldIdentity.Visible(before,site) is not {VisibleDistrictGuid:null,DistrictName:""} first ||
            FieldIdentity.Visible(after,site) is not {VisibleDistrictGuid:ulong guid} last ||
            guid==0 || last.DistrictName!=name || first.TerritoryIndex<0 ||
            last.TerritoryIndex!=first.TerritoryIndex || last.Row!=first.Row || last.Column!=first.Column ||
            before.Map.ExploredHexTiles.Any(x=>x.VisibleDistrictGuid==guid) ||
            after.Map.ExploredHexTiles.Count(x=>x.VisibleDistrictGuid==guid)!=1)return "";
        int from=0,to=0;
        if(money){
            if(before.Economy is not {FixedPointScale:>0,MoneyStockExact:decimal leftCash} startWallet ||
               after.Economy is not {MoneyStockExact:decimal rightCash} endWallet ||
               startWallet.FixedPointScale!=endWallet.FixedPointScale ||
               !BalanceReading.Consistent(startWallet.MoneyStock,leftCash,startWallet.MoneyStockRaw,startWallet.FixedPointScale) ||
               !BalanceReading.Consistent(endWallet.MoneyStock,rightCash,endWallet.MoneyStockRaw,endWallet.FixedPointScale) ||
               leftCash>int.MaxValue || rightCash<0 || leftCash<=rightCash || leftCash-rightCash!=proof.MoneyPaidExact)return "";
        }else{
            if(ObservedPeople(old) is not int prior || ObservedPeople(now) is not int current ||
               current<1 || prior-current!=proof.PopulationInvested)return "";
            from=prior;to=current;
        }
        bool At(int tile,int x,int y)=>tile>=0 && tile<(long)a.WorldWidth*a.WorldHeight &&
            x==tile%a.WorldWidth && y==tile/a.WorldWidth;
        bool Chosen(int tile,int x,int y)=>tile==site || x==first.Column && y==first.Row;
        bool Related(DistrictCompleteState d)=>d.DistrictGuid==guid || Chosen(d.TileIndex,d.Column,d.Row);
        bool Owned(EmpireCompleteHumanView v)=>v.Map.ExploredTerritories?.Where(x=>x?.TerritoryIndex==first.TerritoryIndex)
            .Take(2).ToArray() is [var area] && area.OwnerEmpireIndex==a.EmpireIndex &&
            area.IsOwnedByCity==true && area.SettlementStatus=="City" &&
            area.SettlementGuid==proof.SettlementGuid && area.SettlementCenterTileIndex==old.TileIndex &&
            v.Map.ExploredHexTiles.Count(h=>Chosen(h.TileIndex,h.Column,h.Row))==1 &&
            v.Settlements.Count(c=>c.TileIndex==old.TileIndex || c.Column==old.Column && c.Row==old.Row)==1 &&
            v.Settlements.All(city=>city?.Districts!=null && !Chosen(city.TileIndex,city.Column,city.Row) &&
                !city.Districts.Any(d=>d==null || city.SettlementGuid!=proof.SettlementGuid && Related(d)));
        if(!At(old.TileIndex,old.Column,old.Row) || !At(now.TileIndex,now.Column,now.Row) ||
            OccupationReading.Captured(old) || OccupationReading.Captured(now) ||
            !Owned(before) || !Owned(after) ||
            now.Districts.Where(Related).Take(2).ToArray()
                is not [{DistrictType:"Extension",ConstructibleType:"ExtensionDistrict",
                    Status:"None",InactiveFlags:"None",ExtractResource:false} end] ||
            end.DistrictGuid!=guid || end.TileIndex!=site || end.DefinitionName!=name ||
            end.Column!=first.Column || end.Row!=first.Row)return "";
        var source=old.Districts.Where(Related).Take(2).ToArray();
        bool retained=source.Length!=0;
        if(!money || retained){
            if(source is not [{DefinitionName:"Exploitation",DistrictType:"Exploitation",ConstructibleType:"ExploitationDistrict",
                    Status:"None",InactiveFlags:"None",IsMainBorough:false} start] ||
               start.DistrictGuid!=guid || start.TileIndex!=site || start.ExtractResource!=null ||
               start.Column!=first.Column || start.Row!=first.Row)return "";
        }
        if(old.AvailableConstructions.Any(c=>c==null) ||
            old.AvailableConstructions.Where(c=>string.Equals(c.DefinitionName,name,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [{Category:"ExtensionDistrict",IsAvailable:true,IsSharedParticipation:false,
                    IsPositionable:true,FailureFlags:"None",FullFailureFlags:"None",
                    ValidPlacementTilesTruncated:false,ValidPlacementTiles:{} tiles} menu] ||
            menu.DefinitionName!=name || menu.ProviderEmpireIndex!=-1 || menu.ValidPlacementTilesTotalCount!=tiles.Count ||
            (money ?
                menu.CanBeBoughtOutWithMoney==false || menu.CanAffordMoneyBuyout!=true || menu.MoneyInstantExact!=0 ||
                    menu.BuyoutMoneyExact!=proof.MoneyPaidExact || menu.OrderMoneyBuyoutExact!=proof.MoneyPaidExact :
                menu.CanAffordOrderPopulationBuyout!=true || menu.CanAffordPopulationBuyout!=true ||
                    menu.CanBeBoughtOutWithPopulation==false || menu.PopulationInstantExact!=0 ||
                    menu.PopulationInstantCost!=0 || menu.BuyoutPopulationExact!=proof.PopulationInvested) ||
            tiles.Any(x=>x==null) || tiles.Select(x=>x.TileIndex).Distinct().Count()!=tiles.Count ||
            tiles.Where(x=>x.TileIndex==site || x.Column==first.Column && x.Row==first.Row)
                .Take(2).ToArray() is not [var selected] || selected.TileIndex!=site ||
            selected.OverbuiltDistrictDefinitionName!=null || selected.Showable==false ||
            selected.Column!=first.Column || selected.Row!=first.Row || selected.TerritoryIndex!=first.TerritoryIndex)return "";
        var left=old.ConstructionQueue;var right=now.ConstructionQueue;
        if(left.Count!=right.Count || left.Count!=old.ObservedConstructionQueueLength ||
            right.Count!=now.ObservedConstructionQueueLength ||
            left.Select(x=>x.ConstructionId).Distinct().Count()!=left.Count)return "";
        for(int i=0;i<left.Count;i++){
            var u=left[i];var z=right[i];
            if(u.QueueIndex!=i || z.QueueIndex!=i || u.ConstructionId==0 || u.ConstructionId==proof.ConstructionId ||
                u.ConstructionId!=z.ConstructionId || string.IsNullOrWhiteSpace(u.DefinitionName) ||
                u.DefinitionName.Length>100 || !char.IsAsciiLetter(u.DefinitionName[0]) ||
                u.DefinitionName.Any(k=>!char.IsAsciiLetterOrDigit(k) && k!='_') ||
                (u.TargetTileIndex==-1 ? u.TargetColumn!=-1 || u.TargetRow!=-1 : !At(u.TargetTileIndex,u.TargetColumn,u.TargetRow)) ||
                u.DefinitionName!=z.DefinitionName || u.Category!=z.Category || u.TargetTileIndex==site ||
                u.TargetTileIndex!=z.TargetTileIndex || u.TargetColumn!=z.TargetColumn || u.TargetRow!=z.TargetRow)return "";
        }
        if(money){
            string prior=retained?"Former Exploitation on the same tile":"New entry in the city district roster";
            return FormattableString.Invariant($"District ({first.Column},{first.Row}) now {name} | Direct constructionId={proof.ConstructionId} districtId={guid} | {prior}");
        }
        return FormattableString.Invariant(
            $"\nOwn cityId={proof.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame} | Direct purchase #{proof.ConstructionId} {name} at ({first.Column},{first.Row}) | District {guid} Exploitation -> {name} | Observed population {from} -> {to} | Queue order unchanged ({left.Count} items).");
    }
}
