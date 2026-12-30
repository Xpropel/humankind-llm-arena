using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunFuelScopeTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=FieldView(1);
            v.Meta.Turn=213;v.Meta.SandboxFrame=701;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Economy.Resources=[new(){Name="AlternateFuel",MapResourceName="Resource18",IsDiscovered=true,
                HasAppeared=true,HaveGodAccess=false,IsStrategic=true,IsResourceUnlocked=false,
                TotalAccessCount=2,TotalAccessCountExact=2m}];
            static ResourceAccessDetailDto Slot()=>new(){Resource="Resource18",ResourceDefinitionName="AlternateFuel",
                MinimalLevelAccessExact=1.125m,OptimalLevelAccessExact=1.125m};
            v.LateWarTelemetry=new(){ViewerEmpireIndex=v.Meta.EmpireIndex,Turn=213,SandboxFrame=701,
                OwnAirInfrastructure=new(){UseAirportResourceAccess=[Slot()]},
                OwnUnitAttritionDetails=[new(){UnitGuid=634,HealResourceAccess=[Slot()]}]};
            v.Military.AirportUseOilPrerequisite=1.125f;
            return v;
        }
        Run("LateSupply11: exact airport and healing keys link to an appeared resource with independent access",()=>
        {
            var v=View();var data=v.LateWarTelemetry;
            var a=UnitResourceScope.Limit(v,data);
            Assert(a.OwnAirInfrastructure.UseAirportResourceAccess.Count==1 &&
                a.OwnUnitAttritionDetails[0].HealResourceAccess.Count==1 &&
                UnitResourceScope.MatchesAirportValue(v,a,1.125m) && !UnitResourceScope.MatchesAirportValue(v,a,1m),
                "Lost a fixed point value or accepted a different display.");
            var body=new StringBuilder();LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(body,a,v);
            var note="AlternateFuel (Resource18) access=2, min=1.125, opt=1.125";
            Assert(body.ToString().Contains(note) && EnginePanelInspector.InspectPanel(v,"military","air").Contains(note) &&
                EnginePanelInspector.TryInspectResource(v,"resource:AlternateFuel",out string detail) &&
                detail.Contains("Airport use requirement") && detail.Contains("ResourceUnlocked=False"),
                "A selected stock or technology condition was replaced by an eligibility claim.");
        });
        Run("LateSupply11: a hidden or ambiguous requirement stays unknown across the resource and airport panels",()=>
        {
            foreach (var change in new Action<EmpireCompleteHumanView>[]
            {
                v=>v.LateWarTelemetry.ViewerEmpireIndex=77,v=>v.LateWarTelemetry.Turn++,
                v=>v.LateWarTelemetry.SandboxFrame++,v=>v.Economy.Resources[0].HaveGodAccess=null,
                v=>v.Economy.Resources[0].IsDiscovered=false,v=>v.Economy.Resources[0].HasAppeared=false,
                v=>v.Economy.Resources[0].Name="Other",v=>v.Economy.Resources[0].MapResourceName="AlternateFuel (Resource18)",
                v=>v.Economy.Resources.Add(new(){Name="AlternateFuel",MapResourceName="Other"}),
                v=>v.Economy.Resources.Add(new(){Name="Other",MapResourceName="Resource18"}),
                v=>v.UnavailableSections.Add("Domain3.Economy")
            })
            {
                var v=View();change(v);
                var data=v.LateWarTelemetry;
                Assert(!UnitResourceScope.MatchesAirportValue(v,data,1.125m),"Unqualified scalar was visible.");
                var body=new StringBuilder();LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(body,data,v);
                Assert(!body.ToString().Contains("AlternateFuel"),"Unqualified row reached the player.");
                var clean=UnitResourceScope.Limit(v,data);
                Assert(clean.OwnAirInfrastructure.UseAirportResourceAccess==null &&
                    clean.OwnUnitAttritionDetails[0].HealResourceAccess==null,"A concealed row became a free requirement.");
            }
        });
        Run("LateSupply11: unknown, empty and measured zero requirements remain distinct",()=>
        {
            var v=View();var source=v.LateWarTelemetry;
            source.OwnAirInfrastructure.UseAirportResourceAccess[0].MinimalLevelAccessExact=0;
            source.OwnAirInfrastructure.UseAirportResourceAccess[0].OptimalLevelAccessExact=0;
            source.OwnUnitAttritionDetails[0].HealResourceAccess=[];
            var data=UnitResourceScope.Limit(v,source);
            Assert(UnitResourceScope.MatchesAirportValue(v,data,0m) &&
                data.OwnUnitAttritionDetails[0].HealResourceAccess.Count==0,"Native zero lost.");
            data.OwnAirInfrastructure.UseAirportResourceAccess=null;
            Assert(UnitResourceScope.Limit(v,data).OwnAirInfrastructure.UseAirportResourceAccess==null &&
                !UnitResourceScope.MatchesAirportValue(v,data,0m),"A missing input created a free requirement.");
        });
    }
}
