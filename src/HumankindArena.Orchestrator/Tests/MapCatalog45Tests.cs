using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Inspect=HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunMapCatalog45Tests(Action<string,Action> run)
    {
        const string unknown="Extension_Base_Commons";
        const string district="Extension_Base_PublicOrder";
        const string garrison="Extension_Base_Military";
        const string action="ConstructibleAction_RazeDistrict";
        static AvailableConstructionDto Entry(string name,string title,bool? extension,bool active=true) => new()
        {
            DefinitionName=name,LocalizedName=title,IsPositionable=true,IsAvailable=active,IsEmpireWideConstruction=false,
            IsSharedParticipation=false,IsArtificialWonder=false,AllowsBoroughExtension=extension,
            ProviderEmpireIndex=-1,Category=extension.HasValue?"ExtensionDistrict":"ConstructibleAction"
        };
        static EmpireCompleteHumanView Sample()
        {
            var v=ExplicitQueueView(7721);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.EmpireIndex=2;v.Meta.Turn=45;
            v.Meta.NumberOfMajorEmpires=4;
            var c=v.Settlements[0];c.Status="City";c.SettlementGuid=1350;c.IsAbleToProduce=true;
            c.AvailableConstructions=[Entry(garrison,"Garrison",false),Entry(district,"Commons Quarter",true),
                Entry(action,"Raze District",null),Entry("Extension_Base_Industry","Makers Quarter",true,false)];
            c.ConstructionQueue.Clear();c.ObservedConstructionQueueLength=0;
            v.Map.ExploredTerritories[0].SettlementGuid=1350;v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            return v;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView view,ScriptedObservations? script,
            string name=unknown,int seat=2,int turn=45)
        {
            using var http=script==null?null:new HttpClient(script){BaseAddress=new Uri("http://offline.invalid")};
            using var bridge=http==null?null:new BridgeApiClient(http);
            var ctx=new ToolSessionContext(turn,seat,new(),bridge!,null!,null!);
            return new Inspect().ExecuteAsync(ctx,new(){Name="map_city",Id="map"},TurnToolCatalog.AllSpecs["map_city"],
                new(){{"cityId","1350"},{"previewItem",name},{"compact","true"}},view,default).GetAwaiter().GetResult();
        }

        run("Map45. The initial miss exposes current own district definitions and no guessed substitute",()=>
        {
            var v=Sample();var script=new ScriptedObservations();
            foreach(var result in new[]{Read(v,script),Read(v,script),Read(v,null)})
            {
                string text=result.Feedback;
                Assert(!result.Succeeded && result.ErrorCode=="PlacementUnverified" && text.Contains("NoCatalogMatch") &&
                    text.Split('\n')[0].Length<=180 && text.Split('\n')[0].Contains("1350:catalog") &&
                    text.Contains(district) && text.Contains("Commons Quarter") && text.Contains(garrison) &&
                    !text.Contains(action) && !text.Contains("Extension_Base_Industry") && !text.Contains("DefinitionChanged") &&
                    !text.Contains("Refresh the city") && !text.Contains("Did you mean") && result.AuditedActions.Count==0,
                    "A guess, unrelated action, locked item or unverified refresh bypassed the city menu.");
            }
            var c=v.Settlements.Single();
            c.AvailableConstructions.RemoveAll(x=>x.DefinitionName==district);
            c.AvailableConstructions.Add(Entry("NewDistrict_FromMenu","Current district",false));
            foreach(var text in new[]{Read(v,script).Feedback,Read(v,null).Feedback})
                Assert(!text.Contains(district) && text.Contains("NewDistrict_FromMenu"),
                    "A missing city option came back through a fixed alias.");
            var unsupported=Read(v,script,action);
            Assert(unsupported.Feedback.Contains("NoDistrictMetadata") && !unsupported.Succeeded &&
                unsupported.AuditedActions.Count==0 && script.Requests.Count==0,"A non-district cursor was probed.");
        });

        run("Map45. Unverified menu identity and unavailable provider evidence do not cross the viewer boundary",()=>
        {
            var v=Sample();var script=new ScriptedObservations();var c=v.Settlements[0];
            var rows=c.AvailableConstructions;
            var own=rows.Single(x=>x.DefinitionName==district);
            own.ProviderEmpireIndex=3;
            rows.Add(Entry(garrison,"Duplicate",false));
            var other=Entry("UnrelatedProject","Hidden project",true);other.IsEmpireWideConstruction=true;rows.Add(other);
            var early=Read(v,script).Feedback;
            Assert(!early.Contains(district) && !early.Contains(garrison) && !early.Contains("UnrelatedProject"),
                "A foreign provider, ambiguous name or unconfirmed project entered the district list.");
            own.ProviderEmpireIndex=-1;
            foreach(var result in new[]{Read(v,null,seat:1),Read(v,script,turn:44)})
                Assert(!result.Succeeded && result.ErrorCode=="MapUnavailable" && !result.Feedback.Contains(district),
                    "The map fallback showed another seat or turn.");
            c.IsAbleToProduce=false;
            Assert(!Read(v,script).Feedback.Contains(district),"Suppressed menu revealed hidden choices.");
            c.IsAbleToProduce=true;v.UnavailableSections.Add("Domain4.Settlements");
            Assert(!Read(v,script).Feedback.Contains(district) && script.Requests.Count==0,
                "An unavailable section supplied choices or a live query.");
        });

        run("Map45. Only the exact subsequent district request reaches the placement reader",()=>
        {
            var v=Sample();var sent=new List<string>();
            Task<DistrictPlacementPreviewResponseDto?> Raw(int seat,DistrictPlacementPreviewRequestDto q,CancellationToken _)
            {
                sent.Add(q.DistrictDefinitionName);return Task.FromResult<DistrictPlacementPreviewResponseDto?>(null);
            }
            void Check(string name)=>Inspect.TryHydrateLivePlacementPreviewAsync(v,2,45,"1350",name,null,null,Raw,
                _=>Task.FromResult<EmpireCompleteHumanView?>(null),default).GetAwaiter().GetResult();
            Check(unknown);Check(action);
            Assert(sent.Count==0,"A stale or unresolved menu name probed the native reader.");
            Check(district);Check(garrison);
            Assert(sent.SequenceEqual(new[]{district,garrison}),"A reviewed option was redirected or a false Boolean was discarded.");
        });
    }
}
