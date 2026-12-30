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
    }
}
