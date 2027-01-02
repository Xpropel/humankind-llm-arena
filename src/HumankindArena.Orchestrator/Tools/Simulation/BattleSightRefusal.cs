using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal sealed partial class InterruptedTool
{
    // One provider tool may dispatch one checked command even when other tools
    // were returned in the same response. Require the exact scoped objects.
    internal bool BindsCursorRefusal(ToolSessionContext owner,LlmToolCall call,GameActionCommandDto cmd,
        GameActionResultDto ticket) =>
        ReferenceEquals(ctx,owner) && ReferenceEquals(ctx.InFlight,this) && phase>0 &&
        (kind=="Interactive" && !ctx.ReplyOnlyGuidance && !ctx.AfterReady ||
         kind=="WakeUp" && ctx.ReplyOnlyGuidance) &&
        line.ProviderCallSequence is >0 && line.Round>0 && line.Round==ctx.CurrentRoundIndex &&
        line.Turn==ctx.Turn && line.EmpireIndex==ctx.EmpireIndex && line.ToolName=="battle_command" &&
        call!=null && line.ToolName==call.Name && line.ToolCallId==call.Id && line.ArgumentsJson==call.ArgumentsJson &&
        call.Id==cmd.ActionId && seen.Count==1 && ReferenceEquals(seen[0].Cmd,cmd) &&
        ReferenceEquals(seen[0].Res,ticket);
}

public sealed partial class SimulationOrderToolHandler
{
    internal static string BattleSightRefusal(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,ToolSessionContext ctx,LlmToolCall call,LiveFailureRefresh? observed) =>
        CheckedCursorOperation(cmd,ticket)==TacticalRules.Attack
            ? PairedCursorRefusal(cmd,ticket,input,ctx,call,observed,TacticalRules.Attack) : "";

    internal static string RoundMoveRefusal(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,ToolSessionContext ctx,LlmToolCall call,LiveFailureRefresh? observed) =>
        CheckedCursorFailure(cmd,ticket) is {} failure && failure is ("OutOfRoundMovement","0x100000") &&
        cmd.Parameters?.GetValueOrDefault("operation")==TacticalRules.Move
            ? PairedCursorRefusal(cmd,ticket,input,ctx,call,observed,TacticalRules.Move) : "";

    // The filtered cursor ticket proves the order was never constructed.
    // A matching refresh only corroborates the read-only selector.
    private static string PairedCursorRefusal(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,ToolSessionContext ctx,LlmToolCall call,LiveFailureRefresh? observed,string operation)
    {
        if (ctx?.Config?.RequireManualBattles!=true || ctx.InputClosed || ctx.LastRefreshFailed ||
            ctx.InFlight?.BindsCursorRefusal(ctx,call,cmd,ticket)!=true ||
            observed is not {EarlyError:null,ErrorCode:null,EchoSuffix:null,View:{Meta:{} end} after} ||
            input?.Meta is not {EmpireGuid:>0,EmpireIndex:>=0} start ||
            ReferenceEquals(input,after) || !PlayerViewBoundary.SameFrameScope(input,after) ||
            start.EmpireGuid!=end.EmpireGuid || start.NumberOfMajorEmpires<=start.EmpireIndex ||
            start.NumberOfMajorEmpires!=end.NumberOfMajorEmpires || start.SandboxFrame!=end.SandboxFrame ||
            !(end.SeatObservationSequence>start.SeatObservationSequence) ||
            !(end.ObservationSequence>start.ObservationSequence) || end.CapturedAtUtc<=start.CapturedAtUtc)return "";

        int seat=ctx.EmpireIndex;
        bool moving=operation==TacticalRules.Move;
        if (Page(input) is not {} first || Page(after) is not {} last ||
            !TacticalRules.Same(first.Selection,last.Selection) || !SameBattleParticipant(first.Battle,last.Battle,seat) ||
            first.Battle.ViewerBattleSlot!=last.Battle.ViewerBattleSlot || first.Battle.ArenaSize!=last.Battle.ArenaSize ||
            first.LiveTarget!=last.LiveTarget ||
            first.Actor.UnitGuid!=last.Actor.UnitGuid || first.Actor.ArmyGuid!=last.Actor.ArmyGuid ||
            first.Actor.DefinitionName!=last.Actor.DefinitionName)return "";
        var q=first.Selection;
        if (moving)
        {
            if (!OriginalStep(call.ArgumentsJson,q,start.WorldWidth))return "";
            return FormattableString.Invariant($"\nNo order sent. Not enough movement left this round for that step. If still acting, check battle:{q.BattleGuid}:unit:{q.Unit}:moves.");
        }

        if (first.Contact is not {} beforeContact || last.Contact is not {} afterContact ||
            beforeContact.EmpireIndex!=afterContact.EmpireIndex || beforeContact.VisibleGroupRole!=afterContact.VisibleGroupRole ||
            beforeContact.DefinitionName!=afterContact.DefinitionName)return "";
        try
        {
            if (!OriginalAttack(call.ArgumentsJson,q,start.WorldWidth,start.WorldHeight))return "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return ""; }

        // A public contact description does not identify an individual opponent.
        // Keep the original rejection on its own line for later rejection history.
        return FormattableString.Invariant($"\nNo order sent. Seeing the target in battle does not establish this unit's line of sight. If still acting, check battle:{q.BattleGuid}:unit:{q.Unit}:targets.");

        (BattleCompleteState Battle,BattleCellRequest Selection,BattleReportUnitDto Actor,
            BattleReportUnitDto? Contact,bool LiveTarget)?
            Page(EmpireCompleteHumanView view)
        {
            if (view.Meta is not {BridgeVersion:"0.6.20",ObservationSequence:>0} meta ||
                meta.CapturedAtUtc.Offset!=TimeSpan.Zero || view.Military?.ActiveBattles is not {} all ||
                all.Any(b=>b==null) || CheckedCursorActor(cmd,ticket,view,seat,ctx.Turn,operation) is not {} read)
                return null;
            var (battle,selection,actor)=read;
            var t=battle.ViewerTurn;
            var map=view.Map;
            var cards=battle.BattleUnits;
            var roster=battle.Report.Units;
            // Require the same target layer independently on both observations.
            bool liveTarget=t.VisibleArenaTiles.Contains(selection.To);
            if (battle.NativeBattleIndex!=null || battle.ViewerBattleSlot is not int slot || slot<0 || slot>=all.Count ||
                !ReferenceEquals(all[slot],battle) || all.Count(x=>x.ViewerBattleSlot==slot)!=1 ||
                t.RequireManualBattles!=true || t.VisibleFortifications==null ||
                t.BattleSightOnly.Count>battle.ArenaSize || t.BattleSightOnly.Distinct().Count()!=t.BattleSightOnly.Count ||
                map.TotalWorldTiles!=meta.WorldWidth*meta.WorldHeight || map.ExploredTileCount!=map.ExploredHexTiles.Count ||
                TacticalRules.Bind(selection,operation).Keys.Except(cmd.Parameters.Keys,StringComparer.Ordinal).Any() ||
                roster.Count(row=>row.UnitGuid==actor.UnitGuid)!=1 || cards.Count(c=>c.OwnBattleUnitGuid==selection.Unit)!=1)
                return null;
            if (moving)
            {
                // Open is a player selection. It does not prove the absence of a blocker.
                string layer=liveTarget?"LiveVisible":"Detected";
                if (selection.Target!="open" || !LiveBattleMoves.Actor(view,seat,ctx.Turn,battle.BattleGuid,selection.Unit) ||
                    roster.Any(u=>u.TileIndex==selection.To) || cards.Any(u=>u.TileIndex==selection.To) ||
                    !Shown(actor,selection.Unit,layer) || !Cell(selection.To,layer))return null;
                return (battle,selection,actor,null,liveTarget);
            }
            if (!selection.Target.StartsWith("visible:",StringComparison.Ordinal) ||
                !TacticalRules.VisibleAttackTarget(view,selection) ||
                TacticalRules.UnitAt(battle,selection.To) is not
                    {BattleUnitGuid:0,UnitGuid:0,ArmyGuid:0,ViewerTurn:null,CanAttack:null,CanMove:null} contact ||
                contact.EmpireIndex==seat || !Shown(actor,selection.Unit,"Detected") ||
                !Shown(contact,null,liveTarget?"LiveVisible":"ExploredFogged"))return null;
            return (battle,selection,actor,contact,liveTarget);

            bool Shown(BattleReportUnitDto row,ulong? own,string visibility)
            {
                int tile=row.TileIndex;
                bool live=visibility=="LiveVisible";
                return Cell(tile,visibility) && row.BattleUnitState=="Deployed" &&
                    !string.IsNullOrWhiteSpace(row.DefinitionName) && row.Column==tile%meta.WorldWidth &&
                    row.Row==tile/meta.WorldWidth && roster.Count(u=>u.TileIndex==tile)==1 &&
                    cards.Where(u=>u.TileIndex==tile).Take(2).ToArray() is
                        [{IsVisibleToViewer:true,IsDead:false,State:"Deployed"} card] && card.BattleSightOnly!=live &&
                    card.OwnBattleUnitGuid==own && card.EmpireIndex==row.EmpireIndex &&
                    card.Column==row.Column && card.Row==row.Row && card.DefinitionName==row.DefinitionName;
            }

            bool Cell(int tile,string visibility)
            {
                bool live=visibility=="LiveVisible";
                return tile>=0 && tile<map.TotalWorldTiles &&
                    (live ? t.VisibleArenaTiles.Count(x=>x==tile)==1 && !t.BattleSightOnly.Contains(tile)
                          : !t.VisibleArenaTiles.Contains(tile) && t.BattleSightOnly.Count(x=>x==tile)==1) &&
                    map.ExploredHexTiles.Where(h=>h.TileIndex==tile).Take(2).ToArray() is
                        [{VisibleArmyGuid:0,VisibleSquadronGuid:0,VisibleDistrictGuid:null,ResourceDepositIndex:-1,
                          CollectibleIndex:-1,BattleUnitIndex:null or -1} hex] &&
                    hex.VisibilityState==visibility && hex.Column==tile%meta.WorldWidth && hex.Row==tile/meta.WorldWidth &&
                    string.IsNullOrEmpty(hex.ResourceDepositName) && string.IsNullOrEmpty(hex.DistrictName);
            }
        }
    }
}
