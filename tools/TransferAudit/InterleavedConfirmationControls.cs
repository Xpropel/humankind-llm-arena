using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ConfirmationInterleavingControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object obj)=>JsonSerializer.SerializeToElement(obj);
        string Clock(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string ticket="11111111111141118111111111111111",independent="22222222222242228222222222222222";
        const string title="[Player view T12 E3 F1100]";
        const string head="[Superseded T12 E3 F1100. Historical observation only. Use the current controls at F1114, or refresh before acting.]";
        const string wait="\n\n[T12 E3 turn response 8/80] 73 response(s) left including this one."+
            " Tactical instructions from frames before T12 E3 F1114 have expired. Check current controls before acting."+
            " Your observed decisions at frame 1114: ActiveBattle 9173.\n"+
            "Manual input for E3 at T12 F1114. Instant resolution and AI delegation are disabled.\n"+
            "battleId=9173, phase=Deployment. Inspect view_panel(tab=\"military\",targetId=\"battle:9173\"). Use end_deployment to finish this phase.";
        string original=title+("\n[Panel page 1/1]\nSYNTHETIC_PRIVATE").PadRight(4765-title.Length,'A');
        string shown=head+original[title.Length..]+"\r\n",signed="SUCCESS: "+new string('x',1041);
        string[] menu=["view_panel","battle_command"];
        var schema=menu.Select(name=>new{type="function",function=new{name}}).ToArray();
        var initial=D(new{GameId="g",LastLoadId="l",RedactedConfig=new{PlayerRoundsPerTurn=80}});
        J Row(int seq,string id,int seat,int round,bool command,int f,int g,int a,int b,string text){
            string name=seat==1?"city_queue":command?"battle_command":"view_panel";
            string arg=seat==1?"{}":command?D(new{action="confirm",battleId="9173"}).GetRawText():
                D(new{tab="military",targetId="battle:9173"}).GetRawText();
            return D(new{Turn=12,EmpireIndex=seat,Round=round,ProviderCallSequence=seq,ToolCallId=id,ToolName=name,
                TargetKey=command?"":"military",ArgumentsJson=arg,ReceiptId=command?(seat==1?independent:ticket):null,
                Succeeded=true,PendingVerification=false,IsEndTurnGate=false,VerifiedActions=command?1:0,OrderRows=command?1:0,
                Observation=command?new{GameId="g",LoadId="l",Turn=12,EmpireIndex=seat,InputFrame=f,ReturnedFrame=g,
                    ActionIds=new[]{seat==1?"foreign_0":id}}:null,
                Delivery=new{Schema=1,InputFrame=f,ReturnedFrame=g,InputObservation=a,ReturnedObservation=b,
                    InputCapturedAtUtc=Clock(a),ReturnedCapturedAtUtc=Clock(b),BodyChars=text.Length,BodySha256=Digest(text)}});
        }
        J[] rows=[Row(50,"panel",3,7,false,1100,1100,30,30,original),Row(50,"confirm",3,7,true,1100,1114,30,40,signed),
            Row(51,"foreign",1,3,true,1108,1118,34,46,"unrelated"),Row(52,"read1",3,8,false,1114,1114,42,42,"a"),
            Row(52,"read2",3,8,false,1114,1114,42,42,"b"),Row(52,"read3",3,8,false,1114,1114,42,42,"c")];
        J Echo(params J[] batch)=>D(new{role="assistant",content=(string?)null,tool_calls=batch.Select((x,i)=>new{
            index=i,id=x.S("ToolCallId"),type="function",function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}})});
        J Result(string id,string body)=>D(new{role="tool",tool_call_id=id,content=body});
        J[] prefix=[D(new{role="system",content="Context"}),D(new{role="user",content="Turn"}),
            Echo(edit(rows[0],n=>n["ToolCallId"]="earlier")),Result("earlier","[Player view T12 E3 F1099]\nEarlier")];
        J Doc(params J[] additions)=>D(new{model=RelayModel,stream=false,tools=schema,messages=prefix.Concat(additions)});
        J[] docs=[Doc(),Doc(Echo(rows[0],rows[1]),Result("panel",shown),Result("confirm",signed+wait))];
        var action=D(new{ActionId="confirm",ToolCallId="confirm",ReceiptId=ticket,Turn=12,EmpireIndex=3,Round=7,
            SubPhase=7,SubPhaseIndex=1,PhaseKind="Interactive",ActionType="confirm_battle",OrderType="OrderBattleConfirmation",
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>(),Outcome="Applied",VerificationMessage=signed[9..],
            Parameters=new{battleGuid="9173"}});
        var foreign=D(new{Turn=12,EmpireIndex=1,Round=3,SubPhase=3,SubPhaseIndex=1,PhaseKind="Interactive",
            ActionId="foreign_0",ToolCallId="foreign",ReceiptId=independent,ActionType="remove_construction"});
        var execution=edit(action,n=>{
            n["Request"]=JsonNode.Parse(D(new{ExpectedTurn=12,Commands=new[]{action}}).GetRawText());
            n["Response"]=JsonNode.Parse(D(new{Turn=12,EmpireIndex=3,TotalCommands=1,Results=new[]{edit(action,v=>v["OutcomeKind"]=1)}}).GetRawText());
        });
        J Snapshot(int f,int o,int seat=3){
            bool start=f==1100;string phase=start?"Confirmation":"Deployment";
            var meta=new{Turn=12,EmpireIndex=seat,GameId="g",LoadId="l",SandboxFrame=f,SeatObservationSequence=o,IsAlive=true,CapturedAtUtc=Clock(o)};
            if(seat!=3)return D(new{Meta=meta});
            var own=new{BattleState=phase,ViewerRole="Defender",EmpireIndex=3,OwnContenderVerified=true,RequireManualBattles=true,
                ForceAIControl=false,PlayerControlEnabled=true,DeploymentReady=false,OwnConfirmationReady=!start,CanConfirmNow=start};
            var fight=new{BattleGuid=9173,IsFinished=false,BattleState=phase,Report=new{SimulationBattleState=phase},ViewerTurn=own};
            return D(new{Meta=meta,Military=new{ActiveBattles=new[]{fight}},UnavailableSections=Array.Empty<string>()});
        }
        J[] data=[Snapshot(1100,30),Snapshot(1108,34,1),Snapshot(1114,40)];
        var index=data.Select((v,i)=>D(new{Seq=41+i,Turn=12,Seat=i==1?1:3,SandboxFrame=v.At("Meta.SandboxFrame").GetInt32(),
            Stage=i==2?"post_settle":"pre_action",ToolName=i==1?"city_queue":"battle_command",ActionId=i==1?"foreign_0":"confirm",
            ActionType=i==1?"remove_construction":"confirm_battle",RelativePath="fixture-"+i,Sha256=Digest(v.GetRawText())})).ToArray();
        var seed=D(new{rows,docs,action,foreign,execution,index,data});
        void Case(string label,Action<JsonNode>? mutation=null,bool expected=false){
            J input=mutation==null?seed:edit(seed,mutation);
            var batch=input.List("rows").ToArray();var files=input.List("docs").ToArray();
            var snapshots=input.List("data").ToArray();var positions=input.List("index").ToArray();
            J Call(int i){
                string json=files[i].GetRawText();
                return D(new{Turn=12,EmpireIndex=3,Round=7+i,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=7+i,
                    CallSequence=50+2*i,Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=false,
                    SseChunkCount=0,ServedModel=RelayModel,RequestedModel=RelayModel,RequestSha256=Digest(json),Attempts=1,
                    CommandCount=i==0?1:0,PromptTokens=10,CompletionTokens=10,FinishReason="tool_calls",CompactionApplied=false,
                    ActiveTools=menu,ActiveToolCount=2,ReturnedToolDigests=batch.Where(x=>x.I("ProviderCallSequence")==50+2*i)
                        .Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))),
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(json)}});
            }
            J[] calls=[Call(0),Call(1)];J[] actions=[input.P("action"),input.P("foreign")];
            switch(label){
                case "old-pair":positions=[positions[0],edit(positions[2],n=>n["Seq"]=42)];break;
                case "no-middle":positions=[positions[0],positions[2]];break;
                case "duplicate":positions=[..positions,positions[1]];break;
                case "reordered":positions=[positions[0],positions[2],positions[1]];break;
                case "second-order":actions=[..actions,actions[1]];break;
                case "retry":calls[1]=edit(calls[1],n=>n["Attempts"]=2);break;
                case "compact":calls[0]=edit(calls[0],n=>n["CompactionApplied"]=true);break;
                case "wire-cut":calls[1]=edit(calls[1],n=>n["BudgetCheck"]!["WireCompaction"]=new JsonObject{["Applied"]=true});break;
                case "interrupted":calls=[..calls,D(new{EmpireIndex=3,CallSequence=51,Succeeded=false})];break;
                case "phase":calls[1]=edit(calls[1],n=>n["SubPhaseIndex"]=2);break;
                case "no-next":calls=[calls[0]];break;
                case "sender-menu":calls[0]=edit(calls[0],n=>n["ActiveTools"]![0]="other");break;
                case "receiver-menu":calls[1]=edit(calls[1],n=>n["ActiveTools"]![1]="other");break;
            }
            var otherCall=D(new{CallSequence=51,Turn=12,EmpireIndex=1,Round=3,SubPhaseIndex=1,PhaseKind="Interactive"});
            var trialCalls=label is "unknown-issuer" or "interrupted" ? calls : calls.Append(otherCall).ToArray();
            var tr=new Trial(new TransitControl(actions,batch),trialCalls,positions,initial);
            for(int i=0;i<Math.Min(2,calls.Length);i++){
                int seq=50+2*i;
                tr.mixedChecks.Add(new(seq,3,"RemoteHttp",true,true,true,true,label!="unsigned" || i==0));
                tr.transitProviders.Add(seq);
                tr.NoteWireSize(calls[i],files[i]);
            }
            if(label!="no-execution")tr.evidenceBySeat[(12,3)]=new[]{(row:input.P("execution"),digest:Digest("example"))}.ToLookup(x=>x.row.S("ReceiptId"));
            void Fact(string stage,string key,int f=-1,string state="Match")=>tr.checks.Add(new(stage,12,3,7,f,key,state,"",""));
            Fact("ToolBatch","OneToOne");Fact("HistoricalPanel","RetiredAt",1100,"UnverifiedRetirement");
            Fact("WholeFeedbackBody","view_panel",1100,label=="already-retired"?"RetiredView":"Mismatch");
            Fact("WholeFeedbackBody","battle_command",1114,label=="bad-command"?"Mismatch":"Match");
            foreach(var stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"})foreach(string name in menu)Fact(stage,name);
            if(label=="ambiguous")Fact("FeedbackInRequest","view_panel");
            Fact("ExecutionPair","confirm_battle",1114);Fact("ActionFrames","confirm_battle",1114);
            Fact("OrderReceipt","confirm_battle");Fact("OrderReceipt","confirm_battle.Execution",1114);
            var before=tr.checks.ToArray();
            J Load(string path,int t,int e,int f,string hash,bool gzip){
                int slot=Array.IndexOf(new[]{"fixture-0","fixture-1","fixture-2"},path);
                if(slot==1 && label=="unreadable")throw new InvalidDataException("Missing synthetic frame.");
                if(slot<0 || t!=12 || gzip || !Digest(snapshots[slot].GetRawText()).Same(hash))return default;
                return snapshots[slot];
            }
            var report=D(tr.ConfirmationInterleavingReport(x=>files[x.I("CallSequence")==50?0:1],Load));
            var hits=report.List("Rows").ToArray();
            bool valid=expected?hits is [var hit] && hit.I("Sender")==50 && hit.I("Receiver")==52 &&
                hit.I("PreSeq")==41 && hit.I("InterposedSeq")==42 && hit.I("PostSeq")==43 &&
                hit.I("PanelObservation")==30 && hit.I("CommandObservation")==40 && hit.I("NextToolObservation")==42 &&
                hit.I("CommandFrame")==1114 && hit.I("NextToolFrame")==1114 && hit.I("OriginalChars")==4765 &&
                hit.I("PresentedChars")==4857 && hit.I("CommandChars")==1050 && hit.I("FooterChars")==451 &&
                hit.S("OriginalPanelStatus")=="Mismatch" && hit.B("ReconstructedOriginalDigestMatches") &&
                hit.P("OriginalBodyReceived").ValueKind==JsonValueKind.False:hits.Length==0;
            check(valid && before.SequenceEqual(tr.checks) && report.B("DiagnosticOnly") && report.I("Unreadable")==(label=="unreadable"?1:0) &&
                new[]{"FullBodyCredit","CurrentPanelCredit","FeedbackCredit","TargetCredit","ScoreCredit"}.All(k=>report.I(k)==0) &&
                !new[]{"SYNTHETIC_PRIVATE","9173",ticket,"fixture-","foreign_0"}.Any(k=>report.GetRawText().Contains(k)),
                "confirmation-interleaving."+label);
        }
        Case("exact",expected:true);
        foreach(string k in new[]{"old-pair","no-middle","duplicate","reordered","second-order","retry","compact","wire-cut",
           "interrupted","phase","no-next","sender-menu","receiver-menu","unsigned","no-execution","already-retired","bad-command","ambiguous","unknown-issuer","unreadable"})Case(k);
        JsonNode Page(JsonNode n)=>n["docs"]![1]!["messages"]![5]!;
        JsonNode Last(JsonNode n)=>n["docs"]![1]!["messages"]![6]!;
        JsonNode Middle(JsonNode n)=>n["index"]![1]!;
        JsonNode Proof(JsonNode n,int i)=>n["rows"]![i]!["Delivery"]!;
        int seq=0;
        foreach(string text in new[]{original,shown[..^2],shown[..^2]+"\n",shown+" ",shown.Replace("T12","T11"),
            shown.Replace("F1114","F1115"),shown.Replace("E3","E1"),shown.Replace("AAAA","AAAB"),shown.Replace("1/1","1/2")})
            Case("text"+ ++seq,n=>Page(n)["content"]=text);
        foreach(string suffix in new[]{wait+"\n",wait.Replace("Deployment","Confirmation"),wait.Replace("9173","9283"),
            wait.Replace("F1114","F1115"),wait.Replace("8/80","8/81").Replace("73 response","74 response")})
            Case("footer"+ ++seq,n=>Last(n)["content"]=signed+suffix);
        Case("issuer",n=>Proof(n,0)["BodySha256"]=Digest(shown));
        Case("panel-alert",n=>Proof(n,0)["PanelAlert"]=true);
        Case("tampered-command",n=>Last(n)["content"]=signed.Replace('x','a')+wait);
        Case("earlier",n=>n["docs"]![1]!["messages"]![3]!["content"]="altered");
        Case("echo",n=>n["docs"]![1]!["messages"]![4]!["tool_calls"]![0]!["function"]!["arguments"]="{}");
        Case("wrong-id",n=>Page(n)["tool_call_id"]="confirm");
        Case("wrong-order",n=>n["action"]!["Parameters"]!["battleGuid"]="9174");
        Case("wrong-execution",n=>n["execution"]!["Response"]!["Results"]![0]!["OutcomeKind"]=0);
        Case("same-seat",n=>Middle(n)["Seat"]=3);
        Case("unknown-seat",n=>Middle(n)["Seat"]=null);
        Case("wrong-turn",n=>Middle(n)["Turn"]=11);
        Case("wrong-phase",n=>Middle(n)["Stage"]="post_settle");
        Case("wrong-key",n=>Middle(n)["ActionId"]="unknown");
        Case("foreign-receipt",n=>n["foreign"]!["ReceiptId"]=ticket);
        Case("missing-foreign-proof",n=>Proof(n,2)["InputObservation"]=null);
        Case("foreign-time",n=>Proof(n,2)["InputCapturedAtUtc"]=Clock(30));
        Case("wrong-end",n=>n["index"]![2]!["Seq"]=44);
        Case("changed-view",n=>n["index"]![2]!["Sha256"]=Digest("other"));
        Case("wrong-panel-clock",n=>Proof(n,0)["ReturnedObservation"]=29);
        Case("resumed-at-old-time",n=>Proof(n,3)["InputCapturedAtUtc"]=Clock(40));
        Case("reused-observation",n=>Proof(n,3)["InputObservation"]=40);
        Case("later-frame",n=>Proof(n,3)["InputFrame"]=1115);
        Case("new-load",n=>n["rows"]![1]!["Observation"]!["LoadId"]="other");
        void ChangeView(string name,int i,Action<JsonNode> change)=>Case(name,n=>{
            var v=n["data"]![i]!;change(v);n["index"]![i]!["Sha256"]=Digest(v.ToJsonString());
        });
        ChangeView("foreign-load",1,n=>n["Meta"]!["LoadId"]="other");
        ChangeView("foreign-observation",1,n=>n["Meta"]!["SeatObservationSequence"]=35);
        ChangeView("substitute-read",2,n=>n["Meta"]!["SeatObservationSequence"]=42);
        ChangeView("not-confirmed",2,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnConfirmationReady"]=false);
        ChangeView("phase-mismatch",0,n=>n["Military"]!["ActiveBattles"]![0]!["Report"]!["SimulationBattleState"]="Deployment");
    }
}
