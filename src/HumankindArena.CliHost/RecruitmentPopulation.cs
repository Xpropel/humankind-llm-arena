using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A reader for the city's population component of a new unit order.
// It has no authority to enable, reject, reorder or submit a construction.
public static class RecruitmentPopulation
{
    private sealed record Stock(int Total,int Held,int? Invested)
    {
        internal int Uncommitted=>Total-Held;
    }

    private static Stock? Read(EmpireCompleteHumanView? v,SettlementCompleteState c)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.BridgeVersion!="0.6.20" || v.UnavailableSections is not {Count:0} ||
            c is not {Status:"City",SettlementGuid:>0,LiveMeasures:{} live,QueuedPopulation:int queued} ||
            v.Settlements==null || !v.Settlements.Contains(c) || v.Settlements.Count(x=>x?.SettlementGuid==c.SettlementGuid)!=1 ||
            c.ConstructionQueue==null || c.ObservedConstructionQueueLength!=c.ConstructionQueue.Count ||
            c.ConstructionQueue.Where((x,i)=>x==null || x.QueueIndex!=i || x.ConstructionId==0).Any() ||
            c.ConstructionQueue.Select(x=>x.ConstructionId).Distinct().Count()!=c.ConstructionQueue.Count ||
            live.ExactYields?.Population is not decimal n || n<0 || n>=int.MaxValue || decimal.Truncate(n)!=n ||
            c.Population is not float reported || reported!=(float)n ||
            queued<0 || queued>n || live.QueuedPopulation is not float mirror || mirror!=queued ||
            (queued>0 && c.ConstructionQueue.Count==0))return null;
        int? invested=live.InvestedPopulation is float used && float.IsFinite(used) && used>=0 && used<int.MaxValue &&
            MathF.Truncate(used)==used?(int)used:null;
        return new((int)n,queued,invested);
    }

    public static void Append(StringBuilder sb,EmpireCompleteHumanView? v,SettlementCompleteState city)
    {
        if(Read(v,city) is not {} stock)return;
        string invested=stock.Invested is int n && n>0?$" Already invested {n} is separate.":"";
        sb.AppendLine($"- Population for new recruitment F{v!.Meta.SandboxFrame} | {stock.Total} current - {stock.Held} reserved by queue = {stock.Uncommitted} unreserved.{invested} "+
            "Each accepted item can reserve population before the next check. A queued item's start quote applies only to that item.");
    }

    internal static string Unit(EmpireCompleteHumanView v,SettlementCompleteState city,AvailableConstructionDto item)
    {
        if(item is not {Category:"Unit",IsAvailable:true} || city?.AvailableConstructions==null ||
            !city.AvailableConstructions.Contains(item) || string.IsNullOrWhiteSpace(item.DefinitionName) ||
            city.AvailableConstructions.Count(x=>x?.DefinitionName==item.DefinitionName && x.ProviderEmpireIndex==item.ProviderEmpireIndex)!=1 ||
            Read(v,city) is not {} count)return "";
        bool unavailable=CatalogBuyoutInputs.HasFailureFlag(item,"NotEnoughPopulation");
        string flag=unavailable?" [New recruitment blocked by NotEnoughPopulation]":"";
        if(item.PopulationInstantExact is not decimal cost || cost<=0 || cost>=int.MaxValue ||
            item.PopulationInstantCost is not float old || old!=(float)cost)return flag;
        string amount=cost.ToString("G29",CultureInfo.InvariantCulture);
        if(cost>count.Uncommitted)
            return flag+$" [Needs {amount} Pop, {count.Uncommitted} unreserved]";
        if(unavailable)return flag;
        if(item.FullFailureFlags=="None" && item.FailureFlags=="None" && cost==count.Uncommitted)
            return " [One would use all unreserved population]";
        return "";
    }
}