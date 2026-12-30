using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Operator timing only. This is neither an execution snapshot nor evidence of delivered content.
public sealed record DecisionViewStamp(int Schema,int Turn,int Seat,int Frame,long SeatObservation,DateTimeOffset CapturedAtUtc);

public sealed partial class LlmStreamCallResult
{
    [JsonIgnore] internal MatchTelemetryRecorder.DecisionPoint? DecisionCandidate;
}

public sealed partial class MatchTelemetryRecorder
{
    private readonly object decisionIssuer=new();

    // One local candidate per request. Never retain a DTO, a prompt or a per-seat "last" clock.
    internal sealed partial class DecisionPoint
    {
        private readonly object issuer;
        private readonly DecisionViewStamp point;
        private readonly (string Game,string Load,int Width,int Height,bool Wrap,int Seats) scope;
        private readonly int round,phase;
        private readonly string kind;

        private DecisionPoint(MatchTelemetryRecorder recorder,TurnMetaAndVictoryState m,long observation,
            int round,int phase,bool wake)
        {
            issuer=recorder.decisionIssuer;
            scope=(m.GameId,m.LoadId,m.WorldWidth,m.WorldHeight,m.WorldWrap,m.NumberOfMajorEmpires);
            point=new(1,m.Turn,m.EmpireIndex,m.SandboxFrame,observation,m.CapturedAtUtc);
            this.round=round;
            this.phase=phase;
            kind=wake?"WakeUp":"Interactive";
        }

        private bool Bound(MatchTelemetryRecorder recorder)
        {
            // LastRecordedTurn can still refer to the previous turn outside a prepared opening.
            var m=recorder._manifest;
            return ReferenceEquals(issuer,recorder.decisionIssuer) && m.PluginVersion=="0.6.20" &&
                m.GameId==scope.Game && m.LastLoadId==scope.Load && m.WorldWidth==scope.Width &&
                m.WorldHeight==scope.Height && m.WorldWrap==scope.Wrap && m.NumberOfMajorEmpires==scope.Seats &&
                m.Status=="Running" && (m.LastRecordedTurn is not int last || last<=point.Turn);
        }

        // Only the session's validated selection page. PlayerViewBoundary.Check already checked the
        // opening and every Bridge refresh. Do not reread or walk the map to record a clock.
        internal static DecisionPoint? Capture(ToolSessionContext ctx,EmpireCompleteHumanView opening,
            EmpireCompleteHumanView v,int phase,bool wake)=>CaptureCore(ctx,opening,v,phase,wake,null);

        private static DecisionPoint? CaptureCore(ToolSessionContext ctx,EmpireCompleteHumanView opening,
            EmpireCompleteHumanView v,int phase,bool wake,EndProof? proof)
        {
            if(ctx is not {InputClosed:false,LastRefreshFailed:false,
                    InFlight:null,CurrentRoundIndex:>0,Recorder:{} recorder} || phase<=0 ||
                ctx.NeedsFreshViewBeforeNextMutation!=(proof!=null) ||
                v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireGuid:>0,WorldSeed:null,
                    Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,WorldWidth:>0,WorldHeight:>0} m ||
                m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn || m.EmpireIndex>=m.NumberOfMajorEmpires ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                m.SeatObservationSequence is not long obs || obs<=0 || m.CapturedAtUtc==default ||
                m.CapturedAtUtc.Offset!=TimeSpan.Zero || m.CapturedAtUtc>DateTimeOffset.UtcNow ||
                opening?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null} first ||
                !PlayerViewBoundary.SameFrameScope(opening,v) || first.EmpireGuid!=m.EmpireGuid ||
                first.NumberOfMajorEmpires!=m.NumberOfMajorEmpires || m.SandboxFrame<first.SandboxFrame ||
                m.CapturedAtUtc<first.CapturedAtUtc || first.SeatObservationSequence is long prior &&
                    (obs<prior || obs==prior && (m.SandboxFrame!=first.SandboxFrame || m.CapturedAtUtc!=first.CapturedAtUtc) ||
                     obs>prior && m.CapturedAtUtc==first.CapturedAtUtc) ||
                v.UnavailableSections is not {Count:0} || !EmpireTurnToolSession.HasDecisionFrame(v) ||
                v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles,ExploredTerritories:not null} map ||
                map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight || map.ExploredTileCount!=tiles.Count ||
                v.DiagnosticsWarnings?.Contains("Missing explored tile metadata. Map is incomplete.")!=false ||
                v.Settlements==null || v.Technology==null || v.Economy==null || v.Religion==null ||
                v.WondersAndProjects==null)return null;
            var candidate=new DecisionPoint(recorder,m,obs,ctx.CurrentRoundIndex,phase,wake){afterNote=proof};
            return candidate.Bound(recorder)?candidate:null;
        }

        internal DecisionViewStamp? Finish(MatchTelemetryRecorder recorder,LlmCallAuditRecord r,LlmStreamCallResult result)
        {
            if(afterNote!=null && Interlocked.Exchange(ref usedNote,1)!=0)return null;
            if(!Bound(recorder) || r.Turn!=point.Turn || r.EmpireIndex!=point.Seat || r.Round!=round ||
                r.SubPhase!=phase || r.SubPhaseIndex!=phase || r.PhaseKind!=kind || r.CallSequence<=0 ||
                r.TimestampUtc.Offset!=TimeSpan.Zero || point.CapturedAtUtc>r.TimestampUtc ||
                !r.Succeeded || !r.ParseSucceeded || r.HttpStatusCode!=200 || r.WireMatches!=true ||
                r.OutputCapExceeded==true || r.RequestSha256 is not {Length:64} sha || !sha.All(char.IsAsciiHexDigitUpper) ||
                result.ToolCalls==null || result.ToolCalls.Any(t=>t==null) ||
                !EmpireTurnToolSession.HasCompleteCallEnvelope(result) ||
                result.ToolCalls.Count==0 && (r.FinishReason!="stop" || string.IsNullOrWhiteSpace(result.Content)))
                return null;
            if(afterNote!=null)
            {
                try {if(!ConfirmEnd(r,result,afterNote))return null;}
                catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    System.Diagnostics.Trace.TraceWarning("[DecisionPoint] End request could not be matched to the notebook receipt.");
                    return null;
                }
            }
            return point;
        }
    }
}
