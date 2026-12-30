using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRouteUnits11Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=TacticalView(2);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=2,ArmyGuid=101,TileIndex=0,Column=0,Row=0,
                MovementSpeed=4,UnitsTotalCount=2,Units=[new(){UnitGuid=200},new(){UnitGuid=201}]}];
            v.Military.ActiveBattles.Clear();v.Military.VisibleForeignArmies.Clear();
            return v;
        }
        static RouteStepDto Step(int column)=>new(){TileIndex=column,Column=column,Row=0,StepIndex=column-1,
            TurnIndex=1,TransitionFlags="MovingOnRiver",IsExplored=true,TransitionCost=0.25m,TransitionCostRaw=250};
        static RoutePreviewResponseDto Path(EmpireCompleteHumanView v,int target=1)=>new(){
            ViewerEmpireIndex=2,ArmyGuid=101,OriginTileIndex=0,Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,
            PathResultStatus="Success",AStarResultStatus="Success",RequestStatus="Completed",
            EffectiveOptions=new(){MaxTurns=1,AcceptDirectTransition=true},TargetTileIndex=target,
            Succeeded=true,TurnsRequired=1,TotalSteps=target,StepTileIndices=Enumerable.Range(1,target).ToList(),
            Steps=Enumerable.Range(1,target).Select(Step).ToList()};
        static string Read(EmpireCompleteHumanView v,RoutePreviewResponseDto a)=>
            LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies[0],a.TargetTileIndex,0,a);
        static (RoutePreviewRequestDto,RoutePreviewResponseDto,string) Forced(EmpireCompleteHumanView v,int target,int via)
        {
            var q=new RoutePreviewRequestDto{ArmyGuid=101,LoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn,
                ExpectedOriginTileIndex=0,TargetTileIndex=target,Options=new(){MaxTurns=1,ForcedPenultimateTile=via}};
            var a=Path(v,target);
            a.EffectiveOptions!.ForcedPenultimateTile=via;
            return (q,a,System.Text.Json.JsonSerializer.Serialize(new{armyId="101",x=target,y=0,maxTurns=1,forcedPenultimateTile=via}));
        }
        Run("R290 route records a forced origin with one visible leg and no invented cost unit",()=>
        {
            var v=View();var (q,a,args)=Forced(v,1,0);
            foreach(string? status in new string?[]{"Success",null}){
                a.AStarResultStatus=status;
                var route=RouteReading.Capture(v,q,a,args);
                string body=Read(v,a);
                var sent=ToolDeliveryProof.Capture(body,2,v.Meta.Turn,v,v,"map_route",args,route);
                Assert(route is {State:"Confirmed",Origin:0,Destination:1,Via:0,Direct:false,
                        Steps:[{Tile:1,Index:1,Cost:0.25m,NativeScale:true}]} && route.AStar==(status=="Success") &&
                    sent!=null && sent.Route==route && sent.HasFullBody(body) && sent.March==null &&
                    body.Contains("T1 (1,0) · native cost 0.25 (unit unknown) · MovingOnRiver") &&
                    !body.Contains("Projected arrival T") && !body.Contains("before speed scaling") &&
                    ToolDeliveryProof.Capture(body,2,v.Meta.Turn,v,v,"map_route",args+" ",route)?.Route==null,
                    "The read-only single step lost its binding or gained an unsupported unit.");
            }
            var (other,back,reverse)=Forced(v,1,2);
            other.ExpectedOriginTileIndex=back.OriginTileIndex=2;
            v.Military.OwnArmies[0].TileIndex=v.Military.OwnArmies[0].Column=2;
            Assert(RouteReading.Capture(v,other,back,reverse) is {Origin:2,Via:2,Steps:[{Tile:1}]},
                "Only tile zero was accepted as a starting point.");
        });
        Run("R290 route cannot substitute another approach, origin, viewer, load or hidden cell",()=>
        {
            var v=View();var (q,a,args)=Forced(v,1,0);
            var (other,echo,changed)=Forced(v,1,2);
            Assert(RouteReading.Capture(v,other,echo,changed)==null && RouteReading.Capture(v,q,a,changed)==null &&
                RouteReading.Capture(v,q,echo,args)==null,"A matching echo replaced the origin.");
            RouteReading? Capture()=>RouteReading.Capture(v,q,a,args);
            a.OriginTileIndex=2;Assert(Capture()==null,"Wrong origin.");a.OriginTileIndex=0;
            a.ViewerEmpireIndex=1;Assert(Capture()==null,"Wrong viewer.");a.ViewerEmpireIndex=2;
            a.LoadId="other";Assert(Capture()==null,"Wrong load.");a.LoadId=v.Meta.LoadId;
            a.AStarResultStatus="Unset";Assert(Capture()==null,"Direct shortcut on a forced ending.");
            a.AStarResultStatus="Success";
            foreach(int tile in new[]{0,1}){
                v.Map.ExploredHexTiles[tile].VisibilityState="ExploredFogged";
                Assert(Capture()==null,"An unseen tile supplied the leg.");
                v.Map.ExploredHexTiles[tile].VisibilityState="LiveVisible";
            }
        });
        Run("R290 route retains a real prefix and refuses a mismatched penultimate tile",()=>
        {
            var v=View();var (q,a,args)=Forced(v,2,1);
            Assert(RouteReading.Capture(v,q,a,args) is {Via:1,Steps:[{Tile:1},{Tile:2}]} &&
                Read(v,a).Contains("movement ratio 0.25") && Read(v,a).Contains("transition cost before speed scaling 0.25"),
                "The measured prefix or last step changed.");
            var (other,echo,changed)=Forced(v,2,0);
            Assert(RouteReading.Capture(v,other,echo,changed)==null,"The origin displaced a measured approach.");
        });
        Run("R290 route keeps failed and undisclosed searches separate from a confirmed origin",()=>
        {
            var v=View();var (q,a,args)=Forced(v,1,0);
            a.Succeeded=false;a.TotalSteps=0;a.Steps.Clear();a.StepTileIndices.Clear();a.TurnsRequired=null;
            a.AStarResultStatus=a.PathResultStatus="Fail";
            Assert(RouteReading.Capture(v,q,a,args)==null,"A failed search certified the requested approach.");
            a.TerrainOnly=true;a.RequestStatus=a.PathResultStatus=a.AStarResultStatus=null;a.EffectiveOptions=null;
            Assert(RouteReading.Capture(v,q,a,args) is {State:"NoDisclosedPath",Via:null,Steps.Length:0},
                "An undisclosed path acquired applied options.");
            a.TerrainOnly=false;a.RequestStatus="Stale";
            Assert(RouteReading.Capture(v,q,a,args)==null,"A stale request supplied a route.");
        });
        Run("R290 route leaves a forced single-step sea warning outside the separate forecast proof",()=>
        {
            var v=View();var (q,a,args)=Forced(v,1,0);
            v.Meta.WorldSeed=null;v.Meta.SeatObservationSequence=2;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(1);
            var army=v.Military.OwnArmies.Single();army.GoToDestinationTileIndex=1;army.CanLostAtSea=true;
            army.OwnCondition=new(){HasGoToAction=true,OwnRosterVerified=true,IsLockedByBattle=false};
            var tile=v.Map.ExploredHexTiles[1];tile.IsWater=true;tile.MovementType="DeepWater";tile.TerrainType="TerrainType_Ocean";
            var cmd=new GameActionCommandDto{ActionId="sail",ActionType="move_army",Parameters=new(){
                ["armyGuid"]="101",["tileIndex"]="1",["maxTurns"]="1",["forcedPenultimateTile"]="0"}};
            string line=SimulationOrderToolHandler.RemainingSeaRoute(v,army,q,a);
            Assert(line.Contains("LOST_AT_SEA") && SeaRouteForecast.Read(v,army,q,a,cmd,args,line)==null,
                "The hazard banner or its separate evidence policy changed.");
            q.Options!.ForcedPenultimateTile=a.EffectiveOptions!.ForcedPenultimateTile=null;
            cmd.Parameters.Remove("forcedPenultimateTile");
            const string plain="""{"armyId":"101","x":1,"y":0,"maxTurns":1}""";
            Assert(SeaRouteForecast.Read(v,army,q,a,cmd,plain,line) is {DeepTiles:[1]},
                "The ordinary one-step sea proof was lost.");
            a.AStarResultStatus="Unset";
            Assert(RouteReading.Capture(v,q,a,plain) is {Via:null,Direct:true,Steps.Length:1},
                "An unforced direct transition lost its native marker.");
        });
        Run("RouteUnits11 normal A-star labels movement ratio independently of formation speed",()=>
        {
            var v=View();var a=Path(v);
            string text=Read(v,a);
            Assert(text.Contains("T1 (1,0) · movement ratio 0.25 · MovingOnRiver") &&
                text.Contains("Per-step MP spent is unavailable") && !text.Contains("0.25 MP"),text);
            v.Military.OwnArmies[0].MovementSpeed=9;
            Assert(text==Read(v,a),"Step cost was extrapolated from a changing army speed.");
            a.Steps[0].TransitionCost=0;a.Steps[0].TransitionCostRaw=0;
            Assert(Read(v,a).Contains("movement ratio 0 ·"),"A real zero disappeared.");
        });
        Run("RouteUnits11 direct transitions require native Unset, positive request evidence and one direct step",()=>
        {
            var v=View();var a=Path(v);a.AStarResultStatus="Unset";
            string text=Read(v,a);
            Assert(text.Contains("A* result Unset") && text.Contains("transition cost before speed scaling 0.25") &&
                !text.Contains("movement ratio 0.25") && !text.Contains("0.25 MP"),text);
            foreach(bool? direct in new bool?[]{null,false})
            {
                a.EffectiveOptions.AcceptDirectTransition=direct;
                Assert(Read(v,a).Contains("native cost 0.25 (unit unknown)"),"A direct step was invented.");
            }
            var multi=Path(v,2);multi.AStarResultStatus="Unset";
            Assert(Read(v,multi).Contains("native cost 0.25 (unit unknown)"),"Unset alone did not prove a direct path.");
        });
        Run("RouteUnits11 a forced penultimate retains an A-star prefix and a separately evaluated final step",()=>
        {
            var v=View();var a=Path(v,2);
            a.EffectiveOptions.ForcedPenultimateTile=1;
            string text=Read(v,a);
            Assert(text.Contains("(1,0) · movement ratio 0.25") &&
                text.Contains("(2,0) · transition cost before speed scaling 0.25"),text);
            a.EffectiveOptions.ForcedPenultimateTile=0;
            Assert(Read(v,a).Contains("unit unknown") && !Read(v,a).Contains("before speed scaling"),"Wrong via tile.");
            a.EffectiveOptions.ForcedPenultimateTile=1;a.Steps[0].TurnIndex=0;
            Assert(Read(v,a).Contains("unit unknown"),"The appended step must share the arrival index.");
        });
        Run("RouteUnits11 missing native provenance is never inferred from zero, decimal size or route flags",()=>
        {
            var v=View();
            foreach(Action<RoutePreviewResponseDto> remove in new Action<RoutePreviewResponseDto>[] {
                x=>x.AStarResultStatus=null,x=>x.AStarResultStatus="Waiting",x=>x.RequestStatus=null,
                x=>x.EffectiveOptions=null,x=>x.EffectiveOptions.MaxTurns=null,x=>x.Steps[0].TransitionCostRaw=null })
            {
                var a=Path(v);remove(a);
                Assert(Read(v,a).Contains("native cost 0.25 (unit unknown)"),"Invented units.");
                a.Steps[0].TransitionCost=0;a.Steps[0].TransitionCostRaw=a.Steps[0].TransitionCostRaw.HasValue?0:null;
                Assert(Read(v,a).Contains("native cost 0 (unit unknown)"),"Zero was mistaken for an initialized code.");
                a.Steps[0].TransitionCost=null;
                Assert(Read(v,a).Contains("cost unknown"),"Missing cost replaced by zero.");
            }
        });
        Run("RouteUnits11 cursor and world route preserve the same unit, zero, unknown and native tags",()=>
        {
            var v=View();
            var p=new Dictionary<string,string>{{"cursor","Move"},{"armyId","101"},{"units","200"},{"x","1"},
                {"y","0"},{"penultimate","-1"},{"ranged","false"}};
            string? error=ArmyCursorCommands.Read(p,v,false,out var q);
            Assert(error==null && q!=null,"A valid cursor was rejected.");
            static EngineFlags Flags(string kind)=>new(){EnumType=kind,Names=[],MaskHex="0x0"};
            var r=new ArmyCursorAnswer{Selection=q,Frame=v.Meta.SandboxFrame,RequestStatus="Completed",
                ActionAtPosition="Move",ForcedAction="None",PathResult="Success",
                Conditions=[Flags("PathArmyActionConditionFlags")],PathFailures=[Flags("PathArmyActionFailureFlags")],
                ArmyFailures=[Flags("ArmyActionFailureFlags_Part1"),Flags("ArmyActionFailureFlags_Part2")],
                Steps=[new(){Tile=1,TurnIndex=1,Transition="MovingOnRiver",TransitionCost=0.25m,TransitionCostRaw=250}]};
            string? Show()=>ArmyCursorCommands.Describe(v,q!,r);
            const string line="T1 (1,0) · movement ratio 0.25 · MovingOnRiver";
            Assert(Show()?.Contains(line)==true && Read(v,Path(v)).Contains(line) &&
                Show()!.Contains("Per-step MP spent is unavailable"),"Different units on cursor and world path.");
            r.PathResult="Fail";
            Assert(Show()?.Contains("native cost 0.25 (unit unknown)")==true,"A failed cursor became a ratio.");
            r.PathResult="Success";r.Steps[0].TransitionCost=0;r.Steps[0].TransitionCostRaw=0;
            Assert(Show()?.Contains("movement ratio 0 ·")==true,"Cursor zero lost.");
            r.Steps[0].TransitionCost=null;r.Steps[0].TransitionCostRaw=null;
            Assert(Show()?.Contains("cost unknown")==true,"Unknown cursor cost invented.");
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(Show()==null,"A hidden cell gained a movement quote.");
        });
        Run("RouteUnits11 no player, stale or fogged route can reveal a step measurement",()=>
        {
            var v=View();var a=Path(v);
            Assert(Read(v,a).Contains("movement ratio 0.25"),"Missing valid control.");
            a.ViewerEmpireIndex=0;
            Assert(!Read(v,a).Contains("0.25"),"Other player.");
            a.ViewerEmpireIndex=2;a.LoadId="other";
            Assert(!Read(v,a).Contains("0.25"),"Other load.");
            a.LoadId=v.Meta.LoadId;a.Turn=1;
            Assert(!Read(v,a).Contains("0.25"),"Other turn.");
            a.Turn=v.Meta.Turn;v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Read(v,a).Contains("0.25"),"Hidden endpoint.");
            var b=Path(v,2);
            Assert(!Read(v,b).Contains("0.25"),"Hidden intermediate step.");
        });
        Run("RouteUnits11 selected path tools carry consistent player-facing measurement guidance",()=>
        {
            foreach(string t in new[]{"map_route","army_cursor_preview"})
            {
                var spec=TurnToolCatalog.AllSpecs[t];
                Assert(spec.ShortDescription.Contains("movement ratio") &&
                    spec.ShortDescription.Contains("Per-step MP spent is unavailable") &&
                    spec.Cardinality==ToolCardinalityKind.ReadOnlyInspection,"Tool cost unit or inspection status lost.");
            }
            Assert(TurnToolCatalog.AllSpecs["move_army"].ShortDescription.Contains("remaining MP after movement"),
                "The movement tool conflated previews and observed readiness.");
        });
    }
}
