using HumankindArena.CliHost;
using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only after checking the native population payment and both city counts.
    // Added items have no tile. A queue removal by itself cannot prove a new building.
    private static string PopulationInfrastructure(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState start,SettlementCompleteState end,OwnBuyoutCompletionDto proof,int left,int right)
    {
        var a=before.Meta;var b=after.Meta;string item=proof.DefinitionName;
        if(a.EmpireIndex<0 || a.EmpireIndex!=proof.ViewerEmpireIndex || a.Turn<=0 || a.Turn!=proof.Turn ||
            a.GameId!=proof.GameId || a.LoadId!=proof.LoadId || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
            a.WorldWidth<=0 || a.WorldHeight<=0 || a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            b.SeatObservationSequence<=a.SeatObservationSequence || proof.SettlementGuid==0 || proof.ConstructionId==0 ||
            start.Status!="City" || end.Status!="City" || start.SettlementGuid!=end.SettlementGuid ||
            start.TileIndex!=end.TileIndex || start.Column!=end.Column || start.Row!=end.Row ||
            start.Column<0 || start.Column>=a.WorldWidth || start.Row<0 || start.Row>=a.WorldHeight ||
            start.TileIndex!=(long)start.Row*a.WorldWidth+start.Column || item=="Infrastructure_")return "";
        static bool Staff(SettlementCompleteState s,int n)=>s.Workplaces is {Count:4} && s.UiInputs!=null &&
            CityReadings.Workforce(s.Workplaces) is {} counts && counts.Assigned==s.UiInputs.AssignedPopulation &&
            s.LiveMeasures?.UnemployedPopulation is {} idle && idle>=0 && idle==n-counts.Assigned &&
            s.Workplaces.All(w=>w.WorkplaceType is "Food" or "Industry" or "Science" or "Money" &&
                w.AssignedPopulation<=w.MaxSlots);
        static bool Inventory(SettlementCompleteState s)=>s.BuiltInfrastructuresObserved==true &&
            s.BuiltInfrastructures is {} rows && rows.All(x=>x!=null && !string.IsNullOrWhiteSpace(x.DefinitionName)) &&
            rows.Select(x=>x.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==rows.Count;
        if(!Staff(start,left) || !Staff(end,right) || !Inventory(start) || !Inventory(end))return "";
        var old=start.BuiltInfrastructures.Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
        if(old.Contains(item) || !old.Append(item).ToHashSet(StringComparer.Ordinal)
            .SetEquals(end.BuiltInfrastructures.Select(x=>x.DefinitionName)))return "";
        var q=start.ConstructionQueue;var tail=end.ConstructionQueue;
        if(q.Count!=tail.Count+1 || q.Count!=start.ObservedConstructionQueueLength || tail.Count!=end.ObservedConstructionQueueLength ||
            q.Any(x=>x.ConstructionId==0 || string.IsNullOrWhiteSpace(x.DefinitionName)) ||
            q.Select(x=>x.ConstructionId).Distinct().Count()!=q.Count ||
            q[0] is not {QueueIndex:0,TargetTileIndex:-1,TargetColumn:-1,TargetRow:-1,Category:"SettlementImprovement",
                FailureFlags:"None",Presentation:{PopulationAllowed:true,PopulationButtonVisible:true,
                PopulationAffordable:true,FailureFlags:"None",Frozen:false}} head ||
            head.DefinitionName!=item || head.ConstructionId!=proof.ConstructionId ||
            head.BuyoutPopulationExact!=proof.PopulationInvested || head.BuyoutPopulationCost!=proof.PopulationInvested ||
            tail.Any(x=>x.DefinitionName==item))return "";
        for(int i=0;i<tail.Count;i++){
            var p=q[i+1];var n=tail[i];
            if(p.QueueIndex!=i+1 || n.QueueIndex!=i || p.ConstructionId!=n.ConstructionId ||
                p.DefinitionName!=n.DefinitionName || p.Category!=n.Category || p.TargetTileIndex!=n.TargetTileIndex ||
                p.TargetColumn!=n.TargetColumn || p.TargetRow!=n.TargetRow)return "";
        }
        var jobs=new List<string>();
        foreach(var o in start.Workplaces){
            var fresh=end.Workplaces.Single(w=>w.WorkplaceType==o.WorkplaceType);
            if(o.AssignedPopulation!=fresh.AssignedPopulation)
                jobs.Add($"{o.WorkplaceType} {CityReadings.WorkplaceValue(o.AssignedPopulation)} -> {CityReadings.WorkplaceValue(fresh.AssignedPopulation)}");
        }
        string next=tail.Count==0?"empty":tail[0].ConstructionId.ToString(CultureInfo.InvariantCulture);
        string staffing=jobs.Count==0?"":" | Observed jobs "+string.Join(", ",jobs);
        return $"Added infrastructure {item} | Completed constructionId={proof.ConstructionId} | Queue {q.Count} -> {tail.Count} next={next}"+staffing;
    }
}
