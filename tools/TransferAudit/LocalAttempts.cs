using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This channel checks a saved local input after a failed CLI attempt.
    // The provider never earns delivery credit from an archived request.
    sealed record PreparedInput(int Turn,int Seat,int Phase,int Previous,int Attempt,int Tools,
        string Packaging,int ExactBodies,bool Acknowledged,int Credited);
    readonly List<PreparedInput> preparedInputs=[];
    static bool LocalFailure(J previous,J failed)
    {
        static bool False(J row,string field)=>row.P(field).ValueKind==JsonValueKind.False;
        return UniqueKeys(previous) && UniqueKeys(failed) &&
            previous.I("EmpireIndex")>=0 && previous.I("Turn")>0 && previous.I("SubPhaseIndex")>=0 &&
            previous.I("CallSequence")>0 && previous.I("CallSequence")<failed.I("CallSequence") &&
            previous.I("Round")>0 && failed.I("Round")>1 && previous.I("Round")==failed.I("Round")-1 &&
            previous.I("CallIndexWithinTurn")>=1 && failed.I("CallIndexWithinTurn")>1 &&
            previous.I("CallIndexWithinTurn")==failed.I("CallIndexWithinTurn")-1 &&
            previous.I("Turn")==failed.I("Turn") && previous.I("EmpireIndex")==failed.I("EmpireIndex") &&
            previous.I("SubPhaseIndex")==failed.I("SubPhaseIndex") &&
            previous.S("RequestedModel")==LocalCodexModel && failed.S("RequestedModel")==LocalCodexModel &&
            failed.S("ReasoningEffort")=="max" && failed.I("MaxOutputTokens")==LocalCodexOutput &&
            failed.I("Attempts")==1 && failed.I("HttpStatusCode")==0 && failed.I("CommandCount")==0 &&
            failed.I("ResponseChars")==0 && !failed.P("CodexWrite").Known() &&
            HasRows(failed,"ReturnedToolDigests") && !failed.List("ReturnedToolDigests").Any() &&
            False(failed,"Succeeded") && False(failed,"ParseSucceeded") && False(failed,"StreamRequested") &&
            False(failed,"WireMatches") && False(failed,"UsageReported") && !failed.P("TotalTokens").Known() &&
            !failed.P("PromptTokens").Known() && !failed.P("CompletionTokens").Known() &&
            UpperDigest(failed.S("RequestSha256").ToUpperInvariant()) &&
            failed.S("FinalTransportStage").StartsWith("Codex",StringComparison.Ordinal) &&
            failed.S("FinalTransportStage")!="CodexCli";
    }

    static bool CompleteLocalBatch(J doc,J[] batch)
    {
        if(batch.Length is <1 or >64 || LocalContract(doc)==null || !ContiguousToolResults(doc,batch,1))return false;
        var messages=doc.List("messages").ToArray();
        var replies=messages.Where(m=>m.S("role")=="tool").ToLookup(x=>x.S("tool_call_id"));
        var chosen=messages.Where(m=>m.S("role")=="assistant").SelectMany(m=>m.List("tool_calls")).ToLookup(x=>x.S("id"));
        foreach(var tool in batch){
            string id=tool.S("ToolCallId");
            if(!UniqueKeys(tool) || replies[id].ToArray() is not [var reply] || chosen[id].ToArray() is not [var call] ||
                !TypedEcho(call,tool) || reply.P("name").Known() && reply.S("name")!=tool.S("ToolName") ||
                VerifiedBody(tool.P("Delivery"),reply.S("content"))==null)return false;
        }
        return true;
    }

    void NoteLocalAttempt(J prior,J failed,J[] batch)
    {
        int t=prior.I("Turn"),e=prior.I("EmpireIndex"),i=failed.I("CallIndexWithinTurn");
        if(!LocalFailure(prior,failed) || !LocalCodexReceipt(prior) ||
           !CodexProfile(AuditProfile(m.P("RedactedConfig"),e)) ||
           tools.Any(x=>x.I("ProviderCallSequence")==failed.I("CallSequence")) ||
           calls.Count(c=>c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("CallIndexWithinTurn")==i)!=1)return;
        void Record(string state,int n=0)=>preparedInputs.Add(new(t,e,prior.I("SubPhaseIndex"),prior.I("CallSequence"),
            failed.I("CallSequence"),batch.Length,state,n,false,0));
        var file=Child(FormattableString.Invariant($"turns/turn_{t:D4}/empire_{e}/call_{i:D2}_request.json"));
        try{
            if(!File.Exists(file)){Record("NotArchived");return;}
            var bytes=ReadPublishedBytes(file);
            if(!Digest(bytes).Same(failed.S("RequestSha256"))){Record("HashMismatch");return;}
            if(CompleteLocalBatch(Parse(bytes),batch))Record("ExactLocalBatch",batch.Length);
            else Record("UnverifiedBatch");
        }catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){
            Record("Unreadable");
        }
    }

    static void LocalAttemptControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        RelayPackingControls(check,edit);
        int n=0;void Test(bool ok)=>check(ok,"LocalPackaging."+(++n));
        J Val(object x)=>JsonSerializer.SerializeToElement(x);
        var prior=Val(new{CallSequence=12,Turn=19,EmpireIndex=2,SubPhaseIndex=1,Round=2,
            CallIndexWithinTurn=3,RequestedModel=LocalCodexModel});
        var fail=Val(new{CallSequence=16,Turn=19,EmpireIndex=2,SubPhaseIndex=1,Round=3,
            CallIndexWithinTurn=4,RequestedModel=LocalCodexModel,ReasoningEffort="max",MaxOutputTokens=LocalCodexOutput,
            Attempts=1,HttpStatusCode=0,CommandCount=0,ResponseChars=0,ReturnedToolDigests=Array.Empty<string>(),
            Succeeded=false,ParseSucceeded=false,StreamRequested=false,WireMatches=false,UsageReported=false,
            RequestSha256=Digest("sample"),FinalTransportStage="CodexIncompleteTurn"});
        Test(LocalFailure(prior,fail));
        foreach(var k in fail.EnumerateObject().Select(x=>x.Name))Test(!LocalFailure(prior,edit(fail,x=>x.AsObject().Remove(k))));
        foreach(string field in new[]{"TotalTokens","PromptTokens","CompletionTokens","CodexWrite"})
            Test(!LocalFailure(prior,edit(fail,x=>x[field]=1)));
        foreach(string field in new[]{"Succeeded","ParseSucceeded","WireMatches","UsageReported","StreamRequested"})
            Test(!LocalFailure(prior,edit(fail,x=>x[field]=true)));
        foreach(var field in new[]{"EmpireIndex","Turn","SubPhaseIndex","Round","CallIndexWithinTurn","Attempts","ResponseChars","CommandCount","MaxOutputTokens","HttpStatusCode"})
            Test(!LocalFailure(prior,edit(fail,x=>x[field]=9)));
        Test(!LocalFailure(prior,edit(fail,x=>x["FinalTransportStage"]="CodexCli")));
        Test(!LocalFailure(prior,edit(fail,x=>x["RequestSha256"]="not-a-digest")));
        Test(!LocalFailure(prior,edit(fail,x=>x["ReturnedToolDigests"]=new JsonArray("x"))));
        foreach(int count in new[]{1,2,9}){
            var ids=Enumerable.Range(1,count).Select(i=>"item"+i).ToArray();
            var tools=ids.Select(id=>Val(new{ToolName="read",ToolCallId=id,ArgumentsJson="{}",
                Delivery=new{Schema=1,BodyChars=id.Length,BodySha256=Digest(id)}})).ToArray();
            var messages=new List<object>{new{role="assistant",tool_calls=ids.Select(id=>new{id,type="function",
                function=new{name="read",arguments="{}"}}).ToArray()}};
            messages.AddRange(ids.Reverse().Select(id=>new{role="tool",name="read",tool_call_id=id,content=id}));
            var doc=Val(new{model=LocalCodexModel,reasoning_effort="max",max_tokens=LocalCodexOutput,stream=false,messages});
            Test(CompleteLocalBatch(doc,tools));
            foreach(Action<JsonNode> change in new Action<JsonNode>[]{
                x=>x["messages"]![1]!["content"]="substituted",x=>x["messages"]![1]!["name"]="other",
                x=>x["messages"]![1]!["tool_call_id"]="other",x=>x["messages"]![1]!["role"]="user",
                x=>x["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="[]",
                x=>x["messages"]![0]!["tool_calls"]![0]!["function"]!["name"]="other",
                x=>x["messages"]!.AsArray().Add(x["messages"]![1]!.DeepClone()),
                x=>x["messages"]!.AsArray().RemoveAt(0),x=>x["stream"]=true,x=>x["model"]="other"})
                Test(!CompleteLocalBatch(edit(doc,change),tools));
            Test(!CompleteLocalBatch(doc,[..tools,tools[0]]));
            var changed=tools.ToArray();changed[0]=edit(changed[0],x=>x["Delivery"]!["BodyChars"]=0);
            Test(!CompleteLocalBatch(doc,changed));
        }
    }
}
