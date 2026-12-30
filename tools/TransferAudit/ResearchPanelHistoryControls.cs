using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // In-memory requests, selection records, execution receipts and player pages.
    // Each changed request gets its own valid digest and byte count.
    static void ResearchPanelHistoryControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        const string hidden="PRIVATE_FIXTURE_TEXT",battle="9706",kind="move_technology";
        const string native="OrderMoveTechnologyInQueue",department="Simulation.TechnologyQueue";
        const string mount="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060battle_command\u0060]";
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string Utc(int n)=>DateTimeOffset.UnixEpoch.AddHours(3).AddSeconds(n).ToString("O");
        string Tick(int r)=>$"\n\n[T6 E1 turn response {r}/70] {71-r} response(s) left including this one.";
        string Label(int frame)=>$"[Player view T6 E1 F{frame}]\n";
        string Old(int f,int end)=>$"[Superseded T6 E1 F{f}. Historical observation only. Use the current controls at F{end}, or refresh before acting.]\n";
        string Alert(int count,int f,int g)=>$"Earlier military results ({count}) at F{f} predate F{g}. Recheck tab=military before orders. ";
        string Id(int r,int i)=>"item-"+r+"-"+i;
        string Ticket(int r)=>r==2?"11111111111141118111111111111111":"22222222222242228222222222222222";
        string[] Menu(int r)=>r>=3?["view_panel","research_queue","battle_command"]:["view_panel","research_queue"];
        int At(int r)=>r switch{1=>40,2=>50,3=>53,_=>56};
        int O(int r)=>r switch{1=>22,2=>26,3=>31,_=>36};
        int Qty(int r)=>r switch{1=>1,2=>3,3=>5,_=>3};
        string Code(int r)=>r==2?"Alpha":"Beta";
        string Vm(int r)=>$"Confirmed move_technology in frame {At(r+1)}. Observations=1. "+
            $"Requested {Code(r)} [0] to [1]. Observed at F{At(r)} [0] and F{At(r+1)} [1].";
        string[] Targets()=>["battle:"+battle,"battle:"+battle+":roster","battle:"+battle+":targets"];
        string Args(int r,int i){
            if(r==1 || r==4 && i==2)return D(new{tab="notifications"}).GetRawText();
            if(r==4 || r==3 && i<3)return D(new{tab="military",targetId=Targets()[i]}).GetRawText();
            if(i==0)return D(new{tab="military"}).GetRawText();
            if(i==Qty(r)-1)return D(new{op="move",@from=0,to=1}).GetRawText();
            return r==2?D(new{tab="cities",targetId="index"}).GetRawText():D(new{tab="cities",targetId="index",page=1}).GetRawText();
        }
        string lead="- Updated observations".PadRight(241,'x')+"\n  - Test summary\n\n";
        string Answer(int i)=>"[Panel page 1/1]\n"+hidden+" "+i;
        string Body(int r,int i){
            string tab=Parse(Args(r,i)).S("tab");
            if(tab=="military")return Label(At(r))+(r==2?lead:"")+Answer(i);
            if(tab!="")return $"[Panel input T6 E1 F{At(r)}]\n"+Answer(i);
            return "SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.\n"+Vm(r)+
                "\n- **Live Research Queue (2 tech(s))**\n  - [0] "+Code(5-r)+"\n  - [1] "+Code(r);
        }
        string Display(int r,int i){
            string core=Body(r,i);
            if(r==1)return core+Tick(2);
            if(i==Qty(r)-1)return core+(r==2?mount:"")+Tick(r+1)+
                $" Your observed decisions at frame {At(r+1)}: ActiveBattle {battle}.";
            if(i==Qty(r)-2)return core+(r==2?"\r\n":"");
            return Old(At(r),At(r+1))+core[Label(At(r)).Length..]+(r==3?"\r\n":"");
        }
        object Seal(string text)=>new{Chars=text.Length,Sha256=Digest(text)};
        J Tool(int r,int i){
            string id=Id(r,i),args=Args(r,i),tab=Parse(args).S("tab"),body=Body(r,i);
            bool order=tab=="";
            var side=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{ActionId=id+"_0",
                QueueObserved=true,QueueSource=department,QueueViewerEmpireIndex=1}}};
            object? alert=r==2 && i==0?new{Schema=1,ToolDigest=ToolDigest(id,"view_panel",args),
                HeaderChars=Label(At(r)).Length,Leading=Seal(lead),Answer=Seal(Answer(i))}:null;
            int returned=O(r)+(order?1:0);
            return D(new{Turn=6,EmpireIndex=1,Round=r,ToolCallId=id,ProviderCallSequence=2*r,
                ToolName=order?"research_queue":"view_panel",TargetKey=order?"research":tab,
                ArgumentsJson=args,ReceiptId=order?Ticket(r):null,StateDiffSummary=FirstAlertLine(lead),
                Succeeded=true,PendingVerification=false,IsEndTurnGate=false,VerifiedActions=order?1:0,OrderRows=order?1:0,
                Delivery=new{Schema=1,InputFrame=At(r),ReturnedFrame=order?At(r+1):At(r),InputObservation=O(r),
                    ReturnedObservation=returned,InputCapturedAtUtc=Utc(O(r)),ReturnedCapturedAtUtc=Utc(returned),
                    BodyChars=body.Length,BodySha256=Digest(body),PanelAlert=alert},
                Observation=order?new{Turn=6,EmpireIndex=1,GameId="G",LoadId="L",ActionIds=new[]{id+"_0"},
                    InputFrame=At(r),ReturnedFrame=At(r+1),Input=side,Returned=side}:null});
        }
        J Snapshot(int f,int o,bool reversed){
            string[] names=reversed?["Beta","Alpha"]:["Alpha","Beta"];
            var own=new{EmpireIndex=1,BattleState="Confirmation",PlayerControlEnabled=true,ForceAIControl=false,
                RequireManualBattles=true,OwnContenderVerified=true,CanConfirmNow=true,OwnConfirmationReady=false};
            return D(new{Meta=new{GameId="G",LoadId="L",Turn=6,EmpireIndex=1,EmpireGuid=79,IsAlive=true,BridgeVersion="0.6.20",
                    SandboxFrame=f,SeatObservationSequence=o,CapturedAtUtc=Utc(o),WorldWidth=12,WorldHeight=8,
                    MandatoryTurnBlockers=new[]{new{Category="ActiveBattle",ReferenceId=battle}}},
                UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{
                    new{BattleGuid=9706,BattleState="Confirmation",IsFinished=false,ViewerTurn=own}}},
                Technology=new{QueueViewerEmpireIndex=1,QueueObserved=true,QueueSource=department,
                    Queue=names.Select((DefinitionName,QueueIndex)=>new{DefinitionName,QueueIndex}),
                    AllTechnologies=names.Select(DefinitionName=>new{DefinitionName,IsInQueue=true,State="Queued"}),
                    QueueConstraints=Array.Empty<object>()}});
        }
        J QueueOrder(int r){
            string id=Id(r,Qty(r)-1);
            return D(new{Turn=6,EmpireIndex=1,Round=r,SubPhase=r,SubPhaseIndex=1,PhaseKind="Interactive",ReceiptId=Ticket(r),
                ActionId=id+"_0",ToolCallId=id,OrderType=native,ActionType=kind,VerificationMessage=Vm(r),Outcome="Applied",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                EngineFailureFlags=Array.Empty<string>(),FailureCode="",Parameters=new{fromIndex="0",toIndex="1",
                    expectedQueue="R|1:G|1:L|1|6|2|"+(r==2?"5:Alpha|4:Beta|":"4:Beta|5:Alpha|")}});
        }
        J Execution(J action)=>edit(action,node=>{
            node["Request"]=JsonNode.Parse(D(new{ExpectedTurn=6,Commands=new[]{action}}).GetRawText());
            node["Response"]=JsonNode.Parse(D(new{Turn=6,EmpireIndex=1,TotalCommands=1,
                Results=new[]{edit(action,n=>n["OutcomeKind"]=1)}}).GetRawText());
        });
        J[] data=[Snapshot(50,26,false),Snapshot(53,27,true),Snapshot(53,31,true),Snapshot(56,32,false)];
        J Position(int i){
            bool after=i%2==1;
            int r=2+i/2;string key=Id(r,Qty(r)-1)+"_0";
            return D(new{Turn=6,Seat=1,Seq=61+i,SandboxFrame=At(after?r+1:r),RelativePath="snapshot-"+i,
                Sha256=Digest(data[i].GetRawText()),ActionId=key,BatchId=key,BatchTotal=1,ItemIndex=1,
                Stage=after?"post_accept":"pre_action",Disposition=after?"confirmed":"pre_action",
                NativeOrder=native,ActionType=kind,ToolName="research_queue"});
        }
        J[] actions=[QueueOrder(2),QueueOrder(3)];
        var rows=Enumerable.Range(1,4).SelectMany(r=>Enumerable.Range(0,Qty(r)).Select(i=>Tool(r,i))).ToArray();
        J RequestFixture(int r){
            string refresh=r==3?Alert(1,50,53):r==4?Alert(3,53,56):"";
            var messages=new List<J>{D(new{role="system",content="Test policy"}),D(new{role="user",content=hidden})};
            for(int j=1;j<r;j++){
                var issued=rows.Where(x=>x.I("Round")==j).ToArray();
                messages.Add(D(new{role="assistant",content=(string?)null,tool_calls=issued.Select((x,i)=>new{
                    index=i,id=x.S("ToolCallId"),type="function",function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}})}));
                for(int i=0;i<issued.Length;i++)messages.Add(D(new{role="tool",tool_call_id=Id(j,i),content=Display(j,i)}));
            }
            return D(new{model=RelayModel,stream=false,messages,tools=Menu(r).Select(name=>new{type="function",
                function=new{name,description=(name=="view_panel"?refresh:"")+"Synthetic menu",
                    parameters=new{properties=new{tab=new{@enum=new[]{"military","cities","notifications"}}}}}})});
        }
        var seed=D(new{rows,actions,data,index=Enumerable.Range(0,4).Select(Position),
            execution=actions.Select(Execution),docs=Enumerable.Range(1,4).Select(RequestFixture)});
        var manifest=D(new{GameId="G",LastLoadId="L",RedactedConfig=new{PlayerRoundsPerTurn=70}});
        var opening=Snapshot(40,20,false);
        void Case(string name,int focus=3,Action<JsonNode>? bad=null){
            var input=bad==null?seed:edit(seed,bad);
            var batch=input.List("rows").ToArray();var docs=input.List("docs").ToArray();
            var entries=input.List("index").ToArray();var stored=input.List("data").ToArray();
            var ledger=input.List("actions").ToArray();
            var files=stored.Select((x,i)=>(Name:"snapshot-"+i,Page:x)).ToDictionary(x=>x.Name,x=>x.Page);
            J Call(int r){
                int observation=r==1?20:r==3?27:32;
                int at=r switch{1=>21,2=>24,3=>29,_=>34};
                string body=docs[r-1].GetRawText();
                var call=D(new{Turn=6,EmpireIndex=1,Round=r,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                    CallIndexWithinTurn=r,CallSequence=2*r,TimestampUtc=Utc(at),TotalElapsedMs=250,
                    Attempts=1,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
                    SseChunkCount=0,RequestedModel=RelayModel,ServedModel=RelayModel,RequestSha256=Digest(body),
                    PromptTokens=12,CompletionTokens=13,FinishReason="tool_calls",CompactionApplied=false,CompactionTruncatedChars=0,
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(body)},
                    ActiveToolCount=Menu(r).Length,ActiveTools=Menu(r),ReturnedToolDigests=batch.Where(x=>x.I("Round")==r)
                        .Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))),
                    DecisionView=new{Schema=1,Turn=6,Seat=1,Frame=At(r),SeatObservation=observation,CapturedAtUtc=Utc(observation)}});
                return r==2?edit(call,n=>n.AsObject().Remove("DecisionView")):call;
            }
            J[] series=Enumerable.Range(1,4).Select(Call).ToArray();
            switch(name){
                case "source-null":series[1]=edit(series[1],n=>n["DecisionView"]=null);break;
                case "absent-receiver":series[3]=edit(series[3],n=>n.AsObject().Remove("DecisionView"));break;
                case "absent-sender":series[2]=edit(series[2],n=>n.AsObject().Remove("DecisionView"));break;
                case "sender-tool-clock":series[2]=edit(series[2],n=>{
                    n["DecisionView"]!["SeatObservation"]=31;n["DecisionView"]!["CapturedAtUtc"]=Utc(31);
                });break;
                case "other-read":series[3]=edit(series[3],n=>n["DecisionView"]!["SeatObservation"]=33);break;
                case "late-response":series[3]=edit(series[3],n=>n["TimestampUtc"]=Utc(36));break;
                case "cross-seat":series[2]=edit(series[2],n=>n["EmpireIndex"]=2);break;
                case "other-phase":series[3]=edit(series[3],n=>n["SubPhaseIndex"]=2);break;
                case "interrupted":series=[..series,D(new{Turn=6,EmpireIndex=1,CallSequence=7,Succeeded=false})];break;
                case "retry":series[3]=edit(series[3],n=>n["Attempts"]=2);break;
                case "compact":series[2]=edit(series[2],n=>n["CompactionApplied"]=true);break;
                case "no-next":series=series[..3];break;
                case "old-marker":series[2]=edit(series[2],n=>n["DecisionView"]!["Frame"]=50);break;
                case "other-mask":series[3]=edit(series[3],n=>n["ActiveTools"]![2]="attack");break;
                case "duplicate-order":ledger=[..ledger,ledger[1]];break;
                case "duplicate-index":entries=[..entries,entries[2]];break;
                case "other-seat-between":
                case "other-seat-older-observation":
                case "other-seat-duplicate":
                case "other-seat-wrong-turn":
                    var other=D(new{Seq=name=="other-seat-duplicate"?61:62,Seat=2,
                        Turn=name=="other-seat-wrong-turn"?5:6,SandboxFrame=name=="other-seat-older-observation"?48:52,
                        ActionId="another-player",Stage="pre_action",RelativePath="foreign"});
                    for(int i=1;i<entries.Length;i++)entries[i]=edit(entries[i],n=>n["Seq"]=62+i);
                    entries=[entries[0],other,..entries.Skip(1)];
                    break;
            }
            if(name.StartsWith("extra-",StringComparison.Ordinal)){
                // This file may be absent from the cache of previously visited pages.
                // A different identifier and a valid hash cannot resolve clock ambiguity.
                int origin=name=="extra-second-input"?2:0;
                var another=edit(stored[origin],n=>{
                    switch(name){
                        case "extra-battle":
                        case "extra-second-input":n["Military"]!["ActiveBattles"]![0]!["BattleGuid"]=9707;break;
                        case "extra-amount":n["UnrelatedValue"]=321;break;
                        case "extra-owner":n["Meta"]!["EmpireGuid"]=81;break;
                        case "extra-load":n["Meta"]!["LoadId"]="changed";break;
                        case "extra-seat":n["Meta"]!["EmpireIndex"]=3;break;
                        case "extra-time":n["Meta"]!["CapturedAtUtc"]=Utc(25);break;
                        case "extra-observation":n["Meta"]!["SeatObservationSequence"]=25;break;
                        case "extra-earlier":
                            n["Meta"]!["SeatObservationSequence"]=25;n["Meta"]!["CapturedAtUtc"]=Utc(25);break;
                    }
                });
                if(name=="extra-same-digest")another=stored[origin];
                if(name!="extra-missing-file")files.Add("additional",another);
                var extra=edit(entries[origin],n=>{
                    n["Seq"]=name=="extra-reused-seq"?64:65;
                    n["BatchId"]="other-job";n["ActionId"]="other-job";n["RelativePath"]="additional";
                    n["Sha256"]=Digest(another.GetRawText());
                    if(name=="extra-false-index"){n["SeatObservationSequence"]=24;n["CapturedAtUtc"]=Utc(24);}
                    if(name=="extra-echo-outside"){n["SandboxFrame"]=49;n["SeatObservationSequence"]=26;n["CapturedAtUtc"]=Utc(26);}
                });
                entries=[..entries,extra];
            }
            var tr=new Trial(new TransitControl(ledger,batch),series,entries,manifest);
            foreach(var call in series.Where(x=>x.B("Succeeded"))){
                int seq=call.I("CallSequence");
                tr.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,name!="unverified" || seq!=8));
                tr.transitProviders.Add(seq);
                tr.NoteWireSize(call,docs[call.I("Round")-1]);
            }
            if(name!="no-player")tr.expectedPlayers.Add((6,1));
            tr.openings[(6,1)]=40;tr.signOpeningHashes[(6,1)]=Digest(opening.GetRawText());
            if(name!="no-open")tr.RememberDecisionView(opening,Digest(opening.GetRawText()),true,6,1,40);
            for(int i=0;i<data.Length;i++)tr.RememberDecisionView(stored[i],Digest(stored[i].GetRawText()),
                false,6,1,stored[i].P("Meta").I("SandboxFrame"));
            if(name=="cached-conflict"){
                var different=edit(stored[0],n=>n["Military"]!["ActiveBattles"]![0]!["BattleGuid"]=9707);
                tr.RememberDecisionView(different,Digest(different.GetRawText()),false,6,1,50);
            }
            if(name!="no-execution")tr.evidenceBySeat[(6,1)]=input.List("execution")
                .Select(x=>(row:x,digest:Digest(x.GetRawText()))).ToLookup(x=>x.row.S("ReceiptId"));
            foreach(var order in ledger){
                int r=order.I("Round");
                var tool=batch.First(x=>x.I("Round")==r && x.S("ToolName")=="research_queue");
                tr.RememberAttempt(order,tool,1,0,1,Body(r,Qty(r)-1),name=="unbound-attempt"?"UnboundBody":null);
            }
            tr.checks.Add(new("SeatCoverage",6,-1,0,40,"Declared","Match","",""));
            foreach(string key in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
                "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                tr.checks.Add(new("SeatToPrompt",6,1,1,40,key,name=="wrong-opening" && key=="Seat"?"Mismatch":"Match","",""));
            for(int r=2;r<=3;r++){
                if(focus!=0 && r!=focus)continue;
                void Fact(string stage,string key,int f=-1,string state="Match")=>tr.checks.Add(new(stage,6,1,r,f,key,state,"",""));
                int g=At(r+1);Fact("ToolBatch","OneToOne");Fact("OrderBinding","research_queue");
                Fact("ActionFrames",kind,g);Fact("ExecutionPair",kind,g);
                Fact("OrderReceipt",kind);Fact("OrderReceipt",kind+".Execution",g);
                Fact("GameEffect",kind+".IndexAndRows",g);Fact("FeedbackFacts",kind+".OrderConfirmation",g);
                Fact("FeedbackFacts",kind+".SelectedChange",g);
                for(int i=0;i<Qty(r);i++){
                    string tool=i==Qty(r)-1?"research_queue":"view_panel";
                    foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest"})Fact(stage,tool);
                    if(i<Qty(r)-2)Fact("HistoricalPanel","RetiredAt",At(r),name=="existing-history"?"Match":"UnverifiedRetirement");
                    Fact("WholeFeedbackBody",tool,tool=="view_panel"?At(r):g,i<Qty(r)-2?"Mismatch":"Match");
                }
                if(name=="duplicate-fact")Fact("ArgumentSchema","view_panel");
            }
            var old=tr.checks.ToArray();
            J Read(string path,int t,int e,int f,string digest,bool gz){
                if(name=="read-failed")throw new InvalidDataException("Synthetic missing view.");
                if(path=="foreign")throw new InvalidDataException("Unexpected read of another seat.");
                return !gz && t==6 && e==1 && files.TryGetValue(path,out var v) &&
                    v.P("Meta").I("SandboxFrame")==f && Digest(v.GetRawText()).Same(digest)?v:default;
            }
            var report=D(tr.ResearchPanelHistoryReport(x=>docs[x.I("Round")-1],Read));
            var hits=report.List("Rows").ToArray();
            bool good=focus==0?hits is [var a,var b] &&
                report.I("MissingDecisionPages")==1 && report.I("BoundDecisionPages")==3 &&
                a.S("SourceDecision")=="SourceDecisionAbsent" && a.P("DecisionFrame").ValueKind==K.Null &&
                a.P("DecisionObservation").ValueKind==K.Null && a.I("PanelObservation")==26 &&
                a.I("PaletteChars")==mount.Length && a.I("ReceiverDecisionObservation")==27 &&
                a.List("Pages").ToArray() is [var single] && single.B("Alert") && single.S("Form")=="ExactHeadingOnly" &&
                b.S("SourceDecision")=="SameFrameEarlierObservation" && b.I("DecisionFrame")==53 &&
                b.I("DecisionObservation")==27 && b.I("PanelObservation")==31 && b.I("PaletteChars")==0 &&
                b.I("ReceiverDecisionObservation")==32 && b.I("NextToolObservation")==36 &&
                b.List("Pages").Select(x=>x.I("SlotZero")).SequenceEqual(new[]{0,1,2}) &&
                b.List("Pages").All(x=>x.S("Form")=="ExactHeadingAndRendererCRLF" && !x.B("Alert")) &&
                hits.All(x=>x.S("OriginalStatus")=="Mismatch" && x.B("ReconstructedDigestMatches") &&
                    x.P("OriginalBodyReceived").ValueKind==K.False) : hits.Length==0;
            if(name is "other-seat-between" or "other-seat-older-observation")good=good && hits[0].I("PreSeq")==61 && hits[0].I("PostSeq")==63 &&
                hits[1].I("PreSeq")==64 && hits[1].I("PostSeq")==65;
            if(name=="prior-footer-outside-scope")good=hits is [var alone] && alone.I("Round")==3 &&
                report.I("MissingDecisionPages")==0 && report.I("BoundDecisionPages")==3;
            int unverified=name=="prior-footer-outside-scope"?1:focus==0?0:1;
            verify(good && old.SequenceEqual(tr.checks) && report.B("DiagnosticOnly") &&
                report.B("CurrentBatchOnly") && report.P("EarlierControlsVerified").ValueKind==K.False &&
                report.I("Unreadable")== (name=="read-failed"?1:0) &&
                report.I("Candidates")== (focus==0?2:1) && report.I("Unverified")==unverified &&
                new[]{"ScoreCredit","OrderCredit","DeliveryCredit","TargetCredit","FeedbackCredit","FullBodyCredit",
                    "CurrentPanelCredit"}.All(k=>report.I(k)==0) &&
                !new[]{hidden,"snapshot-",battle,"item-",Ticket(2),Ticket(3),"Sha256","tool_call_id"}.Any(x=>report.GetRawText().Contains(x)),
                "research-panel-history."+name);
        }
        Case("both-batches",0);
        Case("other-seat-between",0);
        Case("other-seat-older-observation",0);
        Case("extra-same-digest",0);
        Case("extra-earlier",0);
        Case("extra-second-input",3);
        foreach(string bad in new[]{"extra-battle","extra-amount","extra-owner","extra-load","extra-seat",
            "extra-observation","extra-time","extra-missing-file","extra-false-index","extra-reused-seq",
            "other-seat-duplicate","other-seat-wrong-turn","extra-echo-outside","cached-conflict"})Case(bad,2);
        Case("source-null",2);
        foreach(string bad in new[]{"absent-receiver","absent-sender","sender-tool-clock","other-read","late-response",
            "cross-seat","other-phase","interrupted","retry","compact","no-next","old-marker","other-mask",
            "duplicate-order","duplicate-index","unverified","no-player","no-open","no-execution","unbound-attempt",
            "wrong-opening","existing-history","duplicate-fact","read-failed"})Case(bad);
        JsonNode Msg(JsonNode n,int doc,int index)=>n["docs"]![doc]!["messages"]![index]!;
        JsonNode Row(JsonNode n,int index)=>n["rows"]![index]!;
        JsonNode Entry(JsonNode n,int index)=>n["index"]![index]!;
        JsonNode Panel(JsonNode n,int index)=>Row(n,index)["Delivery"]!;
        void Changed(string name,int i,Action<JsonNode> change)=>Case(name,3,n=>{
            var v=n["data"]![i]!;change(v);Entry(n,i)["Sha256"]=Digest(v.ToJsonString());
        });
        Case("prior-later-frame",2,n=>{
            Panel(n,0)["InputFrame"]=51;Panel(n,0)["ReturnedFrame"]=51;
        });
        Case("prior-equal-observation-different-time",2,n=>{
            Panel(n,0)["ReturnedFrame"]=50;Panel(n,0)["ReturnedObservation"]=26;
        });
        Case("prior-backward-time",2,n=>{
            Panel(n,0)["ReturnedCapturedAtUtc"]=Utc(21);Panel(n,0)["ReturnedObservation"]=23;
        });
        Case("prior-clock-after-reply",2,n=>Panel(n,0)["ReturnedCapturedAtUtc"]=Utc(24));
        Case("prior-legacy-later-frame",2,n=>{
            var d=Panel(n,0);
            d["ReturnedFrame"]=51;d["ReturnedObservation"]=null;d["ReturnedCapturedAtUtc"]=null;
        });
        // The earlier footer is wrong in both copies. Reject its own batch,
        // but do not certify or reinterpret it while checking the next batch.
        Case("prior-footer-outside-scope",0,n=>{
            string changed=Display(2,2).Replace("ActiveBattle "+battle,"ActiveBattle 9707");
            Msg(n,2,7)["content"]=changed;Msg(n,3,7)["content"]=changed;
        });
        Case("old-system",3,n=>Msg(n,0,0)["content"]="different");
        Case("old-user",3,n=>Msg(n,0,1)["content"]="different");
        Case("older-reply",3,n=>Msg(n,3,5)["content"]=Display(2,0)+"!");
        Case("changed-question",3,n=>Msg(n,3,8)["tool_calls"]![1]!["function"]!["arguments"]="{}");
        Case("shuffled-id",3,n=>Msg(n,3,10)["tool_call_id"]=Id(3,0));
        Case("copied-id",3,n=>Row(n,9)["ToolCallId"]=Id(1,0));
        Case("lost-slot",3,n=>n["docs"]![3]!["messages"]!.AsArray().RemoveAt(9));
        Case("wrong-tab",3,n=>Row(n,5)["TargetKey"]="cities");
        Case("different-battle",3,n=>{
            string arg=Args(3,1).Replace(battle,"9707");
            Row(n,5)["ArgumentsJson"]=arg;
            Msg(n,3,8)["tool_calls"]![1]!["function"]!["arguments"]=arg;
        });
        Case("repeated-selector",3,n=>{
            Row(n,5)["ArgumentsJson"]=Args(3,0);
            Msg(n,3,8)["tool_calls"]![1]!["function"]!["arguments"]=Args(3,0);
        });
        Case("other-order",3,n=>Row(n,8)["TargetKey"]="military");
        Case("foreign-selection",3,n=>Row(n,8)["Observation"]!["Input"]!["Selections"]![0]!["QueueViewerEmpireIndex"]=2);
        Case("foreign-load",3,n=>Row(n,8)["Observation"]!["LoadId"]="other");
        Case("wrong-child",3,n=>Row(n,8)["Observation"]!["ActionIds"]![0]=Id(3,4));
        Case("slot-actor",3,n=>Row(n,6)["EmpireIndex"]=2);
        Case("pending",3,n=>Row(n,5)["PendingVerification"]=true);
        Case("panel-post",3,n=>Row(n,5)["OrderRows"]=1);
        Case("alert-dropped",2,n=>Panel(n,1)["PanelAlert"]=null);
        Case("alert-summary",2,n=>Row(n,1)["StateDiffSummary"]=lead[..220]);
        Case("alert-rebound",2,n=>Panel(n,1)["PanelAlert"]!["ToolDigest"]=Digest("foreign"));
        Case("alert-portion",2,n=>Panel(n,1)["PanelAlert"]!["Answer"]!["Chars"]=1);
        Case("source-line",2,n=>Msg(n,2,5)["content"]=Display(2,0)+"\r\n");
        Case("city-line",2,n=>Msg(n,2,6)["content"]=Body(2,1));
        Case("city-tail",3,n=>Msg(n,3,12)["content"]=Body(3,3)+"\r\n");
        Case("new-city-input",3,n=>Panel(n,7)["InputObservation"]=27);
        Case("next-observation",3,n=>Panel(n,9)["InputObservation"]=32);
        Case("changed-stamp",3,n=>Panel(n,5)["ReturnedCapturedAtUtc"]=Utc(30));
        Case("stale-notice",3,n=>n["docs"]![3]!["tools"]![0]!["function"]!["description"]=Alert(3,53,55)+"Read");
        Case("notice-count",3,n=>n["docs"]![3]!["tools"]![0]!["function"]!["description"]=Alert(1,53,56)+"Read");
        Case("undeclared-menu",3,n=>n["docs"]![3]!["tools"]![0]!["function"]!["parameters"]!
            ["properties"]!["tab"]!["enum"]!.AsArray().RemoveAt(0));
        Case("absent-mount",2,n=>Msg(n,2,7)["content"]=Display(2,2).Replace(mount,""));
        Case("second-mount",2,n=>Msg(n,2,7)["content"]=Display(2,2).Replace(mount,mount+mount));
        Case("interleaved",3,n=>Entry(n,3)["Seq"]=65);
        Case("post-stage",3,n=>Entry(n,3)["Stage"]="post_settle");
        Case("wrong-archive",3,n=>Entry(n,2)["Sha256"]=Digest("other"));
        Case("other-order-slot",3,n=>Entry(n,2)["BatchId"]="other");
        Case("false-post",3,n=>n["execution"]![1]!["Response"]!["Results"]![0]!["PostOrderResponseValue"]=2);
        Case("other-ticket",3,n=>n["actions"]![1]!["ReceiptId"]=Ticket(2));
        Case("prior-queue",3,n=>n["execution"]![1]!["Request"]!["Commands"]![0]!["Parameters"]!["fromIndex"]="1");
        Changed("bad-player",2,n=>n["Meta"]!["EmpireGuid"]=80);
        Changed("different-session",2,n=>n["Meta"]!["LoadId"]="elsewhere");
        Changed("wrong-view",2,n=>n["Meta"]!["SeatObservationSequence"]=27);
        Changed("unknown-sections",2,n=>n["UnavailableSections"]!.AsArray().Add("Military"));
        Changed("no-confirm",3,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["CanConfirmNow"]=false);
        Changed("battle-conflict",2,n=>n["Military"]!["ActiveBattles"]![0]!["BattleGuid"]=9707);
        Changed("wrong-blocker",3,n=>n["Meta"]!["MandatoryTurnBlockers"]![0]!["ReferenceId"]="7");
        Changed("different-tech",3,n=>n["Technology"]!["Queue"]![0]!["DefinitionName"]="Other");
        int mutationNumber=0;
        string middle=Display(3,1),footer=Display(3,4);
        foreach(string value in new[]{middle[..^2],middle[..^2]+"\n",middle+"\r\n",middle+" ",middle.Replace("E1","E2"),
            middle.Replace("T6","T7"),middle.Replace("F53","F52"),middle.Replace("F56","F57"),
            middle.Replace(hidden,"altered"),Display(3,2),Body(3,1)})
            Case("page-"+ ++mutationNumber,3,n=>Msg(n,3,10)["content"]=value);
        foreach(string value in new[]{footer+"\n",footer.Replace("4/70","4/71"),footer.Replace("67 response","66 response"),
            footer.Replace(battle,"9707"),footer.Replace("56: Active","53: Active"),footer.Replace("Attempted","Claimed"),
            footer.Replace(Tick(4),"\nExtra"+Tick(4)),footer+Tick(4)})
            Case("tail-"+ ++mutationNumber,3,n=>Msg(n,3,13)["content"]=value);
        // A real old phrase can be reversible in a different diagnostic. This
        // one accepts only an untouched payload after its replaced first line.
        Case("historical-rewording",3,n=>{
            const string prior="You can end this side's round directly with";
            string original=Body(3,1).Replace(hidden,prior);
            Panel(n,5)["BodyChars"]=original.Length;Panel(n,5)["BodySha256"]=Digest(original);
            Msg(n,3,10)["content"]=middle.Replace(hidden,"Previous round control was");
        });
    }
}
