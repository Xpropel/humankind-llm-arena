using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only the exact pre-post refusal establishes disposition. The existing refresh
    // can support a read-only selector, never a diagnosis or a new order.
    internal static string UnconfirmedBattleAttack(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,ToolSessionContext context,LlmToolCall call,LiveFailureRefresh? observed)
    {
        if(!RejectedBattleSelection(cmd,ticket) || ticket.OrderType!="" || ticket.FailureCode!=null ||
           ticket.PathResultStatus!=null || ticket.VerificationMessage!=null || ticket.ValidationStatus!=null ||
           ticket.ValidationReadings!=null || ticket.EngineFailureFlags!=null || ticket.EngagementReceipt!=null ||
           ticket.SubmittedTargetKind!=null || ticket.SubmittedTargetTile!=null || ticket.SubmittedVisibleSettlement!=null ||
           ticket.ObservedBuyout!=null || ticket.ObservedAirReport!=null || ticket.ObservedDisband!=null ||
           ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
           call?.Name!="battle_command" || call.Id!=cmd.ActionId || cmd.Parameters is not {Count:9} args ||
           args.GetValueOrDefault("operation")!=TacticalRules.Attack ||
           !ulong.TryParse(args.GetValueOrDefault("battleGuid"),out ulong id) || id==0 ||
           context.Config?.RequireManualBattles!=true || context.LastRefreshFailed || context.InputClosed ||
           observed is not {EarlyError:null,ErrorCode:null,EchoSuffix:null,View:{Meta:{} end} after} ||
           input?.Meta is not {Turn:>0,EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0} start ||
           context.EmpireIndex!=start.EmpireIndex || context.Turn!=start.Turn ||
           !PlayerViewBoundary.SameFrameScope(input,after) || !IdentifiedObservation(input) ||
           start.EmpireGuid!=end.EmpireGuid || start.NumberOfMajorEmpires<=start.EmpireIndex ||
           start.NumberOfMajorEmpires!=end.NumberOfMajorEmpires || (long)start.WorldWidth*start.WorldHeight>int.MaxValue ||
           end.SandboxFrame<start.SandboxFrame || start.SeatObservationSequence is not >0 ||
           !(end.SeatObservationSequence>start.SeatObservationSequence) || start.CapturedAtUtc==default ||
           start.CapturedAtUtc.Offset!=TimeSpan.Zero || end.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           end.CapturedAtUtc<=start.CapturedAtUtc)return "";

        // A second observation can be newer within the same frame. Never clear
        // NeedsFreshViewBeforeNextMutation or assume the anonymous contact survived.
        int seat=start.EmpireIndex,width=start.WorldWidth;
        if(Read(input) is not {} first || Read(after) is not {} last ||
           !SameBattleParticipant(first.Battle,last.Battle,seat) || !TacticalRules.Same(first.Selection,last.Selection) ||
           first.Actor.UnitGuid!=last.Actor.UnitGuid || first.Actor.ArmyGuid!=last.Actor.ArmyGuid ||
           first.Actor.DefinitionName!=last.Actor.DefinitionName)return "";
        var q=first.Selection;
        try
        {
            if(!OriginalAttack(call.ArgumentsJson,q,width,start.WorldHeight))return "";
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException) { return ""; }
        return FormattableString.Invariant($" No native attack was posted. Cause unknown. No automatic retry. If still acting after refresh, check military targetId=battle:{id}:unit:{q.Unit}:{q.To%width}:{q.To/width} before deciding.");

        (BattleCompleteState Battle,BattleCellRequest Selection,BattleReportUnitDto Actor)? Read(EmpireCompleteHumanView v)
        {
            if(v.Meta is not {IsAlive:true,BridgeVersion:"0.6.20",WorldSeed:null} ||
               v.UnavailableSections is not {Count:0} ||
               v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles} ||
               v.Map.TotalWorldTiles!=width*start.WorldHeight || tiles.Any(h=>h==null) ||
               TacticalRules.Find(v,id) is not {BattleState:"ContenderRound"} b || !BattleCellVisibility.Current(b,seat) ||
               b.ViewerTurn is not {RequireManualBattles:true,VisibleArenaTiles:{} visible,BattleSightOnly:{} battleOnly} ||
               b.Report.Units==null || b.Report.Units.Any(u=>u==null) || b.BattleUnits==null || b.BattleUnits.Any(u=>u==null) ||
               TacticalRules.Resolve(v,args) is not {From:>=0,To:>=0,Unit:>0,PenultimateTileIndex:null} selected ||
               !selected.Target.StartsWith("visible:",StringComparison.Ordinal) || !TacticalRules.VisibleAttackTarget(v,selected) ||
               TacticalRules.UnitAt(b,selected.From) is not {UnitGuid:>0,ArmyGuid:>0} actor ||
               actor.BattleUnitGuid!=selected.Unit || !TacticalRules.CanSelect(b,actor,seat,TacticalRules.Attack) ||
               b.Report.Units.Count(u=>u.UnitGuid==actor.UnitGuid)!=1 ||
               b.BattleUnits.Count(u=>u.OwnBattleUnitGuid==selected.Unit)!=1 ||
               TacticalRules.UnitAt(b,selected.To) is not {BattleUnitGuid:0,UnitGuid:0,ArmyGuid:0,ViewerTurn:null} contact ||
               !Shown(actor,selected.Unit) || !Shown(contact,null))return null;
            return (b,selected,actor);

            bool Shown(BattleReportUnitDto row,ulong? own)
            {
                int tile=row.TileIndex;
                return tile<v.Map.TotalWorldTiles && row.BattleUnitState=="Deployed" &&
                    !string.IsNullOrWhiteSpace(row.DefinitionName) && row.Column==tile%width && row.Row==tile/width &&
                    visible.Count(t=>t==tile)==1 && !battleOnly.Contains(tile) &&
                    tiles.Where(x=>x.TileIndex==tile).Take(2).ToArray() is [{VisibilityState:"LiveVisible"} h] &&
                    h.Column==row.Column && h.Row==row.Row &&
                    b.Report.Units.Count(u=>!u.IsDead && !u.IsUndeployed && u.TileIndex==tile)==1 &&
                    b.BattleUnits.Where(u=>!u.IsDead && u.TileIndex==tile).Take(2).ToArray() is
                        [{IsVisibleToViewer:true,BattleSightOnly:false,State:"Deployed"} card] &&
                    card.OwnBattleUnitGuid==own && card.EmpireIndex==row.EmpireIndex &&
                    card.Column==row.Column && card.Row==row.Row && card.DefinitionName==row.DefinitionName;
            }
        }
    }
}
