using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReductionNoticeControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Case(bool value,string label)=>check(value,"agreement.reduction-envelope."+label);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string Utc(int frame)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).ToString("O");
        const string op="BreakMilitaryAgreement",name="diplomacy",id="single";
        const string args="""{"empireId":1,"action":"BreakMilitaryAgreement"}""";
        const string line="Confirmed BreakMilitaryAgreement with E1. State Peace -> Peace. Military agreement NonAggression -> Skirmish.";
        const string body="SUCCESS: "+line;
        const string last="\n\n[T48 E2 turn response 16/80] 65 response(s) left including this one.";
        const string palette="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060use_affinity\u0060]";
        const string tick="\n\n[T48 E2 turn response 17/80] 64 response(s) left including this one.";
        const string tail=palette+tick;
        string receipt=new('a',32);
        string[] original=[name,"view_panel"],mounted=[name,"view_panel","use_affinity"];
        object[] Catalog(string[] tools)=>tools.Select(k=>(object)new{type="function",function=new{name=k}}).ToArray();
        J Sent(string old)=>D(new{tools=Catalog(original),messages=new[]{new{role="tool",tool_call_id="previous",content=old}}});
        J Received(string text)=>D(new{tools=Catalog(mounted),messages=new object[]{
            new{role="assistant",tool_calls=new[]{new{id,type="function",function=new{name,arguments=args}}}},
            new{role="tool",tool_call_id=id,content=text}}});
        J Call(int sequence,int round,string[] tools)=>D(new{Turn=48,EmpireIndex=2,Round=round,CallIndexWithinTurn=round,
            SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",CallSequence=sequence,RequestedModel="offline",ServedModel="offline",
            FinishReason="tool_calls",ReturnedToolDigests=new[]{sequence==26?ToolDigest(id,name,args):ToolDigest("fresh","view_panel","{}")},Succeeded=true,
            HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,ParseSucceeded=true,WireMatches=true,
            PromptTokens=10,CompletionTokens=12,RequestSha256=Digest("offline"+sequence),ActiveTools=tools,ActiveToolCount=tools.Length});
        var before=Call(26,16,original);var next=Call(28,17,mounted);
        var sent=Sent("previous"+last);var received=Received(body+tail);
        var clean=new{UnavailableSections=Array.Empty<string>()};
        J Tool(string text)=>D(new{Turn=48,EmpireIndex=2,Round=16,ProviderCallSequence=26,OrderRows=1,VerifiedActions=1,
            Succeeded=true,PendingVerification=false,IsEndTurnGate=false,ToolName=name,ToolCallId=id,ReceiptId=receipt,ArgumentsJson=args,
            Delivery=new{Schema=1,InputFrame=67,ReturnedFrame=70,InputObservation=74,ReturnedObservation=75,
                InputCapturedAtUtc=Utc(67),ReturnedCapturedAtUtc=Utc(70),BodyChars=text.Length,BodySha256=Digest(text)},
            Observation=new{GameId="g",LoadId="l",Turn=48,EmpireIndex=2,InputFrame=67,ReturnedFrame=70,
                Input=clean,Returned=clean,ActionIds=new[]{id}}});
        var tool=Tool(body);
        int Detect(J? source=null,J? receiver=null,J[]? stream=null,J? old=null,J? envelope=null,J? item=null,
            string prefix=body,int cap=80,J[]? batch=null)
        {
            var a=source??before;var b=receiver??next;var t=item??tool;var n=envelope??received;
            return ReductionNoticeReceiver(a,b,stream??[a,b],old??sent,n,batch??[t],t,
                n.List("messages").Where(x=>x.S("role")=="tool").ToArray(),prefix,cap);
        }
        Case(body.Length==118 && tail.Length==187 && Detect()==28,"full-envelope");
        var echoed=received.List("messages").Last();
        Case(!ExactOrderResult(before,next,[before,next],received,[tool],tool,[echoed],body),"original-rejection");
        var plain=Received(body);
        Case(Detect(envelope:plain)==0 && ExactOrderResult(before,next,[before,next],plain,[tool],tool,[plain.List("messages").Last()],body),
            "preserve-clean-path");
        int k=0;
        foreach(string extra in new[]{tick,palette,tail+tick,tail+" ",tail+"\n",tail.Replace("17/80","16/80"),
            tail.Replace("64 response","65 response"),tail.Replace("E2","E1"),tail.Replace("T48","T49"),
            tail.Replace("use_affinity","trade_buy"),tail.Replace("\n","\r\n"),tail+" SUCCESS: extra",
            palette+palette+tick,tail+" Tactical instructions from earlier frames have expired."})
            Case(Detect(envelope:Received(body+extra))==0,"tail-"+(++k));
        foreach(var wrong in new[]{"previous","previous"+last+last,last+" extra",last.Replace("65 response","66 response"),
            last.Replace("E2","E1"),last.Replace("16/80","15/80")})
            Case(Detect(old:Sent(wrong))==0,"earlier-"+(++k));
        foreach(var mutate in new Action<JsonNode>[] {
             x=>x["Round"]=18,x=>x["SubPhaseIndex"]=2,x=>x["EmpireIndex"]=1,x=>x["PhaseKind"]="WakeUp",
             x=>x["Turn"]=49,x=>x["CallIndexWithinTurn"]=18,x=>x["ParseSucceeded"]=false,x=>x["ServedModel"]="other",
             x=>x["ActiveTools"]![2]="battle_command",x=>x["ActiveToolCount"]=2,x=>x["RequestSha256"]="bad"})
            Case(Detect(receiver:edit(next,mutate))==0,"next-"+(++k));
        foreach(var mutate in new Action<JsonNode>[] {
             x=>x["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}",
             x=>x["messages"]![1]!["tool_call_id"]="different",x=>x["messages"]![1]!["role"]="user",
             x=>x["messages"]!.AsArray().Add(x["messages"]![1]!.DeepClone()),
             x=>x["messages"]!.AsArray().Add(new JsonObject{["role"]="user"}),
             x=>x["tools"]![2]!["function"]!["name"]="battle_command"})
            Case(Detect(envelope:edit(received,mutate))==0,"envelope-"+(++k));
        Case(Detect(stream:[before])==0 && Detect(stream:[before,Call(27,16,original),next])==0 && Detect(cap:81)==0 &&
            Detect(item:edit(tool,x=>x["Delivery"]!["BodySha256"]=Digest("wrong")))==0 &&
            Detect(batch:[tool,tool])==0 && Detect(source:edit(before,x=>x["ReturnedToolDigests"]![0]=Digest("other")))==0,
            "immediate-single-only");

        J Snapshot(bool post)=>D(new{
            Meta=new{Turn=48,EmpireIndex=2,GameId="g",LoadId="l",SandboxFrame=post?70:67,
                CapturedAtUtc=Utc(post?70:67),SeatObservationSequence=post?75:74,NumberOfMajorEmpires=4,IsAlive=true},
            UnavailableSections=Array.Empty<string>(),Diplomacy=new{GrievanceViewerEmpireIndex=2,MajorRelations=new[]{new{
                OtherEmpireIndex=1,OtherIsAlive=true,IsFullyKnown=true,IsAtWar=false,DiplomaticState="Peace",TurnWhenStateBegun=25,
                PendingAgreementProposition=(string?)null,
                Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=1,EffectiveState="Peace",Agreement=(string?)null},
                AvailableActions=new[]{new{Action=op,IsAvailable=!post,CanAfford=true,FailureFlags="None"}},
                CurrentLevels=new{Military=post?"Skirmish":"NonAggression",Economical="TradeAll",Cultural="EnterCity",Information="ShareVision"},
                NextLevels=new{Military=post?"NonAggression":"None"}}}}});
        var p=D(new{otherEmpireIndex="1",action=op});
        var order=D(new{Turn=48,EmpireIndex=2,Round=16,SubPhase=16,SubPhaseIndex=1,PhaseKind="Interactive",
            ActionType="diplomatic_action",OrderType="OrderDiplomaticAction",ActionId=id,ToolCallId=id,ReceiptId=receipt,Parameters=p,
            Outcome="Applied",OutcomeKind=1,Succeeded=true,IsTimeout=false,PostOrderResponse="Valid",OrderResponse="Valid",
            PostOrderResponseValue=1,EngineFailureFlags=Array.Empty<string>(),FailureCode="",VerificationMessage=line});
        var w=new ActionWitness(48,2,1,16,70,"diplomatic_action","OrderDiplomaticAction",p,Parse(args),
            Snapshot(false),Snapshot(true),body,null){Primary=order};
        Case(ReadReduction(w) is {} level && ReductionText(level)==line,"levels");
        Case(ReadReduction(w with{After=edit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["CurrentLevels"]!["Cultural"]="Other")})==null &&
            ReadReduction(w with{After=edit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["NextLevels"]!["Military"]="Skirmish")})==null,
            "not-an-upgrade-or-two-tracks");
        // The direct target branch runs independently. Model only its immutable
        // result here, never infer it from the text or any later observation.
        J Stage(bool post)=>D(new{Turn=48,Seat=2,Seq=post?12:11,ActionId=id,ActionType="diplomatic_action",ToolName=name,
            Stage=post?"post_settle":"pre_action",SandboxFrame=post?70:67,Sha256=Digest(post?"end":"start")});
        void Output(string variant,bool expect)
        {
            string text=variant=="re-signed"?body.Replace("Skirmish","Other"):body;
            var t=Tool(text);
            if(variant=="alert")t=edit(t,z=>z["Delivery"]!["PanelAlert"]=new JsonObject());
            var row=variant=="false-level"?edit(order,z=>z["VerificationMessage"]=line.Replace("Skirmish","Other")):order;
            var sample=w with{Body=text,Primary=row,Delivery=variant=="no-following"?"NoFollowingRequest":null};
            var pre=Stage(false);var post=Stage(true);
            if(variant=="wrong-post")post=edit(post,z=>z["Stage"]="post_reject");
            if(variant=="wrong-viewer")pre=edit(pre,z=>z["Seat"]=3);
            if(variant=="wrong-frame")post=edit(post,z=>z["SandboxFrame"]=71);
            var trial=new Trial(new TransitControl([row],[t]),[before,next],[pre,post]);
            trial.mixedChecks.Add(new(26,2,"Fixture",true,true,true,true,variant!="source"));
            trial.mixedChecks.Add(new(28,2,"Fixture",true,true,true,true,variant!="receiver"));
            int receiver=Detect(item:t,envelope:Received(text+tail),prefix:text);
            if(receiver>0)trial.reductionSuffixes[26]=(receiver,tail.Length);
            trial.CheckValue("GameEffect",48,2,16,70,"diplomacy.Intent","true","true");
            trial.CheckValue("GameEffect",48,2,16,70,"diplomacy.Participants","true","true");
            trial.CheckReduction(sample,row,t);
            Case(trial.checks.Count==4 && trial.checks[2].Status=="Match" &&
                trial.checks[3].Status==(sample.Delivery??"MissingExactReceiver"),"original-"+variant);
            var o=new Outcome(48,2,16,26,0,"diplomatic_action",name,70,"Match","Match",trial.checks[3].Status,
                "FullBody",true,3,1,0,67,null,null);
            var proof=new TargetAssessment("Match",variant=="target"?"Other":"BothPartiesReportOneAgreementLevelReduced");
            trial.outcomes.Add(o);trial.directTargets.Add((o,proof));trial.NoteDiplomaticDetails(o,trial.checks.ToArray());
            trial.byAction[(48,2,id)]=[o];trial.queueOrderRanges[o]=(0,4);
            var detail=trial.diplomaticDetailRows.Single();
            string data=JsonSerializer.Serialize(trial.checks);
            trial.NoteReductionTranscript(sample,row,t,pre,post);
            if(variant=="ambiguous")trial.NoteReductionTranscript(sample,row,t,pre,post);
            var report=trial.ReductionNotices();
            Case(variant is "target" or "no-following"?report.Length==0:
                expect?report is [{Original:"MissingExactReceiver",Diagnostic:"SignedReductionAndMenuClock",Call:26,
                    Receiver:28,SignedChars:118,SuffixChars:187,FeedbackCredit:0}]:
                report is [{Original:"MissingExactReceiver",Diagnostic:"NoBoundReductionEnvelope",Receiver:null,
                    SignedChars:null,SuffixChars:null,FeedbackCredit:0}],"diagnostic-"+variant);
            Case(report.SequenceEqual(trial.ReductionNotices()) && data==JsonSerializer.Serialize(trial.checks) &&
                ReferenceEquals(trial.outcomes.Single(),o) && ReferenceEquals(trial.directTargets.Single().Order,o) &&
                ReferenceEquals(trial.byAction[(48,2,id)].Single(),o) && trial.queueOrderRanges[o]==(0,4) &&
                ReferenceEquals(trial.directTargets.Single().Evidence,proof) &&
                ReferenceEquals(trial.diplomaticDetailRows.Single(),detail) && detail.State=="PrimaryReceiptIncomplete",
                "no-rescore-"+variant);
        }
        Output("verified",true);
        foreach(string bad in new[]{"source","receiver","no-following","ambiguous","wrong-post","wrong-viewer","wrong-frame",
            "alert","target","false-level","re-signed"})Output(bad,false);
        DiplomaticNoticeBindingControls(check);
    }
}
