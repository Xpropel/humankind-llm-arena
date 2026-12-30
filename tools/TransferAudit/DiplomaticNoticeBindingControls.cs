using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // ReductionNoticeControls and MoneyNoticeControls exercise the full envelope
    // parsers. Build their in-memory inputs here and vary only the final join.
    static void DiplomaticNoticeBindingControls(Action<bool,string> check)
    {
        static J D(object x)=>JsonSerializer.SerializeToElement(x);
        const string key="fixture-action",receipt="fixture-receipt",gameKey="fixture-game",loadKey="fixture-load";
        const int turn=7,seat=1,round=3,from=8,to=10,first=19,last=23,core=91,extra=42;
        string pre=Digest("synthetic-pre"),post=Digest("synthetic-post");
        static string Utc(int ticks)=>DateTimeOffset.UnixEpoch.AddTicks(ticks).ToString("O");
        void Run(bool money,string change)
        {
            // 10 ms completion, 20 ms tool, 30 ms completion and 8.25 ms elapsed.
            // An overlapping call from another seat is valid.
            J Call(int seq,int player,int r,int ticks)
            {
                string? stamp=Utc(ticks);
                J duration=D(seq==to?8.25m:1.25m);
                if(seq==from){
                    if(change=="source-offset")stamp=stamp.Replace("+00:00","+01:00");
                    if(change=="source-zero")duration=D(0);
                }
                if(seq==to){
                    if(change=="no-utc")stamp=stamp.Replace("+00:00","");
                    if(change=="more-digits")stamp=stamp.Replace("+00:00","1+00:00");
                    if(change=="utc-z")stamp=stamp.Replace("+00:00","Z");
                    if(change=="duration-text")duration=D("8.25");
                    if(change=="duration-negative")duration=D(-1);
                    if(change=="duration-precision")duration=D(8.253m);
                    if(change=="duration-nan")duration=D("NaN");
                    if(change=="duration-infinite")duration=Parse("1e9999");
                    if(change=="duration-null")duration=Parse("null");
                }
                return D(new{Turn=turn,EmpireIndex=player,Round=r,CallIndexWithinTurn=r,
                    CallSequence=seq,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",RequestedModel="fixture-model",
                    ServedModel="fixture-model",Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
                    StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",PromptTokens=1,CompletionTokens=1,
                    TimestampUtc=stamp,TotalElapsedMs=duration,ReturnedToolDigests=new[]{Digest("synthetic"+seq)}});
            }
            int received=change switch {
                "exact-margin"=>282550,"one-tick-short"=>282549,"no-margin"=>282500,
                "receiver-overlap"=>182499,"reversed"=>90000,_=>300000};
            string? written=change switch {
                "same-time"=>Utc(100000),"early-tool"=>Utc(99999),"null-tool"=>null,
                "invalid-tool"=>"not a timestamp","tool-offset"=>Utc(200000).Replace("+00:00","-01:00"),_=>Utc(200000)};
            string action=money?"grievance_action_batch":"diplomatic_action",toolName=money?"grievance":"diplomacy";
            var tool=D(new{Turn=turn,EmpireIndex=seat,Round=round,ProviderCallSequence=from,
                ToolName=toolName,ToolCallId=key,ReceiptId=receipt,TimestampUtc=written,
                Delivery=new{Schema=1,InputFrame=first,ReturnedFrame=last,BodyChars=core}});
            J Stage(bool end)=>D(new{Turn=turn,Seat=seat,ActionType=action,ToolName=toolName,
                ActionId=end && change=="detached"?"detached":key,Stage=end?"post_settle":"pre_action",
                SandboxFrame=end?last:first,Sha256=end?post:pre});
            var trial=new Trial(new TransitControl([],[tool]),
                [Call(7,seat,2,change=="earlier-overlap"?87501:0),Call(from,seat,round,100000),
                 Call(9,change=="interrupted"?seat:0,1,230000),Call(to,seat,round+1,received),
                 Call(11,seat,5,change=="later-overlap"?312499:400000)],
                [Stage(false),Stage(true)],D(new{Status=change=="open"?"Running":"Completed",GameId=gameKey,LastLoadId=loadKey}));
            foreach(int n in new[]{from,to}){
                trial.transitProviders.Add(n);
                trial.mixedChecks.Add(new(n,seat,"Fixture",true,true,true,true,true));
            }
            SimulationWitness Native(int frame){
                var actual=D(new{Seat=seat,Frame=frame+1});
                var sample=D(new{Game=gameKey,Load=frame==last && change=="load"?"other":loadKey});
                return new(turn,seat,frame,12,10,1000,actual,Digest(actual.GetRawText()),sample);
            }
            var a=Native(first);var b=Native(last);
            trial.directByView.Add(pre,a);trial.directByView.Add(post,b);
            var o=new Outcome(turn,seat,round,from,0,action,toolName,last,"Match","Match",
                money?"BoundActionCoreOnly":"MissingExactReceiver","FullBody",true,money?1:3,1,0,first,
                new(turn,seat,first,change=="late"?"AfterCapture":"AsOf",true,0,0,0,0),
                new(turn,seat,last,"AsOf",true,0,0,0,0));
            var slots=new OwnMoneySlots(seat,0,[new(4,6,3,40),new(9,6,8,40)],
                [new(3,40,false,true),new(change=="duplicate-slot"?3:8,40,false,change!="invalid")],
                "PlayerViewsAndActionTicketOnly","ActionCoreOnly",false,change=="payment");
            var p=new TargetAssessment("Match",money?"OwnOutgoingMoneySlotsAndEffectiveValidity":
                "BothPartiesReportOneAgreementLevelReduced",pre,post,a.NativeSha256,b.NativeSha256)
                {OwnMoneyDemandSlots=money?slots:null};
            trial.outcomes.Add(o);trial.byAction[(turn,seat,key)]=[o];trial.directTargets.Add((o,p));
            if(money){
                var echo=new TransitEcho(from,to,round+1,1,true,Digest(key),Digest(receipt));
                var w=new MoneyNoticeWindow(echo,core,extra);
                trial.moneyNoticeWindows.Add(tool,w);
                trial.moneyNotes.Add((w,turn,seat,round,first,last,pre,post));
            }else{
                trial.reductionSuffixes[from]=(to,extra);
                trial.reductionNotes.Add((from,to,turn,seat,round,first,last,core,extra));
            }
            var rs=trial.ReductionNotices();var cs=trial.MoneyNotices();
            // Mutate even an already approved row. A row alone cannot certify a target.
            if(change=="source" || change=="receiver")
                trial.mixedChecks.RemoveAt(change=="source"?0:1);
            if(change=="no-provider")trial.transitProviders.Remove(to);
            if(change=="two-targets")trial.directTargets.Add((o,p));
            if(change=="wrong-native")trial.directTargets[0]=(o,p with{NativeAfter=a.NativeSha256});
            if(change=="wrong-view")trial.directTargets[0]=(o,p with{Post=Digest("different")});
            if(change=="other-order")trial.byAction[(turn,seat,key)]=[o with{}];
            if(change=="no-envelope"){rs=[];cs=[];}
            if(change=="duplicate"){rs=[..rs,..rs];cs=[..cs,..cs];}
            if(change=="wrong-seat"){rs=rs.Select(x=>x with{Seat=2}).ToArray();cs=cs.Select(x=>x with{Seat=2}).ToArray();}
            if(change=="wrong-frame"){rs=rs.Select(x=>x with{InputFrame=20}).ToArray();cs=cs.Select(x=>x with{Input=20}).ToArray();}
            if(change=="wrong-round"){rs=rs.Select(x=>x with{Round=4}).ToArray();cs=cs.Select(x=>x with{Round=4}).ToArray();}
            if(change=="signed-length"){rs=rs.Select(x=>x with{SignedChars=92}).ToArray();cs=cs.Select(x=>x with{SignedChars=92}).ToArray();}
            if(change=="extra-length"){rs=rs.Select(x=>x with{SuffixChars=43}).ToArray();cs=cs.Select(x=>x with{AddedChars=43}).ToArray();}
            if(change=="shared-receiver"){
                if(money)rs=[new(turn,0,2,5,1,2,"x","x",to,1,1)];
                else cs=[new(turn,0,2,5,to,1,2,1,1,2,"x","x")];
            }
            string state()=>JsonSerializer.Serialize(new{trial.checks,trial.outcomes,targets=trial.directTargets.Select(x=>x.Evidence),rs,cs});
            string before=state();
            var report=trial.DiplomaticNoticeBindings(rs,cs);
            var here=money?report.MoneyDemandLinks:report.AgreementReduction;
            var other=money?report.AgreementReduction:report.MoneyDemandLinks;
            int candidates=change=="two-targets"?2:1;
            var expected=change is "good" or "same-time" or "exact-margin" or "utc-z" ? new NoticeTotals(1,1,0,core,extra,money?2:0):
                new NoticeTotals(candidates,0,candidates,0,0,0);
            string text=JsonSerializer.Serialize(report);
            check(here==expected && other==new NoticeTotals(0,0,0,0,0,0) && report.Closed==(change!="open") &&
                report is {DiagnosticOnly:true,TargetCredit:0,FeedbackCredit:0,ScoreCredit:0} &&
                report==trial.DiplomaticNoticeBindings(rs,cs) && state()==before && !trial.Specific(o) &&
                !new[]{key,receipt,gameKey,loadKey,pre,post,a.NativeSha256,b.NativeSha256,"fixture-model"}.Any(text.Contains),
                "diplomatic.notice-bindings."+(money?"links.":"levels.")+change);
        }
        foreach(bool money in new[]{false,true})
            foreach(string change in new[]{"good","open","source","receiver","no-provider","interrupted","late","load",
                "detached","two-targets","wrong-native","wrong-view","other-order","no-envelope","duplicate","wrong-seat",
                "wrong-frame","wrong-round","signed-length","extra-length","shared-receiver",
                "source-offset","source-zero","no-utc","more-digits","utc-z","duration-text","duration-negative",
                "duration-precision","duration-nan","duration-infinite","duration-null","exact-margin","one-tick-short",
                "no-margin","receiver-overlap","reversed","same-time","early-tool","null-tool","invalid-tool","tool-offset",
                "earlier-overlap","later-overlap"})Run(money,change);
        foreach(string change in new[]{"duplicate-slot","invalid","payment"})Run(true,change);
    }
}
