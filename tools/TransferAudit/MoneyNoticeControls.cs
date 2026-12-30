using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MoneyNoticeControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J row,J tool,J pre,J post,TargetAssessment target)
    {
        void Case(bool ok,string s)=>check(ok,"MoneyNotice."+s);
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
            " Tactical instructions from frames before T50 E2 F517 have expired. Check current controls before acting."+
            "\nAt T50 E2 F517, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
        const string tail=menu+footer;
        string prior=footer.Replace("19/80] 62","18/80] 63").Replace("F517","F514");
        J Sent(string s)=>D(new{tools=Tools(old),messages=new[]{new{role="tool",tool_call_id="earlier",content="synthetic"+s}}});
        J Next(string s)=>D(new{tools=Tools(now),messages=new object[]{
            new{role="assistant",tool_calls=new[]{new{id,type="function",function=new{name="grievance",arguments=args}}}},
            new{role="tool",tool_call_id=id,name="grievance",content=w.Body+s}}});
        var a=Call(false);var b=Call(true);var sent=Sent(prior);var received=Next(tail);
        MoneyNoticeWindow? Detect(J? first=null,J? last=null,J? earlier=null,J? next=null,
            J? detail=null,J[]? history=null,int limit=80)
        {
            var x=first??a;var y=last??b;var request=next??received;var issued=detail??tool;
            return DetectMoneyNotice(x,y,history??[x,y],earlier??sent,request,[issued],issued,
                request.List("messages").Where(q=>q.S("role")=="tool").ToArray(),w.Body,limit);
        }
        var window=Detect();
        Case(tail.Length==655 && window is {Signed:205,Added:655,Echo:{Received:166,Immediate:true}},"matched");
        Case(!ExactOrderResult(a,b,[a,b],received,[tool],tool,[received.List("messages").Last()],w.Body),"not-full");
        var plain=Next("");
        Case(Detect(next:plain)==null && ExactOrderResult(a,b,[a,b],plain,[tool],tool,[plain.List("messages").Last()],w.Body),"plain");
        int n=0;
        foreach(var bad in new[]{menu,footer,menu+tail,tail+" ",tail+"\nSUCCESS: paid",tail.Replace("F517","F518"),
              tail.Replace("E2","E1"),tail.Replace("19/80","18/80"),tail.Replace("62 response","63 response"),
              tail.Replace("AllOwnGrievancesLocked","NoActiveOwnGrievances"),tail.Replace("\n","\r\n"),tail.Replace("no tactical","tactical")})
            Case(Detect(next:Next(bad))==null,"tail-"+(++n));
        foreach(var bad in new[]{prior+" ",prior+prior,prior.Replace("F514","F517"),prior.Replace("63 response","62 response")})
            Case(Detect(earlier:Sent(bad))==null,"earlier-"+(++n));
        foreach(var mutate in new Action<JsonNode>[]{
              x=>x["Turn"]=51,x=>x["EmpireIndex"]=1,x=>x["Round"]=20,x=>x["SubPhaseIndex"]=2,
              x=>x["CallIndexWithinTurn"]=20,x=>x["ParseSucceeded"]=false,x=>x["PhaseKind"]="WakeUp",
              x=>x["ServedModel"]="elsewhere",x=>x["RequestSha256"]=a.S("RequestSha256"),
              x=>x["ExcludedTools"]!["grievance"]="wrong",x=>x["ActiveToolCount"]=3})
            Case(Detect(last:edit(b,mutate))==null,"receiver-"+(++n));
        foreach(var mutate in new Action<JsonNode>[]{
              x=>x["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}",
              x=>x["messages"]![1]!["tool_call_id"]="other",x=>x["messages"]![1]!["role"]="user",
              x=>x["messages"]!.AsArray().Add(x["messages"]![1]!.DeepClone()),
              x=>x["tools"]![0]!["function"]!["name"]="battle_command"})
            Case(Detect(next:edit(received,mutate))==null,"recipient-"+(++n));
        var later=edit(b,x=>x["CallSequence"]=167);
        Case(Detect(last:later,history:[a,edit(b,x=>x["Succeeded"]=false),later])==null && Detect(limit:81)==null &&
            Detect(detail:edit(tool,x=>x["Delivery"]!["BodySha256"]=Digest("wrong")))==null,"chain");
        var page=edit(w.After,z=>{
            z["Meta"]!["MandatoryTurnBlockers"]=JsonSerializer.SerializeToNode(new[]{new{Category="ActiveBattle",ReferenceId="123"}});
            z["EventsAndNotifications"]=JsonSerializer.SerializeToNode(new{PendingNarrativeEvents=Array.Empty<int>()});
            z["Military"]=JsonSerializer.SerializeToNode(new{ActiveBattles=new[]{new{
                BattleGuid=123,IsFinished=false,BattleState="ContenderRound",CurrentRound=0,EmpirePlayingIndex=1,
                ViewerTurn=new{EmpireIndex=2,ViewerRole="Defender",BattleState="ContenderRound",OwnContenderVerified=true,
                    RequireManualBattles=true,PlayerControlEnabled=true,ForceAIControl=false,
                    CanAcknowledgeResultNow=(bool?)null,CanContinueSiegeNow=(bool?)null}}}});
        });
        Case(MoneyNoticePassive(page,2),"own-page");
        JsonNode Fight(JsonNode x)=>x["Military"]!["ActiveBattles"]![0]!;
        foreach(var mutate in new Action<JsonNode>[]{
              x=>x["Meta"]!["MandatoryTurnBlockers"]![0]!["ReferenceId"]="999",
              x=>x["EventsAndNotifications"]!["PendingNarrativeEvents"]!.AsArray().Add(1),
              x=>x["EventsAndNotifications"]!["HasPendingNarrativeChoice"]=true,
              x=>Fight(x)["ViewerTurn"]!.AsObject().Remove("CanContinueSiegeNow"),
              x=>Fight(x)["BattleGuid"]=0,x=>Fight(x)["IsFinished"]=true,x=>Fight(x)["EmpirePlayingIndex"]=2,
              x=>Fight(x)["ViewerTurn"]!["OwnContenderVerified"]=false,x=>Fight(x)["ViewerTurn"]!["RequireManualBattles"]=false,
              x=>Fight(x)["ViewerTurn"]!["EmpireIndex"]=1,x=>Fight(x)["ViewerTurn"]!["CanAcknowledgeResultNow"]=true,
              x=>Fight(x)["ViewerTurn"]!["CanContinueSiegeNow"]=true,x=>Fight(x)["ViewerTurn"]!["ForceAIControl"]=true})
            Case(!MoneyNoticePassive(edit(page,mutate),2),"viewer-"+(++n));
        if(window==null)return;
        foreach(var variant in new[]{"good","provider","not-parsed","duplicate","different-core","unrelated","prior-gap"}){
            var trial=new Trial(new TransitControl([row],[tool]),[a,b],[pre,post]);
            trial.mixedChecks.Add(new(165,2,"Fixture",true,true,true,true,true));
            trial.mixedChecks.Add(new(166,2,"Fixture",true,true,true,true,variant!="provider"));
            trial.transitProviders.Add(165);
            if(variant!="not-parsed")trial.transitProviders.Add(166);
            trial.moneyNoticeWindows[tool]=window;
            var sample=w with{After=page,Body=variant=="different-core"?w.Body+"!":w.Body};
            trial.CheckMoneyBatch(sample,row,tool,pre,post,0,1);
            if(variant=="duplicate")trial.NoteMoneyNotice(sample,tool,pre,post);
            var result=trial.checks.Single(x=>x.Stage=="FeedbackFacts");
            var outcome=new Outcome(50,2,18,165,0,w.Kind,"grievance",517,"Match","Match",result.Status,"FullBody",true,1,1,0,514,null,null);
            var evidence=target with{Pre=variant=="prior-gap"?Digest("stale"):pre.S("Sha256"),Post=post.S("Sha256"),
                State=variant=="unrelated"?"ContextOnly":"Match"};
            trial.directTargets.Add((outcome,evidence));trial.outcomes.Add(outcome);
            string unchanged=JsonSerializer.Serialize(trial.checks);
            var resultRows=trial.MoneyNotices();
            Case(variant=="good"?resultRows is [{Call:165,Receiver:166,Links:3,SignedChars:205,AddedChars:655}]:
                resultRows.Length==0,"diagnostic-"+variant);
            Case(resultRows.SequenceEqual(trial.MoneyNotices()) && unchanged==JsonSerializer.Serialize(trial.checks) &&
                !FullyReturned(outcome) && trial.directTargets.Single().Evidence==evidence &&
                outcome.Returned==(variant=="different-core"?"UnverifiedMoneyBatch":"BoundActionCoreOnly"),"no-credit-"+variant);
        }
    }
}
