using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityReaudit17Tests(Action<string,Action> Run)
    {
        RunSnapshotFogGroups279(Run);
        const string root="src/HumankindLLMBridge/";
        Run("City reaudit. Local and shared construction providers are distinct from an unavailable attribution",()=>
        {
            var input=new OrderValidationReading[]{new(){ProviderEmpireIndex=-1},new(){ProviderEmpireIndex=0},new()};
            var copy=JsonSerializer.Deserialize<OrderValidationReading[]>(JsonSerializer.Serialize(input))!;
            Assert(copy[0].ProviderEmpireIndex==-1 && copy[1].ProviderEmpireIndex==0 && copy[2].ProviderEmpireIndex==null,
                "A provider ID became a city owner or a default empire.");
            var src=V065Code(root+"SandboxOrderDiagnostics.EngineAccess.cs");
            Assert(src.Contains("providerEmpireIndex.HasValue") && src.Contains("KnownConstructionProvider(viewer,provider)") &&
                   src.Contains("OwnedCity(viewer,settlement)") && !src.Contains("provider!=viewer)continue"),
                   "Settlement diagnostics discarded normal and shared rows or guessed an ambiguous mask.");
        });

        Run("City reaudit. Explored own sites do not imply sight of neighbors, foreign cities or new deposits",()=>
        {
            var v=ExplicitQueueView();
            var s=v.Settlements.Single();
            var ac=s.AvailableConstructions.Single(c=>c.DefinitionName=="Quarter");
            var cell=v.Map.ExploredHexTiles.Single();
            var point=new DistrictPlacementOptionDto{Column=cell.Column,Row=cell.Row,TileIndex=cell.TileIndex,
                TerritoryIndex=cell.TerritoryIndex,RawTileFims=new(){Food=1}};
            cell.BaseFims=new(){Food=1};
            ac.ValidPlacementTiles=[point];
            ac.ValidPlacementTilesTotalCount=1;
            bool Allowed()=>PlayerViewBoundary.HasSafeCityPlacements(v) &&
                InspectionAndMetaToolHandler.ProjectLivePlacementTiles(v,[point],s.SettlementGuid).Count==1;
            foreach(var state in new[]{"LiveVisible","ExploredFogged","Detected"})
            {
                cell.VisibilityState=state;
                Assert(Allowed(),"Lost an explored site with known city and seat.");
                var order=EditableQueueToolHandler.MakeQueuePlan(v,"fog",new(){["op"]="add",["cityId"]="791",
                    ["item"]="Quarter",["x"]="1",["y"]="1"},false).Orders.Single();
                Assert(order.Parameters["tileIndex"]=="77","Changed the selected site.");
            }
            point.Synergies=[new(){TileIndex=78}];
            Assert(!Allowed(),"Unobserved neighbor leaked.");
            v.Map.ExploredHexTiles.Add(new(){TileIndex=78,Column=2,Row=1,TerritoryIndex=3,VisibilityState="ExploredFogged"});
            Assert(!Allowed(),"A fogged neighbor exposed synergy.");
            v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            Assert(Allowed(),"Visible synergy was removed.");
            point.RawTileFims.Food=2;
            Assert(!Allowed(),"A placement carried a private resource modifier.");
            point.RawTileFims.Food=1;
            point.OverallFims=new(){Food=1};
            Assert(!Allowed(),"Shared renderer total was forwarded.");
            point.OverallFims=null;
            point.BonusResource="Unseen";
            Assert(!Allowed(),"An unseen resource reached a preview.");
            point.BonusResource="";
            v.Map.ExploredTerritories[0].SettlementGuid++;
            Assert(!Allowed(),"The selected cell moved to another city.");
            v.Map.ExploredTerritories[0].SettlementGuid--;
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            Assert(!Allowed(),"The selected province changed hands.");
        });

        Run("City reaudit. T92 separates 104 catalog locations from 102 evaluated sites and keeps both fogged coordinates",()=>
        {
            // Reproduce the two observed differences. The remaining overlapping positions are fixtures.
            var v=ExplicitQueueView(130);
            v.Meta.EmpireIndex=1;
            v.Meta.Turn=92;
            var city=v.Settlements.Single();
            city.SettlementGuid=949;
            city.MainTerritoryIndex=45;
            city.AttachedTerritoryIndices=[45];
            city.ConstructionQueue.Clear();
            var item=city.AvailableConstructions.Single(c=>c.DefinitionName=="Quarter");
            item.DefinitionName="Extension_Base_Military";
            item.AllowsBoroughExtension=false;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=45,OwnerEmpireIndex=1,SettlementGuid=949}];
            v.Map.ExploredHexTiles.Clear();
            var answer=new DistrictPlacementPreviewResponseDto{Scope=PlacementIdentity.For(v.Meta,city),Succeeded=true,
                RequestStatus="Completed",ViewerEmpireIndex=1,SettlementGuid=949,DistrictDefinitionName=item.DefinitionName,
                BreakdownColumn=45,BreakdownRow=20,ResultFrame=130,SnapshotOnlyTiles=[]};
            foreach(int i in Enumerable.Range(80,102).Concat(new[]{1565,1342}))
            {
                int x=i%v.Meta.WorldWidth, y=i/v.Meta.WorldWidth;
                var p=new DistrictPlacementOptionDto{TileIndex=i,Column=x,Row=y,TerritoryIndex=45};
                v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=x,Row=y,TerritoryIndex=45,VisibilityState="ExploredFogged"});
                item.ValidPlacementTiles.Add(p);
                if(i==1565 || i==1342)answer.SnapshotOnlyTiles.Add(new(){TileIndex=i,Column=x,Row=y,TerritoryIndex=45});
                else answer.ValidTiles.Add(p);
            }
            item.ValidPlacementTilesTotalCount=item.ValidPlacementTiles.Count;
            CityPlacement? Read()=>InspectionAndMetaToolHandler.ReadCityPreview(v,city,item,
                (_,_,_)=>Task.FromResult<DistrictPlacementPreviewResponseDto?>(answer),CancellationToken.None,45,20)
                .GetAwaiter().GetResult();
            var result=Read();
            Assert(result?.Selected==null && result?.SnapshotOnlyTiles?.Count==2 &&
                result.Build.ValidPlacementTiles.Count==102 && result.Build.ValidPlacementTilesTotalCount==102 &&
                result.Build.ValidPlacementTiles.All(p=>p.TileIndex!=1565 && p.TileIndex!=1342) &&
                item.ValidPlacementTiles.Count==104,"A snapshot discrepancy changed a live count, selection or the source.");
            string screen=LiveMapDatabase.ExecuteMapCity(v,"949",item.DefinitionName,true,false,result);
            Assert(screen.Contains("Snapshot only (2)") && screen.Contains("(45,20)") && screen.Contains("(50,17)") &&
                screen.Contains("site details unconfirmed"),"Missing source distinction: "+screen);
            var extra=answer.SnapshotOnlyTiles[0];
            extra.Column++;
            Assert(Read()==null,"Mismatched snapshot coordinates reached the viewer.");
            extra.Column--;
            answer.SnapshotOnlyTiles.Add(extra);
            Assert(Read()==null,"Duplicate snapshot location accepted.");
            answer.SnapshotOnlyTiles.RemoveAt(2);
            answer.ValidTiles.Add(item.ValidPlacementTiles[^2]);
            Assert(Read()==null,"A snapshot-only site was simultaneously live.");
            answer.ValidTiles.RemoveAt(102);
            var cell=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1565);
            cell.VisibilityState="Unexplored";
            Assert(Read()==null,"An unexplored site was disclosed in the supplementary list.");
            cell.VisibilityState="ExploredFogged";
            answer.SnapshotOnlyTiles=null;
            Assert(Read()?.SnapshotOnlyTiles==null,"A missing native read became a guessed difference.");
        });

        Run("City reaudit. A position seen only in the placement snapshot cannot submit an order",()=>
        {
            var v=ExplicitQueueView();
            var city=v.Settlements.Single();
            var item=city.AvailableConstructions.Single(c=>c.DefinitionName=="Quarter");
            item.ValidPlacementTiles.Add(new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3});
            item.ValidPlacementTilesTotalCount=1;
            var script=new ScriptedObservations();
            using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(http);
            var ctx=new ToolSessionContext(v.Meta.Turn,0,new(),bridge,null!,null!);
            script.Add(new DistrictPlacementPreviewResponseDto{Scope=PlacementIdentity.For(v.Meta,city),
                Succeeded=true,RequestStatus="Completed",ViewerEmpireIndex=0,SettlementGuid=791,
                DistrictDefinitionName="Quarter",ResultFrame=v.Meta.SandboxFrame,
                SnapshotOnlyTiles=[new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3}]});
            var result=new EditableQueueToolHandler().ExecuteAsync(ctx,new(){Id="site",Name="city_queue"},
                TurnToolCatalog.AllSpecs["city_queue"],new(){["cityId"]="791",["op"]="add",["item"]="Quarter",
                    ["x"]="1",["y"]="1"},v,CancellationToken.None).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode=="PlacementUnverified" && result.Feedback.Contains("snapshot") &&
                result.AuditedActions.Count==0 && script.Requests.Count==1 &&
                script.Requests.Single().EndsWith("/placement-preview",StringComparison.Ordinal),result.Feedback);
        });

        Run("City reaudit. A direct purchase sends a site only when the selected construction needs it",()=>
        {
            var v=ExplicitQueueView();
            var cell=v.Map.ExploredHexTiles.Single();
            cell.VisibilityState="ExploredFogged";
            GameActionCommandDto? Pick(string item,bool site)
            {
                var request=new Dictionary<string,string>{{"cityId","791"},{"mode","money"},{"available","true"},{"item",item}};
                if(site){request["x"]="1";request["y"]="1";}
                return SimulationOrderToolHandler.TranslateToBridgeCommand("check","city_buyout",request,v).Cmd;
            }
            var order=Pick("Workshop",false);
            Assert(order?.ActionType=="buyout_available_construction" && !order.Parameters.ContainsKey("tileIndex") &&
                CommandPreFlightSanitizer.SanitizeBatch(v,[order]).SanitizedCommands.Count==1,
                "Non-positionable construction was forced onto a tile.");
            Assert(Pick("Workshop",true)==null && Pick("Quarter",false)==null &&
                Pick("Quarter",true)?.Parameters["tileIndex"]=="77","An invalid or missing site was silently changed.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            Assert(Pick("Quarter",true)==null,"A foreign site entered a direct order.");
        });

        Run("City reaudit. Currency-specific native unlocks and definition restrictions remain independent of price",()=>
        {
            var f=new CatalogBuyoutInputs {SettlementStatus="City",Captured=false,DefinitionAllowsBuyout=true,
                DefinitionAllowsPopulation=true,BuyoutWithMoney=true,BuyoutWithInfluence=true,BuyoutWithPopulation=false,
                MoneyOnly=false,InfluenceOnly=false,BuyConstructionWithInfluence=false};
            var row=new AvailableConstructionDto{BuyoutInputs=f,BuyoutWithMoneyCost=4,CanBeBoughtOutWithPopulation=true};
            Assert(CatalogQuote.MoneyAllowed(row) && CatalogQuote.Currency(row,"Population")==false &&
                CatalogQuote.Currency(row,"Influence")==false,"A real cost or old field bypassed a native restriction.");
            f.BuyoutWithPopulation=null;
            Assert(CatalogQuote.Currency(row,"Population")==null,"An unread unlock became a known denial.");
            f.SettlementStatus="Camp";
            Assert(!CatalogQuote.MoneyAllowed(row) && CatalogQuote.Currency(row,"Influence")==true,
                "Camp and city used one eligibility table.");
            f.MoneyOnly=true;
            Assert(CatalogQuote.Currency(row,"Influence")==false,"A definition-specific restriction was omitted.");
        });

        Run("City reaudit. Research masks, missing workplaces, unknown borders and genuine zeros remain distinct",()=>
        {
            var input=new CurrentTechnologyInfoDto[]{new(),new(){OtherEmpireContributingFlag=-1},
                new(){OtherEmpireContributingFlag=0}};
            var copy=JsonSerializer.Deserialize<CurrentTechnologyInfoDto[]>(JsonSerializer.Serialize(input))!;
            Assert(copy[0].OtherEmpireContributingFlag==null && copy[1].OtherEmpireContributingFlag==-1 &&
                copy[2].OtherEmpireContributingFlag==0,"An all-ones research mask collided with an absent reading.");
            var row=new WorkplaceSlotDto{WorkplaceType="Science",MaxSlots=1};
            Assert(CityReadings.Workforce([row])==null && row.GainPerPopulation==null &&
                CityReadings.Exploration(new TerritoryCompleteState().ExploredRatio)=="?","Unknown measurements became zeros.");
            row.AssignedPopulation=0;
            Assert(CityReadings.Workforce([row])==(0,1,1) && CityReadings.Exploration(0)=="0%" &&
                CityReadings.Workforce([row,row])==null,"A zero workforce was omitted or a duplicate slot was counted twice.");
            var map=V065Code(root+"Extractors/MapAndSettlementExtractor.cs");
            var area=JsonSerializer.Deserialize<TerritoryCompleteState>("{}")!;
            Assert(!area.IsOcean.HasValue && !area.IsNewWorld.HasValue && !area.ExploredRatio.HasValue &&
                !area.TotalTileCount.HasValue,"Unknown territorial classifications became values.");
            Assert(map.Contains("godView ? adj.Transition.ToString() : null") &&
                map.Contains("IsNewWorld = godView ? (bool?)terr.IsNewWorld : null") &&
                map.Contains("IsIsland = godView ? (bool?)terr.IsIsland : null") &&
                map.Contains("bool whole = godView || coverage.AllExplored && exploredRatio==1f") &&
                map.Contains("TotalTileCount = whole ? terr.TileIndexes?.Length : null") &&
                map.Contains("ExploredRatio = whole ? (float?)exploredRatio : null") &&
                V065Code(root+"Extractors/SettlementLegalityFacts.cs").Contains("PublicTimer(info.RemainingCooldown)"),
                "Synthetic terrain labels or unsupported cooldown sentinels reached a model.");
        });

        Run("City reaudit. Inspection overlays preserve the source observation and every unrelated field",()=>
        {
            var v=ExplicitQueueView();
            var city=v.Settlements.Single();
            var baseItem=city.AvailableConstructions[0];
            var item=baseItem.CopyForPlacement();
            item.ValidPlacementTiles.Add(new(){TileIndex=77});
            var overlay=v.ForCatalog(city,[item]);
            Assert(!ReferenceEquals(v,overlay) && !ReferenceEquals(city,overlay.Settlements.Single()) &&
                city.AvailableConstructions.Count>1 && baseItem.ValidPlacementTiles.Count==0 &&
                overlay.Settlements.Single().AvailableConstructions.Single().ValidPlacementTiles.Single().TileIndex==77 &&
                overlay.Meta==v.Meta && city.SettlementGuid==overlay.Settlements.Single().SettlementGuid,
                "The player observation was edited by a catalog preview.");
            var wonder=new ArtificialWonderDto{DefinitionName="example",ProductionInvestedRatio=0.125m};
            var tenet=new TenetDto();
            var civic=new CivicChoiceDto();
            Assert(wonder.WithInspectedEffects(["one"]).ProductionInvestedRatio==0.125m &&
                tenet.WithInspectedEffects(["two"]).EffectLines.Single()=="two" &&
                civic.WithInspectedEffects(["three"],["four"]).CostModifierLines.Single()=="four" &&
                baseItem.WithInspectedEffects(["five"]).EffectLines.Single()=="five" &&
                !new[]{wonder.EffectLines,tenet.EffectLines,civic.EffectLines,civic.CostModifierLines,baseItem.EffectLines}
                    .Any(lines=>lines.Count>0),
                "A read-only tooltip changed an unselected observation.");
        });

        Run("City reaudit. Native timers, population charges, fog and spawn masks keep their source",()=>
        {
            string Read(string file)=>V065Code(root+file+".cs");
            var leg=Read("SandboxLegalityAccess");
            var map=Read("Extractors/MapAndSettlementExtractor");
            var district=Read("Extractors/DistrictPlacementDetails");
            var sight=Read("Extractors/SeatMapSight");
            Assert(Read("Extractors/StateExtractorCore").Contains("IsOwnConstructionSite(viewer,tileIndex)"),
                "Placement endowments require exploration and present ownership.");
            var spawn=Read("Extractors/SettlementSpawnFacts");
            Assert(leg.Contains("FiAcPopBuyout?.GetValue(matched)") && !leg.Contains("row.PopulationCost=population.Value") &&
                !map.Contains("c.PopulationBuyoutCost") && district.Contains("GetDistrictBuildTime") &&
                district.Contains("value==0 ? value : null"),"A missing charge or unbounded turn count became a zero.");
            Assert(sight.Contains("BattleDetectionMap") && sight.Contains("world[i] | battle[i]") &&
                !sight.Contains("result.DetectionMap = ReadArray") && map.Contains("NodeFlags.MovingOnRail") &&
                map.Contains("NodeFlags.MovingOnRoad") && Read("Extractors/MapAndSettlementLiveDataHelpers").Contains("GetEmpireBeliefIndex"),
                "Map projection lost the battle detection map or fell back to unfiltered terrain or territory inference.");
            Assert(!spawn.Contains("NotASpawnDistrict") && !spawn.Contains("DescribeFailureFlags") &&
                Read("Orders/SpawnPositionOrders").Contains("EngineFailureFlags"),"A fabricated spawn failure returned.");
        });
    }
}
