using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MajorFieldControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        void Check(bool ok,string s)=>verify(ok,"VisibleMajor."+s);
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        string At(int f,int offset=0)=>DateTimeOffset.UnixEpoch.AddSeconds(10*f+offset).ToString("O");
        const string kind="create_battle",native="OrderCreateBattle",token="11112222333344445555666677778888";
        const string id="field-order",receipt="55556666777788889999000011112222";
        const string menu="Options via \u0060battle_command(battleId=\"7642\", action=<confirm|retreat>)\u0060.";
        const string point="\u0060battleId=\"7642\"\u0060 @ (1,1)";
        const string role="State=\u0060Confirmation\u0060, Attacker=E1 (You) vs Defender=E2 (Example)";
        const string vm="Engagement verified for army 5001 in battleId=7642 (Confirmation). "+menu+
            "\n- **[NEW ACTIVE BATTLE ALERT]** "+point+" ("+role+"). "+menu;
        const string alert=Notice+point+" ("+role+") => Call \u0060battle_command(battleId=\"7642\", action=\"confirm\" | \"retreat\")\u0060";
        const string unit="Lancer(Str=30,HP=100%)";
        const string army="Army 5001(Str=60, 2u: "+unit+", "+unit+")";
        const string foe="Army 5002(Str=150, 5u: "+unit+", "+unit+", "+unit+", "+unit+", +1)";
        const string details=Detail+point+" | "+role+", Round=\u0060unknown/12\u0060, CanHumanInstantResolve=\u0060True\u0060 "+
            "(engine flag; disabled by manual-battles policy), YourConfirmReady=\u0060False\u0060, EngagedArmies=[Atk: "+
            army+" vs Def: "+foe+"], Report=(MaxRoundPerTurn=3,VisibleUnits=3/Kills=0,OwnSupports=0), "+
            "Reinforcements=(OwnVisible=1,CanJoin=0), BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)";
        const string race="  - Simultaneous-Turn Notice. Battle state may change before your command arrives. "+
            "If you receive \u0060BattleClosed\u0060, check your current military panel and any available report.";
        const string text="SUCCESS: "+vm+"\n"+alert+"\n"+details+"\n"+race;
        const string last="\n\n[T35 E1 turn response 10/80] 71 response(s) left including this one.";
        const string tail="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: "+
            "\u0060battle_command\u0060]\n\n[T35 E1 turn response 11/80] 70 response(s) left including this one."+
            " Your observed decisions at frame 54: ActiveBattle 7642.";
        int[] own=[201,202],other=[301,302,303,304,305];
        J View(bool after)
        {
            int f=after?54:51;
            var actors=new{ArmyGuid=5001,OwnerEmpireIndex=1,State="Idle",TileIndex=9,Column=1,Row=1,IsLocked=after,
                ViewerBattleSlot=after?0:(int?)null,IsAutoExplore=false,IsRetreating=false,GoToDestinationTileIndex=(int?)null,
                UnitsTotalCount=own.Length,CombatStrengthExact=60,
                OwnCondition=new{IsLockedByBattle=after,OwnRosterVerified=true,HasGoToAction=false},
                Units=own.Select(k=>new{UnitGuid=k,CombatStrengthExact=30,HealthRatio=1})};
            // Deliberately no foreign strategic member ids in the public view.
            var rivals=new{ArmyGuid=5002,OwnerEmpireIndex=2,TileIndex=17,Column=1,Row=2,IsInvisible=false,
                UnitsTotalCount=other.Length,CombatStrengthExact=150,Units=other.Select(_=>new{CombatStrengthExact=30,HealthRatio=1})};
            var battle=new{BattleGuid=7642,AttackerMainArmyGuid=5001,DefenderMainArmyGuid=5002,AttackerEmpireIndex=1,
                DefenderEmpireIndex=2,ViewerBattleSlot=0,OwnEngagementReceipt=token,IsAmbush=false,IsFinished=false,
                BattleState="Confirmation",BattleType="Normal",BattleTileIndex=9,BattleColumn=1,BattleRow=1,
                CurrentRound=-1,MaximumRoundCount=12,AttackerConfirmationReady=false,CanHumanInstantResolve=true,
                ViewerTurn=new{EmpireIndex=1,ViewerRole="Attacker",OwnGroupRole="Attacker",OwnContenderVerified=true,
                    BattleState="Confirmation",CurrentTurn=0,PlayerControlEnabled=true,RequireManualBattles=true,
                    CanConfirmNow=true,CanRetreatNow=true,DeploymentReady=false,ForceAIControl=false,AutoDeploy=false,OwnConfirmationReady=false},
                Report=new{Available=true,AttackerTileIndex=9,DefenderTileIndex=17,SimulationBattleState="Confirmation",
                    RoundCount=-1,MaximumRoundPerTurn=3,SupportRosterAvailable=true,SupportRosterComplete=true,
                    ExternalSupports=Array.Empty<object>(),Units=Enumerable.Range(0,3).Select(i=>new{
                        ArmyGuid=i<2?5001:5003,EmpireIndex=1,UnitGuid=201+i,BattleUnitGuid=801+i,IsVisibleToViewer=true,
                        IsDead=false,IsUndeployed=true,BattleUnitState="BeforeBattle",UnitsKilled=0})},
                Reinforcements=new[]{new{EmpireIndex=1,IsVisibleToViewer=true,CanJoin=false,OwnCandidate=false}}};
            return D(new{Meta=new{Turn=35,EmpireIndex=1,EmpireGuid=107,NumberOfMajorEmpires=4,
                GameId="Game",LoadId="Load",BridgeVersion="0.6.20",IsAlive=true,WorldWidth=8,WorldHeight=8,WorldWrap=true,
                SandboxFrame=f,SeatObservationSequence=after?18:17,CapturedAtUtc=At(f),
                MandatoryTurnBlockers=after?new object[]{new{Category="ActiveBattle",ReferenceId="7642"}}:Array.Empty<object>()},
                UnavailableSections=Array.Empty<object>(),EventsAndNotifications=new{RecentNotifications=Array.Empty<object>()},
                Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=2,OtherEmpireName="Example",IsFullyKnown=true,OtherIsAlive=true}}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                    new{TileIndex=9,Column=1,Row=1,VisibilityState="LiveVisible",VisibleArmyGuid=5001},
                    new{TileIndex=17,Column=1,Row=2,VisibilityState="LiveVisible",VisibleArmyGuid=5002}}},
                Military=new{OwnArmies=new[]{actors},VisibleForeignArmies=new[]{rivals},
                    ActiveBattles=after?new object[]{battle}:Array.Empty<object>()}});
        }
        var preView=View(false);var postView=View(true);
        var arg=D(new{armyId="5001",targetId="5002",mode="direct",useInstantResolve=false});
        var p=D(new{attackerArmyGuid="5001",targetGuid="5002",useInstantResolve="false"});
        var order=D(new{Turn=35,EmpireIndex=1,Round=10,SubPhaseIndex=1,ActionType=kind,OrderType=native,
            ReceiptId=receipt,ToolCallId=id,ActionId=id,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),
            Outcome="Applied",OutcomeKind=1,Parameters=p,EngagementReceipt=token,SubmittedTargetKind="Army",
            SubmittedTargetTile=17,SubmittedVisibleSettlement=(int?)null,VerificationMessage=vm});
        var w=new ActionWitness(35,1,1,10,54,kind,native,p,arg,preView,postView,text,null){Primary=order};
        J Tool(string body)=>D(new{Turn=35,EmpireIndex=1,Round=10,ToolName="attack",ToolCallId=id,ReceiptId=receipt,
            ProviderCallSequence=24,OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,ArgumentsJson=arg.GetRawText(),
            Delivery=new{Schema=1,InputFrame=51,ReturnedFrame=54,InputObservation=17,ReturnedObservation=18,
                InputCapturedAtUtc=At(51),ReturnedCapturedAtUtc=At(54),BodyChars=body.Length,BodySha256=Digest(body)},
            Observation=new{Turn=35,EmpireIndex=1,GameId="Game",LoadId="Load",ActionIds=new[]{id},InputFrame=51,ReturnedFrame=54,
                Input=new{UnavailableSections=Array.Empty<object>()},Returned=new{UnavailableSections=Array.Empty<object>()}}});
        var tool=Tool(text);
        SimulationWitness Sample(bool end,Action<JsonNode>? change=null)
        {
            int f=end?54:51;
            byte[] mask=[0,2,2,0,0,0,0,0];
            object Seat(bool peer)
            {
                int seat=peer?2:1,armyId=peer?5002:5001,cell=peer?17:9;
                var units=peer?other:own;
                string title=peer?"Defender":"Attacker";
                var battle=new{Id=7642,Role=title,State="Confirmation",Round=-1,MaxRound=12,
                    Controls=new{Seat=seat,Role=title,Turn=0,Automatic=false,Confirmation=false,Deployment=false},
                    Units=Enumerable.Range(peer?901:801,peer?6:3).Select(i=>new{Id=i,State="BeforeBattle"})};
                var sim=new{Seat=seat,Frame=f+1,CommandReadback=1,TravelReadback=1,
                    Armies=new[]{new{Id=armyId,State="Idle",Column=1,Row=cell/8,Units=units}},
                    Travel=new[]{new{Id=armyId,Viewer=seat,Column=1,Row=cell/8,Active=false,Destination=(int?)null,
                        Units=units.Select(i=>new{Id=i})}},Battles=end?new object[]{battle}:Array.Empty<object>()};
                return new{Seat=seat,VisibleMask=mask,ExploredMask=mask,Simulation=sim,OwnArmies=new[]{new{Id=armyId,
                    State="Idle",TileIndex=cell,IsLocked=end,Members=units.Select(i=>new{Id=i})}}};
            }
            var row=D(new{Game="Game",Load="Load",Turn=35,Frame=f,One=1000,Tiles=64,Revision=0,DetailSchema=3,
                BeganUtc=At(f,-2),Utc=At(f,-1),Seats=new[]{Seat(false),Seat(true)}});
            if(change!=null)row=edit(row,change);
            var s=row.List("Seats").First().P("Simulation");
            return new(35,1,f,8,8,1000,s,Digest(s.GetRawText()),row);
        }
        string[] old=["attack","view_panel"],current=["attack","view_panel","battle_command"];
        J Call(bool to)=>D(new{CallSequence=to?25:24,Turn=35,EmpireIndex=1,Round=to?11:10,CallIndexWithinTurn=to?11:10,
            PhaseKind="Interactive",SubPhase=1,SubPhaseIndex=1,RequestedModel="test",ServedModel="test",ParseSucceeded=true,
            Succeeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,
            ReturnedToolDigests=new[]{to?ToolDigest("other","view_panel","{}"):ToolDigest(id,"attack",arg.GetRawText())},
            ActiveTools=to?current:old,ActiveToolCount=to?current.Length:old.Length,RequestSha256=Digest(to?"two":"one")});
        object[] Menu(string[] names)=>names.Select(name=>(object)new{type="function",function=new{name}}).ToArray();
        var issued=Call(false);var received=Call(true);
        var sent=D(new{tools=Menu(old),messages=new[]{new{role="tool",tool_call_id="prior",content="synthetic"+last}}});
        J Next(string body=text,string suffix=tail)=>D(new{tools=Menu(current),messages=new object[]{
            new{role="assistant",tool_calls=new[]{new{id,type="function",function=new{name="attack",arguments=arg.GetRawText()}}}},
            new{role="tool",tool_call_id=id,name="attack",content=body+suffix}}});
        MajorEcho? Detect(J? next=null,J? source=null,J? target=null,J? prior=null,J? posted=null,J[]? stream=null,string body=text)
        {
            var x=source??issued;var y=target??received;var doc=next??Next();var z=posted??tool;
            return DetectMajorEcho(x,y,stream??[x,y],prior??sent,doc,[z],z,
                doc.List("messages").Where(q=>q.S("role")=="tool").ToArray(),body,80);
        }
        var a=Sample(false);var b=Sample(true);var d=ReadDirectField(w,true)!;
        var active=postView.P("Military").List("ActiveBattles").Single();
        Check(d is {Peer:2,Actor:"5001",Selected:"5002",Battle:"7642",Origin:9,Site:17,Members.Length:2,Participants.Length:3} &&
              ReadFieldStart(w)==null,"retained-only");
        Check(MajorFieldSamples(w,d,a,b,[a.Snapshot],[b.Snapshot])!=null,"two-independent-roles");
        MajorFieldTransitControls(verify,edit,w,order,tool,a,b,issued,received,sent,Next());
        Check(vm.Length==338 && vm.Split('\n').Select(x=>x.Length).SequenceEqual(new[]{139,198}) &&
            vm.Replace("@ (1,1)","@ (31,27)").Length==340 && tail.Length==245,"synthetic-coordinates");
        Check(MajorFieldReceipt(w,tool,d,active),"signed-template");
        MajorPrefixControls(verify,edit,w,order,tool,last,tail);
        Check(Detect() is {Battle:"7642",Echo:{Immediate:true,Issued:24,Received:25}},"typed-next");
        Check(!ExactOrderResult(issued,received,[issued,received],Next(),[tool],tool,
            [Next().List("messages").Last()],text),"generic-gate-unchanged");

        Trial Flow(bool delivered=true,bool duplicate=false,bool marker=true,J? observed=null,J? action=null,
            SimulationWitness? sample=null,string body=text,ActionWitness? variant=null,string? suffixOverride=null)
        {
            var t=observed??Tool(body);var row=action??order;var end=sample??b;
            var seen=(variant??w) with{Body=body,Delivery=delivered?null:"LastBatch"};
            var tr=new Trial(new JoinFixture(duplicate?[row,row]:[row]));
            if(delivered){
                var next=Next(body,suffixOverride??tail);
                tr.JoinReader(t,issued,received,[issued,received],[t],next);
                if(marker && Detect(next,posted:t,body:body) is {} link)tr.majorFieldEchoes[t]=link;
            }
            tr.RememberAttempt(row,t,1,0,1,body,seen.Delivery);
            tr.checks.AddRange([new("OrderReceipt",35,1,10,-1,kind,"Match","",""),
                new("ExecutionPair",35,1,10,54,kind,"Match","",""),new("ActionFrames",35,1,10,54,kind,"Match","",""),
                new("OrderReceipt",35,1,10,54,kind+".Execution","Match","","")]);
            var left=D(new{Sha256=Digest("pre"),SandboxFrame=51});var right=D(new{Sha256=Digest("post"),SandboxFrame=54});
            tr.directByView.Add(left.S("Sha256"),a);tr.directByView.Add(right.S("Sha256"),end);
            tr.revisions[(35,51)]=[a.Snapshot];tr.revisions[(35,54)]=[end.Snapshot];
            tr.CheckBattleCreation(seen,seen.Primary,row,t);
            var assessed=tr.RecordFieldOpening(row,t,seen,tr.DirectResult(seen,left,right,tr.checks.ToArray()));
            tr.RecordOutcome(row,t,0,0,seen.Delivery,body,assessed);
            return tr;
        }
        // A public counter can precede a complete attack acknowledgement. It is not a combat reward.
        const string score="- **Updated this turn** Fame=2160";
        const string leading=score+"\n\n", combined=leading+text;
        J Fame(J page)=>edit(page,n=>{
            n["Meta"]!["OwnFameExact"]=2160.0m;
            n["Meta"]!["OwnFame"]=2160;
        });
        var both=w with{Before=Fame(preView),After=Fame(postView),Body=combined};
        J NoticeTool(string value,string first=score)=>edit(Tool(value),n=>n["StateDiffSummary"]=first);
        var counterTool=NoticeTool(combined);
        bool CounterBody(ActionWitness witness,J item)=>MajorFieldReceipt(witness,item,d,active);
        Check(CounterBody(both,counterTool),"counter.signed");
        var bound=Flow(body:combined,observed:counterTool,variant:both);
        Check(bound.majorEvents.Single() is {Receiver:25,OwnerPair:true} &&
            bound.outcomes.Single() is {State:"Match",Returned:"Match",Receipt:"FullBody"} &&
            bound.directTargets.Single().Evidence.Evidence=="VisibleMajorFieldPairToConfirmation","counter.full-path");
        Check(!CounterBody(w with{Body=combined},counterTool) &&
            !CounterBody(both,Tool(combined)) && !CounterBody(both,NoticeTool(combined,score+" ")),"counter.unbound");
        Check(!CounterBody(both,NoticeTool(text)) &&
            !CounterBody(both,edit(counterTool,n=>n["Delivery"]!["BodyChars"]=text.Length)) &&
            !CounterBody(both,edit(counterTool,n=>n["Delivery"]!["BodySha256"]=Digest(text))),"counter.suffix-only");
        int badCounter=0;
        foreach(var body in new[]{leading+combined,score+"\n"+text,leading+"\n"+text,
            combined.Replace("2160","2161"),combined.Replace("2160","02160"),combined.Replace("2160","2160.0"),
            combined.Replace("Fame=","Fame=+"),combined.Replace("2160","2160, Money=10"),
            combined.Replace("Fame=","Fame gained="),combined.Replace("2160","2160\u200b"),
            combined.Replace("7642","7643"),leading+text.Replace("OwnVisible=1","OwnVisible=2"),
            leading+text.Replace("HP=100","HP=20"),combined+"\nVictory",leading+text.Replace("\n"+race,"")}){
            var forged=NoticeTool(body,body.Split('\n')[0]);
            Check(!CounterBody(both with{Body=body},forged),"counter.changed-"+(++badCounter));
        }
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Meta"]!["OwnFameExact"]=2161,n=>n["Meta"]!["OwnFame"]=2159,
            n=>n["Meta"]!["OwnFameExact"]=null,n=>n["Meta"]!["OwnFameExact"]="2160",
            n=>n["Meta"]!["OwnFame"]=null,n=>n["Meta"]!["OwnFameExact"]=2160.1m}){
            Check(!CounterBody(both with{Before=edit(both.Before,change)},counterTool) &&
                  !CounterBody(both with{After=edit(both.After,change)},counterTool),"counter.mirror-"+(++badCounter));
        }
        foreach(var miss in new[]{Flow(body:combined,observed:counterTool,variant:both,delivered:false),
            Flow(body:combined,observed:counterTool,variant:both,marker:false),
            Flow(body:combined,observed:NoticeTool(combined,score+"!"),variant:both)}){
            Check(miss.directTargets.Single().Evidence.State=="Match" && miss.outcomes.Single().Returned!="Match" &&
                  miss.majorEvents.Single().Receiver==null,"counter.separate-"+(++badCounter));
        }
        Check(Detect(Next(text,"\n"+score+tail),posted:tool,body:text)==null,"counter.signed-boundary");
        var changedBattle=Flow(body:combined,observed:counterTool,variant:both,suffixOverride:tail.Replace("7642","7643"));
        Check(changedBattle.majorEvents.Single().Receiver==null &&
              changedBattle.outcomes.Single().Returned!="Match" && changedBattle.directTargets.Single().Evidence.State=="Match",
              "counter.wrong-battle");
        var result=Flow();
        Check(result.outcomes.Single() is {State:"Match",Returned:"Match",Receipt:"FullBody"} &&
            result.directTargets.Single().Evidence is {State:"Match",Evidence:"VisibleMajorFieldPairToConfirmation",
                PeerBefore:{Length:64},PeerAfter:{Length:64}},"graded-separately");
        Check(result.majorEvents.Single() is {Receiver:25,OwnerPair:true} && result.fieldOpenings.Count==0 &&
            !D(result.MajorFieldReport()).GetRawText().Contains(token) &&
            !D(result.MajorFieldReport()).GetRawText().Contains("Example"),"private");
        int counter=0;
        foreach(var x in new[]{Flow(delivered:false),Flow(marker:false),Flow(body:text+"!")})
            Check(x.directTargets.Single().Evidence.State=="Match" && x.outcomes.Single().Returned!="Match" &&
                x.majorEvents.Single().Receiver==null,"receipt-not-native-"+(++counter));
        var noPeer=Flow(sample:Sample(true,n=>n["Seats"]!.AsArray().RemoveAt(1)));
        Check(noPeer.outcomes.Single().Returned=="Match" && noPeer.directTargets.Single().Evidence is
            {State:"Unavailable",Evidence:"NoBoundVisibleFieldPair",PeerBefore:null,PeerAfter:null},"owner-missing");
        foreach(var x in new[]{Flow(duplicate:true),Flow(action:edit(order,n=>n["SubmittedTargetTile"]=18)),
            Flow(observed:edit(tool,n=>n["Observation"]!["ActionIds"]![0]="another")),
            Flow(observed:edit(tool,n=>n["Delivery"]!["InputObservation"]=16)),
            Flow(action:edit(order,n=>n["EngagementReceipt"]="duplicate")),
            Flow(action:edit(order,n=>n["Parameters"]!["targetGuid"]="5003"))})
            Check(x.directTargets.Single().Evidence.State!="Match" && x.majorEvents.Count==0,"unbound-"+(++counter));
        JsonNode Active(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
        JsonNode Own(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
        JsonNode Peer(JsonNode n)=>n["Military"]!["VisibleForeignArmies"]![0]!;
        JsonNode Cell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![1]!;
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["Meta"]!["EmpireIndex"]=2,n=>n["Meta"]!["LoadId"]="other",n=>n["Meta"]!["Turn"]=36,
            n=>n["Meta"]!["SeatObservationSequence"]=17,n=>n["UnavailableSections"]!.AsArray().Add("Military"),
            n=>Cell(n)["VisibilityState"]="ExploredFogged",n=>Cell(n)["VisibleArmyGuid"]=0,
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0,
            n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(Peer(n).DeepClone()),
            n=>Peer(n)["OwnerEmpireIndex"]=3,n=>Peer(n)["ArmyGuid"]=6000,n=>Peer(n)["IsInvisible"]=true,
            n=>Own(n)["Units"]![1]!["UnitGuid"]=2020,n=>Own(n)["ViewerBattleSlot"]=null,n=>Own(n)["IsLocked"]=false,
            n=>Own(n)["OwnCondition"]!["HasGoToAction"]=true,n=>Own(n)["OwnCondition"]!["OwnRosterVerified"]=false,
            n=>Active(n)["DefenderMainArmyGuid"]=0,n=>Active(n)["DefenderMainArmyGuid"]=5003,
            n=>Active(n)["OwnEngagementReceipt"]="00000000000000000000000000000000",
            n=>Active(n)["BattleState"]="Deployment",n=>Active(n)["BattleType"]="Siege",n=>Active(n)["IsFinished"]=true,
            n=>Active(n)["IsAmbush"]=true,n=>Active(n)["Report"]!["DefenderTileIndex"]=-1,
            n=>Active(n)["Report"]!["Units"]![0]!["ArmyGuid"]=5003,n=>Active(n)["ViewerTurn"]!["ForceAIControl"]=true,
            n=>Active(n)["ViewerTurn"]!["OwnConfirmationReady"]=true,
            n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(Active(n).DeepClone())})
            Check(ReadDirectField(w with{After=edit(postView,mutate)},true)==null,"view-"+(++counter));
        Check(ReadDirectField(w with{Before=edit(preView,n=>Cell(n)["VisibilityState"]="ExploredFogged")},true)==null &&
            ReadDirectField(w with{Before=edit(preView,n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(new JsonObject()))},true)==null,
            "visible-and-new");
        Check(ReadDirectField(w with{Kind="goto_and_create_battle"},true)==null &&
            ReadDirectField(w with{Args=edit(arg,n=>n["useInstantResolve"]=true)},true)==null &&
            ReadDirectField(w with{Primary=edit(order,n=>n["PathResultStatus"]="Fail")},true)==null,"no-other-variant");

        JsonNode Native(JsonNode n,int seat=1)=>n["Seats"]![seat]!["Simulation"]!;
        JsonNode Battle(JsonNode n,int seat=1)=>Native(n,seat)["Battles"]![0]!;
        foreach(var mutate in new Action<JsonNode>[]{
            n=>n["Load"]="other",n=>n["Game"]="other",n=>n["Revision"]=1,n=>n["Frame"]=53,
            n=>n["BeganUtc"]=At(51),n=>n["Utc"]=At(54,1),n=>n["Seats"]![0]!["VisibleMask"]="AAAAAAAAAAA=",
            n=>n["Seats"]![1]!["Seat"]=3,n=>n["Seats"]!.AsArray().Add(n["Seats"]![1]!.DeepClone()),
            n=>Native(n)["Frame"]=54,n=>Native(n)["Armies"]![0]!["Column"]=2,
            n=>Native(n)["Travel"]![0]!["Active"]=true,n=>Native(n)["Travel"]![0]!["Units"]![0]!["Id"]=777,
            n=>Native(n)["Armies"]![0]!["Units"]![0]=711,n=>n["Seats"]![1]!["OwnArmies"]![0]!["IsLocked"]=false,
            n=>n["Seats"]![0]!["OwnArmies"]![0]!["IsLocked"]=false,
            n=>Battle(n)["Id"]=7643,n=>Battle(n)["Role"]="Attacker",n=>Battle(n)["State"]="Deployment",
            n=>Battle(n)["Round"]=0,n=>Battle(n)["MaxRound"]=11,n=>Battle(n)["Controls"]!["Automatic"]=true,
            n=>Battle(n)["Controls"]!["Confirmation"]=true,n=>Battle(n)["Controls"]!["Seat"]=1,
            n=>Battle(n)["Units"]![0]!["State"]="Deployed",n=>Battle(n,0)["Units"]![0]!["Id"]=910,
            n=>Native(n)["Battles"]!.AsArray().Add(Battle(n).DeepClone()),
            n=>Native(n,0)["Battles"]!.AsArray().Clear(),
            n=>{Native(n)["Armies"]![0]!["Units"]![0]=900;Native(n)["Travel"]![0]!["Units"]![0]!["Id"]=900;
                n["Seats"]![1]!["OwnArmies"]![0]!["Members"]![0]!["Id"]=900;}})
        {
            var bad=Sample(true,mutate);
            Check(MajorFieldSamples(w,d,a,bad,[a.Snapshot],[bad.Snapshot])==null,"native-"+(++counter));
        }
        Check(MajorFieldSamples(w,d,a,b,[a.Snapshot],[a.Snapshot])==null &&
            MajorFieldSamples(w,d,a,b with{NativeSha256=Digest("changed")},[a.Snapshot],[b.Snapshot])==null,"stamp");
        var noOwner=Sample(false,n=>n["Seats"]!.AsArray().RemoveAt(1));
        Check(MajorFieldSamples(w,d,noOwner,b,[noOwner.Snapshot],[b.Snapshot])==null,"no-first-owner");

        foreach(string value in new[]{text.Replace("7642","7600"),text.Replace("Defender=E2","Defender=E3"),
            text.Replace("Example","Changed"),text.Replace("Army 5002","Army 5003"),text.Replace("5u:","4u:"),
            text.Replace("YourConfirmReady=\u0060False","YourConfirmReady=\u0060True"),text.Replace("confirm|retreat","confirm"),
            text.Replace("Round=\u0060unknown/12","Round=\u00600/12"),text.Replace("HP=100","HP=20"),
            text.Replace("VisibleUnits=3","VisibleUnits=2"),text.Replace("OwnVisible=1","OwnVisible=0"),
            text.Replace("Simultaneous-Turn Notice","Victory"),text+"\nSUCCESS: Victory",text.Replace("\n","\r\n"),
            text.Replace("SUCCESS: "+vm+"\n",""),text.Replace("\n"+race,""),text.Replace(", +1)",")")})
            Check(!MajorFieldReceipt(w with{Body=value},Tool(value),d,active),"receipt-"+(++counter));
        Check(!MajorFieldReceipt(w,edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest("other")),d,active) &&
            !MajorFieldReceipt(w,edit(tool,n=>n["Delivery"]!["OrderText"]=new JsonObject()),d,active),"signed-only");
        foreach(var suffix in new[]{"",tail+tail,tail+"!",tail.Replace("7642","7654"),tail.Replace("54:","51:"),
            tail.Replace("11/80","12/80"),tail.Replace("70 response","69 response"),tail.Replace("command","preview"),
            tail.Replace("\n","\r\n"),tail+"\nSUCCESS: Attacker won"})
        {
            var weak=Detect(Next(suffix:suffix));
            Check(weak==null || weak.Battle!=d.Battle,"tail-"+(++counter));
        }
        var skipped=edit(received,n=>n["CallSequence"]=26);
        Check(Detect(target:skipped,stream:[issued,edit(received,n=>n["Succeeded"]=false),skipped])==null &&
            Detect(target:edit(received,n=>n["WireMatches"]=false))==null &&
            Detect(target:edit(received,n=>n["CallIndexWithinTurn"]=13))==null &&
            Detect(target:edit(received,n=>n["EmpireIndex"]=2))==null &&
            Detect(target:edit(received,n=>n["SubPhaseIndex"]=2))==null,"receiver");
        Check(Detect(next:edit(Next(),n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}"))==null &&
            Detect(next:edit(Next(),n=>n["messages"]![1]!["tool_call_id"]="copy"))==null &&
            Detect(prior:edit(sent,n=>n["messages"]![0]!["content"]="no clock"))==null &&
            Detect(target:edit(received,n=>n["ActiveToolCount"]=2))==null,"echo");
    }
}
