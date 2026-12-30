using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Freeze the player's endpoints for a one-unit split before dispatch.
// A clear source recheck does not explain an earlier native rejection.
internal sealed record SplitEdgeRead(string Game,string Load,int Seat,int Turn,int Round,int Frame,int Width,int Height,
    bool Wrap,long Observation,long? CaptureSequence,DateTimeOffset Captured,string Action,ulong Army,ulong Member,
    string Roster,int From,int To,int FromTerritory,int ToTerritory,int StartHeight,int EndHeight)
{
    internal static SplitEdgeRead? Capture(ToolSessionContext ctx,EmpireCompleteHumanView v,string id,GameActionCommandDto command) =>
        ctx.NeedsFreshViewBeforeNextMutation ? null : Read(ctx,v,id,command);

    // Replay the two already collected pages only. The original failure handler
    // must have supplied this exact, nonempty, independently reconstructed note.
    internal static SplitEdgeRead? VerifiedReceipt(ToolSessionContext ctx,EmpireCompleteHumanView input,string id,
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView after,string body)
    {
        if(!ctx.NeedsFreshViewBeforeNextMutation || Read(ctx,input,id,cmd) is not {} first)return null;
        string hint=first.Hint(ctx,input,id,cmd,ticket,after);
        return hint.Length>0 && body=="ERROR [Invalid] "+ticket.Message+hint ? first : null;
    }

    private static SplitEdgeRead? Read(ToolSessionContext ctx,EmpireCompleteHumanView? v,string id,GameActionCommandDto command)
    {
        if(command is not {ActionType:"split_army",Parameters:{Count:3} p} || string.IsNullOrWhiteSpace(id) ||
            command.ActionId!=id || ctx.InputClosed || ctx.CurrentRoundIndex<=0 || ctx.ReplyOnlyGuidance ||
            ctx.AfterReady || ctx.LastRefreshFailed || ctx.Bridge==null ||
            v?.Meta is not {BridgeVersion:"0.6.20",IsReady:false,SeatObservationSequence:>0,Turn:>0,
                SandboxFrame:>=0,WorldWidth:>0,WorldHeight:>0} m ||
            m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn || m.CapturedAtUtc==default ||
            m.CapturedAtUtc.Offset!=TimeSpan.Zero || m.ObservationSequence is <=0 ||
            p.Keys.Any(k=>k is not ("armyGuid" or "unitGuids" or "tileIndex")))return null;

        var inv=CultureInfo.InvariantCulture;
        if(!ulong.TryParse(p["armyGuid"],NumberStyles.None,inv,out var army) || army.ToString(inv)!=p["armyGuid"] ||
            !ulong.TryParse(p["unitGuids"],NumberStyles.None,inv,out var member) || member.ToString(inv)!=p["unitGuids"] ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,inv,out int tile) || tile.ToString(inv)!=p["tileIndex"] ||
            FieldIdentity.Army(v,army) is not {IsRetreating:false,IsMercenary:false,IsOnWater:false,
                UnitsTotalCount:>1,NativeBattleIndex:null} source ||
            PreviewReadAdvice.OwnReadKey(v,army,source.TileIndex) is not {} roster ||
            v.Military.OwnArmies.Count!=v.Military.OwnArmiesTotalCount ||
            v.Military.OwnArmies.Count!=v.Military.OwnArmyCount || v.Military.OwnSquadrons==null ||
            v.Military.OwnArmies.Any(a=>a.OwnerEmpireIndex!=m.EmpireIndex || a.ArmyGuid==0 ||
                a.Units==null || a.Units.Any(u=>u==null)) ||
            source.Units.Any(u=>u.UnitGuid is not ulong unit ||
                !ViewerUnitFacts.TryLocate(v,unit,out var owner,out _) || owner!=source ||
                v.Military.OwnSquadrons.Any(s=>s?.Units==null || s.SquadronGuid==army ||
                    s.Units.Any(other=>other==null || other.UnitGuid==unit))) ||
            !ViewerUnitFacts.TryLocate(v,member,out var selected,out var soldier) || selected!=source ||
            soldier.MovementRatio is not (>0 and <=1) ||
            !BalanceReading.Consistent(soldier.MovementRatio,soldier.MovementRatioExact))return null;

        // The elevation threshold limits when the note is useful. It never determines legality.
        if(FieldIdentity.Visible(v,source.TileIndex) is not {IsWater:false,RidgeBitmask:0} start ||
            !RouteDisclosure.CurrentCell(v,tile) || FieldIdentity.Visible(v,tile) is not
                {VisibleArmyGuid:0,IsWater:false,RidgeBitmask:0,NodeFlags:{} flags} end ||
            !flags.Split(',',StringSplitOptions.TrimEntries).Contains("Stoppable",StringComparer.Ordinal) ||
            start.TerritoryIndex<0 || start.TerritoryIndex!=source.TerritoryIndex || end.TerritoryIndex<0 ||
            start.TerritoryIndex!=end.TerritoryIndex && !OwnPair(v,start.TerritoryIndex,end.TerritoryIndex) ||
            v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies).Any(a=>a.TileIndex==tile) ||
            !Linked(start,end) || !Linked(end,start) ||
            EmpirePreviewChecks.HexTileDistance(source.TileIndex,tile,m.WorldWidth,m.WorldWrap)!=1 ||
            Math.Abs((long)start.Elevation-end.Elevation) is <2 or >int.MaxValue)return null;

        // Validate the exact read-only suggestion locally. This does not query the bridge.
        var args=new Dictionary<string,string>{{"cursor","Move"},{"armyId",p["armyGuid"]},{"units",p["unitGuids"]},
            {"x",end.Column.ToString(inv)},{"y",end.Row.ToString(inv)}};
        if(!ActionAvailabilityEvaluator.EvaluateToolAvailability("army_cursor_preview",v).IsAvailable ||
            ArmyCursorCommands.Read(args,v,false,out var request)!=null || request==null ||
            !ctx.Bridge.IsCurrentCursorScope(request))return null;
        return new(m.GameId,m.LoadId,m.EmpireIndex,m.Turn,ctx.CurrentRoundIndex,m.SandboxFrame,m.WorldWidth,m.WorldHeight,
            m.WorldWrap,m.SeatObservationSequence.Value,m.ObservationSequence,m.CapturedAtUtc,id,army,member,roster,
            start.TileIndex,tile,start.TerritoryIndex,end.TerritoryIndex,start.Elevation,end.Elevation);
    }

    // A border needs a separate, unambiguous current holder for each side.
    // Keep both territory IDs in endpoint order across the two observations.
    private static bool OwnPair(EmpireCompleteHumanView view,int from,int to)
    {
        if(view.Map.ExploredTerritories is not {} areas || areas.Any(t=>t==null))return false;
        bool Own(int territory) => areas.Where(t=>t.TerritoryIndex==territory).Take(2).ToArray()
            is [{Claimed:true} entry] && entry.OwnerEmpireIndex==view.Meta.EmpireIndex;
        return Own(from) && Own(to);
    }

    private static bool Linked(HexTileCompleteState a,HexTileCompleteState b) =>
        a.Neighbors!=null && !a.Neighbors.Any(n=>n==null) &&
        a.Neighbors.Where(n=>n.TileIndex==b.TileIndex).Take(2).ToArray() is [{HasRidge:false} edge] &&
        !string.IsNullOrWhiteSpace(edge.Direction) && edge.Column==b.Column && edge.Row==b.Row;

    private static bool Clear(OrderValidationReading? r,string name,ulong? unit=null) =>
        r is {Accepted:null,Conditions:null,ProviderEmpireIndex:null,CampPrice:null,
            Masks:[{EnumType:"ArmyActionFailureFlags_Part1",MaskHex:"0x0",Names:[]},
                   {EnumType:"ArmyActionFailureFlags_Part2",MaskHex:"0x0",Names:[]}]} &&
        r.Source=="ArmyActionHelper."+name && r.OwnUnitId==unit;

    internal string Hint(ToolSessionContext ctx,EmpireCompleteHumanView input,string id,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView? refreshed)
    {
        // A refresh can succeed on the same frame. Keep the session's existing
        // requirement to refresh again before any subsequent mutation.
        if(ticket is not {ActionType:"split_army",OrderType:"OrderSplitArmy",OrderResponse:"Invalid",
                PostOrderResponse:"Invalid",PostOrderResponseValue:2,Succeeded:false,IsTimeout:false,
                OutcomeKind:OrderOutcomeKind.Failed,ValidationStatus:"Rechecked",EngineFailureFlags:[],
                Message:"Order OrderSplitArmy returned Invalid. Check current player restrictions and refresh the target.",
                ValidationReadings:[var source,var common,var unit],PathResultStatus:null,FailureCode:null,
                VerificationMessage:null,EngagementReceipt:null,SubmittedTargetTile:null,SubmittedTargetKind:null,
                SubmittedVisibleSettlement:null} ||
            ticket.ActionId!=Action || ticket.ValidationFrame!=Frame ||
            !Clear(source,"FillTransferUnitFailures_SourcePart") || !Clear(common,"FillCommonArmyFailures") ||
            !Clear(unit,"FillTransferUnitFailuresPerUnit",Member) ||
            !PlayerViewBoundary.SameFrameScope(input,refreshed) || Read(ctx,input,id,cmd)!=this ||
            Read(ctx,refreshed,id,cmd) is not {} next || next.Observation-Observation!=1 ||
            next.Captured<=Captured || next.CaptureSequence.HasValue!=CaptureSequence.HasValue ||
            next.CaptureSequence<=CaptureSequence ||
            next!=(this with {Observation=next.Observation,Captured=next.Captured,CaptureSequence=next.CaptureSequence}))return "";
        return FormattableString.Invariant($" Input F{Frame} ({From%Width},{From/Width}) to ({To%Width},{To/Width}), elevation difference {Math.Abs((long)StartHeight-EndHeight)}. ")+
            "Stoppable does not confirm passage across this edge. Cause unknown. "+
            FormattableString.Invariant($"Read-only army_cursor_preview(cursor=\"Move\",armyId=\"{Army}\",units=\"{Member}\",x={To%Width},y={To/Width}).");
    }
}
