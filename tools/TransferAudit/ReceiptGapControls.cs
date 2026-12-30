using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReceiptGapControls(Action<bool,string> check)
    {
        J D(object o)=>System.Text.Json.JsonSerializer.SerializeToElement(o);
        J C(int seq,int round,bool parsed=true,int status=200,int attempts=1,string stage="")=>
            D(new{Turn=8,EmpireIndex=1,SubPhaseIndex=1,PhaseKind="Interactive",Round=round,
                CallSequence=seq,CallIndexWithinTurn=round,RequestedModel="fixture",ServedModel=status==200?"fixture":"",
                Attempts=attempts,SseChunkCount=0,StreamRequested=false,WireMatches=status==200,
                Succeeded=status==200,HttpStatusCode=status,ParseSucceeded=parsed,FinalTransportStage=stage});
        var a=C(3,1);var rejected=C(7,2,false);var later=C(11,3);
        J[] session=[a,rejected,later];
        var compared=session.Where(Valid).Skip(1).Single();
        check(compared.Equals(later) && !Valid(rejected) &&
            ReceiptBoundaryKind(a,rejected,compared)=="SkippedRejectedReply","gap.skipped-invalid-output");
        // Original reply carried in the next valid input. This does not authenticate call 7.
        const string text="fixture";
        var d=D(new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text)});
        var tool=D(new{ToolCallId="old",ToolName="read_manual",ArgumentsJson="{}",Delivery=d,OrderRows=0,
            Turn=8,EmpireIndex=1,Round=1,ProviderCallSequence=3});
        var echo=D(new{id="old",type="function",function=new{name="read_manual",arguments="{}"}});
        var doc=D(new{messages=new object[]{
            new{role="assistant",tool_calls=new[]{echo}},new{role="tool",tool_call_id="old",content=text},
            new{role="assistant",tool_calls=new[]{new{id="bad",type="function",function=new{name="end_turn",arguments="{}"}}}},
            new{role="tool",tool_call_id="bad",content="InvalidToolBatch"}}});
        var body=doc.List("messages").Single(m=>m.S("role")=="tool" && m.S("tool_call_id")=="old").S("content");
        var mirrored=doc.List("messages").SelectMany(m=>m.List("tool_calls")).Single(q=>q.S("id")=="old");
        string[] digests=[ToolDigest("old","read_manual","{}")];
        check(OneToOne([tool],digests) && Binds(tool,8,1,1,digests,new(){"read_manual"}) &&
            TypedEcho(mirrored,tool) && ContiguousToolResults(doc,[tool],1) && VerifiedBody(d,body)==text &&
            AttemptReturn(d,body,null)=="ExactToolBody" &&
            TransitRecipient(a,later,tool,session,1,body) is {Immediate:false},"gap.body-without-adjacency");
        var stopped=C(7,2,false,0,1,"AmbiguousPostSend");
        var trial=new Trial(new TransitControl([],[]));
        trial.NoteReceiptWindow(a,[a,stopped],default,[tool],2,false,0);
        check(trial.receiptWindows is [{FirstCall:7,FirstAttempts:1,ComparedCall:null,ComparedAttempts:null,
            Kind:"NoLaterValidCall",SourceInventoryBound:false,ToolRows:1,ProviderDigests:2,
            AmbiguousPostSend:true,LegacyBodies:0}],"gap.partial-source-never-restored");
        var retry=C(7,2,true,200,2);
        check(ReceiptBoundaryKind(a,retry,retry)=="SeveralAttemptsOneCall","gap.attempts-not-calls");
        check(ReceiptBoundaryKind(a,C(7,2),C(7,2))==null,"gap.interleaved-other-seats");
        check(ReceiptBoundaryKind(a,later,later)=="NonconsecutiveIndex","gap.missing-round");
        check(ReceiptBoundaryKind(a,C(7,2,false,409,1,"HttpStatus"),default)=="NoLaterValidCall","gap.409");
    }
}
