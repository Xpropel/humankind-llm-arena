using System.Diagnostics;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A mission result can arrive while the squadron is still marked busy. Wait
    // briefly for that same roster to settle. Never send an order from this loop.
    internal static bool ResolvingMission(EmpireCompleteHumanView v,ulong id) =>
        FieldOperationRules.Squadron(v,id) is {} s && (s.IsLockedByAirStrike==true ||
            s.Units.Any(u=>u.Operations?.FlightState=="OnMission"));

    internal static async Task<EmpireCompleteHumanView> ReadMissionReturnAsync(EmpireCompleteHumanView initial,
        ulong id,Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,CancellationToken ct,
        Action<EmpireCompleteHumanView>? observe=null,Func<bool>? awaitingReport=null)
    {
        var current=initial;
        observe?.Invoke(initial);
        var clock=Stopwatch.StartNew();
        // A full late-game UI animation took over eight wall seconds at the
        // reduced render rate. Identical interim frames are not a completion signal.
        while ((ResolvingMission(current,id) || awaitingReport?.Invoke()==true) && clock.Elapsed<TimeSpan.FromSeconds(12))
        {
            ct.ThrowIfCancellationRequested();
            var newer=await read(current,ct);
            if (!PlayerViewBoundary.SameFrameScope(initial,newer) || newer.Meta.BridgeVersion!=initial.Meta.BridgeVersion ||
                newer.Meta.SandboxFrame<current.Meta.SandboxFrame)
                throw new InvalidDataException("Selection changed during the mission refresh. No further order sent.");
            if (newer.UnavailableSections.Count!=0 || !newer.Map.HexTilesIncluded)break;
            current=newer;
            observe?.Invoke(current);
        }
        return current;
    }

    internal static async Task<EmpireCompleteHumanView> ReadAirMissionAsync(EmpireCompleteHumanView before,
        EmpireCompleteHumanView initial,GameActionCommandDto cmd,GameActionResultDto ticket,ulong id,
        Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,CancellationToken ct)
    {
        if (ticket.ObservedAirReport!=null || !BoundNativeTicket(cmd,ticket,"OrderCreateAirStrike") ||
            !PlayerViewBoundary.SameFrameScope(before,initial) || before.Meta.BridgeVersion!=initial.Meta.BridgeVersion ||
            before.Meta.SandboxFrame>initial.Meta.SandboxFrame || initial.UnavailableSections.Count!=0 ||
            before.UnavailableSections.Count!=0 || cmd.ActionType!="air_strike" || !ulong.TryParse(cmd.Parameters.GetValueOrDefault("squadronGuid"),out var actor) ||
            actor!=id)return initial;
        ObservedAirMission? observed=null;
        bool conflict=false;
        void Record(EmpireCompleteHumanView sample)
        {
            var receipt=NewAirMissionReport(before,sample,cmd,ticket,out bool ambiguous);
            if (ambiguous)conflict=true;
            if (receipt==null)return;
            if (observed!=null && observed.SourceReportId!=receipt.SourceReportId)conflict=true;
            observed??=receipt;
        }
        // A ticket can resolve before the first busy frame or before the final
        // notification reaches the viewer. Use the same bounded read budget.
        var latest=await ReadMissionReturnAsync(initial,id,read,ct,Record,()=>observed==null && !conflict);
        if (!conflict && MatchesAirReceipt(before,latest,cmd,ticket,observed))ticket.ObservedAirReport=observed;
        return latest;
    }

    private static string MissionReturnText(EmpireCompleteHumanView v,ulong id)
    {
        var now=FieldOperationRules.Squadron(v,id);
        if (now==null)return " This formation is no longer listed in your air panel.";
        if (ResolvingMission(v,id))return " Your formation is still busy. Check the current roster before a new selection.";
        if (now.OwnRosterVerified!=true || now.UnitCount!=now.Units.Count)
            return " The updated roster is not yet verified.";
        return $" Squadron {id} now lists {now.UnitCount} units [{string.Join(", ",now.Units.Select(u=>u.UnitGuid))}]. "+
            "Recheck readiness and the visible target before another mission.";
    }
}
