using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunListedRoute275(Action<string,Action> run)
    {
        const string off=" [listed target, GoTo off]", unknown=" [listed target, GoTo unknown]";
        static EmpireCompleteHumanView View(bool? active,int? goal=1162,bool further=false,int count=1)
        {
            var v=Batch2BaseView();var m=v.Meta;
            m.BridgeVersion="0.6.20";m.GameId="test";m.LoadId="A";m.EmpireGuid=77;m.WorldSeed=null;
            m.SandboxFrame=42;m.SeatObservationSequence=36;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(42);
            v.UnavailableSections=[];v.Military.OwnArmies=[];v.Military.OwnArmiesTotalCount=v.Military.OwnArmyCount=count;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];
            for(int i=0;i<count;i++){
                int col=i==0?21:23+i;
                var a=new ArmyCompleteState{OwnerEmpireIndex=0,ArmyGuid=(ulong)(501+i),Column=col,Row=15,
                    TileIndex=15*76+col,TerritoryIndex=3,State="Idle",IsLocked=false,IsAutoExplore=false,
                    GoToDestinationTileIndex=i==0?goal:null,GoToDestinationTurn=i==0 && goal!=null?0:null,
                    MovementSpeed=4,UnitsTotalCount=1,HealthRatio=1,CombatStrength=10,
                    OwnCondition=new(){AwakeState="Awake",IsLockedByBattle=false,OwnRosterVerified=true,
                        HasGoToAction=i==0?active:false,CanFurtherGoToAction=i==0 && further},
                    Units=[new(){UnitGuid=(ulong)(601+i),DefinitionName="Unit_Era1_Scout",
                        HealthRatio=1,MovementRatio=1,MovementRatioExact=1,CombatStrength=10}]};
                v.Military.OwnArmies.Add(a);
                v.Map.ExploredHexTiles.Add(new(){TileIndex=a.TileIndex,Column=col,Row=15,TerritoryIndex=3,
                    VisibilityState="LiveVisible",VisibleArmyGuid=a.ArmyGuid,TerrainType="TerrainType_StoneField"});
            }
            return v;
        }
        static string Panel(EmpireCompleteHumanView v,string? id=null)=>EnginePanelInspector.InspectPanel(v,"military",id);
        static string Echo(EmpireCompleteHumanView v)=>Sim.FormatArmyTransferFailureEcho("split_army",
            new(){{"armyGuid","501"},{"tileIndex","1162"}},v);
        static JsonObject Schema()=>JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition)!
            ["function"]!["parameters"]!.AsObject();
        static string Refresh(JsonObject schema,EmpireCompleteHumanView v)
        {
            DynamicActionSchemaPersonalizer.Enrich("army_upkeep",schema,v);
            return schema["properties"]!["op"]!["description"]!.GetValue<string>();
        }
        static bool Has(JsonObject schema,string op)=>schema["properties"]!["op"]!["examples"]!
            .AsArray().Any(x=>x!.GetValue<string>()==op);
        static string? Cancel(EmpireCompleteHumanView v,string id="501")=>Sim.ValidateAgainstLiveState(
            new GameActionCommandDto{ActionType="cancel_army_movement",ActionId="one",Parameters=new(){{"armyGuid",id}}},v);

        run("R275 a listed goal with GoTo off is not an active order in the opening, short roster or own hex",()=>{
            var v=View(false);
            var hud=Batch2Prompt(v);var full=Panel(v,"501");
            var hex=LiveMapDatabase.ExecuteMapHex(v,null,null,501,null,0);
            string compact=Panel(View(false,count:6));
            Assert(hud.Contains("GoTo=`(22,15)`"+off) && compact.Contains("MultiTurnGoTo=(22,15)"+off) &&
                hex.Contains("GoTo=`(22,15)`]"+off) && full.Contains("HasGoToAction=False") &&
                !full.Contains(off) && !hud.Contains("DestinationTurn=0") && !compact.Contains("DestinationTurn=0"),
                "An endpoint alone looked active or the detailed row duplicated its own flag.");
            Assert(Echo(v).Contains("ListedDestination=(22,15)"+off) && !Echo(v).Contains("ActiveMultiTurnGoTo") &&
                Cancel(v)?.Contains("NoActiveMoveToCancel")==true,"Transfer advice contradicted the cancel preflight.");
        });
        run("R275 unknown action, unobserved target and zero-time active route remain separate",()=>{
            var v=View(null);
            Assert(Batch2Prompt(v).Contains("GoTo=`(22,15)`"+unknown) && Panel(View(null,count:6)).Contains(unknown) &&
                Echo(v).Contains(unknown) && Cancel(v)==null,"Missing action flag was treated as a confirmed false.");
            v.Military.OwnArmies[0].OwnCondition=null!;
            Assert(EnginePanelInspector.ListedRouteNote(v,v.Military.OwnArmies[0])==unknown,"Absent condition became off.");
            var active=View(true);var a=active.Military.OwnArmies[0];
            Assert(EnginePanelInspector.ListedRouteNote(active,a)=="" && Cancel(active)==null &&
                Batch2Prompt(active).Contains("GoTo=`(22,15)` [DestinationTurn=0] (raw path estimate. Verify arrival by position.)") &&
                Echo(active).Contains("ActiveMultiTurnGoTo=(22,15)") && !Panel(active).Contains("At destination, route ended."),
                "An active path counter zero was used as an arrival, an idle order or a calendar date.");
            a.GoToDestinationTileIndex=a.TileIndex;
            Assert(EnginePanelInspector.ArmyPathTime(active,a)=="" && EnginePanelInspector.ListedRouteNote(active,a)=="",
                "An army on its listed cell was declared cancelled or promised an arrival date.");
            foreach(bool? enabled in new bool?[]{true,false,null}){
                var missing=View(enabled,null);var actor=missing.Military.OwnArmies[0];
                Assert(EnginePanelInspector.ListedRouteNote(missing,actor)=="" &&
                    ArmyReadinessOptions.Destination(actor,76,43)==(enabled==false?"None":"Unknown"),
                    "A missing destination acquired coordinates.");
            }
        });
        run("R275 live menu examples stay available per army and the qualification follows the current load only",()=>{
            var schema=Schema();var stale=View(false,count:2);
            var other=stale.Military.OwnArmies[1];other.GoToDestinationTileIndex=1170;
            other.OwnCondition.HasGoToAction=true;other.OwnCondition.CanFurtherGoToAction=true;
            string first=Refresh(schema,stale);
            Assert(first.Contains("HasGoToAction=False blocks cancel_move") && first==Refresh(schema,stale) &&
                Has(schema,"continue_routes") && Has(schema,"cancel_move") &&
                Cancel(stale,"502")==null && Cancel(stale)!=null &&
                ArmyReadinessOptions.Continuing(stale) is [{ArmyGuid:502}],"A different army lost a legal menu.");
            var current=View(true,1163,true);current.Meta.LoadId="B";current.Meta.SandboxFrame=1;
            current.Meta.SeatObservationSequence=1;
            string now=Refresh(schema,current);
            Assert(now==Refresh(Schema(),current) && !now.Contains("blocks cancel_move") &&
                Has(schema,"cancel_move") && Has(schema,"continue_routes") &&
                !Panel(current).Contains(off) && Panel(current).Contains("MultiTurnGoTo=`(23,15)`") &&
                EnginePanelInspector.ListedRouteNote(current,stale.Military.OwnArmies[0])=="",
                "A previous load supplied the current target or the menu retained its warning.");
            var cleared=View(false,null);Refresh(schema,cleared);
            Assert(!Has(schema,"cancel_move") && !Has(schema,"continue_routes") && !Panel(cleared).Contains(off),
                "A cleared order retained the previous destination or route controls.");
            var sparse=View(null);
            Assert(Refresh(schema,sparse).Contains("blocks cancel_move") && Has(schema,"cancel_move") &&
                Cancel(sparse)==null,"An unknown flag removed an existing choice.");
        });
        run("R275 only the current own row qualifies and a new route remains a new order",()=>{
            var v=View(false);var a=v.Military.OwnArmies.Single();
            string Note()=>EnginePanelInspector.ListedRouteNote(v,a);
            v.Meta.BridgeVersion="0.6.19";a.OwnCondition.HasGoToAction=null;
            Assert(Note()=="" && Echo(v).Contains("ActiveMultiTurnGoTo=(22,15)") &&
                EnginePanelInspector.ArmyPathTime(v,a)==" [DestinationTurn=0]","Legacy text changed.");
            v.Meta.BridgeVersion="0.6.20";a.OwnCondition.HasGoToAction=false;v.UnavailableSections.Add("Domain9.Military");
            Assert(Note()==unknown,"A missing military section confirmed an inactive order.");
            v.UnavailableSections.Clear();a.OwnCondition.CanFurtherGoToAction=true;
            Assert(Note()==unknown,"Conflicting action flags established a route.");
            a.OwnCondition.CanFurtherGoToAction=false;a.OwnerEmpireIndex=1;Assert(Note()=="","Another seat supplied the status.");
            a.OwnerEmpireIndex=0;v.Military.OwnArmies.Add(a);Assert(Note()=="","A duplicate supplied the status.");
            v.Military.OwnArmies.RemoveAt(1);a.GoToDestinationTileIndex=3268;Assert(Note()=="","Invalid target.");
            a.GoToDestinationTileIndex=1162;a.OwnCondition.HasGoToAction=true;
            foreach(string x in new[]{"22","23"}){
                var pair=Sim.TranslateToBridgeCommand("new","move_army",new(){{"armyId","501"},{"x",x},{"y","15"},{"maxTurns","1"}},v);
                Assert(pair.Cmd is {ActionType:"move_army"} cmd && Sim.ValidateAgainstLiveState(cmd,v)==null &&
                    cmd.Parameters["tileIndex"]==(x=="22"?"1162":"1163"),"A new selection was redirected or suppressed.");
            }
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            Assert(!LiveMapDatabase.ExecuteMapHex(v,null,null,501,null,0).Contains("LiveMP="),
                "The new label bypassed the map marker check.");
        });
    }
}
