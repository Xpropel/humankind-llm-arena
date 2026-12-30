using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void StationaryImpactControls(Action<bool,string> verify)
    {
        const string kind="battle_tactical",start="ContenderRound",end="ContenderRoundAcknowledge";
        const string token="visible:1:Other_1",rule="NoTwoVisibleContactReadings";
        const int t=11,e=2,r=3;
        static J D(object x)=>JsonSerializer.SerializeToElement(x);
        static string At(int seconds)=>new DateTimeOffset(2031,1,2,0,0,0,TimeSpan.Zero)
            .AddSeconds(seconds).ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'");
        static J Edit(J input,Action<JsonNode>? change){
            if(change==null)return input;
            var tree=JsonNode.Parse(input.GetRawText())!;change(tree);return Parse(tree.ToJsonString());
        }
        static JsonNode Fight(JsonNode j)=>j["Military"]!["ActiveBattles"]![0]!;
        static JsonNode Entry(JsonNode j,int i)=>Fight(j)["Report"]!["Units"]![i]!;
        static JsonNode Badge(JsonNode j,int i)=>Fight(j)["BattleUnits"]![i]!;
        static JsonNode Seat(JsonNode j,int i)=>j["Seats"]![i]!;
        static JsonNode Group(JsonNode j,int i)=>Seat(j,i)["Simulation"]!["Battles"]![0]!;
        static JsonNode Hero(JsonNode j,int i)=>Group(j,i)["Units"]![0]!;
        static JsonNode Proof(JsonNode j)=>j["ObservedTargetImpact"]!;
        TargetAssessment? Case(bool moving=false,Action<JsonNode>? before=null,Action<JsonNode>? after=null,
            Action<JsonNode>? fromNative=null,Action<JsonNode>? toNative=null,Action<JsonNode>? proof=null,
            Action<JsonNode>? editTool=null,Action<JsonNode>? editOrder=null,bool omitEvent=false,bool duplicate=false)
        {
            int from=moving?10:11;string operation=moving?"move_attack":"attack_unit";
            string action=moving?"OrderBattleMoveAndAttack":"OrderBattleAttack";
            var p=D(new{battleGuid="50",battleUnitGuid="53",battleTurn="0",round="0",phase=start,
                operation,from=from.ToString(),tileIndex="12",target=token});
            var args=D(new{battleId="50",battleUnitId="53",action=operation,x=4,y=1});
            var selection=new{Viewer=e,Turn=t,BattleGuid=50,Unit=53,From=from,To=12,Target=token,BattleTurn=0,Round=0,
                GameId="game",LoadId="load",Phase=start,ReservePosition=0,PenultimateTileIndex=(int?)null};
            var effect=new{Selection=selection,ActionId="action",OrderType=action,ObservedAtFrame=11,SelectionFrame=10,
                OwnUnitGuid=63,AttackOrigin=11,PrimaryAttackDamage=0.182m,PriorAttackCount=0,PriorMoveAttackCount=0,OwnIsDead=false};
            var ticket=Edit(D(new{ActionId="action",ActionType=kind,OrderType=action,Succeeded=true,IsTimeout=false,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                FailureCode="",EngineFailureFlags=Array.Empty<string>(),ObservedTargetImpact=effect}),proof);
            var row=Edit(D(new{ActionId="action",ToolCallId="action",ReceiptId="r",Turn=t,EmpireIndex=e,Round=r,
                SubPhaseIndex=2,ActionType=kind,OrderType=action,Outcome="Applied",Parameters=p,Succeeded=true,IsTimeout=false,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",
                EngineFailureFlags=Array.Empty<string>(),ObservedTargetImpact=ticket.P("ObservedTargetImpact")}),editOrder);
            var tool=Edit(D(new{ToolName="battle_command",Turn=t,EmpireIndex=e,Round=r,ToolCallId="action",ReceiptId="r",
                ProviderCallSequence=4,OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,ArgumentsJson=args.GetRawText(),
                Observation=new{Turn=t,EmpireIndex=e,GameId="game",LoadId="load",InputFrame=10,ReturnedFrame=16,ActionIds=new[]{"action"},
                    Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
                Delivery=new{Schema=1,InputFrame=10,ReturnedFrame=16,InputObservation=6,ReturnedObservation=8,
                    InputCapturedAtUtc=At(3),ReturnedCapturedAtUtc=At(7)}}),editTool);
            var tr=new Trial(new TransitControl(duplicate?[row,row]:[row],[tool]));
            (J view,SimulationWitness sample) Read(bool returned)
            {
                int frame=returned?16:10,here=returned?11:from;
                string phase=returned?end:start;
                int life=returned?535:1000,foe=returned?818:1000;
                var mine=new{EmpireIndex=e,BattleUnitGuid=53,UnitGuid=63,ArmyGuid=73,DefinitionName="Own_1",IsDead=false,
                    IsVisibleToViewer=true,IsUndeployed=false,BattleUnitState="Deployed",TileIndex=here,Column=here%8,Row=1,
                    UnitsKilled=0,HealthRatio=life/1000m,ViewerTurn=new{AttackCount=!moving && returned?1:0,MoveAttackCount=moving && returned?1:0}};
                var target=new{EmpireIndex=1,BattleUnitGuid=0,UnitGuid=0,ArmyGuid=0,DefinitionName="Other_1",IsDead=false,
                    IsVisibleToViewer=true,IsUndeployed=false,BattleUnitState="Deployed",TileIndex=12,Column=4,Row=1,
                    HealthRatio=foe/1000m,VisibleGroupRole="Attacker"};
                var acting=new{EmpireIndex=e,OwnBattleUnitGuid=53,State="Deployed",IsVisibleToViewer=true,IsDead=false,
                    Column=here%8,Row=1,TileIndex=here,BattleSightOnly=false,CombatHealthRatio=life/1000m};
                var contact=new{EmpireIndex=1,DefinitionName="Other_1",State="Deployed",IsVisibleToViewer=true,IsDead=false,
                    Column=4,Row=1,TileIndex=12,BattleSightOnly=moving,CombatHealthRatio=foe/1000m};
                var battle=new{BattleGuid=50,BattleState=phase,CurrentRound=0,ArenaSize=12,IsFinished=false,
                    AttackerEmpireIndex=1,DefenderEmpireIndex=e,EmpirePlayingIndex=returned?-1:e,
                    ViewerTurn=new{EmpireIndex=e,OwnGroupRole="Defender",ViewerRole="Defender",OwnContenderVerified=true,
                        PlayerControlEnabled=true,ForceAIControl=false,AutoDeploy=false,RequireManualBattles=true,CurrentTurn=0,
                        BattleState=phase,VisibleArenaTiles=moving?new[]{10,11}:new[]{11,12},
                        BattleSightOnly=moving?new[]{12}:Array.Empty<int>()},
                    Report=new{SimulationBattleState=phase,RoundCount=0,OwnEndRoundCount=0,Available=true,Units=new object[]{mine,target}},
                    BattleUnits=new object[]{acting,contact}};
                var v=Edit(D(new{Meta=new{EmpireIndex=e,EmpireGuid=16,Turn=t,GameId="game",LoadId="load",SandboxFrame=frame,
                    CapturedAtUtc=At(returned?7:3),SeatObservationSequence=returned?8:6,WorldWidth=8,WorldHeight=6,
                    NumberOfMajorEmpires=4,BridgeVersion="0.6.20",IsAlive=true},Military=new{ActiveBattles=new[]{battle}},
                    Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{10,11,12}.Select(pos=>new{TileIndex=pos,Row=1,Column=pos%8,
                        VisibilityState=moving && pos==12?"Detected":"LiveVisible"})},UnavailableSections=Array.Empty<string>()}),
                    returned?after:before);
                var bits=new byte[6];bits[1]=(byte)(moving?12:24);
                object Native(bool own){
                    string role=own?"Defender":"Attacker";int seat=own?e:1;
                    var b=new{Id=50,Role=role,State=phase,Round=0,Controls=new{Seat=seat,Role=role,Turn=0,Automatic=false,
                        EndRoundCount=0,Acting=returned?(bool?)null:own},Units=new[]{new{Id=own?53:54,Column=own?here%8:4,
                            Row=1,State="Deployed",UnitHealth=own?life:foe}}};
                    return new{Seat=seat,IsAlive=true,VisibleMask=bits,ExploredMask=bits,
                        Simulation=new{Seat=seat,Frame=frame+1,CommandReadback=1,Battles=new[]{b}}};
                }
                var raw=Edit(D(new{Turn=t,Frame=frame,Game="game",Load="load",One=1000,Tiles=48,Process=1,Token="run",
                    Revision=0,DetailSchema=3,BeganUtc=At(returned?5:1),Utc=At(returned?6:2),Seats=new[]{Native(true),Native(false)}}),
                    returned?toNative:fromNative);
                tr.revisions[(t,frame)]=[raw];
                var sim=raw.List("Seats").First().P("Simulation");
                return(v,new(t,e,frame,8,6,1000,sim,Digest(sim.GetRawText()),raw));
            }
            var a=Read(false);var b=Read(true);
            var w=new ActionWitness(t,e,2,r,16,kind,action,p,args,a.view,b.view,"","NoFollowingRequest"){Primary=ticket};
            Check Fact(string stage,string key,int frame)=>new(stage,t,e,r,frame,key,"Match","1","1");
            var rows=new List<Check>{Fact("OrderReceipt",kind,-1),Fact("OrderReceipt",kind+".Execution",16),
                Fact("ExecutionPair",kind,16),Fact("ActionFrames",kind,16),new("FeedbackFacts",t,e,r,16,operation+".Message",
                    "NoFollowingRequest","","")};
            foreach(string key in new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent",
                "SingleReceipt","Selection","NativeEvent","Counts","Damage","OwnState","Origin"})
                if(!omitEvent || key!="NativeEvent")rows.Add(Fact("GameEffect",operation+"."+key,16));
            var original=new TargetAssessment("Unavailable",rule,new string('1',64),new string('2',64),
                a.sample.NativeSha256,b.sample.NativeSha256);
            var gap=ExplainTactical(true,rule,t,e,p,a.view,b.view,ticket,a.sample,b.sample);
            return tr.AcknowledgedImpact(w,row,tool,rows.ToArray(),original,gap,a.sample,b.sample);
        }

        void No(string tag,TargetAssessment? result)=>verify(result==null,"stillImpact.reject."+tag);
        verify(Case() is {State:"Match",Evidence:"VisibleStationaryImpactAtAcknowledgement",
            PeerBefore:{Length:64},PeerAfter:{Length:64}},"stillImpact.stationary");
        verify(Case(moving:true) is {State:"Match",Evidence:"VisibleMoveImpactAtAcknowledgement"},"stillImpact.movingControl");
        No("onlyHit",Case(omitEvent:true));
        No("duplicate",Case(duplicate:true));
        No("noImpact",Case(proof:j=>j["ObservedTargetImpact"]=null));
        No("ticket",Case(proof:j=>Proof(j)["ActionId"]="other"));
        No("wrongOperation",Case(proof:j=>Proof(j)["OrderType"]="OrderBattleMoveAndAttack"));
        No("amount",Case(proof:j=>Proof(j)["PrimaryAttackDamage"]=0.181m));
        No("noPositiveEvent",Case(proof:j=>Proof(j)["PrimaryAttackDamage"]=0));
        No("beforeSelection",Case(proof:j=>Proof(j)["ObservedAtFrame"]=10));
        No("afterObservation",Case(proof:j=>Proof(j)["ObservedAtFrame"]=17));
        No("dead",Case(proof:j=>Proof(j)["OwnIsDead"]=true));
        No("moved",Case(proof:j=>Proof(j)["AttackOrigin"]=10));
        No("via",Case(proof:j=>Proof(j)["Selection"]!["PenultimateTileIndex"]=11));
        No("mismatchedEvent",Case(editOrder:j=>Proof(j)["ObservedAtFrame"]=12));
        No("wrongRecipient",Case(editTool:j=>j["Observation"]!["EmpireIndex"]=1));
        No("overlap",Case(toNative:j=>j["BeganUtc"]=At(3)));
        No("sampleAfterView",Case(toNative:j=>j["Utc"]=At(8)));
        No("unknownActing",Case(toNative:j=>Group(j,0)["Controls"]!.AsObject().Remove("Acting")));
        No("otherPhase",Case(after:j=>Fight(j)["BattleState"]="Deployment"));
        No("roundChanged",Case(toNative:j=>Group(j,0)["Round"]=1));
        No("lostControl",Case(before:j=>Fight(j)["ViewerTurn"]!["ForceAIControl"]=true));
        No("priorCount",Case(proof:j=>Proof(j)["PriorAttackCount"]=-1));
        No("wrongEventKind",Case(after:j=>Entry(j,0)["ViewerTurn"]!["MoveAttackCount"]=1));
        No("lostCount",Case(after:j=>Entry(j,0)["ViewerTurn"]!.AsObject().Remove("AttackCount")));
        No("noVisibleTarget",Case(after:j=>Badge(j,1)["IsVisibleToViewer"]=false));
        No("ambiguousSight",Case(after:j=>Fight(j)["ViewerTurn"]!["BattleSightOnly"]!.AsArray().Add(12)));
        No("strategicOnly",Case(after:j=>Fight(j)["ViewerTurn"]!["VisibleArenaTiles"]!.AsArray().RemoveAt(1)));
        No("targetFog",Case(before:j=>j["Map"]!["ExploredHexTiles"]![2]!["VisibilityState"]="ExploredFogged"));
        No("originFog",Case(before:j=>j["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="Detected"));
        No("maskedOwnerId",Case(after:j=>Entry(j,1)["BattleUnitGuid"]=54));
        No("overlapAtOrigin",Case(after:j=>Fight(j)["BattleUnits"]!.AsArray().Add(Badge(j,0).DeepClone())));
        No("missingActor",Case(after:j=>Fight(j)["BattleUnits"]!.AsArray().RemoveAt(0)));
        No("visibleRatio",Case(after:j=>Badge(j,1)["CombatHealthRatio"]=0.819m));
        No("ownRatio",Case(after:j=>Badge(j,0)["CombatHealthRatio"]=0.534m));
        No("missingMask",Case(toNative:j=>Seat(j,0).AsObject().Remove("VisibleMask")));
        No("wrongMask",Case(toNative:j=>Seat(j,0)["ExploredMask"]=Convert.ToBase64String(new byte[6])));
        No("differentNative",Case(toNative:j=>Hero(j,1)["Id"]=55));
        No("differentTile",Case(toNative:j=>Hero(j,1)["Column"]=5));
        No("amountConflict",Case(toNative:j=>Hero(j,1)["UnitHealth"]=817));
        No("anotherTick",Case(toNative:j=>Seat(j,1)["Simulation"]!["Frame"]=18));
        No("ownerAbsent",Case(toNative:j=>j["Seats"]!.AsArray().RemoveAt(1)));
        No("otherOwner",Case(toNative:j=>Group(j,1)["Controls"]!["Seat"]=2));
        No("ownerAmbiguous",Case(toNative:j=>Group(j,1)["Units"]!.AsArray().Add(Hero(j,1).DeepClone())));
        No("movingLegacyScope",Case(moving:true,after:j=>Badge(j,1)["BattleSightOnly"]=false));

        // NoFollowingRequest is intentional here. This rule attests the visible
        // target, never delivery of an answer to a later prompt.
        TargetAssessment? Loss(bool moving=false,Action<JsonNode>? before=null,Action<JsonNode>? after=null,
            Action<JsonNode>? startRaw=null,Action<JsonNode>? endRaw=null,Action<JsonNode>? proof=null,
            Action<JsonNode>? order=null,Action<JsonNode>? tool=null,bool omit=false,bool duplicate=false)
        {
            void Native(JsonNode j,bool late){
                var ctl=Group(j,0)["Controls"]!;ctl["Confirmation"]=true;ctl["Deployment"]=true;
                var me=Hero(j,0);me["UnitHealth"]=late?0:535;
                if(late){
                    me["State"]="Dead";me["Actions"]=null;Hero(j,1)["UnitHealth"]=866;
                }
                (late?endRaw:startRaw)?.Invoke(j);
            }
            return Case(moving,
                before:j=>{Entry(j,0)["HealthRatio"]=0.535m;Badge(j,0)["CombatHealthRatio"]=0.535m;before?.Invoke(j);},
                after:j=>{
                    var me=Entry(j,0);me["IsDead"]=true;me["BattleUnitState"]="Dead";me["HealthRatio"]=0;
                    Entry(j,1)["HealthRatio"]=0.866m;Badge(j,1)["CombatHealthRatio"]=0.866m;
                    Fight(j)["BattleUnits"]!.AsArray().RemoveAt(0);after?.Invoke(j);},
                fromNative:j=>Native(j,false),toNative:j=>Native(j,true),
                proof:j=>{Proof(j)["OwnIsDead"]=true;Proof(j)["PrimaryAttackDamage"]=0.134m;proof?.Invoke(j);},
                editOrder:j=>{j["PhaseKind"]="WakeUp";order?.Invoke(j);},editTool:tool,omitEvent:omit,duplicate:duplicate);
        }
        verify(Loss() is {State:"Match",Evidence:"VisibleStationaryImpactAndOwnDeathAtAcknowledgement",
            PeerBefore:{Length:64},PeerAfter:{Length:64}},"stillImpact.loss.visibleIndependentPair");
        No("loss.move",Loss(moving:true));
        No("loss.otherPhase",Loss(order:j=>j["PhaseKind"]="Interactive"));
        No("loss.receipt",Loss(order:j=>j["ReceiptId"]="other"));
        No("loss.otherSeat",Loss(tool:j=>j["Observation"]!["EmpireIndex"]=1));
        No("loss.otherView",Loss(tool:j=>j["Delivery"]!["ReturnedObservation"]=9));
        No("loss.duplicate",Loss(duplicate:true));
        No("loss.noEventFact",Loss(omit:true));
        No("loss.healthOnly",Loss(proof:j=>j["ObservedTargetImpact"]=null));
        No("loss.deathMissing",Loss(proof:j=>Proof(j).AsObject().Remove("OwnIsDead")));
        No("loss.survived",Loss(proof:j=>Proof(j)["OwnIsDead"]=false));
        No("loss.action",Loss(proof:j=>Proof(j)["ActionId"]="another"));
        No("loss.selectionAfterInput",Loss(proof:j=>Proof(j)["SelectionFrame"]=11));
        No("loss.delta",Loss(proof:j=>Proof(j)["PrimaryAttackDamage"]=0.135m));
        No("loss.swapOrder",Loss(order:j=>Proof(j)["PrimaryAttackDamage"]=0.133m));
        No("loss.targetDeath",Loss(order:j=>j["ObservedTargetDeath"]=new JsonObject()));
        No("loss.actorAbsent",Loss(after:j=>Fight(j)["Report"]!["Units"]!.AsArray().RemoveAt(0)));
        No("loss.hidden",Loss(after:j=>Entry(j,0)["IsVisibleToViewer"]=false));
        No("loss.undeployed",Loss(after:j=>Entry(j,0)["IsUndeployed"]=true));
        No("loss.alive",Loss(after:j=>Entry(j,0)["IsDead"]=false));
        No("loss.zeroOnly",Loss(after:j=>Entry(j,0)["BattleUnitState"]="Deployed"));
        No("loss.fraction",Loss(after:j=>Entry(j,0)["HealthRatio"]=0.001m));
        No("loss.noAttack",Loss(after:j=>Entry(j,0)["ViewerTurn"]!["AttackCount"]=0));
        No("loss.extraMove",Loss(after:j=>Entry(j,0)["ViewerTurn"]!["MoveAttackCount"]=1));
        No("loss.changedArmy",Loss(after:j=>Entry(j,0)["ArmyGuid"]=74));
        No("loss.changedUnit",Loss(after:j=>Entry(j,0)["UnitGuid"]=64));
        No("loss.movedDead",Loss(after:j=>Entry(j,0)["TileIndex"]=10));
        No("loss.originOccupied",Loss(after:j=>Fight(j)["BattleUnits"]!.AsArray().Add(
            JsonSerializer.SerializeToNode(new{TileIndex=11,OwnBattleUnitGuid=92}))));
        No("loss.actorElsewhere",Loss(after:j=>Fight(j)["BattleUnits"]!.AsArray().Add(
            JsonSerializer.SerializeToNode(new{TileIndex=13,OwnBattleUnitGuid=53}))));
        No("loss.noBeforeBadge",Loss(before:j=>Fight(j)["BattleUnits"]!.AsArray().RemoveAt(0)));
        No("loss.rawMissing",Loss(endRaw:j=>Group(j,0)["Units"]!.AsArray().Clear()));
        No("loss.rawUnknown",Loss(endRaw:j=>Hero(j,0)["State"]="Unavailable"));
        No("loss.rawSurvives",Loss(endRaw:j=>Hero(j,0)["UnitHealth"]=1));
        No("loss.rawMoved",Loss(endRaw:j=>Hero(j,0)["Column"]=2));
        No("loss.rawId",Loss(endRaw:j=>Hero(j,0)["Id"]=93));
        No("loss.rawOmitted",Loss(endRaw:j=>Hero(j,0).AsObject().Remove("Actions")));
        No("loss.rawAction",Loss(endRaw:j=>Hero(j,0)["Actions"]=new JsonObject()));
        No("loss.rawOverlap",Loss(endRaw:j=>Group(j,0)["Units"]!.AsArray().Add(
            JsonSerializer.SerializeToNode(new{Id=92,Column=3,Row=1,State="Deployed",UnitHealth=500}))));
        No("loss.ended",Loss(endRaw:j=>Group(j,0)["Controls"]!["EndRoundCount"]=1));
        No("loss.lostDeployment",Loss(startRaw:j=>Group(j,0)["Controls"]!["Deployment"]=false));
        No("loss.clock",Loss(endRaw:j=>j["BeganUtc"]=At(3)));
        No("loss.targetOtherOwner",Loss(endRaw:j=>Seat(j,1)["Seat"]=0));
        No("loss.targetReplaced",Loss(endRaw:j=>Hero(j,1)["Id"]=94));
        No("loss.targetHp",Loss(endRaw:j=>Hero(j,1)["UnitHealth"]=865));
        No("loss.targetUnknown",Loss(after:j=>Badge(j,0)["IsVisibleToViewer"]=false));
        No("loss.originFog",Loss(after:j=>j["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged"));
        No("loss.targetFog",Loss(after:j=>j["Map"]!["ExploredHexTiles"]![2]!["VisibilityState"]="Detected"));
        No("loss.localSightOnly",Loss(after:j=>Fight(j)["ViewerTurn"]!["BattleSightOnly"]!.AsArray().Add(12)));
        No("loss.originMask",Loss(endRaw:j=>Seat(j,0)["VisibleMask"]=Convert.ToBase64String(new byte[]{0,16,0,0,0,0})));
        No("loss.targetMask",Loss(startRaw:j=>Seat(j,0)["ExploredMask"]=Convert.ToBase64String(new byte[]{0,8,0,0,0,0})));
    }
}
