using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Only the operator plan can select a delivered pin by a known battle on
    // an isolated copy. The player tool still accepts exactly one live reportId.
    internal ulong? SelectedBattlePin()
    {
        const string prefix="battleResult:";
        if(Tool!="acknowledge_report" || Args?.Count!=1 ||
            !Args.TryGetValue("reportId",out var id) || id?.StartsWith(prefix,StringComparison.Ordinal)!=true ||
            !ulong.TryParse(id[prefix.Length..],NumberStyles.None,CultureInfo.InvariantCulture,out var battle) ||
            battle==0 || id!=prefix+battle.ToString(CultureInfo.InvariantCulture))return null;
        return battle;
    }

    private bool HeldBattlePin(ScenarioPlan? plan,int? held)
    {
        if(!held.HasValue || plan==null || plan.TargetTurn!=held || plan.Players!=null || plan.NewGame!=null ||
            plan.SourceTurn!=held || plan.SourceSha256 is not {Length:64} || !plan.SourceSha256.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(plan.SourceFile) || plan.BeforeHandoff.Count!=0 ||
            plan.AtHandoff.Count(step=>ReferenceEquals(step,this))!=1 || SelectedBattlePin() is not ulong id)return false;
        return plan.AtHandoff.Count(step=>step.Seat==Seat && step.SelectedBattlePin()==id)==1;
    }

    // Re-read the original recipient only. A final result notification can
    // arrive after the command was acknowledged and presentation continued.
    internal bool WaitingForPin(EmpireCompleteHumanView first,EmpireCompleteHumanView v)
    {
        if (SelectedBattlePin() is not ulong battle || !PlayerViewBoundary.SameFrameScope(first,v) ||
            first.Meta.BridgeVersion!=v.Meta.BridgeVersion || first.Meta.SandboxFrame>v.Meta.SandboxFrame ||
            v.Meta.EmpireIndex!=Seat || !v.Meta.IsAlive || v.Meta.WorldSeed.HasValue ||
            v.UnavailableSections?.Count!=0 || !BattlePin.Ready(v.EventsAndNotifications))
            throw new InvalidDataException("Battle report scope changed. No order sent.");
        string key=battle.ToString(CultureInfo.InvariantCulture);
        return !v.EventsAndNotifications.RecentNotifications.Any(n=>
            n.DataType=="BattleAftermathNotificationData" && n.Fields?.GetValueOrDefault("BattleGUID")==key);
    }

    private async Task<EmpireCompleteHumanView> WaitForReportAsync(EmpireCompleteHumanView first,
        BridgeApiClient bridge,CancellationToken ct)
    {
        var now=first;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while (WaitingForPin(first,now) && clock.Elapsed<TimeSpan.FromSeconds(8))
        {
            await Task.Delay(250,ct);
            var next=await bridge.GetEmpireHumanViewAsync(Seat,true,true,ct);
            if(next==null || next.Meta.SandboxFrame<now.Meta.SandboxFrame)
                throw new InvalidDataException("Result observation is stale. No order sent.");
            PlayerViewBoundary.Check(next,Seat,first.Meta.GameId,first.Meta.Turn);
            now=next;
        }
        return now;
    }

    internal Dictionary<string,string> BoundReportInput(EmpireCompleteHumanView view)
    {
        if(SelectedBattlePin() is not ulong id || view.Meta.EmpireIndex!=Seat || !view.Meta.IsAlive ||
            view.UnavailableSections?.Count!=0 || string.IsNullOrEmpty(view.Meta.LoadId) ||
            string.IsNullOrEmpty(view.Meta.GameId) || view.Meta.WorldSeed.HasValue ||
            (Turn!=-1 && Turn!=view.Meta.Turn) || PlayerMissionReports.Pending(view).Where(x=>
                x.Action==BattlePin.Action && x.ResultBattleGuid==id).Take(2).ToArray() is not [var pin])
            throw new InvalidDataException("No single current result pin for the specified battle and seat. No order sent.");
        return new(){{"reportId",pin.ReportId}};
    }
    internal bool VerifiedBattlePin(EmpireCompleteHumanView view,ToolProcessOutcome result,string call)
    {
        if(result.AuditedActions.Count!=1 || !result.Succeeded || result.ErrorCode=="PendingOrUnverified" ||
            !PlayerViewBoundary.SameFrameScope(view,result.UpdatedView))return false;
        var (cmd,ticket)=result.AuditedActions[0];
        return cmd.ActionType==BattlePin.Action && cmd.ActionId==call && ticket.ActionType==cmd.ActionType &&
            ticket.ActionId==call && ticket.OrderType=="OrderChangeNotificationStatus" && ticket.Succeeded && !ticket.IsTimeout &&
            ticket.OrderResponse=="Valid" && ticket.PostOrderResponse=="Valid" &&
            ticket.OutcomeKind==OrderOutcomeKind.Applied && cmd.Parameters.Count==1 &&
            cmd.Parameters.TryGetValue("reportId",out var input) && input==BoundReportInput(view)["reportId"] &&
            BattlePin.Dismissed(view,result.UpdatedView,input);
    }
}
