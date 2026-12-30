using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExplorationState20Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View(bool? active,int frame,string awake="Awake")
        {
            var v=FieldView();
            v.Meta.BridgeVersion="0.6.20";v.Meta.SandboxFrame=frame;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            v.Meta.SeatObservationSequence=frame;
            var a=FieldIdentity.Army(v,33)!;
            a.TerritoryIndex=11;v.Map.ExploredHexTiles.Single(x=>x.TileIndex==a.TileIndex).TerritoryIndex=11;
            a.IsAutoExplore=active;a.OwnCondition=new(){AwakeState=awake};
            return v;
        }
        static GameActionCommandDto Command(bool value)=>new(){ActionId="turn",ActionType="toggle_auto_explore",
            Parameters=new(){{"armyGuid","33"},{"enabled",value?"true":"false"}}};
        static GameActionResultDto Ticket()=>new(){ActionId="turn",ActionType="toggle_auto_explore",
            OrderType="OrderToggleAutoExplore",OrderResponse="Valid",PostOrderResponse="Valid",Succeeded=true,PostOrderResponseValue=1};
        RunExploreRoute287(Run,View,Command,Ticket);
        Run("T43 exploration requires a real transition or the native wake effect on the chosen army",()=>{
            var a=View(false,18);var b=View(true,19);var r=Ticket();var cmd=Command(true);
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,a,b).Outcome==OrderOutcomeKind.Applied;
            Assert(Ok(),"Enabled from false.");
            a=View(true,18);Assert(!Ok(),"Already enabled was reported as a change.");
            a=View(true,18,"Sleep");Assert(Ok(),"Enabling also explicitly wakes a sleeping army.");
            a=View(null,18);Assert(!Ok(),"An unknown previous value was converted to false.");
            a=View(false,18);b=View(null,19);Assert(!Ok(),"Missing confirmation.");
            a=View(true,18);b=View(false,19);cmd=Command(false);
            Assert(Ok(),"Disabled from true.");
            a=View(false,18,"Sleep");Assert(!Ok(),"Disabling implied a wake transition.");
            a=View(true,18);r.ActionId="wrong";Assert(!Ok(),"Different ticket.");
            r=Ticket();r.OrderType="OrderMoveArmy";Assert(!Ok(),"Wrong native class.");
            r=Ticket();r.PostOrderResponse="Rejected";Assert(!Ok(),"Native post failed.");
            r=Ticket();b.Meta.SandboxFrame=18;Assert(!Ok(),"Stale refresh.");
            b=View(false,19);b.Military.OwnArmies.Add(FieldIdentity.Army(b,33)!);Assert(!Ok(),"Ambiguous army.");
            b=View(false,19);FieldIdentity.Army(b,33)!.OwnerEmpireIndex=2;Assert(!Ok(),"A different seat.");
        });
        Run("SR37 explore preflight leaves no order or receipt for a satisfied setting",()=>{
            foreach(bool enabled in new[]{true,false}){
                foreach(string state in new[]{"Awake","Sleep"}){
                    if(enabled && state!="Awake")continue;
                    var a=View(enabled,18,state);a.Meta.IsAlive=true;
                    var client=new ScriptedObservations();
                    using var bridge=new BridgeApiClient(new HttpClient(client){BaseAddress=new Uri("http://test.invalid")});
                    var context=new ToolSessionContext(a.Meta.Turn,a.Meta.EmpireIndex,new(),bridge,null!,null!);
                    var result=new SimulationOrderToolHandler().ExecuteAsync(context,new(){Id="again",Name="auto_explore"},
                        TurnToolCatalog.AllSpecs["auto_explore"],new(){{"armyId","33"},{"enabled",enabled?"true":"false"}},a,default)
                        .GetAwaiter().GetResult();
                    Assert(result.Succeeded && client.Requests.Count==0 && result.AuditedActions.Count==0 &&
                        ReferenceEquals(a,result.UpdatedView) && result.Feedback.Contains("Read only.") &&
                        result.Feedback.Contains($"AutoExplore={enabled} on F18.") && result.Feedback.Contains("No order sent.") &&
                        !context.NeedsFreshViewBeforeNextMutation,"same value "+state);
                }
            }
        });
        Run("SR37 explore preflight rejects incomplete and stale observations without a dispatch",()=>{
            for(int i=0;i<11;i++){
                var a=View(false,18);a.Meta.IsAlive=true;var army=FieldIdentity.Army(a,33)!;
                var client=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(client){BaseAddress=new Uri("http://test.invalid")});
                var context=new ToolSessionContext(a.Meta.Turn,a.Meta.EmpireIndex,new(),bridge,null!,null!);
                switch(i){
                    case 0:a.Meta.GameId="";break;
                    case 1:a.Meta.Turn++;break;
                    case 2:a.Meta.EmpireIndex++;break;
                    case 3:a.Meta.IsAlive=false;break;
                    case 4:a.Meta.SeatObservationSequence=null;break;
                    case 5:a.Meta.CapturedAtUtc=default;break;
                    case 6:army.IsAutoExplore=null;break;
                    case 7:army.TerritoryIndex=-1;break;
                    case 8:context.NeedsFreshViewBeforeNextMutation=true;break;
                    case 9:a.Military.OwnArmies.Add(army);break;
                    case 10:a.UnavailableSections.Add("Military");break;
                }
                var result=new SimulationOrderToolHandler().ExecuteAsync(context,new(){Id="again",Name="auto_explore"},
                    TurnToolCatalog.AllSpecs["auto_explore"],new(){{"armyId","33"},{"enabled","false"}},a,default)
                    .GetAwaiter().GetResult();
                Assert(!result.Succeeded && client.Requests.Count==0 && result.AuditedActions.Count==0 &&
                    result.ErrorCode=="ExploreObservation" && context.NeedsFreshViewBeforeNextMutation,"case "+i);
            }
        });
        Run("SR37 march setting alerts the player to a change without treating it as movement",()=>{
            var cmd=Command(false);cmd.ActionType="move_army";cmd.Parameters.Remove("enabled");cmd.Parameters.Add("tileIndex","1");
            var r=Ticket();r.ActionType=cmd.ActionType;r.OrderType="OrderGoTo";
            EmpireCompleteHumanView Arrival(bool active){
                var b=View(active,19);
                var actor=FieldIdentity.Army(b,33)!;actor.Column=1;actor.Row=0;actor.TileIndex=1;actor.TerritoryIndex=11;
                var cell=b.Map.ExploredHexTiles.Single(x=>x.TileIndex==1);cell.TerritoryIndex=11;cell.VisibilityState="LiveVisible";
                return b;
            }
            var a=View(true,18);var b=Arrival(false);
            string Read()=>SimulationOrderToolHandler.MarchExploreTransition(cmd,r,a,b);
            Assert(Read().Contains("True -> False") && Read().Contains("F18 -> F19") && Read().Contains("already off"),"disabled during march");
            b=Arrival(true);Assert(Read()=="","unchanged");
            a=View(false,18);Assert(Read().Contains("False -> True") && !Read().Contains("already off"),"now active");
            b=View(true,19);Assert(Read()=="","no travel");
            a=View(true,18);b=Arrival(false);
            var actor=FieldIdentity.Army(b,33)!;actor.OwnCondition!.HasGoToAction=true;
            actor.GoToDestinationTileIndex=1;actor.TileIndex=0;actor.Column=0;
            Assert(Read().Contains("True -> False"),"new route");
            actor.OwnCondition.HasGoToAction=false;Assert(Read()=="","inactive route");
        });
        Run("SR37 march setting rejects unbound rosters, locations, timestamps and incomplete results",()=>{
            for(int i=0;i<13;i++){
                var a=View(true,18);var b=View(false,19);
                var cmd=Command(false);cmd.ActionType="move_army";cmd.Parameters=new(){{"armyGuid","33"},{"tileIndex","1"}};
                var r=Ticket();r.ActionType=cmd.ActionType;r.OrderType="OrderGoTo";
                var u=FieldIdentity.Army(b,33)!;u.Column=1;u.TileIndex=1;
                var here=b.Map.ExploredHexTiles.Single(x=>x.TileIndex==1);here.TerritoryIndex=11;here.VisibilityState="LiveVisible";
                switch(i){
                    case 0:r.PostOrderResponseValue=0;break;
                    case 1:r.OrderType="OrderToggleAutoExplore";break;
                    case 2:r.ActionId="old";break;
                    case 3:b.Meta.SeatObservationSequence=18;break;
                    case 4:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 5:u.Units[0].UnitGuid=null;break;
                    case 6:u.Units[0].UnitGuid=u.Units[1].UnitGuid;break;
                    case 7:u.Units[1].UnitGuid=37;break;
                    case 8:u.IsAutoExplore=null;break;
                    case 9:u.Column=2;break;
                    case 10:b.Meta.SandboxFrame=18;break;
                    case 11:here.VisibilityState="ExploredFogged";break;
                    case 12:b.UnavailableSections.Add("Military");break;
                }
                Assert(SimulationOrderToolHandler.MarchExploreTransition(cmd,r,a,b)=="","march case "+i);
            }
        });
        Run("SR37 exploration distinguishes the order setting from movement and checks all frame and position evidence",()=>{
            for(int n=-1;n<13;n++){
                var a=View(false,18);var b=View(true,19);var r=Ticket();var cmd=Command(true);var u=FieldIdentity.Army(b,33)!;
                switch(n){
                    case 0:r.PostOrderResponseValue=0;break;
                    case 1:r.FailureCode="Invalid";break;
                    case 2:b.Meta.SeatObservationSequence=18;break;
                    case 3:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 4:cmd.Parameters["armyGuid"]="033";break;
                    case 5:u.Column++;break;
                    case 6:u.TileIndex++;break;
                    case 7:u.TerritoryIndex=12;break;
                    case 8:b.Map.ExploredHexTiles.Add(b.Map.ExploredHexTiles[0]);break;
                    case 9:b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 10:b.Meta.WorldWidth++;break;
                    case 11:b.Meta.LoadId="other";break;
                    case 12:a.Meta.SeatObservationSequence=null;break;
                }
                var (outcome,text)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,a,b);
                Assert(n<0?outcome==OrderOutcomeKind.Applied && text.Contains("False -> True") &&
                    text.Contains("F18 -> F19") && text.Contains("No displacement observed"):outcome!=OrderOutcomeKind.Applied,"case "+n);
            }
        });
        Run("Exploration audit records only the exact owner's two settings on both sides of an order",()=>{
            var a=View(false,18);var b=View(true,19);
            var cmd=Command(true);var result=new ToolProcessOutcome(true,"untrusted",[(cmd,Ticket())],b);
            var o=PlayerOrderObservation.Capture(1,a.Meta.Turn,a,result);
            Assert(o!=null && !o.Input.GetProperty("Selections")[0].GetProperty("OwnExploration").GetProperty("IsAutoExplore").GetBoolean()
                && o.Returned!.Value.GetProperty("Selections")[0].GetProperty("OwnExploration").GetProperty("IsAutoExplore").GetBoolean(),
                "Lost the two native settings.");
            Assert(PlayerOrderObservation.Capture(2,a.Meta.Turn,a,result)==null,"Wrong seat read.");
            cmd.Parameters["armyGuid"]="500";
            var bad=PlayerOrderObservation.Capture(1,a.Meta.Turn,a,result);
            Assert(bad?.Input.GetProperty("Selections")[0].ValueKind==System.Text.Json.JsonValueKind.Null,"Foreign exploration exposed.");
        });
        Run("Explicit reversible settings use the current source and the ordinary turn budget",()=>{
            var c=new ToolSessionContext(127,1,new ArenaMatchConfig(),null!,null!,null!);
            foreach(string name in new[]{"trade_buy","adopt_religion","auto_explore"})
            {
                var s=TurnToolCatalog.AllSpecs[name];
                c.MarkCardinalitySuccess(s,"same","unused");
                Assert(s.Cardinality==ToolCardinalityKind.RepeatableEditable && !c.SucceededOnceGlobal.Contains(name) &&
                    !c.SucceededOnceTargets.Contains("same") && !s.UsesExtraQuota,name+" retained a fixed lock.");
            }
            var a=View(false,19);
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("id","auto_explore",
                    new(){{"armyId","33"}},a).Cmd==null &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("id","auto_explore",
                    new(){{"armyId","500"},{"enabled","true"}},a).Cmd==null,
                "Repeatability removed an ownership or intent check.");
        });
    }

    private static void RunExploreRoute287(Action<string,Action> run,
        Func<bool?,int,string,EmpireCompleteHumanView> view,
        Func<bool,GameActionCommandDto> command,Func<GameActionResultDto> ticket)
    {
        const string setting="Army `33` AutoExplore=`True` @ `(1,2)` Terr#11. Setting False -> True (F8 -> F11). "+
            "No displacement observed between these readings. This confirms the setting only. Check movement separately.";
        const string notice=" Existing destination (8,2) remains active in both readings. "+
            "Check the route before ordering another move.";
        static ArmyCompleteState Own(EmpireCompleteHumanView v)=>v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
        static HexTileCompleteState Hex(EmpireCompleteHumanView v,int i)=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==i);
        EmpireCompleteHumanView Page(bool enabled,int frame,string awake="Awake")
        {
            var v=view(enabled,frame,awake);
            var m=v.Meta;
            m.EmpireGuid=631;m.IsAlive=true;m.IsReady=false;m.WorldSeed=null;m.Turn=12;
            m.WorldWidth=10;m.WorldHeight=6;m.WorldWrap=true;m.SeatObservationSequence=frame-2;
            var a=Own(v);
            a.TileIndex=21;a.Row=2;a.Column=1;a.TerritoryIndex=11;a.State="Idle";a.MovementSpeed=4;
            a.IsIntelGatherer=false;a.IsLocked=false;a.IsRetreating=false;a.ViewerBattleSlot=a.NativeBattleIndex=null;
            a.OwnCondition.OwnRosterVerified=true;a.OwnCondition.IsLockedByBattle=false;
            a.OwnCondition.HasGoToAction=true;a.OwnCondition.CanFurtherGoToAction=true;
            a.GoToDestinationTileIndex=28;a.GoToDestinationTurn=2;
            a.UnitsTotalCount=a.Units.Count;
            foreach(var u in a.Units){u.MovementRatioExact=1;u.MovementRatio=1;}
            var side=v.Military;
            side.OwnArmies=[a];side.OwnArmyCount=side.OwnArmiesTotalCount=1;
            side.OwnSquadrons=[];side.VisibleForeignArmies=[];side.ActiveBattles=[];
            // A stoppable strip with unexplored neighbours avoids the separate frontier warning.
            v.Map.ExploredHexTiles=[];v.Map.TotalWorldTiles=60;v.Map.ExploredTileCount=v.Map.VisibleTileCount=10;
            for(int i=20;i<30;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i%10,Row=2,TerritoryIndex=11,
                VisibilityState="LiveVisible",NodeFlags="Stoppable",TerrainType="Plain",VisibleArmyGuid=i==21?33UL:0UL});
            return v;
        }

        (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto? cmd=null,GameActionResultDto? result=null,int seat=1)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd??command(true),result??ticket(),a,b);

        // Only suppress the new claim. The toggle can be verified without an observable route.
        static bool Omitted(string text)=>!text.Contains("Existing destination",StringComparison.Ordinal) &&
            !text.Contains("Check the route before ordering another move.",StringComparison.Ordinal) &&
            !text.Contains("(8,2)",StringComparison.Ordinal);
        void Both(string label,Action<EmpireCompleteHumanView> change,bool sameSetting=true)
        {
            foreach(bool first in new[]{true,false}){
                var a=Page(false,8);var b=Page(true,11);
                change(first?a:b);
                var r=Read(a,b);
                Assert(Omitted(r.Feedback) && (!sameSetting || r.Outcome==OrderOutcomeKind.Applied && r.Feedback==setting),
                    label+(first?" before":" after"));
            }
        }

        run("R287 exploration reports only the selected existing route after enabling",()=>{
            var a=Page(false,8);var b=Page(true,11);
            var result=Read(a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==setting+notice,"missing exact route feedback");
            foreach(var v in new[]{a,b})Own(v).GoToDestinationTurn=0;
            Assert(Read(a,b)==result,"a zero estimate is not an arrival");
        });
        run("R287 exploration never borrows a route from a second army at the same destination",()=>{
            var a=Page(false,8);var b=Page(true,11);
            foreach(var v in new[]{a,b}){
                var side=v.Military;
                for(int n=0;n<4;n++){
                    int i=22+n;ulong id=(ulong)(61+n);
                    Hex(v,i).VisibleArmyGuid=id;
                    side.OwnArmies.Add(new(){ArmyGuid=id,OwnerEmpireIndex=1,TileIndex=i,Column=i%10,Row=2,TerritoryIndex=11,
                        State="Idle",IsLocked=false,IsAutoExplore=false,MovementSpeed=4,GoToDestinationTileIndex=28,
                        GoToDestinationTurn=2,UnitsTotalCount=1,Units=[new(){UnitGuid=id+20,MovementRatio=1,MovementRatioExact=1}],
                        OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=true,CanFurtherGoToAction=true}});
                }
                side.OwnArmyCount=side.OwnArmiesTotalCount=side.OwnArmies.Count;
            }
            b.Military.OwnArmies.Reverse();
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,setting+notice),"army identity depended on list order");
            foreach(var v in new[]{a,b}){
                var own=Own(v);
                own.OwnCondition.HasGoToAction=own.OwnCondition.CanFurtherGoToAction=false;
                own.GoToDestinationTileIndex=own.GoToDestinationTurn=null;
            }
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,setting),"another army supplied the target");
        });
        run("R287 exploration requires a continuing active destination in both readings",()=>{
            Both("inactive",v=>Own(v).OwnCondition.HasGoToAction=false);
            Both("unknown route",v=>Own(v).OwnCondition.HasGoToAction=null);
            Both("continuation off",v=>Own(v).OwnCondition.CanFurtherGoToAction=false);
            Both("unknown continuation",v=>Own(v).OwnCondition.CanFurtherGoToAction=null);
            Both("missing goal",v=>Own(v).GoToDestinationTileIndex=null);
            Both("changed goal",v=>Own(v).GoToDestinationTileIndex=26);
            Both("missing estimate",v=>Own(v).GoToDestinationTurn=null);
            Both("changed estimate",v=>Own(v).GoToDestinationTurn=1);
            foreach(var negative in new[]{true,false}){
                var a=Page(false,8);var b=Page(true,11);
                foreach(var v in new[]{a,b}){
                    if(negative)Own(v).GoToDestinationTurn=-1;
                    else Own(v).GoToDestinationTileIndex=21;
                }
                Assert(Read(a,b)==(OrderOutcomeKind.Applied,setting),"invalid route or already on listed tile");
            }
            var old=Page(false,8);var now=Page(true,11);
            Hex(now,21).VisibleArmyGuid=0;Hex(now,22).VisibleArmyGuid=33;
            Own(now).TileIndex=22;Own(now).Column=2;
            var moved=Read(old,now);
            Assert(moved.Outcome==OrderOutcomeKind.Applied && moved.Feedback.Contains("Previously at (1,2).") &&
                Omitted(moved.Feedback),"displacement attributed to the setting");
        });
        run("R287 exploration withholds a route on fog, ambiguity or a missing own marker",()=>{
            Both("fogged target",v=>Hex(v,28).VisibilityState="ExploredFogged");
            Both("detected target",v=>Hex(v,28).VisibilityState="Detected");
            Both("absent target",v=>v.Map.ExploredHexTiles.Remove(Hex(v,28)));
            Both("ambiguous target",v=>v.Map.ExploredHexTiles.Add(Hex(v,28)));
            Both("target coordinates",v=>Hex(v,28).Column++);
            Both("ambiguous position",v=>v.Map.ExploredHexTiles.Add(Hex(v,21)),false);
            Both("fogged position",v=>Hex(v,21).VisibilityState="ExploredFogged",false);
            Both("missing tile page",v=>v.Map.HexTilesIncluded=false,false);
            Both("absent own marker",v=>Hex(v,21).VisibleArmyGuid=0);
            Both("foreign marker",v=>Hex(v,21).VisibleArmyGuid=79);
            Both("two own markers",v=>Hex(v,22).VisibleArmyGuid=33);
        });
        run("R287 exploration does not carry a route through a roster change, lock or battle",()=>{
            Both("army count",v=>v.Military.OwnArmyCount++);
            Both("roster page",v=>v.Military.OwnArmiesTotalCount++);
            Both("unverified",v=>Own(v).OwnCondition.OwnRosterVerified=false);
            Both("unknown roster",v=>Own(v).OwnCondition.OwnRosterVerified=null);
            Both("duplicate army",v=>{
                v.Military.OwnArmies.Add(Own(v));
                v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            },false);
            Both("unit count",v=>Own(v).UnitsTotalCount++);
            Both("missing member",v=>Own(v).Units[0].UnitGuid=null);
            Both("different member",v=>Own(v).Units[0].UnitGuid=101);
            Both("duplicate member",v=>Own(v).Units[0].UnitGuid=Own(v).Units[1].UnitGuid);
            Both("locked",v=>Own(v).IsLocked=true);
            Both("unknown army lock",v=>Own(v).IsLocked=null);
            Both("battle lock",v=>Own(v).OwnCondition.IsLockedByBattle=true);
            Both("unknown lock",v=>Own(v).OwnCondition.IsLockedByBattle=null);
            Both("battle slot",v=>Own(v).ViewerBattleSlot=0);
            Both("retreat",v=>Own(v).IsRetreating=true);
            Both("busy",v=>Own(v).State="Fighting");
            foreach(bool attacker in new[]{true,false}){
                var a=Page(false,8);var b=Page(true,11);
                foreach(var v in new[]{a,b})v.Military.ActiveBattles.Add(new(){BattleGuid=777,
                    BattleType="Normal",BattleState="Confirmation",IsFinished=false,ViewerBattleSlot=0,
                    AttackerEmpireIndex=attacker?1:2,DefenderEmpireIndex=attacker?2:1,
                    AttackerMainArmyGuid=attacker?33UL:45UL,DefenderMainArmyGuid=attacker?45UL:33UL});
                Assert(Read(a,b)==(OrderOutcomeKind.Applied,setting),"main army with stale unlocked fields");
            }
        });
        run("R287 exploration requires same-seat scoped observations and native UTC clocks",()=>{
            Both("offset",v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(2)));
            Both("identity",v=>v.Meta.EmpireGuid=0,false);
            Both("owner",v=>Own(v).OwnerEmpireIndex=2,false);
            Both("game",v=>v.Meta.GameId="other",false);
            Both("load",v=>v.Meta.LoadId="other",false);
            Both("turn",v=>v.Meta.Turn++,false);
            Both("seat",v=>v.Meta.EmpireIndex=2,false);
            Both("incomplete",v=>v.UnavailableSections.Add("Military"),false);
            Both("no seat-local sequence",v=>{v.Meta.ObservationSequence=90;v.Meta.SeatObservationSequence=null;},false);
            Both("missing sequence",v=>v.Meta.SeatObservationSequence=null,false);
            Both("mixed bridge",v=>v.Meta.BridgeVersion="0.6.19",false);
            var a=Page(false,8);
            foreach(var kind in new[]{"frame","observation","clock","seat"}){
                var b=Page(true,11);
                if(kind=="frame")b.Meta.SandboxFrame=a.Meta.SandboxFrame;
                if(kind=="observation")b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;
                if(kind=="clock")b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;
                var r=Read(a,b,seat:kind=="seat"?2:1);
                Assert(r.Outcome!=OrderOutcomeKind.Applied && Omitted(r.Feedback),"unbound "+kind);
            }
        });
        run("R287 exploration keeps rejection and no-change outcomes separate from the route",()=>{
            var a=Page(false,8);var b=Page(true,11);
            foreach(var mutate in new Action<GameActionResultDto>[]{
                r=>r.Succeeded=false,r=>r.IsTimeout=true,r=>r.ActionId="other",r=>r.ActionType="move_army",
                r=>r.OrderType="OrderGoTo",r=>r.OrderResponse="Invalid",r=>r.PostOrderResponse="Rejected",
                r=>r.PostOrderResponseValue=null,r=>r.FailureCode="Invalid",r=>r.EngineFailureFlags=["Blocked"]}){
                var native=ticket();mutate(native);
                var res=Read(a,b,result:native);
                Assert(res.Outcome!=OrderOutcomeKind.Applied && Omitted(res.Feedback),"unbound toggle result");
            }
            foreach(var value in new[]{"034","34","033"}){
                var cmd=command(true);cmd.Parameters["armyGuid"]=value;
                var res=Read(a,b,cmd);
                Assert(res.Outcome!=OrderOutcomeKind.Applied && Omitted(res.Feedback),"selector "+value);
            }
            var same=Read(Page(true,8),b);
            Assert(same.Outcome==OrderOutcomeKind.PendingOrUnverified && Omitted(same.Feedback) &&
                same.Feedback.Contains("Do not repeat this order."),"unchanged setting overstated");
            var wake=Read(Page(true,8,"Sleep"),b);
            Assert(wake==(OrderOutcomeKind.Applied,"Army 33 AutoExplore remained enabled. AwakeState=Sleep -> Awake."),
                "a wake was reclassified as newly enabled");
        });
        run("R287 disabling, older bridge readouts and independent frontier alerts are preserved",()=>{
            var off=Read(Page(true,8),Page(false,11),command(false));
            Assert(off==(OrderOutcomeKind.Applied,"Army `33` AutoExplore=`False` @ `(1,2)` Terr#11. "+
                "Setting True -> False (F8 -> F11). No displacement observed between these readings. "+
                "This confirms the setting only. Check movement separately."),"disable text changed");
            var a=Page(false,8);var b=Page(true,11);
            a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.19";
            Assert(Read(a,b)==(OrderOutcomeKind.Applied,"Army `33` AutoExplore=`True` @ `(1,2)` Terr#11."),
                "legacy view gained a route");
            a=Page(false,8);b=Page(true,11);
            foreach(var v in new[]{a,b})foreach(var tile in v.Map.ExploredHexTiles)tile.NodeFlags="None";
            var warning=Read(a,b);
            const string alert=" Note: Your explored map currently has `0` remaining unexplored frontier gateways.";
            Assert(warning.Outcome==OrderOutcomeKind.Applied &&
                (warning.Feedback==setting+alert || warning.Feedback==setting+notice+alert ||
                 warning.Feedback==setting+alert+notice),"lost a frontier warning or changed the setting");
        });
    }
}
