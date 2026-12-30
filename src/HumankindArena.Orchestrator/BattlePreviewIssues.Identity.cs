using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal sealed partial class BattlePreviewIssues
{
    // Local to one invocation. Freeze only the existing marker, hashes and clocks.
    // A refresh can change the roster or visible contact across the bridge await.
    internal sealed class RequestStamp
    {
        private readonly Mark source;
        private readonly int round;
        private readonly long? sequence;
        private readonly string roster,contact;

        private RequestStamp(Mark mark,int round,long? sequence,string roster,string contact)
        {
            source=mark;this.round=round;this.sequence=sequence;
            this.roster=roster;this.contact=contact;
        }

        private static bool Pair(EmpireCompleteHumanView view,LlmToolCall call,BattlePreviewRequestDto request,
            out string roster,out string contact)
        {
            roster=contact="";
            if(view.Meta.IsReady!=false || view.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               call.ArgumentsJson is not {Length:>0 and <=512} raw || raw.Contains('\\') ||
               request.TargetArmyGuid==0 || RouteDisclosure.EndpointOptions(request.Approach) ||
               VisiblePair(view,raw,out ulong own,out int turns,out contact) is not string identity ||
               request.ArmyGuid!=own || request.Approach?.MaxTurns!=turns ||
               FieldIdentity.Army(view,own) is not {IsRetreating:false,NativeBattleIndex:null})return false;
            roster=identity;
            return true;
        }

        internal static RequestStamp? Capture(Mark? mark,ToolSessionContext ctx,LlmToolCall call,
            EmpireCompleteHumanView view,BattlePreviewRequestDto request)
        {
            try
            {
                if(mark is not {Resolved:false,City:false,Body:null,Contact:null} ||
                   mark!=BattlePreviewIssues.Capture(ctx,call,view,request) ||
                   !Pair(view,call,request,out string id,out string contact))return null;
                return new(mark,ctx.CurrentRoundIndex,view.Meta.ObservationSequence,id,contact);
            }
            catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
            {
                System.Diagnostics.Trace.TraceWarning("Omitted a battle preview input label during capture ({0}).",ex.GetType().Name);
                return null;
            }
        }

        internal bool Matches(Mark bound,ToolSessionContext ctx,LlmToolCall call,EmpireCompleteHumanView view,
            BattlePreviewRequestDto request,BattlePreviewDto preview) =>
            ctx.CurrentRoundIndex==round && view.Meta.ObservationSequence==sequence && bound.Contact==contact &&
            bound==Bind(source,ctx,call,view,request,preview) &&
            Pair(view,call,request,out string id,out string current) && id==roster && current==contact;
    }

    private static string PreviewRequestLine(ulong actor,int turns)=>
        FormattableString.Invariant($"\nRequest only. Own armyId={actor}, requested maxTurns={turns}.");

    // The two inputs identify a request, never an applied horizon or a path.
    // Do not distinguish withheld paths by RequestStatus or ApproachFailureMessage.
    internal static string RequestIdentity(RequestStamp? issued,Mark? bound,ToolSessionContext ctx,
        LlmToolCall call,EmpireCompleteHumanView view,BattlePreviewRequestDto request,
        BattlePreviewDto preview,string code,string body)
    {
        try
        {
            if(issued==null || bound is not {City:false,Resolved:false,Body:null,Contact:not null} ||
               code!="BattlePreviewUnavailable" || request.Approach?.MaxTurns is not int turns ||
               preview is not {Message:"Cannot confirm this route in the current player view.",
                   DirectPreviewMessage:"Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.",
                   DefenderSettlementGuid:null,IncludeInstantForecast:false,LockedArmies:null,ViewerDeploymentTiles:null,
                   BattleAreaTileCount:null,BattleAreaExploredTileCount:null,AttackerDeploymentTileCount:null,
                   DefenderDeploymentTileCount:null,BattleAreaTerrainSummary:null,BattleAreaTileIndices:{Count:0},
                   CapturePoints:{Count:0},Reinforcements:{Count:0},Modifiers:{Count:0},Warnings:{Count:0}} ||
               !issued.Matches(bound,ctx,call,view,request,preview))return body;

            var (error,detail)=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(preview,includeEligibility:false);
            string advice=BattleApproachFeedback.Unconfirmed(request,preview);
            if(error!=code || advice.Length==0 ||
               body!=detail+advice+InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(request,preview))return body;
            return body+PreviewRequestLine(request.ArmyGuid,turns);
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Kept the original battle preview report during verification ({0}).",ex.GetType().Name);
            return body;
        }
    }
}
