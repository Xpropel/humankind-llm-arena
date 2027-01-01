using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The local cursor refusal predates native order creation. Its frame belongs
    // to the check. Neither player page establishes what happened between reads.
    internal static string LaterMoveCursor(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,ToolSessionContext ctx,LlmToolCall call,LiveFailureRefresh? observed)
    {
        if (cmd is not {ActionType:"battle_tactical",Parameters:{Count:9} args} ||
            call?.Name!="battle_command" || string.IsNullOrWhiteSpace(call.Id) || call.Id!=cmd.ActionId ||
            args.GetValueOrDefault("operation")!=TacticalRules.Move ||
            ticket is not {ActionType:"battle_tactical",OrderType:"",OrderResponse:"BattleCursorUnavailable",
                Message:"InvalidPath",OutcomeKind:OrderOutcomeKind.Failed,Succeeded:false,IsTimeout:false,
                PostOrderResponse:null,PostOrderResponseValue:null,FailureCode:null,VerificationMessage:null,
                ValidationFrame:int check,ValidationStatus:null,PathResultStatus:null,EngagementReceipt:null,
                ObservedBattleMove:null,ObservedEndRound:null,ObservedEndDeployment:null,ObservedTargetDeath:null,
                ObservedTargetImpact:null,ObservedWallBreach:null,ObservedPingAcknowledgement:null,
                ObservedAirReport:null,ObservedBuyout:null,ObservedDisband:null,ObservedLicenseChange:null,
                SubmittedTargetKind:null,SubmittedTargetTile:null,SubmittedVisibleSettlement:null,
                EngineFailureFlags:["InvalidPath"],
                ValidationReadings:[{Source:"RequestBattleUnitActionAt.ActionFailureFlags",Accepted:null,
                    OwnUnitId:null,ProviderEmpireIndex:null,Conditions:null,CampPrice:null,
                    Masks:[{EnumType:"BattleAttackFailureFlags",MaskHex:"0x40",Names:["InvalidPath"]} mask]}]} ||
            ticket.ActionId!=cmd.ActionId || !BattleRestrictionFlags.Match(mask) ||
            ctx.Config?.RequireManualBattles!=true || ctx.InputClosed || ctx.LastRefreshFailed ||
            observed is not {EarlyError:null,ErrorCode:null,EchoSuffix:null,View:{Meta:{} end} after} ||
            input?.Meta is not {EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,Turn:>0,EmpireIndex:>=0} start ||
            start.EmpireIndex!=ctx.EmpireIndex || start.Turn!=ctx.Turn || start.EmpireIndex>=start.NumberOfMajorEmpires ||
            !PlayerViewBoundary.SameFrameScope(input,after) || start.EmpireGuid!=end.EmpireGuid ||
            start.NumberOfMajorEmpires!=end.NumberOfMajorEmpires || (long)start.WorldWidth*start.WorldHeight>int.MaxValue ||
            start.SandboxFrame>=check || end.SandboxFrame!=check ||
            !(end.SeatObservationSequence>start.SeatObservationSequence) || !(end.ObservationSequence>start.ObservationSequence) ||
            end.CapturedAtUtc<=start.CapturedAtUtc) return "";

        int seat=start.EmpireIndex,width=start.WorldWidth;
        if (Read(input) is not {} first || Read(after) is not {} last ||
            !TacticalRules.Same(first.Request,last.Request) || !SameBattleParticipant(first.Battle,last.Battle,seat) ||
            first.Battle.ViewerBattleSlot!=last.Battle.ViewerBattleSlot || first.Battle.ArenaSize!=last.Battle.ArenaSize ||
            first.Actor.UnitGuid!=last.Actor.UnitGuid || first.Actor.ArmyGuid!=last.Actor.ArmyGuid ||
            first.Actor.DefinitionName!=last.Actor.DefinitionName) return "";
        var q=first.Request;
        if (!OriginalStep(call.ArgumentsJson,q,width)) return "";
        return FormattableString.Invariant($"\nNo order sent. Order input F{start.SandboxFrame}, cursor result F{check}. If still acting, refresh battle:{q.BattleGuid}:unit:{q.Unit}:moves.");

        (BattleCompleteState Battle,BattleCellRequest Request,BattleReportUnitDto Actor)? Read(EmpireCompleteHumanView v)
        {
            if (v.Meta is not {BridgeVersion:"0.6.20",WorldSeed:null,IsAlive:true,SeatObservationSequence:>0,
                    ObservationSequence:>0} m || !IdentifiedObservation(v) || m.CapturedAtUtc==default ||
                m.CapturedAtUtc.Offset!=TimeSpan.Zero || v.UnavailableSections is not {Count:0} ||
                v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles} map ||
                map.TotalWorldTiles!=width*m.WorldHeight || map.ExploredTileCount!=tiles.Count || tiles.Any(h=>h==null) ||
                v.Military?.ActiveBattles is not {} all || all.Any(b=>b==null) ||
                !ulong.TryParse(args.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                TacticalRules.Find(v,id) is not {BattleState:"ContenderRound",NativeBattleIndex:null,
                    ViewerBattleSlot:int slot and >=0,ViewerTurn:{RequireManualBattles:true,VisibleArenaTiles:{} visible,
                    BattleSightOnly:{} battleOnly},Report:{Units:{} roster},BattleUnits:{} cards} battle ||
                slot>=all.Count || !ReferenceEquals(all[slot],battle) || all.Count(b=>b.ViewerBattleSlot==slot)!=1 ||
                !BattleCellVisibility.Current(battle,seat) || !TacticalRules.IsOurPhase(battle,seat) ||
                roster.Any(u=>u==null) || cards.Any(u=>u==null) ||
                TacticalRules.Resolve(v,args) is not {Phase:"ContenderRound",Unit:>0,From:>=0,To:>=0,
                    Target:"open",Round:>=0,PenultimateTileIndex:null} step ||
                step.Viewer!=seat || step.BattleGuid!=id || step.From==step.To ||
                TacticalRules.Bind(step,TacticalRules.Move).Keys.Except(args.Keys,StringComparer.Ordinal).Any() ||
                !LiveBattleMoves.Actor(v,seat,m.Turn,id,step.Unit) ||
                TacticalRules.UnitAt(battle,step.From) is not {UnitGuid:>0,ArmyGuid:>0,BattleUnitState:"Deployed"} actor ||
                actor.BattleUnitGuid!=step.Unit || actor.Column!=step.From%width || actor.Row!=step.From/width ||
                string.IsNullOrWhiteSpace(actor.DefinitionName) || !TacticalRules.CanSelect(battle,actor,seat,TacticalRules.Move) ||
                roster.Count(u=>u.UnitGuid==actor.UnitGuid)!=1 || cards.Count(u=>u.OwnBattleUnitGuid==step.Unit)!=1 ||
                roster.Count(u=>!u.IsDead && !u.IsUndeployed && u.TileIndex==step.From)!=1 ||
                cards.Where(u=>!u.IsDead && u.TileIndex==step.From).Take(2).ToArray() is not
                    [{IsVisibleToViewer:true,BattleSightOnly:false,State:"Deployed"} card] ||
                card.OwnBattleUnitGuid!=step.Unit || card.EmpireIndex!=seat || card.Column!=actor.Column ||
                card.Row!=actor.Row || card.DefinitionName!=actor.DefinitionName ||
                roster.Any(u=>!u.IsDead && !u.IsUndeployed && u.TileIndex==step.To) ||
                cards.Any(u=>!u.IsDead && u.TileIndex==step.To)) return null;

            bool Shown(int tile) => visible.Count(t=>t==tile)==1 && !battleOnly.Contains(tile) &&
                RouteDisclosure.CurrentCell(v,tile);
            if (!Shown(step.From) || !Shown(step.To) || FieldIdentity.Visible(v,step.To) is not
                {VisibleArmyGuid:0,VisibleSquadronGuid:0,BattleUnitIndex:null or -1}) return null;
            return (battle,step,actor);
        }
    }

    private static bool OriginalStep(string text,BattleCellRequest step,int width)
    {
        if (text is not {Length:>0 and <=1024}) return false;
        try
        {
            using var doc=JsonDocument.Parse(text);
            var raw=doc.RootElement;
            bool Text(string key,string value) => raw.TryGetProperty(key,out var s) &&
                s.ValueKind==JsonValueKind.String && s.GetString()==value;
            bool Axis(string key,int axis) => raw.TryGetProperty(key,out var n) && n.ValueKind==JsonValueKind.Number &&
                n.GetRawText()==axis.ToString(CultureInfo.InvariantCulture);
            return raw.ValueKind==JsonValueKind.Object && raw.EnumerateObject().Count()==5 &&
                Text("action",TacticalRules.Move) && Text("battleId",step.BattleGuid.ToString(CultureInfo.InvariantCulture)) &&
                Text("battleUnitId",step.Unit.ToString(CultureInfo.InvariantCulture)) &&
                Axis("x",step.To%width) && Axis("y",step.To/width);
        }
        catch (JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Malformed battle selection. Kept the original refusal without a movement hint.");
            return false;
        }
    }
}
