using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void AttemptTraceControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Verify(bool value)=>check(value,"246.attempt."+(++n));
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string[] names=["Preflight","Posted","PathFailed","PathUndisclosed","PlacementNotSent","ResourceNotSent"];
        for(int mask=0;mask<64;mask++){
            bool Flag(int bit)=>(mask&(1<<bit))!=0;
            string lane=AttemptLane(Flag(0),Flag(1),Flag(2),Flag(3),Flag(4),Flag(5));
            int[] active=Enumerable.Range(0,6).Where(Flag).ToArray();
            Verify(lane==(active.Length==0?"DispatchUnknown":active.Length==1?names[active[0]]:"ConflictingMarkers"));
        }
        string body="one signed tool response\n第二行";
        var proof=D(new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body)});
        Verify(AttemptReturn(proof,body,null)=="ExactToolBody");
        Verify(AttemptReturn(proof,body+" follow-up",null)=="Unverified");
        Verify(AttemptReturn(proof,body[..^1],null)=="Unverified");
        Verify(AttemptReturn(default,body,null)=="Legacy");
        foreach(string name in new[]{"BodySha256","Schema","BodyChars"})
            Verify(AttemptReturn(edit(proof,x=>x.AsObject().Remove(name)),body,null)=="Unverified");
        foreach(string delivery in new[]{"LastBatch","TurnClosed","WakeBoundary","Pending","NoFollowingRequest",
            "RetiredView","UnboundBody","ReusedId","Ambiguous","UnboundAssistant","Unexpected"})
            Verify(AttemptReturn(proof,body,delivery)==(delivery=="Unexpected"?"Unverified":delivery));
        var a=D(new{Turn=19,EmpireIndex=2,Round=3,SubPhaseIndex=4,ActionId="A",ActionType="move_army",
            ToolCallId="id",ReceiptId="receipt"});
        var z=D(new{Turn=19,EmpireIndex=2,Round=3,ProviderCallSequence=5,ToolName="move_army",OrderRows=2,
            ToolCallId="id",ReceiptId="receipt"});
        Verify(AttemptIds(a,z,4,0,2) && AttemptIds(a,z,4,1,2));
        foreach(var tuple in new[]{(3,0,2),(-1,0,2),(4,-1,2),(4,2,2),(4,1,1),(4,0,3)})
            Verify(!AttemptIds(a,z,tuple.Item1,tuple.Item2,tuple.Item3));
        foreach(string field in new[]{"Turn","EmpireIndex","Round","ActionId","ActionType","SubPhaseIndex","ReceiptId","ToolCallId"})
            Verify(!AttemptIds(edit(a,x=>x.AsObject().Remove(field)),z,4,0,2));
        foreach(string field in new[]{"Turn","EmpireIndex","Round","ProviderCallSequence","ToolName","OrderRows","ReceiptId","ToolCallId"})
            Verify(!AttemptIds(a,edit(z,x=>x.AsObject().Remove(field)),4,0,2));
        foreach(string field in new[]{"Turn","EmpireIndex","Round","SubPhaseIndex"})
            Verify(!AttemptIds(a,edit(z,x=>x[field]=7),4,0,2));
        Verify(AttemptIds(a,edit(z,x=>x["SubPhaseIndex"]=4),4,1,2));
        Verify(!AttemptIds(a,edit(z,x=>x["ReceiptId"]="other"),4,1,2));
        Verify(!AttemptIds(a,edit(z,x=>x["ToolCallId"]="other"),4,1,2));
        var ack=D(new{Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        Verify(AttemptResponse(ack)=="Valid");
        Verify(AttemptResponse(edit(ack,x=>x["IsTimeout"]=true))!="Valid");
        Verify(AttemptResponse(edit(ack,x=>x["PostOrderResponse"]="Invalid"))=="Invalid");
        Verify(AttemptResponse(edit(ack,x=>x["PostOrderResponseValue"]=0))!="Valid");
        Verify(AttemptResponse(a)=="NoPostFields");
    }
}
