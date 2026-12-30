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
}
