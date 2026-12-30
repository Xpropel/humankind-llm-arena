using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A completed allocation and a stale UI row can share the actor and cell.
    // Only the selected action on this seat can establish a start or a stop.
    private static (OrderOutcomeKind Outcome,string Feedback) RansackReceipt(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "The selected ransack has no matching result yet. Refresh your operations. Do not resubmit automatically.");
        var p=cmd.Parameters;
        if (!BoundNativeChange(cmd,ticket,"OrderRansack",before,after) ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var actor) ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
            !bool.TryParse(p.GetValueOrDefault("stop"),out var stop))return pending;
        return RansackChange(before,after,actor,tile,stop,false);
    }
}
