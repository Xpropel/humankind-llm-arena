using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CivicClockControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string id="law-id",name="enact_civic",args="{}",body="SUCCESS: test";
        const string prior="before\n\n[T20 E1 turn response 4/80] 77 response(s) left including this one.";
        const string tag="\n\n[T20 E1 turn response 5/80] 76 response(s) left including this one.";
        J Call(int seq,int round)=>Data(new{Turn=20,EmpireIndex=1,CallSequence=seq,Round=round,SubPhaseIndex=1,
            PhaseKind="Interactive",ServedModel="relay",RequestedModel="relay",Succeeded=true,ParseSucceeded=true,
            HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,CallIndexWithinTurn=round,
            FinishReason="tool_calls",ReturnedToolDigests=new[]{ToolDigest(id,name,args)}});
        var tool=Data(new{ToolCallId=id,ToolName=name,ArgumentsJson=args,Turn=20,EmpireIndex=1,Round=4,
            ProviderCallSequence=30,OrderRows=1,Succeeded=true,IsEndTurnGate=false,Delivery=new{Schema=1,
                BodyChars=body.Length,BodySha256=Digest(body),OrderText=new{Schema=1,Action="activate_civic"}}});
        var a=Call(30,4);var b=Call(32,5);
        J Sent(string text)=>Data(new{messages=new[]{new{role="tool",content=text}}});
        J Next(string text)=>Data(new{messages=new object[]{new{role="assistant",tool_calls=new[]{
            new{id,type="function",function=new{name,arguments=args}}}},new{role="tool",tool_call_id=id,content=text}}});
        J request=Next(body+tag);
        bool Bound(J? x=null,J? y=null,J? t=null,J? send=null,J? next=null,int cap=80,string prefix=body,
            J[]? stream=null,J[]? batch=null,J[]? rows=null)
        {
            var n=next??request;
            return ClockedCivicResult(x??a,y??b,stream??[x??a,y??b],send??Sent(prior),n,batch??[t??tool],
                t??tool,rows??[n.List("messages").Last()],prefix,cap);
        }
        check(Bound(),"268.civic.sample");
        int index=0;
        void Deny(bool value)=>check(!value,"268.civic.clock-negative-"+index++);
        foreach(string extra in new[]{tag+tag,tag+" ",tag+"\n",tag.Replace("E1","E2"),tag.Replace("20","21"),
                   tag.Replace("5/","4/"),tag.Replace("/80","/81"),tag.Replace("76","75"),tag[..^1],tag.Replace("\n","\r\n"),
                   tag.Replace("turn","reply")," "+tag,"\n"+tag,"",tag+" SUCCESS",tag+" [new]",tag+"\u200B"})
            Deny(Bound(next:Next(body+extra)));
        foreach(string p in new[]{prior+tag,prior+prior,prior.Replace("4/","3/"),prior.Replace("77","76"),
                   prior.Replace("20","19"),prior.Replace("E1","E0"),prior+" ",prior.Replace("80","60"),""})
            Deny(Bound(send:Sent(p)));
        foreach(int n in new[]{0,5,6,30,79,81,101})Deny(Bound(cap:n));
        Deny(Bound(prefix:body+"x"));Deny(Bound(stream:[a,Call(31,5),b]));
        Deny(Bound(batch:[tool,tool]));Deny(Bound(batch:[]));Deny(Bound(rows:[]));
        foreach(var bad in new[]{edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest("other")),
            edit(tool,n=>n["Delivery"]!["BodyChars"]=7),edit(tool,n=>n["Delivery"]!["OrderText"]!["Action"]="other"),
            edit(tool,n=>n["ProviderCallSequence"]=32),edit(tool,n=>n["OrderRows"]=2),
            edit(tool,n=>n["Succeeded"]=false),edit(tool,n=>n["IsEndTurnGate"]=true),
            edit(tool,n=>n["ToolName"]="trade_buy"),edit(tool,n=>n["ArgumentsJson"]="bad")})Deny(Bound(t:bad));
        foreach(var bad in new[]{edit(b,n=>n["ServedModel"]="other"),edit(b,n=>n["EmpireIndex"]=2),
            edit(b,n=>n["CallIndexWithinTurn"]=6),edit(b,n=>n["SubPhaseIndex"]=2),edit(b,n=>n["Turn"]=21),
            edit(b,n=>n["PhaseKind"]="WakeUp"),edit(b,n=>n["ParseSucceeded"]=false),
            edit(b,n=>n["HttpStatusCode"]=409),edit(b,n=>n["Round"]=6)})Deny(Bound(y:bad));
        Deny(Bound(next:edit(request,n=>n["messages"]![1]!["name"]="other")));
        Deny(Bound(next:edit(request,n=>n["messages"]![1]!["tool_call_id"]="other")));
        Deny(Bound(next:edit(request,n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="bad")));
        Deny(Bound(next:edit(request,n=>n["messages"]!.AsArray().Add(n["messages"]![1]!.DeepClone()))));
        Deny(Bound(next:edit(request,n=>n["messages"]!.AsArray().Add(new JsonObject{["role"]="user"}))));

        // A queued build and a buyout can precede the civic on the same turn.
        // Only an exact, consecutive, complete batch can bind the clocked reply.
        string[] names=["city_queue","city_buyout",name],ids=["q","buy",id],copies=["queued","bought",body];
        string StampFor(int i)=>new DateTimeOffset(2026,1,1,10,0,i,TimeSpan.Zero).ToString("o");
        J Sibling(int i)=>Data(new{ToolCallId=ids[i],ToolName=names[i],ArgumentsJson=args,Turn=20,EmpireIndex=1,Round=4,
            ProviderCallSequence=30,OrderRows=1,Succeeded=true,IsEndTurnGate=false,ErrorCode="",ReceiptId=(i+1).ToString("x32"),
            VerifiedActions=1,PendingVerification=false,Observation=new{GameId="fixture",LoadId="local",Turn=20,EmpireIndex=1,
                InputFrame=10+i,ReturnedFrame=11+i,ActionIds=new[]{i==0?"q_0":ids[i]}},
            Delivery=new{Schema=1,BodyChars=copies[i].Length,BodySha256=Digest(copies[i]),InputFrame=10+i,ReturnedFrame=11+i,
                InputObservation=20+i,ReturnedObservation=21+i,InputCapturedAtUtc=StampFor(i),ReturnedCapturedAtUtc=StampFor(i+1),
                OrderText=i==2?new{Schema=1,Action="activate_civic"}:null}});
        J[] sibs=[Sibling(0),Sibling(1),Sibling(2)];
        var src=edit(a,n=>n["ReturnedToolDigests"]=JsonSerializer.SerializeToNode(
            ids.Select((v,i)=>ToolDigest(v,names[i],args)).ToArray()));
        var msgs=Data(new{messages=new object[]{new{role="assistant",tool_calls=ids.Select((v,i)=>new{id=v,type="function",
            function=new{name=names[i],arguments=args}}).ToArray()},new{role="tool",tool_call_id="q",content=copies[0]},
            new{role="tool",tool_call_id="buy",content=copies[1]},new{role="tool",tool_call_id=id,content=body+tag}}});
        bool Linked(J[]? batch=null,J? next=null,J? origin=null)
        {
            var items=batch??sibs;
            return Bound(x:origin??src,t:items[^1],next:next??msgs,batch:items);
        }
        check(Linked(),"269.civic.multiple-orders");
        int multi=0;
        void NoLink(bool ok)=>check(!ok,"269.civic.mixed-rejected-"+multi++);
        for(int j=0;j<3;j++)
        {
            foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
                n=>n["Succeeded"]=false,n=>n["Round"]=3,n=>n["EmpireIndex"]=2,n=>n["Turn"]=19,
                n=>n["IsEndTurnGate"]=true,n=>n["ProviderCallSequence"]=31,n=>n["VerifiedActions"]=0,
                n=>n["OrderRows"]=2,n=>n["PendingVerification"]=true,n=>n["ErrorCode"]="stale",
                n=>n["ReceiptId"]="",n=>n["Observation"]!["ActionIds"]![0]="foreign",
                n=>n["Observation"]!["Turn"]=0,n=>n["Observation"]!["GameId"]="another",
                n=>n["Observation"]!["LoadId"]="next",n=>n["Observation"]!["EmpireIndex"]=0,
                n=>n["Delivery"]!["BodyChars"]=1,n=>n["Delivery"]!["BodySha256"]=Digest("other"),
                n=>n["Delivery"]!["ReturnedFrame"]=5,n=>n["Delivery"]!["ReturnedObservation"]=12,
                n=>n["Delivery"]!["InputCapturedAtUtc"]=StampFor(4),n=>n["Delivery"]!["InputObservation"]=0,
                n=>n["Delivery"]!["InputFrame"]=9,n=>n["Observation"]!["ReturnedFrame"]=1})
            {
                var wrong=sibs.ToArray();wrong[j]=edit(wrong[j],mutate);NoLink(Linked(wrong));
            }
            NoLink(Linked(next:edit(msgs,n=>n["messages"]![j+1]!["content"]="other")));
            NoLink(Linked(next:edit(msgs,n=>n["messages"]![j+1]!["name"]="other")));
            NoLink(Linked(next:edit(msgs,n=>n["messages"]![0]!["tool_calls"]![j]!["function"]!["arguments"]="[]")));
            NoLink(Linked(next:edit(msgs,n=>n["messages"]![j+1]!["tool_call_id"]="foreign")));
            NoLink(Linked(origin:edit(src,n=>n["ReturnedToolDigests"]![j]=Digest("other"))));
        }
        NoLink(Linked([sibs[1],sibs[0],sibs[2]]));
        NoLink(Linked([sibs[0],sibs[0],sibs[2]]));
        NoLink(Linked([sibs[0],edit(sibs[1],n=>n["ReceiptId"]=sibs[0].S("ReceiptId")),sibs[2]]));
        NoLink(Linked([sibs[0],edit(sibs[1],n=>n["Delivery"]!["InputObservation"]=19),sibs[2]]));
        NoLink(Linked([sibs[0],edit(sibs[1],n=>n["Delivery"]!["InputCapturedAtUtc"]=StampFor(0)),sibs[2]]));
        NoLink(Linked(next:edit(msgs,n=>n["messages"]!.AsArray().Insert(0,n["messages"]![1]!.DeepClone()))));
        NoLink(Linked(next:edit(msgs,n=>n["messages"]!.AsArray().Add(n["messages"]![3]!.DeepClone()))));
        NoLink(Linked(next:edit(msgs,n=>n["messages"]![1]!["content"]=copies[0]+tag)));
        NoLink(Linked(next:edit(msgs,n=>n["messages"]![3]!["content"]=body+prior)));
        NoLink(Linked(origin:edit(src,n=>{
            n["ReturnedToolDigests"]![0]=ToolDigest("buy","city_buyout",args);
            n["ReturnedToolDigests"]![1]=ToolDigest("q","city_queue",args);
        })));
    }
}
