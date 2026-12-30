using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Globalization;

namespace HumankindArena.CliHost;

public static class BuyoutAsOf
{
    // A quoted balance assumes payment from the displayed stock. An earlier
    // conversation entry does not reserve funds for a subsequent order.
    public static bool Current(EmpireCompleteHumanView v) =>
        v?.Meta is {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m &&
        string.IsNullOrWhiteSpace(m.GameId)==false && string.IsNullOrWhiteSpace(m.LoadId)==false &&
        m.WorldSeed==null && v.UnavailableSections?.Count==0 &&
        ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20);

    private static bool Head(EmpireCompleteHumanView v,SettlementCompleteState city,QueuedConstructionDto q) =>
        Current(v) && city is {Status:"City",SettlementGuid:>0,ConstructionQueue:{Count:>0} line} &&
        q is {QueueIndex:0,ConstructionId:>0} && ReferenceEquals(q,line[0]) &&
        line.Count==city.ObservedConstructionQueueLength && line.All(x=>x!=null) &&
        line.Count(x=>x.QueueIndex==0 || x.ConstructionId==q.ConstructionId)==1 &&
        v.Settlements?.Where(c=>c?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is [var own] &&
        ReferenceEquals(own,city);

    public static string Stamp(EmpireCompleteHumanView v,SettlementCompleteState city,QueuedConstructionDto q)
    {
        if(!Head(v,city,q) || !BuyoutLedger.HasMoneyPrice(q,v) && !BuyoutLedger.HasInfluencePrice(q))return "";
        return FormattableString.Invariant($" [quote F{v.Meta.SandboxFrame}, constructionId={q.ConstructionId}, funds not reserved]");
    }

    // Prices for later rows are useful for planning but the order accepts
    // only the current row. The price can change after a move or new production.
    public static string QueueAvailability(EmpireCompleteHumanView? v,SettlementCompleteState city,QueuedConstructionDto q)
    {
        if(v==null || !Current(v) || city is not {Status:"City",ConstructionQueue:{Count:>0} rows} ||
            q is not {QueueIndex:>=0,ConstructionId:>0} || q.QueueIndex>=rows.Count ||
            !Head(v,city,rows[0]) || !ReferenceEquals(q,rows[q.QueueIndex]) ||
            rows.Count(x=>x.ConstructionId==q.ConstructionId || x.QueueIndex==q.QueueIndex)!=1 ||
            !BuyoutLedger.HasMoneyPrice(q,v) && !BuyoutLedger.HasInfluencePrice(q) && !BuyoutLedger.HasPopulationPrice(q))return "";
        if(q.QueueIndex!=0)
            return $" [F{v.Meta.SandboxFrame} quote only. Buyout requires index 0. Recheck if this becomes current.]";
        if(q.Presentation is not {MoneyAllowed:true,Frozen:false,FailureFlags:"None"} ui ||
            q.FailureFlags!="None" || BuyoutLedger.MoneyAmount(q) is not decimal cost || cost<0 || cost>=int.MaxValue ||
            q.BuyoutMoneyExact!=cost || q.BuyoutMoneyCost is float shown && shown!=(float)cost ||
            v.Economy is not {MoneyStockExact:{} funds,MoneyStockRaw:not null,FixedPointScale:>0} e ||
            !BalanceReading.Consistent(e.MoneyStock,funds,e.MoneyStockRaw,e.FixedPointScale) ||
            ui.MoneyAffordable!=(funds>=cost))return "";
        if(cost<=funds && BuyoutLedger.PendingPopulation(q))
            return FormattableString.Invariant($" [F{v.Meta.SandboxFrame} constructionId={q.ConstructionId}, stock {funds:G29} Money, initial population check blocked]");
        string delta=cost>funds ? FormattableString.Invariant($"short {cost-funds:G29} Money") :
            FormattableString.Invariant($"{funds-cost:G29} Money left if paid now");
        return FormattableString.Invariant($" [F{v.Meta.SandboxFrame} constructionId={q.ConstructionId}, stock {funds:G29} Money, {delta}]");
    }

    public static string Changed(EmpireCompleteHumanView v,decimal funds)
    {
        if(!Current(v) || v.Settlements==null || v.Settlements.Any(s=>s==null) || funds<0 ||
           v.Economy is not {FixedPointScale:>0,MoneyStockRaw:not null,MoneyStockExact:not null} economy ||
           economy.MoneyStockExact!=funds || !BalanceReading.Consistent(economy.MoneyStock,economy.MoneyStockExact,
               economy.MoneyStockRaw,economy.FixedPointScale))return "";
        static string N(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
        const int shownLimit=8;
        var rows=new List<string>(shownLimit);
        int omitted=0,withinFunds=0;
        foreach(var city in v.Settlements){
            if(city.IsAbleToProduce!=true || city.ConstructionQueue is not {Count:>0} queue ||
                queue[0] is not {Presentation:{Frozen:false,FailureFlags:"None",MoneyAllowed:true} ui,
                    FailureFlags:"None",BuyoutMoneyExact:>=0} q || !Head(v,city,q) ||
                BuyoutLedger.MoneyAmount(q) is not decimal amount || q.BuyoutMoneyExact!=amount ||
                amount>=int.MaxValue || (q.BuyoutMoneyCost is float shown && shown!=(float)amount) ||
                ui.MoneyAffordable!=(funds>=amount) ||
                CatalogBuyoutInputs.IsSharedParticipation(q))continue;
            if(rows.Count==shownLimit){
                omitted++;
                if(amount<=funds)withinFunds++;
                continue;
            }
            string side=amount<=funds?N(funds-amount)+" left":"short "+N(amount-funds);
            rows.Add(FormattableString.Invariant($"cityId={city.SettlementGuid} constructionId={q.ConstructionId} cost {N(amount)}, {side}"));
        }
        if(rows.Count==0)return "";
        string more=rows.Count<=3?"":FormattableString.Invariant($" | {rows.Count}/{rows.Count+omitted} estimates shown.");
        if(omitted>0)more+=FormattableString.Invariant($" {omitted} omitted ({withinFunds} within funds).");
        return FormattableString.Invariant($"- Buyout estimates F{v.Meta.SandboxFrame}, each from {N(funds)} Money | ")+
            string.Join(" | ",rows)+more;
    }
}
