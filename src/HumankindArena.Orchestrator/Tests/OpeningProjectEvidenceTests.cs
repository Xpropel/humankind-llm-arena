using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunOpeningProjectEvidenceTests(Action<string,Action> Run)
    {
        Run("Opening comparison distinguishes a claim, a released wonder and its construction",()=>
        {
            var v=FieldView(0);
            var views=new Dictionary<int,EmpireCompleteHumanView>{{0,v}};
            string Sign()=>ScenarioPlan.Fingerprint(views);
            var row=new ArtificialWonderDto {DefinitionName="TestWonder"};
            v.WondersAndProjects=new() {ArtificialWonders={row,new() {DefinitionName="Other"}}};
            var released=Sign();
            row.IsClaimedByViewer=true;
            var claimed=Sign();
            row.IsInConstruction=true;
            row.PlacementSettlementGuid=123;
            var site=Sign();
            Assert(new HashSet<string>{released,claimed,site}.Count==3,"Wonder states collided.");
            row.EmpireWideConstructionIndex=44;
            row.RawProductionTimer=2;
            v.WondersAndProjects.ArtificialWonders.Reverse();
            Assert(Sign()==site,"An allocation, timer or list order broke a reload.");
        });
        Run("Opening comparison binds only observed project participation, own investment and national progress",()=>
        {
            var v=FieldView(0);
            var views=new Dictionary<int,EmpireCompleteHumanView>{{0,v}};
            string Sign()=>ScenarioPlan.Fingerprint(views);
            var row=new EmpireWideConstructionDto {EmpireIndex=0,DefinitionName="Share",ParticipatingSettlementGuids={17,9}};
            var foreign=new EmpireWideConstructionDto {EmpireIndex=1,DefinitionName="Other",VisibleSiteOnly=true};
            var national=new NationalProjectDto {EmpireIndex=0,Family="Home",IsOwnEmpire=true};
            v.WondersAndProjects=new() {EmpireWideConstructions={row,foreign},NationalProjects={national}};
            var state=Sign();
            foreign.InvestedExact=33;
            row.ProjectReference="load-only";
            row.PoolAllocationIndex=3;
            row.ParticipatingSettlementGuids.Add(5);
            Assert(state==Sign(),"Private values, unverified participants or handles entered evidence.");
            row.ParticipantsObserved=true;
            var observed=Sign();
            row.ParticipatingSettlementGuids.Reverse();
            v.WondersAndProjects.EmpireWideConstructions.Reverse();
            Assert(observed==Sign(),"Participant reordering broke a reload.");
            row.ParticipatingSettlementGuids.Remove(9);
            var left=Sign();
            row.InvestedExact=0;
            var zero=Sign();
            national.IterationCount=2;
            Assert(new HashSet<string>{state,observed,left,zero,Sign()}.Count==5,"New project state not signed.");
        });
    }
}
