using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the pre-existing file digest and provider checks are represented by
    // fixtures. The envelope measurement, typed echoes and clocks are real.
    static void SupersededControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        RetiredPanelWordingControls(verify);
        const string hidden="SYNTHETIC_PANEL_CONTENT";
        const string old="[Player view T8 E1 F21]\n";
        const string middle="[Player view T8 E1 F24]\n";
        const string label="[Superseded T8 E1 F21. Historical observation only. Use the current controls at F28, or refresh before acting.]\n";
        const string inner="[Superseded T8 E1 F24. Historical observation only. Use the current controls at F28, or refresh before acting.]\n";
        const string panel="[Panel page 1/1]\n"+hidden+" \u03b1\r\nlast";
        const string preview="## Battle Preview (READ-ONLY, no order dispatched): Army \u00607\u0060 @(2,2)";
        const string refusal="ERROR [BattlePreviewUnavailable]: no estimate.\nUnconfirmed.";
        const string header="\n\n[T8 E1 turn response 3/24] 22 response(s) left including this one.";
        const string expired=" Tactical instructions from frames before T8 E1 F28 have expired. Check current controls before acting.";
        const string waiting=" Your observed decisions at frame 28: ";
        const long obs=4_300_000_001L;
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int n)=>DateTimeOffset.UnixEpoch.AddDays(2).AddSeconds(n).ToString("O");
        var menu=new[]{"view_panel","battle_preview","battle_command","map_hex"};
        var schemas=menu.Select(name=>new{type="function",function=new{name,parameters=new{type="object"}}}).ToArray();
        var cfg=Data(new{Status="Completed",GameId="fixture",LastLoadId="sample",
            RedactedConfig=new{PlayerRoundsPerTurn=24,TacticalWakeUpRounds=3,RequireManualBattles=true}});
        J Echo(J x,int i)=>Data(new{index=i,id=x.S("ToolCallId"),type="function",
            function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}});
        J Chat(string id,string tool,string content)=>Data(new{role="tool",tool_call_id=id,name=tool,content});
        J Message(J[] messages)=>Data(new{stream=false,model=RelayModel,tools=schemas,messages});
        J Tool(int slot,string name,string args,string signed,int f,int from,int g,int to,int at,bool failed=false)
        {
            bool order=name=="battle_command";
            return Data(new{ProviderCallSequence=5,Turn=8,EmpireIndex=1,Round=2,ToolName=name,ToolCallId="item"+slot,
                ArgumentsJson=args,TimestampUtc=At(at),IsEndTurnGate=false,VerifiedActions=order?1:0,
                Succeeded=!failed,PendingVerification=false,OrderRows=order?1:0,ErrorCode=failed?"BattlePreviewUnavailable":"",
                ReceiptId=order?"fixture"+slot:null,Observation=(object?)null,
                StateDiffSummary=FirstAlertLine(signed.StartsWith("[Player view T",StringComparison.Ordinal)
                    ?signed[(signed.IndexOf('\n')+1)..]:signed),
                Delivery=new{Schema=1,InputFrame=f,InputObservation=obs+from,InputCapturedAtUtc=At(from),
                    ReturnedFrame=g,ReturnedObservation=obs+to,ReturnedCapturedAtUtc=At(to),
                    BodyChars=signed.Length,BodySha256=Digest(signed)}});
        }
        J Mark(int r)=>r==2?
            Data(new{Schema=1,Turn=8,Seat=1,Frame=21,SeatObservation=obs+1,CapturedAtUtc=At(1)}):
            Data(new{Schema=1,Turn=8,Seat=1,Frame=28,SeatObservation=obs+16,CapturedAtUtc=At(16)});
        J Call(int seq,int r,J doc,J[] rows)
        {
            string raw=doc.GetRawText();
            return Data(new{CallSequence=seq,Turn=8,EmpireIndex=1,Round=r,SubPhase=1,SubPhaseIndex=1,
                PhaseKind="Interactive",CallIndexWithinTurn=r,Attempts=1,Succeeded=true,ParseSucceeded=true,
                HttpStatusCode=200,StreamRequested=false,WireMatches=true,SseChunkCount=0,RequestedModel=RelayModel,
                ServedModel=RelayModel,TimestampUtc=At(r==2?5:22),TotalElapsedMs=1000,FinishReason="tool_calls",
                PromptTokens=21,CompletionTokens=11,OutputCapExceeded=false,RequestSha256=Digest(raw),
                BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                ActiveTools=menu,ActiveToolCount=menu.Length,DecisionView=Mark(r),
                ReturnedToolDigests=rows.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
        }

        void Probe(string mode,bool pass=false)
        {
            string extra=mode switch{
                "diplomacy"=>waiting+"DiplomaticProposal 2:Treaty:Proposed.",
                "draft"=>waiting+"SurrenderDraft 3:Draft:force.",
                "draft-self"=>waiting+"SurrenderDraft 1:Draft:force.",
                "private"=>waiting+"SurrenderDraft 2:Draft:propose.",
                "wrong-footer-frame"=>waiting.Replace("28","27")+"DiplomaticProposal 2:Treaty:Proposed.",
                "bad-status"=>waiting+"DiplomaticProposal 2:Treaty:Signed.",
                "wait"=>"\n[PassiveBattleWaitEnded: skipped 1 unchanged poll(s)]",
                "duplicate-clock"=>header,
                "extra"=>" other",
                _=>""};
            bool former=mode!="no-previous";
            string suffix=header+(former?expired:"")+extra;
            if(mode=="no-expiry")suffix=header;
            if(mode=="wrong-limit")suffix=suffix.Replace("3/24","3/23");
            if(mode=="wrong-counter")suffix=suffix.Replace("22 response","23 response");
            if(mode=="no-clock")suffix="";
            var sentRows=new[]{
                Tool(0,"view_panel","{\"tab\":\"military\"}",old+panel,21,7,21,7,8),
                Tool(1,"battle_command","{\"action\":\"confirm\"}","OK action",21,7,24,9,10),
                Tool(2,"battle_preview","{\"armyId\":\"7\"}",middle+preview,24,11,24,11,12),
                Tool(3,"battle_preview","{\"armyId\":\"8\"}",middle+refusal,24,11,24,11,13,true),
                Tool(4,"battle_command","{\"action\":\"end_round\"}","OK phase",24,11,28,16,17)
            };
            string[] echoText={label+panel+(mode=="plain"?"":"\r\n"),"OK action",inner+preview,inner+refusal,"OK phase"+suffix};
            var provider=sentRows.Select(Echo).ToArray();
            void Row(int i,Action<JsonNode> action)=>sentRows[i]=edit(sentRows[i],action);
            void StampEdit(int i,string key,JsonNode? value)=>Row(i,x=>x["Delivery"]![key]=value);
            switch(mode){
                case "changed":echoText[3]+=" ";break;
                case "restored-byte":echoText[0]=echoText[0].Replace("last","lost");break;
                case "removed":echoText[0]=echoText[0].Replace("\r\nlast","");break;
                case "interior":echoText[0]=echoText[0].Replace("\r\nlast","\nlast");break;
                case "double-end":echoText[0]+="\r\n";break;
                case "lf":echoText[0]=label+panel+"\n";break;
                case "preview-crlf":echoText[2]+="\r\n";break;
                case "host":echoText[0]+=header;break;
                case "frame":echoText[0]=echoText[0].Replace("F21","F22");break;
                case "spelling":echoText[3]=echoText[3].Replace("F24","F024");break;
                case "wrong-title-seat":echoText[2]=echoText[2].Replace("E1","E0");break;
                case "next-tool-frame":echoText[0]=echoText[0].Replace("F28","F33");break;
                case "borrow-first":echoText[3]=label+refusal;break;
                case "swapped":(echoText[2],echoText[3])=(echoText[3],echoText[2]);break;
                case "peer-changed":echoText[1]="NO action";break;
                case "anchor":echoText[4]="KO phase"+suffix;break;
                case "final-retired":echoText[4]=label+panel+suffix;break;
                case "claimed-sha":StampEdit(0,"BodySha256",Digest(echoText[0]));break;
                case "wrong-sha":StampEdit(3,"BodySha256",Digest(middle+preview));break;
                case "body-length":StampEdit(0,"BodyChars",old.Length+panel.Length+1);break;
                case "stale-proof":StampEdit(1,"Schema",0);break;
                case "different-tab":Row(0,x=>x["ArgumentsJson"]="{\"tab\":\"cities\"}");provider[0]=Echo(sentRows[0],0);break;
                case "case-alias":Row(0,x=>x["ArgumentsJson"]="{\"tab\":\"military\",\"Tab\":\"cities\"}");
                    provider[0]=Echo(sentRows[0],0);break;
                case "duplicate":StampEdit(0,"bodySha256",Digest(old+panel));break;
                case "command":Row(2,x=>x["OrderRows"]=1);break;
                case "receipt":Row(3,x=>x["ReceiptId"]="other");break;
                case "pending":Row(0,x=>x["PendingVerification"]=true);break;
                case "wrong-error":Row(3,x=>x["ErrorCode"]="Unverified");break;
                case "wrong-summary":Row(3,x=>x["StateDiffSummary"]="different");break;
                case "issued-seat":Row(0,x=>x["EmpireIndex"]=0);break;
                case "issued-time":Row(1,x=>x["TimestampUtc"]=At(8));break;
                case "overlap":Row(4,x=>x["TimestampUtc"]=At(21));break;
                case "issued-phase":Row(0,x=>x["SubPhaseIndex"]=2);break;
                case "issued-call":Row(2,x=>x["ProviderCallSequence"]=8);break;
                case "backward":StampEdit(3,"InputObservation",obs+10);break;
                case "observation-time":StampEdit(3,"ReturnedCapturedAtUtc",At(12));break;
                case "same-frame-different-read":StampEdit(0,"ReturnedObservation",obs+8);StampEdit(0,"ReturnedCapturedAtUtc",At(8));break;
                case "no-instant":StampEdit(3,"InputCapturedAtUtc",null);break;
                case "unbound-final":StampEdit(4,"ReturnedObservation",obs+19);break;
                case "altered-echo":provider[2]=edit(provider[2],x=>x["function"]!["arguments"]="{}");break;
            }
            var past=new List<J>{Data(new{role="system",content="test"}),Data(new{role="user",content="request"})};
            // Round two has an actual immediate predecessor. Its timing may
            // contradict the source decision but never replaces that marker.
            bool samePrior=mode is "same-prior" or "prior-cannot-fill";
            int earlierFrame=samePrior?21:17;
            int earlierTime=samePrior?1:0;
            string priorText=former?$"[Player view T8 E1 F{earlierFrame}]\nobserved":"earlier read";
            var earlier=edit(Tool(6,former?"view_panel":"map_hex",former?"{\"tab\":\"military\"}":"{}",
                priorText,earlierFrame,earlierTime,earlierFrame,earlierTime,earlierTime),n=>{
                n["ToolCallId"]="earlier";n["Round"]=1;n["ProviderCallSequence"]=3;
            });
            var preceding=edit(Call(3,1,Message(past.ToArray()),[earlier]),n=>{
                n["TimestampUtc"]=At(-1);
                n["DecisionView"]=JsonSerializer.SerializeToNode(new{Schema=1,Turn=8,Seat=1,
                    Frame=16,SeatObservation=obs-1,CapturedAtUtc=At(-4)});
            });
            if(former){
                past.Add(Data(new{role="assistant",content="",tool_calls=new[]{Echo(earlier,0)}}));
                past.Add(Chat("earlier","view_panel",priorText));
            }
            J sent=Message(past.ToArray());
            var history=new List<J>(past);
            if(mode=="altered-history")history[^1]=Chat("earlier","view_panel","[Player view T8 E1 F19]\nobserved");
            if(mode=="prior-id")history.Add(Chat("item0","view_panel",echoText[0]));
            history.Add(Data(new{role="assistant",content="",tool_calls=provider}));
            for(int i=0;i<sentRows.Length;i++)
                history.Add(Chat("item"+i,sentRows[i].S("ToolName"),echoText[i]));
            if(mode=="reordered")(history[^3],history[^2])=(history[^2],history[^3]);
            if(mode=="missing-echo")history.RemoveAt(history.Count-3);
            if(mode=="extra-echo")history.Add(history[^1]);
            J received=Message(history.ToArray());
            var forward=edit(Tool(5,"map_hex","{}","next",33,23,33,23,24),n=>{
                n["Round"]=3;n["ProviderCallSequence"]=7;
            });
            J AtRead(J tool,int frame,int tick)=>edit(tool,n=>{
                foreach(string side in new[]{"Input","Returned"}){
                    n["Delivery"]![side+"Frame"]=frame;
                    n["Delivery"]![side+"Observation"]=obs+tick;
                    n["Delivery"]![side+"CapturedAtUtc"]=At(tick);
                }
            });
            switch(mode){
                case "prior-ahead":earlier=AtRead(earlier,22,2);break;
                case "prior-same-frame-later":earlier=AtRead(earlier,21,2);break;
                case "prior-decision-ahead":preceding=edit(preceding,n=>n["DecisionView"]!["Frame"]=22);break;
                case "prior-other-seat":preceding=edit(preceding,n=>n["EmpireIndex"]=2);break;
                case "same-forward":forward=AtRead(forward,28,16);break;
                case "later-same-frame":forward=AtRead(forward,28,23);break;
                case "forward-backward":forward=AtRead(forward,27,15);break;
                case "forward-stale-frame":forward=AtRead(forward,27,23);break;
                case "forward-stale-observation":forward=edit(forward,n=>n["Delivery"]!["InputObservation"]=obs+15);break;
                case "forward-stale-time":forward=edit(forward,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=At(15));break;
                case "forward-half-clock":forward=edit(forward,n=>n["Delivery"]!["InputCapturedAtUtc"]=null);break;
                case "forward-legacy-stale":forward=edit(forward,n=>n["Delivery"]=new JsonObject{["InputFrame"]=27});break;
                case "forward-legacy-empty":forward=edit(forward,n=>n["Delivery"]=null);break;
                case "forward-cannot-fill":forward=AtRead(forward,28,16);break;
            }
            J source=Call(5,2,sent,sentRows),next=Call(7,3,received,[forward]);
            var manifest=cfg;
            switch(mode){
                case "source-clock":source=edit(source,n=>n["DecisionView"]!["Frame"]=25);break;
                case "late-source":source=edit(source,n=>n["TimestampUtc"]=At(7));break;
                case "response-seat":next=edit(next,n=>n["EmpireIndex"]=0);break;
                case "response-turn":next=edit(next,n=>n["Turn"]=7);break;
                case "response-round":next=edit(next,n=>n["Round"]=4);break;
                case "wake":next=edit(next,n=>n["PhaseKind"]="WakeUp");break;
                case "retry":next=edit(next,n=>n["Attempts"]=2);break;
                case "decision-alias":next=edit(next,n=>n["decision_view"]=null);break;
                case "decision-seat":next=edit(next,n=>n["DecisionView"]!["Seat"]=2);break;
                case "decision-frame":next=edit(next,n=>n["DecisionView"]!["Frame"]=33);break;
                case "decision-o":next=edit(next,n=>n["DecisionView"]!["SeatObservation"]=obs+17);break;
                case "decision-time":next=edit(next,n=>n["DecisionView"]!["CapturedAtUtc"]=At(17));break;
                case "no-decision":case "forward-cannot-fill":next=edit(next,n=>n["DecisionView"]=null);break;
                case "prior-cannot-fill":source=edit(source,n=>n["DecisionView"]=null);break;
                case "wrong-request":next=edit(next,n=>n["RequestSha256"]=Digest("wrong"));break;
                case "wrong-issuer":source=edit(source,n=>n["RequestSha256"]=Digest("wrong"));break;
                case "no-digest":source=edit(source,n=>n["ReturnedToolDigests"]!.AsArray().RemoveAt(1));break;
                case "digest-order":source=edit(source,n=>{
                    JsonArray h=n["ReturnedToolDigests"]!.AsArray();
                    string firstDigest=h[0]!.GetValue<string>();h[0]=h[1]!.GetValue<string>();h[1]=firstDigest;
                });break;
                case "no-manual":manifest=edit(cfg,n=>n["RedactedConfig"]!["RequireManualBattles"]=false);break;
                case "live":manifest=edit(cfg,n=>n["Status"]="Running");break;
                case "paused":manifest=edit(cfg,n=>n["Status"]="Paused");break;
            }

            var other=edit(source,n=>{n["EmpireIndex"]=mode=="intervening"?1:2;n["CallSequence"]=6;n["Round"]=7;n["CallIndexWithinTurn"]=7;});
            var ledger=sentRows.ToArray();
            if(mode=="borrow-batch")ledger[0]=AtRead(ledger[0],21,6);
            var marked=mode=="borrow-issuer"?edit(source,n=>n["DecisionView"]!["Frame"]=20):source;
            var trial=new Trial(new TransitControl([],[earlier,..ledger,forward]),[preceding,marked,other,next],manifest);
            foreach(var (row,doc) in new[]{(source,sent),(next,received)}){
                int seq=row.I("CallSequence");
                if(seq!=7 || mode!="unverified")trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,seq!=5 || mode!="no-passage"));
                trial.NoteWireSize(row,doc);
            }
            var repeated=new HashSet<string>(StringComparer.Ordinal);
            if(mode=="reused")repeated.Add("item2");
            trial.CheckValue("WholeFeedbackBody",8,1,2,14,"view_panel","complete","altered");
            int offset=trial.checks.Count;
            for(int i=0;i<sentRows.Length;i++){
                var tool=sentRows[i];
                string name=tool.S("ToolName");
                int frame=tool.P("Delivery").I("ReturnedFrame");
                foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"})
                    trial.CheckValue(stage,8,1,2,frame,name,"yes","yes",
                        mode=="unbound" && i==0 && stage=="FeedbackInRequest"?"Ambiguous":null);
                if(mode=="missing-check" && i==2)continue;
                string state=i switch {0=>"RetiredView",2 or 3=>"Mismatch",_=>"Match"};
                trial.CheckValue("WholeFeedbackBody",8,1,2,frame,name,"complete",state=="Match"?"complete":"altered",state);
            }
            var original=trial.checks.ToArray();
            void Visit()=>trial.NoteSuperseded(source,next,sent,received,sentRows,repeated,offset);
            Visit();
            if(mode=="reentry")Visit();
            var rows=trial.SupersededRows();
            var report=Data(trial.SupersededReport());
            bool exact=rows is [{FirstFrame:21,FinalFrame:28,Sent:5,Received:7,Pages:
                [{Slot:1,InputFrame:21,Tool:"view_panel",WholeFeedbackBody:"RetiredView"} first,
                 {Slot:3,InputFrame:24,Tool:"battle_preview",Succeeded:true} second,
                 {Slot:4,InputFrame:24,Tool:"battle_preview",Succeeded:false}]}] &&
                first.RendererCrlf==(mode!="plain") && first.OriginalChars==old.Length+panel.Length &&
                second.InputObservation==obs+11 && rows[0].FinalObservation==obs+16 &&
                report.I("OriginalMismatch")==2 && report.I("OriginalRetiredView")==1;
            string text=report.GetRawText();
            verify((pass?exact:rows.Length==0) && trial.checks.SequenceEqual(original) &&
                report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && report.I("ExecutionCredit")==0 &&
                report.I("FullBodyCredit")==0 && report.I("CurrentPanelCredit")==0 && report.I("DeliveryCredit")==0 &&
                report.I("Reconstructed")== (pass?3:0) && !text.Contains(hidden,StringComparison.Ordinal) &&
                !text.Contains("item0",StringComparison.Ordinal) && !text.Contains("BodySha256",StringComparison.Ordinal),
                "superseded-text."+mode);
        }

        foreach(string mode in new[]{"plain","crlf","no-previous","diplomacy","draft","paused",
            "same-prior","same-forward","later-same-frame","forward-legacy-empty"})Probe(mode,true);
        foreach(string mode in new[]{"prior-ahead","prior-same-frame-later","prior-decision-ahead","prior-other-seat",
            "forward-backward","forward-stale-frame","forward-stale-observation","forward-stale-time",
            "forward-half-clock","forward-legacy-stale","forward-cannot-fill","prior-cannot-fill",
            "borrow-batch","borrow-issuer"})Probe(mode);
        foreach(string mode in new[]{"draft-self","private","wrong-footer-frame","bad-status","wait","duplicate-clock",
            "extra","no-expiry","wrong-limit","wrong-counter","no-clock","changed","restored-byte","removed","interior",
            "double-end","lf","preview-crlf","host","frame","spelling","wrong-title-seat","next-tool-frame","borrow-first",
            "swapped","peer-changed","anchor","final-retired","claimed-sha","wrong-sha","body-length","stale-proof",
            "different-tab","case-alias","duplicate","command","receipt","pending","wrong-error","wrong-summary",
            "issued-seat","issued-time","overlap","issued-phase","issued-call","backward","observation-time",
            "same-frame-different-read","no-instant","unbound-final","altered-echo","altered-history","prior-id",
            "reordered","missing-echo","extra-echo","source-clock","late-source","response-seat","response-turn",
            "response-round","wake","retry","decision-alias","decision-seat","decision-frame","decision-o","decision-time",
            "no-decision","wrong-request","wrong-issuer","no-digest","digest-order","no-manual","live","intervening",
            "unverified","no-passage","reused","unbound","missing-check","reentry"})Probe(mode);
    }
}
