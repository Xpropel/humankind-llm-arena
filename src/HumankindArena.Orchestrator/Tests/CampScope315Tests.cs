using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampScope315Tests(Action<string,Action> run)
    {
        const string claimed="TerritoryAlreadyClaimed";
        const string adjacent="NoValidAdjacentTerritoryToClaim";

        // Synthetic masks exercise the two disclosure channels. No engine call is made.
        static List<EngineFlags> Flags(string? site=null,string? menu=null) =>
        [
            new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex=site==null?"0x0":"0x1",Names=site==null?[]:[site]},
            new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex=menu==null?"0x0":"0x20",Names=menu==null?[]:[menu]}
        ];

        static (EmpireCompleteHumanView View, FormationMenu Menu) Pair()
        {
            var v=FieldView(1);
            v.Meta.IsAlive=true;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.WorldSeed=null;
            v.Meta.SeatObservationSequence=8;
            var army=FieldIdentity.Army(v,33)!;
            army.Column=army.Row=army.TileIndex=0;
            army.TerritoryIndex=37;
            army.UnitsTotalCount=army.Units.Count;
            army.OwnCondition=new(){OwnRosterVerified=true};
            v.Map.ExploredHexTiles[0].TerritoryIndex=37;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=37,OwnerEmpireIndex=1,Claimed=true,SettlementStatus="Camp"}];
            var q=FormationRoster.Select(v,false,33)!;
            return (v,new FormationMenu{
                Selection=q,Frame=q.FromFrame,
                CurrentSettlementSite=new(){Tile=q.Tile,Frame=q.FromFrame,CreateCamp=Flags(claimed),FoundCity=Flags()},
                Buttons=[new(){Name="CreateCamp",Ready=false,OwnRestrictions=[adjacent],FailureFlags=Flags(menu:adjacent)}]
            });
        }

        static ToolProcessOutcome Read(EmpireCompleteHumanView v,FormationMenu menu) =>
            LiveFormationPanel.ReadAsync(v,1,v.Meta.Turn,"actions:army:33",null,
                (_,_)=>Task.FromResult<FormationMenu?>(menu),default).GetAwaiter().GetResult();

        run("R315 two camp failures on one frame retain distinct inputs and native labels",()=>
        {
            var (v,menu)=Pair();
            var result=Read(v,menu);
            string text=result.Feedback;
            Assert(result.Succeeded && result.AuditedActions.Count==0 &&
                text.Contains("Current site only (0,0), F"+menu.Frame) &&
                text.Contains("found_outpost(mode=direct)") &&
                text.Contains("CreateCamp (convertIntoCity=false): "+claimed) &&
                text.Contains("FoundCity (convertIntoCity=true): None") &&
                text.Contains("CreateCamp | general check failed (no tile selected) | "+adjacent) &&
                text.Contains("Same displayed frame, different inputs.") &&
                text.Contains("This failure concerns the army menu.") &&
                text.Contains("site flags cover mode=direct at (0,0) F"+menu.Frame) &&
                text.Contains("Neither check tests another destination.") &&
                text.Contains("move-and-found order") && text.Contains("No order sent.") &&
                !text.Contains("overrides") && !text.Contains("takes precedence"),
                "The army menu and direct site need separate decisions. "+text);
            menu.Frame++;
            text=Read(v,menu).Feedback;
            Assert(text.Contains("Separate inputs.") && !text.Contains("Same displayed frame") &&
                text.Contains("mode=direct at (0,0) F"+v.Meta.SandboxFrame),"Mismatched clocks were collapsed.");
        });

        run("R315 a missing, clear or filtered camp reading never gains an invented failure",()=>
        {
            var (v,menu)=Pair();
            var site=menu.CurrentSettlementSite!;
            site.CreateCamp=null;
            string text=Read(v,menu).Feedback;
            Assert(text.Contains("CreateCamp (convertIntoCity=false): unavailable") &&
                text.Contains(adjacent) && !text.Contains(claimed) && !text.Contains("different inputs"),
                "A general failure supplied a missing site flag.");
            site.CreateCamp=Flags();
            text=Read(v,menu).Feedback;
            Assert(text.Contains("CreateCamp (convertIntoCity=false): None") &&
                !text.Contains("different inputs") && !text.Contains("placement approved"),
                "An empty site reading became an order result.");
            site.CreateCamp=Flags(claimed);
            var row=menu.Buttons[0];
            row.OwnRestrictions=["TileIsOccupied"];
            row.FailureFlags=Flags("TileIsOccupied");
            text=Read(v,menu).Feedback;
            Assert(text.Contains("general check unknown (no tile selected)") &&
                !text.Contains("TileIsOccupied") && !text.Contains("different inputs"),
                "A filtered general reason resurfaced.");
        });

        run("R315 a foreign, hidden or stale site cannot produce a paired camp explanation",()=>
        {
            foreach(var mismatch in new[]{"tile","frame","load","fog"})
            {
                var (v,menu)=Pair();
                if(mismatch=="tile")menu.CurrentSettlementSite!.Tile=1;
                if(mismatch=="frame")menu.CurrentSettlementSite!.Frame=menu.Frame-1;
                if(mismatch=="load")menu.Selection.LoadId="different";
                if(mismatch=="fog")v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
                var result=Read(v,menu);
                Assert(!result.Succeeded && !result.Feedback.Contains(claimed) &&
                    !result.Feedback.Contains(adjacent) && !result.Feedback.Contains("different inputs"),
                    "Unbound camp reading disclosed for "+mismatch);
            }
        });

        run("R315 a native countdown reading does not certify a camp reset or a decrement schedule",()=>
        {
            var v=FieldView(1);
            v.Meta.IsAlive=true;
            v.Meta.IsEliminationCountdownActive=true;
            foreach(int? value in new int?[]{null,0,2})
            {
                v.Meta.EliminationCountdown=value;
                string text=OccupationReading.Alert(v);
                Assert(text.Contains("EliminationCountdown = "+(value?.ToString()??"unknown")) &&
                    text.Contains("confirms neither a camp reset nor the next decrement time") &&
                    text.Contains("Recheck IsAlive, IsEliminationCountdownActive and EliminationCountdown.") &&
                    !text.Contains("[EMPIRE ELIMINATED]"),"A current reading became a prediction.");
            }
            v.Meta.IsEliminationCountdownActive=false;
            Assert(OccupationReading.Alert(v)=="","An inactive countdown gained a warning.");
            v.Meta.IsEliminationCountdownActive=null;
            Assert(OccupationReading.Alert(v)=="","A missing activity flag gained a warning.");
            v.Meta.IsAlive=false;
            Assert(!OccupationReading.Alert(v).Contains("camp reset"),"A dead seat was prompted to recover.");
        });
    }
}
