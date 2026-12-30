using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Optional details after the original processor check. The direct order
    // has its own completion ID. A paid population is not a queue removal.
    private static string ObservedDirectPopulationBuilding(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        const string order="OrderBuyoutAvailableConstructionWithPopulation";
        if(cmd.ActionType!="buyout_available_construction" || cmd.Parameters is not {Count:3} args ||
            ticket.ObservedBuyout is not {DefinitionName:{Length:>0 and <=100} item,OrderType:order,Project:null,
                OrderCurrencyType:null,HasBeenBuyWith:"Population",HasBeenBoughtOut:true,Completed:true,
                FailureFlags:"None",PopulationInvested:>0 and <=16777215,SettlementGuid:>0,ConstructionId:>0,
                MoneyPaidExact:null,InfluencePaidExact:null,CompletionMoneyPaidExact:null,
                CompletionPopulationInvestedExact:null,TileIndex:null} proof ||
            !item.StartsWith("Infrastructure_",StringComparison.Ordinal) || item=="Infrastructure_" ||
            item.Any(x=>!char.IsAsciiLetterOrDigit(x) && x!='_') || proof.ActionId!=cmd.ActionId ||
            !ConsistentNativeResult(ticket) || !BoundNativeChange(cmd,ticket,order,before,after) ||
            !BuyoutPaymentGuard.Bound(cmd,proof) || args.GetValueOrDefault("constructibleName")!=item ||
            args.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("currency")!="Population" || before.Meta is not {EmpireIndex:>=0 and <4,
                EmpireGuid:>0,Turn:>0,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,IsAlive:true,SeatObservationSequence:>0} a ||
            after.Meta is not {WorldSeed:null,IsAlive:true,SeatObservationSequence:>0} b ||
            a.EmpireGuid!=b.EmpireGuid || a.SeatObservationSequence>=b.SeatObservationSequence ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || (long)a.WorldWidth*a.WorldHeight>int.MaxValue ||
            string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) || !PlayerViewBoundary.SupportsLiveOrders(a.BridgeVersion) ||
            proof.ViewerEmpireIndex!=a.EmpireIndex || proof.Turn!=a.Turn || proof.GameId!=a.GameId || proof.LoadId!=a.LoadId ||
            !HasCompleteBuyoutView(before,proof.SettlementGuid,out var old,out _) ||
            old is not {Status:"City",AvailableConstructions:{}} ||
            !HasCompleteBuyoutView(after,proof.SettlementGuid,out var now,out _) || now is not {Status:"City"} ||
            old.TileIndex!=now.TileIndex || ObservedPeople(old) is not int from || ObservedPeople(now) is not int to ||
            to<1 || from-to!=proof.PopulationInvested || before.Economy?.FixedPointScale is not int scale || scale<=0 ||
            after.Economy?.FixedPointScale!=scale ||
            before.Economy.MoneyStockExact is not decimal money || after.Economy.MoneyStockExact!=money ||
            before.Economy.InfluenceStockExact is not decimal influence || after.Economy.InfluenceStockExact!=influence)return "";

        bool At(int tile,int x,int y)=>x>=0 && y>=0 && x<a.WorldWidth && y<a.WorldHeight &&
            tile==x+(long)y*a.WorldWidth;
        bool Exact(int? raw,decimal shown)=>raw is >int.MinValue and <int.MaxValue && raw.Value/(decimal)scale==shown;
        bool Valid(EmpireCompleteHumanView view,SettlementCompleteState c,int count){
            return At(c.TileIndex,c.Column,c.Row) && !string.IsNullOrWhiteSpace(c.CityFlags) && !OccupationReading.Captured(c) &&
                view.Settlements.Count(x=>x.TileIndex==c.TileIndex || x.Column==c.Column && x.Row==c.Row)==1 &&
                Exact(view.Economy.MoneyStockRaw,money) && Exact(view.Economy.InfluenceStockRaw,influence) &&
                c.BuiltInfrastructuresObserved==true && c.BuiltInfrastructures is {} list &&
                list.All(z=>z?.DefinitionName is {Length:>0} label && label.All(k=>char.IsAsciiLetterOrDigit(k) || k=='_')) &&
                list.Select(x=>x.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Count &&
                c.Workplaces is {Count:4} jobs && c.UiInputs!=null && CityReadings.Workforce(jobs) is {} totals &&
                totals.Assigned==c.UiInputs.AssignedPopulation && c.LiveMeasures.UnemployedPopulation is {} idle &&
                idle>=0 && count-totals.Assigned==idle && jobs.All(x=>x.WorkplaceType is ("Food" or "Industry" or "Money" or "Science") &&
                    x.AssignedPopulation<=x.MaxSlots);
        }
        if(!Valid(before,old,from) || !Valid(after,now,to) || old.AvailableConstructions.Any(x=>x==null) ||
            old.AvailableConstructions.Where(x=>string.Equals(x.DefinitionName,item,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [{Category:"SettlementImprovement",IsAvailable:true,IsPositionable:false,
                IsSharedParticipation:false,CanAffordOrderPopulationBuyout:true,CanAffordPopulationBuyout:true,
                ProviderEmpireIndex:-1,PopulationInstantExact:0,PopulationInstantCost:0,
                FailureFlags:"None",FullFailureFlags:"None"} menu] ||
            menu.DefinitionName!=item || menu.CanBeBoughtOutWithPopulation==false || menu.BuyoutPopulationExact!=proof.PopulationInvested ||
            old.BuiltInfrastructures.Any(x=>string.Equals(x.DefinitionName,item,StringComparison.OrdinalIgnoreCase)) ||
            !old.BuiltInfrastructures.Select(x=>x.DefinitionName).Append(item).ToHashSet(StringComparer.Ordinal)
                .SetEquals(now.BuiltInfrastructures.Select(x=>x.DefinitionName)))return "";

        var prior=old.ConstructionQueue;var current=now.ConstructionQueue;
        if(prior.Count>1024 || prior.Count!=current.Count || prior.Count!=old.ObservedConstructionQueueLength ||
            current.Count!=now.ObservedConstructionQueueLength || prior.Select(x=>x.ConstructionId).Distinct().Count()!=prior.Count)return "";
        for(int i=0;i<prior.Count;i++){
            var left=prior[i];var right=current[i];
            if(left.QueueIndex!=i || right.QueueIndex!=i || left.ConstructionId==0 || left.ConstructionId==proof.ConstructionId ||
                left.ConstructionId!=right.ConstructionId || string.Equals(left.DefinitionName,item,StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(left.DefinitionName) || left.DefinitionName!=right.DefinitionName ||
                left.Category is not ("ExtensionDistrict" or "SettlementImprovement") || left.Category!=right.Category ||
                (left.TargetTileIndex==-1 ? left.TargetColumn!=-1 || left.TargetRow!=-1 :
                    !At(left.TargetTileIndex,left.TargetColumn,left.TargetRow)) ||
                left.TargetTileIndex!=right.TargetTileIndex || left.TargetColumn!=right.TargetColumn || left.TargetRow!=right.TargetRow ||
                left.ProductionCostExact is not >=0 || left.InvestedProductionExact is not >=0 ||
                left.ProductionCostExact!=right.ProductionCostExact || left.InvestedProductionExact!=right.InvestedProductionExact)return "";
        }
        // CurrentProductionStock is a Single. Never substitute the head's InvestedProductionExact.
        static decimal? Reserve(SettlementCompleteState c)=>CityReadings.Value(null,c.CurrentProductionStock)
            is decimal value && value is >=0 and <2147483.647m && decimal.Round(value,3)==value?value:null;
        if(Reserve(old) is not decimal leftStock || Reserve(now) is not decimal rightStock ||
            ObservedPurchaseRates(before,after,old,now) is not {Length:>0} rates)return "";
        var moves=new List<string>();
        foreach(var j in old.Workplaces){
            var next=now.Workplaces.Single(x=>x.WorkplaceType==j.WorkplaceType);
            if(j.AssignedPopulation!=next.AssignedPopulation)
                moves.Add($"{j.WorkplaceType} {CityReadings.WorkplaceValue(j.AssignedPopulation)} -> {CityReadings.WorkplaceValue(next.AssignedPopulation)}");
        }
        string staff=moves.Count==0?"":" | Observed jobs "+string.Join(", ",moves);
        return FormattableString.Invariant($"\nOwn cityId={proof.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame} | Added infrastructure {item} | Direct purchase #{proof.ConstructionId} | Queue order unchanged ({prior.Count} items) | Production reserve {leftStock:G29} -> {rightStock:G29}{staff} | Observed population {from} -> {to}.")+rates;
    }
}
