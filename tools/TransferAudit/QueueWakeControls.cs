using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private const string QrExampleId="11112222333344445555666677778888";
    private static (J call,J[] batch,J order,J receiver,string text) QueueWakeExample()
    {
        J Row(object x)=>JsonSerializer.SerializeToElement(x);
        J Item(string name,string key,int verified,int count,int first,int last,int start,int end,bool gate=false)=>
            Row(new{ToolName=name,ToolCallId=key,ReceiptId=verified>0?QrExampleId:"",ArgumentsJson="{}",Turn=12,EmpireIndex=1,
                ProviderCallSequence=34,Round=4,VerifiedActions=verified,OrderRows=count,IsEndTurnGate=gate,Succeeded=true,PendingVerification=false,
                GateDecision=gate?new{Schema=1,Session="Interactive",Allowed=true,Blockers=0}:null,
                Delivery=new{Schema=1,InputFrame=first,ReturnedFrame=last,InputObservation=start,ReturnedObservation=end},
                Observation=verified>0?new{GameId="fixture",LoadId="fixture-load",Turn=12,EmpireIndex=1,InputFrame=first,
                    ReturnedFrame=last,ActionIds=new[]{"queued"}}:null});
        var batch=new[]{Item("city_queue","a",1,1,87,90,39,40),Item("send_feedback","b",0,0,90,90,40,40),
            Item("save_notes","c",0,1,90,90,40,40),Item("end_turn","d",0,0,90,90,41,41,true)};
        var c=Row(new{CallSequence=34,Turn=12,EmpireIndex=1,Round=4,SubPhaseIndex=1,PhaseKind="Interactive",
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="fixture",ServedModel="fixture",ReturnedToolDigests=batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))});
        var order=Row(new{Turn=12,EmpireIndex=1,Round=4,SubPhaseIndex=1,ToolCallId="a",ReceiptId=QrExampleId,
            ActionId="queued",ActionType="enqueue_construction",OrderType="OrderEnqueueConstructible",Outcome="Applied",
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        var receiver=Row(new{CallSequence=44,Turn=12,EmpireIndex=1,Round=1,SubPhaseIndex=3,PhaseKind="WakeUp",
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="fixture",ServedModel="fixture",PreviousQueueReceiptId=QrExampleId});
        return (c,batch,order,receiver,"[Earlier queue result T12 E1 F90] cityId=405 queued=[0]=Fixture_A queueSize=1. Historical only. No action requested.");
    }

    static void QueueWakeChecks(Action<bool,string> check)
    {
        var (c,batch,order,receiver,text)=QueueWakeExample();
        J Edit(J row,Action<JsonNode> f){var x=JsonNode.Parse(row.GetRawText())!;f(x);return JsonSerializer.SerializeToElement(x);}
        J[] Change(int n,Action<JsonNode> f)=>batch.Select((x,i)=>i==n?Edit(x,f):x).ToArray();
        bool Bound(J[] set,J? call=null,J? o=null)=>QueueWakeScope(call??c,set,set[0],o??order,87,90,"fixture","fixture-load");
        check(Bound(batch) && QueueWakeText(12,1,90," cityId=405 queued=[0]=Fixture_A queueSize=1")==text,"231.queue-source");
        check(!Bound(batch[..3]) && !Bound([batch[0],batch[2],batch[1],batch[3]]) &&
            !Bound(Change(0,n=>n["ArgumentsJson"]="{ }")),"231.queue-order");
        check(!Bound(Change(3,n=>n["GateDecision"]!["Blockers"]=1)) && !Bound(Change(3,n=>n["Succeeded"]=false)) &&
            !Bound(Change(3,n=>n["GateDecision"]!["Allowed"]=false)) && !Bound(Change(3,n=>n["GateDecision"]!["Session"]="WakeUp")),
            "231.queue-closed-main");
        check(!Bound(Change(3,n=>n["Delivery"]!["ReturnedFrame"]=91)) && !Bound(Change(3,n=>n["Delivery"]!["InputObservation"]=40)) &&
            !Bound(Change(0,n=>n["Delivery"]!["ReturnedObservation"]=39)) &&
            !Bound(Change(0,n=>n["Delivery"]!["InputObservation"]=38.5)),"231.queue-ordered-clock");
        check(!Bound(Change(0,n=>n["Observation"]!["LoadId"]="other")) &&
            !Bound(Change(0,n=>n["Observation"]!["GameId"]="other")) &&
            !Bound(Change(0,n=>n["Observation"]!["ActionIds"]![0]="other")) &&
            !Bound(Change(2,n=>n["VerifiedActions"]=1)),"231.queue-owner-and-cardinality");
        check(!Bound(batch,Edit(c,n=>n["SubPhaseIndex"]=2)) && !Bound(batch,Edit(c,n=>n["WireMatches"]=false)) &&
            !Bound(batch,o:Edit(order,n=>n["OrderType"]="OrderRemoveConstruction")) &&
            !Bound(batch,o:Edit(order,n=>n["ReceiptId"]="bad")),"231.queue-origin");
        J RequestRow(string body,string role)=>JsonSerializer.SerializeToElement(new{messages=new[]{new{role,content=body}}});
        bool Ok(J dest,string? body=null,string role="user")=>QueueWakeDelivery(batch[0],dest,RequestRow(body??text,role),text)=="Match";
        check(Ok(receiver) && Ok(receiver,"fixture\r\n"+text+"\n"),"231.queue-received");
        check(!Ok(Edit(receiver,n=>n["PreviousQueueReceiptId"]="")) && !Ok(Edit(receiver,n=>n["PreviousQueueReceiptId"]="wrong")) &&
            !Ok(Edit(receiver,n=>n["CallSequence"]=34)) && !Ok(Edit(receiver,n=>n["EmpireIndex"]=2)) &&
            !Ok(Edit(receiver,n=>n["Turn"]=13)) && !Ok(Edit(receiver,n=>n["Round"]=2)) &&
            !Ok(Edit(receiver,n=>n["SubPhaseIndex"]=1)) && !Ok(Edit(receiver,n=>n["PhaseKind"]="Interactive")),"231.queue-destination");
        check(!Ok(Edit(receiver,n=>n["ParseSucceeded"]=false)) && !Ok(Edit(receiver,n=>n["WireMatches"]=false)) &&
            !Ok(Edit(receiver,n=>n["Succeeded"]=false)) && !Ok(receiver,role:"assistant") && !Ok(receiver,role:"tool"),"231.queue-transport");
        check(!Ok(receiver,"") && !Ok(receiver,text+"\n"+text) && !Ok(receiver,text+"\nother") &&
            !Ok(receiver,QrExampleId+"\n"+text) && !Ok(receiver,text.Replace("F90","F89")) &&
            !Ok(receiver,text.Replace("[0]","[1]")) && !Ok(receiver,text.Replace("cityId=405","cityId=406")),"231.queue-exact");
        const string battle="22223333444455556666777788889999",agreement="33334444555566667777888899990000";
        const string b="[Earlier battle result T12 E1 F89] fixture",d="[Earlier agreement result T12 E1 F86] fixture";
        var partners=Edit(receiver,n=>{n["PreviousRoundReceiptId"]=battle;n["PreviousAgreementReceiptIds"]=new JsonArray(agreement);});
        check(Ok(partners,text+"\n\n"+d+"\n\n"+b+"\n") && !Ok(partners,text+"\n"+b) &&
              !Ok(partners,b+"\n"+text+"\n"+d) && !Ok(receiver,b+"\n"+text) &&
              !Ok(partners,text+"\n"+b+"\n"+d),"231.queue-companion-order");
    }
}
