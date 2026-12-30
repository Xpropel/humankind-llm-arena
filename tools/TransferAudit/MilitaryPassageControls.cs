using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The next model call also returns tools. Its own issue list is separate
    // from the receipts for the previous response.
    static J MilitaryFixtureCall(int seq,int seat,int turn,int round,J[]? issued=null)
    {
        issued??=[FlagJson(new{ToolCallId="next-read",ToolName="view_panel",ArgumentsJson="{\"tab\":\"military\"}"})];
        return FlagJson(new{CallSequence=seq,EmpireIndex=seat,Turn=turn,Round=round,CallIndexWithinTurn=round,
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="synthetic",ServedModel="synthetic",FinishReason="tool_calls",OutputCapExceeded=false,
            PromptTokens=240,CompletionTokens=12,ParseError="",ErrorMessage="",
            SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",ReturnedToolDigests=issued.Select(t=>
                ToolDigest(t.S("ToolCallId"),t.S("ToolName"),t.S("ArgumentsJson"))).ToArray()});
    }

    // Do not seed transitProviders here. Tests independently vary raw reply
    // matching, the provider check and the signed-call constraints.
    void AddMilitaryFixturePassage(J call,bool passed=true) =>
        mixedChecks.Add(new(call.I("CallSequence"),call.I("EmpireIndex"),"Fixture",true,true,true,true,passed));
}
