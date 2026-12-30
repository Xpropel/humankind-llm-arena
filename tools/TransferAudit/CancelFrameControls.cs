using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private static void CancelFrameControls(Action<bool,string> check)
    {
        var order=PJ(new{ActionType="configure_surrender_terms",Parameters=new{op="cancel"},ActionId="operation",
            Outcome="Applied",Succeeded=true,IsTimeout=false,OrderType="OrderDiplomaticAction",OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<string>(),
            Turn=149,EmpireIndex=0,Round=10,ReceiptId="confirmed",ToolCallId="selected"});
        var start="2026-12-01T12:01:01.0000000Z";var finish="2026-12-01T12:01:02.0000000Z";
        var tool=PJ(new{ToolName="surrender_terms",ToolCallId="selected",ReceiptId="confirmed",
            Turn=149,EmpireIndex=0,Round=10,ProviderCallSequence=39,Succeeded=true,OrderRows=1,
            VerifiedActions=1,PendingVerification=false,Delivery=new{Schema=1,InputFrame=466,ReturnedFrame=470,
            InputObservation=47,ReturnedObservation=52,InputCapturedAtUtc=start,ReturnedCapturedAtUtc=finish}});
        J Point(int n,int frame,string stage)=>PJ(new{ActionType="configure_surrender_terms",ToolName="surrender_terms",
            Stage=stage,ActionId="operation",Turn=149,Seat=0,Seq=n,SandboxFrame=frame,Sha256=new string(n==121?'1':'2',64)});
        var a=Point(121,466,"pre_action");var b=Point(122,470,"post_cancel");
        bool End(J[] pair,J o,J t)=>BoundCompletionRows(pair,o,t) is [var row] && row.I("Seq")==122;
        check(End([a,b],order,tool),"cancel.correlated");
        check(!End([a],order,tool) && !End([b],order,tool),"cancel.lost-frame");
        check(!End([a,b,b],order,tool) && !End([a,a,b],order,tool),"cancel.duplicates");
        foreach(string stage in new[]{"post_verify","post_accept","post_settle","pre_action","canceled",""})
            check(!End([a,Point(122,470,stage)],order,tool),"cancel.stage-"+stage);
        foreach(var (name,value) in new (string,object)[]{("ActionId","other"),("Outcome","PendingOrUnverified"),
            ("OrderResponse","Rejected"),("PostOrderResponse","Rejected"),("OrderType","OrderCreateBattle"),
            ("PostOrderResponseValue",0),("Turn",148),("EmpireIndex",2),("Round",9),("ReceiptId","other"),
            ("IsTimeout",true),("ToolCallId","unrelated"),("ActionType","diplomatic_action")}){
            var forged=PE(order,x=>x[name]=JsonSerializer.SerializeToNode(value));
            check(!End([a,b],forged,tool),"cancel.order-"+name);
        }
        foreach(var (name,value) in new (string,object)[]{("ToolName","city_queue"),("OrderRows",2),
            ("VerifiedActions",0),("PendingVerification",true),("Succeeded",false),("ProviderCallSequence",0),
            ("Round",9),("Turn",148),("ToolCallId","other"),("ReceiptId","other")})
            check(!End([a,b],order,PE(tool,x=>x[name]=JsonSerializer.SerializeToNode(value))),"cancel.tool-"+name);
        check(!End([a,PE(b,x=>x["Sha256"]=a.S("Sha256"))],order,tool),"cancel.identical-view");
        check(!End([a,PE(b,x=>x["Seq"]=120)],order,tool),"cancel.reversed-rows");
        check(!End([a,PE(b,x=>x["Seat"]=3)],order,tool),"cancel.other-seat");
        check(!End([a,b],PE(order,x=>x["Parameters"]!["op"]="open"),tool),"cancel.unrelated-action");
        J Meta(int f,int n,string at)=>PJ(new{Meta=new{SandboxFrame=f,SeatObservationSequence=n,CapturedAtUtc=at}});
        var before=Meta(466,47,start);var after=Meta(470,52,finish);
        check(DraftCancellationClock(tool,before,after),"cancel.clock");
        check(!DraftCancellationClock(tool,Meta(466,46,start),after),"cancel.prior-operation-same-frame");
        check(!DraftCancellationClock(tool,before,Meta(471,52,finish)),"cancel.new-frame");
        check(!DraftCancellationClock(PE(tool,x=>x["Delivery"]!["ReturnedCapturedAtUtc"]=start),before,Meta(470,52,start)),
            "cancel.equal-observation-times");
        check(!DraftCancellationClock(PE(tool,x=>x["Delivery"]!["InputCapturedAtUtc"]=finish),Meta(466,47,finish),after),
            "cancel.newer-input");
    }
}
