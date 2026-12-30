using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Pure in-memory controls. Include beside the patched Trial, never invoke Run or open archives.
    static void ApproachConfirmationControls(Action<bool,string> check)
    {
        void Check(bool ok,string tag)=>check(ok,"ApproachControl."+tag);
        const string token="a123456789abcdef0123456789abcdef";
        const string other="b123456789abcdef0123456789abcdef";
        var sc=new ApproachScope(48,1,"game","load","75","v",8,8,1000,true);
        var pair=new ApproachPair("50","51",2,33,token);
        static J Make(object x)=>JsonSerializer.SerializeToElement(x);
        static J Edit(J x,Action<JsonNode> edit){
            var node=JsonNode.Parse(x.GetRawText())!;edit(node);return Parse(node.ToJsonString());
        }
        static string Time(int i,int s)=>new DateTimeOffset(2031,1,1,0,0,0,TimeSpan.Zero)
            .AddSeconds(i*10+s).ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'");
        (J view,J row) Sample(int i)
        {
            int tile=i==0?27:i==1?26:25;
            bool battle=i>=2,ready=i==3,go=i==1;
            int? target=go?33:null;
            var marks=new byte[8];foreach(int k in new[]{tile,33})marks[k/8]|=(byte)(1<<(k%8));
            var meta=new{Turn=48,EmpireIndex=1,EmpireGuid=75,GameId="game",LoadId="load",IsAlive=true,
                BridgeVersion="v",WorldWrap=true,WorldWidth=8,WorldHeight=8,SandboxFrame=10+i*3,
                SeatObservationSequence=i+5,NumberOfMajorEmpires=4,CapturedAtUtc=Time(i,5)};
            var actor=new{ArmyGuid=50,Column=tile%8,Row=tile/8,TileIndex=tile,OwnerEmpireIndex=1,
                IsLocked=battle,OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=battle,HasGoToAction=go},
                UnitsTotalCount=2,Units=new[]{new{UnitGuid=61},new{UnitGuid=62}},GoToDestinationTileIndex=target};
            var contact=new{ArmyGuid=51,Column=1,Row=4,TileIndex=33,OwnerEmpireIndex=2,IsInvisible=false};
            var unitRows=new[]{(50,61,81),(50,62,82),(70,63,83)}.Select(t=>new{ArmyGuid=t.Item1,UnitGuid=t.Item2,
                BattleUnitGuid=t.Item3,EmpireIndex=1,IsDead=false,IsVisibleToViewer=true,BattleUnitState="BeforeBattle"}).ToArray();
            var fight=new{BattleGuid=99,BattleTileIndex=tile,AttackerMainArmyGuid=50,DefenderMainArmyGuid=51,
                AttackerEmpireIndex=1,DefenderEmpireIndex=2,BattleState="Confirmation",CurrentRound=-1,
                IsFinished=false,IsAmbush=false,AttackerConfirmationReady=ready,OwnEngagementReceipt=token,
                ViewerTurn=new{EmpireIndex=1,OwnContenderVerified=true,BattleState="Confirmation",OwnGroupRole="Attacker",
                    ViewerRole="Attacker",CurrentTurn=0,PlayerControlEnabled=true,RequireManualBattles=true,AutoDeploy=false,
                    ForceAIControl=false,OwnConfirmationReady=ready},
                Report=new{Available=true,SimulationBattleState="Confirmation",RoundCount=-1,Units=unitRows}};
            var map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                new{TileIndex=tile,Column=tile%8,Row=tile/8,VisibilityState="LiveVisible",VisibleArmyGuid=go?0:50},
                new{TileIndex=33,Column=1,Row=4,VisibilityState="LiveVisible",VisibleArmyGuid=51}}};
            var view=Make(new{Meta=meta,Map=map,UnavailableSections=Array.Empty<string>(),Military=new{
                OwnArmies=new[]{actor},VisibleForeignArmies=new[]{contact},ActiveBattles=battle?new[]{fight}:Array.Empty<object>()}});
            var report=new{Id=99,Role="Attacker",Round=-1,State="Confirmation",Units=new[]{81,82,83}.Select(k=>new{Id=k,State="BeforeBattle"}),
                Controls=new{Seat=1,Role="Attacker",Turn=0,Automatic=false,Confirmation=ready}};
            var sim=new{Seat=1,Frame=11+i*3,CommandReadback=1,TravelReadback=1,
                Armies=new[]{new{Id=50,Column=tile%8,Row=tile/8,Units=new[]{61,62}}},
                Travel=new[]{new{Id=50,Viewer=1,Column=tile%8,Row=tile/8,Active=go,Destination=target,
                    Units=new[]{new{Id=61},new{Id=62}}}},Battles=battle?new[]{report}:Array.Empty<object>()};
            var row=Make(new{Game="game",Load="load",Turn=48,Frame=10+i*3,Revision=0,DetailSchema=3,One=1000,Tiles=64,
                BeganUtc=Time(i,2),Utc=Time(i,3),Seats=new[]{new{Seat=1,VisibleMask=marks,ExploredMask=marks,Simulation=sim}}});
            return(view,row);
        }
        var data=Enumerable.Range(0,4).Select(Sample).ToArray();
        ApproachPoint? Point(int i,Action<JsonNode>? player=null,Action<JsonNode>? source=null,J extra=default)
        {
            var (v,r)=data[i];
            if(player!=null)v=Edit(v,player);
            if(source!=null)r=Edit(r,source);
            var s=r.List("Seats").Single().P("Simulation");
            var w=new SimulationWitness(48,1,10+i*3,8,8,1000,s,Digest(s.GetRawText()),r);
            return ApproachAt(v,w,extra.Known()?new[]{r,extra}:new[]{r},sc,pair,i>=2?"99":"",i%2==1);
        }
        for(int i=0;i<4;i++)Check(Point(i)!=null,"point"+i);
        var left=new ApproachLeg(sc,pair,"",1,1,2,"a","r",Point(0)!,Point(1)!);
        var right=new ApproachLeg(sc,pair,"99",3,3,4,"b","s",Point(2)!,Point(3)!);
        Check(!left.End.Marker && right.Start.Marker && right.End.Marker,"absentOnlyDuringApproach");
        Check(right.Start.Members.Length==2 && right.Start.Participants.Length==3,"mainVsGroup");
        Check(Point(1,j=>j["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=50)!=null,"markerAlreadyVisible");
        static JsonNode Hero(JsonNode j)=>j["Military"]!["OwnArmies"]![0]!;
        static JsonNode Battle(JsonNode j)=>j["Military"]!["ActiveBattles"]![0]!;
        static JsonNode Person(JsonNode j)=>j["Seats"]![0]!;
        static JsonNode Sim(JsonNode j)=>Person(j)["Simulation"]!;
        static JsonNode Enemy(JsonNode j)=>j["Military"]!["VisibleForeignArmies"]![0]!;
        static JsonNode Hexes(JsonNode j)=>j["Map"]!["ExploredHexTiles"]!;
        void BadView(int i,string tag,Action<JsonNode> edit)=>Check(Point(i,edit)==null,tag);
        void BadSource(int i,string tag,Action<JsonNode> edit)=>Check(Point(i,source:edit)==null,tag);
        BadView(0,"staleMarker",j=>Hexes(j)[0]!["VisibleArmyGuid"]=0);
        BadView(1,"noMarkerField",j=>Hexes(j)[0]!.AsObject().Remove("VisibleArmyGuid"));
        BadView(1,"differentMarker",j=>Hexes(j)[0]!["VisibleArmyGuid"]=71);
        BadView(1,"markerElsewhere",j=>Hexes(j).AsArray().Add(JsonNode.Parse("{\"TileIndex\":27,\"VisibleArmyGuid\":50}")));
        BadView(2,"fog",j=>Hexes(j)[1]!["VisibilityState"]="ExploredFogged");
        BadView(3,"noTargetMarker",j=>Hexes(j)[1]!["VisibleArmyGuid"]=0);
        BadView(3,"actorNotVisible",j=>Hexes(j)[0]!["VisibilityState"]="Detected");
        BadView(1,"wrongPeer",j=>Enemy(j)["OwnerEmpireIndex"]=3);
        BadView(1,"selfPeer",j=>Enemy(j)["OwnerEmpireIndex"]=1);
        BadView(2,"otherTarget",j=>Enemy(j)["ArmyGuid"]=52);
        BadView(2,"invisibleContact",j=>Enemy(j)["IsInvisible"]=true);
        BadView(2,"duplicateContact",j=>j["Military"]!["VisibleForeignArmies"]!.AsArray().Add(Enemy(j).DeepClone()));
        BadView(3,"movedTarget",j=>Enemy(j)["TileIndex"]=34);
        BadView(2,"maskedBattleTarget",j=>Battle(j)["DefenderMainArmyGuid"]=0);
        BadView(2,"differentBattleTarget",j=>Battle(j)["DefenderMainArmyGuid"]=52);
        BadView(2,"maskedMain",j=>Battle(j)["AttackerMainArmyGuid"]=0);
        BadView(2,"otherToken",j=>Battle(j)["OwnEngagementReceipt"]=other);
        BadView(2,"otherBattle",j=>Battle(j)["BattleGuid"]=100);
        BadView(2,"staleBattleTile",j=>Battle(j)["BattleTileIndex"]=24);
        BadView(2,"actorUnverified",j=>Hero(j)["OwnCondition"]!["OwnRosterVerified"]=false);
        BadView(1,"falseLock",j=>Hero(j)["IsLocked"]=true);
        BadView(2,"missingLock",j=>Hero(j)["OwnCondition"]!["IsLockedByBattle"]=false);
        BadView(2,"orphan",j=>Hero(j)["Units"]![0]!["UnitGuid"]=64);
        BadView(2,"transfer",j=>Battle(j)["Report"]!["Units"]![0]!["ArmyGuid"]=70);
        BadView(3,"priorConsent",j=>Battle(j)["ViewerTurn"]!["OwnConfirmationReady"]=false);
        BadView(2,"alreadyConfirmed",j=>Battle(j)["AttackerConfirmationReady"]=true);
        BadView(2,"unboundBattle",j=>Battle(j)["ViewerTurn"]!["OwnContenderVerified"]=false);
        BadView(3,"notManual",j=>Battle(j)["ViewerTurn"]!["ForceAIControl"]=true);
        BadView(1,"missingPartition",j=>j["UnavailableSections"]!.AsArray().Add("Military"));
        BadView(1,"context",j=>j["Meta"]!["LoadId"]="fresh");
        BadView(2,"newSeat",j=>j["Meta"]!["EmpireIndex"]=2);
        BadView(2,"newEmpire",j=>j["Meta"]!["EmpireGuid"]=77);
        BadView(2,"invalidClock",j=>j["Meta"]!["CapturedAtUtc"]=null);
        BadSource(0,"noMask",j=>Person(j).AsObject().Remove("ExploredMask"));
        BadSource(1,"maskWrong",j=>Person(j)["VisibleMask"]=Convert.ToBase64String(new byte[8]));
        BadSource(2,"maskShort",j=>Person(j)["VisibleMask"]="AA==");
        BadSource(1,"duplicateMember",j=>Sim(j)["Travel"]![0]!["Units"]![0]!["Id"]=62);
        BadSource(1,"wrongDestination",j=>Sim(j)["Travel"]![0]!["Destination"]=32);
        BadSource(1,"wrongPosition",j=>Sim(j)["Armies"]![0]!["Column"]=1);
        BadSource(1,"noRoute",j=>Sim(j)["Travel"]![0]!["Active"]=false);
        BadSource(2,"hiddenControl",j=>Sim(j)["Battles"]![0]!["Controls"]!["Confirmation"]=null);
        BadSource(3,"foreignControl",j=>Sim(j)["Battles"]![0]!["Controls"]!["Seat"]=2);
        BadSource(3,"hiddenMember",j=>Sim(j)["Battles"]![0]!["Units"]![2]!["Id"]=84);
        BadSource(3,"laterRound",j=>Sim(j)["Battles"]![0]!["Round"]=0);
        BadSource(2,"wrongSeat",j=>Person(j)["Seat"]=2);
        BadSource(2,"wrongSimulationFrame",j=>Sim(j)["Frame"]=16);
        BadSource(3,"laterSample",j=>j["Utc"]=Time(3,6));
        BadSource(3,"clockReverse",j=>j["BeganUtc"]=Time(3,4));
        BadSource(3,"wrongRevision",j=>j["Revision"]=1);
        J OtherVersion(int start,int end)=>Edit(data[0].row,j=>{
            j["Revision"]=1;j["BeganUtc"]=Time(0,start);j["Utc"]=Time(0,end);});
        Check(Point(0,extra:OtherVersion(4,6))==null,"overlap");
        Check(Point(0,extra:OtherVersion(4,5))==null,"earlierRevisionCannotWin");
        Check(Point(0,extra:OtherVersion(6,7))!=null,"laterUnrelatedRevision");

        var q=new PendingFight(48,1,1,13,"50",2,token,"51");
        var b=new OwnFight(48,1,16,"99","50",2,token,"Confirmation",true,"51");
        var c=b with{Frame=19};
        FirstDefenderControls(check,left,q,data[2].view,data[2].row);
        LateApproachControls(check,left,right,q,b,c,data[2].view,data[2].row.List("Seats").Single().P("Simulation"));
        static J Submitted(ApproachLeg x)=>Make(new{Turn=48,EmpireIndex=1,SubPhaseIndex=1,x.Round,
            ActionId=x.Action,ReceiptId=x.Receipt,Outcome="Applied"});
        var orders=new[]{Submitted(left),Submitted(right)};
        bool Pair(ApproachLeg? from=null,ApproachLeg? to=null,PendingFight[]? receipts=null,OwnFight[]? battles=null,
            J[]? window=null)=>ApproachMatched(from??left,to??right,receipts??[q],battles??[b,c],window??orders);
        Check(Pair(),"unique");
        Check(Pair(from:left with{Receiver=0}),"observationIndependentOfDelivery");
        Check(!Pair(from:left with{End=left.End with{Site=27}}),"noMovement");
        Check(!Pair(to:right with{Scope=sc with{Turn=49}}),"turn");
        Check(!Pair(to:right with{Scope=sc with{Seat=2}}),"seat");
        Check(!Pair(to:right with{Scope=sc with{Load="other"}}),"load");
        Check(!Pair(to:right with{Scope=sc with{Game="other"}}),"game");
        Check(!Pair(to:right with{Scope=sc with{Empire="76"}}),"empire");
        Check(!Pair(to:right with{Pair=pair with{Token=other}}),"receipt");
        Check(!Pair(to:right with{Pair=pair with{Contact="52"}}),"contact");
        Check(!Pair(to:right with{Pair=pair with{Actor="53"}}),"actor");
        Check(!Pair(to:right with{Pair=pair with{Target=32}}),"targetTile");
        Check(!Pair(to:right with{Start=right.Start with{Captured=left.End.Captured}}),"capture");
        Check(!Pair(to:right with{Start=right.Start with{Began=left.End.Captured}}),"sampleOverlap");
        Check(!Pair(to:right with{Start=right.Start with{Frame=left.End.Frame}}),"sameFrame");
        Check(!Pair(to:right with{Start=right.Start with{Observation=left.End.Observation}}),"sameSeq");
        Check(!Pair(to:right with{End=right.End with{Marker=false}}),"noConfirmationMarker");
        Check(!Pair(to:right with{Start=right.Start with{Members=["61","63"]}}),"membershipChanged");
        Check(!Pair(to:right with{End=right.End with{Participants=["81/50/61","82/50/62"]}}),"unjoinedSupport");
        Check(!Pair(receipts:[]),"noPending");
        Check(!Pair(receipts:[q,q]),"reusedPending");
        Check(!Pair(receipts:[q with{Target="52"}]),"pendingTarget");
        Check(!Pair(battles:[b]),"missingLaterBoundView");
        Check(!Pair(battles:[b,c with{Target="0"}]),"maskedLaterTarget");
        Check(!Pair(battles:[b,c with{State="Deployment"}]),"phaseChanged");
        Check(!Pair(battles:[b,c with{Bound=false}]),"ambiguousContender");
        Check(!Pair(battles:[b,c,b with{Frame=14}]),"earlierObservation");
        Check(!Pair(battles:[b,c,b with{Frame=20,Target="52"}]),"contradiction");
        Check(!Pair(battles:[b,c,b with{Frame=20,Receipt=other}]),"twoReceipts");
        Check(!Pair(battles:[b,c,b with{Frame=20,Battle="100"}]),"twoBattles");
        Check(!Pair(battles:[b,c with{Seat=2}]),"foreignConfirmation");
        Check(!Pair(window:[..orders,Submitted(left with{Action="s",Receipt="t",Round=2})]),"intervening");
        Check(!Pair(window:[..orders,orders[0]]),"duplicateAction");

        static J Issued(ApproachLeg x)=>Make(new{Turn=48,EmpireIndex=1,ProviderCallSequence=x.Sequence,
            ToolCallId=x.Action,ReceiptId=x.Receipt,OrderRows=1,VerifiedActions=1,PendingVerification=false});
        var otherTool=Issued(left with{Sequence=2,Action="i",Receipt="o"});
        bool NoInterference(J item)=>ApproachNoInterference(left,right,[Issued(left),item,Issued(right)]);
        Check(!NoInterference(otherTool),"interleavedPost");
        Check(NoInterference(Edit(otherTool,j=>{j["OrderRows"]=0;j["VerifiedActions"]=0;})),"interleavedRead");
        Check(!NoInterference(Edit(otherTool,j=>{j["OrderRows"]=0;j["VerifiedActions"]=0;j["PendingVerification"]=true;})),"interleavedPending");
        Check(NoInterference(Edit(otherTool,j=>j["EmpireIndex"]=2)),"unrelatedSeat");

        ActionWitness Command(bool consent)
        {
            var a=consent?Make(new{battleId="99",action="confirm"}):
                Make(new{armyId="50",targetId="51",mode="move",maxTurns=2,acceptHostileAtDestination=true});
            var p=consent?Make(new{battleGuid="99"}):
                Make(new{attackerArmyGuid="50",targetGuid="51",maxTurns="2",acceptHostileAtDestination="true"});
            string kind=consent?"confirm_battle":"goto_and_create_battle",order=consent?"OrderBattleConfirmation":"OrderGoToAndCreateBattle";
            var ticket=Make(new{ActionType=kind,OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),
                OutcomeKind=1,SubmittedTargetTile=33,SubmittedTargetKind="Army",PathResultStatus="Success",EngagementReceipt=token});
            int i=consent?2:0;
            return new ActionWitness(48,1,1,i+1,13+i*3,kind,order,p,a,data[i].view,data[i+1].view,"",null){Primary=ticket};
        }
        var goOrder=Command(false);var confirmOrder=Command(true);
        var transit=new TargetAssessment("InTransit","ApproachRouteNoCombat");
        var consentResult=new TargetAssessment("Match","OwnBattleConfirmation");
        Check(ApproachOrder(goOrder,transit) is {} x && x.Pair==pair && x.Battle=="","boundGo");
        Check(ApproachOrder(confirmOrder,consentResult) is {} y && y.Pair==pair && y.Battle=="99","boundConsent");
        Check(ApproachOrder(goOrder,consentResult)==null,"transitNotSuccess");
        Check(ApproachOrder(confirmOrder,transit)==null,"consentNotTransit");
        Check(ApproachOrder(goOrder with{Args=Edit(goOrder.Args,j=>j["mode"]="direct")},transit)==null,"direct");
        Check(ApproachOrder(goOrder with{Args=Edit(goOrder.Args,j=>j["targetId"]="52")},transit)==null,"retarget");
        Check(ApproachOrder(goOrder with{Parameters=Edit(goOrder.Parameters,j=>j["maxTurns"]="3")},transit)==null,"limit");
        Check(ApproachOrder(goOrder with{Primary=Edit(goOrder.Primary,j=>j["SubmittedTargetTile"]=34)},transit)==null,"otherCell");
        Check(ApproachOrder(goOrder with{Primary=Edit(goOrder.Primary,j=>j["PathResultStatus"]=null)},transit)==null,"unknownPath");
        Check(ApproachOrder(goOrder with{Primary=Edit(goOrder.Primary,j=>j["OutcomeKind"]=2)},transit)==null,"pending");
        Check(ApproachOrder(confirmOrder with{Primary=Edit(confirmOrder.Primary,j=>j["IsTimeout"]=true)},consentResult)==null,"timeout");
        Check(ApproachOrder(confirmOrder with{Args=Edit(confirmOrder.Args,j=>j["action"]="retreat")},consentResult)==null,"withdrawal");
        Check(ApproachOrder(confirmOrder with{Args=Edit(confirmOrder.Args,j=>j["battleId"]="100")},consentResult)==null,"wrongBattle");

        // Simultaneous confirmation can advance into deployment before the return read.
        // A reserve can have an entry coordinate without occupying that cell.
        static JsonNode ReportUnit(JsonNode j,int at)=>Battle(j)["Report"]!["Units"]![at]!;
        static JsonNode WitnessBattle(JsonNode j)=>Sim(j)["Battles"]![0]!;
        static JsonNode RawUnit(JsonNode j,int at)=>WitnessBattle(j)["Units"]![at]!;
        static string StageName(bool returned,int slot)=>!returned?"BeforeBattle":slot==2?"Reserve":"Deployed";
        J EntryView(bool returned)=>Edit(data[returned?3:2].view,j=>{
            var fight=Battle(j);string phase=returned?"Deployment":"Confirmation";
            fight["MaximumRoundCount"]=15;fight["BattleState"]=phase;fight["DefenderConfirmationReady"]=null;
            fight["ViewerTurn"]!["BattleState"]=phase;fight["ViewerTurn"]!["DeploymentReady"]=false;
            fight["Report"]!["SimulationBattleState"]=phase;
            var placed=new JsonArray();
            for(int k=0;k<3;k++){
                var u=ReportUnit(j,k);u["HealthRatio"]=1;u["BattleUnitState"]=StageName(returned,k);
                u["IsUndeployed"]=!returned || k==2;
                u["Column"]=returned?2+k:-1;u["Row"]=returned?2:-1;u["TileIndex"]=returned?18+k:-1;
                if(returned && k!=2)placed.Add(JsonSerializer.SerializeToNode(new{EmpireIndex=1,OwnBattleUnitGuid=81+k,
                    Column=2+k,Row=2,TileIndex=18+k,State="Deployed",CombatHealthRatio=1}));
            }
            fight["BattleUnits"]=placed;
        });
        J EntryRow(bool returned)=>Edit(data[returned?3:2].row,j=>{
            var native=WitnessBattle(j);
            native["State"]=returned?"Deployment":"Confirmation";native["MaxRound"]=15;
            native["Controls"]!["EndRoundCount"]=0;native["Controls"]!["Deployment"]=false;
            for(int k=0;k<3;k++){
                var row=RawUnit(j,k);row["State"]=StageName(returned,k);row["UnitHealth"]=1000;
                row["Column"]=returned?2+k:-1;row["Row"]=returned?2:-1;
            }
        });
        static SimulationWitness EntrySample(J raw){
            var native=raw.List("Seats").Single().P("Simulation");
            return new(48,1,raw.I("Frame"),8,8,1000,native,Digest(native.GetRawText()),raw);
        }
        bool Transition(Action<JsonNode>? fromView=null,Action<JsonNode>? toView=null,
            Action<JsonNode>? fromRaw=null,Action<JsonNode>? toRaw=null,OwnFight[]? hits=null)
        {
            J prior=EntryView(false),next=EntryView(true),first=EntryRow(false),last=EntryRow(true);
            if(fromView!=null)prior=Edit(prior,fromView);
            if(toView!=null)next=Edit(next,toView);
            if(fromRaw!=null)first=Edit(first,fromRaw);
            if(toRaw!=null)last=Edit(last,toRaw);
            var initial=EntrySample(first);var settled=EntrySample(last);
            if(EnteredOwnDeployment(prior,next,initial,settled,sc,"99") is not {Deployed:2,Reserve:1} entry ||
               ApproachAt(prior,initial,[first],sc,pair,"99",false) is not {} start ||
               ApproachAt(next,settled,[last],sc,pair,"99",true,entry) is not {} finish ||
               !start.Participants.SequenceEqual(finish.Participants))return false;
            return Pair(to:right with{Start=start,End=finish,Entry=entry},battles:hits??[b,c with{State="Deployment"}]);
        }
        Check(Transition(),"enteredDeployment");
        Check(!Transition(hits:[b,c]),"entryMissingState");
        Check(!Transition(hits:[b,c with{State="Deployment",Target="0"}]),"entryLostTarget");
        Check(!Transition(fromView:j=>Battle(j)["BattleUnits"]=null),"entryUnknownEmpty");
        Check(!Transition(fromView:j=>ReportUnit(j,1)["IsUndeployed"]=false),"entryPriorDeployment");
        Check(!Transition(fromRaw:j=>RawUnit(j,1)["Row"]=2),"entryPriorLocation");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["State"]="Confirmation"),"entryStaleSimulation");
        Check(!Transition(toView:j=>Battle(j)["Report"]!["SimulationBattleState"]="Confirmation"),"entryStaleReport");
        Check(!Transition(toView:j=>Battle(j)["ViewerTurn"]!["BattleState"]="Confirmation"),"entryStaleActor");
        Check(!Transition(toView:j=>Battle(j)["ViewerTurn"]!["DeploymentReady"]=true),"entryPlayerFinished");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["Controls"]!["Deployment"]=true),"entryNativeFinished");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["Controls"]!["Confirmation"]=false),"entryNoConfirmation");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["Controls"]!["EndRoundCount"]=1),"entryPastRound");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["Round"]=0),"entryRound");
        Check(!Transition(toRaw:j=>WitnessBattle(j)["MaxRound"]=16),"entryDifferentLimit");
        Check(!Transition(toView:j=>Battle(j)["OwnEngagementReceipt"]=other),"entryWrongToken");
        Check(!Transition(toView:j=>ReportUnit(j,1)["UnitGuid"]=71),"entryChangedUnit");
        Check(!Transition(toView:j=>ReportUnit(j,2)["ArmyGuid"]=81),"entryChangedReserve");
        Check(!Transition(toView:j=>ReportUnit(j,2)["BattleUnitState"]="Deployed"),"entryPhantomUnit");
        Check(!Transition(toView:j=>ReportUnit(j,2)["IsUndeployed"]=false),"entryReserveDeployed");
        Check(!Transition(toView:j=>ReportUnit(j,2)["Column"]=-1),"entryReserveNotLocated");
        Check(!Transition(toView:j=>ReportUnit(j,1)["IsVisibleToViewer"]=false),"entryNotVisible");
        Check(!Transition(toRaw:j=>RawUnit(j,2)["UnitHealth"]=0),"entryDeadReserve");
        Check(!Transition(toRaw:j=>RawUnit(j,2)["Id"]=84),"entryWrongReserveId");
        Check(!Transition(toRaw:j=>RawUnit(j,2)["State"]="Deploying"),"entryReserveNotStationary");
        Check(!Transition(toRaw:j=>RawUnit(j,0)["Column"]=5),"entryWrongCell");
        Check(!Transition(toView:j=>Battle(j)["BattleUnits"]![0]!["TileIndex"]=0),"entryWrongGrid");
        Check(!Transition(toView:j=>Battle(j)["BattleUnits"]![0]!["CombatHealthRatio"]=null),"entryNoHealth");
        Check(!Transition(toView:j=>Battle(j)["BattleUnits"]![0]!["OwnBattleUnitGuid"]=83),"entryReserveOccupies");
        Check(!Transition(toView:j=>Battle(j)["BattleUnits"]!.AsArray().RemoveAt(1)),"entryMissingOccupant");
        Check(!Transition(toView:j=>{
            ReportUnit(j,1)["Column"]=2;ReportUnit(j,1)["TileIndex"]=18;
            var unit=Battle(j)["BattleUnits"]![1]!;unit["Column"]=2;unit["TileIndex"]=18;
        },toRaw:j=>RawUnit(j,1)["Column"]=2),"entryDuplicateCell");
        Check(!Transition(toView:j=>ReportUnit(j,2)["HealthRatio"]=0.9m,
            toRaw:j=>RawUnit(j,2)["UnitHealth"]=900),"entryHealthShift");
        Check(!Transition(toRaw:j=>j["Utc"]=Time(3,6)),"entryLate");
        Check(!Transition(toRaw:j=>Person(j)["VisibleMask"]=Convert.ToBase64String(new byte[8])),"entryFogged");
        Check(!Transition(toView:j=>j["Meta"]!["LoadId"]="rebound"),"entryRebound");
    }
}
