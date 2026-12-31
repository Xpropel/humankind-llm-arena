using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Exercise CheckNextPrompt in memory. The military seed is shared with the
    // signed tool tests. Changed views and requests get their own digests.
    static void ClosingExploreControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness seed,J original)
    {
        const string receipt="33333333333343338333333333333333",prior="55555555555545558555555555555555";
        const string queue="city_queue cityId=92 queued=[0]=Workshop queueSize=1 verified=1 F214";
        const string count="auto_explore verified=1 F217";
        const string title="## [L4] Persistent Cross-Turn Strategic Memory Notebook (\u0060save_notes\u0060 — Last Updated Turn \u006011\u0060)";
        const string note="- _Soft target: \u0060~2000\u0060 chars per section (omitted fields stay intact). Same-turn \u0060save_notes.note\u0060 and "+
            "\u0060end_turn.summary\u0060 automatically merge into one deduplicated \u0060[T{turn}]\u0060 chronicle entry; full notebook incl. every pin & chronicle entry: \u0060view_panel(tab=\"notes\")\u0060._";
        const string end="End request recorded for T11 E2. Engine readiness is checked separately.";
        string At(int n)=>DateTimeOffset.UnixEpoch.AddDays(8).AddSeconds(n).ToString("O");
        J D(object data)=>JsonSerializer.SerializeToElement(data);
        JsonNode Army(JsonNode v)=>v["Military"]!["OwnArmies"]![0]!;
        JsonNode Cell(JsonNode v)=>v["Map"]!["ExploredHexTiles"]![0]!;
        string Hash(J u)=>ToolDigest(u.S("ToolCallId"),u.S("ToolName"),u.S("ArgumentsJson"));
        J Delivery(int f,int o,int a,int g,int p,int b,string body)=>D(new{
            Schema=1,InputFrame=f,ReturnedFrame=g,InputObservation=o,ReturnedObservation=p,
            InputCapturedAtUtc=At(a),ReturnedCapturedAtUtc=At(b),BodyChars=body.Length,BodySha256=Digest(body)});

        void Case(string tag,bool detailed=false,bool generic=false,bool noPair=false,bool expectHistory=false,string? pause=null)
        {
            bool reverse=tag=="disabled",solo=tag=="no-queue",wake=tag!="no-wake";
            string on=reverse?"false":"true";
            J Page(J v,bool after)=>edit(v,n=>{
                var m=n["Meta"]!;m["EmpireGuid"]=303;m["WorldWrap"]=true;m["IsReady"]=false;
                var f=n["Military"]!;f["OwnArmyCount"]=1;f["OwnArmiesTotalCount"]=1;
                f["OwnSquadrons"]=new JsonArray();f["VisibleForeignArmies"]=new JsonArray();
                n["Map"]!["TotalWorldTiles"]=3268;n["Map"]!["ExploredTileCount"]=1;Cell(n)["VisibleArmyGuid"]=693;
                var actor=Army(n);actor["OwnCondition"]!["OwnRosterVerified"]=true;
                actor["IsAutoExplore"]=after!=reverse;
                if(!after)return;
                switch(tag){
                    case "new-owner":m["EmpireGuid"]=304;break;
                    case "old-bridge":m["BridgeVersion"]="legacy";break;
                    case "changed-load":m["LoadId"]="moved";break;
                    case "changed-member":actor["Units"]![0]!["UnitGuid"]=812;break;
                    case "reordered":actor["Units"]=JsonNode.Parse("""[{"UnitGuid":733},{"UnitGuid":694}]""");break;
                    case "duplicate-member":actor["Units"]![1]!["UnitGuid"]=694;break;
                    case "member-type":actor["Units"]![0]!["UnitGuid"]="694";break;
                    case "lost-marker":Cell(n)["VisibleArmyGuid"]=0;break;
                    case "other-flag":Cell(n)["VisibleArmyGuid"]=663;break;
                    case "fog":Cell(n)["VisibilityState"]="ExploredFogged";break;
                    case "coordinates":Cell(n)["Column"]=43;break;
                    case "roster":actor["OwnCondition"]!["OwnRosterVerified"]=false;break;
                    case "counts":f["OwnArmiesTotalCount"]=2;break;
                    case "territory":actor["TerritoryIndex"]=42;Cell(n)["TerritoryIndex"]=42;break;
                    case "displaced":actor["Column"]=43;actor["TileIndex"]=879;Cell(n)["Column"]=43;Cell(n)["TileIndex"]=879;break;
                    case "no-change":actor["IsAutoExplore"]=false;break;
                    case "other-army":f["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["ArmyGuid"]=771,["TileIndex"]=878});break;
                    case "shared-unit":f["OwnSquadrons"]!.AsArray().Add(JsonNode.Parse("""{"SquadronGuid":55,"Units":[{"UnitGuid":733}]}"""));break;
                    case "hidden-id":actor["ArmyGuid"]="693";break;
                    case "wrong-viewer":m["EmpireIndex"]=1;break;
                    case "old-sequence":m["SeatObservationSequence"]=59;break;
                    case "same-frame":m["SandboxFrame"]=214;break;
                    case "incomplete":n["UnavailableSections"]!.AsArray().Add("Military");break;
                }
            });
            var a=Page(seed.Before,false);var b=Page(seed.After,true);
            var opening=edit(a,n=>{
                var m=n["Meta"]!;m["Turn"]=12;m["SandboxFrame"]=280;m["SeatObservationSequence"]=90;
                m["CapturedAtUtc"]=At(12);
                // A new turn need not retain the same setting, army or location.
                if(tag=="army-gone")n["Military"]=null;
                if(tag=="dead")m["IsAlive"]=false;
                if(tag=="ready")m["IsReady"]=true;
                if(tag=="opening-owner")m["EmpireGuid"]=909;
                if(tag=="opening-load")m["LoadId"]="other";
            });
            var pair=Exploration(seed)!.Value;
            string signed=ExploreBody(pair.Before with{On=reverse},pair.After with{On=!reverse},true);
            var ticket=edit(seed.Primary,n=>{
                n["OutcomeKind"]=1;n["VerificationMessage"]=tag=="spliced"?signed[9..]+" more":signed[9..];
                if(tag=="validation")n["ValidationFrame"]=217;
                if(tag=="invalid")n["PostOrderResponse"]="Invalid";
            });
            var p=D(new{armyGuid="693",enabled=on});
            var row=edit(ticket,n=>{
                n["Turn"]=11;n["EmpireIndex"]=2;n["Round"]=2;n["SubPhase"]=2;n["SubPhaseIndex"]=1;
                n["PhaseKind"]="Interactive";n["ReceiptId"]=receipt;n["TimestampUtc"]=At(3);
                n["Outcome"]="Applied";n["ToolCallId"]="unit";n["Parameters"]=JsonNode.Parse(p.GetRawText());
                if(tag=="prefixed-id")n["ActionId"]="earlierUnit";
                if(tag=="suffix-id")n["ActionId"]="unit_0";
                if(tag=="wrong-action")n["ActionType"]="move_army";
                if(tag=="wrong-round")n["Round"]=1;
                if(tag=="other-phase")n["SubPhaseIndex"]=2;
                if(tag=="stale-time")n["TimestampUtc"]=At(0);
                if(tag=="foreign-receipt")n["ReceiptId"]=prior;
            });
            var execution=D(new{Turn=11,EmpireIndex=2,Round=2,SubPhase=2,SubPhaseIndex=1,PhaseKind="Interactive",
                ReceiptId=receipt,ToolCallId="unit",Request=new{ExpectedTurn=11,Commands=new[]{
                    new{ActionId="unit",ActionType=seed.Kind,Parameters=p}}},
                Response=new{Turn=11,EmpireIndex=2,TotalCommands=1,SucceededCount=1,FailedCount=0,Results=new[]{ticket}}});
            if(tag=="sidecar")execution=edit(execution,n=>n["Request"]!["Commands"]![0]!["Parameters"]!["armyGuid"]="585");
            var selected=edit(original,n=>{
                n["Round"]=2;n["ProviderCallSequence"]=4;n["ReceiptId"]=receipt;n["ToolCallId"]="unit";
                n["ArgumentsJson"]=D(new{armyId="693",enabled=!reverse}).GetRawText();n["TimestampUtc"]=At(4);
                n["IsEndTurnGate"]=false;n["PendingVerification"]=false;n["TargetKey"]="auto_explore:693:"+on;
                n["Delivery"]=JsonNode.Parse(Delivery(214,59,0,217,60,1,signed).GetRawText());
                JsonNode Echo(string side)=>n["Observation"]![side]!["Selections"]![0]!;
                Echo("Input")["OwnExploration"]!["IsAutoExplore"]=reverse;
                Echo("Returned")["OwnExploration"]!["IsAutoExplore"]=!reverse;
                switch(tag){
                    case "wrong-selection":Echo("Returned")["ActionId"]="queue_0";break;
                    case "parameter":n["ArgumentsJson"]="""{"armyId":"695","enabled":true}""";break;
                    case "duplicate-parameter":n["ArgumentsJson"]="""{"armyId":"693","armyId":"693","enabled":true}""";break;
                    case "invalid-json":n["ArgumentsJson"]="{";break;
                    case "unknown-id":n["TargetKey"]="auto_explore:690:true";break;
                    case "selected-string":Echo("Input")["OwnExploration"]!["ArmyGuid"]="693";break;
                    case "body-hash":n["Delivery"]!["BodySha256"]=Digest("other");break;
                    case "alert":n["Delivery"]!["MovementAlert"]=new JsonObject();break;
                    case "signed-extra":n["Delivery"]=JsonNode.Parse(Delivery(214,59,0,217,60,1,signed+" more").GetRawText());break;
                    case "pending":n["PendingVerification"]=true;break;
                    case "echo-observation":n["Delivery"]!["ReturnedObservation"]=61;break;
                    case "tool-late":n["TimestampUtc"]=At(14);break;
                }
            });
            var prefix=D(new{Turn=11,EmpireIndex=2,Round=2,ProviderCallSequence=4,ToolCallId="queue",ToolName="city_queue",
                ArgumentsJson="{}",Succeeded=true,PendingVerification=false,IsEndTurnGate=false,VerifiedActions=1,OrderRows=1,
                TimestampUtc=At(0),ReceiptId=prior,Observation=new{Turn=11,EmpireIndex=2,GameId="g",LoadId="l",
                    InputFrame=211,ReturnedFrame=214,ActionIds=new[]{"queue_0"}},Delivery=Delivery(211,58,-2,214,59,0,"queue")});
            var q=edit(row,n=>{n["ToolCallId"]="queue";n["ActionId"]="queue_0";n["ReceiptId"]=prior;
                n["ActionType"]="enqueue_construction";n["OrderType"]="OrderEnqueueConstructible";n["TimestampUtc"]=At(0);});
            var gate=D(new{Turn=11,EmpireIndex=2,Round=2,ProviderCallSequence=4,ToolCallId="gate",ToolName="end_turn",
                ArgumentsJson=D(new{summary="Synthetic summary"}).GetRawText(),IsEndTurnGate=true,Succeeded=true,PendingVerification=false,DegradedSoftGatePass=false,
                GateBlockingCategories=Array.Empty<string>(),TimestampUtc=At(6),VerifiedActions=0,StateDiffSummary=end,
                GateDecision=new{Session="Interactive",Schema=1,Allowed=true,Blockers=0,AdvisoryCategories=Array.Empty<string>()},
                Delivery=Delivery(217,61,5,217,61,5,end)});
            if(tag=="no-summary")gate=edit(gate,n=>n["ArgumentsJson"]="{}");
            if(tag=="counterfeit-gate")gate=edit(gate,n=>n["ReceiptId"]=prior);
            if(tag=="gate-rewind")gate=edit(gate,n=>n["Delivery"]=JsonNode.Parse(Delivery(217,60,5,217,60,5,end).GetRawText()));
            var release=edit(row,n=>{n["ToolCallId"]=null;n["ActionId"]="gate";n["ReceiptId"]=null;n["SubPhase"]=99;
                n["SubPhaseIndex"]=-1;n["Round"]=-1;n["Outcome"]="TurnControl";n["OrderType"]="OrderEmpireReady";
                n["ActionType"]="end_turn";n["TimestampUtc"]=At(11);n["PhaseKind"]="BarrierRelease";});
            J Meta(string name,string id)=>D(new{Turn=11,EmpireIndex=2,Round=2,ProviderCallSequence=4,
                ToolCallId=id,ToolName=name,ArgumentsJson="{}",IsEndTurnGate=false,Succeeded=true,PendingVerification=false,
                TimestampUtc=At(4),VerifiedActions=0,OrderRows=name=="save_notes"?1:0,Delivery=Delivery(217,60,1,217,60,1,"meta")});
            var noteRow=D(new{Turn=11,EmpireIndex=2,Round=2,ToolCallId="note",ActionId="note",ActionType="update_strategic_scratchpad",
                OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder",Outcome="NotGameOrder",Succeeded=true,IsTimeout=false});
            var batch=new List<J>();var ledger=new List<J>();
            if(!solo){batch.Add(prefix);ledger.Add(q);}
            batch.AddRange([selected,Meta("send_feedback","a"),Meta("send_feedback","b"),Meta("save_notes","note"),gate]);
            ledger.AddRange([row,noteRow,release]);
            if(tag=="reused-action")ledger.Add(edit(row,n=>n["ReceiptId"]=null));
            if(tag=="double-order")ledger.Add(edit(row,n=>n["ActionId"]="second"));
            if(tag=="repeated-tool")batch.Add(selected);
            if(tag=="wrong-slot")batch.Reverse(0,2);

            string exact="auto_explore armyId=693 AutoExplore="+(reverse?"True->False":"False->True")+" verified=1 F217";
            string phrase=tag switch{
                "wrong-id"=>exact.Replace("693","639"),"wrong-post"=>exact.Replace("F217","F218"),
                "wrong-direction"=>exact.Replace("False->True","True->False"),"extra-space"=>exact.Replace(" armyId","  armyId"),
                "duplicate"=>exact+" | "+exact,"generic-twin"=>count+" | "+exact,"foreign-label"=>exact.Replace("693","0693"),
                "legacy"=>count,"invented-movement"=>exact+" arrived",_=>exact};
            string header="- [Final batch T11 E2] "+(solo?"":queue+" | ")+phrase+
                ". Prior observations only. Check the current state for arrival and completion.";
            string user="Synthetic player state.\n<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->\n"+
                title+"\n"+header+"\n"+note+"\n\n### [L4.1] Synthetic\n";
            user=tag switch{
                "header-turn"=>user.Replace("T11 E2","T10 E2"),"header-seat"=>user.Replace("T11 E2","T11 E1"),
                "queue-splice"=>user.Replace("Workshop","Other"),"second-heading"=>user+"\n"+header,
                "repeat-in-note"=>user+exact,"note-only"=>user.Replace(header+"\n","")+header,
                "crlf"=>user.Replace("\n","\r\n"),_=>user};
            if(tag.StartsWith("notice-",StringComparison.Ordinal)){
                const string notePin="pinMilestone (280 UTF-16 units)",noteLog="chronicle (2400 UTF-16 units)";
                string section=tag switch{
                    "notice-pin"=>notePin,"notice-pair"=>notePin+", "+noteLog,
                    "notice-swapped"=>noteLog+", "+notePin,_=>noteLog};
                string update="- [Storage notice T11] Shortened on write: "+section+
                    ". Only the stored portion is available in the notebook. Keep essential information first.\n";
                string actual=tag switch{
                    "notice-old"=>update.Replace("T11","T10"),"notice-twice"=>update+update,
                    "notice-trim"=>update.TrimEnd()+" \n","notice-unrelated"=>update+"Other.\n",
                    "notice-wrong-cap"=>update.Replace("2400","2401"),
                    "notice-field"=>update.Replace("chronicle","summary"),
                    "notice-mixed"=>update.Replace("\n","\r\n"),_=>update};
                user=user.Replace("\n"+header,"\n"+actual+header);
                if(tag=="notice-crlf")user=user.Replace("\n","\r\n");
            }
            int size=user.Length;
            if(wake)user+="\n[Earlier agreement result from a different tool]\n[Earlier agreement result from another tool]\n";
            var follow=D(new{Turn=12,EmpireIndex=2,Round=1,ProviderCallSequence=7,ToolName="view_panel",
                ToolCallId="reader",ArgumentsJson="{}",TimestampUtc=At(18),Delivery=Delivery(280,90,12,280,90,12,"read")});
            var interim=D(new{Turn=11,EmpireIndex=2,Round=1,ProviderCallSequence=6,ToolName="diplomacy",
                ToolCallId="reply",ArgumentsJson="{}",TimestampUtc=At(10),Delivery=Delivery(221,65,8,223,66,9,"reply")});
            var menus=new Dictionary<int,J>();
            J Call(int number,J[] members,string content){
                int phase=number==6?2:1,turn=number==7?12:11,round=number==4?2:1;
                string[] names=members.Select(u=>u.S("ToolName")).Distinct().ToArray();
                var doc=D(new{model=RelayModel,stream=false,tools=names.Select(name=>new{type="function",function=new{name}}).ToArray(),
                    messages=new[]{new{role="system",content=tag=="in-system" && number==7?exact:"Synthetic system."},
                        new{role="user",content}}});
                menus[number]=doc;string raw=doc.GetRawText();
                var call=D(new{Turn=turn,EmpireIndex=2,Round=round,CallSequence=number,SubPhase=phase,SubPhaseIndex=phase,
                    PhaseKind=phase==1?"Interactive":"WakeUp",CallIndexWithinTurn=(phase-1)*40+round,
                    RequestedModel=RelayModel,ServedModel=RelayModel,Attempts=1,Succeeded=true,ParseSucceeded=true,
                    FinishReason="tool_calls",HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
                    RequestSha256=Digest(raw),ActiveTools=names,ActiveToolCount=names.Length,ReturnedToolDigests=members.Select(Hash).ToArray(),
                    PromptTokens=150,CompletionTokens=40,OutputCapExceeded=false,CompactionApplied=false,ContinuationChars=0,
                    PromptChars=number==7?size:content.Length,TimestampUtc=At(number==7?16:number==6?8:-3),TotalElapsedMs=500m,
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=System.Text.Encoding.UTF8.GetByteCount(raw)}});
                if(number==6)return call;
                return edit(call,n=>n["DecisionView"]=new JsonObject{["Turn"]=turn,["Seat"]=2,["Schema"]=1,
                    ["Frame"]=number==7?280:210,["SeatObservation"]=number==7?90:57,["CapturedAtUtc"]=At(number==7?12:-6)});
            }
            var source=Call(4,batch.ToArray(),"Prior response requested.");
            var second=Call(7,[follow],user);
            var between=Call(6,[interim],"A different session.");
            if(tag=="broken-menu")source=edit(source,n=>n["ActiveToolCount"]=99);
            if(tag=="order-switch")source=edit(source,n=>{
                string first=n["ReturnedToolDigests"]![0]!.GetValue<string>();
                n["ReturnedToolDigests"]![0]=n["ReturnedToolDigests"]![1]!.GetValue<string>();n["ReturnedToolDigests"]![1]=first;});
            if(tag=="bad-source")source=edit(source,n=>n["DecisionView"]!["Seat"]=1);
            if(tag=="no-source")source=edit(source,n=>n.AsObject().Remove("DecisionView"));
            if(tag=="source-too-late")source=edit(source,n=>n["TimestampUtc"]=At(1));
            if(tag=="wake-alias")between=edit(between,n=>n["CallIndexWithinTurn"]=1);
            if(tag=="late-wake")between=edit(between,n=>n["TimestampUtc"]=At(14));
            if(tag=="other-reception")second=edit(second,n=>n["DecisionView"]!["SeatObservation"]=91);
            if(tag=="receipt-reuse")second=edit(second,n=>n["PreviousAgreementReceiptIds"]=new JsonArray(receipt));
            if(tag=="unmarked-receiver")second=edit(second,n=>n.AsObject().Remove("DecisionView"));
            if(tag=="receiver-index")second=edit(second,n=>n["CallIndexWithinTurn"]=2);
            if(tag=="receiver-too-early")second=edit(second,n=>n["TotalElapsedMs"]=4000);
            if(tag=="outside-prompt")second=edit(second,n=>n["PromptChars"]=1);
            if(tag=="hash-change")second=edit(second,n=>n["RequestSha256"]=Digest("different"));
            if(tag=="wrong-receiver")second=edit(second,n=>n["EmpireIndex"]=0);
            var history=new List<J>{D(new{Turn=11,EmpireIndex=2,CallSequence=3,SubPhaseIndex=1,Round=1,
                CallIndexWithinTurn=1,TimestampUtc=At(-9)}),source};
            J Neighbor(int seq)=>D(new{Turn=11,EmpireIndex=1,CallSequence=seq});
            if(tag!="call-gap")history.Add(tag=="skip-invalid"?D(new{Turn=12,EmpireIndex=2,CallSequence=5}):Neighbor(5));
            history.Add(wake?between:Neighbor(6));history.Add(second);
            if(tag=="duplicate-sequence")history.Add(Neighbor(7));
            if(wake)batch.Add(interim);
            batch.Add(follow);
            J Index(bool priorView)=>D(new{Turn=11,Seat=2,Seq=priorView?11:13,TimestampUtc=At(priorView?0:2),
                Stage=priorView?"pre_action":"post_settle",ActionId="unit",ToolName="auto_explore",ActionType=seed.Kind,
                SandboxFrame=priorView?214:217,Sha256=Digest((priorView?a:b).GetRawText()),RelativePath=priorView?"a":"b"});
            var pages=new List<J>{Index(true),D(new{Turn=11,Seat=0,Seq=12,ActionId="unrelated"}),Index(false)};
            if(tag=="action-collision")pages[1]=edit(pages[1],n=>n["ActionId"]="unit");
            if(tag=="view-gap")pages[1]=edit(pages[1],n=>n["Seat"]=2);
            if(tag=="reused-index")pages[1]=edit(pages[1],n=>n["Seq"]=13);
            if(tag=="foreign-index")pages[0]=edit(pages[0],n=>n["ItemIndex"]=1);
            if(tag=="index-time")pages[2]=edit(pages[2],n=>n["TimestampUtc"]=At(4));
            if(tag=="echo-time")pages[0]=edit(pages[0],n=>n["SeatObservationSequence"]=58);
            if(tag=="index-phase")pages[2]=edit(pages[2],n=>n["SubPhaseIndex"]=2);
            if(tag=="pre-replaced")pages[0]=edit(pages[0],n=>n["Sha256"]=Digest("other"));
            var config=D(new{GameId="g",LastLoadId="l",RedactedConfig=new{PlayerRoundsPerTurn=40,TacticalWakeUpRounds=6}});
            if(noPair)config=edit(config,n=>n["Status"]=tag=="not-complete"?"Running":"Completed");
            ExplorePauseFiles? files=null;
            if(pause!=null){
                if(pause=="no-receiver"){history.Remove(second);batch.Remove(follow);}
                (config,files)=PausedExploreFixture(config,pause,history,batch,ledger,pages,edit);
            }
            var tr=pause==null
                ?new Trial(new TransitControl(ledger.ToArray(),batch.ToArray()),history.ToArray(),pages.ToArray(),config)
                :new Trial(new TransitControl(ledger.ToArray(),batch.ToArray()),history.ToArray(),pages.ToArray(),config,
                    pause=="held-opening");
            foreach(var c in new[]{source,second,between}){
                int seq=c.I("CallSequence");
                if(tag!="no-provider" || seq!=4)tr.transitProviders.Add(seq);
                tr.mixedChecks.Add(new(seq,2,"RemoteHttp",true,true,true,true,tag!="no-passage" || seq!=7));
                tr.NoteWireSize(c,menus[seq]);
            }
            tr.expectedPlayers.Add((11,2));tr.expectedPlayers.Add((12,2));
            tr.openings[(11,2)]=190;tr.openings[(12,2)]=280;
            if(files!=null)tr.BindExplorePause(files);
            var seal=Digest(opening.GetRawText());tr.signOpeningHashes[(12,2)]=seal;
            tr.RememberDecisionView(opening,seal,true,12,2,280);
            tr.RememberDecisionView(a,Digest(a.GetRawText()),false,11,2,214);
            tr.RememberDecisionView(b,Digest(b.GetRawText()),false,11,2,217);
            tr.queueMemory[(11,2,"queue_0")]=new("92",214,1,false,"[0]=Workshop");
            var phases=EndOfTurnPhases(11,2,190,history.Where(x=>x.I("Turn")==11 && x.I("EmpireIndex")==2).ToArray(),
                batch.Where(x=>x.I("Turn")==11).ToArray(),[release],false,true);
            if(phases!=null && tag!="no-release")tr.gateProofs.Add(new(11,2,190,1,1,"Linked",phases));
            foreach(string key in new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"})
                tr.CheckValue("TurnRelease",11,2,0,190,key,"1","1");
            foreach(string key in new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"})
                if(tag!="no-barrier" || key!="Barrier")tr.CheckValue("TurnTransition",11,-1,0,190,key,"1","1");
            foreach(string key in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
                "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                tr.CheckValue("SeatToPrompt",12,2,1,280,key,"1",tag=="unbound-prompt" && key=="Turn"?"0":"1");
            tr.RememberAttempt(row,selected,1,0,1,"",tag=="immediate"?null:"LastBatch");
            if(tag!="no-sidecar")tr.evidenceBySeat[(11,2)]=new[]{(row:execution,digest:Digest(execution.GetRawText()))}.ToLookup(_=>receipt);
            var outcome=new Outcome(11,2,2,4,0,seed.Kind,"auto_explore",217,"Match","Match","LastBatch","LastBatch",true,1,1,0,214,
                new(11,2,214,"AsOf",true,0,0,0,1),new(11,2,217,"AsOf",true,0,0,0,1));
            if(tag=="stale-native")outcome=outcome with{NativePaired=false};
            if(tag=="wrong-ordinal")outcome=outcome with{Ordinal=1};
            var evidence=new TargetAssessment("Match","ArmyAndExplorationSetting",Digest(a.GetRawText()),Digest(b.GetRawText()),
                Digest("native-before"),Digest("native-after"));
            if(tag=="no-native")evidence=evidence with{NativeAfter=null};
            if(noPair){
                outcome=outcome with{NativePaired=false,Before=null,After=null};
                evidence=new("Unavailable","NoScopedSimulationPair",evidence.Pre,evidence.Post);
                switch(tag){
                    case "other-reason":evidence=evidence with{Evidence="MissingExplorer"};break;
                    case "conflict":evidence=evidence with{State="Mismatch"};break;
                    case "one-native":evidence=evidence with{NativeAfter=Digest("sample")};break;
                    case "wrong-hash":evidence=evidence with{Pre=Digest("unrelated")};break;
                    case "bad-player":outcome=outcome with{State="Mismatch"};break;
                    case "bad-receipt":outcome=outcome with{Acknowledged="Unbound"};break;
                    case "recorded-conflict":outcome=outcome with{Issues=1};break;
                    case "still-paired":outcome=outcome with{NativePaired=true};break;
                    case "one-side":outcome=outcome with{Before=new(11,2,214,"AsOf",true,0,0,0,0)};break;
                    case "late-sample":outcome=outcome with{After=new(11,2,217,"AfterCapture",false,0,0,0,0)};break;
                    case "input-sample":tr.samples[(11,214)]=D(new{Turn=11,Frame=214});break;
                    case "other-turn":tr.samples[(10,210)]=D(new{Turn=10,Frame=210});break;
                    case "output-revisions":tr.revisions[(11,217)]=[D(new{Turn=11,Frame=217})];break;
                    case "cached-clock":tr.observationProof[evidence.Pre!]=new(11,2,214,"AfterCapture",true,0,0,0,0);break;
                    case "cached-target":tr.directByView[evidence.Post!]=new(11,2,217,76,43,1000,default,Digest("native"));break;
                }
            }
            tr.byAction[(11,2,"unit")]=[outcome];tr.directTargets.Add((outcome,evidence));
            if(tag=="twins")tr.directTargets.Add((outcome,evidence));
            J Read(string path,int turn,int seat,int f,string sha,bool gz){
                if(!gz && pause=="missing-view")throw new FileNotFoundException();
                if(!gz && pause!=null && !path.StartsWith("action_views/T0011_E2_seq",StringComparison.Ordinal))
                    throw new Exception("Noncanonical action path used");
                return gz?opening:(pause==null?path=="a":f==214)?a:b;
            }
            tr.CheckNextPrompt(11,2,2,217,"auto_explore",[row],selected,tag!="unlinked",c=>menus[c.I("CallSequence")],Read);
            var receiptCheck=tr.checks.Where(c=>c.Stage=="NextPromptReceipt").ToArray();
            bool passed=receiptCheck is [{Status:"Match"}];
            var result=tr.checks.Where(c=>c.Stage=="NextPromptDetail").ToArray();
            bool unchanged=tr.exploreHistoryOnly.Count==(expectHistory?1:0);
            if(pause!=null && noPair){
                unchanged&=tr.boundCount.Count==0 && tr.boundDetail.Count==0 && !tr.AlignedReceipt(outcome);
                if(pause=="no-receiver")unchanged&=receiptCheck is [{Status:"TerminalHorizon"}];
            }
            if(expectHistory){
                int oldCount=tr.checks.Count;
                string repeated=tr.EarlierExplore(selected,row,217,second,menus[7],solo?[phrase]:[queue,phrase],
                    c=>menus[c.I("CallSequence")],Read);
                var report=D(tr.ExploreHistoryReport());
                unchanged&=repeated=="" && tr.checks.Count==oldCount &&
                    receiptCheck is [{Status:"Mismatch"}] && result.Length==0 &&
                    tr.boundCount.Count==0 && tr.boundDetail.Count==0 && !tr.AlignedReceipt(outcome) &&
                    report.B("DiagnosticOnly") && report.I("NewReceiptCredit")==0 && report.I("NewDirectCredit")==0 &&
                    report.List("Rows").ToArray() is [var noteOnly] && WholeObject(noteOnly,11) &&
                    noteOnly.I("Turn")==11 && noteOnly.I("Seat")==2 && noteOnly.I("Round")==2 &&
                    noteOnly.I("Call")==4 && noteOnly.I("Receiver")==7 && noteOnly.I("InputFrame")==214 &&
                    noteOnly.I("Frame")==217 && noteOnly.S("History")=="PlayerHistoryVerified" &&
                    noteOnly.S("Independent")=="NativeComparisonUnavailable" &&
                    noteOnly.S("OriginalTarget")=="NoScopedSimulationPair" && noteOnly.S("OriginalTool")=="LastBatch";
            }
            check(unchanged && receiptCheck.Length==1 && passed==(detailed || generic) && tr.NextReceipt(outcome)==passed &&
                tr.DetailedNext(outcome)==detailed && tr.Specific(outcome)==detailed && !FullyReturned(outcome) &&
                (detailed?result is [{Status:"Match"}]:generic?result is [{Status:"CountOnly"}]:!result.Any(c=>c.Status=="Match")) &&
                tr.wakeDeliveries.Count==0 && outcome.Receipt=="LastBatch" && outcome.Returned=="LastBatch",
                "ClosingExplore."+(noPair?"PlayerOnly.":"")+(pause==null?"":"Paused."+pause+".")+tag);
        }
        foreach(string tag in new[]{"bound","disabled","no-queue","no-wake","army-gone","notice-log","other-turn"})
            Case(tag,noPair:true,expectHistory:true);
        Case("legacy",generic:true,noPair:true);
        foreach(string tag in new[]{"not-complete","other-reason","conflict","one-native","wrong-hash",
            "bad-player","bad-receipt","recorded-conflict","still-paired","one-side","late-sample",
            "input-sample","output-revisions","cached-clock","cached-target","changed-member","other-flag","wrong-viewer",
            "wrong-direction","displaced","fog","spliced","body-hash","signed-extra","sidecar","no-sidecar",
            "opening-load","new-owner","repeat-in-note","queue-splice","notice-old","wrong-receiver",
            "unmarked-receiver","no-source","no-barrier","twins","unlinked","hash-change","receipt-reuse","immediate"})
            Case(tag,noPair:true);
        foreach(string tag in new[]{"bound","disabled","reordered","army-gone","crlf","no-queue","no-wake"})Case(tag,true);
        Case("legacy",generic:true);
        foreach(string tag in new[]{"notice-pin","notice-log","notice-pair","notice-crlf"})Case(tag,true);
        foreach(string tag in new[]{"notice-swapped","notice-old","notice-twice","notice-trim","notice-unrelated",
            "notice-wrong-cap","notice-field","notice-mixed"})Case(tag);
        foreach(string tag in new[]{
            "new-owner","old-bridge","changed-load","changed-member","duplicate-member","member-type","lost-marker","other-flag",
            "fog","coordinates","roster","counts","territory","displaced","no-change","other-army","shared-unit","hidden-id",
            "wrong-viewer","old-sequence","same-frame","incomplete","dead","ready","opening-owner","opening-load",
            "sidecar","validation","invalid","spliced","prefixed-id","suffix-id","wrong-action","wrong-round","other-phase",
            "stale-time","foreign-receipt","wrong-selection","parameter","duplicate-parameter","invalid-json","unknown-id",
            "selected-string","body-hash","alert","signed-extra","pending","echo-observation","tool-late","gate-rewind",
            "reused-action","double-order","repeated-tool","wrong-slot","wrong-id","wrong-post","wrong-direction",
            "extra-space","duplicate","generic-twin","foreign-label","invented-movement","header-turn","header-seat",
            "queue-splice","second-heading","repeat-in-note","note-only","in-system","broken-menu","order-switch",
            "bad-source","no-source","source-too-late","wake-alias","late-wake","other-reception","unmarked-receiver",
            "receiver-index","receiver-too-early","outside-prompt","hash-change","wrong-receiver","call-gap","skip-invalid",
            "duplicate-sequence","action-collision","view-gap","reused-index","index-time","echo-time","index-phase",
            "pre-replaced","no-release","no-barrier","unbound-prompt","immediate","no-sidecar","stale-native",
            "wrong-ordinal","no-native","twins","unlinked","no-summary","counterfeit-gate","receipt-reuse","foreign-index"})Case(tag);
        Case("bound",true,pause:"existing-native");
        foreach(string mode in new[]{"bound","owner","legacy-boundary","received-last"})
            Case("bound",noPair:true,expectHistory:true,pause:mode);
        foreach(string mode in PausedExploreInjections)Case("bound",noPair:true,pause:mode);
        foreach(string tag in new[]{"no-queue","no-wake","notice-log","army-gone"})
            Case(tag,noPair:true,expectHistory:true,pause:"bound");
        foreach(string tag in new[]{"one-side","input-sample","no-barrier","unmarked-receiver","repeat-in-note","receipt-reuse",
            "invalid","wrong-id","stale-time","unlinked","unbound-prompt","no-source","no-passage","notice-old",
            "wrong-receiver","opening-owner","no-sidecar","signed-extra","body-hash","immediate","conflict","hash-change"})
            Case(tag,noPair:true,pause:"bound");
    }
}
