using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    internal static void CheckNewDeployment(Action<bool,string> check)
    {
        static J TestData(object o)=>JsonSerializer.SerializeToElement(o);
        static J Edit(J j,Action<JsonNode> edit){
            var x=JsonNode.Parse(j.GetRawText())!;edit(x);return TestData(x);
        }
        var p=TestData(new{battleGuid="45",battleUnitGuid="38",phase="Deployment",round="-1",battleTurn="0",operation="move_unit",
            from="15",tileIndex="16",target="open"});
        var arg=TestData(new{action="move_unit",battleId="45",battleUnitId="38",x=2,y=2});
        const string date="2001-02-03T00:00:00Z";
        J View(bool post,bool tactical){
            int pos=post?16:15;
            var scope=new{EmpireIndex=2,CurrentTurn=0,BattleState="Deployment",DeploymentReady=false,OwnGroupRole="Attacker",
                ViewerRole="Attacker",OwnContenderVerified=true,PlayerControlEnabled=true,AutoDeploy=false,ForceAIControl=false,
                VisibleArenaTiles=tactical?Array.Empty<int>():new[]{15,16},BattleSightOnly=tactical?new[]{15,16}:Array.Empty<int>(),
                ViewerDeploymentTiles=new[]{15,16}};
            var member=new{BattleUnitGuid=38,UnitGuid=81,ArmyGuid=88,EmpireIndex=2,TileIndex=pos,Column=pos%7,Row=2,
                DefinitionName="Fixture",IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,BattleUnitState="Deployed",ViewerTurn=new{}};
            var b=new{BattleGuid=45,CurrentRound=-1,AttackerEmpireIndex=2,DefenderEmpireIndex=1,IsFinished=false,
                ArenaSize=10,BattleState="Deployment",ViewerTurn=scope,Report=new{Available=true,RoundCount=-1,
                SimulationBattleState="Deployment",Units=new[]{member}},BattleUnits=tactical?Array.Empty<object>():new object[]{member}};
            return TestData(new{Meta=new{EmpireIndex=2,EmpireGuid=400,Turn=8,SandboxFrame=post?14:10,SeatObservationSequence=post?7:4,
                CapturedAtUtc=post?"2001-02-03T00:00:01Z":date,GameId="fixture",LoadId="scope",BridgeVersion="0.6.20",IsAlive=true,
                WorldWidth=7,WorldHeight=6,WorldWrap=false},UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredHexTiles=(tactical?Array.Empty<int>():new[]{15,16}).Select(i=>new{
                    TileIndex=i,Column=i%7,Row=i/7,VisibilityState="LiveVisible"})},Military=new{ActiveBattles=new[]{b}}});
        }
        var proof=TestData(new{ActionId="test",OrderType="OrderBattleMove",ActionType="battle_tactical",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,FailureCode="",EngineFailureFlags=Array.Empty<string>(),
            ObservedBattleMove=new{ActionId="test",OrderType="OrderBattleMove",OwnUnitGuid=81,DestinationTile=16,
                SelectionFrame=10,ObservedAtFrame=11,
                Selection=new{Viewer=2,Turn=8,BattleGuid=45,BattleTurn=0,Round=-1,Phase="Deployment",GameId="fixture",LoadId="scope",From=15,
                    To=16,Target="open",Unit=38,ReservePosition=0},
                Deployment=new{EventType="UnitTeleport",EmpireIndex=2,OwnGroupRole="Attacker",SelectionObservation=4,SelectionCapturedAtUtc=date}}});
        SimulationWitness Native(bool end){
            int f=end?14:10;int pos=end?16:15;
            var b=new{Id=45,State="Deployment",Round=-1,Role="Attacker",Controls=new{Seat=2,Turn=0,Role="Attacker",Automatic=false,Deployment=false},
                Units=new[]{new{Id=38,State="Deployed",Column=pos%7,Row=2}}};
            return new SimulationWitness(8,2,f,7,6,1000,TestData(new{Seat=2,Frame=f+1,CommandReadback=1,Battles=new[]{b}}),"fixture");
        }
        var left=Native(false);var right=Native(true);
        var trace=new Check("NativeMoveEvent",8,2,3,14,"move_unit.Attribution","Match","1","1");
        var w=new ActionWitness(8,2,0,3,14,"battle_tactical","OrderBattleMove",p,arg,View(false,false),View(true,false),"",null){Primary=proof};
        TargetAssessment Assess(ActionWitness a)=>AttributedMovement(a,left,right,new[]{trace});
        bool Ok(ActionWitness a)=>Assess(a).State=="Match";
        void Fail(string label,Action<JsonNode> change)=>check(!Ok(w with{Primary=Edit(proof,x=>change(x["ObservedBattleMove"]!))}),label);
        check(DeploymentEvent(w,proof) && Ok(w),"Placement");
        check(Ok(w with{Before=View(false,true),After=View(true,true)}),"TacticalOnly");
        var legacy=w with{Primary=Edit(proof,j=>j.AsObject().Remove("ObservedBattleMove"))};
        check(Assess(legacy) is {State:"ContextOnly",Evidence:"DeploymentPositionsNoAttributedEvent"},"SameFrameBorrow");
        check(!DeploymentEvent(w,legacy.Primary),"OrderLink");
        check(!Ok(w with{Order="OrderBattleEndDeployment"}),"OrderType");
        check(!Ok(w with{Seat=1}),"Viewer");
        check(!Ok(w with{T=7}),"Turn");
        check(!Ok(w with{Frame=11}),"Frame");
        check(!Ok(w with{Parameters=Edit(p,j=>j["phase"]="ContenderRound")}),"RegularRound");
        check(!Ok(w with{Parameters=Edit(p,j=>j["target"]="fort:1")}),"Fort");
        check(!Ok(w with{Parameters=Edit(p,j=>j["tileIndex"]="15")}),"SamePosition");
        check(!Ok(w with{Args=Edit(arg,j=>j["x"]=3)}),"TargetX");
        check(!Ok(w with{Args=Edit(arg,j=>j["battleUnitId"]="41")}),"UnitArgument");
        check(!Ok(w with{Primary=Edit(proof,j=>j["IsTimeout"]=true)}),"TimedOut");
        check(!Ok(w with{Primary=Edit(proof,j=>j["ObservedEndRound"]=new JsonObject())}),"Mixed");
        check(!Ok(w with{Primary=Edit(proof,j=>j["ActionId"]="else")}),"OtherTicket");
        Fail("OtherEventId",j=>j["ActionId"]="else");
        Fail("MissingStamp",j=>j.AsObject().Remove("Deployment"));
        Fail("WrongEvent",j=>j["Deployment"]!["EventType"]="UnitMove");
        Fail("WrongSide",j=>j["Deployment"]!["OwnGroupRole"]="Defender");
        Fail("OtherSeat",j=>j["Deployment"]!["EmpireIndex"]=1);
        Fail("NoSourceClock",j=>j["Deployment"]!["SelectionObservation"]=null);
        Fail("WrongSourceTime",j=>j["Deployment"]!["SelectionCapturedAtUtc"]="2001-02-03T00:00:00.500Z");
        Fail("TooEarly",j=>j["SelectionFrame"]=9);
        Fail("TooLate",j=>j["ObservedAtFrame"]=15);
        Fail("OldUnit",j=>j["OwnUnitGuid"]=17);
        Fail("Tag",j=>j["Selection"]!["Target"]="fort:1");
        Fail("MissingNegative",j=>j["Selection"]!.AsObject().Remove("Round"));
        Fail("RoundAsString",j=>j["Selection"]!["Round"]="-1");
        Fail("ClockDrift",j=>j["Selection"]!["BattleTurn"]=1);
        Fail("Via",j=>j["Selection"]!["PenultimateTileIndex"]=17);
        Fail("SelectionSeat",j=>j["Selection"]!["Viewer"]=3);
        Fail("AnotherLoad",j=>j["Selection"]!["LoadId"]="else");
        Fail("Target",j=>j["DestinationTile"]=15);
        Fail("Origin",j=>j["Selection"]!["From"]=16);

        void ViewFail(string label,Action<JsonNode> change)=>check(!Ok(w with{After=Edit(w.After,change)}),label);
        ViewFail("Ready",j=>j["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["DeploymentReady"]=true);
        ViewFail("NegativeRoundMissing",j=>j["Military"]!["ActiveBattles"]![0]!.AsObject().Remove("CurrentRound"));
        ViewFail("Visibility",j=>j["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged");
        ViewFail("CellCount",j=>j["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["ViewerDeploymentTiles"]!.AsArray().Add(16));
        ViewFail("AnotherUnit",j=>j["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![0]!["UnitGuid"]=99);
        ViewFail("SourceOnly",j=>j["Military"]!["ActiveBattles"]![0]!["Report"]!["Units"]![0]!["TileIndex"]=15);
        ViewFail("PostOrderPhase",j=>j["Military"]!["ActiveBattles"]![0]!["BattleState"]="ContenderRound");
        ViewFail("SameTime",j=>j["Meta"]!["CapturedAtUtc"]=date);
        ViewFail("BeforeOrder",j=>j["Meta"]!["SeatObservationSequence"]=4);
        ViewFail("Context",j=>j["Meta"]!["EmpireGuid"]=5000);
        check(AttributedMovement(w,left,right,Array.Empty<Check>()).State!="Match","NoEventCheck");
        check(AttributedMovement(w,left,right,new[]{trace,trace}).State!="Match","DuplicateCheck");
        check(AttributedMovement(w,left,right,new[]{trace,trace with{Status="Mismatch"}}).State!="Match","ContradictoryCheck");
        check(AttributedMovement(w,left,right,new[]{trace with{Frame=10}}).State!="Match","PeerFrame");
        void DirectFail(string label,Action<JsonNode> change)=>check(AttributedMovement(w,left,right with{Actual=Edit(right.Actual,change)},new[]{trace}).State!="Match",label);
        DirectFail("CommandVersion",x=>x["CommandReadback"]=0);
        DirectFail("OldSampler",x=>x["Battles"]![0]!.AsObject().Remove("Controls"));
        DirectFail("NativeReady",x=>x["Battles"]![0]!["Controls"]!["Deployment"]=true);
        DirectFail("NativeAutomatic",x=>x["Battles"]![0]!["Controls"]!["Automatic"]=true);
        DirectFail("NativeRole",x=>x["Battles"]![0]!["Controls"]!["Role"]="Defender");
        DirectFail("NativeTurn",x=>x["Battles"]![0]!["Controls"]!["Turn"]=1);
        DirectFail("NativeSeat",x=>x["Battles"]![0]!["Controls"]!["Seat"]=1);
        DirectFail("NativePhase",x=>x["Battles"]![0]!["State"]="ContenderRound");
        DirectFail("NativeNegative",x=>x["Battles"]![0]!.AsObject().Remove("Round"));
        DirectFail("NativeStationary",x=>x["Battles"]![0]!["Units"]![0]!["Column"]=1);
        DirectFail("NativeActor",x=>x["Battles"]![0]!["Units"]![0]!["Id"]=39);
        DirectFail("NativeClock",x=>x["Frame"]=14);
    }
}
