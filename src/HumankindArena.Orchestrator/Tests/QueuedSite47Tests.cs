using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunQueuedSite47Tests(Action<string,Action> Run)
    {
        const string district="Extension_Base_Food";
        const string different="Extension_Base_PublicOrder";
        static EmpireCompleteHumanView Sample()
        {
            var v=new EmpireCompleteHumanView();
            v.Meta=new(){EmpireIndex=3,Turn=47,IsReady=false,IsAlive=true,NumberOfMajorEmpires=4,
                GameId="fixture",LoadId="current",BridgeVersion=ArenaRelease.Current,SandboxFrame=8039,
                WorldWidth=76,WorldHeight=43};
            var city=new SettlementCompleteState{SettlementGuid=827,Status="City",IsAbleToProduce=true,
                MainTerritoryIndex=38,ObservedConstructionQueueLength=18,Name="Fixture"};
            v.Settlements=[city];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=38,SettlementGuid=827,OwnerEmpireIndex=3}];
            // Only the two documented rows are observed examples. Other slots,
            // construction keys and the catalog entry are synthetic controls.
            for (int i=0;i<18;i++)city.ConstructionQueue.Add(new(){
                QueueIndex=i,ConstructionId=9007199254740993UL+(ulong)i,DefinitionName="Fixture",TargetTileIndex=-1});
            foreach(var (index,x,tile,name,cost,time) in new[]{(2,45,1109,district,438,3),(17,47,1111,different,418,18)})
            {
                var row=city.ConstructionQueue[index];
                row.TargetColumn=x;row.TargetRow=14;row.TargetTileIndex=tile;row.Category="ExtensionDistrict";
                row.DefinitionName=name;row.FailureFlags="None";
                row.Presentation=new(){ProductionCostExact=cost,ProductionInvestedExact=0m,ProductionTurns=1,
                    RemainingProductionTurns=time,FailureFlags="None",Frozen=false,Started=false};
                v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=x,Row=14,TerritoryIndex=38,VisibilityState="LiveVisible"});
            }
            city.AvailableConstructions=[new(){DefinitionName=district,IsAvailable=true,IsPositionable=true,
                IsEmpireWideConstruction=false,IsArtificialWonder=false,IsSharedParticipation=false,AllowsBoroughExtension=true}];
            return v;
        }
        static CityPlacement Preview(EmpireCompleteHumanView v,DistrictPlacementOptionDto? selected=null)
        {
            var s=v.Settlements[0];
            return new(s.SettlementGuid,PlacementIdentity.For(v.Meta,s),s.AvailableConstructions.Single(),null,selected);
        }
        static ToolProcessOutcome Inspect(EmpireCompleteHumanView v,int x,ScriptedObservations script)
        {
            using var http=new HttpClient(script,false){BaseAddress=new Uri("http://offline.invalid")};
            using var bridge=new BridgeApiClient(http);
            var ctx=new ToolSessionContext(47,3,new(),bridge,null!,null!);
            if (v.Settlements[0].AvailableConstructions.Count!=0)
                script.Add(new DistrictPlacementPreviewResponseDto{Scope=Preview(v).Scope,SettlementGuid=827,
                    ViewerEmpireIndex=3,DistrictDefinitionName=district,BreakdownColumn=x,BreakdownRow=14,
                    RequestStatus="Completed",Succeeded=true,ResultFrame=8040});
            return new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="query",Name="map_city"},
                TurnToolCatalog.AllSpecs["map_city"],new(){{"cityId","827"},{"x",x.ToString()},{"y","14"},
                    {"previewItem",district},{"compact","true"}},v,default).GetAwaiter().GetResult();
        }
        Run("Queue47. An existing queue card is separate from a placement pin on that site",()=>
        {
            var v=Sample();var script=new ScriptedObservations();
            var result=Inspect(v,45,script);
            Assert(result.Succeeded && result.AuditedActions.Count==0 && result.Feedback.Contains("[2] (45,14) "+district) &&
                result.Feedback.Contains("No new placement tooltip") &&
                result.Feedback.Contains("QueueFlags=None UIFlags=None Frozen=False Started=False") &&
                result.Feedback.Contains("ProductionCost=438 Invested=0 ProductionTurns=1 RemainingProductionTurns=3") &&
                !result.Feedback.Contains("QueuedValid") && !result.Feedback.Contains("900719925474099") &&
                !result.Feedback.Contains("DistrictGain=[") && script.Requests.Count==1,
                "A queued row disappeared or impersonated a placement estimate.");
            var other=Inspect(v,47,script);
            Assert(other.Succeeded && other.Feedback.Contains("[17] (47,14) has a different queued definition") &&
                !other.Feedback.Contains("Own queue observation") && !other.Feedback.Contains("ProductionCost=418") &&
                other.AuditedActions.Count==0 && script.Requests.Count==2,"The second project supplied figures for the first.");
            v.Settlements[0].AvailableConstructions.Clear();
            var missing=Inspect(v,45,script);
            Assert(!missing.Succeeded && missing.Feedback.Contains("NoCatalogMatch") &&
                missing.Feedback.Contains("ProductionCost=438") && script.Requests.Count==2,
                "A queue-only row became approval for a new site or triggered a new request.");
        });
        Run("Queue47. Do not combine an ambiguous, foreign, stale or already evaluated cell with a queue card",()=>
        {
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.Turn++,v=>v.Meta.LoadId="new",v=>v.Meta.EmpireIndex--,v=>v.Meta.SandboxFrame++,
                v=>v.Settlements[0].ConstructionQueue[2].ConstructionId++,
                v=>v.Settlements[0].ConstructionQueue[2].TargetColumn++,
                v=>v.Settlements[0].ObservedConstructionQueueLength=null,
                v=>v.Settlements[0].ConstructionQueue[3].TargetTileIndex=1109,
                v=>v.Map.ExploredTerritories[0].SettlementGuid++,v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex--,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="Unexplored",v=>v.UnavailableSections.Add("Domain4.Settlements")})
            {
                var v=Sample();var live=Preview(v);change(v);
                Assert(LiveMapDatabase.QueuedSiteCard(v,"827",district,45,14,live)==null,"Unrelated state reused.");
            }
            var frame=Sample();var c=frame.Settlements[0];var row=c.ConstructionQueue[2];
            Assert(LiveMapDatabase.QueuedSiteCard(frame,"827",district,45,14,Preview(frame,new(){TileIndex=1109}))==null,
                "A real placement tooltip would have been overwritten.");
            row.FailureFlags=null;row.Presentation=null;
            string card=LiveMapDatabase.QueuedSiteCard(frame,"827",district,45,14,Preview(frame))??"";
            Assert(card.Contains("QueueFlags=?") && !card.Contains("ProductionCost") && !card.Contains("Frozen=") &&
                !EditableQueueToolHandler.FormatLiveCityQueueTimeline(c,frame).Contains("QueuedValid") &&
                !EnginePanelInspector.InspectPanel(frame,"cities","827:queue").Contains("QueuedValid"),
                "Missing queue evidence turned into success.");
        });
    }
}
