using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapVisibilityTests(Action<string, Action> Run)
    {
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
