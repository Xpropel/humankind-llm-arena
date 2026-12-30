using System.Globalization;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Operator journal only. Use the already selected participant's two player
// snapshots. Never resolve a guessed selection against the returned frame.
internal static class BattleOrderObservation
{
    private static long _observationErrorCount;
    private static string? _lastObservationError;

    internal static long ObservationErrorCount => Interlocked.Read(ref _observationErrorCount);
    internal static string? LastObservationError => Volatile.Read(ref _lastObservationError);

    internal static void ResetObservationDiagnosticsForTests()
    {
        Interlocked.Exchange(ref _observationErrorCount, 0);
        Volatile.Write(ref _lastObservationError, null);
    }

    internal static bool Handles(string action) => action is
        "battle_tactical" or "confirm_battle" or "acknowledge_battle_result" or "retreat_battle" or
        "battle_surrender" or "manage_siege" or "set_battle_ai_control" or "set_battle_auto_deploy" or
        "instant_resolve_battle";

    private static BattleCompleteState? Participant(EmpireCompleteHumanView v,ulong id)
    {
        int me=v.Meta.EmpireIndex;
        var b=TacticalGuard.Find(v,id);
        if (me<0 || b?.ViewerTurn is not {OwnContenderVerified:true} t || !TacticalGuard.Participant(b,me) ||
            t.EmpireIndex<0 || t.EmpireIndex!=me || t.BattleState!=b.BattleState ||
            !BattleActionPolicy.AllBattleStates.Contains(b.BattleState) ||
            t.OwnGroupRole is not ("Attacker" or "Defender") ||
            b.AttackerEmpireIndex<0 || b.DefenderEmpireIndex<0 ||
            b.AttackerEmpireIndex==b.DefenderEmpireIndex ||
            t.ViewerRole!=(me==b.AttackerEmpireIndex?"Attacker":me==b.DefenderEmpireIndex?"Defender":"Reinforcement"))
            return null;
        return b;
    }

    private static bool CurrentReport(BattleCompleteState b) =>
        b.Report is {Available:true} r && r.SimulationBattleState==b.BattleState &&
        BattlePhase.ReportRoundMatches(b.BattleState,r.SimulationBattleState,r.RoundCount,b.CurrentRound);

    private static BattleReportUnitDto? OwnActor(BattleCompleteState b,BattleCellRequest selected) =>
        selected.Viewer>=0 && selected.Unit!=0 && CurrentReport(b) && b.Report.Units?.Where(u=>u!=null &&
            u.BattleUnitGuid==selected.Unit).Take(2).ToArray() is [var u] &&
        u.EmpireIndex>=0 && u.EmpireIndex==selected.Viewer && u.IsVisibleToViewer && u.ViewerTurn!=null ? u : null;

    private static object? Actor(BattleCompleteState initial,BattleCompleteState b,BattleCellRequest? q)
    {
        if (q==null || OwnActor(initial,q) is not {} a || OwnActor(b,q) is not {} u ||
            u.UnitGuid!=a.UnitGuid || u.ArmyGuid!=a.ArmyGuid || u.DefinitionName!=a.DefinitionName ||
            !ReferenceEquals(b,initial) && u.UnitGuid==0)return null;
        var queue=ReserveQueueChecks.Find(b,q.Viewer,q.Unit);
        int? reservePosition=null;
        if (queue?.Units!=null)
        {
            int queueIdx=queue.Units.IndexOf(q.Unit);
            if (queueIdx>=0)reservePosition=queueIdx+1;
        }
        return new
        {
            u.BattleUnitGuid,UnitGuid=u.UnitGuid>0?(ulong?)u.UnitGuid:null,
            TileIndex=u.TileIndex>=0?(int?)u.TileIndex:null,
            u.IsDead,u.IsUndeployed,u.CanMove,u.CanAttack,u.ViewerTurn.IsTurnFinished,
            u.ViewerTurn.IsDeployedAndIdle,u.ViewerTurn.AttackCount,u.ViewerTurn.MoveAttackCount,
            u.ViewerTurn.EndUnitOrderCount,ReservePosition=reservePosition
        };
    }

    // A cell reading never identifies an enemy. An equal descriptor at the
    // same visible cell is not proof that a unit died or stayed there.
    private static object? Cell(EmpireCompleteHumanView v,BattleCompleteState b,BattleCellRequest? q,string? op)
    {
        if (q==null || q.To<0 || op==null || b.IsFinished || !CurrentReport(b) ||
            b.BattleState!=q.Phase || q.Round<0 || b.CurrentRound<0 || b.CurrentRound!=q.Round ||
            q.BattleTurn<0 || b.ViewerTurn.CurrentTurn<0 || b.ViewerTurn.CurrentTurn!=q.BattleTurn ||
            !TacticalRules.LiveCell(v,b,q.To))return null;
        float? health=null;
        if (TacticalRules.AttackAction(op))
        {
            if (!TacticalRules.VisibleAttackTarget(v,q))return null;
            if (TacticalRules.WallAction(op))
            {
                var walls=b.ViewerTurn.VisibleFortifications?.Where(w=>w!=null && w.TileIndex>=0 && w.TileIndex==q.To &&
                    w.EmpireIndex>=0 && w.Visible(v,b) && w.HealthRatio>0 && TacticalGuard.WallTag(w.EmpireIndex)==q.Target)
                    .Take(2).ToArray();
                if (walls is not [var wall])return null;
                health=wall.HealthRatio;
            }
            else health=TacticalRules.UnitAt(b,q.To)?.HealthRatio;
        }
        return new { TileIndex=q.To,HealthRatio=health is float h && float.IsFinite(h) && h>=0?health:null };
    }

    // Operator evidence for the original siege selection. Do not resolve a
    // replacement battle or include another player's private choice.
    private static object? OwnSiege(EmpireCompleteHumanView input,EmpireCompleteHumanView v,
        BattleCompleteState initial,BattleCompleteState current)
    {
        int me=input.Meta.EmpireIndex;
        var from=input.Military.ActiveSieges?.Where(s=>s?.BattleGuid==initial.BattleGuid).Take(2).ToArray();
        var to=v.Military.ActiveSieges?.Where(s=>s?.BattleGuid==initial.BattleGuid).Take(2).ToArray();
        if (from is not [var a] || to is not [var b] || TacticalGuard.SiegeRole(a,initial,me)==null ||
            a.SiegeGuid==0 || b.SiegeGuid!=a.SiegeGuid || b.SiegeDataStale || a.ViewerRole!=b.ViewerRole ||
            a.BesiegerEmpireIndex<0 || b.BesiegerEmpireIndex<0 || a.BesiegerEmpireIndex!=b.BesiegerEmpireIndex ||
            a.DefenderEmpireIndex<0 || b.DefenderEmpireIndex<0 || a.DefenderEmpireIndex!=b.DefenderEmpireIndex ||
            current.AttackerEmpireIndex<0 || initial.AttackerEmpireIndex<0 || current.AttackerEmpireIndex!=initial.AttackerEmpireIndex ||
            current.DefenderEmpireIndex<0 || initial.DefenderEmpireIndex<0 || current.DefenderEmpireIndex!=initial.DefenderEmpireIndex ||
            current.BattleState is not ("Siege" or "SiegeContinued"))return null;
        return new { b.SiegeGuid,b.ViewerRole,b.WaitingForBesiegerFirstAction,current.ViewerTurn.WantsToContinueSiege };
    }

    internal static object? Select(EmpireCompleteHumanView v,GameActionCommandDto cmd,EmpireCompleteHumanView input)
    {
        try
        {
            var p=cmd.Parameters;
            if (!Handles(cmd.ActionType) || p==null || input.UnavailableSections is not {Count:0} ||
                v.UnavailableSections is not {Count:0} || !PlayerViewBoundary.SameFrameScope(input,v) ||
                !input.Meta.IsAlive || !v.Meta.IsAlive || input.Meta.WorldSeed.HasValue || v.Meta.WorldSeed.HasValue ||
                input.Meta.BridgeVersion!=v.Meta.BridgeVersion ||
                !ReferenceEquals(v,input) && v.Meta.SandboxFrame<=input.Meta.SandboxFrame ||
                !ulong.TryParse(p.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                id==0 || Participant(input,id) is not {} initial || Participant(v,id) is not {} b ||
                !ReferenceEquals(v,input) && ReferenceEquals(b,initial) ||
                initial.ViewerTurn.OwnGroupRole!=b.ViewerTurn.OwnGroupRole)return null;
            var t=b.ViewerTurn;
            BattleCellRequest? q=null;
            string? op=null;
            if (cmd.ActionType=="battle_tactical")
            {
                q=TacticalRules.Resolve(input,p);
                if (q==null || q.BattleGuid!=id || q.Viewer<0 || v.Meta.EmpireIndex<0 || q.Viewer!=v.Meta.EmpireIndex ||
                    initial.ViewerTurn.ViewerRole!=t.ViewerRole ||
                    initial.AttackerEmpireIndex<0 || b.AttackerEmpireIndex<0 || initial.AttackerEmpireIndex!=b.AttackerEmpireIndex ||
                    initial.DefenderEmpireIndex<0 || b.DefenderEmpireIndex<0 || initial.DefenderEmpireIndex!=b.DefenderEmpireIndex)return null;
                op=p["operation"];
            }
            // Action identity and clock are already in PlayerOrderObservation.
            // Do not repeat arguments, target tags, names, messages or other sides' IDs.
            return new { OwnBattle=new
            {
                b.BattleGuid,t.EmpireIndex,t.ViewerRole,t.OwnGroupRole,t.OwnContenderVerified,
                b.BattleState,t.CurrentTurn,b.CurrentRound,b.IsFinished,v.Meta.IsReady,
                OwnActing=b.BattleState==BattlePhase.StateContenderRound && b.EmpirePlayingIndex>=0 && t.EmpireIndex>=0
                    ? (bool?)(b.EmpirePlayingIndex==t.EmpireIndex) : null,
                t.PlayerControlEnabled,t.RequireManualBattles,t.ForceAIControl,t.AutoDeploy,
                t.OwnConfirmationReady,t.UnstackReady,t.DeploymentReady,t.CanConfirmNow,t.OwnRetreatInProgress,
                t.HasAcknowledgedPhase,t.CanAcknowledgeResultNow,t.NativeResultPresentationActive,
                t.CanRequestInstantResolveNow,t.CanSetAiControlNow,t.CanSetAutoDeployNow,
                t.CanContinueSiegeNow,t.CanAbandonSiegeNow,t.CanSurrenderNow,
                OwnSiege=cmd.ActionType=="manage_siege" && p.GetValueOrDefault("decision")=="continue"
                    ? OwnSiege(input,v,initial,b) : null,
                CanRetreatNow=BattleViewerProjection.RetreatVisible(b,t.EmpireIndex)?t.CanRetreatNow:null,
                OwnEndRoundCount=CurrentReport(b)?b.Report.OwnEndRoundCount:null,
                OwnActor=Actor(initial,b,q),SelectedCell=Cell(v,b,q,op)
            }};
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException
            or OverflowException or IndexOutOfRangeException or KeyNotFoundException)
        {
            // Incomplete projections must not interfere with committing the real receipt, but errors stay observable.
            Interlocked.Increment(ref _observationErrorCount);
            Volatile.Write(ref _lastObservationError, $"{cmd?.ActionType ?? "unknown"}:{ex.GetType().Name}");
            return null;
        }
    }
}
