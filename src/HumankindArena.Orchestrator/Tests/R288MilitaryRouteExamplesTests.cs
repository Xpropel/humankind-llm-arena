using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR288MilitaryRouteExamples(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page(int count=1)
        {
            var v=Batch2BaseView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.GameId="sample";m.LoadId="first";m.EmpireGuid=77;
            m.Turn=8;m.SandboxFrame=20;m.SeatObservationSequence=9;
            m.IsAlive=true;m.IsReady=false;m.WorldSeed=null;m.WorldWidth=10;m.WorldHeight=6;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(20);
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];v.UnavailableSections=[];
            var side=v.Military;
            side.OwnArmies=[];side.OwnArmyCount=side.OwnArmiesTotalCount=count;
            side.VisibleForeignArmies=[];side.OwnSquadrons=[];side.ActiveBattles=[];
            for(int i=0;i<count;i++){
                ulong id=(ulong)(41+i);
                side.OwnArmies.Add(new(){ArmyGuid=id,OwnerEmpireIndex=0,TileIndex=21+i,Column=1+i,Row=2,
                    TerritoryIndex=4,State="Idle",IsLocked=false,IsRetreating=false,IsAutoExplore=false,
                    MovementSpeed=4,GoToDestinationTileIndex=27,GoToDestinationTurn=0,UnitsTotalCount=1,
                    OwnCondition=new(){AwakeState="Awake",IsLockedByBattle=false,OwnRosterVerified=true,
                        HasGoToAction=false,CanFurtherGoToAction=false},
                    Units=[new(){UnitGuid=id+10,DefinitionName="Scout",MovementRatio=1,MovementRatioExact=1}]});
                v.Map.ExploredHexTiles.Add(new(){TileIndex=21+i,Column=1+i,Row=2,TerritoryIndex=4,
                    VisibilityState="LiveVisible",VisibleArmyGuid=id});
            }
            return v;
        }

        static JsonObject Schema()=>JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["army_upkeep"].OpenAiDefinition)!
            ["function"]!["parameters"]!.AsObject();
        static JsonObject Op(JsonObject schema)=>schema["properties"]!["op"]!.AsObject();
        static bool Example(JsonObject schema,string name)=>Op(schema)["examples"] is JsonArray examples &&
            examples.Any(x=>x?.GetValue<string>()==name);
        static string? Preflight(EmpireCompleteHumanView v,string id)=>SimulationOrderToolHandler.ValidateAgainstLiveState(
            new(){ActionId="check",ActionType="cancel_army_movement",Parameters=new(){{"armyGuid",id}}},v);
        static bool Refresh(JsonObject schema,EmpireCompleteHumanView v)
        {
            DynamicActionSchemaPersonalizer.Enrich("army_upkeep",schema,v);
            return Example(schema,"cancel_move");
        }

        run("R288 military inactive destinations cannot advertise a rejected cancel in the ordinary player palette",()=>{
            foreach(int count in new[]{1,2}){
                var v=Page(count);
                var palette=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),true,false);
                var schema=JsonSerializer.SerializeToNode(palette.OpenAiTools)!.AsArray()
                    .Select(t=>t!["function"]!).Single(f=>f["name"]!.GetValue<string>()=="army_upkeep")
                    ["parameters"]!.AsObject();
                string text=Op(schema)["description"]!.GetValue<string>();
                var examples=text.Split(" Live now:",StringSplitOptions.None);
                Assert(Preflight(v,"41")?.Contains("NoActiveMoveToCancel")==true &&
                    examples.Length==2 && examples[0].Contains("cancel_move") &&
                    !examples[1].Split('.')[0].Contains("cancel_move") && !Example(schema,"cancel_move") &&
                    !Example(schema,"continue_routes") && Example(schema,"awake_state") &&
                    text.Contains("HasGoToAction=False blocks cancel_move") && !Op(schema).ContainsKey("enum"),
                    "an explicitly inactive selection became a live cancellation, or its explanation was lost");
            }
            var busy=Page();var army=busy.Military.OwnArmies.Single();var empty=Schema();
            busy.Military.ActiveRansacks=[];
            army.IsLocked=army.OwnCondition.IsLockedByBattle=true;
            Refresh(empty,busy);
            Assert(!Op(empty).ContainsKey("examples") && Op(empty)["description"]!.GetValue<string>()
                .Contains(" Live now: A listed target alone does not prove an active route."),
                "a group with no applicable examples retained an empty recommendation");
        });

        run("R288 military another active army retains its own cancel and continuation on a reused schema",()=>{
            var v=Page(2);
            var schema=Schema();string original=schema.ToJsonString();
            var second=v.Military.OwnArmies[1];
            second.OwnCondition.HasGoToAction=second.OwnCondition.CanFurtherGoToAction=true;
            Assert(Refresh(schema,v) && Preflight(v,"42")==null && Preflight(v,"41")!=null &&
                Example(schema,"continue_routes") &&
                schema["properties"]!["armyIds"]!["examples"]![0]!.GetValue<string>()=="42","mixed group changed");
            second.OwnCondition.CanFurtherGoToAction=false;
            Assert(Refresh(schema,v) && !Example(schema,"continue_routes"),"cancel requires no further step");
            second.OwnCondition.HasGoToAction=false;
            Assert(!Refresh(schema,v) && !Example(schema,"continue_routes"),"stale live cancellation example");
            string once=schema.ToJsonString();
            Assert(!Refresh(schema,v) && once==schema.ToJsonString() && original==Schema().ToJsonString(),
                "refresh retained old choices or modified the shared template");
            second.OwnCondition.HasGoToAction=true;
            Assert(Refresh(schema,v),"new active choice did not return");
        });

        run("R288 military unknown, contradictory, incomplete and legacy route readings keep the prior fallback",()=>{
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Military.OwnArmies[0].OwnCondition.HasGoToAction=null,
                v=>v.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction=null,
                v=>v.Military.OwnArmies[0].OwnCondition.CanFurtherGoToAction=true,
                v=>v.Military.OwnArmiesTotalCount++,v=>v.Military.OwnArmyCount++,
                v=>v.Military.OwnArmies[1].ArmyGuid=41,v=>v.UnavailableSections.Add("Domain9.Military"),
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.LoadId="",v=>v.Meta.BridgeVersion="0.6.19"}){
                var v=Page(2);change(v);
                Assert(Refresh(Schema(),v),"uncertain scope or legacy behavior changed");
            }
        });
    }
}
