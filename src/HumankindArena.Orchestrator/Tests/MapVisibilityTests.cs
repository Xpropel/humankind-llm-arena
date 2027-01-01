using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapVisibilityTests(Action<string, Action> Run)
    {
        Run("R310 exploration percentages agree at the first prompt, compact index and atlas", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.WorldWidth = 80;
            v.Meta.WorldHeight = 50;
            v.Map.TotalWorldTiles = 4000;
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredTerritories.Clear();
            void Check(int explored, int visible, string expected)
            {
                v.Map.ExploredTileCount = explored;
                v.Map.VisibleTileCount = visible;
                v.Map.DetectedTileCount = visible;
                v.Map.ExploredHexTiles = Enumerable.Range(0, explored).Select(i => new HexTileCompleteState {
                    TileIndex = i, Column = i % 80, Row = i / 80, TerritoryIndex = 3,
                    VisibilityState = i < visible ? "LiveVisible" : "ExploredFogged"
                }).ToList();
                string expectedCounts = $"Explored `{explored}/4000` `{expected}`, LiveVisible `{visible}`";
                var compact = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(v);
                var index = LiveMapDatabase.BuildCompactPromptSpatialIndex(v);
                var atlas = LiveMapDatabase.ExecuteMapAtlas(v, "all", null);
                Assert(compact.Contains(expectedCounts) && index.Contains(expectedCounts) &&
                    !index.Contains("Unlisted coordinates are Unexplored Cloud") &&
                    compact.Contains($"StealthDetected={visible} explored tiles") &&
                    atlas.Contains($"World hex coverage {expected}.") &&
                    atlas.Contains($"Explored `{explored}/4000` hexes | Live Visible `{visible}` | " +
                        $"Grey Fog `{explored-visible}` | Unexplored Cloud `{4000-explored}`"),
                    "Coverage, sight or fog fields disagree for " + explored + " explored cells.");
                if (explored == 3999)
                {
                    string line = V065Prompt(v).Split('\n').Single(l => l.StartsWith("### Spatial Orientation Index (Map `", StringComparison.Ordinal));
                    Assert(line.Contains(expectedCounts) && !line.Contains("100.0%"),
                        "The assembled opening rounded the last unknown cell into full exploration.");
                }
            }
            Check(0, 0, "0.0%");
            Check(1, 1, "<0.1%");
            Check(2000, 10, "50.0%");
            Check(3997, 20, "99.9%");
            Check(3998, 20, ">99.9%");
            Check(3999, 20, ">99.9%");
            Check(4000, 20, "100.0%");
        });
        Run("R310 malformed map totals cannot assert complete exploration", () =>
        {
            void Missing(Action<EmpireCompleteHumanView> change)
            {
                var v = BuildBaseEra1View();
                v.Meta.WorldWidth = 8;
                v.Meta.WorldHeight = 5;
                v.Map.TotalWorldTiles = v.Map.ExploredTileCount = 40;
                v.Map.VisibleTileCount = 4;
                v.Map.HexTilesIncluded = false;
                v.Map.ExploredHexTiles.Clear();
                change(v);
                string line = $"Explored `{v.Map.ExploredTileCount}/unknown` `unknown`, LiveVisible `{v.Map.VisibleTileCount}`";
                var atlas = LiveMapDatabase.ExecuteMapAtlas(v, "all", null);
                Assert(TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(v).Contains(line) &&
                    LiveMapDatabase.BuildCompactPromptSpatialIndex(v).Contains(line) &&
                    !atlas.Contains("World hex coverage ") && atlas.Contains("Unexplored Cloud `unknown`"),
                    "Unverified geometry or contradictory counts supplied a map percentage.");
            }
            Missing(v => v.Map.TotalWorldTiles = 0);
            Missing(v => v.Map.TotalWorldTiles++);
            Missing(v => v.Map.VisibleTileCount = -1);
            Missing(v => v.Map.VisibleTileCount = 41);
            Missing(v => v.Map.ExploredTileCount++);
            Missing(v => v.Map.ExploredTileCount = -1);
            Missing(v => v.Map.HexTilesIncluded = true);
            Missing(v => { v.Meta.WorldWidth = 0; v.Map.ExploredTileCount = v.Map.VisibleTileCount = 1; });
            Missing(v => { v.Meta.WorldWidth = 1 << 30; v.Meta.WorldHeight = 4; });
        });
        Run("Map visibility / resource locations require the viewer's appearance flag", () =>
        {
            var view = BuildBaseEra1View();
            view.EraAndCulture.CurrentEraIndex = 6;
            view.Economy.Resources.Clear();
            var tile = new HexTileCompleteState
            {
                TileIndex = 17, Column = 17, Row = 0, TerritoryIndex = 4, VisibilityState = "LiveVisible",
                ResourceDepositName = "Resource01", ResourceDepositIndex = 123
            };
            bool CanRead() => LiveMapDatabase.TryGetRevealedHexDeposit(
                tile, LiveMapDatabase.BuildAppearedResourceSet(view), out _, out _, out _);
            Assert(!CanRead(), "Empty ledgers must not reveal deposits.");
            var resource = new EmpireResourceStateDto
            {
                Name = "Strategic01", IsStrategic = true, TotalAccessCount = 4,
                HasAppeared = false, IsDiscovered = true, IsExtractionUnlocked = true
            };
            view.Economy.Resources.Add(resource);
            Assert(!CanRead(), "Era, discovery, technology and trade access do not identify deposit locations.");
            resource.HasAppeared = true;
            Assert(CanRead(), "A resource the current player has revealed should resolve across ID aliases.");
            tile.VisibilityState = "GodOmniscient";
            Assert(!CanRead(), "A spectator tile must never be accepted by player map tools.");
        });

        Run("Map visibility / known terrain and resources survive fog without foreign building updates", () =>
        {
            foreach (int viewer in Enumerable.Range(0, 4))
            {
                var view = BuildBaseEra1View();
                view.Meta.EmpireIndex = viewer;
                view.Meta.BridgeVersion = "0.6.17";
                int other = (viewer + 1) % 4;
                view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic01", MapResourceName="Resource01",
                    IsStrategic=true, IsDiscovered=true, HasAppeared=true });
                var territory = new TerritoryCompleteState
                {
                    TerritoryIndex = 42, OwnerEmpireIndex = other, Name = "Coast", ExploredRatio = 0.1f,
                    TotalTileCount = 10, NumberOfDistricts = -1, NaturalWonderCount = 9,
                    VisualCenterColumn = 71, VisualCenterRow = 40, VisualCenterTileIndex = 3111
                };
                var tile = new HexTileCompleteState
                {
                    TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 42, TerrainType = "TerrainType_Prairie",
                    NodeFlags = "Stoppable", VisibilityState = "Detected", DistrictName = "Extension_Base_Military",
                    ResourceDepositName = "Resource01", ResourceDepositIndex = 37, BaseFims = new FimsDto { Food = 3 }
                };
                view.Map.HexTilesIncluded = true;
                view.Map.ExploredTerritories.Add(territory);
                view.Map.ExploredHexTiles.Add(tile);
                string pins = LiveMapDatabase.ExecuteMapPins(view, "deposits", null);
                string hex = LiveMapDatabase.ExecuteMapHex(view, 2, 1, null, null, 0);
                Assert(pins.Contains("depId=37") && pins.Contains("Unknown") && !pins.Contains("BUILT"),
                    "Known foreign deposits retain their location without an extractor reading in fog. " + pins);
                Assert(hex.Contains("Prairie") && hex.Contains("ExploredFogged") && !hex.Contains("Built:"),
                    "A detection bit is insufficient to reveal an improvement. " + hex);
                string wonders = LiveMapDatabase.ExecuteMapPins(view, "wonders", null);
                Assert(!wonders.Contains("Terr#42") && !wonders.Contains("(71,40)"),
                    "One explored cell cannot reveal a hidden natural wonder. " + wonders);

                tile.NaturalWonderName = "NaturalWonder_Visible";
                tile.VisibilityState = "LiveVisible";
                wonders = LiveMapDatabase.ExecuteMapPins(view, "wonders", null);
                pins = LiveMapDatabase.ExecuteMapPins(view, "deposits", null);
                Assert(wonders.Contains("Terr#42") && wonders.Contains("(2,1)") && !wonders.Contains("(71,40)"),
                    "Only the observed wonder location can be shown. " + wonders);
                Assert(pins.Contains("Unknown") && !pins.Contains("BUILT"),
                    "A visible military extension alone does not establish extraction. " + pins);
                territory.ExploredResourceDeposits.Add(new()
                {
                    DepositIndex = 37, ResourceName = "Resource01", TileIndex = 78, Column = 2, Row = 1,
                    TerritoryIndex = 42, OwnerEmpireIndex = other, ExtractorStateKnown = true, HasExtractor = true
                });
                pins = LiveMapDatabase.ExecuteMapPins(view, "deposits", null);
                Assert(pins.Contains("BUILT") && !pins.Contains("UNBUILT"),
                    "The observed extractor should reappear under live vision. " + pins);
            }
        });

        Run("Map visibility / an observed neighbor can still be ineligible for exploitation", () =>
        {
            var view = BuildBaseEra1View();
            var edge = new HexNeighborEdgeDto { Direction = "E", TileIndex = 79, Column = 3, Row = 1, IsExploitable = false };
            var center = new HexTileCompleteState
            {
                TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 42, NodeFlags = "Stoppable",
                BaseFims = new FimsDto { Food = 0, Industry = 2 }, Neighbors = new List<HexNeighborEdgeDto> { edge }
            };
            view.Map.ExploredHexTiles.Add(center);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 79, Column = 3, Row = 1, TerritoryIndex = 42, MovementType = "Ground",
                BaseFims = new FimsDto { Food = 2, Industry = 1 }
            });
            string Read() => LiveMapDatabase.ExecuteMapHex(view, 2, 1, null, null, 1);
            Assert(Read().Contains("7HexOutpostSum:[I:+2]"), "A blocked adjacent tile must not inflate the outpost sum.");
            edge.IsExploitable = true;
            Assert(Read().Contains("7HexOutpostSum:[F:+2, I:+3]"), "An eligible explored tile must contribute exactly once.");
        });

        Run("Map visibility / ridge adjacency flags do not make an entire hex impassable", () =>
        {
            var a = new HexTileCompleteState { TileIndex = 7, RidgeBitmask = 2 };
            var b = new HexTileCompleteState { TileIndex = 8, RidgeBitmask = 0 };
            Assert(!LiveMapDatabase.IsExploredEdgeBlockedByCliffOrRidge(a, b),
                "An unrelated adjacency flag must not imply a mountain.");
            a.RidgeBitmask = 3;
            Assert(LiveMapDatabase.IsExploredEdgeBlockedByCliffOrRidge(a, b),
                "Bit zero denotes a mountain.");
        });
    }
}
