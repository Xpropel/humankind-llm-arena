using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A visible expired row can remain in the city's list until the next purchase.
    // Never infer expiration from the timer alone or from another status.
    internal static ActiveStatusDto? FoodPurchaseStatus(IReadOnlyList<ActiveStatusDto>? previous,
        IReadOnlyList<ActiveStatusDto>? current,int turn)
    {
        if(current is not [{DefinitionName:"Status_City_RepeatableFood",CategoryName:"StatusCategory_City_RepeatableFood",
                State:"Running",InitialDuration:>0 and <int.MaxValue} status] ||
            status.TurnWhenApplied!=turn || status.RemainingTurns!=status.InitialDuration)return null;
        if(previous is {Count:0})return status;
        return previous is [{State:"TimedOut",RemainingTurns:0,TurnWhenApplied:>0} old] &&
            old.DefinitionName==status.DefinitionName && old.CategoryName==status.CategoryName &&
            old.InitialDuration==status.InitialDuration && (long)old.TurnWhenApplied+old.InitialDuration<turn
            ? status:null;
    }

    private static bool ValidBuyoutWallet(EconomyAndResourcesState e)=>e is {FixedPointScale:1000,MoneyStockExact:>=0m,InfluenceStockExact:>=0m} &&
        BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) &&
        BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale);

    // Both repeatable purchases need the original paid head and the exact surviving queue.
    private static bool BoundRepeatableHead(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,
        SettlementCompleteState last,string item)
    {
        var a=before.Meta;var b=after.Meta;
        if(cmd.ActionType!="buyout_construction" || cmd.Parameters?.Count!=4 ||
            ticket.ObservedBuyout is not {OrderType:"OrderBuyoutConstructionAt",
                Completed:true,HasBeenBoughtOut:true,HasBeenBuyWith:"Money",OrderCurrencyType:"Money",
                Project:null,TileIndex:null,MoneyPaidExact:>0m,InfluencePaidExact:null,PopulationInvested:null,
                CompletionMoneyPaidExact:null,CompletionPopulationInvestedExact:null,FailureFlags:"None"} proof ||
            proof.DefinitionName!=item ||
            cmd.Parameters.GetValueOrDefault("constructionIndex")!="0" ||
            cmd.Parameters.GetValueOrDefault("constructionId")!=proof.ConstructionId.ToString(CultureInfo.InvariantCulture) ||
            cmd.Parameters.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
            ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            !BoundNativeChange(cmd,ticket,"OrderBuyoutConstructionAt",before,after) || !BuyoutPaymentGuard.Bound(cmd,proof) ||
            !a.IsAlive || !b.IsAlive || a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence is not >0 || a.SeatObservationSequence>=b.SeatObservationSequence ||
            a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc || first.SettlementGuid!=proof.SettlementGuid ||
            last.SettlementGuid!=first.SettlementGuid || first.TileIndex!=last.TileIndex ||
            first.ObservedConstructionQueueLength!=first.ConstructionQueue.Count ||
            last.ObservedConstructionQueueLength!=last.ConstructionQueue.Count ||
            first.ConstructionQueue is not [{QueueIndex:0,Category:"Repeatable",FailureFlags:"None",
                TargetColumn:-1,TargetRow:-1,TargetTileIndex:-1,Presentation:{MoneyAllowed:true,MoneyAffordable:true,
                Frozen:false,FailureFlags:"None"}} head,..] || head.DefinitionName!=item || head.ConstructionId!=proof.ConstructionId ||
            head.BuyoutMoneyExact!=proof.MoneyPaidExact || head.BuyoutMoneyCost!=(float)proof.MoneyPaidExact.Value ||
            first.ConstructionQueue.Count(q=>q.DefinitionName==item)!=1 ||
            first.ConstructionQueue.Count!=last.ConstructionQueue.Count+1 ||
            QueueIdentity.For(before,first.SettlementGuid)==null ||
            last.ConstructionQueue.Count>0 && (QueueIdentity.For(after,last.SettlementGuid)==null ||
                last.ConstructionQueue[0].Presentation==null || string.IsNullOrWhiteSpace(last.ConstructionQueue[0].DefinitionName)))return false;
        for(int i=0;i<last.ConstructionQueue.Count;i++){
            var src=first.ConstructionQueue[i+1];var dst=last.ConstructionQueue[i];
            if(src.QueueIndex!=i+1 || dst.QueueIndex!=i || src.ConstructionId!=dst.ConstructionId ||
                src.DefinitionName!=dst.DefinitionName || src.Category!=dst.Category || src.TargetTileIndex!=dst.TargetTileIndex ||
                src.TargetColumn!=dst.TargetColumn || src.TargetRow!=dst.TargetRow)return false;
        }
        return true;
    }

    // Optional player observations after BuyoutEvidence accepted the original order.
    // Do not infer the debit from a balance change or price the new queue head.
    private static string ObservedFoodBuyout(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,SettlementCompleteState last)
    {
        const string item="Repeatable_Food";
        if(!BoundRepeatableHead(cmd,ticket,before,after,first,last,item))return "";
        var a=before.Meta;var b=after.Meta;
        var head=first.ConstructionQueue[0];
        var proof=ticket.ObservedBuyout!;
        if(first.LiveMeasures?.ExactYields?.FoodProduced is not decimal food0 ||
            last.LiveMeasures?.ExactYields?.FoodProduced is not decimal food1 ||
            first.LiveMeasures.Growth is not {Net:{} net0,Stock:{} stock0} ||
            last.LiveMeasures.Growth is not {Net:{} net1,Stock:{} stock1} ||
            before.Economy.FixedPointScale is not int scale || scale<=0 || food0<0 || food1<0)return "";
        // A missing, saturated or non-representable reading never becomes zero.
        bool Valid(decimal x)=>x>int.MinValue/(decimal)scale && x<int.MaxValue/(decimal)scale &&
            decimal.Truncate(x*scale)==x*scale;
        if(!Valid(food0) || !Valid(food1) || !Valid(net0) || !Valid(net1) || !Valid(stock0) || !Valid(stock1))return "";
        if(first.ActiveStatuses is {Count:1} && (a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
            proof.ActionId!=cmd.ActionId || proof.ConstructionId==0 ||
            food1<=food0 || net1<=net0 || stock1!=stock0 ||
            first.LiveMeasures.ExactYields.Population is not decimal pop || pop<0 || pop!=decimal.Truncate(pop) ||
            last.LiveMeasures.ExactYields.Population!=pop ||
            !BuyoutPaymentGuard.Settled(before.Economy.MoneyStockExact,after.Economy.MoneyStockExact,proof.MoneyPaidExact) ||
            before.Economy.InfluenceStockExact is not decimal influence || after.Economy.InfluenceStockExact!=influence ||
            !BalanceReading.Consistent(before.Economy.InfluenceStock,influence,before.Economy.InfluenceStockRaw,scale) ||
            !BalanceReading.Consistent(after.Economy.InfluenceStock,influence,after.Economy.InfluenceStockRaw,scale)))return "";
        static string N(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        if(FoodPurchaseStatus(first.ActiveStatuses,last.ActiveStatuses,b.Turn) is not {} status)
        {
            // Two independent visible status readings. No status instance ID is available.
            if(!ScienceThenFoodReadings(ticket,before,after,first,last))return "";
            var old=first.ActiveStatuses[0];var now=last.ActiveStatuses[0];
            string ids=FormattableString.Invariant($"\nCity {first.SettlementGuid} | Bought [0] constructionId={proof.ConstructionId} | Current [0] constructionId={last.ConstructionQueue[0].ConstructionId}");
            string prior=FormattableString.Invariant($"F{a.SandboxFrame} O{a.SeatObservationSequence} {old.DefinitionName} running (applied T{old.TurnWhenApplied}, {old.RemainingTurns}/{old.InitialDuration} turns left)");
            string later=FormattableString.Invariant($"F{b.SandboxFrame} O{b.SeatObservationSequence} {now.DefinitionName} running (applied T{now.TurnWhenApplied}, {now.RemainingTurns}/{now.InitialDuration} turns left)");
            string detail=$"{ids} | {prior} | {later} | Food output {N(food0)} -> {N(food1)} | Food net/t {N(net0)} -> {N(net1)} | "+
                $"Growth stock {N(stock0)} -> {N(stock1)}. These readings do not establish cause or expiry.";
            return detail.Length<=400?detail:"";
        }
        string current=last.ConstructionQueue.Count==0?"Queue now empty":
            $"Current [0] constructionId={last.ConstructionQueue[0].ConstructionId}"+
            (last.ConstructionQueue[0].Category=="EmpireWideConstructionParticipation"?" (shared project)":"");
        return $"\nCity {first.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame} | Bought [0] {item} (constructionId={head.ConstructionId}) | "+
            $"{current} | Food output {N(food0)} -> {N(food1)} | Net growth {N(net0)} -> {N(net1)}/t | Growth stock {N(stock0)} -> {N(stock1)}. "+
            $"At F{b.SandboxFrame} {status.DefinitionName} is running (applied T{status.TurnWhenApplied}, "+
            $"{status.RemainingTurns} of {status.InitialDuration} turns left). Other events may affect these readings.";
    }

    // Used only after the paid queue head, surviving rows and exact food deltas passed.
    private static bool ScienceThenFoodReadings(GameActionResultDto ticket,EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,SettlementCompleteState first,SettlementCompleteState last)
    {
        var a=before.Meta;var b=after.Meta;
        if(first.ActiveStatuses is not [{DefinitionName:"Status_City_RepeatableScience",
               CategoryName:"StatusCategory_City_RepeatableScience",State:"Running",InitialDuration:>1 and <int.MaxValue} old] ||
           last.ActiveStatuses is not [{DefinitionName:"Status_City_RepeatableFood",
               CategoryName:"StatusCategory_City_RepeatableFood",State:"Running"} now] ||
           a.Turn<2 || old.TurnWhenApplied!=a.Turn-1 || now.TurnWhenApplied!=b.Turn ||
           now.InitialDuration!=old.InitialDuration || old.RemainingTurns!=old.InitialDuration ||
           now.RemainingTurns!=now.InitialDuration || a.BridgeVersion!="0.6.20" || a.EmpireGuid is not >0 ||
           a.EmpireGuid!=b.EmpireGuid || a.IsReady!=false || b.IsReady!=false ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           ticket.ValidationStatus!=null || ticket.ValidationFrame!=null || ticket.ValidationReadings!=null ||
           !first.IsAbleToProduce || !last.IsAbleToProduce || !SiteObservation(before,first) || !SiteObservation(after,last) ||
           !EditableQueueToolHandler.ConstructionLocations(before,after,first.SettlementGuid) ||
           last.ConstructionQueue is not [{Category:"ExtensionDistrict",TargetTileIndex:>=0},..] ||
           first.ConstructionQueue.Any(q=>string.IsNullOrWhiteSpace(q.Category) || q.Category=="EmpireWideConstructionParticipation") ||
           !ValidBuyoutWallet(before.Economy) || !ValidBuyoutWallet(after.Economy))return false;
        static bool Mirrors(SettlementCompleteState city)
        {
            var y=city.LiveMeasures.ExactYields;var g=city.LiveMeasures.Growth;
            return y.FoodProduced is decimal food && city.FoodProduced==(float)food && city.Yields?.Food==(float)food &&
                y.Population is decimal pop && pop<=16777215 && city.Population==(float)pop &&
                g.Net is decimal net && city.GrowthNet==(float)net && g.Stock is decimal stock && stock>=0 &&
                city.GrowthStock==(float)stock;
        }
        return Mirrors(first) && Mirrors(last);
    }
}
