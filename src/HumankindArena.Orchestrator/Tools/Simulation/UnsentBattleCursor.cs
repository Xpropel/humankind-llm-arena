using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // ExecuteTacticalOrder returned a checked, filtered cursor failure
    // before its order constructor. Do not apply this to generic refusals.
    private static (string Reason,string Mask)? CheckedCursorFailure(GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        if(cmd?.ActionType!="battle_tactical" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
           ticket?.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType || ticket.OutcomeKind!=OrderOutcomeKind.Failed ||
           ticket.Succeeded || ticket.IsTimeout || ticket.OrderType!="" || ticket.OrderResponse!="BattleCursorUnavailable" ||
           ticket.PostOrderResponse!=null || ticket.PostOrderResponseValue!=null || ticket.FailureCode!=null ||
           ticket.ValidationStatus!=null || ticket.VerificationMessage!=null || ticket.PathResultStatus!=null ||
           ticket.ObservedBattleMove!=null || ticket.ObservedEndRound!=null || ticket.ObservedEndDeployment!=null ||
           ticket.ObservedTargetDeath!=null || ticket.ObservedTargetImpact!=null || ticket.ObservedWallBreach!=null ||
           ticket.EngagementReceipt!=null || ticket.SubmittedTargetKind!=null || ticket.SubmittedTargetTile!=null ||
           ticket.SubmittedVisibleSettlement!=null || ticket.ObservedAirReport!=null || ticket.ObservedBuyout!=null ||
           ticket.ObservedDisband!=null || ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
           ticket.EngineFailureFlags is not [var reason] || ticket.Message!=reason ||
           ticket.ValidationReadings is not [{Source:"RequestBattleUnitActionAt.ActionFailureFlags",
               Accepted:null,OwnUnitId:null,ProviderEmpireIndex:null,Conditions:null,CampPrice:null,
               Masks:[{EnumType:"BattleAttackFailureFlags",Names:[var flag]} mask]}] ||
           flag!=reason || !BattleRestrictionFlags.Match(mask))return null;

        return (reason,mask.MaskHex);
    }

    // Retain the original one-page operation mapping, including the attack-only
    // interpretation of OutOfRoundMovement. A refused move needs two pages.
    private static string? CheckedCursorOperation(GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        if(CheckedCursorFailure(cmd,ticket) is not {} failure)return null;
        return failure switch
        {
            ("OutOfRoundMovement","0x100000") or ("NeedToMoveFirst","0x20000") => TacticalRules.MoveAttack,
            ("OutOfSight","0x4") => TacticalRules.Attack,
            ("InvalidPath","0x40") => TacticalRules.Move,
            _ => null
        };
    }

    // Verify each observation on its own. Never complete a selection with fields from another page.
    private static (BattleCompleteState Battle,BattleCellRequest Selection,BattleReportUnitDto Actor)?
        CheckedCursorActor(GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView view,
            int seat,int turn,string operation)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
           !IdentifiedObservation(view) || m.EmpireIndex!=seat || seat<0 || m.Turn!=turn || turn<1 ||
           m.CapturedAtUtc==default || ticket.ValidationFrame!=m.SandboxFrame ||
           !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
           view.UnavailableSections is not {Count:0} || view.Map?.HexTilesIncluded!=true ||
           view.Map.ExploredHexTiles==null || view.Map.ExploredHexTiles.Any(x=>x==null) ||
           (long)m.WorldHeight*m.WorldWidth>int.MaxValue || cmd.Parameters is not {Count:9} args ||
           args.GetValueOrDefault("operation")!=operation ||
           !ulong.TryParse(args.GetValueOrDefault("battleGuid"),out var id) || id==0 ||
           TacticalRules.Find(view,id) is not {BattleState:"ContenderRound",IsFinished:false} b ||
           !BattleCellVisibility.Current(b,seat) || !TacticalRules.IsOurPhase(b,seat) ||
           b.ViewerTurn.VisibleArenaTiles==null || b.ViewerTurn.BattleSightOnly==null ||
           b.Report?.Units==null || b.Report.Units.Any(u=>u==null) || b.BattleUnits==null || b.BattleUnits.Any(u=>u==null) ||
           TacticalRules.Resolve(view,args) is not {Phase:"ContenderRound",Unit:>0,From:>=0,To:>=0,
               Round:>=0,PenultimateTileIndex:null} q ||
           q.BattleGuid!=id || q.Viewer!=seat || q.To==q.From ||
           TacticalRules.UnitAt(b,q.From) is not {} own ||
           own.BattleUnitGuid!=q.Unit || own.UnitGuid==0 || own.ArmyGuid==0 || own.BattleUnitState!="Deployed" ||
           own.Column!=q.From%m.WorldWidth || own.Row!=q.From/m.WorldWidth ||
           !TacticalRules.CanSelect(b,own,seat,operation))return null;
        return (b,q,own);
    }

    internal static string UnsentBattleCursor(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView view,int seat,int turn)
    {
        if(CheckedCursorOperation(cmd,ticket) is not {} operation ||
           CheckedCursorActor(cmd,ticket,view,seat,turn,operation) is not {} selected)return "";
        var (b,q,own)=selected;
        var m=view.Meta;
        ulong id=q.BattleGuid;
        string reason=ticket.Message;

        // A participant may see both units in combat without seeing either world cell.
        // This exception can explain one refused shot, never a move or a hidden blocker.
        bool battleOnly=operation==TacticalRules.Attack && reason=="OutOfSight" &&
            m.BridgeVersion=="0.6.20" && m.CapturedAtUtc.Offset==TimeSpan.Zero &&
            b.ViewerTurn.RequireManualBattles==true && b.ViewerTurn.VisibleFortifications!=null &&
            view.Map.TotalWorldTiles==m.WorldWidth*m.WorldHeight &&
            view.Map.ExploredTileCount==view.Map.ExploredHexTiles.Count &&
            !string.IsNullOrWhiteSpace(own.DefinitionName) && BattleCell(q.From) && BattleCell(q.To);
        if(!battleOnly && (!Single(q.To) || !Single(q.From)))return "";

        if(operation==TacticalRules.Move)
        {
            // A refused path describes the submitted cursor check only. An empty
            // destination in the player view proves neither occupancy nor a cause.
            if(q.Target!="open" || !LiveBattleMoves.Actor(view,seat,turn,id,q.Unit) ||
               m.EmpireGuid==0 || m.NumberOfMajorEmpires<=seat || b.ViewerTurn.RequireManualBattles!=true ||
               view.Map.TotalWorldTiles!=m.WorldWidth*m.WorldHeight || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               q.To>=view.Map.TotalWorldTiles || q.From>=view.Map.TotalWorldTiles ||
               b.Report.Units.Count(u=>u.UnitGuid==own.UnitGuid)!=1 ||
               b.BattleUnits.Count(u=>u.OwnBattleUnitGuid==q.Unit)!=1 || !SameCell(own,q.Unit) ||
               string.IsNullOrWhiteSpace(own.DefinitionName) ||
               b.Report.Units.Any(u=>!u.IsDead && !u.IsUndeployed && u.TileIndex==q.To) ||
               b.BattleUnits.Any(u=>!u.IsDead && u.TileIndex==q.To))return "";
            return FormattableString.Invariant($" No order sent. F{m.SandboxFrame} move_unit to ({q.To%m.WorldWidth},{q.To/m.WorldWidth}) failed the path check. Cause unknown. If still acting, check battle:{id}:unit:{q.Unit}:moves.");
        }
        if(!q.Target.StartsWith("visible:",StringComparison.Ordinal) || !TacticalRules.VisibleAttackTarget(view,q) ||
           b.BattleUnits.Count(x=>x.IsVisibleToViewer && !x.IsDead && x.TileIndex==q.To)!=1)return "";
        bool Single(int tile)=>
            b.ViewerTurn.VisibleArenaTiles.Count(k=>k==tile)==1 && !b.ViewerTurn.BattleSightOnly.Contains(tile) &&
            view.Map.ExploredHexTiles.Where(x=>x.TileIndex==tile).Take(2).ToArray() is [{ VisibilityState:"LiveVisible" } h] &&
            h.Column==tile%m.WorldWidth && h.Row==tile/m.WorldWidth;
        if(reason=="OutOfRoundMovement")
            return FormattableString.Invariant($" No order sent. The F{m.SandboxFrame} cursor check stopped before order creation. Battle {id} round {q.Round}, unit {q.Unit} lacked movement for this attack to ({q.To%m.WorldWidth},{q.To/m.WorldWidth}). Check battle:{id}:roster for current options.");

        // These reads refer only to the selected actor at the cursor frame. The
        // refresh after the refusal can already show another round or position.
        if(m.EmpireGuid==0 || m.NumberOfMajorEmpires<=seat ||
           b.Report.Units.Count(u=>u.UnitGuid==own.UnitGuid)!=1 || b.BattleUnits.Count(u=>u.OwnBattleUnitGuid==q.Unit)!=1 ||
           TacticalRules.UnitAt(b,q.To) is not {BattleUnitGuid:0,UnitGuid:0,ArmyGuid:0,ViewerTurn:null} contact ||
           string.IsNullOrWhiteSpace(contact.DefinitionName) ||
           !SameCell(own,q.Unit) || !SameCell(contact,null))return "";
        if(battleOnly)
        {
            if(contact.CanAttack.HasValue || contact.CanMove.HasValue || contact.EmpireIndex==seat)return "";
            return FormattableString.Invariant($" No order sent. A visible contact does not guarantee this unit has line of sight. Cause unknown. If still acting, check battle:{id}:unit:{q.Unit}:targets.");
        }
        bool priorMove=operation==TacticalRules.MoveAttack;
        if(priorMove && !LiveBattleMoves.Actor(view,seat,turn,id,q.Unit))return "";
        string why=priorMove ? "requires movement first" : "failed the line of sight check";
        string page=priorMove ? "moves" : "targets";
        return FormattableString.Invariant($" No order sent. F{m.SandboxFrame} {operation} at ({q.To%m.WorldWidth},{q.To/m.WorldWidth}) {why}. If still acting, check battle:{id}:unit:{q.Unit}:{page}.");

        bool BattleCell(int tile) =>
            tile<view.Map.TotalWorldTiles && !b.ViewerTurn.VisibleArenaTiles.Contains(tile) &&
            b.ViewerTurn.BattleSightOnly.Count(x=>x==tile)==1 &&
            b.Report.Units.Count(u=>u.TileIndex==tile)==1 && b.BattleUnits.Count(u=>u.TileIndex==tile)==1 &&
            view.Map.ExploredHexTiles.Where(x=>x.TileIndex==tile).Take(2).ToArray() is
                [{VisibilityState:"Detected",VisibleArmyGuid:0,VisibleSquadronGuid:0,VisibleDistrictGuid:null,
                    CollectibleIndex:<0,BattleUnitIndex:null or -1} h] &&
            h.Column==tile%m.WorldWidth && h.Row==tile/m.WorldWidth;
        bool SameCell(BattleReportUnitDto row,ulong? actor) =>
            b.BattleUnits.Where(u=>u.TileIndex==row.TileIndex && !u.IsDead).Take(2).ToArray() is
                [{ IsVisibleToViewer:true, State:"Deployed" } seen] && seen.BattleSightOnly==battleOnly &&
            seen.OwnBattleUnitGuid==actor && seen.EmpireIndex==row.EmpireIndex &&
            seen.Column==row.Column && seen.Row==row.Row && seen.DefinitionName==row.DefinitionName;
    }
}
