using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunReligionLookupTests(Action<string,Action> run)
    {
        const string aff="ReligionName07",code="ReligionTenet_Tier2_Tenet03";
        EmpireCompleteHumanView Example(){
            var v=new EmpireCompleteHumanView();
            v.Meta.EmpireIndex=1;v.Meta.Turn=29;v.Meta.SandboxFrame=211;v.Meta.SeatObservationSequence=57;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.Meta.GameId="test";v.Meta.LoadId="test-load";
            v.Meta.IsAlive=true;v.Meta.WorldSeed=null;v.Meta.BridgeVersion=ArenaRelease.Current;v.UnavailableSections=[];
            v.Religion=new(){CurrentTierIndex=1,MaxTenetTierIndex=4,StateReligionIndex=5,IsAtheist=false,IsSecular=false,
                NextTierFailureFlags="None",AvailableReligionAffinityNames=[aff],
                KnownReligions=[new(){ReligionIndex=5,Tier=1,LeaderEmpireIndex=1,ReligionStatus="Active"}],
                TenetTiers=[new(){TierIndex=2,CanChoose=true,FailureFlags="None",FollowersThreshold=43,NumberOfRemainingTenets=1}],
                Tenets=[new(){TierIndex=2,DefinitionName=code,IsAvailable=true,NextTenetCheckKnown=true,ChooseFailureFlags="None"},
                    new(){TierIndex=2,DefinitionName="ReligionTenet_Tier2_Tenet05",IsAvailable=false,OwnerReligionIndex=4},
                    new(){TierIndex=1,DefinitionName="ReligionTenet_Tier1_Tenet01",IsAvailable=true}]};
            return v;
        }
        Dictionary<string,string> Query(string id)=>new(){{"definitionType","tenet"},{"definitionName",id}};
        run("SR37 religion affinity IDs only lead to this viewer's visible tenet catalog",()=>{
            var v=Example();var ctx=new ToolSessionContext(29,1,new ArenaMatchConfig(),null!,null!,null!);
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="probe",Name="inspect_definition"},
                TurnToolCatalog.AllSpecs["inspect_definition"],Query(aff),v,default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="DefinitionTypeMismatch" && result.AuditedActions.Count==0 &&
                ReferenceEquals(result.UpdatedView,v) && result.Feedback.Contains("T29 E1 F211") &&
                result.Feedback.Contains("religionAffinity") && result.Feedback.Contains(aff) &&
                result.Feedback.Contains(code) && result.Feedback.Contains("view_panel(tab=\"religion\")") &&
                !result.Feedback.Contains("ReligionTenet_Tier2_Tenet05") && !result.Feedback.Contains("ReligionTenet_Tier1_Tenet01") &&
                !result.Feedback.Contains("pick_tenet"),"Affinity mismatch must remain read-only and scoped");
        });
        run("SR37 real tenet IDs and unknown affinities retain the ordinary lookup",()=>{
            var v=Example();
            foreach(string id in new[]{code,"ReligionName08","ReligionName","ReligionName070"}){
                var (request,_,error)=DefinitionInspectFormatter.BuildInspectionRequest(Query(id),v);
                Assert(request?.DefinitionType=="tenet" && request.DefinitionName==id && error=="","Ordinary tenet lookup changed");
            }
        });
        foreach(var (label,edit) in new (string,Action<EmpireCompleteHumanView>)[]{
            ("wrong leader",v=>v.Religion.KnownReligions[0].LeaderEmpireIndex=0),
            ("unknown leader",v=>v.Religion.KnownReligions[0].LeaderEmpireIndex=null),
            ("unknown menu",v=>v.Religion.AvailableReligionAffinityNames=null),
            ("not listed",v=>v.Religion.AvailableReligionAffinityNames.Clear()),
            ("collision",v=>v.Religion.Tenets[1].DefinitionName=aff),
            ("case alias",v=>v.Religion.Tenets[0].DefinitionName=aff.ToLowerInvariant()),
            ("duplicate",v=>v.Religion.AvailableReligionAffinityNames.Add(aff.ToLowerInvariant())),
            ("locked tier",v=>v.Religion.TenetTiers[0].CanChoose=false),
            ("unknown check",v=>v.Religion.Tenets[0].NextTenetCheckKnown=null),
            ("foreign claim",v=>v.Religion.Tenets[0].OwnerReligionIndex=4),
            ("no observation",v=>v.Meta.SeatObservationSequence=null),
            ("no time",v=>v.Meta.CapturedAtUtc=default),
            ("incomplete",v=>v.UnavailableSections.Add("Domain7.Religion")),
            ("religion lock",v=>v.Religion.IsSecular=true),
            ("atheism",v=>v.Religion.IsAtheist=true),
            ("duplicate community",v=>v.Religion.KnownReligions.Add(v.Religion.KnownReligions[0])),
            ("stale tier",v=>v.Religion.KnownReligions[0].Tier=2),
            ("unsafe value",v=>v.Religion.Tenets[0].DefinitionName="invalid name"),
            ("different type",v=>v.Religion.Tenets[0].TierIndex=1)})run("SR37 religion lookup "+label,()=>{
                var v=Example();edit(v);
                var result=DefinitionInspectFormatter.BuildInspectionRequest(Query(aff),v);
                Assert(result.Request?.DefinitionName==aff && result.ErrorCode=="","Unbound menu cannot redirect a lookup");
            });
    }
}