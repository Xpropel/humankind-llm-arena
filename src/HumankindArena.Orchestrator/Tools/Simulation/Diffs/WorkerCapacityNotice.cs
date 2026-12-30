using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // These are observations of a single job in a single city, never permissions for another order.
    private static bool WorkerCountsKnown(EmpireCompleteHumanView view,SettlementCompleteState city)
    {
        var m=view.Meta;
        return m.BridgeVersion=="0.6.20" && m.IsAlive && m.EmpireGuid>0 && m.EmpireIndex>=0 &&
            m.EmpireIndex<m.NumberOfMajorEmpires && m.Turn>0 && m.SandboxFrame>=0 &&
            m.SeatObservationSequence is >0 && m.CapturedAtUtc!=default && !m.WorldSeed.HasValue &&
            !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
            view.UnavailableSections is {Count:0} && city.Status=="City" && city.SettlementGuid>0 &&
            city.Workplaces is {Count:4} jobs && CityReadings.Workforce(jobs) is {} counts &&
            city.UiInputs?.AssignedPopulation==counts.Assigned &&
            jobs.All(j=>j.WorkplaceType is ("Food" or "Industry" or "Money" or "Science") &&
                j.AssignedPopulation<=j.MaxSlots);
    }

    // Preserve Changes, Workplaces and the final assignment-policy sentence verbatim.
    private static string FilledJobNote(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState old,
        SettlementCompleteState now,string from,string to,int count)
    {
        if(cmd.ActionType!="adjust_workplace_population" || cmd.Parameters.Count!=4 || count<=0 || from==to ||
           !BoundNativeChange(cmd,ticket,"OrderMoveWorkplacePopulation",before,after) ||
           ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
           !WorkerCountsKnown(before,old) || !WorkerCountsKnown(after,now) ||
           before.Meta.EmpireGuid!=after.Meta.EmpireGuid || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
           !(before.Meta.SeatObservationSequence<after.Meta.SeatObservationSequence) ||
           old.SettlementGuid!=now.SettlementGuid || old.TileIndex<0 || old.TileIndex!=now.TileIndex ||
           old.LiveMeasures?.ExactYields?.Population is not decimal pop || pop!=old.UiInputs?.AssignedPopulation ||
           now.LiveMeasures?.ExactYields?.Population!=pop || now.UiInputs?.AssignedPopulation!=pop ||
           old.LiveMeasures?.UnemployedPopulation!=0 || now.LiveMeasures?.UnemployedPopulation!=0)return "";
        foreach(var prior in old.Workplaces){
            var current=now.Workplaces.Single(x=>x.WorkplaceType==prior.WorkplaceType);
            int change=prior.WorkplaceType==from?-count:prior.WorkplaceType==to?count:0;
            if(prior.MaxSlots!=current.MaxSlots || (int)current.AssignedPopulation!.Value-
                (int)prior.AssignedPopulation!.Value!=change)return "";
        }
        var job=now.Workplaces.SingleOrDefault(x=>x.WorkplaceType==to);
        return job is {AssignedPopulation:float n, MaxSlots:float limit} && n>0 && n==limit
            ? FormattableString.Invariant($" {to} is full at F{after.Meta.SandboxFrame} ({n:0}/{limit:0}, Open=0).") : "";
    }

    // Only the pre-dispatch handler may say this. The generic validator can also run after a post.
    private static string WorkerStopNote(string tool,string code,ToolSessionContext ctx,string call,
        GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        if(tool!="city_workers" || code!="DestinationWorkplaceFull" || ctx.InputClosed || ctx.LastRefreshFailed ||
           ctx.NeedsFreshViewBeforeNextMutation || ctx.EmpireIndex!=view.Meta.EmpireIndex || ctx.Turn!=view.Meta.Turn ||
           string.IsNullOrWhiteSpace(call) || cmd.ActionId!=call || cmd.ActionType!="adjust_workplace_population" ||
           cmd.Parameters.Count!=4 || !ulong.TryParse(cmd.Parameters.GetValueOrDefault("settlementGuid"),
               NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           view.Settlements.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var city] ||
           !WorkerCountsKnown(view,city))return "";
        var to=cmd.Parameters.GetValueOrDefault("toWorkplace");
        var job=city.Workplaces.SingleOrDefault(x=>x.WorkplaceType==to);
        if(job==null || job.AssignedPopulation!=job.MaxSlots)return "";
        return FormattableString.Invariant($" No order sent. F{view.Meta.SandboxFrame} {to} Open=0. See view_panel(tab=\"cities\",targetId=\"{id}:workforce\").");
    }
}
