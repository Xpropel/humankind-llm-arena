using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunMissingModeTests(Action<string,Action> run)
    {
        foreach(bool science in new[]{true,false})
        run("SR37 missing status remains an error with a separate visible culture action for "+(science?"scientist":"builder"),()=>{
            for(int i=-1;i<12;i++){
                var v=FieldView(1);var m=v.Meta;m.GameId="g";m.LoadId="l";m.Turn=11;m.EmpireIndex=1;m.NumberOfMajorEmpires=4;
                m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=67;m.SeatObservationSequence=68;m.IsAlive=true;
                v.UnavailableSections.Clear();v.Settlements=[new(){SettlementGuid=801,Status="City"}];
                v.EraAndCulture.AffinityOrientation="Scientist";
                v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=1,Turn=11,SandboxFrame=67,Ability="scientist_science_mode",
                    Targets=[new(){TargetId=801,ToggledOn=false,CityOrderValid=true,CooldownTurns=0,FailureFlags="None"}]};
                string key=science?AffinityChoices.Scientist:AffinityChoices.Builder;
                if(!science){
                    v.EraAndCulture.AffinityOrientation="Builder";v.EraAndCulture.AffinityTargets.Ability=key;
                }
                string name="Status_City_"+(science?"ScienceMode":"IndustryMode");
                var ask=new DefinitionInspectionRequestDto{DefinitionType="status",DefinitionName=name};
                var error=new DefinitionInspectionDto{ViewerEmpireIndex=1,GameId="g",LoadId="l",Turn=11,SandboxFrame=67,
                    Succeeded=false,DefinitionType="status",DefinitionName=name,FailureReason="DefinitionNotFound"};
                switch(i){
                    case 0: error.LoadId="other";break;
                    case 1: error.SandboxFrame++;break;
                    case 2: error.CacheHit=true;break;
                    case 3: error.Succeeded=true;break;
                    case 4: ask.DurationTurns=2;break;
                    case 5: ask.ContextCityId="801";break;
                    case 6: error.ViewerEmpireIndex=0;break;
                    case 7: error.Message="AmbiguousDefinition";break;
                    case 8: ask.DefinitionName=error.DefinitionName="Status_Unit_ScienceMode";break;
                    case 9: error.FailureReason="TimedOut";break;
                    case 10: v.Meta.SeatObservationSequence=null;break;
                    case 11: v.UnavailableSections.Add("EraAndCulture");break;
                }
                var text=PlayerLookupRecovery.Hint(ask,error,v,"DefinitionNotFound");
                Assert(i<0?text.Contains("view_panel(tab=\"cultures\")") && text.Contains("cityId=801") &&
                    text.Contains(key) && text.Contains("F67") && !text.Contains("SUCCESS"):text=="","scope "+i);
            }
        });
    }
}