using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Exercise the production resolver and digest checks against an in-memory synthetic archive.
    static void ArchiveCallControls(Action<bool,string> check)
    {
        void Test(bool ok,string id)=>check(ok,"ArchiveCall."+id);
        const string plain="turns/turn_0007/empire_1/call_03", numbered=plain+"_seq000023";
        const string request="_request.json", reply="_raw_response.json", meta="_meta.json";
        byte[] input=JsonSerializer.SerializeToUtf8Bytes(new {model="synthetic",stream=false});
        J Row(int seq,string stem,string toolId)=>JsonSerializer.SerializeToElement(new{
            Turn=7,EmpireIndex=1,CallIndexWithinTurn=3,CallSequence=seq,
            RelativePromptPath=stem+"_prompt.md",RelativeResponsePath=stem+"_response.txt",
            RelativeReasoningPath=stem+"_reasoning.md",RequestSha256=Digest(input),
            RequestedModel="synthetic",ServedModel="synthetic",FinishReason="tool_calls",
            CommandCount=1,ReturnedToolDigests=new[]{ToolDigest(toolId,"look","{}")}});
        byte[] Response(string id)=>JsonSerializer.SerializeToUtf8Bytes(new{
            model="synthetic",choices=new[]{new{finish_reason="tool_calls",message=new{
                role="assistant",tool_calls=new[]{new{id,type="function",function=new{name="look",arguments="{}"}}}}}}});
        static J Edit(J row,Action<JsonObject> change)
        {
            var obj=JsonNode.Parse(row.GetRawText())!.AsObject();
            change(obj);return JsonSerializer.SerializeToElement(obj);
        }
        static byte[] Metadata(J row)=>JsonSerializer.SerializeToUtf8Bytes(row,new JsonSerializerOptions{WriteIndented=true});

        var first=Row(11,plain,"a");
        var second=Row(23,numbered.Replace('/','\\'),"b");
        var data=new Dictionary<string,byte[]>(StringComparer.Ordinal){
            [plain+meta]=Metadata(first),[numbered+meta]=Metadata(second),
            [plain+request]=input,[numbered+request]=input,
            [plain+reply]=Response("a"),[numbered+reply]=Response("b")};
        var reads=new List<string>();
        byte[] Read(string key)
        {
            reads.Add(key);
            return data.TryGetValue(key,out var bytes)?bytes:throw new FileNotFoundException();
        }
        bool Proof(J row,params J[] ledger)
        {
            var selected=new ArchiveCallIndex(ledger).Bind(row,Read,data.ContainsKey);
            return selected.VerifiedRequest(Read).S("model")=="synthetic" && RawReply(row,selected.RawResponse(Read));
        }
        void Denied(string name,Func<bool> proof)
        {
            reads.Clear();
            bool rejected;
            try{rejected=!proof();}
            catch(Exception ex) when(ex is InvalidDataException or IOException or JsonException){rejected=true;}
            Test(rejected && !reads.Any(p=>p.StartsWith(plain+"_",StringComparison.Ordinal) &&
                !p.StartsWith(numbered+"_",StringComparison.Ordinal)),name);
        }

        // Request hashes can coincide across phases. The raw replies are still distinct.
        Test(Proof(first,first,second) && reads.SequenceEqual(new[]{plain+meta,plain+request,plain+reply}),"base");
        reads.Clear();
        Test(Proof(second,second,first) && reads.SequenceEqual(new[]{numbered+meta,numbered+request,numbered+reply}),"sequence");
        Test(Proof(second,second),"orphan-base");
        var legacy=Edit(first,n=>{n.Remove("RelativePromptPath");n.Remove("RelativeReasoningPath");n.Remove("RelativeResponsePath");});
        Test(Proof(legacy,legacy),"legacy");
        var direct=Edit(legacy,n=>n["RelativeRequestPath"]=plain+request);
        Test(Proof(direct,direct),"declared-request");
        var anotherSeat=Edit(Row(25,plain.Replace("empire_1","empire_2"),"c"),n=>n["EmpireIndex"]=2);
        var anotherTurn=Edit(Row(26,plain.Replace("turn_0007","turn_0008"),"d"),n=>n["Turn"]=8);
        reads.Clear();
        Test(Proof(first,anotherSeat,first,anotherTurn) && reads.SequenceEqual(new[]{plain+request,plain+reply}),
            "independent-slots");
        data[numbered+request]=JsonSerializer.SerializeToUtf8Bytes(new{model="synthetic",stream=false,step=2});
        var changed=Edit(second,n=>n["RequestSha256"]=Digest(data[numbered+request]).ToLowerInvariant());
        data[numbered+meta]=Metadata(changed);
        Test(Proof(changed,first,changed),"different-input");
        data[numbered+request]=input;
        data[numbered+meta]=Metadata(second);

        const string wide="turns/turn_10001/empire_1/call_123_seq1000002";
        var larger=Edit(Row(1000002,wide,"c"),n=>{n["Turn"]=10001;n["CallIndexWithinTurn"]=123;});
        data[wide+meta]=Metadata(larger);data[wide+request]=input;data[wide+reply]=Response("c");
        Test(Proof(larger,larger),"minimum-width");
        var bad=Edit(second,n=>n["CallSequence"]=22);
        Denied("stale-number",()=>Proof(bad,bad));
        Denied("duplicate-sequence",()=>Proof(second,second,second));
        Denied("unbound-ledger",()=>Proof(second,first));
        Denied("ambiguous-legacy",()=>Proof(second,legacy,second));
        var claimed=Row(23,plain,"b");
        Denied("reused-base",()=>Proof(claimed,first,claimed));
        Denied("edited-ledger",()=>Proof(Edit(second,n=>n["CommandCount"]=0),second));
        var old=Edit(legacy,n=>n["CallSequence"]=23);
        Denied("unmarked-conflict",()=>Proof(old,old));

        void InvalidPath(string name,J mutant)
        {
            // Invalid ledger names must fail before even asking about file existence.
            var index=new ArchiveCallIndex([mutant]);
            bool refused=false;
            try{
                index.Bind(mutant,_=>throw new InvalidOperationException("Unexpected archive read"),
                    _=>throw new InvalidOperationException("Unexpected archive probe"));
            }catch(InvalidDataException){refused=true;}
            Test(refused,name);
        }
        void BadField(string name,Action<JsonObject> change)=>InvalidPath(name,Edit(second,change));
        BadField("seat",n=>n["EmpireIndex"]=2);
        BadField("turn",n=>n["Turn"]=8);
        BadField("index",n=>n["CallIndexWithinTurn"]=4);
        BadField("negative-seat",n=>n["EmpireIndex"]=-1);
        BadField("zero-turn",n=>n["Turn"]=0);
        BadField("zero-index",n=>n["CallIndexWithinTurn"]=0);
        BadField("zero-sequence",n=>n["CallSequence"]=0);
        BadField("text-sequence",n=>n["CallSequence"]="23");
        BadField("missing-sequence",n=>n.Remove("CallSequence"));
        BadField("case-alias",n=>n["relativePromptPath"]=numbered+"_prompt.md");
        BadField("padded-alias",n=>n["RelativeRequestPath "]=plain+request);
        BadField("null-request",n=>n["RelativeRequestPath"]=null);
        BadField("contradictory-request",n=>n["RelativeRequestPath"]=plain+request);
        BadField("contradictory-response",n=>n["RelativeResponsePath"]=plain+"_response.txt");
        BadField("contradictory-reasoning",n=>n["RelativeReasoningPath"]=plain+"_reasoning.md");
        BadField("contradictory-raw",n=>n["RelativeRawResponsePath"]=plain+reply);
        BadField("no-anchor",n=>n.Remove("RelativePromptPath"));
        InvalidPath("duplicate-path",Parse("{\"RelativePromptPath\":\"bad\","+second.GetRawText()[1..]));
        int i=0;
        foreach(string prefix in new[]{"/"+numbered,"X:/"+numbered,"//share/"+numbered,"../"+numbered,
            numbered.Replace("/empire_1/","/../empire_1/"),numbered.Replace("/empire_1/","//empire_1/"),
            numbered.Replace("/call_","\\call_"),plain+"_seq23",plain+"_seq0000023",numbered+".",
            numbered+":stream",numbered.Replace("call_03","CALL_03"),numbered.Replace("call_03","call_003")})
            BadField("unsafe-"+(++i),n=>n["RelativePromptPath"]=prefix+"_prompt.md");

        // Keep a fully matching unsuffixed decoy throughout every missing/corrupt file check.
        data[plain+reply]=Response("b");
        foreach(string tail in new[]{meta,request,reply}){
            var bytes=data[numbered+tail];data.Remove(numbered+tail);
            Denied("missing"+tail,()=>Proof(second,first,second));
            data[numbered+tail]=bytes;
        }
        data[numbered+meta]=Metadata(first);
        Denied("other-meta",()=>Proof(second,first,second));
        data[numbered+meta]=Metadata(changed);
        Denied("other-digest-in-meta",()=>Proof(second,first,second));
        data[numbered+meta]=Encoding.UTF8.GetBytes("{\"Turn\":7,"+second.GetRawText()[1..]);
        Denied("duplicate-meta",()=>Proof(second,first,second));
        data[numbered+meta]=Metadata(second);
        data[numbered+request]=Encoding.UTF8.GetBytes(" "+Encoding.UTF8.GetString(input));
        Denied("wrong-byte-hash",()=>Proof(second,first,second));
        Test(!reads.Contains(numbered+reply),"reject-before-reply");
        data[numbered+request]=input;
        data[numbered+reply]=Response("a");
        Denied("crossed-reply",()=>Proof(second,first,second));
        data[numbered+reply]=Response("b");
        Test(Proof(second,first,second),"restored");

        // The requests, counters and returned calls coincide here. Only the
        // identifier taken from the provider envelope distinguishes the replies.
        J Remote(J row,string id)=>Edit(row,n=>{
            n["Succeeded"]=true;n["ParseSucceeded"]=true;n["HttpStatusCode"]=200;
            n["StreamRequested"]=false;n["SseChunkCount"]=0;n["WireMatches"]=true;
            n["TransportTraceVersion"]=1;n["RequestId"]=id;
        });
        var left=Remote(Row(11,plain,"b"),"sample-left");
        var right=Remote(second,"sample-right");
        J bare=Parse(Response("b"));
        J Raw(string id)=>Edit(bare,n=>n["id"]=id);
        J leftReply=Raw("sample-left");
        J rightReply=Raw("sample-right");
        data[plain+meta]=Metadata(left);data[numbered+meta]=Metadata(right);
        data[plain+reply]=JsonSerializer.SerializeToUtf8Bytes(leftReply);
        data[numbered+reply]=JsonSerializer.SerializeToUtf8Bytes(rightReply);
        Test(Proof(left,left,right) && Proof(right,left,right),"equal-tools-distinct-ids");
        data[numbered+reply]=data[plain+reply];
        Denied("swapped-equal-tools",()=>Proof(right,left,right));
        Test(!RawReply(right,Raw("SAMPLE-RIGHT")) && !RawReply(right,Raw("sample-right ")),"exact-case-and-space");
        Test(!RawReply(right,bare),"missing-provider-id");
        Test(RawReply(right,Edit(leftReply,n=>n["request_id"]="sample-right")),"preferred-request-id");
        Test(!RawReply(right,Edit(rightReply,n=>n["request_id"]="sample-left")),"wrong-preferred-id");
        Test(RawReply(right,Edit(rightReply,n=>n["request_id"]="")) &&
            RawReply(right,Edit(rightReply,n=>n["request_id"]=1)),"fallback-when-not-a-nonempty-string");
        Test(RawReply(Remote(second,""),bare) && !RawReply(Remote(second,""),rightReply),"explicit-empty");
        Test(!RawReply(Edit(right,n=>n["RequestId"]=12),rightReply),"typed-identifier");
        Test(!RawReply(Edit(right,n=>n.Remove("RequestId")),rightReply),"current-missing-id");
        Test(RawReply(Edit(right,n=>n.Remove("RequestId")),bare),"both-ids-absent");
        var oldLedger=Edit(right,n=>{n.Remove("TransportTraceVersion");n.Remove("RequestId");});
        Test(RawReply(oldLedger,bare) && RawReply(oldLedger,rightReply),"legacy-no-recorded-id");
        Test(!RawReply(Edit(right,n=>n.Remove("TransportTraceVersion")),leftReply),"historical-recorded-id");
        var stream=Edit(right,n=>n["StreamRequested"]=true);
        var chunks=Edit(right,n=>n["SseChunkCount"]=1);
        var failure=Edit(right,n=>{n["Succeeded"]=false;n["HttpStatusCode"]=502;});
        Test(!Valid(stream) && !Valid(chunks) && RemoteReplyIdMatches(stream,leftReply) &&
            RemoteReplyIdMatches(chunks,leftReply),"stream-not-eligible");
        Test(!Valid(failure) && RemoteReplyIdMatches(failure,leftReply),"failed-not-eligible");
        Test(RemoteReplyIdMatches(Edit(right,n=>n["AgyWrite"]=new JsonObject()),leftReply) &&
            RemoteReplyIdMatches(Edit(right,n=>n["CodexWrite"]=new JsonObject()),leftReply),"separate-cli-proofs");

        // Failure packaging has no response, even when an unrelated base archive
        // exists. These calls use the real resolver, not a precomputed path.
        var attempt=Edit(failure,n=>{n["RequestId"]="";n["ParseSucceeded"]=false;});
        var attemptIndex=new ArchiveCallIndex([attempt]);
        var copy=Metadata(attempt);
        data[numbered+meta]=copy;
        data.Remove(numbered+reply);
        void Optional(string test,string expected,int count=0,bool matches=true)
        {
            reads.Clear();
            var state=InspectAttemptInput(attempt,2,"BodiesInSavedInput",
                ()=>attemptIndex.Bind(attempt,Read,data.ContainsKey),data.ContainsKey,Read,
                d=>matches && d.S("model")=="synthetic");
            Test(state==(expected,count) && reads.All(p=>p==numbered+meta || p==numbered+request),
                "optional-"+test);
        }
        Optional("intact","BodiesInSavedInput",2);
        Optional("failed-binding","UnverifiedBatch",matches:false);
        data.Remove(numbered+meta);
        Optional("missing-meta","Unreadable");
        data[numbered+meta]=Encoding.UTF8.GetBytes("{");
        Optional("invalid-json","Unreadable");
        data[numbered+meta]=Metadata(right);
        Optional("wrong-meta","Unreadable");
        data[numbered+meta]=copy;
        data.Remove(numbered+request);
        Optional("missing-request","NotArchived");
        data[numbered+request]=Encoding.UTF8.GetBytes("{}");
        Optional("wrong-digest","HashMismatch");
        data[numbered+request]=input;
        Test(InspectAttemptInput(attempt,2,"ExactLocalBatch",()=>throw new UnauthorizedAccessException(),
            data.ContainsKey,Read,_=>true)==("Unreadable",0),"optional-local-denied");
        Test(InspectAttemptInput(attempt,2,"ExactLocalBatch",()=>attemptIndex.Bind(attempt,Read,data.ContainsKey),
            data.ContainsKey,Read,_=>true)==("ExactLocalBatch",2),"optional-local-restored");
    }
}
