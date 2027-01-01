using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only shorten the existing error slot after the separate fog ledger has processed
    // the original outcome. Never add a visible goal to the fog ledger.
    internal static string VisibleMoveMemory(LlmToolCall call,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,ToolSessionContext ctx,ToolCallAuditLine tool,string delivered,
        string history,bool primary)
    {
        const string code="PlayerPathUnavailable";
        const string denial="A complete player route could not be confirmed. No order sent.";
        if(!primary || history!=outcome.Feedback || delivered!=history || ctx.InputClosed ||
           ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed ||
           call.Name!="move_army" || string.IsNullOrWhiteSpace(call.Id) ||
           call.ArgumentsJson is not {Length:>0 and <=8192} json || json.Contains('\\') ||
           tool is not {ToolName:"move_army",ProviderCallSequence:>0,Round:>0,ErrorCode:code,
               Succeeded:false,IsEndTurnGate:false,PendingVerification:false,VerifiedActions:0,
               Delivery:{Schema:1,BodyChars:>0 and <=32768,MovementAlert:null,OrderText:null,
                   MapPage:null,ArmyPanel:null,ClosedBattle:null,
                   March:null,SeaForecast:null,Route:null,Range:null} proof} ||
           tool.ToolCallId!=call.Id || tool.ArgumentsJson!=json || tool.TargetKey!=outcome.TargetKey ||
           tool.EmpireIndex!=ctx.EmpireIndex || tool.Turn!=ctx.Turn || tool.Round!=ctx.CurrentRoundIndex ||
           delivered.Length!=proof.BodyChars || !proof.HasFullBody(delivered) ||
           outcome is not {Succeeded:false,ErrorCode:code,March:null,SeaForecast:null,Range:null,Route:null,
               UpdatedView:{Meta:{IsAlive:true,IsReady:false,WorldSeed:null} b} after,
               AuditedActions:[{Cmd:{ActionType:"move_army",Parameters:{Count:3} p} cmd,
                   Res:{ActionType:"move_army",Succeeded:false,OutcomeKind:OrderOutcomeKind.Failed,IsTimeout:false,
                       OrderResponse:code,OrderType:"",Message:denial,PathResultStatus:null,PostOrderResponse:null,
                       PostOrderResponseValue:null,VerificationMessage:null,FailureCode:null,EngineFailureFlags:null,
                       ValidationFrame:null,ValidationReadings:null,ValidationStatus:null,SubmittedTargetKind:null,
                       SubmittedTargetTile:null,SubmittedVisibleSettlement:null,EngagementReceipt:null,
                       ObservedLicenseChange:null,ObservedDisband:null,ObservedBuyout:null,ObservedTargetImpact:null,
                       ObservedTargetDeath:null,ObservedBattleMove:null,ObservedEndRound:null,ObservedEndDeployment:null,
                       ObservedWallBreach:null,ObservedPingAcknowledgement:null,ObservedAirReport:null} ticket}]} ||
           cmd.ActionId!=call.Id || ticket.ActionId!=call.Id ||
           input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,IsReady:false,WorldSeed:null,
               EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} a ||
           a.EmpireIndex!=ctx.EmpireIndex || a.EmpireIndex>=a.NumberOfMajorEmpires || a.Turn!=ctx.Turn || a.Turn<1 ||
           !IdentifiedObservation(input) || !PlayerViewBoundary.SameFrameScope(input,after) ||
           a.BridgeVersion!=b.BridgeVersion || a.EmpireGuid!=b.EmpireGuid ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || b.SandboxFrame<=a.SandboxFrame ||
           a.CapturedAtUtc==default || a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           b.CapturedAtUtc<=a.CapturedAtUtc || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
           a.ObservationSequence is <=0 || a.ObservationSequence.HasValue!=b.ObservationSequence.HasValue ||
           b.ObservationSequence<=a.ObservationSequence ||
           proof.InputFrame!=a.SandboxFrame || proof.ReturnedFrame!=b.SandboxFrame ||
           proof.InputObservation!=a.SeatObservationSequence || proof.ReturnedObservation!=b.SeatObservationSequence ||
           proof.InputCapturedAtUtc!=a.CapturedAtUtc || proof.ReturnedCapturedAtUtc!=b.CapturedAtUtc ||
           proof.InputCapturedAtUtc?.Offset!=TimeSpan.Zero || proof.ReturnedCapturedAtUtc?.Offset!=TimeSpan.Zero ||
           input.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
           input.Map is not {HexTilesIncluded:true,ExploredHexTiles:{Count:>0} cells} map ||
           map.TotalWorldTiles!=(long)a.WorldWidth*a.WorldHeight || map.ExploredTileCount!=cells.Count ||
           p.Keys.Any(k=>k is not ("armyGuid" or "tileIndex" or "maxTurns")) ||
           !ulong.TryParse(p["armyGuid"],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           id==0 || p["armyGuid"]!=tool.TargetKey ||
           !int.TryParse(p["tileIndex"],NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
           !MarchReading.Selected(json,p,id,tile,a.WorldWidth,a.WorldHeight))return history;

        try
        {
            // A failed order refresh can omit the map. Only the original page proves live sight.
            if(FieldIdentity.Army(input,id) is not {IsAutoExplore:false,GoToDestinationTileIndex:null,
                   GoToDestinationTurn:null,OwnCondition.HasGoToAction:false} army || army.TileIndex==tile ||
               FieldIdentity.Army(after,id) is not {OwnCondition.OwnRosterVerified:true} last ||
               !MovementCellsMatch(a,b,army,last,tile) || last.Units is not {Count:>0} roster ||
               roster.Count!=last.UnitsTotalCount ||
               FreeRouteRoster(input,army) is not {} members || MarchReading.RosterOf(last)==null ||
               roster.Any(u=>u?.UnitGuid is not >0) ||
               !members.SetEquals(roster.Select(u=>u.UnitGuid!.Value)) ||
               PreviewReadAdvice.OwnReadKey(input,id,army.TileIndex)==null ||
               !ClearTransitCell(input,army,false) ||
               cells.Count(h=>h.Column==army.Column && h.Row==army.Row)!=1 ||
               BriefBody(outcome) is not {} body)return history;

            static bool Ambiguous(string text) =>
                new[]{"PlayerPathUnavailable","No order sent","map_route","range:","move_army","GoTo",
                    "armyId=","Own army ","maxTurns","target (","goal ("}
                    .Any(key=>text.Contains(key,StringComparison.OrdinalIgnoreCase));
            if(outcome.ReadAlert is {} head && Ambiguous(delivered[..head.Chars]) ||
               outcome.TurnAlert is {} tail && Ambiguous(delivered[^tail.Chars..]))return history;

            string stamp=FormattableString.Invariant($"T{a.Turn} F{a.SandboxFrame}. ");
            int limit=180-$"[{code} @ move_army({tool.TargetKey})] ".Length;
            if(!RouteDisclosure.CurrentCell(input,tile))
            {
                // A signed counter update would otherwise occupy the entire first-line rejection slot.
                // Report the original sight label only. Do not seed a new goal in the fog ledger.
                if(outcome.ReadAlert is not {} before || proof is not {MovePairVersion:1,RouteAlert:null,PanelAlert:null} ||
                   a.ObservationSequence is not >0 || last.TileIndex!=army.TileIndex ||
                   last is not {IsAutoExplore:false,IsLocked:false,IsRetreating:false,GoToDestinationTileIndex:null,
                       GoToDestinationTurn:null,OwnCondition.HasGoToAction:false})return history;
                string lead=delivered[..(before.Chars-2)];
                if(!lead.StartsWith("- **Updated this turn** ",StringComparison.Ordinal) ||
                   lead.Contains('\n') || lead.Contains("EndGame=",StringComparison.OrdinalIgnoreCase))return history;
                int x=tile%a.WorldWidth,y=tile/a.WorldWidth;
                if(cells.Where(h=>h.TileIndex==tile || h.Column==x && h.Row==y).Take(2).ToArray()
                       is not [{VisibilityState:"ExploredFogged"} fog] || fog.TileIndex!=tile || fog.Column!=x || fog.Row!=y ||
                   body!=$"ERROR [{code}] "+denial+PathFailureDetail(cmd,ticket,input))return history;
                string prior=FormattableString.Invariant($"Goal ({x},{y}), maxTurns={p["maxTurns"]}. Fogged then. No order sent. Recheck sight or a visible waypoint. Prior alert.");
                if(stamp.Length+prior.Length<=limit)return stamp+prior;
                string shortPrior=FormattableString.Invariant($"T{a.Turn} ({x},{y}) maxTurns={p["maxTurns"]}. Fogged then. No order sent. Recheck sight. Prior alert.");
                return shortPrior.Length<=limit ? shortPrior : history;
            }
            if(FieldIdentity.Visible(input,tile) is not {} goal ||
               cells.Count(h=>h.Column==goal.Column && h.Row==goal.Row)!=1)return history;
            // Rebuild the exact original wording, including any optional read-only hint.
            // A marked destination can legitimately lack that hint. Never infer clearance.
            var read=PlainMoveRead.Capture(ctx,input,call.Id,cmd);
            if(read==null && goal.VisibleArmyGuid==0 && !input.Military.OwnArmies.Any(x=>x.TileIndex==tile))
                return history;
            string? hint=read?.Hint(ctx,input,call.Id,cmd,ticket);
            if(read!=null && string.IsNullOrEmpty(hint) ||
               body!=$"ERROR [{code}] "+denial+PathFailureDetail(cmd,ticket,input)+hint)return history;

            string at=FormattableString.Invariant($"({goal.Column},{goal.Row})");
            string alert=outcome.ReadAlert==null ? "" : " Prior alert.";
            string reminder=$"Goal {at} was LiveVisible. No order sent. Cause unknown. "+
                $"Read range:{tool.TargetKey}:1 for candidates, then check with map_route."+alert;
            if(stamp.Length+reminder.Length<=limit)return stamp+reminder;
            if(reminder.Length<=limit)return reminder;
            string compact=$"{at} visible then. No order sent. Cause unknown. "+
                $"range:{tool.TargetKey}:1 candidates, then map_route."+alert;
            return compact.Length<=limit ? compact : history;
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Kept the original visible move reminder ({0}).",ex.GetType().Name);
            return history;
        }
    }
}
