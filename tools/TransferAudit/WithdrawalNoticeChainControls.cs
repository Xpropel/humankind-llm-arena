using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Extends the existing synthetic single-defense fixture, without changing its old assertions.
    static void ExitControls(ActionWitness original,J ledger,J firstTool,J early,J late,Action<bool,string> check)
    {
        static J Data(object x)=>JsonSerializer.SerializeToElement(x);
        static J Edit(J v,Action<JsonNode> mutate){
            var n=JsonNode.Parse(v.GetRawText())!;mutate(n);return Parse(n.ToJsonString());
        }
        static JsonNode AtNotice(JsonNode n)=>n["EventsAndNotifications"]!["RecentNotifications"]![1]!;
        static JsonNode NativeNote(JsonNode n)=>n["Seats"]![0]!["Simulation"]!["Aftermath"]![0]!;
        static SimulationWitness Read(J sample){
            var sim=sample.List("Seats").First().P("Simulation");
            return new(50,2,sample.I("Frame"),10,8,1000,sim,Digest(sim.GetRawText()),sample);
        }
        void Case(bool ok,string label)=>check(ok,"WithdrawalPin."+label);
        var time=DateTimeOffset.UnixEpoch.AddDays(2);
        string token=Digest("test-only");
        var source=original with {After=Edit(original.After,n=>{
            AtNotice(n)["Flags"]="None";AtNotice(n)["Channel"]="Warfare";
            n["Military"]!["ReportAcknowledgements"]![0]!["ReportId"]=token;
        })};
        var before=source.After;
        var after=Edit(before,n=>{
            n["Meta"]!["SandboxFrame"]=106;n["Meta"]!["SeatObservationSequence"]=15;
            n["Meta"]!["CapturedAtUtc"]=time.AddSeconds(8);
            n["Military"]!["ReportAcknowledgements"]=new JsonArray();
            AtNotice(n)["Status"]="Dismissed";
        });
        var finished=Edit(late,n=>{
            n["Frame"]=106;n["Seats"]![0]!["Simulation"]!["Frame"]=107;
            n["BeganUtc"]=time.AddSeconds(6);n["Utc"]=time.AddSeconds(7);
            NativeNote(n)["State"]="Dismissed";
        });
        const string action="ack_battle_aftermath",order="OrderChangeNotificationStatus",id="ack-1";
        const string text="The same battle notification is now Dismissed. No battle orders were issued. [Stage=PinDismissed; DistinctFrom=OrderBattleResultAcknowledge,TurnRelease]";
        var args=Data(new {reportId=token});
        var ticket=Edit(source.Primary,n=>{
            n["ActionType"]=action;n["OrderType"]=order;n["ActionId"]=id;n["VerificationMessage"]=text;
        });
        var lastRow=Edit(ledger,n=>{
            n["ActionType"]=action;n["OrderType"]=order;n["ActionId"]=id;n["VerificationMessage"]=text;
            n["ToolCallId"]=id;n["ReceiptId"]="next";n["Round"]=2;n["Parameters"]=JsonNode.Parse(args.GetRawText());
        });
        var second=new ActionWitness(50,2,1,2,106,action,order,args,args,before,after,"SUCCESS: "+text,null){Primary=ticket};
        J Pick(bool gone)=>Data(new{UnavailableSections=Array.Empty<string>(),Selections=new[]{
            new{ActionId=id,Battle=6001,Status=gone?"Dismissed":"None",ObservedAtTurn=50,SameNotification=true,Pending=!gone}}});
        var lastTool=Data(new{ToolName="acknowledge_report",Succeeded=true,OrderRows=1,VerifiedActions=1,PendingVerification=false,
            ProviderCallSequence=25,SubPhaseIndex=1,Turn=50,EmpireIndex=2,Round=2,ToolCallId=id,ReceiptId="next",
            ArgumentsJson=args.GetRawText(),Delivery=new{Schema=1,InputFrame=103,ReturnedFrame=106,
                InputObservation=13,ReturnedObservation=15,InputCapturedAtUtc=time.AddSeconds(5),ReturnedCapturedAtUtc=time.AddSeconds(8),
                BodyChars=second.Body.Length,BodySha256=Digest(second.Body)},
            Observation=new{Turn=50,EmpireIndex=2,GameId="synthetic",LoadId="one",InputFrame=103,ReturnedFrame=106,
                ActionIds=new[]{id},Input=Pick(false),Returned=Pick(true)}});
        ExitLeg? ReadLeg(bool ack,ActionWitness? input=null,J? audit=null,J? tool=null,J? start=null,J? end=null,
            bool drift=false,bool stale=false,bool overlap=false)
        {
            var w=input??(ack?second:source);var a=Read(start??(ack?late:early));var b=Read(end??(ack?finished:late));
            var timeline=new Dictionary<(int,int),List<J>>{[(50,a.Frame)]=[a.Snapshot],[(50,b.Frame)]=[b.Snapshot]};
            if(overlap)timeline[(50,b.Frame)].Add(Data(new{BeganUtc=time.AddSeconds(4),Utc=time.AddSeconds(9)}));
            var proof=new TargetAssessment(ack?"Match":"Unavailable",ack?"OwnAftermathNotification":"NoRetainedContender",
                Digest(w.Before.GetRawText()),Digest(w.After.GetRawText()),a.NativeSha256,b.NativeSha256);
            if(drift)proof=proof with{State="ContextOnly"};
            if(stale)proof=proof with{NativeAfter=Digest("stale")};
            return ExitRead(w,audit??(ack?lastRow:ledger),tool??(ack?lastTool:firstTool),proof,a,b,timeline,ack?0:25);
        }
        var first=ReadLeg(false);var last=ReadLeg(true);
        Case(first!=null && last!=null,"bound-both");
        if(first==null || last==null)return;
        bool Link(ExitLeg one,ExitLeg two)=>ExitLinked(one,two,[ledger,lastRow]);
        Case(Link(first,last),"identical-handoff");
        Case(CommandTarget(source,Read(early),Read(late)) is {State:"Unavailable",Evidence:"NoRetainedContender"},
            "strict-target-stays-unavailable");
        Case(!Link(first,last with{Key=last.Key with{Notice=123}}),"notice-switch");
        Case(!Link(first,last with{Key=last.Key with{Handle=Digest("different")}}),"pin-switch");
        Case(!Link(first,last with{Key=last.Key with{Battle="6002"}}),"battle-switch");
        Case(!Link(first,last with{Key=last.Key with{Scope=last.Key.Scope with{Load="another"}}}),"reload");
        Case(!Link(first,last with{Key=last.Key with{Scope=last.Key.Scope with{Seat=1}}}),"other-viewer");
        Case(!Link(first,last with{Key=last.Key with{Scope=last.Key.Scope with{Turn=51}}}),"another-turn");
        Case(!Link(first,last with{Key=last.Key with{Scope=last.Key.Scope with{Empire="99"}}}),"seat-rebound");
        Case(!Link(first,last with{Key=last.Key with{Scope=last.Key.Scope with{Token="other"}}}),"native-rebound");
        Case(!Link(first,last with{Source=26}),"not-the-receiver");
        Case(!Link(first,last with{Round=3}),"round-gap");
        Case(!Link(first,last with{Action=first.Action}),"action-reused");
        Case(!ExitLinked(first,last,[ledger,lastRow,ledger]),"another-order");
        var recaptured=last.Start with{Obs=14,Captured=last.Start.Captured.AddTicks(1),View=Digest("new")};
        Case(Link(first,last with{Start=recaptured}),"fresh-view-same-sample");
        Case(!Link(first,last with{Start=recaptured with{Simulation=Digest("new")}}),"same-frame-different-sample");
        Case(!Link(first,last with{Start=recaptured with{Obs=12}}),"observation-reversed");
        Case(!Link(first,last with{Start=recaptured with{Captured=first.End.Captured}}),"ambiguous-capture");
        var advanced=recaptured with {Frame=104,Began=time.AddMilliseconds(5200),End=time.AddMilliseconds(5400),
            Captured=time.AddMilliseconds(5500),Simulation=Digest("intermediate")};
        Case(Link(first,last with{Start=advanced}),"later-separate-frame");
        Case(!Link(first,last with{Start=advanced with{Began=first.End.Captured}}),"overlap-handoff");
        Case(ReadLeg(false,drift:true)==null && ReadLeg(true,drift:true)==null,"prior-evidence");
        Case(ReadLeg(true,stale:true)==null && ReadLeg(false,stale:true)==null,"native-digest");
        Case(ReadLeg(false,overlap:true)==null && ReadLeg(true,overlap:true)==null,"overlapping-revision");
        Case(ReadLeg(false,input:source with{Body=source.Body+" "})==null,"altered-signed-reply");
        Case(ReadLeg(false,input:source with{Delivery="LastBatch"})==null,"no-receipt");
        Case(ReadLeg(false,audit:Edit(ledger,n=>n["PostOrderResponseValue"]=0))==null,"invalid-post");
        Case(ReadLeg(false,input:source with{After=Edit(source.After,n=>AtNotice(n)["Fields"]!["VictoryType"]="Other")})==null,
            "wrong-result");
        Case(ReadLeg(false,input:source with{After=Edit(source.After,n=>AtNotice(n)["Payload"]!["DefenderResult"]="Victory")})==null,
            "mirrored-conflict");
        Case(ReadLeg(false,end:Edit(late,n=>n["Seats"]![0]!["Simulation"]!["Aftermath"]=new JsonArray()))==null,
            "absence-proves-nothing");
        Case(ReadLeg(false,end:Edit(late,n=>NativeNote(n)["Contender"]=false))==null,"not-a-participant");
        Case(ReadLeg(false,end:Edit(late,n=>NativeNote(n)["Obsolete"]=true))==null,"obsolete");
        Case(ReadLeg(false,end:Edit(late,n=>NativeNote(n)["OwnWithdrawal"]=null))==null,"null-is-not-absent");
        Case(ReadLeg(false,start:Edit(early,n=>n["Seats"]![0]!["Simulation"]!["Battles"]![0]!["Controls"]!["Automatic"]=true))==null,
            "automatic");
        Case(ReadLeg(false,tool:Edit(firstTool,n=>n["Observation"]!["Returned"]!["Selections"]![0]!["OwnRetreatResult"]!["SeenInFrame"]=109))==null,
            "wrong-frame");
        Case(ReadLeg(true,tool:Edit(lastTool,n=>n["Observation"]!["Input"]!["Selections"]![0]!["SameNotification"]=false))==null,
            "nonmatching-selection");
        Case(ReadLeg(true,tool:Edit(lastTool,n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Pending"]=true))==null,
            "pending");
        Case(ReadLeg(true,input:second with{After=Edit(after,n=>AtNotice(n)["Payload"]!["NumberOfRounds"]=2)})==null,
            "updated-round-count");
        Case(ReadLeg(true,end:Edit(finished,n=>NativeNote(n)["State"]="Read"))==null,"read-only");
        Case(ReadLeg(true,end:Edit(finished,n=>NativeNote(n)["Notice"]=125))==null,"wrong-second-notice");
        Case(ReadLeg(true,end:Edit(finished,n=>n["BeganUtc"]=time.AddSeconds(5)))==null,"late-start-boundary");
        Case(ReadLeg(true,end:Edit(finished,n=>n["Utc"]=time.AddSeconds(9)))==null,"after-capture");
        Case(ReadLeg(true,input:second with{After=Edit(after,n=>n["UnavailableSections"]!.AsArray().Add("Military"))})==null,
            "missing-section");
        Case(ReadLeg(true,input:second with{After=Edit(after,n=>n["EventsAndNotifications"]!["RecentNotifications"]![0]!["Payload"]!["IsRetreat"]=false)})==null,
            "later-loss-contradiction");
        Case(ReadLeg(true,input:second with{Before=Edit(before,n=>n["Military"]!["ReportAcknowledgements"]![0]!["ReportId"]=Digest("forged"))})==null,
            "unselected-token");
        Observation Time(int f)=>new(50,2,f,"AsOf",true,0,0,0,0);
        Outcome Order(ExitLeg leg)=>new(50,2,leg.Round,leg.Source,0,leg.Dismiss?action:"retreat_battle",
            leg.Dismiss?"acknowledge_report":"battle_command",leg.End.Frame,"Match","Match","Match","FullBody",
            true,4,3,0,leg.Start.Frame,Time(leg.Start.Frame),Time(leg.End.Frame));
        var strict=new TargetAssessment("Unavailable","NoRetainedContender");
        var verified=new TargetAssessment("Match","OwnAftermathNotification");
        J Report(bool echo=true,bool include=true,Outcome? changed=null,TargetAssessment? target=null)
        {
            var values=new List<(Outcome,TargetAssessment)>{(changed??Order(first),strict)};
            if(include)values.Add((Order(last),target??verified));
            return Data(ExitPinHistory(values,[first,last],echo?new HashSet<int>{19,25}:new HashSet<int>{19},
                [ledger,lastRow]));
        }
        var valid=Report();
        Case(valid.B("DiagnosticOnly") && valid.I("NewTargetCredit")==0 && valid.I("NewReceiptCredit")==0 &&
            valid.List("Rows").ToArray() is [var self] && self.I("DismissalCall")==25 &&
            self.S("Original")=="NoRetainedContender" &&
            self.S("Relation")=="SignedOwnReportThenSameNativeNotificationDismissed","joined-diagnostic");
        Case(!valid.GetRawText().Contains(token) && !valid.GetRawText().Contains(first.Key.Handle) &&
            !valid.GetRawText().Contains(text) && !valid.GetRawText().Contains("6001") &&
            !valid.GetRawText().Contains(first.Receipt),"no-handles");
        bool Unknown(J j)=>j.List("Rows").ToArray() is [var absent] &&
            absent.S("Relation")=="Unverified" && !absent.P("DismissalCall").Known();
        Case(Unknown(Report(echo:false)),"receiver-not-verified");
        Case(Unknown(Report(include:false)),"no-later-target");
        Case(Unknown(Report(target:verified with{State="Unavailable"})),"later-unverified");
        Case(Unknown(Report(changed:Order(first) with{Receipt="LastBatch"})),"not-received");
        Case(Unknown(Report(changed:Order(first) with{NativePaired=false})),"no-native-pair");
        Case(Unknown(Report(changed:Order(first) with{After=Time(103) with{Clock="SamplingOverlap"}})),"ambiguous-clock");

        // Interactive handoffs still use the old evidence even without WakeUp configuration or a wake echo.
        var ordinary=new Trial(new TransitControl([ledger,lastRow],[firstTool,lastTool]));
        foreach(var sample in new[]{early,late,finished})ordinary.revisions[(50,sample.I("Frame"))]=[sample];
        ordinary.directByView[first.Start.View]=Read(early);
        ordinary.directByView[first.End.View]=Read(late);
        ordinary.directByView[last.End.View]=Read(finished);
        TargetAssessment Old(TargetAssessment proof,ExitLeg leg)=>proof with{Pre=leg.Start.View,Post=leg.End.View,
            NativeBefore=leg.Start.Simulation,NativeAfter=leg.End.Simulation};
        ordinary.RememberAttempt(ledger,firstTool,1,0,1,source.Body,null);
        ordinary.RememberAttempt(lastRow,lastTool,1,0,1,second.Body,null);
        ordinary.ObserveExitPin(source,ledger,firstTool,Old(strict,first),25);
        ordinary.ObserveExitPin(second,lastRow,lastTool,Old(verified,last),0);
        Case(ordinary.exitLegs.Count==2 && ordinary.exitLegs[0]==first && ordinary.exitLegs[1]==last,"interactive-unchanged");

        // One defending member in a WakeUp session, separate captures of a
        // single native revision. Only the first provider response was echoed.
        void WakeCase(bool ok,string label)=>Case(ok,"Wake."+label);
        static void Single(JsonNode? list){
            var a=list!.AsArray();while(a.Count>1)a.RemoveAt(a.Count-1);
        }
        J Solitary(J v,bool prior=false,bool fresh=false)=>Edit(v,n=>{
            var unit=n["Military"]!["OwnArmies"]![0]!;
            unit["UnitsTotalCount"]=1;Single(unit["Units"]);
            if(prior)Single(n["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]);
            else{
                AtNotice(n)["Fields"]!["DefenderUnits"]="1";
                AtNotice(n)["Payload"]!["DefenderUnits"]=1;
            }
            if(fresh){
                n["Meta"]!["SeatObservationSequence"]=14;
                n["Meta"]!["CapturedAtUtc"]=time.AddMilliseconds(5500);
            }
        });
        J Native(J v,bool prior=false,bool final=false)=>Edit(v,n=>{
            n["EconomicReadback"]=1;n["BilateralReadback"]=1;
            var seat=n["Seats"]![0]!;var sim=seat["Simulation"]!;
            Single(seat["OwnArmies"]![0]!["Members"]);Single(sim["Travel"]![0]!["Units"]);
            Single(sim["Armies"]![0]!["Units"]);
            if(prior)Single(sim["Battles"]![0]!["Units"]);
            else if(!final)NativeNote(n)["OwnWithdrawal"]=new JsonObject{
                ["Version"]=1,["Role"]="Defender",["Verdict"]="Defeat",["Resolution"]="Retreat",["Member"]=301,["Alive"]=true};
        });
        var oldSample=Native(early,true);var newSample=Native(late);var goneSample=Native(finished,final:true);
        var one=Read(oldSample);var two=Read(newSample);var three=Read(goneSample);
        string vm=ledger.S("VerificationMessage")+" Own roster F101 -> F103 | armyId=41 (2,2) -> (6,4), "+
            "now retreating. Battle lock cleared. No army marker at (6,4). Refresh view_panel(tab=\"military\") before acting.";
        var retreat=source with{Phase=2,Before=Solitary(source.Before,true),After=Solitary(source.After),
            Primary=Edit(source.Primary,n=>n["VerificationMessage"]=vm),Body="SUCCESS: "+vm};
        var dismiss=second with{Phase=2,Before=Solitary(second.Before,fresh:true),After=Solitary(second.After),
            Delivery="NoFollowingRequest",Body=""};
        J WakeRow(J r,bool ack)=>Edit(r,n=>{
            n["PhaseKind"]="WakeUp";n["SubPhaseIndex"]=2;n["SubPhase"]=ack?22:21;
            if(!ack)n["VerificationMessage"]=vm;
        });
        var left=WakeRow(ledger,false);var right=WakeRow(lastRow,true);
        var begin=Edit(firstTool,n=>{
            n.AsObject().Remove("SubPhaseIndex");n["Delivery"]!["BodyChars"]=retreat.Body.Length;
            n["Delivery"]!["BodySha256"]=Digest(retreat.Body);
        });
        var end=Edit(lastTool,n=>{
            n.AsObject().Remove("SubPhaseIndex");n["Delivery"]!["InputObservation"]=14;
            n["Delivery"]!["InputCapturedAtUtc"]=time.AddMilliseconds(5500);
        });
        J Panel(string name)=>Data(new{ProviderCallSequence=25,Turn=50,EmpireIndex=2,Round=2,
            ToolCallId=name,ToolName=name,ArgumentsJson="{}",Succeeded=true,VerifiedActions=0,OrderRows=0,PendingVerification=false});
        J[] all=[begin,end,Panel("view_panel"),Panel("map_hex")];
        J Call(int seq,int round)=>Data(new{Turn=50,EmpireIndex=2,SubPhaseIndex=2,SubPhase=2,PhaseKind="WakeUp",
            CallSequence=seq,Round=round,CallIndexWithinTurn=80+round,FinishReason="tool_calls",Attempts=1,
            ServedModel="test",RequestedModel="test",Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
            WireMatches=true,StreamRequested=false,SseChunkCount=0,PromptTokens=100,CompletionTokens=10,
            ReturnedToolDigests=all.Where(x=>x.I("ProviderCallSequence")==seq)
                .Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
        var origin=Call(19,1);var receive=Call(25,2);
        J Limits(int rounds,int wake)=>Data(new{PlayerRoundsPerTurn=rounds,TacticalWakeUpRounds=wake});
        var cfg=Limits(80,12);
        var issuedCall=Data(new{id=begin.S("ToolCallId"),type="function",
            function=new{name=begin.S("ToolName"),arguments=begin.S("ArgumentsJson")}});
        var parent=Data(new{role="assistant",tool_calls=new[]{issuedCall}});
        var result=Data(new{role="tool",tool_call_id=begin.S("ToolCallId"),name=begin.S("ToolName"),
            content=retreat.Body+"\n"+new string('x',831)});
        J Echo(params J[] rows)=>Data(new{messages=rows});
        var contiguous=Echo(parent,result);
        var split=Echo(parent,Data(new{role="user",content="intervening"}),result);
        var trial=new Trial(new TransitControl([left,right],all),[origin,receive],
            Data(new{GameId="synthetic",LastLoadId="one",RedactedConfig=cfg}));
        foreach(int i in new[]{19,25})trial.mixedChecks.Add(new(i,2,"Fixture",true,true,true,true,true));
        foreach(var sample in new[]{oldSample,newSample,goneSample})trial.revisions[(50,sample.I("Frame"))]=[sample];
        TargetAssessment Evidence(ActionWitness w,SimulationWitness a,SimulationWitness b,TargetAssessment prior){
            string x=Digest(w.Before.GetRawText()),y=Digest(w.After.GetRawText());
            trial.directByView[x]=a;trial.directByView[y]=b;
            return prior with{Pre=x,Post=y,NativeBefore=a.NativeSha256,NativeAfter=b.NativeSha256};
        }
        var candidate=Evidence(retreat,one,two,strict);
        var dismissal=Evidence(dismiss,two,three,verified);
        trial.RememberAttempt(left,begin,2,0,1,retreat.Body,null);
        trial.RememberAttempt(right,end,2,0,1,"",dismiss.Delivery);
        foreach(string name in new[]{"Bound","Available","NewEvidence","Withdrawal","Battle","Role","Rounds"})
            trial.checks.Add(new(name is "Battle" or "Role" or "Rounds"?"FeedbackFacts":"GameEffect",
                50,2,1,103,"retreat."+name,"Match","",""));
        var priorRead=trial.WithClosedWithdrawal(retreat,left,begin,0,1,Data(new{Seq=5,Sha256=candidate.Pre}),
            Data(new{Seq=6,Sha256=candidate.Post}),0,candidate);
        WakeCase(priorRead.OwnWithdrawalObservation=="OwnMemberMovedAndNativeRetreatDefeat" &&
            priorRead.State=="Unavailable" && priorRead.Evidence=="NoRetainedContender","original-noncredit");
        trial.ObserveExitPin(retreat,left,begin,priorRead,25,split);
        WakeCase(trial.exitLegs.Count==0 && TypedEcho(issuedCall,begin) &&
            VerifiedBody(begin.P("Delivery"),result.S("content"))==retreat.Body,"same-signature-displaced-tool");
        var otherBattle=Edit(parent,n=>{
            var item=n["tool_calls"]![0]!;
            item["id"]="another-battle";
            item["function"]!["arguments"]=Data(new{action="retreat",battleId="6002"}).GetRawText();
        });
        var otherResult=Edit(result,n=>{
            n["tool_call_id"]="another-battle";
            n["content"]="another outcome";
        });
        var olderEcho=Echo(parent,result,otherBattle,otherResult);
        WakeCase(ContiguousToolResults(olderEcho,[begin],1),"legacy-contiguous-interior");
        trial.ObserveExitPin(retreat,left,begin,priorRead,25,olderEcho);
        WakeCase(trial.exitLegs.Count==0,"another-battle-is-last");
        trial.ObserveExitPin(retreat,left,begin,priorRead,25,contiguous);
        trial.ObserveExitPin(dismiss,right,end,dismissal,0);
        WakeCase(trial.exitLegs is [{Dismiss:false},{Dismiss:true}],"both-strict-legs");
        if(trial.exitLegs is not [var initial,var closing])return;
        bool Pair(ExitLeg b)=>ExitLinked(initial,b,[left,right]);
        WakeCase(Pair(closing) && closing.SignedReceiver==0,"fresh-read-not-ack-echo");
        var wakeResult=Data(ExitPinHistory([(Order(initial),priorRead),
            (Order(closing) with{Returned="NoFollowingRequest",Receipt="NoFollowingRequest"},dismissal)],
            trial.exitLegs,new HashSet<int>{19,25},[left,right]));
        WakeCase(wakeResult.List("Rows").ToArray() is [var desc] &&
            desc.S("Original")=="NoRetainedContender" && desc.I("DismissalCall")==25 &&
            desc.S("Relation")=="SignedOwnReportThenSameNativeNotificationDismissed" &&
            wakeResult.I("NewTargetCredit")==0 && wakeResult.I("NewReceiptCredit")==0 &&
            !wakeResult.GetRawText().Contains(token) && !wakeResult.GetRawText().Contains(vm) &&
            !wakeResult.GetRawText().Contains(initial.Key.Seal!.Survivor) &&
            !wakeResult.GetRawText().Contains(initial.Key.Seal!.Facts),"zero-credit-and-no-content");
        WakeCase(!Pair(closing with{Start=initial.End}),"not-a-new-capture");
        WakeCase(!Pair(closing with{Start=closing.Start with{Revision=1}}),"other-revision");
        WakeCase(!Pair(closing with{Start=closing.Start with{Obs=16}}),"unexplained-observation");
        WakeCase(!Pair(closing with{Start=advanced}),"different-frame");
        WakeCase(!Pair(closing with{Key=closing.Key with{Scope=closing.Key.Scope with{Phase=3}}}),"later-wake");
        WakeCase(!Pair(closing with{Key=closing.Key with{Seal=null}}),"missing-pair");
        bool SourceOk(ActionWitness? w=null,J? orderRow=null,J? issuedTool=null,TargetAssessment? previous=null)=>
            ExitRead(w??retreat,orderRow??left,issuedTool??begin,previous??priorRead,one,two,trial.revisions,25)!=null;
        bool AckOk(ActionWitness? w=null,J? toolRow=null,J? settled=null){
            var b=Read(settled??goneSample);
            var known=new Dictionary<(int,int),List<J>>{[(50,103)]=[newSample],[(50,106)]=[b.Snapshot]};
            return ExitRead(w??dismiss,right,toolRow??end,dismissal with{NativeAfter=b.NativeSha256},two,b,known,0)!=null;
        }
        WakeCase(SourceOk() && VerifiedBody(begin.P("Delivery"),retreat.Body+"\n"+new string('x',831))==retreat.Body,
            "verified-prefix-only");
        WakeCase(!SourceOk(retreat with{Body=retreat.Body+"\nextra"}),"outside-is-not-signed");
        WakeCase(!SourceOk(previous:candidate),"no-original-verdict");
        WakeCase(!SourceOk(retreat with{Delivery="WakeBoundary",Body=""}),"dismissal-cannot-replace-receipt");
        WakeCase(!SourceOk(orderRow:Edit(left,n=>n["SubPhase"]=22)),"legacy-composite");
        WakeCase(!SourceOk(issuedTool:Edit(begin,n=>n["SubPhaseIndex"]=3)),"tool-window");
        WakeCase(!SourceOk(retreat with{After=Edit(retreat.After,n=>
            n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged")}),"fog");
        string fake=vm.Replace("armyId=41","armyId=42");
        WakeCase(!SourceOk(retreat with{Primary=Edit(retreat.Primary,n=>n["VerificationMessage"]=fake),Body="SUCCESS: "+fake},
            Edit(left,n=>n["VerificationMessage"]=fake),Edit(begin,n=>n["Delivery"]!["BodySha256"]=Digest("SUCCESS: "+fake))),
            "resigned-wrong-army");
        bool RosterProof(J sample){
            var b=Read(sample);
            var known=new Dictionary<(int,int),List<J>>{[(50,101)]=[oldSample],[(50,103)]=[sample]};
            return ExitRead(retreat,left,begin,priorRead with{NativeAfter=b.NativeSha256},one,b,known,25)!=null;
        }
        WakeCase(!RosterProof(Edit(newSample,n=>NativeNote(n)["OwnWithdrawal"]!["Member"]=304)),"different-member");
        WakeCase(!RosterProof(Edit(newSample,n=>n["Seats"]![0]!["VisibleMask"]=Convert.ToBase64String(new byte[10]))),
            "missing-visible-bit");
        WakeCase(!RosterProof(Edit(newSample,n=>NativeNote(n)["OwnWithdrawal"]!["Alive"]=false)),"not-alive");
        WakeCase(!RosterProof(Edit(newSample,n=>NativeNote(n)["OwnWithdrawal"]!["Other"]=77)),"expanded-schema");
        WakeCase(AckOk(dismiss with{Delivery="WakeBoundary"}),"terminal-ack");
        WakeCase(!AckOk(dismiss with{Delivery="UnboundBody"}),"unbound-ack");
        WakeCase(!AckOk(toolRow:Edit(end,n=>n["Delivery"]!["BodySha256"]=Digest("other"))),"wrong-issuance");
        WakeCase(!AckOk(settled:Edit(goneSample,n=>NativeNote(n)["OwnWithdrawal"]=null)),"explicit-null");
        WakeCase(!AckOk(dismiss with{After=Edit(dismiss.After,n=>AtNotice(n)["Payload"]!["AttackerEmpireIndex"]=1)}),
            "pair-changed");
        foreach(string field in new[]{"Member","Alive","Role","Verdict","Resolution","Version"}){
            var invalid=Edit(newSample,n=>NativeNote(n)["OwnWithdrawal"]![field]=null);
            WakeCase(WakeSeal(retreat.After,Read(invalid).Actual,initial.Key)==null,"native-"+field);
        }
        bool RecheckPin(Action<JsonNode> change,bool post=false){
            var edited=post?(dismiss with{After=Edit(dismiss.After,change)}):(dismiss with{Before=Edit(dismiss.Before,change)});
            return ExitRead(edited,right,end,Evidence(edited,two,three,verified),two,three,trial.revisions,0)!=null;
        }
        static JsonNode ResultPin(JsonNode n)=>n["Military"]!["ReportAcknowledgements"]![0]!;
        static JsonNode LossRow(JsonNode n)=>n["EventsAndNotifications"]!["RecentNotifications"]![0]!;
        WakeCase(RecheckPin(n=>ResultPin(n)["TileIndex"]=null),"nullable-pin");
        WakeCase(!RecheckPin(n=>ResultPin(n)["TileIndex"]=0),"tile-is-not-result");
        WakeCase(!RecheckPin(n=>ResultPin(n)["ResultBattleGuid"]="6001"),"coerced-result-id");
        WakeCase(!RecheckPin(n=>LossRow(n)["ParticipantVerdictNotificationId"]=20),"retargeted-loss");
        WakeCase(!RecheckPin(n=>LossRow(n)["Turn"]=49),"reused-loss");
        WakeCase(!RecheckPin(n=>AtNotice(n)["Turn"]=49,true),"reused-report");
        WakeCase(!RecheckPin(n=>LossRow(n)["IsNewThisTurn"]=false,true),"different-loss-age");
        WakeCase(!RecheckPin(n=>n["EventsAndNotifications"]!["RecentNotifications"]![2]!["ParticipantVerdictNotificationId"]=
            initial.Key.Notice,true),"other-notice-claims-report");
        WakeCase(!RecheckPin(n=>n["Military"]!["ReportAcknowledgements"]!.AsArray().Add((JsonNode?)null),true),"null-after-pin");
        WakeCase(!RecheckPin(n=>AtNotice(n)["Flags"]="UsedToBeDeletionLocked | DeletionLock",true),"still-locked");
        WakeCase(RecheckPin(n=>AtNotice(n)["Flags"]="UsedToBeDeletionLocked",true),"old-lock-only");
        bool Next(J c)=>WakeExitBatch(retreat,begin,25,[origin,c],all,_=>true,cfg,contiguous);
        WakeCase(Next(receive),"same-call-window");
        WakeCase(!Next(Edit(receive,n=>n["Attempts"]=2)),"retry");
        WakeCase(!Next(Edit(receive,n=>n["CallIndexWithinTurn"]=83)),"gap");
        WakeCase(!Next(Edit(receive,n=>n["EmpireIndex"]=1)),"other-seat");
        WakeCase(!Next(Edit(receive,n=>n["ServedModel"]="other")),"changed-model");
        WakeCase(!WakeExitBatch(retreat,begin,25,[origin,Call(21,2),receive],all,_=>true,cfg,contiguous),"intervening-call");
        WakeCase(!WakeExitBatch(dismiss,end,0,[receive],all,_=>false,cfg),"unverified-provider");
        WakeCase(!WakeExitBatch(dismiss,end,0,[receive],[begin,end,Edit(all[2],n=>n["OrderRows"]=1),all[3]],_=>true,cfg),
            "another-order");
        bool AtStride(int stride,J config,J doc,int phase=2){
            J Indexed(J c)=>Edit(c,n=>{
                n["SubPhase"]=phase;n["SubPhaseIndex"]=phase;
                n["CallIndexWithinTurn"]=(phase-1)*stride+c.I("Round");
            });
            return WakeExitBatch(retreat with{Phase=phase},begin,25,[Indexed(origin),Indexed(receive)],all,_=>true,config,doc);
        }
        WakeCase(!AtStride(98,cfg,contiguous),"shifted-pair-99-100");
        WakeCase(!AtStride(20,cfg,contiguous),"order-encoding-as-call-index");
        WakeCase(AtStride(20,Limits(9,4),contiguous),"stride-floor");
        WakeCase(AtStride(40,Limits(10,40),contiguous,3),"wake-limit-dominates");
        WakeCase(!AtStride(80,Limits(80,1),contiguous),"round-beyond-wake-limit");
        WakeCase(!AtStride(80,default,contiguous),"missing-limits");
        WakeCase(!AtStride(80,Data(new{PlayerRoundsPerTurn="80",TacticalWakeUpRounds=12}),contiguous),"untyped-limits");
        WakeCase(!AtStride(80,cfg,default),"absent-echo");
        WakeCase(!AtStride(80,cfg,Echo(result,parent)),"reversed-echo");
        WakeCase(!AtStride(80,cfg,Echo(parent,parent,result)),"duplicate-parent");
        WakeCase(AtStride(80,cfg,Echo(otherBattle,otherResult,parent,result)),"different-history-then-current");
        WakeCase(AtStride(80,cfg,Echo(parent,Edit(result,n=>n["content"]=retreat.Body))),"tail-without-alert");
        WakeCase(!AtStride(80,cfg,Echo(parent,result,Data(new{role="user",content="next"}))),"trailing-user");
        WakeCase(!AtStride(80,cfg,Echo(result,parent,result)),"duplicate-reply");
        WakeCase(!AtStride(80,cfg,Echo(parent,Edit(result,n=>n["content"]="different"))),"tail-not-issued");
        WakeCase(WakeExitBatch(dismiss,end,0,[receive],all,_=>true,cfg),"no-echo-after-terminal-ack");
        WakeCase(!WakeExitBatch(dismiss,end,0,[Edit(receive,n=>n["CallIndexWithinTurn"]=100)],all,_=>true,cfg),
            "wrong-ack-stride");
    }
}
