using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RelayPackingControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        int count=0;
        void Test(bool ok)=>check(ok,"268.relay.unsent-confirmation-"+(++count));
        var a=Data(new{EmpireIndex=2,Turn=9,SubPhaseIndex=1,CallIndexWithinTurn=4,Round=4,CallSequence=23,
            Succeeded=true,ParseSucceeded=true,WireMatches=true,RequestedModel=RelayModel,ServedModel=RelayModel,
            ReasoningEffort="max",MaxOutputTokens=393216,StreamRequested=false,SseChunkCount=0,HttpStatusCode=200,
            FinishReason="tool_calls",PhaseKind="Interactive",RequestSha256=Digest("prev")});
        var b=Data(new{EmpireIndex=2,Turn=9,SubPhaseIndex=1,CallIndexWithinTurn=5,Round=5,CallSequence=29,
            Succeeded=false,ParseSucceeded=false,WireMatches=false,RequestedModel=RelayModel,ParallelToolCallsWireSent=true,
            ReasoningEffort="max",MaxOutputTokens=393216,StreamRequested=false,SseChunkCount=0,HttpStatusCode=409,
            Attempts=2,FinalTransportStage="HttpStatus",PhaseKind="Interactive",RequestSha256=Digest("next"),
            CommandCount=0,ResponseChars=0,ReturnedToolDigests=Array.Empty<string>(),TransportTraceVersion=1,
            UsageReported=false,PromptUsageReported=false,CompletionUsageReported=false,
            PriorConnectionFailures=new{},TotalElapsedMs=625400,PriorHttpStatuses=new[]{502},
            PriorRetries=new[]{new{Reason="HttpStatus",HttpStatus=502,Attempt=1,AttemptMs=622974,
                PlannedDelayMs=2000,UpstreamUsageUnknown=true}}});
        var profile=Data(new{RequestTimeoutSeconds=1200,MaxRetries=5});
        Test(EmptyRelayReply(a,b));Test(RecordedPriorAttempts(b,profile));Test(!RetriesMatch(b,profile));
        foreach(var k in new[]{"Succeeded","ParseSucceeded","WireMatches","StreamRequested","UsageReported",
            "PromptUsageReported","CompletionUsageReported"})
            Test(!EmptyRelayReply(a,edit(b,n=>n[k]=true)));
        foreach(var k in new[]{"EmpireIndex","Turn","SubPhaseIndex","Round","CallIndexWithinTurn",
            "CommandCount","ResponseChars","SseChunkCount","TotalTokens","PromptTokens","CompletionTokens",
            "ReasoningTokens","MaxOutputTokens","HttpStatusCode"})
            Test(!EmptyRelayReply(a,edit(b,n=>n[k]=32)));
        foreach(var k in new[]{"RequestedModel","ServedModel","ReasoningEffort","RequestSha256","FinalTransportStage",
            "FinishReason","PhaseKind"})Test(!EmptyRelayReply(a,edit(b,n=>n[k]="other")));
        Test(!EmptyRelayReply(a,edit(b,n=>n["ReturnedToolDigests"]=new JsonArray("x"))));
        Test(!EmptyRelayReply(a,edit(b,n=>n["RequestSha256"]=Digest("prev"))));
        Test(!EmptyRelayReply(edit(a,n=>n["HttpStatusCode"]=409),b));
        Test(!RecordedPriorAttempts(edit(b,n=>n["PriorRetries"]![0]!["UpstreamUsageUnknown"]=false),profile));
        Test(!RecordedPriorAttempts(edit(b,n=>n["PriorHttpStatuses"]![0]=409),profile));
        Test(!RecordedPriorAttempts(edit(b,n=>n["Attempts"]=1),profile));
        Test(!RecordedPriorAttempts(edit(b,n=>n["TotalElapsedMs"]=300),profile));
        const string suffix="\n\n[T9 E2 turn response 5/80] 76 response(s) left including this one.";
        foreach(int size in new[]{1,7,19}){
            string[] ids=Enumerable.Range(0,size).Select(i=>"read"+i).ToArray();
            var tools=ids.Select(id=>Data(new{Turn=9,EmpireIndex=2,Round=4,ProviderCallSequence=23,ToolCallId=id,
                ToolName="view_panel",ArgumentsJson="{}",Succeeded=true,OrderRows=0,IsEndTurnGate=false,
                Delivery=new{Schema=1,BodyChars=id.Length,BodySha256=Digest(id)}})).ToArray();
            var messages=new List<object>{new{role="assistant",tool_calls=ids.Select(id=>new{id,type="function",
                function=new{name="view_panel",arguments="{}"}}).ToArray()}};
            messages.AddRange(ids.Select((id,i)=>new{role="tool",tool_call_id=id,
                content=id+(i==size-1?suffix:i%2==0?"\r\n":"")}));
            var doc=Data(new{messages,model=RelayModel,max_tokens=393216,reasoning_effort="max",thinking=new{type="enabled"},
                stream=false,parallel_tool_calls=true,tool_choice="auto",tools=new[]{new{type="function"}}});
            Test(PackedRelayReads(doc,a,tools,80));
            Test(!PackedRelayReads(doc,a,tools,81));Test(!PackedRelayReads(doc,a,tools[..^1],80));
            foreach(Action<JsonNode> change in new Action<JsonNode>[]{
                n=>n["messages"]![1]!["content"]="substituted",n=>n["messages"]![size]!["content"]=ids[^1]+suffix+" ",
                n=>n["messages"]![size]!["content"]=ids[^1]+suffix.Replace("E2","E1"),
                n=>n["messages"]![size]!["content"]=ids[^1]+suffix.Replace("76","75"),
                n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="[]",
                n=>n["messages"]![1]!["tool_call_id"]="other",n=>n["messages"]![1]!["role"]="user",
                n=>n["messages"]!.AsArray().Add(n["messages"]![1]!.DeepClone()),
                n=>n["messages"]!.AsArray().Insert(0,n["messages"]![1]!.DeepClone()),
                n=>n["parallel_tool_calls"]=false,n=>n["stream"]=true,n=>n["model"]="other",
                n=>n["max_tokens"]=777,n=>n["reasoning_effort"]="low",n=>n["thinking"]!["type"]="disabled"})
                Test(!PackedRelayReads(edit(doc,change),a,tools,80));
            foreach(Action<JsonNode> change in new Action<JsonNode>[]{
                n=>n["Succeeded"]=false,n=>n["OrderRows"]=1,n=>n["Round"]=3,n=>n["IsEndTurnGate"]=true,
                n=>n["ProviderCallSequence"]=29,n=>n["Delivery"]!["BodyChars"]=0,n=>n["EmpireIndex"]=1})
                Test(!PackedRelayReads(doc,a,[edit(tools[0],change),..tools.Skip(1)],80));
        }
    }
}
