using System.Text;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // In-memory fixture. The provider passage is an input. All other bindings use
    // the normal action, execution, body, request and decision-clock checks.
    static void WakeTacticalControls(Action<bool,string> verify)
    {
        const string first="abababababababababababababababab",last="cdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcd";
        const string release="[Earlier battle result T8 E1 F20] battleId=88 end_round confirmed for battleTurn=1 round=2. "+
            "Observed phase=ContenderRound battleTurn=1 round=2. Historical only. Check the current controls before acting.";
        const long high=6_000_000_000;
        const string ack="ContenderRoundAcknowledge";
        static string At(int n)=>DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(n).ToString("O");
        void Test(string scenario,string expected,bool dual=false,bool move=false,bool marker=true)
        {
            const int phase=3,round=4,seq=18,next=22;
            string action=move?"move_unit":"attack_unit";
            string text=$"[Earlier own tactic T8 E1 F24] Battle 89 recorded your {action} with battleUnitId=31 "+
                "in battleTurn=1 round=2. Historical only. Check current controls.";
            string reminder="\n"+text+"\n",legacy="\n"+release+"\n";
            string line=marker?reminder:"";
            if(dual)line+=legacy;
            // Preserve the original boundary for the legacy round-only case.
            int InputClock(bool end)=>end?(marker && scenario!="pair-at-completion"?7:6):10;
            J Page(bool end,bool after)
            {
                int clock=after?(end?10:14):InputClock(end);
                J Battle(bool closing)
                {
                    bool applied=clock>=(closing?10:14);
                    string state=!closing && applied?ack:"ContenderRound";
                    J Unit(int id,int seat,int cell)=>PJ(new{BattleUnitGuid=id,UnitGuid=id+20,ArmyGuid=seat+100,EmpireIndex=seat,
                        DefinitionName="TestUnit",TileIndex=cell,Column=cell%10,Row=cell/10,IsVisibleToViewer=true,
                        IsDead=false,IsUndeployed=false,ViewerTurn=new{AttackCount=applied && !closing && !move?1:0,MoveAttackCount=0}});
                    J[] units=closing?[Unit(37,1,11)]:move?[Unit(31,1,applied?13:12)]:[Unit(31,1,12),Unit(42,2,13)];
                    return PJ(new{BattleGuid=closing?88:89,BattleState=state,CurrentRound=2,EmpirePlayingIndex=applied?2:1,
                        AttackerEmpireIndex=1,DefenderEmpireIndex=2,IsFinished=false,
                        ViewerTurn=new{OwnGroupRole="Attacker",OwnContenderVerified=true,EmpireIndex=1,CurrentTurn=1,
                            AutoDeploy=false,RequireManualBattles=true,PlayerControlEnabled=true,ForceAIControl=false,BattleState=state},
                        Report=new{Available=true,OwnEndRoundCount=closing && applied?6:5,Units=units}});
                }
                J[] battles=dual?[Battle(false),Battle(true)]:[Battle(false)];
                var view=PJ(new{Meta=new{GameId="sandbox",LoadId="alpha",BridgeVersion="0.6.20",NumberOfMajorEmpires=4,
                    Turn=8,EmpireIndex=1,EmpireGuid=23,IsAlive=true,WorldWidth=10,WorldHeight=8,SandboxFrame=10+clock,
                    SeatObservationSequence=high+clock,CapturedAtUtc=At(clock)},UnavailableSections=Array.Empty<string>(),
                    Military=new{ActiveBattles=battles}});
                if(!end && after)view=scenario switch{
                    "load"=>PE(view,n=>n["Meta"]!["LoadId"]="beta"),
                    "owner"=>PE(view,n=>n["Meta"]!["EmpireGuid"]=25),
                    "other-seat"=>PE(view,n=>n["Meta"]!["EmpireIndex"]=2),
                    "unavailable"=>PE(view,n=>n["UnavailableSections"]!.AsArray().Add("Military")),
                    "actor"=>PE(view,n=>n["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![0]!["UnitGuid"]=70),
                    "role"=>PE(view,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnGroupRole"]="Defender"),
                    "status"=>PE(view,n=>n["Military"]!["ActiveBattles"]![0]!["BattleState"]="ContenderRound"),
                    "counter"=>PE(view,n=>n["Military"]!["ActiveBattles"]![0]!["Report"]!["OwnEndRoundCount"]=6),
                    "partial"=>PE(view,n=>n["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![0]!["TileIndex"]=14),
                    _=>view};
                return view;
            }
            J Command(bool end)
            {
                string id=end?"finish":"pick",op=end?"end_round":action;
                string order=end?"OrderBattleEndRound":move?"OrderBattleMove":"OrderBattleAttack";
                string vm=end?"Battle 88 verified end_round. Phase=ContenderRound, round=2.":
                    move?"Battle 89 verified move_unit. Phase=ContenderRoundAcknowledge, round=2.\n"+
                        "Own observations F20 -> F24: battleUnitId=31 position (2,1) -> (3,1). Other actions may have occurred in this interval.":
                    "Battle 89 recorded your attack_unit in round 2. The selected contact's native damage ratio for this attack was 0.15. "+
                        "Check battle:89:roster for current actions.";
                string target=end?"":move?"open":"visible:2:TestUnit";
                var select=new{GameId="sandbox",LoadId="alpha",Turn=8,Viewer=1,BattleGuid=end?88:89,Unit=end?0:31,
                    Phase="ContenderRound",Round=2,BattleTurn=1,From=end?-1:12,To=end?-1:13,Target=target,ReservePosition=0};
                var orderRow=PJ(new{Turn=8,EmpireIndex=1,Round=round,SubPhaseIndex=phase,PhaseKind="WakeUp",SubPhase=44,
                    ReceiptId=end?first:last,ActionId=id,ToolCallId=id,ActionType="battle_tactical",OrderType=order,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true,
                    EngineFailureFlags=Array.Empty<string>(),FailureCode="",IsTimeout=false,Outcome="Applied",OutcomeKind=1,
                    TimestampUtc=At(end?11:15),VerificationMessage=vm,
                    Parameters=new{battleGuid=end?"88":"89",battleUnitGuid=end?"0":"31",operation=op,phase="ContenderRound",
                        from=end?"-1":"12",tileIndex=end?"-1":"13",battleTurn="1",round="2",target},
                    ObservedEndRound=end?select:null,
                    ObservedTargetImpact=end || move?null:new{Selection=select,OrderType=order,ActionId=id,OwnUnitGuid=51,
                        SelectionFrame=20,ObservedAtFrame=22,OwnIsDead=false,PrimaryAttackDamage=0.15m,AttackOrigin=12,
                        PriorAttackCount=0,PriorMoveAttackCount=0},
                    ObservedBattleMove=!end && move?new{Selection=select,ActionId=id,OrderType=order,OwnUnitGuid=51,
                        SelectionFrame=20,ObservedAtFrame=23,DestinationTile=13}:null});
                if(end)return orderRow;
                return scenario switch{
                    "local-stride"=>PE(orderRow,n=>n["SubPhase"]=84),
                    "wrong-ticket"=>PE(orderRow,n=>n["ObservedTargetImpact"]!["ActionId"]="different"),
                    "bad-move"=>PE(orderRow,n=>n["ObservedBattleMove"]!["DestinationTile"]=14),
                    "missing-impact"=>PE(orderRow,n=>n["ObservedTargetImpact"]=null),
                    "no-post"=>PE(orderRow,n=>n["PostOrderResponseValue"]=null),
                    "other-action"=>PE(orderRow,n=>n["ObservedTargetImpact"]!["Selection"]!["Viewer"]=2),
                    "out-of-range"=>PE(orderRow,n=>n["ObservedTargetImpact"]!["ObservedAtFrame"]=26),
                    "event-at-input"=>PE(orderRow,n=>n["ObservedTargetImpact"]!["ObservedAtFrame"]=20),
                    "move-at-input"=>PE(orderRow,n=>n["ObservedBattleMove"]!["ObservedAtFrame"]=20),
                    "unmatched-amount"=>PE(orderRow,n=>n["ObservedTargetImpact"]!["PrimaryAttackDamage"]=0.18m),
                    _=>orderRow};
            }
            J Side(J order)=>PJ(new{Turn=8,EmpireIndex=1,SubPhaseIndex=phase,PhaseKind="WakeUp",Round=round,
                SubPhase=order.I("SubPhase"),ReceiptId=order.S("ReceiptId"),ToolCallId=order.S("ToolCallId"),
                Request=new{ExpectedTurn=8,Commands=new[]{new{ActionId=order.S("ActionId"),ActionType="battle_tactical",
                    Parameters=order.P("Parameters")}}},
                Response=new{Turn=8,EmpireIndex=1,TotalCommands=1,Results=new[]{order}}});
            J Tool(J order,bool end)
            {
                int pre=InputClock(end),post=end?10:14;
                string id=order.S("ToolCallId");
                var args=end?PJ(new{action="end_round",battleId="88"}):PJ(new{action,battleId="89",battleUnitId="31",x=3,y=1});
                string body="SUCCESS: "+order.S("VerificationMessage");
                if(dual)body+=end?
                    "\n[BattleBatch: Executed (finish, \u0060end_round\u0060) [SeatObsSeq=6000000010, Frame=F20]. | "+
                    "BatchBreakdown: Executed=[finish] | HaltedForRefresh=[none] | Rejected=[none] | PendingOrUnverified=[none]]":
                    "\n[BattleBatch: Executed (pick, \u0060attack_unit\u0060) requested battleUnitId=31 cell=(3,1) "+
                    "[SeatObsSeq=6000000014, Frame=F24]. | BatchBreakdown: Executed=[finish,pick] | "+
                    "HaltedForRefresh=[none] | Rejected=[none] | PendingOrUnverified=[none]]";
                if(end && scenario=="first-hash")body+=" ";
                if(!end)body=scenario switch{
                    "order-tail"=>body.Replace("finish,pick","pick,finish"),
                    "stale"=>body.Replace("Frame=F24","Frame=F23"),
                    "wrong-cell"=>body.Replace("cell=(3,1)","cell=(2,1)"),
                    "extra-signed"=>body+"\nnotice",_=>body};
                var row=PJ(new{Turn=8,EmpireIndex=1,Round=round,ProviderCallSequence=seq,TimestampUtc=At(end?12:16),
                    ToolName="battle_command",ToolCallId=id,ArgumentsJson=args.GetRawText(),Succeeded=true,ErrorCode="",
                    ReceiptId=order.S("ReceiptId"),IsEndTurnGate=false,OrderRows=1,VerifiedActions=1,PendingVerification=false,
                    Observation=new{Turn=8,EmpireIndex=1,GameId="sandbox",LoadId="alpha",InputFrame=10+pre,
                        ReturnedFrame=10+post,ActionIds=new[]{id}},
                    Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=10+pre,ReturnedFrame=10+post,
                        InputCapturedAtUtc=At(pre),InputObservation=high+pre,ReturnedCapturedAtUtc=At(post),ReturnedObservation=high+post}});
                if(end)return scenario=="shared-at-log"?PE(row,n=>n["TimestampUtc"]=At(14)):row;
                return scenario switch{
                    "proof"=>PE(row,n=>n["Delivery"]!["BodySha256"]=Digest("fake")),
                    "mirror-time"=>PE(row,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=At(12)),
                    "cross-scope"=>PE(row,n=>n["Observation"]!["GameId"]="other"),
                    "late-log"=>PE(row,n=>n["TimestampUtc"]=At(20)),
                    "late-log-issuer"=>PE(row,n=>n["TimestampUtc"]=At(14)),
                    "unverified"=>PE(row,n=>n["VerifiedActions"]=0),_=>row};
            }
            J[] actions=dual?[Command(true),Command(false)]:[Command(false)];
            J[] source=actions.Select(x=>Tool(x,x.S("ActionId")=="finish")).ToArray();
            J Read(int index)=>PJ(new{Turn=8,EmpireIndex=1,Round=1,ProviderCallSequence=next,ToolName="view_panel",
                ToolCallId="read"+index,ArgumentsJson="{\"tab\":\"military\"}",OrderRows=0,VerifiedActions=0,
                Succeeded=true,Delivery=new{Schema=1,InputFrame=40,ReturnedFrame=40,
                    InputObservation=high+24,ReturnedObservation=high+24,InputCapturedAtUtc=At(24),ReturnedCapturedAtUtc=At(24)}});
            J[] follow=[Read(1),Read(2)];
            if(scenario=="foreign-follow")follow[0]=PE(follow[0],n=>n["Observation"]=new System.Text.Json.Nodes.JsonObject{
                ["Turn"]=8,["EmpireIndex"]=1,["GameId"]="sandbox",["LoadId"]="other"});
            string[] names=["battle_command","view_panel"];
            var schema=names.Select(n=>new{type="function",function=new{name=n}}).ToArray();
            string user="Current decisions."+line;
            user=scenario switch{
                "wrong-target"=>user.Replace("Battle 89","Battle 90"),"wrong-operation"=>user.Replace("attack_unit","move_unit"),
                "prior-frame"=>user.Replace("F24","F20"),"wrong-unit"=>user.Replace("battleUnitId=31","battleUnitId=32"),
                "wrong-turn"=>user.Replace("battleTurn=1","battleTurn=2"),"extra"=>user+"extra",
                "duplicate"=>text+user,"case-copy"=>text.ToLowerInvariant()+user,"bad-round"=>user.Replace("round=2","round=3"),
                "wrong-end"=>user.Replace("battleId=88","battleId=89"),"drop-lf"=>user.TrimEnd(),
                "reverse"=>"Current decisions."+legacy+reminder,"leak"=>last+user,"prior-body"=>actions[^1].S("VerificationMessage")+user,
                "other-line"=>"[Earlier queue result T8 E1 F12]\n"+user,"no-text"=>"Current decisions.",_=>user};
            J Doc(string prompt)=>PJ(new{model=RelayModel,stream=false,tools=schema,messages=new[]{
                new{role="system",content="Synthetic instructions."},new{role="user",content=prompt}}});
            var src=Doc("Source decision.");var dst=Doc(user);
            if(scenario=="assistant-echo")dst=PE(dst,n=>{
                var history=n["messages"]!.AsArray();
                history.Add(new System.Text.Json.Nodes.JsonObject{["role"]="assistant",["content"]="echo"});
                history.Add(new System.Text.Json.Nodes.JsonObject{["role"]="user",["content"]="review"});
            });
            J Call(int id,int phaseIndex,int r,int clock,int done,J doc,J[] group){
                string raw=doc.GetRawText();
                return PJ(new{Turn=8,EmpireIndex=1,Round=r,SubPhaseIndex=phaseIndex,SubPhase=phaseIndex,PhaseKind="WakeUp",
                    CallSequence=id,CallIndexWithinTurn=(phaseIndex-1)*40+r,CommandCount=id==seq?group.Length:0,Attempts=1,
                    Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,StreamRequested=false,WireMatches=true,SseChunkCount=0,
                    RequestedModel=RelayModel,ServedModel=RelayModel,FinishReason="tool_calls",PromptTokens=12,CompletionTokens=8,
                    OutputCapExceeded=false,RequestSha256=Digest(raw),TimestampUtc=At(done),TotalElapsedMs=1000,
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                    ActiveTools=names,ActiveToolCount=names.Length,DecisionView=new{Schema=1,Turn=8,Seat=1,
                        Frame=10+clock,SeatObservation=high+clock,CapturedAtUtc=At(clock)},
                    ReturnedToolDigests=group.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
            }
            var prior=Call(17,phase,3,1,3,Doc("Earlier"),[]);
            var sent=Call(seq,phase,round,4,6,src,source);
            var rec=Call(next,5,1,18,21,dst,follow);
            if(marker)rec=PE(rec,n=>n[TacticId]=last);
            if(dual)rec=PE(rec,n=>n[ExitId]=first);
            switch(scenario){
                case "source-time":sent=PE(sent,n=>n["TimestampUtc"]=At(11));break;
                case "input-at-completion":sent=PE(sent,n=>n["TimestampUtc"]=At(10));break;
                case "source-alias":sent=Call(seq,phase,round,10,12,src,source);break;
                case "source-frame-reused":sent=PE(sent,n=>n["DecisionView"]!["Frame"]=20);break;
                case "post-alias":
                    rec=PE(rec,n=>{
                        n["DecisionView"]!["Frame"]=24;
                        n["DecisionView"]!["SeatObservation"]=high+14;
                        n["DecisionView"]!["CapturedAtUtc"]=At(14);
                    });break;
                case "receiver-frame-reused":rec=PE(rec,n=>n["DecisionView"]!["Frame"]=24);break;
                case "receiver-before-log":rec=PE(rec,n=>n["DecisionView"]!["CapturedAtUtc"]=At(15));break;
                case "receiver-at-log":rec=PE(rec,n=>n["DecisionView"]!["CapturedAtUtc"]=At(16));break;
                case "call-stride":sent=PE(sent,n=>n["CallIndexWithinTurn"]=44);break;
                case "digest-order":sent=PE(sent,n=>n["ReturnedToolDigests"]=new System.Text.Json.Nodes.JsonArray(
                    sent.List("ReturnedToolDigests").Reverse().Select(x=>System.Text.Json.Nodes.JsonNode.Parse(x.GetRawText())).ToArray()));break;
                case "explicit-null":rec=PE(rec,n=>n[TacticId]=null);break;
                case "alias":rec=PE(rec,n=>n["previousTacticalReceiptId"]=last);break;
                case "crossed":rec=PE(rec,n=>n[TacticId]=first);break;
                case "other-channel":rec=PE(rec,n=>n["PreviousQueueReceiptId"]=first);break;
                case "missing-end":rec=PE(rec,n=>n[ExitId]=null);break;
                case "missing-receipt":rec=PE(rec,n=>n.AsObject().Remove(TacticId));break;
                case "reuse":prior=PE(prior,n=>n[TacticId]=last);break;
                case "interrupted":rec=PE(rec,n=>n["ParseSucceeded"]=false);break;
                case "receiver-turn":rec=PE(rec,n=>n["Turn"]=9);break;
                case "same-phase":rec=PE(rec,n=>{n["SubPhaseIndex"]=phase;n["Succeeded"]=false;});break;
                case "missing-clock":rec=PE(rec,n=>n["DecisionView"]=null);break;
                case "regression":rec=PE(rec,n=>n["DecisionView"]!["SeatObservation"]=high+13);break;
                case "wrong-round":rec=PE(rec,n=>n["Round"]=2);break;
                case "retry":rec=PE(rec,n=>n["Attempts"]=2);break;
                case "unsigned-wire":rec=PE(rec,n=>n["RequestSha256"]=Digest("other"));break;
                case "no-successor":rec=PE(rec,n=>n["EmpireIndex"]=2);break;
            }
            var parallel=PE(prior,n=>{n["CallSequence"]=19;n["EmpireIndex"]=scenario=="skip-failure"?1:2;
                n["Round"]=5;n["CallIndexWithinTurn"]=85;n["Succeeded"]=false;n.AsObject().Remove(TacticId);});
            var headers=new List<J>();
            for(int i=0;i<actions.Length;i++){
                bool end=actions[i].S("ActionId")=="finish";
                foreach(bool after in new[]{false,true}){
                    var page=Page(end,after);var meta=page.P("Meta");
                    headers.Add(PJ(new{Turn=8,Seat=1,ActionType="battle_tactical",ToolName="battle_command",ActionId=actions[i].S("ActionId"),
                        Stage=after?"post_settle":"pre_action",Seq=headers.Count+1,SandboxFrame=meta.I("SandboxFrame"),
                        SeatObservationSequence=meta.P("SeatObservationSequence"),CapturedAtUtc=meta.S("CapturedAtUtc"),Sha256=Digest(page.GetRawText()).ToLowerInvariant()}));
                }
            }
            if(scenario=="alias-digest")headers[2]=PE(headers[2],n=>n["Sha256"]=Digest("other").ToLowerInvariant());
            if(scenario=="index-order")headers[2]=PE(headers[2],n=>n["Seq"]=1);
            if(scenario=="wrong-index")headers[^1]=PE(headers[^1],n=>n["SeatObservationSequence"]=99);
            if(scenario=="duplicate-index")headers.Add(headers[^1]);
            var config=PJ(new{Status="Completed",GameId="sandbox",LastLoadId="alpha",
                RedactedConfig=new{PlayerRoundsPerTurn=40,TacticalWakeUpRounds=8,RequireManualBattles=true}});
            var trial=new Trial(new TransitControl(actions,[..source,..follow]),[prior,sent,parallel,rec],headers.ToArray(),config);
            var sidecars=actions.Select(Side).ToArray();
            if(scenario=="wrong-sidecar")sidecars[^1]=PE(sidecars[^1],n=>n["Response"]!["Results"]![0]!["VerificationMessage"]="other");
            trial.evidenceBySeat[(8,1)]=sidecars.Select(x=>(row:x,digest:Digest(x.GetRawText()))).ToLookup(x=>x.row.S("ReceiptId"));
            foreach(var (call,doc) in new[]{(sent,src),(rec,dst)}){
                int k=call.I("CallSequence");
                trial.transitProviders.Add(k);
                trial.mixedChecks.Add(new(k,1,"RemoteHttp",true,true,true,true,scenario!="bad-signer" || k!=next));
                trial.NoteWireSize(call,doc);
            }
            for(int i=0;i<actions.Length;i++){
                var a=actions[i];var tool=source[i];bool end=a.S("ActionId")=="finish";
                var b=Page(end,false);var z=Page(end,true);int frame=z.P("Meta").I("SandboxFrame");
                string returned=end?"WakeBoundary":"NoFollowingRequest";
                int start=trial.checks.Count;
                trial.CheckValue("OrderReceipt",8,1,round,-1,"battle_tactical","1",SuccessfulOrder(a)?"1":"0");
                trial.CheckValue("ActionFrames",8,1,round,frame,"battle_tactical","pair","pair");
                var result=trial.NativeReceipt(a,0,1,frame,tool);
                trial.CheckValue("OrderReceipt",8,1,round,frame,"battle_tactical.Execution","1",result.Known()?"1":"0");
                var w=new ActionWitness(8,1,phase,round,frame,"battle_tactical",a.S("OrderType"),
                    a.P("Parameters"),Parse(tool.S("ArgumentsJson")),b,z,"",returned){Primary=result};
                trial.CheckBattle(w,result.Known()?result:a,true);
                if(scenario=="other-check")trial.CheckValue("GameEffect",8,1,round,frame,"attack_unit.NativeEvent","1","0");
                trial.RecordOutcome(a,tool,0,start,returned,"",null);
            }
            if(scenario=="reentry" && trial.tacticalEdges.Count!=0)trial.tacticalEdges.Add(trial.tacticalEdges[^1]);
            var original=trial.checks.ToArray();var orders=trial.outcomes.ToArray();int signed=trial.executionVerified;
            J Report()=>PJ(trial.WakeTacticalReport(c=>c.I("CallSequence")==seq?src:dst));
            var report=Report();var rows=report.List("Rows").ToArray();
            bool ok=rows is [var chosen] && chosen.S("Status")==expected && chosen.S("Action")==action;
            if(expected is "BoundTacticalHistory" or "EarlierRoundOnly" or "NoTacticalHistory")
                ok=ok && rows[0].I("Source")==seq && rows[0].I("Next")==next && rows[0].I("NextPhase")==5 &&
                    rows[0].S("ReceiverScope")=="SameTrialSeat" && rows[0].S("OriginalTacticalBody")=="AbsentFromFreshRequest" &&
                    rows[0].S("EarlierRound")== (dual?"Exact":"Absent") && rows[0].S("EarlierTactic")== (marker?"Exact":"Absent") &&
                    report.I("UnboundTacticalClaims")==0;
            verify(ok && report.I("ScoreCredit")==0 && report.I("NativeCredit")==0 && report.I("DeliveryCredit")==0 &&
                report.I("ExecutionCredit")==0 && report.P("ReceiverViewIndependentlyVerified").Value()=="False" &&
                trial.checks.SequenceEqual(original) && trial.outcomes.SequenceEqual(orders) && trial.executionVerified==signed &&
                trial.wakeDeliveries.Count==0 && trial.handoffChecks.Count==0 && Report().GetRawText()==report.GetRawText() &&
                !report.GetRawText().Contains(first) && !report.GetRawText().Contains(last) && !report.GetRawText().Contains(text),
                "313.wake-tactic."+scenario+"."+expected);
        }
        Test("source-frame-reused","BoundTacticalHistory");
        Test("source-alias","UntrustedSource");
        Test("input-at-completion","UntrustedSource");
        Test("pair-at-completion","UntrustedSource",dual:true);
        Test("shared-at-log","UntrustedSource",dual:true);
        Test("event-at-input","UntrustedSource");
        Test("move-at-input","UntrustedSource",move:true);
        Test("post-alias","UntrustedReceiver");
        Test("receiver-frame-reused","UntrustedReceiver",move:true);
        Test("receiver-before-log","UntrustedReceiver");
        Test("receiver-at-log","UntrustedReceiver",dual:true);
        Test("post-alias","EarlierRoundOnly",dual:true,marker:false);
        Test("event-at-input","NoTacticalHistory",marker:false);
        Test("attack","BoundTacticalHistory");
        Test("move","BoundTacticalHistory",move:true);
        Test("mixed","BoundTacticalHistory",dual:true);
        Test("old-mixed","EarlierRoundOnly",dual:true,marker:false);
        Test("old-attack","NoTacticalHistory",marker:false);
        Test("old-move","NoTacticalHistory",move:true,marker:false);
        foreach(string name in new[]{"load","owner","other-seat","unavailable","actor","role","status","counter","local-stride","wrong-ticket",
            "missing-impact","no-post","other-action","out-of-range","unmatched-amount","extra-signed","proof","mirror-time",
            "cross-scope","late-log-issuer","unverified","source-time","call-stride","wrong-index","duplicate-index",
            "wrong-sidecar","other-check","reentry"})
            Test(name,"UntrustedSource");
        foreach(string name in new[]{"first-hash","order-tail","stale","wrong-cell","digest-order","alias-digest","index-order"})
            Test(name,"UntrustedSource",dual:true);
        Test("partial","UntrustedSource",move:true);
        Test("bad-move","UntrustedSource",move:true);
        foreach(string name in new[]{"wrong-target","wrong-operation","prior-frame","wrong-unit","wrong-turn","extra","duplicate",
            "case-copy","bad-round","drop-lf","other-line","no-text","explicit-null","crossed","other-channel","missing-receipt","reuse"})
            Test(name,"UnboundHistory");
        foreach(string name in new[]{"wrong-end","reverse","missing-end"})Test(name,"UnboundHistory",dual:true);
        foreach(string name in new[]{"missing-clock","regression","wrong-round","retry","unsigned-wire","bad-signer","foreign-follow","late-log","assistant-echo"})
            Test(name,"UntrustedReceiver");
        Test("alias","UntrustedReceiver");
        Test("prior-body","UnexpectedContent");
        Test("leak","UnexpectedContent");
        Test("no-successor","NoSuccessor");
        Test("receiver-turn","NoSameTurnSuccessor");
        Test("interrupted","Interrupted");
        Test("same-phase","Interrupted");
        Test("skip-failure","Interrupted");
    }
}
