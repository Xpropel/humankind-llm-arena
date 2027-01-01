using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void BattleTicketControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        const string id="synthetic-call",receipt="00000000000000000000000000000001";
        const string early="2026-01-01T00:00:00Z",late="2026-01-01T00:00:02Z";
        const string point="\u0060battleId=\"91\"\u0060 @ (1,1)";
        const string state="State=\u0060ContenderRound\u0060, Attacker=E0 (You) vs Defender=E1 (Peer)";
        const string locked=", RetreatLocked=\u0060Invalid\u0060 (retreat not permitted in current battle state/role)";
        const string title=Notice+point+" ("+state+locked+") => Call \u0060battle_command(battleId=\"91\", action=\"attack_unit\" | \"end_round\")\u0060"+
            " Open view_panel(tab=\"military\", targetId=\"battle:91\") for visible terrain, own units and phase orders. Choose one operation, then refresh.";
        const string telemetry=Detail+point+" | "+state+", Round=\u00601/3\u0060, CanHumanInstantResolve=\u0060False\u0060"+
            ", VisibleUnits=[E0:Deployed@(3,4)], Report=(Rounds=1,MaxRoundPerTurn=3)";
        const string head=title+"\n"+telemetry+"\n\n";
        foreach(bool route in new[]{false,true})
        {
            string name=route?"army_upkeep":"attack",kind=route?"further_actions":"goto_and_create_battle";
            string native=route?"OrderFurtherActions":"OrderGoToAndCreateBattle";
            string vm=route?
                "The selected routes advanced or ended for 687. No end-turn order was submitted.\n"+
                "Own routes F259 -> F275 | armyId=687 (0,32) -> (69,26), destination (69,26). At destination, route ended.":
                "Approach queued for army 687. Combat has not been verified.\n"+
                "Own position F259 (0,32) -> F275 (72,31), ordered destination (69,26). Route active. Check the next battle alert before issuing another attack.";
            string core="SUCCESS: "+vm,body=head+core;
            var arg=route?D(new{op="continue_routes",armyIds="687"}):D(new{armyId="687",targetId="701",mode="move",maxTurns=3});
            var p=route?D(new{armyIds="687",origins="2432"}):D(new{attackerArmyGuid="687",targetGuid="701",maxTurns="3"});
            object Battle(int n)=>new{BattleGuid=n,IsFinished=false,BattleState="ContenderRound",BattleTileIndex=n==91?77:78,
                BattleColumn=n==91?1:2,BattleRow=1,AttackerEmpireIndex=0,DefenderEmpireIndex=1,EmpirePlayingIndex=0,CurrentRound=1,MaximumRoundCount=3,
                AttackerRetreatFailures="Invalid",CanHumanInstantResolve=false,Report=new{Available=true,RoundCount=1,MaximumRoundPerTurn=3},
                ViewerTurn=new{EmpireIndex=0,BattleState="ContenderRound",OwnContenderVerified=true,CanRetreatNow=false,
                    CurrentTurn=0,PlayerControlEnabled=true,RequireManualBattles=true,ForceAIControl=false}};
            J Page(bool post)=>D(new{Meta=new{GameId="g",LoadId="l",Turn=10,EmpireIndex=0,EmpireGuid=4,IsAlive=true,
                NumberOfMajorEmpires=4,SeatObservationSequence=post?12:11,SandboxFrame=post?275:259,
                CapturedAtUtc=post?late:early,WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20"},
                UnavailableSections=Array.Empty<string>(),Map=new{HexTilesIncluded=true,
                    ExploredHexTiles=new[]{new{TileIndex=2045,Column=69,Row=26,VisibilityState="LiveVisible",VisibleArmyGuid=701}}},
                Military=new{VisibleForeignArmies=new[]{new{ArmyGuid=701,OwnerEmpireIndex=1,TileIndex=2045,Column=69,Row=26}},
                    ActiveBattles=route?new[]{Battle(92),Battle(91)}:new[]{Battle(91)},
                    OwnArmies=new[]{new{ArmyGuid=687,OwnerEmpireIndex=0,TileIndex=post?(route?2045:2428):2432,
                        Column=post?(route?69:72):0,Row=post?(route?26:31):32,State="Idle",
                        GoToDestinationTileIndex=post!=route?2045:(int?)null,
                        OwnCondition=new{HasGoToAction=post!=route,CanFurtherGoToAction=!post,OwnRosterVerified=true,IsLockedByBattle=false},
                        UnitsTotalCount=1,Units=new[]{new{UnitGuid=688,MovementRatio=1,MovementRatioExact=1}}}}}});
            var order=D(new{Turn=10,EmpireIndex=0,Round=9,SubPhaseIndex=1,ActionType=kind,OrderType=native,
                ReceiptId=receipt,ToolCallId=id,ActionId=id,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),
                Outcome="Applied",OutcomeKind=1,Parameters=p,SubmittedTargetKind="Army",SubmittedTargetTile=2045,VerificationMessage=vm,
                EngagementReceipt="00000000000000000000000000000003",TimestampUtc="2026-01-01T00:00:04Z",SubPhase=1,PhaseKind="Interactive"});
            var execution=D(new{Turn=10,EmpireIndex=0,Round=9,SubPhaseIndex=1,SubPhase=1,PhaseKind="Interactive",ReceiptId=receipt,ToolCallId=id,
                Request=new{ExpectedTurn=10,Commands=new[]{new{ActionId=id,ActionType=kind,Parameters=p}}},
                Response=new{Turn=10,EmpireIndex=0,TotalCommands=1,Results=new[]{order}}});
            var tool=D(new{Turn=10,EmpireIndex=0,Round=9,ToolName=name,ToolCallId=id,ReceiptId=receipt,IsEndTurnGate=false,
                ProviderCallSequence=24,OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,ArgumentsJson=arg.GetRawText(),
                TimestampUtc="2026-01-01T00:00:05Z",
                Delivery=new{Schema=1,InputFrame=259,ReturnedFrame=275,InputObservation=11,ReturnedObservation=12,
                    InputCapturedAtUtc=early,ReturnedCapturedAtUtc=late,BodyChars=body.Length,BodySha256=Digest(body)},
                Observation=new{Turn=10,EmpireIndex=0,GameId="g",LoadId="l",ActionIds=new[]{id},InputFrame=259,ReturnedFrame=275,
                    Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
            J Call(bool next,J request)=>D(new{CallSequence=next?25:24,Turn=10,EmpireIndex=0,Round=next?10:9,CallIndexWithinTurn=next?10:9,
                TimestampUtc=next?"2026-01-01T00:00:08Z":early,TotalElapsedMs=1200,
                PhaseKind="Interactive",SubPhase=1,SubPhaseIndex=1,RequestedModel="test",ServedModel="test",ParseSucceeded=true,
                Succeeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,Attempts=1,
                ReturnedToolDigests=new[]{next?ToolDigest("next",name,"{}"):ToolDigest(id,name,arg.GetRawText())},
                ActiveTools=new[]{name},ActiveToolCount=1,RequestSha256=Digest(request.GetRawText())});
            var menu=new[]{new{type="function",function=new{name}}};
            var sent=D(new{tools=menu});var nextDoc=D(new{tools=menu,messages=new object[]{
                new{role="assistant",tool_calls=new[]{new{index=0,id,type="function",function=new{name,arguments=arg.GetRawText()}}}},
                new{role="tool",tool_call_id=id,content=body}}});
            J first=Call(false,sent),next=Call(true,nextDoc);
            bool Echo(J receiver,J doc,J ledger)=>BattleTicketEcho(first,receiver,[first,receiver],sent,doc,[ledger],ledger,body)
                is {Issued:24,Received:25,Immediate:true};
            var preIndex=D(new{TimestampUtc="2026-01-01T00:00:01Z",Stage="pre_action",SandboxFrame=259});
            var postIndex=D(new{TimestampUtc="2026-01-01T00:00:03Z",Stage="post_settle",SandboxFrame=275});
            Trial Audit(params J[] calls)=>new(new TransitControl([order],[tool]),calls,[preIndex,postIndex],"g","l");
            var audit=Audit(first,next);
            // Supply the raw synthetic execution, never a preselected verdict.
            audit.evidenceBySeat[(10,0)]=new[]{(row:execution,digest:Digest(execution.GetRawText()))}.ToLookup(x=>x.row.S("ReceiptId"));
            J primary=audit.NativeReceipt(order,0,1,275,tool);
            var w=new ActionWitness(10,0,1,9,275,kind,native,p,arg,Page(false),Page(true),body,null){Primary=primary};
            if(route)audit.CheckContinuation(w,tool);
            else audit.CheckBattleCreation(w,primary,order,tool);
            var facts=audit.checks.ToArray();
            bool Suffix(ActionWitness sample,J ledger)=>BattleTicketSuffix(sample,order,ledger,facts);
            string keyPrefix="317.alert-ticket."+name+".";
            check(Echo(next,nextDoc,tool) && Suffix(w,tool) && audit.executionVerified==1,keyPrefix+"ticket-and-echo");
            // Include the same order receipts and physical frame markers that
            // surround the page inspection in CompareActions. Keep the injected
            // native mismatches in the ledger, outside this local diagnostic.
            Check Written(string stage,string key,int frame)=>new(stage,10,0,9,frame,key,"Match","1","1");
            List<Check> all=[Written("OrderBinding",name,-1),Written("OrderReceipt",kind,-1)];
            int opening=all.Count;
            foreach(int i in Enumerable.Range(0,route?2:4794))
                all.Add(new(i<2?"EngineFrame":"NativeFacts",10,0,0,i%2==0?259:275,"Sample","Mismatch","1","0"));
            int resumed=all.Count;
            all.Add(Written("ActionFrames",kind,275));
            all.Add(facts[0]);
            all.Add(Written("OrderReceipt",kind+".Execution",275));
            all.AddRange(facts.Skip(1));
            var original=all.ToArray();
            Check[] Selected()=>BattleTicketActionChecks(all,1,opening,resumed);
            bool Archive(Check[] inputChecks)=>BattleTicketArchive(w,order,tool,inputChecks);
            check(!Archive(all.Skip(1).ToArray()) && Archive(Selected()) && all.SequenceEqual(original) &&
                Selected().Where(c=>c.Stage=="FeedbackFacts").SequenceEqual(facts.Where(c=>c.Stage=="FeedbackFacts")),
                keyPrefix+"projection-boundary");
            all[opening]=all[opening] with{Round=9};
            check(!Archive(Selected()),keyPrefix+"round-inside-projection");
            all[opening]=all[opening] with{Round=0,Stage="GameEffect"};
            check(!Archive(Selected()),keyPrefix+"action-inside-projection");
            all[opening]=original[opening];
            var isolated=Selected();
            check(Archive(BattleTicketActionChecks(isolated.ToList(),0,1,1)) &&
                !Archive(BattleTicketActionChecks(all,1,opening,resumed+1)) &&
                !Archive(isolated.Skip(1).ToArray()) && !Archive(isolated.Append(isolated[0]).ToArray()) &&
                !Archive(isolated.Select(c=>c.Stage=="ExecutionPair"?c with{Round=0}:c).ToArray()) &&
                !Archive(isolated.Select(c=>c.Stage=="GameEffect"?c with{Status="Mismatch"}:c).ToArray()) &&
                !Archive(isolated.Select(c=>c.Stage=="FeedbackFacts"?c with{Status="Match"}:c).ToArray()) &&
                all.SequenceEqual(original),keyPrefix+"preserve-action-evidence");
            if(route)
            {
                const string peer="synthetic-panel",peerName="view_panel",args="{\"tab\":\"military\"}";
                var rows=new[]{new{type="function",function=new{name}},new{type="function",function=new{name=peerName}}};
                var peerLedger=D(new{Turn=10,EmpireIndex=0,Round=9,ToolCallId=peer,ToolName=peerName,
                    ProviderCallSequence=24,ArgumentsJson=args,OrderRows=0});
                var outgoing=D(new{tools=rows});
                var incoming=D(new{tools=rows,messages=new object[]{
                    new{role="assistant",tool_calls=new[]{
                        new{index=0,id,type="function",function=new{name,arguments=arg.GetRawText()}},
                        new{index=1,id=peer,type="function",function=new{name=peerName,arguments=args}}}},
                    new{role="tool",tool_call_id=id,content=body},new{role="tool",tool_call_id=peer,content="Panel"}}});
                J BatchCall(bool second,J doc)=>edit(Call(second,doc),n=>{
                    n["ActiveToolCount"]=2;n["ActiveTools"]=JsonSerializer.SerializeToNode(new[]{name,peerName});
                    if(!second)n["ReturnedToolDigests"]=JsonSerializer.SerializeToNode(new[]{
                        ToolDigest(id,name,arg.GetRawText()),ToolDigest(peer,peerName,args)});
                });
                J sender=BatchCall(false,outgoing);
                bool Pair(J doc,J[] batch){
                    var receiver=BatchCall(true,doc);
                    return BattleTicketEcho(sender,receiver,[sender,receiver],outgoing,doc,batch,tool,body,80)
                        is {Immediate:true,Tools:2};
                }
                check(Pair(incoming,[tool,peerLedger]) && !Pair(incoming,[peerLedger,tool]) &&
                    !Pair(edit(incoming,n=>n["messages"]![1]!["content"]=body+"\n"),[tool,peerLedger]) &&
                    !Pair(edit(incoming,n=>n["messages"]![0]!["tool_calls"]![1]!["index"]=0),[tool,peerLedger]) &&
                    !Pair(edit(incoming,n=>n["messages"]![2]!["tool_call_id"]=id),[tool,peerLedger]) &&
                    !BattleTicketArchive(w,order,tool,isolated,true),keyPrefix+"first-of-two");
            }
            else
            {
                const string prev="Earlier response\n\n[T10 E0 turn response 9/80] 72 response(s) left including this one.";
                const string mounted="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060battle_command\u0060]";
                const string tick="\n\n[T10 E0 turn response 10/80] 71 response(s) left including this one.";
                const string retired=" Tactical instructions from frames before T10 E0 F275 have expired. Check current controls before acting.";
                const string footer=mounted+tick+retired+" Your observed decisions at frame 275: ActiveBattle 91.\n"+
                    "Manual input for E0 at T10 F275. Instant resolution and AI delegation are disabled.\n"+
                    "battleId=91, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:91\"). Use end_round to finish this phase.";
                bool Clock(string suffix,int limit=80,string prior=prev,Action<JsonNode>? change=null)
                {
                    var outgoing=D(new{tools=menu,messages=new[]{new{role="tool",tool_call_id="previous",content=prior}}});
                    var incoming=edit(nextDoc,n=>{
                        n["tools"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{type="function",function=new{name="battle_command"}}));
                        n["messages"]![1]!["content"]=body+suffix;
                    });
                    var sender=Call(false,outgoing);
                    var receiver=edit(Call(true,incoming),n=>{
                        n["ActiveToolCount"]=2;n["ActiveTools"]=JsonSerializer.SerializeToNode(new[]{name,"battle_command"});
                        n["DecisionView"]=JsonSerializer.SerializeToNode(new{Schema=1,Turn=10,Seat=0,Frame=275,SeatObservation=12,CapturedAtUtc=late});
                        change?.Invoke(n);
                    });
                    return BattleTicketEcho(sender,receiver,[sender,receiver],outgoing,incoming,[tool],tool,body,limit)
                        is {Immediate:true,Tools:1};
                }
                check(Clock(footer) && BattleTicketArchive(w,order,tool,isolated,true) &&
                    !Clock(footer,81) && !Clock(footer,prior:prev.Replace("72 response","71 response")) &&
                    !Clock(footer,change:n=>n["DecisionView"]!["SeatObservation"]=13) &&
                    !Clock(footer,change:n=>n["DecisionView"]!["Frame"]=274) &&
                    !Clock(footer,change:n=>n["DecisionView"]!["CapturedAtUtc"]=early) &&
                    !Clock(footer,change:n=>n["DecisionView"]!["Seat"]=1) &&
                    !Clock(footer,change:n=>n["DecisionView"]!["Turn"]=11),keyPrefix+"progress-clock");
                int mutated=0;
                foreach(string bad in new[]{footer+" ",footer+"\n",footer+body,footer+tick,footer.Replace(mounted,""),
                    footer.Replace(retired,""),footer.Replace("battle_command","siege_command"),footer.Replace("91","92"),
                    footer.Replace("275","276"),footer.Replace("T10","T11"),footer.Replace("E0","E1"),
                    footer.Replace("71 response","72 response"),footer.Replace("end_round","end_deployment"),
                    footer.Replace("ContenderRound","Deployment"),footer.Replace("\n","\r\n")})
                    check(!Clock(bad),keyPrefix+"progress-mutation."+(++mutated));
                bool Manual(Action<JsonNode> mutate)=>BattleTicketArchive(w with{After=edit(w.After,
                    n=>mutate(n["Military"]!["ActiveBattles"]![0]!))},order,tool,isolated,true);
                check(!Manual(b=>b["BattleGuid"]=92) && !Manual(b=>b["EmpirePlayingIndex"]=1) &&
                    !Manual(b=>b["DefenderEmpireIndex"]=0) && !Manual(b=>b["ViewerTurn"]!["PlayerControlEnabled"]=false) &&
                    !Manual(b=>b["ViewerTurn"]!["ForceAIControl"]=true) &&
                    !Manual(b=>b["ViewerTurn"]!["RequireManualBattles"]=false),keyPrefix+"progress-battle");
            }
            // These in-memory controls use the production checks separately.
            // No physical index proof or provider passage has been supplied.
            var relay=BattleTicketEcho(first,next,[first,next],sent,nextDoc,[tool],tool,body);
            check(relay!=null && audit.BusyPathClock(tool,order,preIndex,postIndex,relay) &&
                !audit.BusyPathClock(tool,order,preIndex,edit(postIndex,n=>n["TimestampUtc"]=late),relay) &&
                !Audit(first,edit(next,n=>n["TotalElapsedMs"]=3000)).BusyPathClock(tool,order,preIndex,postIndex,relay) &&
                !Audit(first).BusyPathClock(tool,order,preIndex,postIndex,relay),keyPrefix+"clock-boundaries");
            check(relay!=null && !BattleTicketArchive(w,order,tool,facts) &&
                !audit.BattleTicketPassage(relay.Issued,relay.Received) &&
                D(audit.ReceiptWindowReport()).P("BattleAlertTicketSuffix").ValueKind==JsonValueKind.Undefined &&
                audit.checks.SequenceEqual(facts),keyPrefix+"unpublished-without-archive-or-passage");
            check(!AlignExecution(order,edit(execution,n=>n["Response"]!["Results"]![0]!["VerificationMessage"]=vm+"x"),0,1,out _) &&
                BattleTicketEcho(first,next,[first],sent,nextDoc,[tool],tool,body)==null &&
                BattleTicketEcho(first,next,[first,next,next],sent,nextDoc,[tool],tool,body)==null,
                keyPrefix+"bad-execution-or-receiver");
            check(!Echo(edit(next,n=>n["EmpireIndex"]=1),nextDoc,tool) &&
                !Echo(edit(next,n=>n["Round"]=11),nextDoc,tool) &&
                !Echo(edit(next,n=>n["Attempts"]=2),nextDoc,tool) &&
                !Echo(next,edit(nextDoc,n=>n["messages"]![1]!["content"]=body+" "),tool) &&
                !Echo(next,edit(nextDoc,n=>n["messages"]![0]!["tool_calls"]![0]!["id"]="different"),tool) &&
                !Echo(next,nextDoc,edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest(core))),keyPrefix+"delivery");
            check(!Suffix(w with{Delivery="LastBatch"},tool) && !Suffix(w with{Primary=edit(order,n=>n["VerificationMessage"]=vm+"x")},tool) &&
                !Suffix(w,edit(tool,n=>n["Delivery"]!["ReturnedObservation"]=13)) &&
                !Suffix(w,edit(tool,n=>n["ReceiptId"]="00000000000000000000000000000002")) &&
                !Suffix(w with{Before=edit(w.Before,n=>n["Military"]!["ActiveBattles"]![route?1:0]!["ViewerTurn"]!["EmpireIndex"]=1)},tool) &&
                !Suffix(w with{After=edit(w.After,n=>n["Military"]!["OwnArmies"]![0]!["TileIndex"]=10)},tool) &&
                !BattleTicketSuffix(w,order,tool,facts.Skip(1).ToArray()),keyPrefix+"binding");
            bool Boundary(string firstLine,string secondLine)=>BattleTicketBoundary(w with{Body=firstLine+"\n"+secondLine+"\n\n"+core},core);
            int selected=route?1:0;
            var other=edit(w.Before,n=>{
                var b=n["Military"]!["ActiveBattles"]![selected]!;
                b["AttackerEmpireIndex"]=1;b["DefenderEmpireIndex"]=0;b["DefenderRetreatFailures"]="ArmyLocked";
                b["AttackerRetreatFailures"]="";b["Report"]!["RoundCount"]=2;
            });
            string defend=state.Replace("E0 (You) vs Defender=E1 (Peer)","E1 (Peer) vs Defender=E0 (You)");
            string asDefender=body.Replace(state,defend).Replace(locked,", RetreatLocked=\u0060ArmyLocked\u0060").Replace("Rounds=1","Rounds=2");
            check(BattleTicketBoundary(w with{Before=other,Body=asDefender},core) &&
                !BattleTicketBoundary(w with{Before=other,Body=asDefender.Replace("ArmyLocked","Invalid")},core) &&
                !BattleTicketBoundary(w with{Before=other,Body=asDefender.Replace("Rounds=2","Rounds=1")},core),
                keyPrefix+"viewer-flag-and-report-clock");
            check(!Boundary(title,telemetry+", Round=\u00602/3\u0060") &&
                !Boundary(title,telemetry+" Round=\u00602/3\u0060") &&
                !Boundary(title,telemetry+", Rounds=2") && !Boundary(title,telemetry[..^1]) &&
                !Boundary(title,telemetry.Replace("], Report=",", Report=")) &&
                !Boundary(title,telemetry+", CanHumanInstantResolve=\u0060True\u0060"),keyPrefix+"duplicate-rounds");
            check(!Boundary(title.Replace(locked,", RetreatLocked=\u0060Invalid"),telemetry) &&
                !Boundary(title.Replace(locked,", RetreatLocked=\u0060Invalid\u0060"),telemetry) &&
                !Boundary(title.Replace(locked,locked+locked),telemetry) &&
                !Boundary(title.Split(locked)[0]+", RetreatLocked=\u0060",telemetry) &&
                !Boundary(title.Replace("\"end_round\")\u0060","\"end_round\""),telemetry),keyPrefix+"unterminated-lock");
            check(!Boundary(title.Replace("(Peer)","(You)"),telemetry.Replace("(Peer)","(You)")) &&
                !Boundary(title.Replace("(You)","(Peer)"),telemetry.Replace("(You)","(Peer)")) &&
                !Boundary(title,telemetry.Replace("E1 (Peer)","E2 (Other)")),keyPrefix+"ambiguous-viewer");
            if(route){
                string Other(string text)=>text.Replace("91","92").Replace("(1,1)","(2,1)");
                check(Boundary(Other(title),Other(telemetry)) && !Boundary(title,Other(telemetry)) &&
                    !Boundary(Other(title),telemetry) && !Boundary(title.Replace("91","92"),telemetry.Replace("91","92")) &&
                    !Boundary(title,telemetry+"\n"+Other(title)+"\n"+Other(telemetry)),keyPrefix+"two-battles");
            }
            int scenario=0;
            foreach(string bad in new[]{body+" ",body+"\n",body+core,head+head+core,head+"\n"+core,
                body.Replace("\n","\r\n"),body.Replace("(1,1)","(2,1)"),body.Replace("Round=\u00601/3","Round=\u00602/3"),
                body.Replace("command(battleId=\"91\"","command(battleId=\"92\""),body.Replace("F275","F276")})
                check(!BattleTicketBoundary(w with{Body=bad},core),keyPrefix+"strict-boundary."+(++scenario));
        }
    }
}
