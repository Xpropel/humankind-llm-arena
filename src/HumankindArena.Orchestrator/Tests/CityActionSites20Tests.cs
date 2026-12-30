using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private sealed class ActionSitesScript20 : HttpMessageHandler
    {
        internal int Calls;
        internal bool WrongOwner,Malformed;
        internal string? Last;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            Assert(request.RequestUri?.AbsolutePath=="/api/v1/empires/2/city-action-sites" &&
                request.Method==HttpMethod.Post && request.Headers.GetValues("X-Arena-Game").Single()=="fixture" &&
                request.Headers.GetValues("X-Arena-Session").Single()=="current" &&
                request.Headers.GetValues("X-Arena-Turn").Single()=="45","The selected viewer or operation changed.");
            string data=await request.Content!.ReadAsStringAsync(ct);
            Assert(!data.Contains("TileIndex") && !data.Contains("ActionType") && !data.Contains("OrderType"),
                "The caller supplied a forced evaluation or order.");
            var q=JsonSerializer.Deserialize<CityActionSitesQuery>(data)!;
            Last=q.DefinitionName;
            var reply=ActionAnswer20(q);
            if (WrongOwner)reply.Selection.Source.Seat++;
            if (Malformed)reply.Sites=null;
            return new(){Content=new StringContent(JsonSerializer.Serialize(reply))};
        }
    }

    private const string RemoveSite20="ConstructibleAction_RazeDistrict";
    private const string RenovateSite20="ConstructibleActionDefinition_UpgradeAdminCenterVisualAffinity";
    private static CityActionSitesAnswer ActionAnswer20(CityActionSitesQuery query)
    {
        bool raze=query.DefinitionName==RemoveSite20;
        return new(){Selection=JsonSerializer.Deserialize<CityActionSitesQuery>(JsonSerializer.Serialize(query)),
            ActionType=raze?"RazeDistrict":"UpgradeAdminCenterVisualAffinity",ResultFrame=query.Source.Frame+1,
            Sites=[new(){TileIndex=77,DistrictGuid=9007199254740993UL,ConditionFlags=raze?"RazeAdminCenter":null}]};
    }

    private static void RunCityAction20Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Frame(bool raze=true)
        {
            var v=new EmpireCompleteHumanView();
            v.Meta=new(){Turn=45,EmpireIndex=2,IsAlive=true,IsReady=false,GameId="fixture",LoadId="current",
                SandboxFrame=7721,WorldWidth=76,WorldHeight=46,NumberOfMajorEmpires=4,BridgeVersion=ArenaRelease.Current};
            v.Settlements=[new(){SettlementGuid=1350,Status="City",IsAbleToProduce=true,MainTerritoryIndex=3,
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=7,TargetTileIndex=-1,DefinitionName="Queued"}],
                ObservedConstructionQueueLength=1,
                Districts=[new(){DistrictGuid=9007199254740993UL,TileIndex=77,Column=1,Row=1,IsAdministrative=true}],
                AvailableConstructions=[new(){DefinitionName=raze?RemoveSite20:RenovateSite20,
                    Category="ConstructibleAction",IsPositionable=true,IsEmpireWideConstruction=false,
                    IsSharedParticipation=false,IsArtificialWonder=false,ProviderEmpireIndex=-1,IsAvailable=true}]}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=2,SettlementGuid=1350}];
            v.Map.ExploredHexTiles=[new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3,
                VisibilityState=raze?"LiveVisible":"ExploredFogged"}];
            return v;
        }
        static CityActionSitesQuery Pick(EmpireCompleteHumanView v) =>
            CityActionSitesGuard.Select(v,v.Settlements[0],v.Settlements[0].AvailableConstructions[0]);
        static ToolProcessOutcome Inspect(EmpireCompleteHumanView v,ActionSitesScript20 transport,
            string? name=null,string? x=null,string? y=null,string? extra=null)
        {
            using var http=new HttpClient(transport,false){BaseAddress=new Uri("http://offline.invalid/")};
            using var bridge=new BridgeApiClient(http);
            bridge.BindLiveMatch(new(){PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,IsInGame=true});
            bridge.BindPlayerTurn(45);
            var args=new Dictionary<string,string>{{"cityId","1350"},{"previewItem",name??v.Settlements[0].AvailableConstructions[0].DefinitionName}};
            if (x!=null)args["x"]=x;
            if (y!=null)args["y"]=y;
            if (extra!=null)args[extra]="true";
            return new InspectionAndMetaToolHandler().ExecuteAsync(new(45,2,new(),bridge,null!,null!),
                new(){Name="map_city",Id="check"},TurnToolCatalog.AllSpecs["map_city"],args,v,default).GetAwaiter().GetResult();
        }

        Run("Cursor20. A city action selects only the original menu row and ordered queue in this player scope",()=>
        {
            Assert(!new CityActionSitesQuery().Bound(new()),"Empty action identity accepted.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex++,v=>v.Meta.GameId="other",v=>v.Meta.LoadId="reload",v=>v.Meta.Turn++,
                v=>v.Meta.IsReady=true,v=>v.Meta.SandboxFrame++,v=>v.Meta.IsAlive=false,
                v=>v.Settlements[0].Status="Camp",v=>v.Settlements[0].IsAbleToProduce=false,
                v=>v.Settlements.Add(v.Settlements[0]),v=>v.Settlements[0].ConstructionQueue[0].ConstructionId++,
                v=>v.Settlements[0].ObservedConstructionQueueLength=null,
                v=>v.Settlements[0].AvailableConstructions[0].IsAvailable=false,
                v=>v.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=1,
                v=>v.Settlements[0].AvailableConstructions[0].IsEmpireWideConstruction=true,
                v=>v.Settlements[0].AvailableConstructions[0].AllowsBoroughExtension=false,
                v=>v.Settlements[0].AvailableConstructions.Add(v.Settlements[0].AvailableConstructions[0]),
                v=>v.UnavailableSections.Add("Domain4.Settlements")})
            {
                var v=Frame();var q=Pick(v);Assert(q!=null && q.Bound(v),"Missing positive selection.");change(v);
                Assert(!q!.Bound(v),"A stale, foreign or ambiguous menu remained selectable.");
            }
        });

        Run("Cursor20. Razing needs sight, renovation needs an explored district still owned by the same city",()=>
        {
            foreach(bool raze in new[]{true,false})
            {
                var v=Frame(raze);var q=Pick(v);var answer=ActionAnswer20(q);
                Assert(answer.InScope(q,v),"An authorized site was dropped.");
                var h=v.Map.ExploredHexTiles[0];
                h.VisibilityState="Unexplored";Assert(!answer.InScope(q,v),"Unexplored cell shown.");
                h.VisibilityState="ExploredFogged";
                Assert(answer.InScope(q,v)!=raze,"Mixed the two original visibility prerequisites.");
                h.VisibilityState="LiveVisible";
                v.Settlements[0].Districts[0].IsAdministrative=false;
                Assert(answer.InScope(q,v)==raze,"A non-administrative district was substituted.");
                v.Settlements[0].Districts[0].IsAdministrative=true;
                v.Map.ExploredTerritories[0].OwnerEmpireIndex=1;
                Assert(!answer.InScope(q,v),"Foreign district shown.");
            }
            foreach(var change in new Action<CityActionSitesAnswer>[]{
                a=>a.Selection.Source.Load="other",a=>a.Selection.Source.Seat++,a=>a.Selection.SettlementGuid++,
                a=>a.Selection.DefinitionName="Different",a=>a.ResultFrame--,a=>a.ResultFrame=null,
                a=>a.Sites=null,a=>a.Sites.Add(a.Sites[0]),a=>a.Sites[0].TileIndex=null,
                a=>a.Sites[0].DistrictGuid++,a=>a.Sites[0].ConditionFlags=null,
                a=>a.Sites[0].ConditionFlags="bad\ntext",a=>a.ActionType="Other"})
            {
                var v=Frame();var q=Pick(v);var a=ActionAnswer20(q);a.ResultFrame=7721;change(a);
                Assert(!a.InScope(q,v),"A malformed, stale or recycled site was shown.");
            }
        });

        Run("Cursor20. Read-only map_city uses the correct cursor and never posts, retargets or reveals private identifiers",()=>
        {
            var script=new ActionSitesScript20();
            var raze=Inspect(Frame(),script,x:"1",y:"1");
            Assert(raze.Succeeded && raze.AuditedActions.Count==0 && script.Calls==1 && script.Last==RemoveSite20 &&
                raze.Feedback.Contains("(1,1)") && raze.Feedback.Contains("RazeAdminCenter") &&
                !raze.Feedback.Contains("9007199254740993"),"Raze selection or disclosure failed.");
            var upgrade=Inspect(Frame(false),script);
            Assert(upgrade.Succeeded && upgrade.AuditedActions.Count==0 && script.Calls==2 && script.Last==RenovateSite20 &&
                upgrade.Feedback.Contains("(1,1)") && !upgrade.Feedback.Contains("ConditionFlags"),
                "The renovation reply assumed a condition.");
            var denied=Frame();denied.Settlements[0].AvailableConstructions[0].IsAvailable=false;
            Assert(!Inspect(denied,script).Succeeded && !Inspect(Frame(),script,x:"5",y:"2").Succeeded &&
                !Inspect(Frame(),script,extra:"freeOnly").Succeeded && !Inspect(Frame(),script,extra:"action").Succeeded &&
                script.Calls==2,"Invalid input probed the bridge.");
            script.WrongOwner=true;
            var mismatch=Inspect(Frame(),script);
            Assert(!mismatch.Succeeded && script.Calls==3 && !mismatch.Feedback.Contains("RazeAdminCenter"),
                "A different player supplied the preview.");
            script.WrongOwner=false;script.Malformed=true;
            Assert(!Inspect(Frame(),script).Succeeded && script.Calls==4,"An omitted list became an empty result.");
        });
    }
}
