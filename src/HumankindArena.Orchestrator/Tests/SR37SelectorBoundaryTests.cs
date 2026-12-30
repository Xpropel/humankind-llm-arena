using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSelectorBoundaryTests(Action<string,Action> run)
    {
        run("SR37 selector authority keeps rules aliases, rejects ignored subqueries and preserves native reads",()=>{
            foreach(string section in CurrentRulesPanel.SectionNames)
                Assert(CurrentRulesPanel.SupportsSection(section),"missing section "+section);
            foreach(string section in new[]{"","RPN:food","  Stability ","formulas:science","fame","speed","eras","military","economy"})
                Assert(CurrentRulesPanel.SupportsSection(section),"alias "+section);
            foreach(string invalid in new[]{"ability_fx:builder:builder_industry_mode","typo","status:xyz","rpnx:y"})
                Assert(!CurrentRulesPanel.SupportsSection(invalid),"unknown section "+invalid);
            foreach(string general in new[]{""," overview","full","SUMMARY","index"})
                Assert(!InspectionAndMetaToolHandler.UnknownEmpireSelector("empire",general),"empire "+general);
            Assert(InspectionAndMetaToolHandler.UnknownEmpireSelector("empire","typo") &&
                LiveEmpirePreviewPanel.TryParseSelector("empire","prop:list",out _) &&
                LiveEmpirePreviewPanel.TryParseSelector("empire","status_fx:791",out _) &&
                LiveLateTelemetryPanel.TryParseExtraPreview("diplomacy","ability_fx:Economical:FreeTrade",out _) &&
                !LiveLateTelemetryPanel.TryParseExtraPreview("empire","ability_fx:scientist_science_mode",out _),"native routing");
        });
        run("SR37 selector authority only recovers city mode facts for the requesting seat and frame",()=>{
            string selector="ability_fx:scientist_science_mode";
            for(int k=-1;k<10;k++){
                var v=FieldView(1);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=11;m.EmpireIndex=1;m.NumberOfMajorEmpires=4;
                m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=67;m.SeatObservationSequence=68;m.IsAlive=true;
                v.UnavailableSections.Clear();v.Settlements=[new(){SettlementGuid=801,Status="City"}];
                v.EraAndCulture.AffinityOrientation="Scientist";
                v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=1,Turn=11,SandboxFrame=67,Ability="scientist_science_mode",
                    Targets=[new(){TargetId=801,ToggledOn=false,CityOrderValid=true,CooldownTurns=0,FailureFlags="None"}]};
                var set=v.EraAndCulture.AffinityTargets;
                switch(k){
                    case 0:set.SandboxFrame--;break;
                    case 1:set.Turn--;break;
                    case 2:set.ViewerEmpireIndex=2;break;
                    case 3:set.Targets.Add(set.Targets[0]);break;
                    case 4:set.Ability="builder_industry_mode";break;
                    case 5:v.UnavailableSections.Add("EraAndCulture");break;
                    case 6:m.LoadId="";break;
                    case 7:v.Settlements[0].Status="Camp";break;
                    case 8:m.IsAlive=false;break;
                    case 9:m.SeatObservationSequence=null;break;
                }
                string text=InspectionAndMetaToolHandler.WrongAbilityPanel(v,1,11,selector);
                Assert(text.Contains("WrongAbilityPanel") && text.Contains("cityId=801")== (k<0),"recovery "+k);
                Assert(!InspectionAndMetaToolHandler.WrongAbilityPanel(v,1,11,"ability_fx:bad:scientist_science_mode").Contains("cityId=801"),
                    "unexpected scope");
            }
        });
    }
}