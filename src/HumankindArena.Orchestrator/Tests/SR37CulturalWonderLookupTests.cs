using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCulturalWonderLookupTests(Action<string,Action> run)
    {
        const string key="Extension_ArtificialWonder_Era1_PyramidOfGiza";
        static EmpireCompleteHumanView Sample(){
            var v=FieldView(2);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;m.Turn=14;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=2;m.SandboxFrame=284;m.WorldSeed=null;
            m.SeatObservationSequence=87;v.UnavailableSections.Clear();
            v.WondersAndProjects.ArtificialWonders=[new(){DefinitionName=key,Status="Unclaimed",CanClaimNow=false}];
            return v;
        }
        run("SR37 wonder lookup gives a precise corrective type and keeps the parameter mandatory",()=>{
            var v=Sample();var args=new Dictionary<string,string>{{"definitionName",key}};
            var bad=DefinitionInspectFormatter.BuildInspectionRequest(args,v);
            Assert(bad.Request==null && bad.ErrorCode=="MissingDefinitionType" &&
                bad.Error!.Contains("definitionType=\"constructible\", definitionName=\""+key+"\"") &&
                bad.Error.Contains("CanClaimNow") && args.Count==1 &&
                TurnToolCatalog.AllSpecs["inspect_definition"].RequiredParameters.Contains("definitionType"),
                "typed hint or schema changed");
            args["definitionType"]="constructible";
            var good=DefinitionInspectFormatter.BuildInspectionRequest(args,v);
            Assert(good.Request is {DefinitionType:"constructible",DefinitionName:key} &&
                !v.WondersAndProjects.ArtificialWonders.Single().CanClaimNow,"lookup altered claimability");
        });
        run("SR37 wonder lookup does not manufacture a catalogue entry for a prefix or any extra selector",()=>{
            for(int k=0;k<17;k++){
                var v=Sample();var rows=v.WondersAndProjects.ArtificialWonders;
                var args=new Dictionary<string,string>{{"definitionName",key}};
                switch(k){
                    case 0:rows.Clear();break;
                    case 1:rows.Add(rows[0]);break;
                    case 2:v.Meta.GameId="";break;
                    case 3:v.Meta.LoadId="";break;
                    case 4:v.Meta.SeatObservationSequence=0;break;
                    case 5:v.Meta.WorldSeed=4;break;
                    case 6:v.Meta.EmpireIndex=-1;break;
                    case 7:v.Meta.SandboxFrame=-1;break;
                    case 8:v.UnavailableSections.Add("Wonders");break;
                    case 9:args["definitionName"]=key+"_Other";break;
                    case 10:args["definitionName"]="NaturalWonder_One";break;
                    case 11:args["contextCityId"]="736";break;
                    case 12:args["choiceName"]="other";break;
                    case 13:args["definitionName"]=rows[0].DefinitionName=key+"`";break;
                    case 14:args["definitionName"]=rows[0].DefinitionName="Extension_ArtificialWonder_";break;
                    case 15:rows.Add(new(){DefinitionName=key.ToUpperInvariant()});break;
                    case 16:v.Meta.BridgeVersion="0.6.19";break;
                }
                var bad=DefinitionInspectFormatter.BuildInspectionRequest(args,v);
                Assert(bad.Request==null && bad.Error?.Contains("listed cultural wonder")!=true,"unsupported hint "+k);
            }
        });
    }
}