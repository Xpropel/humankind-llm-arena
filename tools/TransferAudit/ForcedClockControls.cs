using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Exercise the real order, signed-body, next-window and final passage checks.
    // Rehash each changed transmission so a negative case cannot pass by matching
    // a different request's digest. No fixture reads a file or contacts a provider.
    static void ForcedClockControls(Action<bool,string> check,ActionWitness edit,ActionWitness send,J order,J tool)
    {
        const string main="Your winner-side surrender proposal was sent to E3. Await their decision. War continues until settlement.";
        const string head="\n- [Surrender changed with E3] ";
        const string second=head+"Terms submitted. Await a response. Refresh view_panel(tab=\"diplomacy\",targetId=\"3\").";
        const string changed=head+"The earlier forced draft is no longer open. Another item remains. "+
            "Check current mandatory decisions and refresh diplomacy before acting.";
        const string old=head+"Your earlier draft is no longer open. The old draft task has ended. "+
            "Ignore its earlier mandatory prompt. Do not retry the old action. Check current diplomacy for any new decision.";
        const string posted="SUCCESS: "+main+changed+second;
        const string historical="SUCCESS: "+main+old+second;
        const string previous="\n\n[T16 E1 turn response 8/24] 17 response(s) left including this one."+
            " Tactical instructions from frames before T16 E1 F79 have expired. Check current controls before acting."+
            " Your observed decisions at frame 79: SurrenderDraft 3:Draft:force.";
        const string tick="\n\n[T16 E1 turn response 9/24] 16 response(s) left including this one.";
        const string expired=" Tactical instructions from frames before T16 E1 F84 have expired. Check current controls before acting.";
        const string draft=" Your observed decisions at frame 84: SurrenderDraft 3:Draft:force.";
        const string passive="\nAt T16 E1 F84, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
        const string label="[Player view T16 E1 F73]\nSynthetic tactical panel.";
        const string panelArgs="{\"tab\":\"military\"}";
        var prepared=send with{Body=posted,Primary=PE(send.Primary,n=>n["VerificationMessage"]=main)};
        var sealedProof=ReadWinTerms(prepared) ?? throw new InvalidDataException("Incomplete synthetic submission.");
        J Signed(string body)=>PJ(new{Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body)}});
        check(WinBodyResult(prepared with{Body=historical},sealedProof,Signed(historical))=="Match","clock-legacy-send");
        check(WinBodyResult(prepared,sealedProof,Signed(posted))=="Unverified","clock-modern-no-window");
        check(WinBodyResult(edit,ReadWinTerms(edit)!,tool)=="Match","clock-legacy-plain-edit");
        static J Paid(J view)=>PE(view,n=>{
            var offer=n["Diplomacy"]!["SurrenderPropositions"]![0]!;
            offer["WinnerWarScore"]=13;offer["WinnerWarScoreExact"]=13;offer["MoneyRetributionCount"]=1;
        });
        var cash=Paid(prepared.Before);
        var paid=prepared with{Before=cash,After=Paid(prepared.After),Body=historical,
            Parameters=PE(prepared.Parameters,n=>n["review"]=CanceledDraftReview(
                cash.P("Diplomacy").List("SurrenderPropositions").Single()))};
        check(ReadWinTerms(paid) is {Terms.Coins:1} oldProof &&
            WinBodyResult(paid,oldProof,Signed(historical),new WinReturn(21,MissingClock:true))=="Match",
            "clock-legacy-positive-no-marker");

        static J Waiting(string phase,int id,int acting=-1)=>PJ(new{
            IsFinished=false,BattleGuid=id,AttackerEmpireIndex=1,DefenderEmpireIndex=3,
            BattleState=phase,CurrentRound=phase=="Siege"?(int?)null:phase=="Confirmation"?-1:2,
            EmpirePlayingIndex=acting,ViewerTurn=new{EmpireIndex=1,OwnContenderVerified=true,BattleState=phase,
                ViewerRole="Attacker",OwnGroupRole="Attacker",ForceAIControl=false,RequireManualBattles=true,
                PlayerControlEnabled=true,CanConfirmNow=false,OwnConfirmationReady=phase!="Siege",
                CanContinueSiegeNow=(bool?)null,CanAcknowledgeResultNow=(bool?)null}});
        static J Context(J view,bool submitted)=>PE(view,n=>{
            var active=new[]{Waiting("Siege",52),Waiting("ContenderRound",81,3),Waiting("Confirmation",85),
                Waiting("ContenderRound",89,3)};
            var blockers=new List<object>();
            foreach(string id in new[]{"81","85","89"})blockers.Add(new{Category="ActiveBattle",ReferenceId=id});
            if(!submitted)blockers.Add(new{Category="SurrenderTerms",ReferenceId="3"});
            n["Meta"]!["IsReady"]=false;
            n["Meta"]!["MandatoryTurnBlockers"]=JsonSerializer.SerializeToNode(blockers);
            n["Military"]=JsonSerializer.SerializeToNode(new{ActiveBattles=active});
            n["EventsAndNotifications"]=JsonSerializer.SerializeToNode(new{
                HasPendingNarrativeChoice=false,PendingNarrativeEvents=Array.Empty<int>()});
            n["Diplomacy"]!["PendingGifts"]=new JsonArray();
            n["CultureAndCivics"]=new JsonObject{["ActiveOsmosisEvents"]=new JsonArray()};
            n["EraAndCulture"]=new JsonObject();
        });

        void Probe(bool submit,string mode,bool accept=false)
        {
            var basis=submit?prepared:edit;
            string actual=basis.Primary.S("VerificationMessage");
            string body=mode switch{
                "wrong-sender"=>basis.Body.Replace("E3]","E2]",StringComparison.Ordinal),
                "reversed"=>"SUCCESS: "+main+second+changed,
                "old-alert"=>historical,
                "missing-alert"=>"SUCCESS: "+actual,
                "forged"=>basis.Body+" More.",
                _=>basis.Body};
            string tail=mode switch{
                "clock-absent" or "no-clock-issuer" or "no-clock-receiver" or "no-clock-both" or "no-clock-null"=>"",
                "wrong-phase"=>tick.Replace("turn response","reply response")+expired+(submit?passive:draft),
                "wrong-count"=>tick.Replace("16 response","15 response")+expired+(submit?passive:draft),
                "no-expiry"=>tick+(submit?passive:draft),
                "bad-frame"=>tick+expired.Replace("F84","F83")+(submit?passive:draft),
                "duplicate"=>tick+tick+expired+(submit?passive:draft),
                "draft-peer"=>tick+expired+draft.Replace("3:Draft","0:Draft"),
                "extra-lock"=>tick+expired+draft.Replace("force.","force, ActiveBattle 81."),
                "wrong-kind"=>tick+expired+(submit?draft:passive),
                "opponent-frame"=>tick+expired+passive.Replace("F84","F83"),
                "no-wait"=>tick+expired,
                "budget-extra"=>tick+expired+(submit?passive:draft)+DeniedLimitNotice,
                "notice"=>tick+expired+(submit?passive:draft)+"!",
                _=>tick+expired+(submit?passive:draft)};
            var after=PE(Context(basis.After,submit),n=>{
                var battles=n["Military"]!["ActiveBattles"]!;
                var blockers=n["Meta"]!["MandatoryTurnBlockers"]!;
                switch(mode){
                    case "own-turn":battles[1]!["EmpirePlayingIndex"]=1;break;
                    case "unknown-actor":battles[1]!.AsObject().Remove("EmpirePlayingIndex");break;
                    case "duplicate-battle":battles[2]!["BattleGuid"]=81;break;
                    case "other-viewer":battles[3]!["ViewerTurn"]!["EmpireIndex"]=2;break;
                    case "wrong-role":battles[1]!["ViewerTurn"]!["ViewerRole"]="Defender";break;
                    case "malformed-flag":battles[2]!["ViewerTurn"]!["CanAcknowledgeResultNow"]="false";break;
                    case "unbound":battles[3]!["ViewerTurn"]!["OwnContenderVerified"]=false;break;
                    case "auto":battles[1]!["ViewerTurn"]!["ForceAIControl"]=true;break;
                    case "confirm":battles[2]!["ViewerTurn"]!["CanConfirmNow"]=true;break;
                    case "unready":battles[2]!["ViewerTurn"]!["OwnConfirmationReady"]=false;break;
                    case "ack":battles[2]!["ViewerTurn"]!["CanAcknowledgeResultNow"]=true;break;
                    case "different-phase":battles[1]!["ViewerTurn"]!["BattleState"]="Deployment";break;
                    case "no-battle":battles.AsArray().Clear();blockers.AsArray().Clear();break;
                    case "siege-only":while(battles.AsArray().Count>1)battles.AsArray().RemoveAt(1);
                        blockers.AsArray().Clear();break;
                    case "missing-block":blockers.AsArray().RemoveAt(0);break;
                    case "wrong-block":blockers[3]!["ReferenceId"]="0";break;
                    case "other-block":blockers.AsArray().Add(new JsonObject{["Category"]="NarrativeEvent"});break;
                    case "stale":n["Meta"]!["IsReady"]=true;break;
                    case "event":n["EventsAndNotifications"]!["HasPendingNarrativeChoice"]=true;break;
                }
            });
            var w=basis with{Before=Context(basis.Before,false),After=after,Body=body};
            var row=PE(order,n=>{
                n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());
                n["OrderType"]=w.Order;n["VerificationMessage"]=actual;
            });
            var chosen=PE(tool,n=>{
                n["ArgumentsJson"]=w.Args.GetRawText();
                n["TimestampUtc"]=mode=="late"?"2026-05-01T08:03:08Z":"2026-05-01T08:03:06Z";
                n["Delivery"]!["BodyChars"]=body.Length;
                n["Delivery"]!["BodySha256"]=Digest(mode=="bad-hash"?body+" ":body);
            });
            bool same=mode=="same-panel-frame";
            string oldLabel=same?label.Replace("F73","F79"):label;
            var first=PE(Signed(mode=="panel-digest"?oldLabel+"stale":oldLabel),n=>{
                n["Turn"]=16;n["EmpireIndex"]=1;n["Round"]=6;n["ProviderCallSequence"]=16;
                n["ToolName"]="view_panel";n["ToolCallId"]="old";n["OrderRows"]=0;
                n["Succeeded"]=true;n["IsEndTurnGate"]=false;n["PendingVerification"]=false;n["VerifiedActions"]=0;
                n["ArgumentsJson"]=mode=="wrong-panel"?"{\"tab\":\"cities\"}":panelArgs;
                n["TimestampUtc"]=mode=="panel-late"?"2026-05-01T08:02:57.8Z":"2026-05-01T08:02:55Z";
                if(mode=="panel-order")n["VerifiedActions"]=1;
                foreach(string k in new[]{"Input","Returned"}){
                    n["Delivery"]![k+"Frame"]=same?79:73;
                    n["Delivery"]![k+"Observation"]=mode=="future-panel"?27:23;
                    n["Delivery"]![k+"CapturedAtUtc"]="2026-05-01T08:02:54Z";
                }
            });
            var original=mode=="no-panel"?"Ordinary text":oldLabel;
            var oldRow=PJ(new{role="tool",name="view_panel",tool_call_id="old",content=original});
            string priorName=submit?"surrender_terms":"view_panel";
            string priorArgs=submit?edit.Args.GetRawText():"{\"tab\":\"diplomacy\"}";
            string priorBody=submit?edit.Body:"Synthetic read.";
            var anchor=PE(Signed(mode=="prior-digest"?priorBody+"!":priorBody),n=>{
                n["Turn"]=16;n["EmpireIndex"]=mode=="prior-seat"?2:1;n["Round"]=7;n["ProviderCallSequence"]=18;
                n["ToolName"]=priorName;n["ToolCallId"]="prior";n["ArgumentsJson"]=priorArgs;
                n["Succeeded"]=mode!="prior-failed";n["IsEndTurnGate"]=false;n["PendingVerification"]=false;
                n["OrderRows"]=submit?1:0;n["VerifiedActions"]=submit?1:0;
                n["TimestampUtc"]=mode=="prior-late"?"2026-05-01T08:03:00.8Z":"2026-05-01T08:02:59.1Z";
                n["Delivery"]!["InputFrame"]=same?79:77;
                n["Delivery"]!["InputObservation"]=25;
                n["Delivery"]!["InputCapturedAtUtc"]="2026-05-01T08:02:58.5Z";
                n["Delivery"]!["ReturnedFrame"]=mode=="prior-frame"?78:79;
                n["Delivery"]!["ReturnedObservation"]=mode=="prior-observation"?25:26;
                n["Delivery"]!["ReturnedCapturedAtUtc"]=mode=="prior-time"?
                    "2026-05-01T08:02:58.9Z":"2026-05-01T08:02:59Z";
            });
            var priorEcho=PJ(new{role="assistant",tool_calls=new[]{new{type="function",id="prior",
                function=new{name=priorName,arguments=mode=="prior-echo"?"{}":priorArgs}}}});
            var prior=PJ(new{role="tool",name=priorName,tool_call_id="prior",
                content=priorBody+(mode=="prior-extra"?" extra":"")+(mode=="prior-clock"?previous.Replace("8/24","7/24"):
                    mode=="duplicate-prior"?previous+previous:previous)});
            var returned=PJ(new{role="tool",name="surrender_terms",tool_call_id="selection",content=body+tail});
            var assistant=PJ(new{role="assistant",tool_calls=new[]{new{type="function",id="selection",
                function=new{name="surrender_terms",arguments=mode=="wrong-echo"?"{}":w.Args.GetRawText()}}}});
            string[] menu=["view_panel","surrender_terms","end_turn"];
            J RequestDoc(J[] messages)=>PJ(new{model=RelayModel,stream=false,messages,
                tools=menu.Select(name=>new{type="function",function=new{name}})});
            var sent=RequestDoc([oldRow,priorEcho,prior]);
            var held=mode=="altered-panel"?PE(oldRow,n=>n["content"]=label+"!"):oldRow;
            var heldPrior=mode=="prior-altered"?PE(prior,n=>n["content"]=priorBody+"!"+previous):prior;
            var next=RequestDoc([held,priorEcho,heldPrior,assistant,returned]);
            if(mode=="menu")next=PE(next,n=>n["tools"]!.AsArray().RemoveAt(2));
            var cfg=PJ(new{GameId="sample",LastLoadId="session",
                RedactedConfig=new{RequireManualBattles=mode!="not-manual",PlayerRoundsPerTurn=mode=="limit"?25:24}});
            J Provider(int seq,int round,J doc,J issued){
                string raw=doc.GetRawText();
                int bytes=Encoding.UTF8.GetByteCount(raw),estimate=(bytes*2+4)/5;
                bool receiver=round==9;
                string clock=receiver?"2026-05-01T08:03:05Z":"2026-05-01T08:02:59Z";
                return PJ(new{CallSequence=seq,Turn=16,EmpireIndex=1,Round=round,SubPhaseIndex=1,SubPhase=1,
                    PhaseKind="Interactive",CallIndexWithinTurn=round,Attempts=1,Succeeded=true,ParseSucceeded=true,
                    HttpStatusCode=200,StreamRequested=false,WireMatches=true,SseChunkCount=0,RequestedModel=RelayModel,
                    ServedModel=RelayModel,OutputCapExceeded=false,PromptTokens=21,CompletionTokens=7,MaxOutputTokens=100,
                    TimestampUtc=receiver?"2026-05-01T08:03:08Z":"2026-05-01T08:03:01Z",TotalElapsedMs=500,
                    FinishReason="tool_calls",RequestSha256=Digest(raw),ActiveTools=menu,ActiveToolCount=menu.Length,
                    DecisionView=new{Schema=1,Turn=16,Seat=1,Frame=receiver?84:79,
                        SeatObservation=receiver?31:26,CapturedAtUtc=clock},
                    BudgetCheck=new{Enforced=true,InputLimit=mode=="required-budget"?estimate:90000,ContextWindow=100000,
                        OutputReserve=100,ActualInput=21,EstimatedInputTokens=estimate,CandidateUtf8Bytes=bytes,
                        WireCompaction=(string?)null,PreflightViolation=(string?)null,PostflightViolation=(string?)null},
                    ReturnedToolDigests=new[]{ToolDigest(issued.S("ToolCallId"),issued.S("ToolName"),issued.S("ArgumentsJson"))}});
            }
            var earlier=PE(Provider(16,6,RequestDoc([PJ(new{role="user",content="Synthetic battle review."})]),first),n=>{
                n["DecisionView"]!["Frame"]=70;n["DecisionView"]!["SeatObservation"]=22;
                n["DecisionView"]!["CapturedAtUtc"]="2026-05-01T08:02:51Z";
                n["TimestampUtc"]="2026-05-01T08:02:53Z";
            });
            var previousDoc=RequestDoc([mode=="prior-no-label"?PE(oldRow,n=>n["content"]="Old read."):oldRow]);
            var predecessor=PE(Provider(18,7,previousDoc,anchor),n=>{
                n["DecisionView"]!["Frame"]=same?79:73;n["DecisionView"]!["SeatObservation"]=24;
                n["DecisionView"]!["CapturedAtUtc"]="2026-05-01T08:02:56Z";
                n["TimestampUtc"]="2026-05-01T08:02:58Z";
                if(mode=="prior-round")n["Round"]=5;
                if(mode=="prior-marker")n.AsObject().Remove("DecisionView");
                if(mode=="prior-size")n["BudgetCheck"]!["CandidateUtf8Bytes"]=1;
            });
            if(mode=="prior-wire")previousDoc=PE(previousDoc,n=>n["changed"]=true);
            if(mode=="prior-absent")previousDoc=default;
            var source=Provider(19,8,sent,chosen);
            var reply=Provider(21,9,next,PJ(new{ToolName="view_panel",ToolCallId="fresh",ArgumentsJson=panelArgs}));
            if(mode=="clock-read")reply=PE(reply,n=>n["DecisionView"]!["SeatObservation"]=32);
            if(mode=="clock-time")reply=PE(reply,n=>n["DecisionView"]!["CapturedAtUtc"]="2026-05-01T08:03:05.0000001Z");
            if(mode=="clock-frame")reply=PE(reply,n=>n["DecisionView"]!["Frame"]=85);
            if(mode=="clock-seat")reply=PE(reply,n=>n["DecisionView"]!["Seat"]=0);
            if(mode=="cross-turn")reply=PE(reply,n=>n["Turn"]=17);
            if(mode is "no-marker" or "no-clock-receiver" or "no-clock-both")
                reply=PE(reply,n=>n.AsObject().Remove("DecisionView"));
            if(mode is "no-clock-issuer" or "no-clock-both")source=PE(source,n=>n.AsObject().Remove("DecisionView"));
            if(mode=="no-clock-null")source=PE(source,n=>n["DecisionView"]=null);
            if(mode=="repeated")source=PE(source,n=>n["Attempts"]=2);
            if(mode=="extra-tool")source=PE(source,n=>n["ReturnedToolDigests"]!.AsArray().Add(new string('0',64)));
            J Index(J view,int sequence,string stage)=>PJ(new{Seat=1,Turn=16,ToolName="surrender_terms",ActionId="selection",
                ActionType=w.Kind,Seq=sequence,Stage=stage,SandboxFrame=view.P("Meta").I("SandboxFrame"),
                Sha256=Digest(view.GetRawText())});
            var pre=Index(w.Before,11,"pre_action");var post=Index(w.After,12,"post_settle");
            J[] stream=mode=="intervening"?[earlier,predecessor,source,PE(reply,n=>n["CallSequence"]=20),reply]:
                [earlier,predecessor,source,reply];
            J[] ledger=mode=="prior-missing"?[first,chosen]:mode=="prior-duplicated"?[first,anchor,anchor,chosen]:
                [first,anchor,chosen];
            var tr=new Trial(new TransitControl([row],ledger),stream,[pre,post],cfg);
            foreach(int seq in new[]{16,18,19,21}){
                tr.transitProviders.Add(seq);
                tr.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,
                    !(mode=="earlier-sign" && seq==16 || mode=="prior-sign" && seq==18 ||
                      mode=="issuer-sign" && seq==19 || mode=="receiver-sign" && seq==21)));
            }

            var result=next.List("messages").Last();
            var window=tr.WinWindow(source,reply,stream,sent,next,[chosen],chosen,[result],body,previousDoc);
            tr.CheckValue("OrderReceipt",16,1,8,84,"accepted","1","1");
            tr.CheckValue("ActionFrames",16,1,8,84,"pair","pair","pair");
            tr.CheckWinTerms(w,row,chosen,pre,post,0,1,window);
            string reason=submit?"WarPairWithoutSubmissionReadback":"WarPairWithoutSurrenderEditor";
            var context=new TargetAssessment("ContextOnly",reason);
            tr.RecordOutcome(row,chosen,0,0,null,body,context);
            bool heldReceipt=tr.outcomes.Single() is {State:"Match",Returned:WinReceiverUnknown};
            tr.FinishWinTerms();
            var outcome=tr.outcomes.Single();
            var evidence=tr.directTargets.Single();
            string expected=accept?"Match":WinReceiverUnknown;
            string detail=accept?"NoCompanionRule":mode=="bad-hash"?"NoImmediateBody":"PrimaryReceiptIncomplete";
            check(heldReceipt && outcome.Returned==expected && outcome.Acknowledged=="Match" &&
                tr.checks.Single(x=>x.Stage=="FeedbackFacts").Status==expected &&
                tr.diplomaticDetailRows.Single().State==detail &&
                tr.termsWaiting.Count==0 && ReferenceEquals(evidence.Order,outcome) &&
                ReferenceEquals(evidence.Evidence,context) && !ConfirmedTarget(evidence) &&
                tr.checks.Single(x=>x.Stage=="SimulationTarget").Status=="ContextOnly",
                "clock-"+(submit?"send-":"edit-")+mode);
        }

        foreach(bool submit in new[]{false,true}){
            Probe(submit,"complete",true);
            foreach(string mode in new[]{"clock-absent","wrong-phase","wrong-count","no-expiry","bad-frame","duplicate",
                "wrong-kind","budget-extra","notice","wrong-sender","missing-alert","forged","own-turn","unknown-actor",
                "duplicate-battle","other-viewer","unbound","auto","confirm","unready","ack","different-phase",
                "missing-block","other-block","stale","event","late","bad-hash","panel-digest","no-panel","prior-clock",
                "wrong-echo","altered-panel","menu","not-manual","limit","required-budget","clock-read","clock-time",
                "clock-frame","clock-seat","cross-turn","no-marker","repeated","extra-tool","intervening","earlier-sign",
                "issuer-sign","receiver-sign","wrong-role","malformed-flag","wrong-panel","duplicate-prior",
                "no-clock-issuer","no-clock-receiver","no-clock-both","no-clock-null","same-panel-frame","future-panel",
                "prior-digest","prior-seat","prior-failed","prior-late","prior-frame","prior-observation","prior-time",
                "prior-echo","prior-extra","prior-altered","prior-round","prior-marker","prior-missing","prior-duplicated",
                "prior-sign","prior-no-label","prior-wire","prior-absent","prior-size","panel-order","panel-late"})Probe(submit,mode);
        }
        foreach(string mode in new[]{"draft-peer","extra-lock","wrong-block"})Probe(false,mode);
        foreach(string mode in new[]{"opponent-frame","no-wait","reversed","old-alert","no-battle","siege-only"})Probe(true,mode);
    }
}
