using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    internal static void CheckOwnDeploymentSwaps(Action<bool,string> check)
    {
        static J TestData(object o)=>JsonSerializer.SerializeToElement(o);
        static J Edit(J j,Action<JsonNode> edit){
            var x=JsonNode.Parse(j.GetRawText())!;edit(x);return TestData(x);
        }
        var p=TestData(new{battleGuid="45",battleUnitGuid="38",phase="Deployment",round="-1",battleTurn="0",operation="swap_units",
            from="15",tileIndex="16",target="own:39"});
        var arg=TestData(new{action="swap_units",battleId="45",battleUnitId="38",x=2,y=2});
        const string date="2001-02-03T00:00:00Z";
        J View(bool post,bool tactical){
            int pos=post?16:15;
            var scope=new{EmpireIndex=2,CurrentTurn=0,BattleState="Deployment",DeploymentReady=false,OwnGroupRole="Attacker",
                ViewerRole="Attacker",OwnContenderVerified=true,PlayerControlEnabled=true,AutoDeploy=false,ForceAIControl=false,
                VisibleArenaTiles=tactical?Array.Empty<int>():new[]{15,16},BattleSightOnly=tactical?new[]{15,16}:Array.Empty<int>(),
                ViewerDeploymentTiles=new[]{15,16}};
            object Member(int id,int tile)=>new{BattleUnitGuid=id,OwnBattleUnitGuid=id,UnitGuid=id+43,ArmyGuid=88,EmpireIndex=2,TileIndex=tile,Column=tile%7,Row=2,
                DefinitionName="Fixture",IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,BattleUnitState="Deployed",ViewerTurn=new{}};
            var members=new[]{Member(38,pos),Member(39,31-pos)};
            var b=new{BattleGuid=45,CurrentRound=-1,AttackerEmpireIndex=2,DefenderEmpireIndex=1,IsFinished=false,
                ArenaSize=10,BattleState="Deployment",ViewerTurn=scope,Report=new{Available=true,RoundCount=-1,
                SimulationBattleState="Deployment",Units=members},BattleUnits=members};
            return TestData(new{Meta=new{EmpireIndex=2,EmpireGuid=400,Turn=8,SandboxFrame=post?14:10,SeatObservationSequence=post?7:4,
                CapturedAtUtc=post?"2001-02-03T00:00:01Z":date,GameId="fixture",LoadId="scope",BridgeVersion="0.6.20",IsAlive=true,
                WorldWidth=7,WorldHeight=6,WorldWrap=false},UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredHexTiles=(tactical?Array.Empty<int>():new[]{15,16}).Select(i=>new{
                    TileIndex=i,Column=i%7,Row=i/7,VisibilityState="LiveVisible"})},Military=new{ActiveBattles=new[]{b}}});
        }
        var ticket=TestData(new{ActionId="test",OrderType="OrderBattleMoveSwap",ActionType="battle_tactical",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        SimulationWitness Native(bool end){
            int f=end?14:10,pos=end?16:15;
            object Unit(int id,int tile)=>new{Id=id,State="Deployed",Column=tile%7,Row=tile/7};
            var b=new{Id=45,State="Deployment",Round=-1,Role="Attacker",Controls=new{Seat=2,Turn=0,Role="Attacker",Automatic=false,Deployment=false},
                Units=new[]{Unit(38,pos),Unit(39,31-pos)}};
            return new SimulationWitness(8,2,f,7,6,1000,TestData(new{Seat=2,Frame=f+1,CommandReadback=1,Battles=new[]{b}}),"fixture");
        }
        var row=new ActionWitness(8,2,0,3,14,"battle_tactical","OrderBattleMoveSwap",p,arg,View(false,false),View(true,false),"",null){Primary=ticket};
        var gates=new[]{"Intent","OwnSide","Manual","PhaseBound","TwoOwnPositions"}.Select(k=>
            new Check("GameEffect",8,2,3,14,"swap_units."+k,"Match","1","1")).ToArray();
        var left=Native(false);var right=Native(true);
        TargetAssessment Assess(ActionWitness w)=>DeploymentSwapTarget(w,left,right,gates);
        var observed=VerifiedDeploymentSwap(row,ticket);
        check(observed!=null && observed.Partner=="39" && observed.Actor=="38" &&
            Assess(row) is {State:"ContextOnly",Evidence:"DeploymentSwapPositionsNoAttributedEvent"},"SwapEndpointContext");
        if(observed==null)return;
        check(Assess(row with{Before=View(false,true),After=View(true,true)}).State=="ContextOnly","SwapSightOnly");
        string old=observed.Text(false),both=observed.Text(true);
        check(DeploymentSwapBody(observed,old)=="SelectedOnly" && DeploymentSwapBody(observed,both)=="Both","SwapBodyModes");
        check(DeploymentSwapBody(observed,"")=="Missing" && DeploymentSwapBody(null,old)=="Unavailable","SwapNoClaim");
        foreach(var fake in new[]{old+old,old+both,both+"x",both.Replace("=39 ","=38 "),old.Replace("F10","F12"),
            both.Replace("(2,2) -> (1,2)","(1,2) -> (2,2)"),old.Replace("swap_units","deploy_unit"),old.Replace("=38 ","=39 ")}){
            check(DeploymentSwapBody(observed,fake)=="Mismatch","SwapChangedFeedback");
        }
        void Invalid(ActionWitness w,string label)=>check(VerifiedDeploymentSwap(w,w.Primary)==null && Assess(w).State=="Unavailable","Swap_"+label);
        void BadView(Action<JsonNode> alter,string label,bool before=false)=>Invalid(
            before?row with{Before=Edit(row.Before,alter)}:row with{After=Edit(row.After,alter)},label);
        void Receipt(Action<JsonNode> alter,string label)=>Invalid(row with{Primary=Edit(row.Primary,alter)},label);
        void Param(string key,string val)=>Invalid(row with{Parameters=Edit(p,x=>x[key]=val)},"P_"+key);
        void Arg(string key,string val)=>Invalid(row with{Args=Edit(arg,x=>x[key]=val)},"A_"+key);
        JsonNode Battle(JsonNode j)=>j["Military"]!["ActiveBattles"]![0]!;
        JsonNode Group(JsonNode j)=>Battle(j)["ViewerTurn"]!;
        JsonNode List(JsonNode j)=>Battle(j)["Report"]!["Units"]!;
        JsonNode Partner(JsonNode j)=>List(j)[1]!;
        JsonNode Active(JsonNode j)=>Battle(j)["BattleUnits"]![1]!;
        J Fog(bool after,params int[] hidden)=>Edit(View(after,false),j=>{
            Group(j)["VisibleArenaTiles"]=JsonSerializer.SerializeToNode(new[]{15,16}.Except(hidden).ToArray());
            Group(j)["BattleSightOnly"]=JsonSerializer.SerializeToNode(hidden);
            var active=Battle(j)["BattleUnits"]!.AsArray();
            foreach(var u in active.ToArray())if(hidden.Contains(u!["TileIndex"]!.GetValue<int>()))active.Remove(u);
            foreach(var world in j["Map"]!["ExploredHexTiles"]!.AsArray()){
                int cell=world!["TileIndex"]!.GetValue<int>();
                if(hidden.Contains(cell)){world["VisibilityState"]="Detected";world["VisibleArmyGuid"]=0;}
            }
        });
        foreach(var mask in new[]{new[]{15},new[]{16},new[]{15,16}}){
            var current=row with{Before=Fog(false,mask),After=Fog(true,mask)};
            string key=string.Join("_",mask);
            var verified=VerifiedDeploymentSwap(current,ticket);
            check(verified==observed && DeploymentSwapBody(verified,old)=="SelectedOnly" &&
                DeploymentSwapBody(verified,both)=="Both" && Assess(current).State=="ContextOnly","SwapTacticalOnly_"+key);
            foreach(bool prior in new[]{true,false}){
                var endpoint=prior?current.Before:current.After;
                int tile=mask[0];
                JsonNode FogCell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![tile-15]!;
                JsonNode Member(JsonNode n)=>List(n).AsArray().Single(u=>u!["TileIndex"]!.GetValue<int>()==tile)!;
                void Reject(string label,Action<JsonNode> edit){
                    var copy=Edit(endpoint,edit);
                    Invalid(prior?current with{Before=copy}:current with{After=copy},"Sight_"+key+"_"+prior+"_"+label);
                }
                Reject("NoSight",j=>Group(j)["BattleSightOnly"]=new JsonArray());
                Reject("Shared",j=>Group(j)["VisibleArenaTiles"]=new JsonArray(15,16));
                Reject("Duplicate",j=>Group(j)["BattleSightOnly"]!.AsArray().Add(tile));
                Reject("NotManual",j=>Group(j)["AutoDeploy"]=true);
                Reject("NotExplored",j=>FogCell(j)["VisibilityState"]="Unknown");
                Reject("WorldVisible",j=>FogCell(j)["VisibilityState"]="LiveVisible");
                Reject("StrategicMarker",j=>FogCell(j)["VisibleArmyGuid"]=123);
                Reject("NoWorldCell",j=>j["Map"]!["ExploredHexTiles"]!.AsArray().RemoveAt(tile-15));
                Reject("ExtraWorldCell",j=>j["Map"]!["ExploredHexTiles"]!.AsArray().Add(FogCell(j).DeepClone()));
                Reject("ReportHidden",j=>Member(j)["IsVisibleToViewer"]=false);
                Reject("Foreign",j=>Member(j)["EmpireIndex"]=1);
                Reject("Detached",j=>Member(j)["ViewerTurn"]=null);
                Reject("Substitute",j=>Member(j)["UnitGuid"]=986);
                Reject("MissingActor",j=>List(j).AsArray().Remove(Member(j)));
                Reject("Cloned",j=>List(j).AsArray().Add(Member(j).DeepClone()));
                Reject("Contradiction",j=>{
                    var marker=Member(j).DeepClone();marker["OwnBattleUnitGuid"]=876;
                    Battle(j)["BattleUnits"]!.AsArray().Add(marker);
                });
                Reject("StaleMarker",j=>{
                    var marker=Member(j).DeepClone();marker["TileIndex"]=321;
                    Battle(j)["BattleUnits"]!.AsArray().Add(marker);
                });
            }
        }
        Invalid(row with{Seat=1},"OtherSeat");
        Invalid(row with{T=9},"Turn");
        Invalid(row with{Frame=13},"Capture");
        Invalid(row with{Kind="battle_command"},"Kind");
        Invalid(row with{Order="OrderBattleMove"},"Order");
        Receipt(j=>j["ActionId"]="","NoAction");
        Receipt(j=>j["ActionType"]="move_army","Action");
        Receipt(j=>j["OrderType"]="OrderBattleMove","RegularMove");
        Receipt(j=>j["OutcomeKind"]=0,"Outcome");
        Receipt(j=>j["IsTimeout"]=true,"Timeout");
        Receipt(j=>j["PostOrderResponseValue"]=0,"Rejected");
        Receipt(j=>j["EngineFailureFlags"]=new JsonArray("Rejected"),"Failed");
        Receipt(j=>j["ObservedBattleMove"]=new JsonObject(),"UnrelatedMovement");
        Receipt(j=>j["ObservedTargetDeath"]=new JsonObject(),"WrongEvent");
        Receipt(j=>j["EngagementReceipt"]=new JsonObject(),"Engagement");
        check(VerifiedDeploymentSwap(row,Edit(ticket,x=>x["ActionId"]="different"))==null,"SwapTicketMix");
        Param("target","own:38");Param("target","own:040");Param("target","open");Param("target","own:40");
        Param("phase","ContenderRound");Param("from","16");Param("battleUnitGuid","39");Param("battleGuid","46");
        Param("battleTurn","1");Param("round","0");Param("operation","move_unit");Param("tileIndex","17");
        Param("penultimateTileIndex","13");Arg("action","attack_unit");Arg("battleId","44");Arg("battleUnitId","39");Arg("x","2");
        BadView(j=>j["Meta"]!["CapturedAtUtc"]=date,"SameClock");
        BadView(j=>j["Meta"]!["SeatObservationSequence"]=4,"Observation");
        BadView(j=>j["Meta"]!["LoadId"]="other","Load");BadView(j=>j["Meta"]!["EmpireGuid"]=22,"Empire");
        BadView(j=>j["Meta"]!["WorldSeed"]=9,"Seed");BadView(j=>j["Meta"]!["WorldWidth"]=8,"World");
        BadView(j=>j["Meta"]!["WorldWrap"]=true,"Wrap");BadView(j=>j["Meta"]!["IsAlive"]=false,"Eliminated");
        BadView(j=>j["UnavailableSections"]=new JsonArray("Domain9.Military"),"MissingFields");
        BadView(j=>Battle(j)["CurrentRound"]=null,"RoundAbsent");
        BadView(j=>Battle(j)["Report"]!["RoundCount"]=null,"NoReportRound");
        BadView(j=>Battle(j)["AttackerEmpireIndex"]=2+1,"ChangedLeader");
        BadView(j=>Battle(j)["BattleState"]="ContenderRound","Phase");
        BadView(j=>Battle(j)["Report"]!["Available"]=false,"NoReport");
        BadView(j=>Battle(j)["IsFinished"]=true,"Ended");
        BadView(j=>Group(j)["CurrentTurn"]=1,"BattleTurn");
        BadView(j=>Group(j)["ForceAIControl"]=true,"Automatic");
        BadView(j=>Group(j)["AutoDeploy"]=true,"AutomaticDeployment");
        BadView(j=>Group(j)["DeploymentReady"]=true,"Confirmed");
        BadView(j=>Group(j)["OwnContenderVerified"]=false,"WrongContender");
        BadView(j=>Group(j)["OwnGroupRole"]="Defender","WrongRole");
        BadView(j=>Group(j)["VisibleArenaTiles"]=new JsonArray(16),"LostSight");
        BadView(j=>Group(j)["BattleSightOnly"]=new JsonArray(15),"ConflictingPermissions");
        BadView(j=>Group(j)["ViewerDeploymentTiles"]=new JsonArray(15),"OutsideZone",true);
        BadView(j=>j["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged","Fog");
        BadView(j=>Partner(j)["IsDead"]=true,"Dead");
        BadView(j=>Partner(j)["IsUndeployed"]=true,"Reserve");
        BadView(j=>Partner(j)["BattleUnitState"]="Deploying","NotDeployed");
        BadView(j=>Partner(j)["ArmyGuid"]=91,"NewFormation");
        BadView(j=>Partner(j)["UnitGuid"]=83,"ChangedUnit");
        BadView(j=>Partner(j)["UnitGuid"]=81,"Alias");
        BadView(j=>Partner(j)["BattleUnitGuid"]=44,"DifferentPartner");
        BadView(j=>Partner(j)["DefinitionName"]="Changed","ChangedDefinition");
        BadView(j=>Partner(j)["IsVisibleToViewer"]=false,"Hidden");
        BadView(j=>Partner(j)["EmpireIndex"]=1,"Opponent");
        BadView(j=>Partner(j)["Row"]=3,"WrongRow");
        BadView(j=>Partner(j)["TileIndex"]=16,"PartnerNotMoved");
        BadView(j=>List(j)[0]!["TileIndex"]=15,"ActorNotMoved");
        BadView(j=>List(j).AsArray().RemoveAt(1),"Absent");
        BadView(j=>List(j).AsArray().Add(Partner(j).DeepClone()),"Duplicate");
        BadView(j=>Active(j)["IsVisibleToViewer"]=false,"NoMarker");
        BadView(j=>Active(j)["OwnBattleUnitGuid"]=38,"WrongMarker");
        BadView(j=>Active(j)["Column"]=3,"WrongMarkerColumn");
        BadView(j=>Active(j)["EmpireIndex"]=1,"ForeignMarker");
        var missing=gates.Where(c=>c.Key!="swap_units.TwoOwnPositions").ToArray();
        check(DeploymentSwapTarget(row,left,right,missing).State=="Unavailable","SwapNoGate");
        check(DeploymentSwapTarget(row,left,right,gates.Append(gates[0]).ToArray()).State=="Unavailable","SwapDuplicateGate");
        check(DeploymentSwapTarget(row,left,right with{Frame=15},gates).State=="Unavailable","SwapFutureNative");
        check(DeploymentSwapTarget(row,left with{Viewer=3},right,gates).State=="Unavailable","SwapNativeViewer");
        check(DeploymentSwapTarget(row,left with{Height=9},right,gates).State=="Unavailable","SwapNativeHeight");
        void NativeBad(Action<JsonNode> change,string label,bool mismatch=false){
            var last=right with{Actual=Edit(right.Actual,change)};
            check(DeploymentSwapTarget(row,left,last,gates).State==(mismatch?"Mismatch":"Unavailable"),"SwapNative_"+label);
        }
        JsonNode Army(JsonNode x)=>x["Battles"]![0]!;
        JsonNode Own(JsonNode x)=>Army(x)["Units"]!;
        NativeBad(x=>x["Seat"]=1,"Seat");NativeBad(x=>x["Frame"]=14,"Published");
        NativeBad(x=>x["CommandReadback"]=0,"Commands");
        NativeBad(x=>Army(x)["Controls"]!["Deployment"]=true,"Confirmed");
        NativeBad(x=>Army(x)["Controls"]!["Turn"]=1,"NextTurn");
        NativeBad(x=>Army(x)["Controls"]!["Automatic"]=true,"Auto");
        NativeBad(x=>Army(x)["Role"]="Defender","Role");
        NativeBad(x=>Army(x)["Round"]=null,"MissingRound");NativeBad(x=>Army(x)["Round"]=0,"Round");
        NativeBad(x=>Army(x)["State"]="ContenderRound","Phase");
        NativeBad(x=>Own(x).AsArray().RemoveAt(0),"ActorAbsent");
        NativeBad(x=>Own(x).AsArray().RemoveAt(1),"Absent");
        NativeBad(x=>Own(x)[1]!["State"]="Dead","Dead");
        NativeBad(x=>Own(x)[1]!["Id"]=81,"Other");
        NativeBad(x=>Own(x)[1]!["Column"]=0,"Shift",true);
        NativeBad(x=>Own(x)[0]!["Row"]=0,"ActorShift",true);
        NativeBad(x=>Own(x).AsArray().Add(Own(x)[1]!.DeepClone()),"Repeated");
        NativeBad(x=>{var y=Own(x)[1]!.DeepClone();y["Id"]=63;Own(x).AsArray().Add(y);},"Crowded");
    }
}
