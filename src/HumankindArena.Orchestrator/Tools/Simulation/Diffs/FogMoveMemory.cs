using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Preserve the historical goal in the next opening's existing error slot.
    // The returned page can have newer sight. Only the input describes this request.
    internal static string FogMoveMemory(LlmToolCall call,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,ToolSessionContext ctx)
    {
        const string code="PlayerPathUnavailable";
        const string denial="A complete player route could not be confirmed. No order sent.";
        string raw=outcome.Feedback;
        if(call.Name!="move_army" || string.IsNullOrWhiteSpace(call.Id) ||
           ctx.InputClosed || ctx.AfterReady || ctx.ReplyOnlyGuidance ||
           outcome is not {Succeeded:false,ErrorCode:code,ReadAlert:null,March:null,SeaForecast:null,
               Feedback:{Length:>0 and <=16384},UpdatedView:{Meta:{} b} after,
               AuditedActions:[{Cmd:{ActionType:"move_army",Parameters:{Count:3} p} cmd,
                   Res:{ActionType:"move_army",Succeeded:false,OutcomeKind:OrderOutcomeKind.Failed,IsTimeout:false,
                       OrderResponse:code,OrderType:"",Message:denial,PathResultStatus:null,PostOrderResponse:null,
                       PostOrderResponseValue:null,VerificationMessage:null,FailureCode:null,EngineFailureFlags:null,
                       ValidationFrame:null,ValidationReadings:null,ValidationStatus:null,SubmittedTargetKind:null,
                       SubmittedTargetTile:null,SubmittedVisibleSettlement:null,EngagementReceipt:null} ticket}]} ||
           cmd.ActionId!=call.Id || ticket.ActionId!=call.Id ||
           input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,IsReady:false,WorldSeed:null,
               EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} a ||
           a.EmpireIndex!=ctx.EmpireIndex || a.EmpireIndex<0 || a.EmpireIndex>=a.NumberOfMajorEmpires ||
           a.Turn<1 || a.Turn!=ctx.Turn || !IdentifiedObservation(input) || a.CapturedAtUtc==default ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || !PlayerViewBoundary.SameFrameScope(input,after) ||
           !b.IsAlive || b.WorldSeed!=null || b.EmpireGuid!=a.EmpireGuid || b.BridgeVersion!=a.BridgeVersion ||
           b.NumberOfMajorEmpires!=a.NumberOfMajorEmpires || b.SandboxFrame<a.SandboxFrame ||
           !ReferenceEquals(input,after) && (!(b.SeatObservationSequence>a.SeatObservationSequence) ||
               b.CapturedAtUtc<=a.CapturedAtUtc || b.CapturedAtUtc.Offset!=TimeSpan.Zero) ||
           input.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
           input.Map is not {HexTilesIncluded:true,ExploredHexTiles:{Count:>0} cells} map ||
           map.TotalWorldTiles!=(long)a.WorldWidth*a.WorldHeight || map.ExploredTileCount!=cells.Count ||
           !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           p["armyGuid"]!=outcome.TargetKey ||
           !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
           !p.ContainsKey("maxTurns") || !MarchReading.Selected(call.ArgumentsJson,p,id,tile,a.WorldWidth,a.WorldHeight) ||
           FieldIdentity.Army(input,id) is not {OwnCondition.OwnRosterVerified:true} actor ||
           actor.TileIndex<0 || actor.TileIndex>=map.TotalWorldTiles || actor.TileIndex==tile ||
           actor.Column!=actor.TileIndex%a.WorldWidth || actor.Row!=actor.TileIndex/a.WorldWidth)return raw;

        int x=tile%a.WorldWidth,y=tile/a.WorldWidth;
        if(cells.Any(c=>c==null) ||
           cells.Where(c=>c.TileIndex==tile || c.Column==x && c.Row==y).Take(2).ToArray()
               is not [{VisibilityState:"ExploredFogged"} goal] ||
           goal.TileIndex!=tile || goal.Column!=x || goal.Row!=y ||
           cells.Count(c=>c.TileIndex==actor.TileIndex)!=1 || FieldIdentity.Visible(input,actor.TileIndex)==null)return raw;

        string core=$"ERROR [{code}] "+denial+PathFailureDetail(cmd,ticket,input);
        if(outcome.TurnAlert is {} alert){
            if(!raw.StartsWith(core,StringComparison.Ordinal))return raw;
            string tail=raw[core.Length..].TrimEnd();
            if(!ToolDeliveryProof.NoticePart(tail,false) || ReadAlertBoundary.From(tail)!=alert)return raw;
        }else if(raw!=core)return raw;

        string prefix=$"[{code} @ move_army({outcome.TargetKey})] ";
        string detail=FormattableString.Invariant($"Goal ({x},{y}), maxTurns={p["maxTurns"]}. Fogged then. No order sent. Recheck sight or a visible waypoint.");
        string full=FormattableString.Invariant($"T{a.Turn} F{a.SandboxFrame}. ")+detail;
        if(prefix.Length+full.Length<=180)return full;
        string compact=FormattableString.Invariant($"T{a.Turn} ({x},{y}) maxTurns={p["maxTurns"]}. Fogged then. No order sent. Recheck sight or a visible waypoint.");
        return prefix.Length+compact.Length<=180?compact:raw;
    }
}
