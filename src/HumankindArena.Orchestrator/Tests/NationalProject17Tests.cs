using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNationalProject17Tests(Action<string,Action> Run)
    {
        RunProjectReadTests(Run);
        Run("R275. A skipped wonder preview is distinct from a verified empty list",R275WonderGateTests.Run);
        Run("R275. Unclaimed wonder coordinates stay untested on a proven missing entry",R275UnclaimedXYTests.Run);
        Run("R276. Claim eligibility and city-specific wonder sites use separate tools",CheckWonderLink276);
        const string family="NationalProjectFamily_SatelliteLaunch";
        const string prior="Extension_NationalProject_SatelliteLaunch_Level3";
        const string unrelated="Extension_NationalProject_SpaceRace_Level1";
        static EmpireCompleteHumanView Seat()
        {
            var v=FieldView(1);
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;v.Meta.Turn=356;
            v.Settlements=[new(){SettlementGuid=818,Status="City",Districts={new()
                {DistrictGuid=33293,DefinitionName=prior,TileIndex=2545,Column=37,Row=33}}},
                new(){SettlementGuid=949,Status="City",AvailableConstructions={new(){DefinitionName=unrelated,
                    Category="NationalProject",IsPositionable=true,IsAvailable=false,FailureFlags="NoValidTileInRegion",
                    ValidPlacementTilesTotalCount=0}}}];
            v.WondersAndProjects.NationalProjects.Add(new(){Guid=33292,Family=family,EmpireIndex=1,Level=3,
                IterationCount=3,IsPlacedOnTerrain=false,ExclusionRadius=1,LastCompletionTileIndex=2545,IsOwnEmpire=true});
            return v;
        }

        static DefinitionInspectionRequestDto Query(string name=family,string city="949")=>
            new(){DefinitionType="constructible",DefinitionName=name,ContextCityId=city};

        Run("T356 a family query reads historical observations without offering another project",()=>
        {
            var v=Seat();
            var built=DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionType","constructible"},
                {"definitionName",family},{"contextCityId","949"}},v);
            Assert(built.Request?.DefinitionName==family,"Family rewritten by the tool.");
            string text=EnginePanelInspector.InspectNationalProjectFamily(v,built.Request!)??"";
            Assert(text.Contains("Iteration=`3`") && text.Contains("Level=`3`") && text.Contains("cityId=818") &&
                text.Contains(prior) && text.Contains("LastCompleted=(37,33)") && text.Contains("unknown") &&
                !text.Contains(unrelated) && !text.Contains("Level4") && !text.Contains("placement is the next step"),text);
            string panel=EnginePanelInspector.InspectPanel(v,"wonders",null);
            Assert(panel.Contains(family) && panel.Contains(prior) && !panel.Contains("PoolIndex"),panel);
            Assert(EnginePanelInspector.InspectNationalProjectFamily(v,Query(prior))==null,
                "Individual stage redirected.");
        });

        Run("A stage reference is independent of unlocks, prohibitions, catalogue availability and placement",()=>
        {
            var v=Seat();
            const string next="Extension_Custom_Dlc_Action";
            v.WondersAndProjects.NationalProjectDefinitions.Add(new(){ViewerEmpireIndex=1,Family=family,
                DefinitionName=prior,NationalProjectLevel=17,IsForbidden=true,IsUnlocked=true,
                HasNextProject=true,NextProjectDefinitionName=next});
            v.WondersAndProjects.NationalProjectDefinitions.Add(new(){ViewerEmpireIndex=1,Family=family,
                DefinitionName=next,NationalProjectLevel=0,IsUnlocked=true,IsForbidden=false,HasNextProject=false});
            string Read()=>EnginePanelInspector.InspectNationalProjectFamily(v,Query())??"";
            string card=Read();
            Assert(card.Contains("NextProject="+next) && card.Contains("NationalProjectLevel=0") &&
                card.Contains("IsUnlocked=True IsForbidden=True") && card.Contains("No unique catalogue entry") &&
                !card.Contains(unrelated),card);
            var item=new AvailableConstructionDto{DefinitionName=next,Category="NationalProject",IsAvailable=false,
                FailureFlags="NoValidTileInRegion",ValidPlacementTilesTotalCount=0};
            v.Settlements[1].AvailableConstructions.Add(item);
            card=Read();
            Assert(card.Contains("IsAvailable=False") && card.Contains("PlacementCount=0") &&
                card.Contains("NoValidTileInRegion") && !card.Contains("Level4"),card);
            item.IsAvailable=true;
            item.FailureFlags="None";
            item.ValidPlacementTilesTotalCount=-1;
            card=Read();
            Assert(card.Contains("IsAvailable=True") && card.Contains("PlacementCount=unknown"),card);
        });

        Run("National project observations reject foreign histories, private flags and borrowed family references",()=>
        {
            var v=Seat();
            Assert(EnginePanelInspector.InspectNationalProjectFamily(v,Query(city:"999999"))==null,"Foreign city.");
            Assert(EnginePanelInspector.InspectNationalProjectFamily(v,Query("SatelliteLaunch"))==null,"Inferred alias.");
            var p=v.WondersAndProjects.NationalProjects.Single();
            p.EmpireIndex=2;
            Assert(!NationalProjectReadings.Scoped(v) &&
                EnginePanelInspector.InspectNationalProjectFamily(v,Query())==null,"Cross-seat history.");
            p.EmpireIndex=1;
            var d=new NationalProjectDefinitionDto{ViewerEmpireIndex=2,Family=family,DefinitionName=prior};
            v.WondersAndProjects.NationalProjectDefinitions.Add(d);
            Assert(!NationalProjectReadings.Scoped(v),"Cross-seat science flags.");
            d.ViewerEmpireIndex=1;d.HasNextProject=true;d.NextProjectDefinitionName=unrelated;
            Assert(!NationalProjectReadings.Scoped(v),"Unbound next definition.");
            d.HasNextProject=null;d.NextProjectDefinitionName=null;d.Family="unobserved";
            Assert(NationalProjectReadings.Scoped(v),"Public ruleset stage definition rejected.");
            d.Family=prior;
            Assert(!NationalProjectReadings.Scoped(v),"Stage definition masquerading as family.");
        });

        Run("National project sites require a current owner district and preserve the history separately",()=>
        {
            var v=Seat();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            var h=v.WondersAndProjects.NationalProjects.Single();
            Assert(NationalProjectReadings.Scoped(v),"A valid last completion was lost.");
            h.DistrictGuid=33293;h.TileIndex=2545;
            Assert(!NationalProjectReadings.Scoped(v),"Completed project masquerades as an active district.");
            h.IsPlacedOnTerrain=true;
            Assert(NationalProjectReadings.Scoped(v) && EnginePanelInspector.FormatNationalProjectLine(h,76).Contains("Site=(37,33)"),
                "A confirmed AI site required a second UI observation.");
            h.CurrentTileIndex=0;
            Assert(!NationalProjectReadings.Scoped(v),"Contradictory site accepted.");
            h.CurrentTileIndex=h.TileIndex;h.DistrictGuid=33294;
            Assert(!NationalProjectReadings.Scoped(v),"Unverified district identity accepted.");
            h.DistrictGuid=33293;h.PoolAllocationIndex=4;
            Assert(!NationalProjectReadings.Scoped(v),"A pool slot became a public action reference.");
            h.PoolAllocationIndex=null;
            h.LastCompletionTileIndex=2501;
            Assert(!NationalProjectReadings.Scoped(v),"Unknown historical site exposed.");
            var item=new AvailableConstructionDto{DefinitionName=unrelated,IsEmpireWideConstruction=false,Category="Extension"};
            Assert(!InspectionAndMetaToolHandler.IsNationalProjectDefinition(item),"A prefix overrode native category.");
            item.DefinitionName="CustomStage";item.Category="NationalProject";
            Assert(InspectionAndMetaToolHandler.IsNationalProjectDefinition(item),"An unprefixed native project missed.");
        });

        Run("A zero counter and tile zero survive while absent fields stay unknown",()=>
        {
            var v=Seat();
            var h=v.WondersAndProjects.NationalProjects.Single();
            h.Level=0;h.IterationCount=0;h.CurrentTileIndex=0;h.ExclusionRadius=0;h.IsPlacedOnTerrain=true;
            string line=EnginePanelInspector.FormatNationalProjectLine(h,76);
            Assert(line.Contains("Site=(0,0)") && line.Contains("Level=`0`") && line.Contains("Iteration=`0`") &&
                line.Contains("ExclusionRadius=`0`") && !line.Contains("LastCompleted="),line);
            h.Level=null;h.IterationCount=null;h.CurrentTileIndex=null;h.LastCompletionTileIndex=null;h.IsPlacedOnTerrain=null;
            line=EnginePanelInspector.FormatNationalProjectLine(h,76);
            Assert(line.Contains("Placed=`unknown`") && !line.Contains("Level=") && !line.Contains("Site="),line);
        });

        Run("National project family tool uses the requesting seat, never selects a stage and sends no action",()=>
        {
            var v=Seat();
            var script=new ScriptedObservations();
            using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(http);
            var context=new ToolSessionContext(356,1,new(),bridge,null!,null!);
            ToolProcessOutcome Call(string tool,Dictionary<string,string> args)=>new InspectionAndMetaToolHandler()
                .ExecuteAsync(context,new(){Id="project",Name=tool},TurnToolCatalog.AllSpecs[tool],args,v,default)
                .GetAwaiter().GetResult();
            var card=Call("inspect_definition",new(){{"definitionType","constructible"},{"definitionName",family},{"contextCityId","949"}});
            Assert(card.Succeeded && card.AuditedActions.Count==0 && card.Feedback.Contains(prior) &&
                !card.Feedback.Contains(unrelated),card.Feedback);
            var stale=Call("inspect_definition",new(){{"definitionType","constructible"},{"definitionName",family},{"contextCityId","818999"}});
            Assert(!stale.Succeeded && stale.ErrorCode=="ContextNotOwned","Unknown city reached the family card.");
            var map=Call("map_city",new(){{"cityId","949"},{"previewItem",family}});
            Assert(!map.Succeeded && map.ErrorCode=="ProjectDefinitionRequired" && map.AuditedActions.Count==0 &&
                script.Requests.Count==0,"Family used as a site, lookup or order.");
        });

        Run("One explicit national map selection invokes only the empire-wide placement endpoint",()=>
        {
            var v=ExplicitQueueView(67);
            v.Meta.Turn=356;
            var ac=v.Settlements.Single().AvailableConstructions.Single(a=>a.DefinitionName=="Temple");
            ac.Category="NationalProject";ac.DefinitionName=unrelated;ac.IsAvailable=false;
            ac.FailureFlags="NoValidTileInRegion";
            ac.ValidPlacementTilesTotalCount=1;
            ac.ValidPlacementTiles.Add(new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3});
            var script=new ScriptedObservations();
            script.Add(new WonderPlacementPreviewDto{EmpireIndex=0,LoadId=v.Meta.LoadId,Turn=356,ResultFrame=68,
                RequestStatus="Completed",SettlementGuid=791,DefinitionName=unrelated,ExclusionRadius=1,
                Succeeded=true,ValidTileCount=0,PerSettlement=[new(){SettlementGuid=791,ValidTileCount=0}]});
            using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
            using var bridge=new BridgeApiClient(http);
            var context=new ToolSessionContext(356,0,new(),bridge,null!,null!);
            var card=new InspectionAndMetaToolHandler().ExecuteAsync(context,new(){Id="site",Name="map_city"},
                TurnToolCatalog.AllSpecs["map_city"],new(){{"cityId","791"},{"previewItem",unrelated},{"compact","true"}},
                v,default).GetAwaiter().GetResult();
            Assert(card.Succeeded && card.AuditedActions.Count==0 && card.Feedback.Contains("NativeSites=0") &&
                card.Feedback.Contains("SnapshotOnly=1") && card.Feedback.Contains("NoValidTileInRegion") &&
                !card.Feedback.Contains("open automatically") && ac.ValidPlacementTiles.Count==1 &&
                script.Requests.SequenceEqual(new[]{"POST /api/v1/empires/0/wonder-placement-preview"}),card.Feedback);
        });

        Run("Wonder site and separate tooltip use the same owned tile and remain distinct",()=>
        {
            var v=ExplicitQueueView(100);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="site";v.Meta.LoadId="first";
            v.Meta.Turn=19;v.Meta.SeatObservationSequence=10;v.Meta.WorldWidth=76;v.Meta.WorldHeight=40;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.Meta.IsAlive=true;
            var city=v.Settlements.Single();
            var entry=city.AvailableConstructions.Single(a=>a.DefinitionName=="Temple");
            entry.Category="ArtificialWonder";entry.IsArtificialWonder=true;
            v.WondersAndProjects.ArtificialWonders.Add(new(){DefinitionName="Temple",IsClaimedByViewer=true,Status="Claimed",
                CanPlaceNow=true,PlacementCheckKnown=true,IsInConstruction=false,IsBuilt=false,ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0});
            var hex=new DistrictPlacementOptionDto{TileIndex=77,Column=1,Row=1,TerritoryIndex=3};
            var result=new WonderPlacementPreviewDto{EmpireIndex=0,SettlementGuid=791,DefinitionName="Temple",
                Turn=19,LoadId=v.Meta.LoadId,RequestStatus="Completed",Succeeded=true,ResultFrame=106,
                ValidTileCount=1,ValidTileIndices=[77],ValidTiles=[hex],PerSettlement=[new(){SettlementGuid=791,
                    ValidTileCount=1,ValidTileIndices=[77]}]};
            InspectionAndMetaToolHandler.PlacementRead? Select(Action<WonderPlacementPreviewRequestDto>? change=null)
            {
                return InspectionAndMetaToolHandler.ReadNationalPlacement(v,0,19,"791","Temple",1,1,(_,q,_)=>{
                    change?.Invoke(q);
                    return Task.FromResult<WonderPlacementPreviewDto?>(result);
                },default).GetAwaiter().GetResult();
            }
            var read=Select();
            string? Line(int col=1,int row=1)=>read?.WonderSite?.Format(v,read.Placement,col,row);
            Assert(Line()=="Wonder placement (1,1) | cityId=791 | E0 T19 | Input F100 | Engine F106 | Listed among 1 sites for this city. No separate district tooltip returned. This preview does not confirm an order.",
                "No independent site reading: "+(read?.Failure??"no details"));
            Assert(Line(2)==null && Line(row:2)==null,"Other coordinates.");
            hex.BreakdownRequestStatus="Timeout";
            Assert(Line()==null,"A known request status must keep its dedicated formatter.");
            hex.BreakdownRequestStatus=null;
            v.Meta.SeatObservationSequence=11;Assert(Line()==null,"Reused observation.");v.Meta.SeatObservationSequence=10;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(1);Assert(Line()==null,"Changed clock.");v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=1;Assert(Line()==null,"Different owner.");v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            city.ConstructionQueue[0].TargetTileIndex=77;Assert(Line()==null,"Queued site.");city.ConstructionQueue[0].TargetTileIndex=-1;
            Assert(Select(q=>q.DefinitionName="Other")?.Failure=="ProjectSelectionChanged","Mutated item.");
            Assert(Select(q=>q.SettlementGuid=808)?.Failure=="ProjectSelectionChanged","Mutated city.");
            Assert(Select(q=>q.ExpectedTurn=20)?.Failure=="ProjectSelectionChanged","Mutated cursor turn.");
            Assert(Select(q=>q.LoadId="other")?.Failure=="ProjectSelectionChanged","Mutated cursor load.");
            Assert(Select(_=>v.Meta.SeatObservationSequence=20)?.Failure=="ProjectSelectionChanged","Changed during request.");
            v.Meta.SeatObservationSequence=10;
            result.ValidTilesTruncated=true; Assert(Select()?.Failure!=null,"Partial list.");
            result.ValidTilesTruncated=false;
            result.ResultFrame=99;Assert(Select()?.Failure!=null,"Past result frame.");
            result.ResultFrame=101;result.ValidTileCount=0;result.ValidTileIndices.Clear();result.ValidTiles.Clear();
            result.PerSettlement[0].ValidTileCount=0;result.PerSettlement[0].ValidTileIndices.Clear();
            var empty=Select();
            Assert(empty?.Placement!=null && empty.Placement.Selected==null && empty.WonderSite==null,
                "Invented a site in an empty list.");
        });

        Run("National placement calls only the selected empire-wide cursor and retains the snapshot separately",()=>
        {
            var v=ExplicitQueueView(100);
            var city=v.Settlements.Single();
            var actor=city.AvailableConstructions.Single(a=>a.DefinitionName=="Temple");
            actor.DefinitionName=unrelated;
            actor.Category="NationalProject";
            actor.ValidPlacementTiles=[new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3}];
            actor.ValidPlacementTilesTotalCount=1;
            var result=new WonderPlacementPreviewDto{Succeeded=true,EmpireIndex=0,SettlementGuid=city.SettlementGuid,
                DefinitionName=unrelated,Turn=v.Meta.Turn,ResultFrame=101,LoadId=v.Meta.LoadId,RequestStatus="Completed",
                ExclusionRadius=0,ValidTileCount=0,PerSettlement=[new(){SettlementGuid=city.SettlementGuid,ValidTileCount=0}]};
            int calls=0;
            Task<WonderPlacementPreviewDto?> Read(int seat,WonderPlacementPreviewRequestDto q,CancellationToken _)
            {
                calls++;
                Assert(seat==0 && q.SettlementGuid==791 && q.DefinitionName==unrelated &&
                    q.ExpectedTurn==v.Meta.Turn && q.LoadId==v.Meta.LoadId,"Wrong cursor or unrelated project.");
                return Task.FromResult<WonderPlacementPreviewDto?>(result);
            }
            InspectionAndMetaToolHandler.PlacementRead? Check(string name=unrelated)=>
                InspectionAndMetaToolHandler.ReadNationalPlacement(v,0,v.Meta.Turn,"791",name,1,1,Read,default)
                    .GetAwaiter().GetResult();
            Assert(Check(family)==null && calls==0,"Family chosen automatically.");
            var first=Check();
            Assert(calls==1 && first?.Context?.Contains("NativeSites=0 ExclusionRadius=0")==true &&
                first.Placement?.SnapshotOnlyTiles?.Single().TileIndex==77 && first.Placement.Selected==null &&
                actor.ValidPlacementTiles.Count==1,"Real empty cursor altered the archived candidate list.");
            result.ValidTileCount=1;result.ValidTiles=[actor.ValidPlacementTiles[0]];result.ValidTileIndices=[77];
            result.PerSettlement[0].ValidTileCount=1;result.PerSettlement[0].ValidTileIndices=[77];
            Assert(Check()?.Placement?.Selected?.TileIndex==77,"A confirmed own site was removed.");
            actor.ValidPlacementTiles.Clear();
            Assert(Check()?.Placement?.Build.ValidPlacementTiles.Count==0,"A native-only tile widened the catalogue.");
            result.ResultFrame=99;
            Assert(Check()?.Failure!=null,"Stale frame.");
            result.ResultFrame=101;result.EmpireIndex=2;
            Assert(Check()?.Failure!=null,"Cross-seat reply.");
            result.EmpireIndex=0;result.DefinitionName=prior;
            Assert(Check()?.Failure!=null,"Switched stage.");
            result.DefinitionName=unrelated;result.SettlementGuid=818;
            Assert(Check()?.Failure!=null,"Another city's placement used.");
        });

        Run("A project requires an exact catalogue selection and ordinary placement cannot widen its sites",()=>
        {
            var v=Seat();
            var c=v.Settlements[1];
            var ac=c.AvailableConstructions.Single();
            string invalid=LiveMapDatabase.ExecuteMapCity(v,"949",family,compact:true);
            Assert(invalid.StartsWith("ERROR:") && !invalid.Contains(unrelated),invalid);
            string denied=LiveMapDatabase.ExecuteMapCity(v,"949",unrelated,compact:true);
            Assert(denied.Contains("NoValidTileInRegion") && denied.Contains("IsAvailable=False") &&
                !denied.Contains(family),denied);
            ac.ValidPlacementTiles.Add(new(){TileIndex=2});ac.ValidPlacementTilesTotalCount=1;
            InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(ac,new(){new(){TileIndex=1}});
            Assert(ac.ValidPlacementTiles.Count==0 && ac.ValidPlacementTilesTotalCount==1,
                "A mismatched placement cursor expanded the project or changed its native count.");
        });
    }
}
