using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLiveBoundaryRegressionTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView Frame(string load = "A")
        {
            var v = BuildBaseEra1View();
            v.Meta.GameId = "same-save";
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.LoadId = load;
            v.Meta.BridgeVersion = "0.6.17";
            v.Military.OwnArmies[0].OwnerEmpireIndex = 0;
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredTileCount = v.Map.VisibleTileCount = 1;
            v.Map.TotalWorldTiles = v.Meta.WorldWidth * v.Meta.WorldHeight;
            v.Map.ExploredHexTiles.Add(new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 3, OwnerEmpireIndex = 0, SettlementGuid = 791 });
            return v;
        }

        static void Discard(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Accepted an out-of-scope response.");
        }

        Run("Wonder snapshots cannot prefill a site verdict before a city-specific preview",()=>{
            var v=Frame();
            var w=new ArtificialWonderDto{DefinitionName="Card",ClaimCheckKnown=true,ClaimFailureFlags="None"};
            Assert(w.ValidPlacementSitesKnown==null && w.ValidPlacementSiteCount==null &&
                !EditableQueueToolHandler.FormatWonderPlacementSiteState(w).Contains("Known=false"),"Missing query became false.");
            v.Meta.BridgeVersion="0.6.20";
            v.WondersAndProjects.ArtificialWonders=[w];
            w.ValidPlacementSitesKnown=false;
            Discard(()=>PlayerViewBoundary.Check(v,0,"same-save"));
            w.ValidPlacementSitesKnown=null;w.ValidPlacementSiteCount=0;
            Discard(()=>PlayerViewBoundary.Check(v,0,"same-save"));
            w.ValidPlacementSiteCount=null;w.ValidPlacementCityCount=0;
            Discard(()=>PlayerViewBoundary.Check(v,0,"same-save"));
        });

        Run("The wonder window hides an era-locked card even alongside ordinary rejection flags",()=>
        {
            var v=Frame();
            var card=new ArtificialWonderDto{DefinitionName="Card",ClaimCheckKnown=true,
                ClaimFailureFlags="ArtificialWonderAlreadyClaimed, ArtificialWonderLockedByEra",Status="Built"};
            v.WondersAndProjects.ArtificialWonders=[card];
            Discard(()=>PlayerViewBoundary.Check(v,0,"same-save"));
            card.ClaimFailureFlags="ArtificialWonderAlreadyClaimed";
            Assert(!PlayerViewBoundary.HiddenWonderCard(card),"A visible but unavailable card was hidden.");
            card.ClaimFailureFlags="NotEnoughWonderCulturalStock";
            Assert(!PlayerViewBoundary.HiddenWonderCard(card),"Low influence cannot hide the card.");
            card.ClaimCheckKnown=false;
            Assert(PlayerViewBoundary.HiddenWonderCard(card),"Missing claim observation became visibility proof.");
        });

        Run("Player count is read from the frame and cannot fall back to a configured lobby count",()=>
        {
            var view=Frame();
            view.Meta.NumberOfMajorEmpires=0;
            Discard(()=>PlayerViewBoundary.Check(view,0,"same-save"));
        });

        Run("Player reads cannot follow a reload of the same save and same turn", () =>
        {
            using var handler = new ScriptedObservations();
            using var http = new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            var game = new GameOverviewDto { GameId = "same-save", IsInGame = true, PluginVersion = "0.6.17", LoadId = "A", Turn = 12 };
            bridge.BindLiveMatch(game);
            bridge.BindPlayerTurn(12);
            Assert(http.DefaultRequestHeaders.GetValues("X-Arena-Session").Single() == "A", "Expected load header.");
            var a = Frame();
            var b = Frame("B");
            Assert(!PlayerViewBoundary.SameFrameScope(a, b), "Do not restore a map across loads.");
            handler.Add(a);
            handler.Add(b);
            EmpireCompleteHumanView? Read() => bridge.GetEmpireHumanViewAsync(0, true, true, default).GetAwaiter().GetResult();
            Assert(Read()!.Meta.LoadId == "A", "Valid player frame.");
            Discard(() => Read());
            Discard(() => bridge.BindPlayerTurn(11));
            game.LoadId = "B";
            Discard(() => bridge.BindLiveMatch(game));
            a.Map.ExploredHexTiles[0].Column = 0;
            Discard(() => PlayerViewBoundary.Check(a, 0, "same-save"));
            a.Map.ExploredHexTiles[0].Column = 1;
            a.MemoryScratchpad.EmpireIndex = 1;
            Discard(() => PlayerViewBoundary.Check(a, 0, "same-save"));
        });

        Run("Order replies must match the viewer, turn, batch, command id and operation even on failure", () =>
        {
            var req = new GameActionBatchRequest { ExpectedTurn = 12, Commands = new() { new() { ActionId = "123", ActionType = "city_queue" } } };
            var res = new GameActionBatchResponse { Turn = 12, TotalCommands = 1, EmpireIndex = 0,
                Results = new() { new() { ActionId = "123", ActionType = "city_queue" } } };
            bool Matches() => PlayerViewBoundary.Matches(0, req, res);
            Assert(Matches() && !PlayerViewBoundary.Matches(1, req, res), "Wrong viewer.");
            res.Turn++;
            Assert(!Matches(), "Stale turn.");
            res.Turn--;
            res.Results[0].ActionType = "diplomacy";
            Assert(!Matches(), "Wrong action type.");
            res.Results[0].ActionType = "city_queue";
            res.Results[0].ActionId = "124";
            Assert(!Matches(), "Wrong command.");
            res.Results.Clear();
            Assert(!Matches(), "Partial result.");
        });

        Run("A unit context refusal needs proof of a changed own selection before a new read-only sample", () =>
        {
            var old = Frame();
            var now = Frame();
            foreach (var v in new[] { old, now })
            {
                v.Meta.SandboxFrame = 10;
                v.Military.OwnArmies = new() { new() { OwnerEmpireIndex = v.Meta.EmpireIndex, ArmyGuid = 4,
                    Units = new() { new() { UnitGuid = 7, DefinitionName = "first" } } } };
            }
            bool Changed() => LivePlayerAudit.UnitSelectionChanged(old, now, 4, 7, "first");
            now.Meta.SandboxFrame++;
            var stack = now.Military.OwnArmies.Single();
            Assert(!Changed(), "The frame advanced with no roster change.");
            stack.ArmyGuid = 8;
            Assert(Changed(), "A transfer invalidated the previous association.");
            stack.Units.Add(stack.Units.Single());
            Assert(!Changed(), "An ambiguous unit cannot confirm a transfer.");
            stack.Units.Clear();
            Assert(Changed(), "The selected unit left the roster.");
            now.Meta.LoadId = "B";
            Assert(!Changed(), "Mixed sessions cannot confirm a change.");
        });

        Run("Live read diagnostics classify failures without copying player text or arbitrary codes", () =>
        {
            var outcome = new ToolProcessOutcome(false, "example-private-name", new(), Frame(), "DefinitionInspectTimedOut");
            Assert(LivePlayerAudit.ReadFailure(outcome, null) == "EvaluationTimeout", "Identify an engine timeout.");
            Assert(LivePlayerAudit.ReadFailure(outcome with { ErrorCode = "private-response" }, null) == "ReadRejected",
                "Do not echo incoming codes.");
            Assert(LivePlayerAudit.ReadFailure(outcome with { Succeeded = true }, "missing") == "MissingUnitReference",
                "A successful empty card should not count as a unit evaluation.");
        });

        Run("Eliminated culture checks require one exact denial on the same seat and no dispatched order",()=>{
            var v=Frame();v.Meta.IsAlive=false;v.Meta.WorldSeed=null;v.Meta.EmpireIndex=1;v.Meta.Turn=39;
            v.UnavailableSections=[];
            const string why="ERROR [EffectTargetUnavailable]: Copy a visible culture, legacy trait, emblematic quarter or unit ID from your cultures panel. For a shared item use effects:<FactionName>:<memberId> with both IDs from the same card.";
            var denial=new ToolProcessOutcome(false,why,new(),v,"EffectTargetUnavailable","cultures");
            bool Expected(ToolProcessOutcome result)=>LivePlayerAudit.ExpectedInactiveCultureDenial(v,result);
            Assert(Expected(denial),"The live culture effect request must be refused.");
            foreach(var changed in new[]{denial with{Feedback=why+" extra"},denial with{Succeeded=true},
                denial with{ErrorCode="DefinitionInspectUnavailable"},denial with{UpdatedView=Frame()},
                denial with{TargetKey="empire"},denial with{AuditedActions=[(new(),new())]}})
                Assert(!Expected(changed),"Failure outside the isolated culture check.");
            v.Meta.IsAlive=true;Assert(!Expected(denial),"An active seat must read its own selection.");
            v.Meta.IsAlive=false;v.UnavailableSections.Add("Domain2.EraAndCulture");
            Assert(!Expected(denial),"Missing information cannot prove denial.");
        });

        Run("Current city sites keep unresolved, empty, complete and malformed native reads distinct",()=>{
            var v=Frame();v.Meta.BridgeVersion="0.6.20";
            var c=new AvailableConstructionDto();
            v.Settlements[0].AvailableConstructions=[c];
            bool Safe()=>PlayerViewBoundary.HasSafeCityPlacements(v);
            Assert(Safe() && c.ValidPlacementTilesTotalCount==null && c.ValidPlacementTilesTruncated==null &&
                c.ValidPlacementTileOrder==null && c.ValidPlacementTilesLimit==null,"Unobserved count was populated.");
            c.ValidPlacementTilesTruncated=false;
            Assert(!Safe(),"Missing data was labelled complete.");
            c.ValidPlacementTilesTotalCount=-1;
            Assert(!Safe(),"Legacy -1 imported as a genuine count.");
            v.Meta.BridgeVersion="0.6.19";
            Assert(Safe(),"Unable to inspect the historical -1/false pair.");
            v.Meta.BridgeVersion="0.6.20";c.ValidPlacementTilesTotalCount=0;c.ValidPlacementTileOrder="EngineTerritoryOrder";
            Assert(Safe() && EditableQueueToolHandler.GetTruePlacementCount(c)==0,"Lost the completed zero-site read.");
            c.ValidPlacementTilesTotalCount=1;
            Assert(!Safe(),"Missing valid site.");
            c.ValidPlacementTilesTruncated=true;c.ValidPlacementTilesLimit=64;
            Assert(!Safe(),"Legacy cap accepted as a current catalog.");
            c.ValidPlacementTilesTruncated=false;c.ValidPlacementTilesLimit=null;
            c.ValidPlacementTiles.Add(new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=3});
            Assert(Safe(),"Known complete one-site list lost.");
            c.ValidPlacementTileOrder=null;
            Assert(!Safe(),"Current list with missing provenance.");
        });

        Run("City catalog rows and totals cannot reveal unknown tiles even in an owned territory", () =>
        {
            var v = Frame();
            var c = new AvailableConstructionDto
            {
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new() { new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3 } }
            };
            v.Settlements[0].AvailableConstructions.Add(c);
            PlayerViewBoundary.Check(v, 0, "same-save");
            c.ValidPlacementTilesTotalCount = 2;
            c.ValidPlacementTilesTruncated = true;
            Discard(() => PlayerViewBoundary.Check(v, 0, "same-save"));
            c.ValidPlacementTilesTruncated = false;
            c.ValidPlacementTiles.Add(new() { TileIndex = 2, Column = 2, Row = 0, TerritoryIndex = 3 });
            Discard(() => PlayerViewBoundary.Check(v, 0, "same-save"));
            v.Map.ExploredHexTiles.Add(new() { TileIndex = 2, Column = 2, TerritoryIndex = 3, VisibilityState = "ExploredFogged" });
            v.Map.ExploredTileCount++;
            PlayerViewBoundary.Check(v, 0, "same-save");
            Assert(InspectionAndMetaToolHandler.ProjectLivePlacementTiles(v,c.ValidPlacementTiles,791).Count==2,
                "An explored, owned placement was removed because the seat lost sight.");
            v.Map.VisibleTileCount++;
            v.Map.ExploredHexTiles[1].VisibilityState = "LiveVisible";
            PlayerViewBoundary.Check(v, 0, "same-save");
        });

        Run("Wonder totals, lists and cached coordinates must describe this load's own visible tiles", () =>
        {
            var v = Frame();
            var city=v.Settlements.Single(s=>s.SettlementGuid==791);
            var source=new AvailableConstructionDto{DefinitionName="Wonder",IsAvailable=true,IsPositionable=true,
                IsEmpireWideConstruction=true,IsArtificialWonder=true};
            city.AvailableConstructions.Add(source);
            var card=new ArtificialWonderDto{DefinitionName="Wonder",Status="Claimed",IsClaimedByViewer=true,
                ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0,PlacementCheckKnown=true,CanPlaceNow=true};
            v.WondersAndProjects.ArtificialWonders=[card];
            var preview = new WonderPlacementPreviewDto
            {
                EmpireIndex = 0, Succeeded = true, DefinitionName = "Wonder", ValidTileCount = 1, SettlementGuid=791,
                LoadId=v.Meta.LoadId, Turn=v.Meta.Turn, ResultFrame=v.Meta.SandboxFrame,
                EngineFimsSortedTileIndices=null, ValidTilesTruncated=false,
                ValidTileIndices = new() { 1 }, ValidTiles = new() { new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3 } },
                PerSettlement = new() { new() { SettlementGuid = 791, ValidTileCount = 1, ValidTileIndices = new() { 1 } } }
            };
            bool Valid() => PlayerViewBoundary.WonderSitesInScope(v, preview);
            Assert(Valid(), "Current own site.");
            preview.SettlementGuid=0;
            Assert(!Valid(),"A whole-empire placement list reached a city cursor.");
            preview.SettlementGuid=791;
            card.Status="Unclaimed";
            Assert(!Valid(),"A claimable card exposed tiles before a claim.");
            card.Status="Claimed";
            card.CanPlaceNow=false;
            Assert(!Valid(),"A denied placement reached the map.");
            card.CanPlaceNow=true;
            city.AvailableConstructions.Add(source);
            Assert(!Valid(),"An ambiguous selection reached the evaluator.");
            city.AvailableConstructions.Remove(source);
            preview.Turn--;
            Assert(!Valid(),"Stale placement turn.");
            preview.Turn++;
            preview.LoadId="B";
            Assert(!Valid(),"Wrong placement load.");
            preview.LoadId=v.Meta.LoadId;
            preview.ResultFrame=null;
            Assert(!Valid(),"Missing placement frame.");
            preview.ResultFrame=v.Meta.SandboxFrame;
            preview.ValidTilesTruncated=true;
            Assert(!Valid(),"Incomplete site list.");
            preview.ValidTilesTruncated=false;
            var wonder = new ArtificialWonderDto { DefinitionName = preview.DefinitionName };
            WonderPlacementSiteRegistry.RecordFromPreview(0, 12, "Wonder", preview, v.Meta.GameId, v.Meta.LoadId);
            Assert(WonderPlacementSiteRegistry.GetOwnCitySites(v, wonder).Count == 1 &&
                WonderPlacementSiteRegistry.GetOwnCitySites(Frame("B"), wonder).Count == 0, "No hints from another load.");
            preview.ValidTileCount++;
            Assert(!Valid(), "Hidden total.");
            preview.ValidTileCount--;
            preview.PerSettlement[0].SettlementGuid = 999;
            Assert(!Valid(), "Foreign city.");
            preview.PerSettlement[0].SettlementGuid = 791;
            v.Map.ExploredHexTiles.Single().VisibilityState = "Detected";
            Assert(Valid(), "A detected, explored site still belongs to this city.");
            v.Map.ExploredTerritories.Single().OwnerEmpireIndex=1;
            Assert(!Valid(), "A lost province cannot keep a placement preview.");
            WonderPlacementSiteRegistry.ClearAllForTesting();
        });
    }
}
