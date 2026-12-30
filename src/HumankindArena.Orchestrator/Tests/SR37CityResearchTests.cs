using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityResearchChecks(Action<string,Action> run)
    {
        run("R276. A completed unlock and another city's listing do not establish a site",StationLink276);
        const string name="Technology_Era1_01",item="Extension_Base_Luxury";
        EmpireCompleteHumanView City()
        {
            var v=FieldView(0);var m=v.Meta;
            m.EmpireIndex=0;m.Turn=6;m.SandboxFrame=986;m.GameId="g";m.LoadId="l";
            m.BridgeVersion=ArenaRelease.Current;m.WorldWidth=76;m.WorldHeight=48;
            v.UnavailableSections.Clear();
            v.Settlements=[new(){SettlementGuid=746,Status="City",IsAbleToProduce=true,AvailableConstructions=[]}];
            v.Technology=new(){QueueObserved=true,QueueSource="Simulation.TechnologyQueue",QueueViewerEmpireIndex=0,
                Queue=[new(){DefinitionName=name,QueueIndex=0,CostExact=9,Cost=9,InvestedScience=6,InvestedScienceExact=6}],
                AllTechnologies=[new(){DefinitionName=name,LocalizedName="Calendar",State="Available",IsInQueue=true,
                    Gauge=new(){ViewerEmpireIndex=0,TechnologyDefinitionName=name,SandboxFrame=986,Turn=6,IndexInQueue=0},
                    CostExact=9,Cost=9,InvestedScienceExact=6,InvestedScience=6,ResearchCostExact=9,ResearchCost=9,
                    NativeUnlocks=[new(){UnlockElementName=item,UnlockType="Constructible",UnlockCategory="Resource"}],
                    UnlockedConstructibles=[item]}]};
            return v;
        }
        string Result(EmpireCompleteHumanView v)=>LiveMapDatabase.MissingCatalogFacts(v,v.Settlements[0],item);
        run("SR37 catalog research distinguishes a queued technology, a resource and actual placement approval",()=>
        {
            var v=City();string note=Result(v);
            Assert(note.Contains("Unlock tech=Technology_Era1_01 (State=Available)") && note.Contains("Calendar lists "+item) &&
                note.Contains("Available for research. Research is incomplete") &&
                note.Contains("Research queue [0] (position 1), invested 6/9 Science") && note.Contains("Recheck city 746"),note);
            var t=v.Technology.AllTechnologies[0];
            t.IsInQueue=false;t.Gauge=null;v.Technology.Queue.Clear();t.State="LockedByEra";t.IsEraLocked=true;
            Assert(Result(v).Contains("blocked by the era") && !Result(v).Contains("Science"),"Era lock lost.");
            t.State="LockedByTechnology";t.IsEraLocked=false;t.IsPrerequisiteLocked=true;
            Assert(Result(v).Contains("prerequisite is unmet"),"Unmet link lost.");
            t.IsPrerequisiteLocked=false;t.State="Completed";t.InvestedScience=9;t.InvestedScienceExact=9;
            Assert(Result(v).Contains("city menu still lacks") && !Result(v).Contains("incomplete"),"Completion invented a site.");
            v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName=item});
            Assert(!Result(v).Contains("Unlock tech="),"Current city already has the facility.");
        });
        run("SR37 catalog research requires one exact native grant and a same-seat progress row",()=>
        {
            foreach(var invalid in new Action<EmpireCompleteHumanView>[] {
                v=>v.Technology.AllTechnologies.Add(v.Technology.AllTechnologies[0]),
                v=>v.Technology.AllTechnologies[0].NativeUnlocks.Add(v.Technology.AllTechnologies[0].NativeUnlocks[0]),
                v=>v.Technology.AllTechnologies[0].NativeUnlocks[0].UnlockType="Resource",
                v=>v.Technology.AllTechnologies[0].NativeUnlocks[0].UnlockElementName="Other",
                v=>v.Technology.AllTechnologies[0].NativeUnlocks[0].UnlockElementName=item.ToLowerInvariant(),
                v=>v.Technology.AllTechnologies[0].State="Unknown",v=>v.Technology.AllTechnologies[0].IsEraLocked=true,
                v=>v.Technology.AllTechnologies[0].IsPrerequisiteLocked=true,v=>v.Settlements.Add(v.Settlements[0]),
                v=>v.Settlements[0].IsAbleToProduce=false,v=>v.Meta.GameId=""})
            {var v=City();invalid(v);Assert(!Result(v).Contains("Unlock tech="),"Wrong link");}
            foreach(var invalid in new Action<TechnologyCompleteState>[]{
                t=>t.QueueViewerEmpireIndex=1,t=>t.QueueSource="other",t=>t.QueueObserved=false,t=>t.Queue[0].QueueIndex=3,
                t=>t.Queue.Add(t.Queue[0]),t=>t.Queue[0].InvestedScienceExact=9,t=>t.Queue[0].Cost=8,
                t=>t.AllTechnologies[0].Gauge.Turn=5,t=>t.AllTechnologies[0].Gauge.ViewerEmpireIndex=3,
                t=>t.AllTechnologies[0].Gauge.SandboxFrame=990,t=>t.AllTechnologies[0].Gauge.IndexInQueue=2,
                t=>t.AllTechnologies[0].CostExact=0,t=>t.AllTechnologies[0].ResearchCostExact=10,
                t=>t.AllTechnologies[0].InvestedScience=null})
            {var v=City();invalid(v.Technology);Assert(!Result(v).Contains("invested") && Result(v).Contains("Research is incomplete"),"Wrong progress");}
        });
    }
}
