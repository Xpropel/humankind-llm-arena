using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void AdditionalMoneyNoticeControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J row,J tool,J pre,J post,SimulationWitness left,SimulationWitness right)
    {
        void Case(bool ok,string s)=>check(ok,"AdditionalMoneyReceipt."+s);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        string id=tool.S("ToolCallId"),args=tool.S("ArgumentsJson");
        string[] old=["view_panel","grievance","end_turn"],now=["view_panel","end_turn"];
        object[] Tools(string[] names)=>names.Select(name=>(object)new{type="function",function=new{name}}).ToArray();
        J Call(bool received)=>D(new{Turn=50,EmpireIndex=2,Round=received?19:18,CallIndexWithinTurn=received?19:18,
            CallSequence=received?166:165,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
            RequestedModel="synthetic",ServedModel="synthetic",Succeeded=true,ParseSucceeded=true,WireMatches=true,
            HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",
            RequestSha256=Digest(received?"received":"sent"),PromptTokens=10,CompletionTokens=12,
            ReturnedToolDigests=new[]{received?ToolDigest("later","view_panel","{}"):ToolDigest(id,"grievance",args)},
            ActiveTools=received?now:old,ActiveToolCount=received?now.Length:old.Length,
            ExcludedTools=new{grievance=received?ConversionReason:""}});
        const string menu="\n[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: "+
            "\u0060grievance\u0060 (\u0060AllOwnGrievancesLocked(GrievanceAlreadyDemanded)\u0060) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]";
        const string footer="\n\n[T50 E2 turn response 19/80] 62 response(s) left including this one."+
            " Tactical instructions from frames before T50 E2 F517 have expired. Check current controls before acting.";
        const string tail=menu+footer;
        string prior=footer.Replace("19/80] 62","18/80] 63").Replace("F517","F514");
        J Sent(string s)=>D(new{tools=Tools(old),messages=new[]{new{role="tool",tool_call_id="earlier",content="synthetic"+s}}});
        J Next(string s)=>D(new{tools=Tools(now),messages=new object[]{
            new{role="assistant",tool_calls=new[]{new{id,type="function",function=new{name="grievance",arguments=args}}}},
            new{role="tool",tool_call_id=id,name="grievance",content=w.Body+s}}});
        var a=Call(false);var b=Call(true);var sent=Sent(prior);var received=Next(tail);
        MoneyNoticeWindow? Window(J? recipient=null,J? issued=null,J? initial=null,J? next=null,J[]? stream=null){
            var source=issued??a;var end=recipient??b;var request=next??received;
            return MoneyNoticeShape(source,end,stream??[source,end],initial??sent,request,[tool],tool,
                [request.List("messages").Last()],w.Body,80,true);
        }
        var proof=Window();
        Case(tail.Length==412 && proof is {Signed:155,Added:412,Echo:{Issued:165,Received:166,Immediate:true}},
            "ordered-links");
        Case(!ExactOrderResult(a,b,[a,b],received,[tool],tool,[received.List("messages").Last()],w.Body) &&
            DetectMoneyNotice(a,b,[a,b],sent,received,[tool],tool,[received.List("messages").Last()],w.Body,80)==null,
            "no-general-or-passive-binding");
        int index=0;
        foreach(var s in new[]{menu,footer,tail+"\n",tail+tail,tail.Replace("517","514"),tail.Replace("19/80","18/80"),
            tail.Replace("62 response","63 response"),tail.Replace("grievance","diplomacy"),tail.Replace("E2","E1"),
            tail.Replace("GrievanceAlreadyDemanded","Other"),tail+"\nSUCCESS: Paid",tail.Replace("\n","\r\n")})
            Case(Window(next:Next(s))==null,"suffix-"+(++index));
        foreach(var s in new[]{prior+" ",prior.Replace("18/80","19/80"),prior.Replace("514","517"),prior+prior})
            Case(Window(initial:Sent(s))==null,"prior-"+(++index));
        var skipped=edit(b,n=>n["CallSequence"]=167);
        Case(Window(skipped,stream:[a,edit(b,n=>n["Succeeded"]=false),skipped])==null &&
            Window(edit(b,n=>n["WireMatches"]=false))==null && Window(edit(b,n=>n["EmpireIndex"]=1))==null,
            "no-skip");
        Case(Window(next:edit(received,n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}"))==null &&
            Window(next:edit(received,n=>n["messages"]![1]!["tool_call_id"]="other"))==null &&
            Window(edit(b,n=>n["ExcludedTools"]!["grievance"]="other"))==null,"typed-return");
        if(proof==null)return;
        AddedClaimPriceControls(check,edit,w,row,tool,pre,post,left,right,a,b,sent,received,tail);
        foreach(string variant in new[]{"good","other-prior","changed-core","lose-window","provider","active","pending","events","missing"})
        {
            var trial=new Trial(new TransitControl([row],[tool]),[a,b],[pre,post]);
            trial.mixedChecks.Add(new(165,2,"Fixture",true,true,true,true,variant!="provider"));
            trial.mixedChecks.Add(new(166,2,"Fixture",true,true,true,true,true));
            if(variant!="lose-window")trial.extraClaimWindows[tool]=proof;
            var sample=variant switch{
                "other-prior"=>w with{Before=edit(w.Before,q=>q["Meta"]!["MandatoryTurnBlockers"]!.AsArray().Add(1))},
                "changed-core"=>w with{Body=w.Body+"!"},
                "active"=>w with{After=edit(w.After,q=>q["Military"]!["ActiveBattles"]!.AsArray().Add(new JsonObject()))},
                "pending"=>w with{After=edit(w.After,q=>q["EventsAndNotifications"]!["HasPendingNarrativeChoice"]=true)},
                "events"=>w with{After=edit(w.After,q=>q["EventsAndNotifications"]!["PendingNarrativeEvents"]!.AsArray().Add(1))},
                "missing"=>w with{After=edit(w.After,q=>q["Meta"]!.AsObject().Remove("MandatoryTurnBlockers"))},
                _=>w};
            trial.CheckMoneyBatch(sample,row,tool,pre,post,0,1);
            var status=trial.checks.Single(z=>z.Stage=="FeedbackFacts");
            var result=MoneyBatchTarget(sample,left,right,trial.checks.ToArray());
            Case(status.Status==(variant=="good"?"Match":variant=="changed-core"?"UnverifiedMoneyBatch":"BoundActionCoreOnly") &&
                sample.ExactReceiver==0 && result.State=="Match" &&
                result.OwnMoneyDemandSlots is {AmountInActionCore:false,PaymentEstablished:false} claim &&
                (claim.Feedback=="SignedAddedLinksWithMenuAndExpiry")==(variant=="good"),"independent-"+variant);
        }
    }
}
