using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReleaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        EliminationReleaseControls(check,edit);
        DuringReleaseControls(check,edit);
        J Row(object value)=>JsonSerializer.SerializeToElement(value);
        const string reply="End request recorded for T7 E3. Engine readiness is checked separately.";
        J Gate(int seq,int frame,int seen,string id)=>Row(new{Turn=7,EmpireIndex=3,ProviderCallSequence=seq,Round=seq==431?10:3,
            ToolName="end_turn",Succeeded=true,IsEndTurnGate=true,DegradedSoftGatePass=false,GateBlockingCategories=Array.Empty<string>(),
            ErrorCode="",ToolCallId=id,ArgumentsJson="{}",StateDiffSummary=reply,
            Delivery=new{Schema=1,BodyChars=reply.Length,BodySha256=Digest(reply),InputFrame=frame,ReturnedFrame=frame,
                InputObservation=seen,ReturnedObservation=seen,InputCapturedAtUtc="2026-12-26T19:51:01Z",ReturnedCapturedAtUtc="2026-12-26T19:51:01Z"}});
        J SourceRow(J g,int phase)=>Row(new{Turn=7,EmpireIndex=3,CallSequence=g.I("ProviderCallSequence"),PhaseKind=phase==1?"Interactive":"WakeUp",
            SubPhaseIndex=phase,Round=g.I("Round"),Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
            SseChunkCount=0,RequestedModel="test",ServedModel="test",ReturnedToolDigests=new[]{ToolDigest(g.S("ToolCallId"),"end_turn","{}")}});
        var initial=Gate(431,1201,372,"first");var late=Gate(465,1290,380,"late");
        var p=SourceRow(initial,1);var q=SourceRow(late,2);
        var game=Row(new{ActionId="first",ActionType="end_turn",OrderType="OrderEmpireReady",Turn=7,EmpireIndex=3,SubPhase=99,
            Outcome="TurnControl",Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        GateRef[]? Test(J[] stages,J[] batch,J[] rows)=>EndOfTurnPhases(7,3,1138,stages,batch,rows);
        check(Test([p],[initial],[game]) is [{Kind:"Interactive",ProviderCall:431}],"37.end-first");
        check(Test([p,q],[initial,late],[game]) is [{Kind:"Interactive",Phase:1},{Kind:"WakeUp",Phase:2}],"37.end-two-valid");
        check(Test([p,q],[late,initial],[game])?.Length==2,"37.end-sequence-not-file-order");
        var again=Gate(470,1291,381,"again");
        check(Test([p,q,SourceRow(again,4)],[initial,late,again],[game])?.Length==3,"37.end-many-wakeups");
        check(Test([p,q],[initial,late],[game,game])==null && Test([p,q],[initial,late],[])==null,"37.end-orders");
        check(Test([p,q],[late],[game])==null && Test([p,p,q],[initial,late],[game])==null &&
            Test([p,q],[initial,late,late],[game])==null,"37.end-ambiguous");
        var same=Gate(465,1290,380,"first");
        check(Test([p,SourceRow(same,2)],[initial,same],[game])==null,"37.end-repeat-id");
        var waiting=edit(initial,n=>n["GateBlockingCategories"]!.AsArray().Add("Degraded:ActiveBattle:5225"));
        check(Test([p],[waiting],[game]) is [{AdvisorySource:"LegacyWaitingNotice",AdvisoryCount:1}],"37.waiting-legacy");
        foreach(string blocked in new[]{"ActiveBattle:5225","Degraded:ActiveBattle:","Degraded:ActiveBattle:0","Degraded:PendingCulture:2"})
            check(Test([p],[edit(initial,n=>n["GateBlockingCategories"]!.AsArray().Add(blocked))],[game])==null,"37.blocked-"+blocked);
        var old=edit(initial,n=>{
            foreach(string k in new[]{"InputObservation","ReturnedObservation","InputCapturedAtUtc","ReturnedCapturedAtUtc"})
                n["Delivery"]!.AsObject().Remove(k);});
        check(EndOfTurnPhases(7,3,1138,[p],[old],[game],true) is [{Clock:"FrameOnly",Observation:null}] &&
            EndOfTurnPhases(7,3,1138,[p],[old],[game],false)==null &&
            EndOfTurnPhases(7,3,1138,[p],[initial],[game],true)==null &&
            EndOfTurnPhases(7,3,1138,[p,q],[old,late],[game],true)==null,"37.frame-only-must-be-uniform");
        var modern=edit(initial,n=>n["GateDecision"]=JsonSerializer.SerializeToNode(new{Schema=1,Allowed=true,Blockers=0,
            Session="Interactive",AdvisoryCategories=new[]{"ActiveBattle"}}));
        GateRef[]? Current(J x)=>EndOfTurnPhases(7,3,1138,[p],[x],[game],false,true);
        check(Current(modern) is [{AdvisorySource:"GateDecision",AdvisoryCount:1}] && Current(initial)==null &&
            Test([p],[modern],[game])==null,"37.typed-gate");
        foreach(var (name,fn) in new (string,Action<JsonNode>)[]{
            ("block",n=>n["Blockers"]=1),("schema",n=>n["Schema"]=0),("phase",n=>n["Session"]="WakeUp"),
            ("denied",n=>n["Allowed"]=false),("category",n=>n["AdvisoryCategories"]![0]="bad\ntext")})
            check(Current(edit(modern,n=>fn(n["GateDecision"]!)))==null,"37.typed-"+name);
        foreach(var (name,fn) in new (string,Action<JsonNode>)[]{
            ("replaced",v=>v["ActionId"]="late"),("wrong-seat",v=>v["EmpireIndex"]=2),("wrong-turn",v=>v["Turn"]=8),
            ("failed",v=>v["Succeeded"]=false),("invalid",v=>v["PostOrderResponseValue"]=2),("phase",v=>v["SubPhase"]=2),
            ("type",v=>v["OrderType"]="Unrelated"),("timeout",v=>v["IsTimeout"]=true)})
            check(Test([p,q],[initial,late],[edit(game,fn)])==null,"37.release-"+name);
        foreach(var (name,fn) in new (string,Action<JsonNode>)[]{
            ("phase",v=>v["SubPhaseIndex"]=1),("kind",v=>v["PhaseKind"]="Interactive"),("rejected",v=>v["Succeeded"]=false),
            ("digest",v=>v["ReturnedToolDigests"]![0]=new string('A',64)),("seat",v=>v["EmpireIndex"]=1),("turn",v=>v["Turn"]=8),
            ("round",v=>v["Round"]=4),("http",v=>v["HttpStatusCode"]=504),("model",v=>v["ServedModel"]="other")})
            check(Test([p,edit(q,fn)],[initial,late],[game])==null,"37.end-provider-"+name);
        foreach(var (name,fn) in new (string,Action<JsonNode>)[]{
            ("gate",v=>v["IsEndTurnGate"]=false),("seat",v=>v["EmpireIndex"]=2),("turn",v=>v["Turn"]=8),
            ("degraded",v=>v["DegradedSoftGatePass"]=true),("blocked",v=>v["GateBlockingCategories"]!.AsArray().Add("Pending")),
            ("parameters",v=>v["ArgumentsJson"]=""),("body",v=>v["StateDiffSummary"]="other"),("echo",v=>v["Delivery"]!["ReturnedFrame"]=1289),
            ("clock",v=>v["Delivery"]!["InputCapturedAtUtc"]=null),("sequence",v=>v["Delivery"]!["ReturnedObservation"]=372)})
            check(Test([p,q],[initial,edit(late,fn)],[game])==null,"37.end-gate-"+name);
        check(Test([p,q],[initial,Gate(465,1200,380,"late")],[game])==null &&
            Test([p,q],[initial,Gate(465,1290,372,"late")],[game])==null,"37.end-out-of-order");
        check(Test([p,q,edit(q,v=>{v["Round"]=4;v["CallSequence"]=466;})],[initial,late],[game])==null,"37.end-not-terminal");
    }
}
