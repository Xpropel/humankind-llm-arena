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
