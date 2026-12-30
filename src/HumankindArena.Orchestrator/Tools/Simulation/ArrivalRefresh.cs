using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? ArrivalOrder(string action) => action switch
    {
        "goto_and_cut_forest"=>"OrderGoToAndCutForest",
        "goto_and_use_settler_ability"=>"OrderGoToAndUseSettlerAbility",
        "goto_and_settle"=>"OrderGoToAndSettle",
        _=>null
    };

    // OrderGoToAnd* first commits a route. The native action is resolved in a
    // later update, sometimes after a frame showing arrival or unit consumption.
    // Observe only the submitting player's current turn. Never replay the order.
    internal static async Task<EmpireCompleteHumanView> ReadArrivalAsync(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,
        EmpireCompleteHumanView current,Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,
        Func<bool> turnAdvanced,CancellationToken ct)
    {
        if (ArrivalOrder(cmd.ActionType) is not string order || !BoundNativeTicket(cmd,ticket,order) ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) || before.UnavailableSections.Count!=0 ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            FieldIdentity.Army(before,id) is not {} original ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            tile<0 || tile>=(long)before.Meta.WorldWidth*before.Meta.WorldHeight)return current;

        int? lastTile=original.TileIndex;
        int? lastDestination=original.GoToDestinationTileIndex;
        var initial=before.Meta;
        var scope=(initial.GameId,initial.LoadId,initial.Turn,initial.EmpireIndex,initial.WorldWidth,
            initial.WorldHeight,initial.WorldWrap,initial.BridgeVersion,initial.SandboxFrame);
        int frame=initial.SandboxFrame;
        var total=Stopwatch.StartNew();
        var idle=Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            // Even the final poll must belong to the submitting player and
            // load. The input window can close during the awaited read.
            if (before.Meta is not {} m || (m.GameId,m.LoadId,m.Turn,m.EmpireIndex,m.WorldWidth,
                m.WorldHeight,m.WorldWrap,m.BridgeVersion,m.SandboxFrame)!=scope ||
                !PlayerViewBoundary.SameFrameScope(before,current) || current.Meta.BridgeVersion!=m.BridgeVersion ||
                current.Meta.SandboxFrame<frame)throw new InvalidDataException("Player, turn or frame changed during the arrival check.");
            if (turnAdvanced() || total.Elapsed>=TimeSpan.FromSeconds(45) || idle.Elapsed>=TimeSpan.FromSeconds(8))break;
            if (current.UnavailableSections.Count!=0 || !current.Map.HexTilesIncluded)break;
            if (current.Meta.SandboxFrame>frame)
            {
                frame=current.Meta.SandboxFrame;
                if (VerifySimulationStateDiffOutcome(before.Meta.EmpireIndex,cmd,ticket,before,current).Outcome!=
                    OrderOutcomeKind.PendingOrUnverified)break;
                var army=FieldIdentity.Army(current,id);
                if (army==null && (cmd.ActionType=="goto_and_cut_forest" ||
                    current.Military.OwnArmies.Any(a=>a.ArmyGuid==id)))break;
                // GoToDestinationTurn is a path estimate. The match turn
                // counter cannot determine whether movement has stopped.
                if (army!=null && army.TileIndex!=tile &&
                    (army.GoToDestinationTileIndex is >=0 && army.GoToDestinationTileIndex!=tile ||
                     army.NativeBattleIndex>=0 || EnginePanelInspector.RemainingMovement(army)<=0))break;
                if (lastTile!=army?.TileIndex || lastDestination!=army?.GoToDestinationTileIndex)
                {
                    idle.Restart();
                    lastTile=army?.TileIndex;
                    lastDestination=army?.GoToDestinationTileIndex;
                }
            }
            current=await read(current,ct);
        }
        return current;
    }
}
