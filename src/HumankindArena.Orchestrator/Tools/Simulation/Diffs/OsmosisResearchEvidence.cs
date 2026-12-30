using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A completed count can change for many reasons. Only attribute a
    // matching movement of science to an already closed offer if the
    // original queue, balances, costs and every remaining row reconcile.
    internal static string OsmosisResearchEvidence(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(!BoundNativeChange(command,ticket,"OrderDiscardCulturalOsmosisEvent",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            command.ActionType!="resolve_osmosis_event" || command.Parameters.GetValueOrDefault("decision")!="discard" ||
            command.Parameters.Count!=2 || before.Meta.SeatObservationSequence<=0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            !PlayerEventIdentity.Scoped(before) || !PlayerEventIdentity.Scoped(after) ||
            !EventCleared(command,ticket,before,after))return "";
        string? id=command.Parameters.GetValueOrDefault("playerEventId");
        var rows=before.CultureAndCivics.ActiveOsmosisEvents;
        var pending=after.CultureAndCivics.ActiveOsmosisEvents;
        if(!before.Meta.IsAlive || !after.Meta.IsAlive || rows.Count!=pending.Count+1 ||
            !rows.Where(x=>x.PlayerEventId!=id).Select(x=>x.PlayerEventId).Order(StringComparer.Ordinal)
                .SequenceEqual(pending.Select(x=>x.PlayerEventId).Order(StringComparer.Ordinal)) ||
            rows.SingleOrDefault(x=>x.PlayerEventId==id) is not {OsmosisType:"TechnologyForSale",
            DiscardOrderValid:true,DiscardFailureFlags:"None",IsChoice:true} offer || offer.PlayerEventId!=id ||
            offer.Receiver!=before.Meta.EmpireIndex || offer.SettlementGuid==0 || !string.IsNullOrEmpty(offer.CivicChoiceName) ||
            !ScienceQuoteValue(offer.DiscardScienceBoost,offer.DiscardScienceBoostExact,out decimal grant) || grant<=0 ||
            !ScienceQuoteValue(offer.DiscardInfluenceCost,offer.DiscardInfluenceCostExact,out decimal cost))return "";
        var a=before.Technology;var b=after.Technology;
        if(!ScienceOfferFrame(before,out var left) || !ScienceOfferFrame(after,out var right) || before.Economy.FixedPointScale!=after.Economy.FixedPointScale ||
            before.Economy.MoneyStockExact!=after.Economy.MoneyStockExact ||
            before.Economy.InfluenceStockExact-after.Economy.InfluenceStockExact!=cost ||
            offer.TerritoryIndex<0 || before.Settlements?.Count(s=>s?.SettlementGuid==offer.SettlementGuid && s.MainTerritoryIndex==offer.TerritoryIndex)!=1 ||
            after.Settlements?.Count(s=>s?.SettlementGuid==offer.SettlementGuid && s.MainTerritoryIndex==offer.TerritoryIndex)!=1 ||
            string.IsNullOrWhiteSpace(offer.ItemName) || !left.ContainsKey(offer.ItemName) || !left.Keys.Order().SequenceEqual(right.Keys.Order()) ||
            a.ResearchStockExact is not decimal prior || b.ResearchStockExact is not decimal stock || stock>grant+prior ||
            prior>0 && (a.Queue.Count!=0 || b.Queue.Count!=0 || stock-prior!=grant ||
                !UnallocatedGrant(before,after,left,right)) ||
            b.Queue.Count>0 && stock!=0 || a.Queue.Count<b.Queue.Count ||
            !a.Queue.Skip(a.Queue.Count-b.Queue.Count).Select(q=>q.DefinitionName).SequenceEqual(b.Queue.Select(q=>q.DefinitionName)))return "";
        int retired=a.Queue.Count-b.Queue.Count;
        var done=a.Queue.Take(retired).Select(q=>q.DefinitionName).ToHashSet(StringComparer.Ordinal);
        if(b.CompletedCount-a.CompletedCount!=retired || left.Any(pair=>
            (pair.Value.State=="Completed" || done.Contains(pair.Key))!=(right[pair.Key].State=="Completed")))return "";
        decimal total=stock-prior;
        var steps=new List<string>();
        string N(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
        for(int i=0;i<a.Queue.Count;i++){
            var source=a.Queue[i];string name=source.DefinitionName;
            var node=right[name];
            if(!ScienceQuoteValue(node.InvestedScience,node.InvestedScienceExact,out var to) || source.CostExact!=node.CostExact ||
                !ScienceQuoteValue(node.Cost,node.CostExact,out var limit) || to>limit ||
                source.InvestedScienceExact is not decimal from || from>to ||
                i<retired && (node.IsInQueue!=false || to!=limit) || i>retired && from!=to)return "";
            if(to==from)continue;
            decimal spent=to-from;
            total+=spent;
            var entry=i<retired?" completed":"";
            steps.Add($"{name} +{N(spent)} ({N(from)} -> {N(to)}/{N(limit)}{entry})");
        }
        if(total!=grant || steps.Count>12)return "";
        string applied=steps.Count==0?"none":string.Join(", ",steps);
        return $" Discard quote +{N(grant)} Science matches the observed research change. Queue allocations [{applied}]. "+
            $"Unspent Science {N(prior)} -> {N(stock)}.";
    }

    // Empty queues can carry an existing balance. Reconcile the grant
    // against both balances and require no spending or completion elsewhere.
    private static bool UnallocatedGrant(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
        Dictionary<string,TechnologyNodeDto> left,Dictionary<string,TechnologyNodeDto> right)
    {
        if(a.Meta.CapturedAtUtc>=b.Meta.CapturedAtUtc || a.Technology.QueueConstraints is not {Count:0} ||
            b.Technology.QueueConstraints is not {Count:0} ||
            left.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=left.Count)return false;
        foreach(var (name,old) in left)
        {
            if(!right.TryGetValue(name,out var now) || old.IsInQueue!=false || now.IsInQueue!=false ||
                old.EraIndex!=now.EraIndex || string.IsNullOrEmpty(old.State) || old.State!=now.State ||
                !ScienceQuoteValue(old.Cost,old.CostExact,out var price) ||
                !ScienceQuoteValue(now.Cost,now.CostExact,out var result) || price!=result ||
                !ScienceQuoteValue(old.InvestedScience,old.InvestedScienceExact,out var from) ||
                !ScienceQuoteValue(now.InvestedScience,now.InvestedScienceExact,out var to) || from!=to)return false;
        }
        return true;
    }

    private static bool ScienceQuoteValue(float? mirror,decimal? exact,out decimal value)
    {
        if (exact is not decimal observed || observed is <0 or >=int.MaxValue ||
            mirror is not float approximate || !float.IsFinite(approximate) || approximate!=(float)observed)
        {
            value=default;
            return false;
        }
        value=observed;
        return true;
    }

    private static bool ScienceOfferFrame(EmpireCompleteHumanView v,out Dictionary<string,TechnologyNodeDto> nodes)
    {
        nodes=new(StringComparer.Ordinal);
        if(v.Technology is not {QueueObserved:true,QueueSource:ResearchVisibility.Department} t ||
            t.ResearchStockSource!="Simulation.TechnologyQueue.CurrentResourceStock" ||
            !ScienceQuoteValue(t.CurrentResearchStock,t.ResearchStockExact,out _) || !ResearchQueueTiming.Observed(v) ||
            t.AllTechnologies is not {Count:>0} || t.Queue==null || v.Economy is not {} e || e.FixedPointScale is not >0 ||
            e.MoneyStockExact==null || e.InfluenceStockExact==null ||
            !BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) ||
            !BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale))return false;
        foreach(var node in t.AllTechnologies){
            if(string.IsNullOrEmpty(node?.DefinitionName) || !nodes.TryAdd(node.DefinitionName,node))return false;
        }
        if(nodes.Values.Count(n=>n.State=="Completed")!=t.CompletedCount)return false;
        var unique=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<t.Queue.Count;i++){
            var q=t.Queue[i];
            if(q==null || q.QueueIndex!=i || q.DefinitionName is not {Length:>0 and <=100} key ||
                key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') || !unique.Add(key) || !nodes.TryGetValue(key,out var n) ||
                n.IsInQueue!=true || n.EraIndex!=q.EraIndex || n.State is not ("Available" or "LockedByTechnology" or "LockedByEra") ||
                !ScienceQuoteValue(q.Cost,q.CostExact,out decimal cost) || !ScienceQuoteValue(q.InvestedScience,q.InvestedScienceExact,out decimal used) ||
                cost<=used || n.CostExact!=cost || n.InvestedScienceExact!=used ||
                !ScienceQuoteValue(n.Cost,n.CostExact,out _) || !ScienceQuoteValue(n.InvestedScience,n.InvestedScienceExact,out _))return false;
        }
        return nodes.Values.Count(n=>n.IsInQueue==true)==unique.Count;
    }
}
