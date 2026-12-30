using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial record ToolProcessOutcome
{
    // Produced only while the handler still has the ordered plan and dispatch count.
    internal PriorQueueRow[]? UnsubmittedSites {get;init;}
}

public sealed partial class EditableQueueToolHandler
{
    internal static PriorQueueRow[]? MissingSites(QueuePlan plan,EmpireCompleteHumanView view,
        string code,int step,int attempts,int applied)
    {
        if(code!="PlacementUnverified" || plan.Research || plan.Operation!="add" || plan.City==0 ||
           applied<1 || attempts!=applied || step!=attempts+1 || plan.Orders.Count<step ||
           plan.Orders.Count>8 || view?.Meta is not {WorldWidth:>0,WorldHeight:>0} meta ||
           !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return null;
        var items=new List<PriorQueueRow>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<plan.Orders.Count;i++){
            var cmd=plan.Orders[i];
            if(cmd==null || cmd.ActionType!="enqueue_construction" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
                !seen.Add(cmd.ActionId) || cmd.Parameters is not {} p ||
                p.GetValueOrDefault("settlementGuid")!=plan.City.ToString(CultureInfo.InvariantCulture) ||
                p.GetValueOrDefault("atTop")!="false" || p.GetValueOrDefault("constructibleName") is not {} name ||
                !PriorQueueRow.Identifier(name))return null;
            if(i<attempts)continue;
            if(!p.TryGetValue("tileIndex",out string? tile)){
                if(i==attempts)return null;
                items.Add(new(i+1,name));continue;
            }
            if(!int.TryParse(tile,NumberStyles.None,CultureInfo.InvariantCulture,out int cell) ||
                cell/meta.WorldWidth>=meta.WorldHeight)return null;
            items.Add(new(i+1,name,cell%meta.WorldWidth,cell/meta.WorldWidth));
        }
        return items.ToArray();
    }
}
