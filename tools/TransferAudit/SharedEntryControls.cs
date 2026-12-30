using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void SharedEntryControls(Action<bool,string> verify)
    {
        const string op="deploy_reserve",type="battle_tactical",name="battle_command";
        const string nativeOrder="OrderBattleUnitConfirmDeployment",phase="ContenderRound";
        const int viewer=2,t=7,r=8;
        static J D(object o)=>JsonSerializer.SerializeToElement(o);
        static string At(int i)=>new DateTimeOffset(2030,1,1,0,0,0,TimeSpan.Zero)
            .AddSeconds(i).ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'");
        static J Alter(J value,Action<JsonNode>? change){
            if(change==null)return value;
            var node=JsonNode.Parse(value.GetRawText())!;change(node);return Parse(node.ToJsonString());
        }
        static JsonNode Fight(JsonNode j)=>j["Military"]!["ActiveBattles"]![0]!;
        static JsonNode Queue(JsonNode j)=>Fight(j)["ViewerTurn"]!["OwnReserves"]![0]!;
        static JsonNode Unit(JsonNode j,int n)=>Fight(j)["Report"]!["Units"]![n]!;
        static JsonNode Sim(JsonNode j)=>j["Seats"]![0]!["Simulation"]!;
        static JsonNode Actual(JsonNode j)=>Sim(j)["Battles"]![0]!;
        static JsonNode Raw(JsonNode j,int n)=>Actual(j)["Units"]![n]!;
        TargetAssessment Case(int size=6,Action<JsonNode>? fromView=null,Action<JsonNode>? toView=null,
            Action<JsonNode>? fromRaw=null,Action<JsonNode>? toRaw=null,string? target=null,bool missing=false,
            Trial? pairedTrial=null)
        {
            int[] ids=Enumerable.Range(21,size).ToArray();
            var p=D(new{battleGuid="11",operation=op,battleUnitGuid="21",battleTurn="0",round="0",phase,
                from="10",tileIndex="-1",target=target??"reserve:"+string.Join(",",ids)});
            var args=D(new{action=op,battleId="11",battleUnitId="21"});
            var ticket=D(new{ActionId="test",ActionType=type,OrderType=nativeOrder,Succeeded=true,IsTimeout=false,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                FailureCode="",EngineFailureFlags=Array.Empty<int>()});
            J Index(bool post)=>D(new{Turn=t,Seat=viewer,ToolName=name,ActionType=type,ActionId="test",
                SandboxFrame=post?23:20,Stage=post?"post_settle":"pre_action",Seq=post?5:4});
            var trial=pairedTrial??new Trial(new TransitControl([],[]));
            (J view,SimulationWitness sample) Read(bool post){
                int frame=post?23:20;
                string State(int id)=>id!=21?"Reserve":post?"Deployed":"Deploying";
                var queued=ids.Skip(post?1:0).ToArray();
                var queue=new{Units=queued,Reorderable=queued,EntryAvailable=!post};
                var turn=new{EmpireIndex=viewer,BattleState=phase,OwnContenderVerified=true,PlayerControlEnabled=true,
                    ForceAIControl=false,AutoDeploy=false,OwnGroupRole="Defender",ViewerRole="Defender",
                    DeploymentReady=true,OwnConfirmationReady=true,CurrentTurn=0,VisibleArenaTiles=new[]{10},
                    BattleSightOnly=Array.Empty<int>(),OwnReserveQueuesComplete=true,
                    OwnReserves=queued.Length>0?new[]{queue}:Array.Empty<object>()};
                var rows=ids.Select(id=>new{EmpireIndex=viewer,BattleUnitGuid=id,UnitGuid=id+10,ArmyGuid=50,
                    Column=2,Row=1,TileIndex=10,BattleUnitState=State(id),IsDead=false,IsVisibleToViewer=true,
                    IsUndeployed=!post || id!=21,DefinitionName="LandUnit_1",HealthRatio=1,
                    ViewerTurn=new{OwnRoundActions=new{EnumType="BattleUnitAction",MaskHex="0x0",Names=Array.Empty<string>()}}});
                var badge=new{OwnBattleUnitGuid=21,EmpireIndex=viewer,State="Deployed",Column=2,Row=1,TileIndex=10,
                    IsDead=false,IsVisibleToViewer=true,OwnActionDoneInBattleFlags="HasNotPlayed"};
                var fight=new{BattleGuid=11,BattleState=phase,CurrentRound=0,MaximumRoundCount=5,IsFinished=false,
                    EmpirePlayingIndex=viewer,AttackerEmpireIndex=1,DefenderEmpireIndex=viewer,ArenaSize=15,ViewerTurn=turn,
                    Report=new{Available=true,SimulationBattleState=phase,RoundCount=0,OwnEndRoundCount=0,Units=rows},
                    BattleUnits=post?new[]{badge}:Array.Empty<object>()};
                var v=Alter(D(new{Meta=new{GameId="game",LoadId="load",BridgeVersion="v",EmpireGuid=80,
                    EmpireIndex=viewer,IsAlive=true,Turn=t,SandboxFrame=frame,WorldWidth=8,WorldHeight=6,
                    WorldWrap=true,SeatObservationSequence=post?15:13,CapturedAtUtc=At(post?9:4)},
                    Military=new{ActiveBattles=new[]{fight}},Economy=new{FixedPointScale=1000},
                    Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=10,Column=2,Row=1,VisibilityState="LiveVisible"}}},
                    UnavailableSections=Array.Empty<string>()}),post?toView:fromView);
                var flags=new{Viewer=viewer,Round=0,Battle=11,Unit=21,RoundMask=0,BattleMask=0};
                var actual=new{Id=11,State=phase,Role="Defender",Round=0,MaxRound=5,
                    Controls=new{Seat=viewer,Role="Defender",Turn=0,Automatic=false,Acting=true,Deployment=true,
                        Confirmation=true,EndRoundCount=0},
                    Units=ids.Select(id=>new{Id=id,Column=2,Row=1,State=State(id),UnitHealth=1000,Actions=post && id==21?flags:null})};
                var sim=new{Seat=viewer,Frame=frame+1,CommandReadback=1,BattleActionReadback=1,Battles=new[]{actual},
                    Armies=new[]{new{Id=50,Units=ids.Select(id=>id+10).ToArray()}}};
                var raw=Alter(D(new{Turn=t,Frame=frame,Game="game",Load="load",One=1000,Tiles=48,
                    Revision=0,DetailSchema=3,EconomicReadback=1,BilateralReadback=1,CommandReadback=1,BattleActionReadback=1,
                    BeganUtc=At(post?6:1),Utc=At(post?7:2),Seats=new[]{new{Seat=viewer,Simulation=sim}}}),post?toRaw:fromRaw);
                var row=raw.List("Seats").Single().P("Simulation");
                trial.revisions[(t,frame)]=[raw];
                return (v,new(t,viewer,frame,8,6,1000,row,Digest(row.GetRawText()),raw));
            }
            var a=Read(false);var b=Read(true);
            var w=new ActionWitness(t,viewer,pairedTrial==null?2:1,r,23,type,nativeOrder,p,args,a.view,b.view,"",null){Primary=ticket};
            Check Fact(string stage,string key,int frame)=>new(stage,t,viewer,r,frame,key,"Match","1","1");
            trial.checks.AddRange([Fact("ChosenTool",name,-1),Fact("ArgumentSchema",name,20),Fact("OrderBinding",name,-1)]);
            var rows=new List<Check>{Fact("OrderReceipt",type,-1),Fact("OrderReceipt",type+".Execution",23),
                Fact("ExecutionPair",type,23),Fact("ActionFrames",type,23)};
            foreach(string key in new[]{"Intent","OwnSide","Manual","PhaseBound","Unit","SameActor","Queue","Deployment"})
                if(!missing || key!="Queue")rows.Add(Fact("GameEffect",op+"."+key,23));
            return trial.ReserveAtEntry(w,a.sample,b.sample,Index(false),Index(true),rows.ToArray());
        }
        void Reject(string label,TargetAssessment x)=>verify(x.State!="Match","reserveHead.reject."+label);
        verify(Case(1) is {State:"Match",Evidence:"OwnReserveDeployedAtEntry"},"reserveHead.legacySingle");
        verify(Case() is {State:"Match",Evidence:"OwnReserveHeadDeployedAtSharedEntry"},"reserveHead.sixToFive");
        verify(Case(2).State=="Match","reserveHead.twoToOne");
        Reject("alias",Case(target:"reserve:021,22,23,24,25,26"));
        Reject("short",Case(target:"reserve:21"));
        Reject("notHead",Case(target:"reserve:22,21,23,24,25,26",fromView:j=>{
            Queue(j)["Units"]=JsonNode.Parse("[22,21,23,24,25,26]");
            Queue(j)["Reorderable"]=JsonNode.Parse("[22,21,23,24,25,26]");}));
        Reject("permuted",Case(toView:j=>{
            Queue(j)["Units"]=JsonNode.Parse("[23,22,24,25,26]");
            Queue(j)["Reorderable"]=JsonNode.Parse("[23,22,24,25,26]");}));
        Reject("stillAllowed",Case(toView:j=>Queue(j)["EntryAvailable"]=true));
        Reject("notAllowed",Case(fromView:j=>Queue(j)["EntryAvailable"]=false));
        Reject("incomplete",Case(fromView:j=>Fight(j)["ViewerTurn"]!["OwnReserveQueuesComplete"]=false));
        Reject("forgedSecond",Case(toView:j=>Fight(j)["ViewerTurn"]!["OwnReserves"]!.AsArray().Add(Queue(j).DeepClone())));
        Reject("notReorderable",Case(fromView:j=>Queue(j)["Reorderable"]!.AsArray().RemoveAt(2)));
        Reject("staleReserve",Case(toView:j=>Unit(j,1)["BattleUnitState"]="Deploying"));
        Reject("unknownPosition",Case(toView:j=>Unit(j,2).AsObject().Remove("TileIndex")));
        Reject("duplicateMember",Case(toView:j=>Unit(j,2)["UnitGuid"]=32));
        Reject("memberExchange",Case(toView:j=>{Unit(j,2)["UnitGuid"]=32;Unit(j,1)["UnitGuid"]=33;}));
        Reject("headStillHidden",Case(toView:j=>Unit(j,0)["IsUndeployed"]=true));
        Reject("secondArmy",Case(toView:j=>Unit(j,1)["ArmyGuid"]=51));
        Reject("memberGone",Case(toRaw:j=>Sim(j)["Armies"]![0]!["Units"]!.AsArray().RemoveAt(1)));
        Reject("missingOther",Case(toRaw:j=>Actual(j)["Units"]!.AsArray().RemoveAt(1)));
        Reject("changedHealth",Case(toRaw:j=>Raw(j,1)["UnitHealth"]=999,toView:j=>Unit(j,1)["HealthRatio"]=0.999m));
        Reject("otherRawState",Case(toRaw:j=>Raw(j,1)["State"]="Deploying"));
        Reject("wrongActive",Case(toRaw:j=>Raw(j,0)["Actions"]!["RoundMask"]=1));
        Reject("oldMarker",Case(fromView:j=>Fight(j)["BattleUnits"]!.AsArray().Add(JsonNode.Parse("{\"OwnBattleUnitGuid\":21}"))));
        Reject("fog",Case(fromView:j=>j["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"));
        Reject("clock",Case(toRaw:j=>j["BeganUtc"]=At(4)));
        Reject("revision",Case(toRaw:j=>j["Revision"]=1));
        Reject("facts",Case(missing:true));

        // Paired entries use deliberately non-sorted IDs. The helper creates this
        // action's two snapshots only. There is no synthetic previous deployment.
        static JsonNode Groups(JsonNode v)=>Fight(v)["ViewerTurn"]!["OwnReserves"]!;
        static JsonNode Side(JsonNode v)=>Groups(v).AsArray().Last()!;
        static void Flip(JsonNode v){
            var qs=Groups(v).AsArray();var next=qs[0]!;qs.RemoveAt(0);qs.Add(next);
        }
        TargetAssessment Two(bool one=false,Action<JsonNode>? pre=null,Action<JsonNode>? post=null,
            Action<JsonNode>? start=null,Action<JsonNode>? end=null,Action<JsonNode>? editRow=null,
            Action<JsonNode>? editTool=null,bool twice=false,string? target=null,bool missing=false)
        {
            int n=one?1:5;
            int[] extra=one?new[]{61,65,62,64,63}:new[]{61};
            int[] queue=extra.Skip(one?1:0).ToArray();
            string State(int id)=>id!=61?"Reserve":one?"Deployed":"Deploying";
            var args=D(new{action=op,battleId="11",battleUnitId="21"});
            var p=new{battleGuid="11",operation=op,battleUnitGuid="21",battleTurn="0",round="0",phase,from="10",
                tileIndex="-1",target=target??"reserve:"+string.Join(",",Enumerable.Range(21,n))};
            var row=Alter(D(new{ActionId="test",ToolCallId="test",ReceiptId="rec",Turn=t,EmpireIndex=viewer,
                Round=r,PhaseKind="Interactive",SubPhaseIndex=1,ActionType=type,OrderType=nativeOrder,Parameters=p,
                Outcome="Applied",Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>()}),editRow);
            var tool=Alter(D(new{ToolName=name,ToolCallId="test",ReceiptId="rec",Turn=t,EmpireIndex=viewer,
                Round=r,ProviderCallSequence=5,VerifiedActions=1,OrderRows=1,PendingVerification=false,Succeeded=true,
                ArgumentsJson=args.GetRawText(),Observation=new{GameId="game",LoadId="load",EmpireIndex=viewer,Turn=t,
                    InputFrame=20,ReturnedFrame=23,ActionIds=new[]{"test"},
                    Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
                Delivery=new{Schema=1,InputFrame=20,ReturnedFrame=23,InputObservation=13,ReturnedObservation=15,
                    InputCapturedAtUtc=At(4),ReturnedCapturedAtUtc=At(9)}}),editTool);
            void Player(JsonNode j,bool after){
                var b=Fight(j);var turn=b["ViewerTurn"]!;
                j["Meta"]!["BridgeVersion"]="0.6.20";turn["RequireManualBattles"]=true;
                turn["VisibleArenaTiles"]!.AsArray().Add(11);
                j["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                    TileIndex=11,Column=3,Row=1,VisibilityState="LiveVisible"}));
                Groups(j).AsArray().Add(JsonSerializer.SerializeToNode(new{Units=queue,Reorderable=queue,EntryAvailable=!one}));
                foreach(int id in extra){
                    var u=Unit(j,0).DeepClone();
                    u["ArmyGuid"]=51;u["BattleUnitGuid"]=id;u["UnitGuid"]=id+10;
                    u["Column"]=3;u["TileIndex"]=11;u["BattleUnitState"]=State(id);u["IsUndeployed"]=State(id)!="Deployed";
                    b["Report"]!["Units"]!.AsArray().Add(u);
                }
                // A separate own detachment has already been deployed off these entries.
                for(int i=0;i<4;i++){
                    var u=Unit(j,0).DeepClone();
                    u["ArmyGuid"]=52;u["BattleUnitGuid"]=81+i;u["UnitGuid"]=91+i;
                    u["Column"]=4+i;u["TileIndex"]=12+i;u["BattleUnitState"]="Deployed";u["IsUndeployed"]=false;
                    b["Report"]!["Units"]!.AsArray().Add(u);
                    b["BattleUnits"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{OwnBattleUnitGuid=81+i,
                        EmpireIndex=viewer,State="Deployed",Column=4+i,Row=1,TileIndex=12+i,IsDead=false,IsVisibleToViewer=true,
                        BattleSightOnly=false,CombatHealthRatio=1,OwnActionDoneInBattleFlags="HasNotPlayed"}));
                    turn["VisibleArenaTiles"]!.AsArray().Add(12+i);
                    j["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                        TileIndex=12+i,Column=4+i,Row=1,VisibilityState="LiveVisible"}));
                }
                var badges=b["BattleUnits"]!.AsArray();
                if(after){badges[0]!["CombatHealthRatio"]=1;badges[0]!["BattleSightOnly"]=false;}
                if(one)badges.Add(JsonSerializer.SerializeToNode(new{OwnBattleUnitGuid=61,EmpireIndex=viewer,
                    State="Deployed",Column=3,Row=1,TileIndex=11,IsDead=false,IsVisibleToViewer=true,BattleSightOnly=false,
                    CombatHealthRatio=1,OwnActionDoneInBattleFlags="HasNotPlayed"}));
                (after?post:pre)?.Invoke(j);
            }
            void Native(JsonNode j,bool after){
                var s=j["Seats"]![0]!;s["IsAlive"]=true;
                string mask=Convert.ToBase64String(new byte[]{0,252,0,0,0,0});
                s["ExploredMask"]=mask;s["VisibleMask"]=mask;
                Sim(j)["Armies"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Id=51,Units=extra.Select(x=>x+10)}));
                foreach(int id in extra){
                    var flags=new{Viewer=viewer,Round=0,Battle=11,Unit=id,RoundMask=0,BattleMask=0};
                    Actual(j)["Units"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Id=id,Column=3,Row=1,
                        State=State(id),UnitHealth=1000,Actions=State(id)=="Deployed"?flags:null}));
                }
                Sim(j)["Armies"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Id=52,Units=new[]{91,92,93,94}}));
                for(int i=0;i<4;i++)Actual(j)["Units"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                    Id=81+i,Column=4+i,Row=1,State="Deployed",UnitHealth=1000,
                    Actions=new{Viewer=viewer,Round=0,Battle=11,Unit=81+i,RoundMask=0,BattleMask=0}}));
                (after?end:start)?.Invoke(j);
            }
            return Case(n,j=>Player(j,false),j=>Player(j,true),j=>Native(j,false),j=>Native(j,true),target,missing,
                new Trial(new TransitControl(twice?new[]{row,row}:new[]{row},[tool])));
        }
        verify(Two() is {State:"Match",Evidence:"OwnReserveHeadDeployedWithOtherQueue"},"reservePair.head");
        verify(Two(true) is {State:"Match",Evidence:"OwnReserveSingleDeployedWithOtherQueue"},"reservePair.single");
        verify(Two(post:Flip).State=="Match" && Two(true,pre:Flip).State=="Match","reservePair.queueOrderNotIdentity");
        Reject("pair.wrongAction",Two(editTool:j=>j["Observation"]!["ActionIds"]![0]="other"));
        Reject("pair.wrongPhase",Two(editRow:j=>j["PhaseKind"]="WakeUp"));
        Reject("pair.wrongSeat",Two(editTool:j=>j["EmpireIndex"]=1));
        Reject("pair.receipt",Two(editTool:j=>j["ReceiptId"]="other"));
        Reject("pair.duplicate",Two(twice:true));
        Reject("pair.otherO",Two(true,editTool:j=>j["Delivery"]!["InputObservation"]=12));
        Reject("pair.otherUtc",Two(editTool:j=>j["Delivery"]!["ReturnedCapturedAtUtc"]=At(10)));
        Reject("pair.actualOrder",Two(editRow:j=>j["Parameters"]!["battleUnitGuid"]="61"));
        Reject("pair.moveEvent",Two(editRow:j=>j["ObservedBattleMove"]=new JsonObject()));
        Reject("pair.afterInput",Two(start:j=>j["Utc"]=At(5)));
        Reject("pair.overlap",Two(end:j=>j["BeganUtc"]=At(4)));
        Reject("pair.manual",Two(pre:j=>Fight(j)["ViewerTurn"]!["RequireManualBattles"]=false));
        Reject("pair.mask",Two(end:j=>j["Seats"]![0]!["VisibleMask"]=Convert.ToBase64String(new byte[]{0,4,0,0,0,0})));
        Reject("pair.fog",Two(true,post:j=>j["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged"));
        Reject("pair.battleSight",Two(pre:j=>Fight(j)["ViewerTurn"]!["BattleSightOnly"]!.AsArray().Add(11)));
        Reject("pair.unknown",Two(true,pre:j=>Side(j)["EntryAvailable"]=null));
        Reject("pair.forgedEntry",Two(true,post:j=>Side(j)["EntryAvailable"]=true));
        Reject("pair.stillAvailable",Two(post:j=>Queue(j)["EntryAvailable"]=true));
        Reject("pair.otherClosed",Two(post:j=>Side(j)["EntryAvailable"]=false));
        Reject("pair.order",Two(true,post:j=>{
            Side(j)["Units"]=JsonNode.Parse("[62,65,64,63]");Side(j)["Reorderable"]=Side(j)["Units"]!.DeepClone();}));
        Reject("pair.partial",Two(true,pre:j=>Side(j)["Reorderable"]!.AsArray().RemoveAt(1)));
        Reject("pair.duplicateQueue",Two(post:j=>Groups(j).AsArray().Add(Side(j).DeepClone())));
        Reject("pair.orphan",Two(post:j=>Groups(j).AsArray().RemoveAt(1)));
        Reject("pair.targetTail",Two(target:"reserve:21"));
        Reject("pair.otherTarget",Two(true,target:"reserve:65,62,64,63"));
        Reject("pair.actorTwice",Two(pre:j=>Side(j)["Units"]![0]=21));
        Reject("pair.crossArmy",Two(true,post:j=>Unit(j,1)["ArmyGuid"]=50));
        Reject("pair.duplicateMember",Two(true,post:j=>Unit(j,2)["UnitGuid"]=71));
        Reject("pair.alias",Two(true,post:j=>{Unit(j,2)["UnitGuid"]=72;Unit(j,3)["UnitGuid"]=75;}));
        Reject("pair.badRoster",Two(end:j=>Sim(j)["Armies"]![1]!["Units"]!.AsArray().Add(99)));
        Reject("pair.badgeMissing",Two(true,pre:j=>Fight(j)["BattleUnits"]!.AsArray().Clear()));
        Reject("pair.nativeMoved",Two(true,end:j=>Raw(j,1)["Column"]=2));
        Reject("pair.death",Two(true,post:j=>Unit(j,1)["IsDead"]=true));
        Reject("pair.amount",Two(true,end:j=>Raw(j,3)["UnitHealth"]=900));
        Reject("pair.unknownActions",Two(post:j=>Fight(j)["BattleUnits"]![0]!["OwnActionDoneInBattleFlags"]=null));
        Reject("pair.combat",Two(true,end:j=>Raw(j,1)["Actions"]!["RoundMask"]=2));
        Reject("pair.missingControls",Two(end:j=>Actual(j)["Controls"]!.AsObject().Remove("Acting")));
        Reject("pair.otherHistory",Two(end:j=>Raw(j,8)["Actions"]!["RoundMask"]=2));
        Reject("pair.blockedMember",Two(true,pre:j=>Unit(j,3)["BattleUnitState"]="Deploying"));
        Reject("pair.inTransitOnly",Two(post:j=>Unit(j,0)["BattleUnitState"]="Deploying"));
        Reject("pair.apparentRemoval",Two(end:j=>Raw(j,0)["State"]="Deploying"));
        Reject("pair.noQueueFact",Two(true,missing:true));
    }
}
