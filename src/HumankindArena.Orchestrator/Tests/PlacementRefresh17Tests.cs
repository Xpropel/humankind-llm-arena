using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using Inspect = HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlacementRefresh17Tests(Action<string,Action> Run)
    {
        Run("R279 fogged district sites preserve the batch and direct the viewer to a current check", () =>
            Assert(RunPlacementHints279(true) == 69, "Incomplete placement checks."));
        RunMapCatalog45Tests(Run);
        RunCityAction20Tests(Run);
        RunQueuedSite47Tests(Run);
        RunPlacementPage310Tests(Run);
        static EmpireCompleteHumanView Frame(int tick=67)
        {
            var v=ExplicitQueueView(tick);
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.Turn=252;
            v.Map.VisibleTileCount=v.Map.ExploredTileCount=1;
            v.Map.TotalWorldTiles=v.Meta.WorldWidth*v.Meta.WorldHeight;
            v.Military.OwnArmies.Clear();
            return v;
        }
        static AvailableConstructionDto Item(EmpireCompleteHumanView view) =>
            view.Settlements[0].AvailableConstructions.Single(c=>c.DefinitionName=="Quarter");
        static DistrictPlacementOptionDto Tile()=>new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3};
        static DistrictPlacementPreviewResponseDto Reply(EmpireCompleteHumanView view,string? issue=null) =>
            new(){Scope=PlacementIdentity.For(view.Meta,view.Settlements.Single()),
                ViewerEmpireIndex=0,SettlementGuid=791,DistrictDefinitionName="Quarter",
                RequestStatus=issue==null?"Completed":"Stale",Succeeded=issue==null,ObservationIssue=issue,
                ResultFrame=issue==null?view.Meta.SandboxFrame:-1,Message="private engine message"};
        static ToolProcessOutcome InspectMap(EmpireCompleteHumanView view,ScriptedObservations script)
        {
            using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(http);
            var context=new ToolSessionContext(252,0,new(),bridge,null!,null!);
            return new Inspect().ExecuteAsync(context,new(){Id="preview",Name="map_city"},TurnToolCatalog.AllSpecs["map_city"],
                new(){["cityId"]="791",["previewItem"]="Quarter",["compact"]="true"},view,default).GetAwaiter().GetResult();
        }

        Run("A missing district entry is not evidence that a previously selected definition changed",()=>
        {
            var v=Frame();
            v.Settlements[0].AvailableConstructions.Remove(Item(v));
            var script=new ScriptedObservations();
            var answer=InspectMap(v,script);
            Assert(!answer.Succeeded && answer.ErrorCode=="PlacementUnverified" &&
                answer.Feedback.Contains("NoCatalogMatch") && answer.Feedback.Contains("791:catalog") &&
                !answer.Feedback.Contains("DefinitionChanged") && script.Requests.Count==0 && answer.AuditedActions.Count==0,
                answer.Feedback);
            v.UnavailableSections.Add("Domain4.Settlements");
            answer=InspectMap(v,script);
            Assert(!answer.Succeeded && answer.Feedback.Contains("CatalogUnavailable") &&
                script.Requests.Count==0 && !answer.Feedback.Contains("791:catalog"),answer.Feedback);
            v=Frame();
            v.Settlements[0].AvailableConstructions.Add(Item(v));
            answer=InspectMap(v,script);
            Assert(!answer.Succeeded && answer.Feedback.Contains("MultipleCatalogMatches") &&
                !answer.Feedback.Contains("DefinitionChanged") && script.Requests.Count==0,answer.Feedback);
        });
        Run("A known extractor is not proof of a city build entry after outpost attachment",()=>
        {
            var v=Frame();
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=64;
            var city=v.Settlements[0];
            city.AvailableConstructions.Remove(Item(v));
            var opt=new DepositDevelopmentOptionDto{ExtractorDefinitionName="Quarter",ResourceName="test_resource",
                DepositIndex=0,TerritoryIndex=3,TileIndex=77,Column=1,Row=1,ExtractionUnlocked=true,
                IsInSettlementCatalog=false,CatalogMatchCount=0,SimulationCatalogMatchCount=0};
            var d=new ResourceDepositDto{DepositIndex=0,TerritoryIndex=3,TileIndex=77,Column=1,Row=1,OwnerEmpireIndex=0,
                ResourceName="test_resource",ExtractorStateKnown=true,HasExtractor=false};
            v.Economy.Resources.Add(new(){HasAppeared=true,MapResourceName="test_resource"});
            city.DepositDevelopmentOptions=[opt];
            var terr=v.Map.ExploredTerritories.Single();
            terr.ExploredResourceDeposits=[d];
            var script=new ScriptedObservations();
            string Read()=>InspectMap(v,script).Feedback;
            var reply=Read();
            Assert(reply.Contains("snapshot=0, simulation=0") && reply.Contains("ExtractionUnlocked=True") &&
                reply.Contains("NoCatalogMatch") && script.Requests.Count==0,reply);
            opt.SimulationCatalogMatchCount=null;
            Assert(!Read().Contains("ExtractionUnlocked"),"Missing simulation evidence became zero.");
            opt.SimulationCatalogMatchCount=1;
            Assert(!Read().Contains("snapshot=0"),"Conflicting lists were merged.");
            opt.SimulationCatalogMatchCount=0;
            terr.SettlementGuid=792;
            Assert(!Read().Contains("ExtractionUnlocked"),"A different city's resource was used.");
            terr.SettlementGuid=791;d.OwnerEmpireIndex=1;
            Assert(!Read().Contains("ExtractionUnlocked"),"Foreign deposit joined.");
            d.OwnerEmpireIndex=0;v.Economy.Resources.Clear();
            Assert(!Read().Contains("ExtractionUnlocked") && script.Requests.Count==0,"Unknown resource joined.");
        });
        Run("Placement19 terrain estimate accounts for lost and shared providers and preserves real zero",()=>
        {
            static EngineFlags Mask(string hex,params string[] names)=>new(){EnumType="FIMSFlags",MaskHex=hex,Names=names};
            var t=Tile();
            t.ExploitationRuleFims=Mask("0x2","Industry");
            var c=new PlacementExploitationDto{TileIndex=78,HasExploitationDistrict=true,
                RawTerrain=new(){Food=2,Industry=3},CurrentExploitFims=Mask("0x1","Food"),
                Providers=[new(){TileIndex=77,ExploitedFims=Mask("0x1","Food")}]};
            t.ExploitationTiles=[c];
            string? Read()=>LiveMapDatabase.PlacementTerrainEstimate(t);
            Assert(Read()=="Food=-2, Industry=+3" && t.ExploitationGain==null && c.TerrainGains==null &&
                LiveMapDatabase.PlacementComponents(t).Contains("Client terrain estimate"),
                "The replaced sole provider was retained, or the estimate changed raw evidence.");
            c.Providers.Add(new(){TileIndex=76,ExploitedFims=Mask("0x1","Food")});
            Assert(Read()=="Food=0, Industry=+3","A shared provider's food was incorrectly lost.");
            c.RawTerrain.Industry=0;
            Assert(Read()=="Food=0, Industry=0","A real zero became unknown.");
            c.RawTerrain.Industry=null;
            Assert(Read()==null,"An unknown terrain value became zero.");
            c.RawTerrain.Industry=0.001f;
            Assert(Read()=="Food=0, Industry=+0.001","A fractional native operand was discarded.");
            c.Providers.Add(c.Providers[0]);
            Assert(Read()==null,"A duplicate provider was counted.");
            c.Providers.Clear();
            Assert(Read()==null,"A missing provider was inferred from the mask.");
            c.HasExploitationDistrict=false;c.CurrentExploitFims=null;c.Providers=null;
            Assert(Read()=="Industry=+0.001","A verified empty tile lost its reading.");
            t.ExploitationRuleFims=Mask("0x100","NewYield");
            Assert(Read()==null,"An unknown ruleset dimension was guessed.");
            t.ExploitationRuleFims=null;
            Assert(Read()==null,"A partially visible area produced an aggregate.");
        });

        Run("Placement19 terrain scope rejects modified raw data, duplicate targets and a provider from another city",()=>
        {
            var v=Frame();var t=Tile();
            var h=new HexTileCompleteState{TileIndex=77,TerritoryIndex=3,VisibilityState="LiveVisible"};
            var a=new HexTileCompleteState{TileIndex=78,TerritoryIndex=3,VisibilityState="ExploredFogged",BaseFims=new(){Food=2}};
            var b=new HexTileCompleteState{TileIndex=79,TerritoryIndex=4,VisibilityState="LiveVisible"};
            var cells=new Dictionary<int,HexTileCompleteState>{{77,h},{78,a},{79,b}};
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=0,SettlementGuid=791},
                new(){TerritoryIndex=4,OwnerEmpireIndex=0,SettlementGuid=791}];
            var mask=new EngineFlags{EnumType="FIMSFlags",MaskHex="0x1",Names=["Food"]};
            t.ExploitationRuleFims=mask;
            var c=new PlacementExploitationDto{TileIndex=78,HasExploitationDistrict=true,CurrentExploitFims=mask,
                RawTerrain=new(){Food=2},Providers=[new(){TileIndex=79,ExploitedFims=mask}]};
            t.ExploitationTiles=[c];
            bool Safe()=>PlayerViewBoundary.SafePlacementComponents(t,h,cells,v);
            Assert(Safe(),"The viewer's own explored territory required real-time vision.");
            c.RawTerrain.Food=3;
            Assert(!Safe(),"Extra POI or renderer yields entered visible terrain.");
            c.RawTerrain.Food=2;
            t.ExploitationTiles.Add(c);Assert(!Safe(),"Duplicate tile accepted.");t.ExploitationTiles.RemoveAt(1);
            v.Map.ExploredTerritories[1].SettlementGuid=792;
            Assert(!Safe(),"Other city's provider entered the projection.");
            v.Map.ExploredTerritories[1].SettlementGuid=791;
            v.Map.ExploredTerritories[1].OwnerEmpireIndex=1;
            Assert(!Safe(),"Foreign provider entered the projection.");
            v.Map.ExploredTerritories[1].OwnerEmpireIndex=0;
            b.VisibilityState="Unexplored";
            Assert(!Safe(),"Hidden provider entered the projection.");
        });

        Run("Placement19 empty site evidence cannot count as a successful overbuild or selected reading",()=>
        {
            var v=Frame();var item=Item(v);item.IsPositionable=true;
            var site=LivePlayerAudit.PlacementChoice.Parse(["--seat","0","--city","791","--definition","Quarter"]);
            LivePlayerAudit.PlacementEvidence Audit(bool replace)=>LivePlayerAudit.ObservePlacementAsync(v,
                site with{Overbuild=replace},(_,_,_)=>Task.FromResult<DistrictPlacementPreviewResponseDto?>(Reply(v)),default)
                .GetAwaiter().GetResult();
            var normal=Audit(false);var overbuild=Audit(true);
            Assert(normal is {Status:"NoEvaluatedSite",EvaluatedSites:0,Fields:null} &&
                overbuild is {Status:"NoOverbuildSite",EvaluatedSites:0,Fields:null},
                "No sites returned a successful observation: "+normal.Status+" / "+overbuild.Status);
        });

        Run("A placement refresh after DispatchUnavailable requires positive pre-dispatch contention evidence",()=>
        {
            foreach(var issue in new[]{"SnapshotBusy","Unknown",null})
            {
                var v=Frame();var latest=Frame(398);
                var miss=Reply(v,"SnapshotBusy");miss.RequestStatus="DispatchUnavailable";miss.ObservationIssue=issue;
                var ok=Reply(latest);ok.ValidTiles=[Tile()];
                var script=new ScriptedObservations();
                script.Add(miss);script.Add(latest);script.Add(ok);
                var result=InspectMap(v,script);bool refresh=issue=="SnapshotBusy";
                Assert(result.Succeeded==refresh && script.Requests.Count==(refresh?3:1) && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains(refresh?"SnapshotBusy":"DispatchUnavailable"),"Blind retry or lost contention evidence.");
            }
        });
        Run("Placement17. Busy observations refresh one full same-seat map and evaluate the selection exactly once more",()=>
        {
            var v=Frame();var latest=Frame(398);
            var allowed=Reply(latest);
            allowed.ValidTiles=[Tile()];
            var script=new ScriptedObservations();
            script.Add(Reply(v,"SnapshotBusy"));script.Add(latest);script.Add(allowed);
            var result=InspectMap(v,script);
            Assert(result.Succeeded && ReferenceEquals(result.UpdatedView,v) &&
                result.AuditedActions.Count==0 && result.Feedback.Contains("SnapshotBusy") &&
                !result.Feedback.Contains("private engine message") && script.Requests.Count==3 &&
                script.Requests[0]=="POST /api/v1/empires/0/placement-preview" && script.Requests[0]==script.Requests[2] &&
                script.Requests[1]=="GET /api/v1/empires/0/human-view?includeHexes=true&fresh=true" &&
                Item(v).ValidPlacementTiles.Count==0 && Item(result.UpdatedView).ValidPlacementTiles.Count==0,
                "Wrong endpoint, merged frame or rejected current result: "+result.Feedback);
        });
        Run("Placement17. A second busy result is final and fight diagnostics are local to this city",()=>
        {
            var v=Frame();var latest=Frame(398);
            latest.Settlements[0].ConstructionQueue[0].FailureFlags="ConstructionInsideBattle";
            var script=new ScriptedObservations();
            script.Add(Reply(v,"SnapshotBusy"));script.Add(latest);script.Add(Reply(latest,"SnapshotBusy"));
            var result=InspectMap(v,script);
            Assert(!result.Succeeded && result.Feedback.Contains("ConstructionInsideBattle") &&
                result.Feedback.Contains("status=SnapshotBusy") && script.Requests.Count==3 &&
                result.AuditedActions.Count==0,result.Feedback);
        });
        Run("Placement17. Never retry after an unbound, unknown, incomplete, terminal or cancelled request",()=>
        {
            var v=Frame();
            foreach(string reason in new[]{"QueueChanged","DefinitionChanged","ScopeChanged","CityUnavailable",
                "SelectionMismatch","arbitrary private reason","WrongViewer","Timeout","Failed","Partial","Legacy"})
            {
                var answer=Reply(v,reason);
                if(reason=="Legacy")answer.ObservationIssue=null;
                if(reason=="WrongViewer")answer.ViewerEmpireIndex=3;
                if(reason=="Timeout")answer.RequestStatus="Timeout";
                if(reason=="Failed")answer.RequestStatus="RequestFailed";
                if(reason=="Partial"){answer.ValidTiles=[Tile()];answer.ObservationIssue="SnapshotBusy";}
                var script=new ScriptedObservations();script.Add(answer);
                var result=InspectMap(v,script);
                Assert(!result.Succeeded && result.ErrorCode=="PlacementUnverified" &&
                    !result.Feedback.Contains("private") && script.Requests.Count==1,"Unsafe retry or diagnostic: "+reason);
            }
            var calls=0;
            try
            {
                Inspect.TryHydrateLivePlacementPreviewAsync(v,0,252,"791","Quarter",null,null,
                    (_,_,_)=>{calls++;return Task.FromResult<DistrictPlacementPreviewResponseDto?>(null);},
                    _=>{calls++;return Task.FromResult<EmpireCompleteHumanView?>(v);},new(true)).GetAwaiter().GetResult();
                throw new Exception("Cancellation was swallowed.");
            }
            catch(OperationCanceledException){Assert(calls==0,"Cancellation sent an HTTP request.");}
        });
        Run("Placement17. A changed frame cannot silently select another city, queue row, control scope or item",()=>
        {
            var v=Frame();
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                a=>a.Meta.GameId="other",a=>a.Meta.LoadId="other",a=>a.Meta.EmpireIndex=2,a=>a.Meta.Turn++,
                a=>a.Meta.SandboxFrame=66,a=>a.Meta.WorldWidth++,a=>a.Settlements[0].SettlementGuid=4531,
                a=>a.Settlements[0].ConstructionQueue[0].ConstructionId++,a=>a.Settlements[0].ConstructionQueue[0].TargetTileIndex++,
                a=>a.Map.ExploredTerritories[0].OwnerEmpireIndex=2,a=>a.Map.HexTilesIncluded=false,
                a=>Item(a).DefinitionName="Alternative",a=>Item(a).IsPositionable=null,a=>Item(a).IsAvailable=false})
            {
                var latest=Frame(398);change(latest);
                int requests=0;
                var result=Inspect.TryHydrateLivePlacementPreviewAsync(v,0,252,"791","Quarter",null,null,
                    (_,_,_)=>{requests++;return Task.FromResult<DistrictPlacementPreviewResponseDto?>(Reply(v,"SnapshotBusy"));},
                    _=>Task.FromResult<EmpireCompleteHumanView?>(latest),default).GetAwaiter().GetResult();
                Assert(requests==1 && result.Placement==null && result.Failure!=null,"A stale selection was rerouted.");
            }
        });
        Run("Placement17. A changed catalog is rechecked but its sites never become evaluated or receive a tooltip",()=>
        {
            var v=Frame();var latest=Frame(398);
            Item(latest).ValidPlacementTiles=[Tile()];Item(latest).ValidPlacementTilesTotalCount=1;
            latest.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            int requests=0;
            var result=Inspect.TryHydrateLivePlacementPreviewAsync(v,0,252,"791","Quarter",1,1,
                (_,req,_)=>
                {
                    Assert(req.BreakdownColumn==1 && req.BreakdownRow==1 && req.DistrictDefinitionName=="Quarter" &&
                        req.Scope.Frame==(requests==0?67:398),"Changed selected coordinates or request frame.");
                    var reply=Reply(requests++==0?v:latest);reply.ResultFrame=398;
                    reply.BreakdownColumn=reply.BreakdownRow=1;
                    reply.SnapshotOnlyTiles=[new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3}];
                    return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                }, _=>Task.FromResult<EmpireCompleteHumanView?>(latest),default).GetAwaiter().GetResult();
            Assert(requests==2 && result.FirstIssue=="CatalogChanged" && result.Placement?.SnapshotOnlyTiles?.Count==1 &&
                result.Placement.Selected==null && result.Placement.Build.ValidPlacementTiles.Count==0,
                "An informational site counted as an evaluated site.");
        });
        Run("Placement17. A hidden or foreign tooltip target does not even initiate a preview",()=>
        {
            foreach(string state in new[]{"foreign","Unexplored"})
            {
                var v=Frame();
                if(state=="foreign")v.Map.ExploredTerritories.Single().OwnerEmpireIndex=2;
                else v.Map.ExploredHexTiles.Single().VisibilityState=state;
                var result=Inspect.TryHydrateLivePlacementPreviewAsync(v,0,252,"791","Quarter",1,1,
                    (_,_,_)=>throw new Exception("Probed a hidden site."),
                    _=>throw new Exception("Fetched an unrelated frame."),default).GetAwaiter().GetResult();
                Assert(result.Failure=="SelectionUnavailable" && result.Placement==null,"Hidden tooltip accepted.");
            }
        });
        Run("Placement17. A newly received observation cannot be reconciled against an older map or foreign selection",()=>
        {
            var v=Frame();
            foreach(int tick in new[]{397,398})
            {
                var latest=Frame(tick);latest.Map.ExploredHexTiles[0].VisibilityState="Unexplored";
                int requests=0;
                var result=Inspect.TryHydrateLivePlacementPreviewAsync(v,0,252,"791","Quarter",1,1,
                    (_,_,_)=>
                    {
                        requests++;
                        var reply=Reply(v);reply.ResultFrame=398;reply.BreakdownColumn=reply.BreakdownRow=1;
                        var tile=Tile();tile.RawTileFims=new(){Money=1};reply.ValidTiles=[tile];
                        return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                    }, _=>Task.FromResult<EmpireCompleteHumanView?>(latest),default).GetAwaiter().GetResult();
                Assert(requests==1 && result.Placement==null && result.Failure==(tick<398?"ScopeChanged":"SelectionMismatch"),
                    "Accepted older map or queried a hidden target.");
            }
        });
        Run("Placement17. ResourceDefinition.Name is bound to a unique revealed map ResourceType without guessing the suffix",()=>
        {
            var v=Frame();var cell=v.Map.ExploredHexTiles.Single();cell.ResourceDepositIndex=0;cell.ResourceDepositName="Resource41";
            cell.VisibilityState="ExploredFogged";
            var tile=Tile();tile.BonusResource="Strategic02";
            bool Accepted()=>Inspect.ProjectLivePlacementTiles(v,[tile],791).Count==1;
            var row=new EmpireResourceStateDto{Name="Strategic02",MapResourceName="Resource41",HasAppeared=true,IsDiscovered=true};
            v.Economy.Resources=[row];Assert(Accepted(),"Matching revealed map and definition keys were treated as stale.");
            row.IsDiscovered=false;Assert(!Accepted(),"Undiscovered deposit accepted.");
            row.IsDiscovered=true;row.MapResourceName="Resource02";Assert(!Accepted(),"Guessed numeric correspondence.");
            row.MapResourceName="Resource41";v.Economy.Resources.Add(row);Assert(!Accepted(),"Ambiguous ledger.");
            v.Economy.Resources=[row];cell.ResourceDepositIndex=-1;Assert(!Accepted(),"Unbound map deposit.");
        });
        Run("Placement17. Queue verification never follows a busy placement with a refresh, another preview or an order",()=>
        {
            var v=Frame();var script=new ScriptedObservations();script.Add(Reply(v,"SnapshotBusy"));
            using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(http);
            var ctx=new ToolSessionContext(v.Meta.Turn,0,new(),bridge,null!,null!);
            var result=new EditableQueueToolHandler().ExecuteAsync(ctx,new(){Id="site",Name="city_queue"},
                TurnToolCatalog.AllSpecs["city_queue"],new(){["cityId"]="791",["op"]="add",["item"]="Quarter",
                    ["x"]="1",["y"]="1"},v,default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="PlacementUnverified" && result.Feedback.Contains("SnapshotBusy") &&
                result.AuditedActions.Count==0 && script.Requests.Count==1 &&
                script.Requests.Single().EndsWith("/placement-preview",StringComparison.Ordinal),result.Feedback);
        });
    }
}
