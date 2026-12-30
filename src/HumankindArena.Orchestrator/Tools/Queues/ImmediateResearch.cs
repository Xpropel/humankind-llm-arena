using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // A funded technology can finish without leaving a row. Only accept
    // this path for an empty, authoritative queue on both sides of the
    // actual enqueue ticket. A count delta by itself cannot identify it.
    internal static string? ImmediateResearch(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd, GameActionResultDto receipt)
    {
        if (cmd is not {ActionType:"enqueue_technology",Parameters:{Count:2} p} ||
            !p.TryGetValue("technologyName",out var name) || string.IsNullOrWhiteSpace(name) || name.Length>100 ||
            name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            !p.TryGetValue("atTop",out var atTop) || atTop is not ("false" or "true") ||
            receipt is not {Succeeded:true,IsTimeout:false,ActionType:"enqueue_technology",OrderType:"OrderEnqueueTechnology",
                OrderResponse:"Valid",PostOrderResponse:"Valid",PostOrderResponseValue:1} || receipt.ActionId!=cmd.ActionId ||
            !string.IsNullOrEmpty(receipt.FailureCode) || receipt.EngineFailureFlags is {Count:>0} ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.BridgeVersion!="0.6.20" ||
            after.Meta.BridgeVersion!=before.Meta.BridgeVersion || before.Meta.Turn<1 ||
            !QueueObservationClock.Ready(before,cmd) || !QueueObservationClock.Ready(after,cmd) ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
            after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc)return null;

        static bool Department(EmpireCompleteHumanView v)
        {
            if (v.Technology is not {QueueObserved:true,Queue:{Count:0},QueueConstraints:{Count:0},
                QueueSource:ResearchVisibility.Department,AllTechnologies:{Count:>0} all,ResearchStockExact:>=0,CompletedCount:>=0} t ||
                t.ResearchStockSource!=ResearchVisibility.Department+".CurrentResourceStock" ||
                t.QueueViewerEmpireIndex!=v.Meta.EmpireIndex || t.ResearchStockExact>=int.MaxValue ||
                t.CurrentResearchStock!=(float?)t.ResearchStockExact ||
                all.Any(x=>x==null || string.IsNullOrWhiteSpace(x.DefinitionName) || x.IsInQueue!=false ||
                    x.InvestedScienceExact is null or <0 or >=int.MaxValue || x.InvestedScience!=(float?)x.InvestedScienceExact) ||
                all.Select(x=>x.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=all.Count ||
                all.Count(x=>x.State=="Completed")!=t.CompletedCount)return false;
            return ResearchObservation(v);
        }
        if(!Department(before) || !Department(after))return null;
        var a=before.Technology;var b=after.Technology;
        if(a.CompletedCount+1!=b.CompletedCount || a.AllTechnologies.Count!=b.AllTechnologies.Count ||
           a.ResearchStockExact is not decimal available || b.ResearchStockExact is not decimal remaining)return null;
        var index=b.AllTechnologies.ToDictionary(x=>x.DefinitionName,StringComparer.Ordinal);
        foreach(var entry in a.AllTechnologies)
        {
            if(!index.TryGetValue(entry.DefinitionName,out var z) || z.EraIndex!=entry.EraIndex)return null;
            if(entry.DefinitionName==name)continue;
            // Completion may unlock other definitions. Those unlocks do
            // not authorize another completion or consume a second balance.
            if((entry.State=="Completed")!=(z.State=="Completed") ||
               entry.InvestedScienceExact!=z.InvestedScienceExact)return null;
        }
        if(a.AllTechnologies.SingleOrDefault(x=>x.DefinitionName==name) is not
             {State:"Available",InvestedScienceExact:decimal invested,CostExact:decimal price} t ||
           !index.TryGetValue(name,out var last) || last.State!="Completed" || price<=0 || price>=int.MaxValue ||
           t.Cost!=(float)price || last.Cost!=(float)price || t.ResearchCost!=(float)price || last.ResearchCost!=(float)price ||
           invested<0 || invested>=price || last.CostExact!=price ||
           t.ResearchCostExact!=price || last.ResearchCostExact!=price ||
           last.InvestedScienceExact!=price || available<price-invested || remaining!=available-(price-invested))return null;
        return FormattableString.Invariant($"Completed {name} immediately. Science stock {available:G29} -> {remaining:G29}, spent {price-invested:G29}. Progress {invested:G29} -> {price:G29}/{price:G29}. Completed technologies {a.CompletedCount} -> {b.CompletedCount}. No queue row remains.");
    }
}
