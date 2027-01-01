using System.Text;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic envelopes only. Inject the same read-only checks that
    // CompareMessages and CompareActions have completed at this hook.
    static void RetiredPanelWordingControls(Action<bool,string> verify)
    {
        const string turnTag="[Player view T9 E1 F14]\n";
        const string page="[Panel page 1/1]";
        const string shown="[Superseded T9 E1 F14. Historical observation only. Use the current controls at F17, or refresh before acting.]\n";
        const string wait="No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.";
        const string lockout="No \u0060battle_command\u0060 available (";
        const string control="You can end this side's round directly with";
        const string actionBody="SUCCESS: Synthetic confirmation.";
        const string expiry=" Tactical instructions from frames before T9 E1 F17 have expired. Check current controls before acting.";
        const string ticket="bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string hidden="PRIVATE_FIXTURE_TAG";
        const long obs=4_500_000_000L;
        string At(int n)=>DateTimeOffset.UnixEpoch.AddDays(5).AddSeconds(n).ToString("O");
        J Chat(J x,string content)=>PJ(new{role="tool",tool_call_id=x.S("ToolCallId"),name=x.S("ToolName"),content});
        J Parent(J[] group)=>PJ(new{role="assistant",content="",tool_calls=group.Select((x,index)=>new{
            index,type="function",id=x.S("ToolCallId"),function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}}).ToArray()});
        J Envelope(IEnumerable<J> rows,string[] names)=>PJ(new{stream=false,parallel_tool_calls=true,model=RelayModel,
            tools=names.Select(name=>new{type="function",function=new{name,parameters=new{type="object"}}}).ToArray(),
            messages=rows.ToArray()});

        void Probe(string mode,bool pass=false,int phase=2,int round=1,bool capCase=false)
        {
            bool ordinary=phase==1,earlier=round>1,peer=ordinary && !capCase;
            string kind=ordinary?"Interactive":"WakeUp";
            string anchor=capCase?"move_army":ordinary?"resolve_event":earlier?"battle_command":"acknowledge_report";
            string operation=capCase?"move_army":"synthetic";
            string[] active=["view_panel","map_hex",anchor],fresh=["view_panel","map_hex"];
            if(capCase)active=fresh=["view_panel","move_army","end_turn"];
            int cap=capCase?round+2:ordinary?40:mode=="short-reply"?4:10;
            string channel=ordinary?"turn":"reply";
            string clock=$"\n\n[T9 E1 {channel} response {round+1}/{cap}] {cap-round} response(s) left including this one.";
            string palette=anchor=="acknowledge_report"?
                "\n[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: \u0060acknowledge_report\u0060 (\u0060Unavailable\u0060) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]":
                $"\n[Dynamic Palette Update] Currently unavailable: \u0060{anchor}\u0060. Check the current panel for pending choices. Removing a tool does not confirm resolution.";
            string note=earlier?expiry:" Your observed decisions at frame 17: ActiveBattle 37.\nCurrent synthetic advice.";
            string tail=palette+clock+note;
            if(capCase){
                tail=clock+(earlier?expiry:"")+" Your private notes do not close decisions or submit end_turn."+
                    $"\n\n[RoundCapNotice:{round+1}/{cap}]\nTURN INPUT NOTICE. 2 tool-calling rounds remain in this turn. "+
                    "Review optional actions and their receipts now. Leave the final call for `end_turn(summary=...)` or a required decision. "+
                    "The host will hold unresolved input and cannot choose for you.";
            }
            var config=PJ(new{Status=mode=="paused"?"Paused":"Completed",GameId="fixture",LastLoadId="sample",
                RedactedConfig=new{PlayerRoundsPerTurn=capCase?cap:40,TacticalWakeUpRounds=10,RequireManualBattles=true}});
            J Tool(string id,string name,string args,string signed,int f,int from,int g,int to,int time,bool order=false)
            {
                object? observation=order?new{Turn=9,EmpireIndex=1,GameId="fixture",LoadId="sample",
                    InputFrame=f,ReturnedFrame=g,ActionIds=new[]{id}}:null;
                return PJ(new{Turn=9,EmpireIndex=1,Round=round,ProviderCallSequence=12,ToolName=name,ToolCallId=id,
                    ArgumentsJson=args,TargetKey=order?"test":"military",TimestampUtc=At(time),Succeeded=true,ErrorCode="",
                    IsEndTurnGate=false,PendingVerification=false,VerifiedActions=order?1:0,OrderRows=order?1:0,
                    StateDiffSummary=order?"Synthetic confirmation.":page,ReceiptId=order?ticket:null,Observation=observation,
                    Delivery=new{Schema=1,InputFrame=f,InputObservation=obs+from,InputCapturedAtUtc=At(from),
                        ReturnedFrame=g,ReturnedObservation=obs+to,ReturnedCapturedAtUtc=At(to),
                        BodyChars=signed.Length,BodySha256=Digest(signed)}});
            }
            J Call(int seq,int local,J doc,J[] issued,string[] names,int f,int at,int done)
            {
                string raw=doc.GetRawText();
                return PJ(new{Turn=9,EmpireIndex=1,CallSequence=seq,Round=local,SubPhase=phase,SubPhaseIndex=phase,PhaseKind=kind,
                    CallIndexWithinTurn=(phase-1)*40+local,TimestampUtc=At(done),TotalElapsedMs=1000,Attempts=1,Succeeded=true,
                    HttpStatusCode=200,ParseSucceeded=true,StreamRequested=false,SseChunkCount=0,WireMatches=true,
                    ParallelToolCallsWireSent=true,PromptTokens=21,CompletionTokens=11,RequestedModel=RelayModel,ServedModel=RelayModel,
                    FinishReason="tool_calls",OutputCapExceeded=false,ActiveTools=names,ActiveToolCount=names.Length,
                    ExcludedTools=new{acknowledge_report="Unavailable"},RequestSha256=Digest(raw),
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                    DecisionView=new{Schema=1,Turn=9,Seat=1,Frame=f,SeatObservation=obs+at,CapturedAtUtc=At(at)},
                    ReturnedToolDigests=issued.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
            }

            var old=new List<string>{control+" end_round."};
            var current=new List<string>{"Previous round control was end_round."};
            if(capCase){
                old[0]=wait;
                current[0]="[Previous phase]";
            }else if(ordinary){
                old.Add(wait+"\n"+lockout+"pending).");
                current.Add("[Previous phase]\nPrevious battle command status (pending).");
            }else if(!earlier){
                old.Add(control+" inspect.");
                current.Add("Previous round control was inspect.");
                old.Add("Unit list.");current.Add("Unit list.");
            }
            if(mode=="unconverted")current[0]=old[0];
            if(mode=="mixed"){
                old[0]+="\n[Panel input T9 E1 F14]";
                current[0]+="\n[Panel input T9 E1 F14]";
            }
            if(mode=="pre-rewritten")old[0]=current[0];
            if(mode=="extra-page"){
                old[0]+="\n"+page.ToLowerInvariant();
                current[0]+="\n"+page.ToLowerInvariant();
            }
            string Content(string v)=>page+"\n"+hidden+" \U0001F5FA\r\n"+v;
            var rows=new List<J>();var wire=new List<string>();
            for(int i=0;i<old.Count;i++){
                string args=PJ(new{tab="military",targetId="battle:"+(37+i)}).GetRawText();
                rows.Add(Tool("panel"+i,"view_panel",args,turnTag+Content(old[i]),14,10,14,10,11));
                wire.Add(shown+Content(current[i])+"\r\n");
            }
            if(peer){
                rows.Add(Tool("group","view_panel","{\"tab\":\"military\"}",page+"\nSummary.",14,10,14,10,11));
                wire.Add(page+"\nSummary.\r\n");
            }
            rows.Add(Tool("action",anchor,capCase?"{\"armyId\":\"81\",\"x\":2,\"y\":3,\"maxTurns\":1}":"{}",
                actionBody,14,10,17,14,16,true));
            wire.Add(actionBody+tail);
            var batch=rows.ToArray();
            J action=PJ(new{Turn=9,EmpireIndex=1,Round=round,PhaseKind=kind,SubPhaseIndex=phase,SubPhase=(phase-1)*20+round,
                ToolCallId="action",ActionId="action",ReceiptId=ticket,ActionType=operation,TimestampUtc=At(15),
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                FailureCode="",EngineFailureFlags=Array.Empty<string>(),Outcome="Applied"});
            if(capCase)action=PE(action,n=>n["OrderType"]="OrderGoTo");
            switch(mode){
                case "cap-hidden":wire[^1]=actionBody+clock;break;
                case "cap-limit":config=PE(config,n=>n["RedactedConfig"]!["PlayerRoundsPerTurn"]=cap+1);break;
                case "cap-phase":wire[^1]=wire[^1].Replace("turn response","reply response");break;
                case "cap-index":wire[^1]=wire[^1].Replace("[RoundCapNotice:2/3]","[RoundCapNotice:3/3]");break;
                case "cap-word":wire[^1]=wire[^1].Replace("cannot choose","will choose");break;
                case "cap-double":wire[^1]+=tail;break;
                case "cap-expired":wire[^1]=wire[^1].Replace(clock,clock+expiry);break;
                case "cap-wait":wire[^1]=wire[^1].Replace(clock,clock+" Your observed decisions at frame 17: ActiveBattle 37.");break;
                case "cap-native":action=PE(action,n=>n["OrderType"]="OtherOrder");break;
                case "cap-footer":wire[^1]+=" ";break;
                case "cap-split":wire[0]+=tail;wire[^1]=actionBody;break;
                case "missing-end":wire[0]=wire[0][..^2];break;
                case "single-lf":wire[0]=wire[0][..^2]+"\n";break;
                case "empty-selector":batch[0]=PE(batch[0],n=>n["ArgumentsJson"]="{\"tab\":\"military\",\"targetId\":\"battle:27:\"}");break;
                case "double-end":wire[0]+="\r\n";break;
                case "interior-crlf":wire[0]=wire[0].Replace("\r\nPrevious","\nPrevious");break;
                case "byte":wire[0]=wire[0].Replace(hidden,"changed");break;
                case "wrong-issuer":wire[0]=wire[0].Replace("F14","F13");break;
                case "wrong-receiver":wire[0]=wire[0].Replace("F17","F20");break;
                case "wrong-seat":wire[0]=wire[0].Replace("E1","E0");break;
                case "extra-head":wire[0]=shown+wire[0];break;
                case "peer-body":wire[^2]="changed";break;
                case "peer-order":(wire[0],wire[1])=(wire[1],wire[0]);break;
                case "wrong-sha":batch[0]=PE(batch[0],n=>n["Delivery"]!["BodySha256"]=Digest(wire[0]));break;
                case "wrong-length":batch[0]=PE(batch[0],n=>n["Delivery"]!["BodyChars"]=wire[0].Length);break;
                case "length-alias":batch[0]=PE(batch[0],n=>n["Delivery"]!["bodyChars"]=1);break;
                case "summary":batch[0]=PE(batch[0],n=>n["StateDiffSummary"]=turnTag);break;
                case "panel-alert":batch[0]=PE(batch[0],n=>n["Delivery"]!["PanelAlert"]=true);break;
                case "selector":batch[0]=PE(batch[0],n=>n["ArgumentsJson"]="{\"tab\":\"military\",\"targetId\":\"city:37\"}");break;
                case "wrong-key":batch[0]=PE(batch[0],n=>n["TargetKey"]="cities");break;
                case "read-advanced":batch[0]=PE(batch[0],n=>n["Delivery"]!["ReturnedObservation"]=obs+11);break;
                case "wrong-sequence":batch[0]=PE(batch[0],n=>n["ProviderCallSequence"]=7);break;
                case "terminal-body":wire[^1]="other"+tail;break;
                case "no-clock":wire[^1]=actionBody+palette;break;
                case "two-clocks":wire[^1]+=clock;break;
                case "wrong-mode":wire[^1]=wire[^1].Replace("reply response","turn response");break;
                case "bad-menu":wire[^1]=wire[^1].Replace("Unavailable","Changed");break;
                case "false-title":wire[^1]+="\n[Player view T9 E1 F17]";break;
                case "expiry":wire[^1]=wire[^1].Replace(expiry,"");break;
                case "extra-tail":wire[^1]+="\nExtra";break;
                case "wrong-frame":wire[^1]=wire[^1].Replace("frame 17","frame 16");break;
                case "scope":batch[^1]=PE(batch[^1],n=>n["Observation"]!["GameId"]="elsewhere");break;
                case "load":batch[^1]=PE(batch[^1],n=>n["Observation"]!["LoadId"]="other");break;
                case "second-id":batch[^1]=PE(batch[^1],n=>n["Observation"]!["ActionIds"]!.AsArray().Add("second"));break;
                case "action-id":action=PE(action,n=>n["ActionId"]="other");break;
                case "wrong-receipt":action=PE(action,n=>n["ReceiptId"]="other");break;
                case "unposted":action=PE(action,n=>n["PostOrderResponseValue"]=2);break;
                case "action-time":action=PE(action,n=>n["TimestampUtc"]=At(17));break;
                case "gate":batch[^1]=PE(batch[^1],n=>n["IsEndTurnGate"]=true);break;
                case "pending":batch[^1]=PE(batch[^1],n=>n["PendingVerification"]=true);break;
            }

            const string preceding="[Player view T9 E1 F14]\nPrior page.";
            var previous=PE(capCase
                ?Tool("before","view_panel","{\"tab\":\"military\"}",preceding,14,4,14,4,4)
                :Tool("before","view_panel","{}","snapshot",12,2,12,2,3),n=>{
                n["ProviderCallSequence"]=10;n["Round"]=earlier?round-1:1;
            });
            var prefix=new List<J>{PJ(new{role="system",content="fixture"}),PJ(new{role="user",content="synthetic"})};
            J precedingDoc=Envelope(prefix,active);
            J last=PE(Call(10,earlier?round-1:1,precedingDoc,[previous],active,12,1,3),n=>{
                if(!earlier){n["SubPhase"]=1;n["SubPhaseIndex"]=1;n["PhaseKind"]="Interactive";n["CallIndexWithinTurn"]=1;}
            });
            if(earlier){
                prefix.Add(Parent([previous]));
                string prior=mode=="cap-prior-body"?preceding+" extra":preceding;
                prefix.Add(Chat(previous,capCase?
                    prior+$"\n\n[T9 E1 turn response {round}/{cap}] 3 response(s) left including this one.":
                    "[Player view T9 E1 F12]\nPrior page."));
            }
            var sent=Envelope(prefix,active);
            var nextMessages=new List<J>(prefix){Parent(batch)};
            for(int i=0;i<batch.Length;i++)nextMessages.Add(Chat(batch[i],wire[i]));
            if(mode=="reordered")(nextMessages[^2],nextMessages[^1])=(nextMessages[^1],nextMessages[^2]);
            if(mode=="echo")nextMessages[prefix.Count]=PE(nextMessages[prefix.Count],n=>
                n["tool_calls"]![0]!["function"]!["arguments"]="{}");
            if(mode=="prior-rewritten")nextMessages[3]=Chat(previous,"[Player view T9 E1 F12]\nDifferent.");
            if(mode=="cap-prefix")nextMessages[1]=PJ(new{role="user",content="altered"});
            var received=Envelope(nextMessages,fresh);
            var follow=PE(Tool("next","view_panel","{}","later read",21,24,21,24,25),n=>{
                n["ProviderCallSequence"]=15;n["Round"]=round+1;
            });
            var source=Call(12,round,sent,batch,active,14,capCase && earlier?4:5,8);
            var next=Call(15,round+1,received,[follow],fresh,17,14,21);
            switch(mode){
                case "call-phase":next=PE(next,n=>n["SubPhaseIndex"]=phase+1);break;
                case "call-turn":next=PE(next,n=>n["Turn"]=10);break;
                case "call-seat":next=PE(next,n=>n["EmpireIndex"]=2);break;
                case "call-index":next=PE(next,n=>n["CallIndexWithinTurn"]=round+1);break;
                case "no-marker":next=PE(next,n=>n["DecisionView"]=null);break;
                case "later-marker":next=PE(next,n=>n["DecisionView"]!["SeatObservation"]=obs+15);break;
                case "marker-time":next=PE(next,n=>n["DecisionView"]!["CapturedAtUtc"]=At(15));break;
                case "late-source":source=PE(source,n=>n["TimestampUtc"]=At(10));break;
                case "overlap":next=PE(next,n=>n["TotalElapsedMs"]=5000);break;
                case "request-sha":next=PE(next,n=>n["RequestSha256"]=Digest("unbound"));break;
                case "unlisted":next=PE(next,n=>n["ActiveTools"]![1]="other");break;
                case "parallel":source=PE(source,n=>n["ParallelToolCallsWireSent"]=false);break;
                case "wrong-provider":source=PE(source,n=>n["ServedModel"]="other");break;
                case "retried":next=PE(next,n=>n["Attempts"]=2);break;
                case "no-manual":config=PE(config,n=>n["RedactedConfig"]!["RequireManualBattles"]=false);break;
                case "running":config=PE(config,n=>n["Status"]="Running");break;
            }
            var interleaved=PE(source,n=>{
                n["CallSequence"]=13;n["EmpireIndex"]=mode=="intervening"?1:2;n["Round"]=9;n["CallIndexWithinTurn"]=9;
            });
            bool initial=ordinary && !earlier;
            J[] series=initial?[source,interleaved,next]:[last,source,interleaved,next];
            J[] stream=initial?[..batch,follow]:[previous,..batch,follow];
            var trial=new Trial(new TransitControl([action],stream),series,config);
            if(capCase && earlier && mode!="cap-prior-unbound"){
                trial.transitProviders.Add(10);
                trial.mixedChecks.Add(new(10,1,"RemoteHttp",true,true,true,true,true));
                trial.NoteWireSize(last,precedingDoc);
            }
            foreach(var (c,doc) in new[]{(source,sent),(next,received)}){
                int seq=c.I("CallSequence");
                if(seq!=15 || mode!="provider")trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,seq!=12 || mode!="passage"));
                trial.NoteWireSize(c,doc);
            }
            var repeated=new HashSet<string>(StringComparer.Ordinal);
            if(mode=="reused")repeated.Add("panel0");
            trial.CheckValue("ExecutionPair",9,1,round,17,"synthetic","1","1");
            int offset=trial.checks.Count;
            bool already=mode=="retired";
            for(int i=0;i<batch.Length;i++){
                var x=batch[i];string name=x.S("ToolName");
                foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"})
                    trial.CheckValue(stage,9,1,round,-1,name,"yes","yes",mode=="schema" && stage=="ArgumentSchema"?"Unbound":null);
                trial.CheckValue("WholeFeedbackBody",9,1,round,x.P("Delivery").I("ReturnedFrame"),name,"complete",
                    i>=old.Count?"complete":"altered",i<old.Count && already?"RetiredView":null);
            }
            trial.CheckValue("OrderReceipt",9,1,round,-1,"synthetic","1","1");
            trial.CheckValue("ActionFrames",9,1,round,mode=="pair-frame"?16:17,operation,"pair","pair");
            if(mode!="missing-pair")trial.CheckValue("ExecutionPair",9,1,round,17,operation,"1","1");
            if(mode=="duplicate-pair")trial.CheckValue("ExecutionPair",9,1,round,17,operation,"1","1");
            trial.CheckValue("OrderReceipt",9,1,round,17,operation+".Execution","1",mode=="invalid-execution"?"0":"1");
            var original=trial.checks.ToArray();
            void Visit()=>trial.NoteSuperseded(source,next,sent,received,batch,repeated,offset);
            Visit();
            if(mode=="reentry")Visit();
            var summary=PJ(trial.RetiredPanelWordingReport());
            var all=summary.List("Rows").ToArray();
            var pages=all.SelectMany(x=>x.List("Pages")).ToArray();
            bool exact=all is [var row] && row.I("Sent")==12 && row.I("Received")==15 &&
                (capCase ? row.I("PenultimateNoticeResponse")==round+1 : !row.P("PenultimateNoticeResponse").Known()) &&
                row.I("Phase")==phase && row.I("Round")==round && row.I("DecisionFrame")==17 &&
                row.P("DecisionObservation").D()==obs+14 && row.I("HostChars")==tail.Length &&
                pages.Length==old.Count && pages.Select((x,i)=>x.I("Slot")==i+1 && x.I("Frame")==14 &&
                    x.P("Observation").D()==obs+10 && x.I("OriginalChars")==turnTag.Length+Content(old[i]).Length &&
                    x.I("PresentedChars")==wire[i].Length && x.I("WaitChanges")==((capCase || ordinary && i==1)?1:0) &&
                    x.I("AvailabilityChanges")==((ordinary && i==1)?1:0) &&
                    x.I("RoundChanges")==((!capCase && (i==0 || !ordinary && i==1))?1:0)).All(x=>x) &&
                summary.I("WithPhraseChanges")==Math.Min(2,old.Count) &&
                summary.I("OriginalMismatch")==(!already?old.Count:0) && summary.I("OriginalRetiredView")==(!already?0:old.Count);
            verify((pass?exact:all.Length==0) && summary.I("Reconstructed")==pages.Length && summary.B("DiagnosticOnly") &&
                !summary.B("OriginalBodyReceived") && !summary.B("VerifiedHostAdvice") &&
                new[]{"Score","FullBody","CurrentPanel","Execution","Feedback","Target","Delivery"}.All(x=>summary.I(x+"Credit")==0) &&
                trial.checks.SequenceEqual(original) && trial.supersededCandidates.Count==0 &&
                !new[]{hidden,ticket,"panel0","Synthetic confirmation.","ActiveBattle 37"}.Any(s=>summary.GetRawText().Contains(s)),
                (capCase?"retired.cap.":"retired.wording.")+mode);
        }

        Probe("penultimate",true,1,1,true);
        Probe("penultimate-prior",true,1,2,true);
        Probe("cap-prior-body",false,1,2,true);
        Probe("cap-prior-unbound",false,1,2,true);
        foreach(string mode in new[]{"cap-hidden","cap-limit","cap-phase","cap-index","cap-word","cap-double",
            "cap-expired","cap-wait","cap-native","cap-footer","cap-split","cap-prefix","wrong-sha","wrong-length",
            "byte","reordered","echo","pending","call-phase","call-turn","call-seat","request-sha","wrong-provider",
            "no-manual","wrong-receipt","missing-pair","invalid-execution","no-marker","later-marker","intervening",
            "provider","passage","reentry","running"})Probe(mode,false,1,1,true);
        Probe("ordinary",true,1);
        Probe("wake",true);
        Probe("later",true,4,6);
        Probe("short-reply",true);
        Probe("paused",true);
        Probe("retired",true);
        Probe("peer-body",false,1);
        foreach(string mode in new[]{"expiry","extra-tail","prior-rewritten"})Probe(mode,false,4,6);
        foreach(string mode in new[]{
            "missing-end","single-lf","empty-selector","double-end","interior-crlf","byte","wrong-issuer","wrong-receiver","wrong-seat",
            "unconverted","mixed","pre-rewritten","extra-page","extra-head","peer-order","wrong-sha","wrong-length",
            "length-alias","summary","panel-alert","selector","wrong-key","read-advanced","wrong-sequence","terminal-body",
            "no-clock","two-clocks","wrong-mode","bad-menu","false-title","wrong-frame","scope","load","second-id",
            "action-id","wrong-receipt","unposted","action-time","gate","pending","reordered","echo","call-phase",
            "call-turn","call-seat","call-index","no-marker","later-marker","marker-time","late-source","overlap",
            "request-sha","unlisted","parallel","wrong-provider","retried","no-manual","running","intervening","provider",
            "passage","reused","schema","pair-frame","missing-pair","duplicate-pair","invalid-execution","reentry"})Probe(mode);
    }
}
