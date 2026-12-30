using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool ObservedInvestmentChange(int viewer,GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView a,EmpireCompleteHumanView b,MinorFactionRelationDto first,MinorFactionRelationDto last,
        bool money,int requested)
    {
        if(!ConsistentNativeResult(ticket) || !IdentifiedObservation(a) ||
            viewer<0 || viewer>=a.Meta.NumberOfMajorEmpires || a.Meta.EmpireIndex!=viewer ||
            !a.Meta.IsAlive || !b.Meta.IsAlive || a.Meta.Turn<1 || a.Meta.WorldSeed!=null || b.Meta.WorldSeed!=null ||
            a.Meta.NumberOfMajorEmpires!=b.Meta.NumberOfMajorEmpires ||
            first.MinorEmpireIndex<a.Meta.NumberOfMajorEmpires || last.MinorEmpireIndex!=first.MinorEmpireIndex ||
            a.Meta.SeatObservationSequence is not >0 || b.Meta.SeatObservationSequence is not >0 ||
            a.Meta.SeatObservationSequence>=b.Meta.SeatObservationSequence ||
            a.Meta.CapturedAtUtc==default || a.Meta.CapturedAtUtc>=b.Meta.CapturedAtUtc ||
            command.Parameters.Count!=3 || command.Parameters["minorEmpireIndex"]!=first.MinorEmpireIndex.ToString(CultureInfo.InvariantCulture) ||
            command.Parameters["currency"]!=(money?"Money":"Influence") ||
            command.Parameters["investment"]!=(requested switch{0=>"None",1=>"Low",2=>"Medium",3=>"High",_=>""}))return false;
        static bool Valid(int? tier,int? since,int turn)=>tier==0?since==null:
            tier is >0 and <=3 && since is >=0 && since<=turn;
        foreach(var row in new[]{first,last})
            if(!Valid(row.MoneyInvestmentLevel,row.MoneyInvestmentTurnBegin,a.Meta.Turn) ||
                !Valid(row.InfluenceInvestmentLevel,row.InfluenceInvestmentTurnBegin,a.Meta.Turn) ||
                row.MyPatronageNetExact is null || !BalanceReading.Consistent(row.MyPatronageNet,row.MyPatronageNetExact))return false;
        int? began=money?last.MoneyInvestmentTurnBegin:last.InfluenceInvestmentTurnBegin;
        if(requested>0 && began!=a.Meta.Turn)return false;
        return money
            ? first.InfluenceInvestmentLevel==last.InfluenceInvestmentLevel &&
                first.InfluenceInvestmentTurnBegin==last.InfluenceInvestmentTurnBegin
            : first.MoneyInvestmentLevel==last.MoneyInvestmentLevel &&
                first.MoneyInvestmentTurnBegin==last.MoneyInvestmentTurnBegin;
    }

    // Investment level and applied relationship tier are independent. Report
    // treasury changes only as observations, never as an instant charge.
    private static string InvestmentContext(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MinorFactionRelationDto prior,MinorFactionRelationDto current,bool money)
    {
        var a=before.Economy;var b=after.Economy;
        if(a?.FixedPointScale is not >0 || b?.FixedPointScale!=a.FixedPointScale ||
            prior.PatronageLevelApplied is not (>=0 and <int.MaxValue) ||
            current.PatronageLevelApplied is not (>=0 and <int.MaxValue))return "";
        string currency=money?"Money":"Influence";
        static string N(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
        int scale=a.FixedPointScale.Value;
        bool Exact(decimal d)=>d>int.MinValue/(decimal)scale && d<int.MaxValue/(decimal)scale &&
            decimal.Truncate(d*scale)==d*scale;
        decimal? Price(MinorFactionRelationDto r,int? tier)
        {
            if(tier==0)return 0;
            var target=tier switch{1=>"Low",2=>"Medium",3=>"High",_=>""};
            if(target=="" || r.InvestmentTiers?.Where(x=>x?.Currency==currency && x.Tier==target).ToArray() is not [var price] ||
                price.CostExact is not >0 || !Exact(price.CostExact.Value) ||
                !BalanceReading.Consistent(price.Cost,price.CostExact))return null;
            float? display=(money,tier) switch{
                (true,1)=>r.LowMoneyPatronageCost,(true,2)=>r.MediumMoneyPatronageCost,(true,3)=>r.HighMoneyPatronageCost,
                (false,1)=>r.LowInfluencePatronageCost,(false,2)=>r.MediumInfluencePatronageCost,(false,3)=>r.HighInfluencePatronageCost,
                _=>null};
            return BalanceReading.Consistent(display,price.CostExact)?price.CostExact:null;
        }
        bool Funds(EconomyAndResourcesState e,out decimal amount,out decimal rate)
        {
            amount=rate=0;
            var stock=money?e.MoneyStockExact:e.InfluenceStockExact;
            var income=money?e.MoneyNetExact:e.InfluenceNetExact;
            if(stock==null || income==null || !Exact(income.Value) ||
               !BalanceReading.Consistent(money?e.MoneyStock:e.InfluenceStock,stock,
                    money?e.MoneyStockRaw:e.InfluenceStockRaw,e.FixedPointScale) ||
               !BalanceReading.Consistent(money?e.MoneyNet:e.InfluenceNet,income))return false;
            rate=income.Value;amount=stock.Value;return true;
        }
        int? old=money?prior.MoneyInvestmentLevel:prior.InfluenceInvestmentLevel;
        int? level=money?current.MoneyInvestmentLevel:current.InfluenceInvestmentLevel;
        if(Price(prior,old) is not decimal from || Price(prior,level) is not decimal to ||
            Price(current,old)!=from || Price(current,level)!=to ||
            !Funds(a,out var start,out var left) || !Funds(b,out var end,out var right))return "";
        string timing=level==0?"stopped":FormattableString.Invariant($"active from T{after.Meta.Turn}");
        return FormattableString.Invariant($" {currency} investment {timing}. Cost per turn {N(from)} -> {N(to)}. Observed empire net {N(left)} -> {N(right)} per turn, stock {N(start)} -> {N(end)}. Applied patronage tier {prior.PatronageLevelApplied} -> {current.PatronageLevelApplied}.");
    }
}
