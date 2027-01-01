using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // All fixtures are in memory. Request bytes, tool echoes, body digests,
    // command pairs, viewer identity and the terminal notice are checked by
    // the production paths; the external provider proof is a test input.
    static void WakeMoveHistoryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        const long high=4_400_000_000L;
        string At(int tick)=>DateTimeOffset.UnixEpoch.AddDays(3).AddSeconds(tick).ToString("O");
        const string actor="Test Republic";
        const string ticket="11111111111111111111111111111111",other="22222222222222222222222222222222";
        string[] menu=["view_panel","battle_command","map_hex"];
        var schema=menu.Select(n=>new{type="function",function=new{name=n}}).ToArray();
        const string item="**[HARD LOCK | Active Battle]** \u0060battleId=\"70\"\u0060 @ (5,3) "+
            "(State=\u0060ContenderRound\u0060, Attacker=E1 (You) vs Defender=E0 (Test Republic), "+
            "RetreatLocked=\u0060Invalid\u0060 (retreat not permitted in current battle state/role)) "+
            "=> Call \u0060battle_command(battleId=\"70\", action=\"move_unit\" | \"attack_unit\" | \"move_attack\" | "+
            "\"swap_units\" | \"end_unit\" | \"end_round\")\u0060 Open view_panel(tab=\"military\", targetId=\"battle:70\") "+
            "for visible terrain, own units and phase orders. Choose one operation, then refresh.";
        const string cap="TURN INPUT NOTICE. 2 tool-calling rounds remain in this wake-up session. Answer only outstanding decisions. "+
            "Review optional actions and their receipts now. Leave the final call for \u0060end_turn(summary=...)\u0060 or a required decision. "+
            "The host will hold unresolved input and cannot choose for you.";
        const string header="[Player view T5 E1 F39]\n";
        const string old="[Superseded T5 E1 F39. Historical observation only. Use the current controls at F44, or refresh before acting.]\n";
        const string expiry=" Tactical instructions from frames before T5 E1 F44 have expired. Check current controls before acting.";
        const string notes=" Your private notes do not close decisions or submit end_turn.";
        const string vm="Battle 70 verified move_unit. Phase=ContenderRound, round=2. battleUnitId=32 position (2,1) -> (3,1)";
        const string anchor="SUCCESS: "+vm;

        void Probe(string mode,bool ok=false)
        {
            bool same=mode=="same-actor",hasOld=mode!="no-expiry-needed",more=mode=="page-two";
            int phase=same?3:2,limit=same?9:8,r=limit-2;
            string inspected=same?"32":"31",origin=same?"(2,1)":"(0,1)";
            string title=$"Battle 70 | E1 T5 F39 round 2 | own battleUnitId={inspected} at {origin} | movement page 1/"+(more?"2":"1");
            string details=title+"\n(1,1) move_unit | path "+origin+" → (1,1)\r\n(1,2) unconfirmed\r\n"+
                (more?string.Concat(Enumerable.Range(2,6).Select(i=>$"({i},2) unconfirmed\r\n"))+"More candidates with page=2.\r\n":"")+
                $"Confirmed moves 1/{(more?8:2)} on this page. Never infer a blocker from an unconfirmed cell. "+
                "Do not retry unconfirmed cells on this frame. Refresh battle:70:roster after changes. Read only. No order sent.";
            if(mode=="reissued-actor")details=details.Replace("battleUnitId=31","battleUnitId=32");
            if(mode=="reissued-battle")details=details.Replace("Battle 70","Battle 71");
            if(mode=="reissued-path")details=details.Replace("(1,2) unconfirmed","(1,1) unconfirmed");
            if(mode=="reissued-end")details=details.Replace("→ (1,1)","→ (2,1)");
            if(mode=="reissued-count")details=details.Replace("moves 1/2","moves 2/2");
            if(mode=="reissued-footer")details+="\nextra";
            string signed=header+details;
            string page=old+details;
            string tail=$"\n\n[T5 E1 reply response {r+1}/{limit}] 2 response(s) left including this one."+(hasOld?expiry:"")+
                " Your observed decisions at frame 44: ActiveBattle 70.\n"+item+"\n"+
                "Manual input for E1 at T5 F44. Instant resolution and AI delegation are disabled.\n"+
                "battleId=70, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:70\"). Use end_round to finish this phase."+
                notes+$"\n\n[RoundCapNotice:{r+1}/{limit}]\n"+cap;
            string core=anchor;
            switch(mode){
                case "full":page=signed;break;
                case "body":page=page.Replace("unconfirmed","unknown");break;
                case "line-ending":page=page.Replace("\r\n","\n");break;
                case "terminal-crlf":page+="\r\n";break;
                case "borrow-refresh":page=page.Replace("F44","F48");break;
                case "other-label":page=page.Replace("E1","E2");break;
                case "command-text":core+="x";break;
                case "clock":tail=tail.Replace("F44","F48");break;
                case "expiry":tail=tail.Replace(expiry,"");break;
                case "reason":tail=tail.Replace("Invalid","Valid");break;
                case "peer":tail=tail.Replace(actor,"Test Kingdom");break;
                case "extra-line":tail=tail.Replace(item,item+"\n"+item);break;
                case "options":tail=tail.Replace("end_unit","end_round");break;
                case "notes":tail=tail.Replace(notes,"");break;
                case "cap":tail=tail.Replace(cap,"");break;
                case "limit":tail=tail.Replace("/8]","/9]");break;
                case "manual":tail=tail.Replace("Manual input for E1","Manual input for E2");break;
                case "suffix":tail+=" ";break;
            }

            J View(bool after){
                int tick=after?16:11;
                J Unit(int unit,int tile)=>D(new{BattleUnitGuid=unit,UnitGuid=unit+60,ArmyGuid=7,DefinitionName="TestGuard",
                    EmpireIndex=1,IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,TileIndex=tile,Row=tile/10,Column=tile%10});
                var battle=D(new{BattleGuid=70,AttackerEmpireIndex=1,DefenderEmpireIndex=0,IsFinished=false,CurrentRound=2,
                    AttackerRetreatFailures="Invalid",BattleTileIndex=35,BattleColumn=5,BattleRow=3,BattleState="ContenderRound",
                    EmpirePlayingIndex=1,ViewerTurn=new{OwnContenderVerified=true,EmpireIndex=1,CurrentTurn=0,
                        RequireManualBattles=true,PlayerControlEnabled=true,CanRetreatNow=false,ForceAIControl=false,
                        AutoDeploy=false,BattleState="ContenderRound"},
                    Report=new{Available=true,Units=new[]{Unit(31,10),Unit(32,after?13:12)}}});
                var otherBattle=D(new{BattleGuid=71,BattleState="WaitingSandboxTurnBegin",EmpirePlayingIndex=0});
                return D(new{Meta=new{Turn=5,EmpireIndex=1,EmpireGuid=17,GameId="test",LoadId="session",NumberOfMajorEmpires=4,
                    IsAlive=true,WorldWidth=10,WorldHeight=6,BridgeVersion="0.6.20",SandboxFrame=after?44:39,
                    SeatObservationSequence=high+tick,CapturedAtUtc=At(tick)},
                    UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{otherBattle,battle}},
                    Diplomacy=new{KnownMinorFactions=Array.Empty<int>(),MajorRelations=new[]{new{OtherEmpireIndex=0,OtherEmpireName=actor}}}});
            }

            J Tool(int slot){
                bool read=slot==0,next=slot==2;
                string id=read?"panel":next?"second":"first",text=read?signed:anchor;
                int first=next?48:39,last=read?39:next?50:44,pre=next?23:11,post=read?11:next?25:16;
                string args=(read?D(new{tab="military",targetId="battle:70:unit:"+inspected+":moves"}):
                    D(new{action="move_unit",battleId="70",battleUnitId=next?"31":"32",x=next?1:3,y=1})).GetRawText();
                return D(new{Turn=5,EmpireIndex=1,Round=next?r+1:r,ProviderCallSequence=next?24:20,
                    TimestampUtc=At(read?12:next?27:18),ToolName=read?"view_panel":"battle_command",ToolCallId=id,
                    OrderRows=read?0:1,VerifiedActions=read?0:1,PendingVerification=false,Succeeded=true,IsEndTurnGate=false,
                    ReceiptId=read?null:next?other:ticket,ErrorCode="",TargetKey=read?"military":"",ArgumentsJson=args,
                    StateDiffSummary=FirstAlertLine(read?details:anchor),
                    Observation=read?null:new{Turn=5,EmpireIndex=1,GameId="test",LoadId="session",InputFrame=first,
                        ReturnedFrame=last,ActionIds=new[]{id}},
                    Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=first,
                        InputObservation=high+pre,InputCapturedAtUtc=At(pre),ReturnedFrame=last,
                        ReturnedObservation=high+post,ReturnedCapturedAtUtc=At(post)}});
            }
            J Order(bool next){
                string id=next?"second":"first";
                return D(new{Turn=5,EmpireIndex=1,Round=next?r+1:r,SubPhaseIndex=phase,
                    SubPhase=(phase-1)*20+r+(next?1:0),PhaseKind="WakeUp",ActionId=id,ToolCallId=id,ReceiptId=next?other:ticket,
                    TimestampUtc=At(next?26:17),ActionType="battle_tactical",OrderType="OrderBattleMove",
                    Outcome="Applied",OutcomeKind=1,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
                    PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<string>(),
                    VerificationMessage=vm,Parameters=new{operation="move_unit",battleGuid="70",battleUnitGuid=next?"31":"32",
                        battleTurn="0",round="2",phase="ContenderRound",from=next?"10":"12",tileIndex=next?"11":"13",target="open"}});
            }
            J Copy(J x)=>D(new{Turn=5,EmpireIndex=1,Round=x.I("Round"),SubPhaseIndex=phase,SubPhase=x.I("SubPhase"),
                PhaseKind="WakeUp",ReceiptId=x.S("ReceiptId"),ToolCallId=x.S("ToolCallId"),
                Request=new{ExpectedTurn=5,Commands=new[]{new{ActionId=x.S("ActionId"),ActionType="battle_tactical",Parameters=x.P("Parameters")}}},
                Response=new{Turn=5,EmpireIndex=1,TotalCommands=1,Results=new[]{x}}});
            var panel=Tool(0);var cmd=Tool(1);var later=Tool(2);var action=Order(false);var second=Order(true);
            var side=Copy(action);var before=View(false);var after=View(true);
            switch(mode){
                case "swapped-battle":after=edit(after,n=>n["Military"]!["ActiveBattles"]![1]!["BattleGuid"]=71);break;
                case "duplicate-battle":after=edit(after,n=>n["Military"]!["ActiveBattles"]![0]!["BattleGuid"]=70);break;
                case "arrival":after=edit(after,n=>n["Military"]!["ActiveBattles"]![1]!["Report"]!["Units"]![0]!["UnitGuid"]=93);break;
                case "missing-panel-actor":before=edit(before,n=>n["Military"]!["ActiveBattles"]![1]!["Report"]!["Units"]!.AsArray().RemoveAt(0));break;
                case "wrong-cell":before=edit(before,n=>n["Military"]!["ActiveBattles"]![1]!["Report"]!["Units"]![0]!["Column"]=3);break;
                case "owner":after=edit(after,n=>n["Meta"]!["EmpireGuid"]=18);break;
                case "changed-session":after=edit(after,n=>n["Meta"]!["LoadId"]="next");break;
                case "archive-clock":after=edit(after,n=>n["Meta"]!["CapturedAtUtc"]=At(15));break;
                case "other-major":after=edit(after,n=>n["Diplomacy"]!["MajorRelations"]![0]!["OtherEmpireIndex"]=2);break;
                case "local-lock":after=edit(after,n=>n["Military"]!["ActiveBattles"]![1]!["AttackerRetreatFailures"]="None");break;
                case "panel-time":panel=edit(panel,n=>n["Delivery"]!["ReturnedObservation"]=high+12);break;
                case "summary":panel=edit(panel,n=>n["StateDiffSummary"]="other");break;
                case "hash":panel=edit(panel,n=>n["Delivery"]!["BodySha256"]=Digest(page));break;
                case "alert":panel=edit(panel,n=>n["Delivery"]!["PanelAlert"]=true);break;
                case "claimed-panel":panel=edit(panel,n=>n["ReceiptId"]=ticket);break;
                case "extra-arg":panel=edit(panel,n=>n["ArgumentsJson"]=D(new{tab="military",targetId="battle:70:unit:31:moves",page=1}).GetRawText());break;
                case "wrong-tab":panel=edit(panel,n=>n["ArgumentsJson"]=panel.S("ArgumentsJson").Replace("military","cities"));break;
                case "post":cmd=edit(cmd,n=>n["Delivery"]!["ReturnedFrame"]=45);break;
                case "panel-clock":cmd=edit(cmd,n=>n["Delivery"]!["InputObservation"]=high+12);break;
                case "late-log":cmd=edit(cmd,n=>n["TimestampUtc"]=At(21));break;
                case "late-action":action=edit(action,n=>n["TimestampUtc"]=At(19));break;
                case "early-action":action=edit(action,n=>n["TimestampUtc"]=At(15));break;
                case "action-clock":cmd=edit(cmd,n=>n["Delivery"]!["InputCapturedAtUtc"]=At(12));break;
                case "other-seat":cmd=edit(cmd,n=>n["Observation"]!["EmpireIndex"]=0);break;
                case "altered-order":side=edit(side,n=>n["Response"]!["Results"]![0]!["VerificationMessage"]="bad");break;
                case "role":action=edit(action,n=>n["SubPhase"]=phase);break;
                case "unit":cmd=edit(cmd,n=>n["ArgumentsJson"]=cmd.S("ArgumentsJson").Replace("32","31"));break;
                case "target":cmd=edit(cmd,n=>n["ArgumentsJson"]=cmd.S("ArgumentsJson").Replace("\"x\":3","\"x\":4"));break;
                case "next-action":later=edit(later,n=>n["ArgumentsJson"]=later.S("ArgumentsJson").Replace("move_unit","attack_unit"));break;
                case "next-load":later=edit(later,n=>n["Observation"]!["LoadId"]="next");break;
                case "next-early":later=edit(later,n=>n["Delivery"]!["InputCapturedAtUtc"]=At(21));break;
                case "next-obs":later=edit(later,n=>n["Delivery"]!["InputObservation"]=high+16);break;
                case "not-applied":second=edit(second,n=>n["Outcome"]="Rejected");break;
            }
            J[] batch=[panel,cmd],following=[later];
            J Echo(J x,int i)=>D(new{index=i,id=x.S("ToolCallId"),type="function",
                function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}});
            J Answer(string id,string name,string body)=>D(new{role="tool",name,tool_call_id=id,content=body});
            J Chat(J[] messages)=>D(new{model=RelayModel,stream=false,tools=schema,messages});
            var past=new[]{D(new{role="system",content="example"}),D(new{role="user",content="practice"}),
                D(new{role="assistant",content="",tool_calls=new[]{new{index=0,id="prev",type="function",
                    function=new{name="view_panel",arguments="{}"}}}}),
                Answer("prev","view_panel",hasOld?"[Player view T5 E1 F35]\nprior":"prior")};
            var sent=Chat(past);
            J[] messages=[..past,D(new{role="assistant",content="",tool_calls=batch.Select(Echo).ToArray()}),
                Answer("panel","view_panel",page),Answer("first","battle_command",core+tail)];
            if(mode=="history")messages[3]=Answer("prev","view_panel","[Player view T5 E1 F34]\nprior");
            if(mode=="echo")messages[4]=edit(messages[4],n=>n["tool_calls"]![0]!["function"]!["arguments"]="{}");
            if(mode=="swap") (messages[5],messages[6])=(messages[6],messages[5]);
            if(mode=="duplicate")messages=[..messages,messages[5]];
            J request=Chat(messages);
            J Call(int seq,int round,J doc,J[] group,int frame,int tick,int done){
                string raw=doc.GetRawText();
                return D(new{Turn=5,EmpireIndex=1,Round=round,SubPhaseIndex=phase,SubPhase=phase,PhaseKind="WakeUp",
                    CallSequence=seq,CallIndexWithinTurn=(phase-1)*32+round,CommandCount=1,Attempts=1,
                    Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,StreamRequested=false,WireMatches=true,
                    SseChunkCount=0,RequestedModel=RelayModel,ServedModel=RelayModel,FinishReason="tool_calls",PromptTokens=12,
                    CompletionTokens=8,OutputCapExceeded=false,RequestSha256=Digest(raw),TimestampUtc=At(done),TotalElapsedMs=1000,
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                    ActiveTools=menu,ActiveToolCount=menu.Length,DecisionView=new{Schema=1,Turn=5,Seat=1,Frame=frame,
                        SeatObservation=high+tick,CapturedAtUtc=At(tick)},
                    ReturnedToolDigests=group.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
            }
            var prev=Call(18,r-1,sent,[],35,1,4);
            var sender=Call(20,r,sent,batch,39,6,9);
            var next=Call(24,r+1,request,following,44,16,22);
            switch(mode){
                case "issuer":sender=edit(sender,n=>n["RequestSha256"]=Digest("other"));break;
                case "different-request":next=edit(next,n=>n["RequestSha256"]=Digest("other"));break;
                case "missing-mark":next=edit(next,n=>n["DecisionView"]=null);break;
                case "decision-after":sender=edit(sender,n=>n["DecisionView"]!["Frame"]=40);break;
                case "wrong-prior":prev=edit(prev,n=>n["DecisionView"]!["Frame"]=40);break;
                case "different-read":next=edit(next,n=>n["DecisionView"]!["SeatObservation"]=high+17);break;
                case "other-frame":next=edit(next,n=>n["DecisionView"]!["Frame"]=48);break;
                case "phase":next=edit(next,n=>n["SubPhaseIndex"]=phase+1);break;
                case "repeat":next=edit(next,n=>n["Attempts"]=2);break;
                case "interactive":sender=edit(sender,n=>n["PhaseKind"]="Interactive");break;
                case "skip":next=edit(next,n=>n["CallIndexWithinTurn"]=(phase-1)*32+r+2);break;
            }
            var simultaneous=edit(sender,n=>{n["CallSequence"]=21;n["EmpireIndex"]=mode=="interleaved"?1:2;});
            var cfg=D(new{Status=mode=="live"?"Running":mode=="complete"?"Completed":"Paused",GameId="test",LastLoadId="session",
                RedactedConfig=new{PlayerRoundsPerTurn=32,TacticalWakeUpRounds=mode=="other-limit"?limit+1:limit,
                    RequireManualBattles=mode!="automatic"}});
            var trial=new Trial(new TransitControl([action,second],[panel,cmd,later]),[prev,sender,simultaneous,next],cfg);
            trial.evidenceBySeat[(5,1)]=new[]{side,Copy(second)}.Select(x=>(row:x,digest:Digest(x.GetRawText()))).ToLookup(x=>x.row.S("ReceiptId"));
            foreach(var (record,doc) in new[]{(sender,sent),(next,request)}){
                int seq=record.I("CallSequence");
                if(mode!="unsigned" || seq!=24)trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,mode!="no-passage" || seq!=20));
                trial.NoteWireSize(record,doc);
            }
            void C(string stage,string key,int frame=-1,string state="Match")=>trial.CheckValue(stage,5,1,r,frame,key,"1","1",state);
            C("WholeFeedbackBody","view_panel",39,"Match"); // Another phase, same local round.
            C("ToolBatch","OneToOne");
            foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"}){
                C(stage,"view_panel");C(stage,"battle_command");
            }
            C("HistoricalPanel","RetiredAt",39,"UnverifiedRetirement");
            trial.CheckValue("WholeFeedbackBody",5,1,r,39,"view_panel","complete","altered",mode=="not-mismatch"?"Match":"Mismatch");
            trial.CheckValue("WholeFeedbackBody",5,1,r,44,"battle_command","complete","complete");
            C("OrderBinding","battle_command");C("ActionFrames","battle_tactical",44);
            if(mode!="missing-pair")C("ExecutionPair","battle_tactical",44);
            C("OrderReceipt","battle_tactical.Execution",44);
            var w=new ActionWitness(5,1,phase,r,44,"battle_tactical","OrderBattleMove",action.P("Parameters"),
                Parse(cmd.S("ArgumentsJson")),before,after,anchor,null){Primary=action};
            trial.CheckBattle(w,action,true);
            var original=trial.checks.ToArray();
            var repeated=new HashSet<string>(StringComparer.Ordinal);
            if(mode=="reuse")repeated.Add("panel");
            void Visit()=>trial.NoteWakeMoveHistory(sender,next,sent,request,batch,following,repeated);
            Visit();
            if(mode=="reentry")Visit();
            var report=D(trial.WakeMoveHistoryReport());
            var rows=report.List("Rows").ToArray();
            bool matched=rows is [var row] && row.I("PanelFrame")==39 && row.I("RetiredFrame")==44 &&
                row.I("ResumedFrame")==48 && row.I("Sent")==20 && row.I("Received")==24 &&
                row.I("OriginalChars")==signed.Length && row.I("PresentedChars")==page.Length && row.I("FooterChars")==tail.Length &&
                row.B("SameSelectedUnit")==same && row.S("WholeFeedbackBody")=="Mismatch" && !row.B("OriginalBodyReceived");
            string result=report.GetRawText();
            check((ok?matched:rows.Length==0) && report.B("DiagnosticOnly") && report.I("Reconstructed")==rows.Length &&
                new[]{"FullBodyCredit","DeliveryCredit","CurrentPanelCredit","ExecutionCredit","FeedbackCredit","TargetCredit",
                    "ScoreCredit"}.All(k=>report.I(k)==0) && trial.checks.SequenceEqual(original) &&
                !result.Contains(actor,StringComparison.Ordinal) && !result.Contains(ticket,StringComparison.Ordinal) &&
                !result.Contains("battleUnitId",StringComparison.Ordinal) && !result.Contains("BodySha256",StringComparison.Ordinal),
                "wake-move-history."+mode);
        }
        foreach(var name in new[]{"different-actor","same-actor","complete","no-expiry-needed","page-two"})Probe(name,true);
        foreach(var name in new[]{"full","body","line-ending","terminal-crlf","borrow-refresh","other-label","command-text",
            "clock","expiry","reason","peer","extra-line","options","notes","cap","limit","manual","suffix",
            "reissued-actor","reissued-battle","reissued-path","reissued-end","reissued-count","reissued-footer",
            "swapped-battle","duplicate-battle","arrival","missing-panel-actor","wrong-cell","owner","changed-session",
            "archive-clock","other-major","local-lock","panel-time","summary","hash","alert","claimed-panel","extra-arg",
            "wrong-tab","post","panel-clock","late-log","late-action","early-action","action-clock",
            "other-seat","altered-order","role","unit","target","next-action",
            "next-load","next-early","next-obs","not-applied","history","echo","swap","duplicate","issuer",
            "different-request","missing-mark","decision-after","wrong-prior","different-read","other-frame","phase",
            "repeat","interactive","skip","interleaved","live","other-limit","automatic","unsigned","no-passage",
            "not-mismatch","missing-pair","reuse","reentry"})Probe(name);
    }
}
