using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDynamicMapInputTests(Action<string, Action> Run)
    {
        Run("Map inputs / deposit state follows visibility and hides foreign access counts", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 2;
            view.Map.HexTilesIncluded = true;
            view.Economy.Resources.Clear();
            var resource = new EmpireResourceStateDto { Name = "Strategic01", HasAppeared = true };
            view.Economy.Resources.Add(resource);
            var territory = new TerritoryCompleteState { TerritoryIndex = 42, OwnerEmpireIndex = 1, Name = "Coast" };
            var hex = new HexTileCompleteState
            {
                TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 42, VisibilityState = "LiveVisible",
                ResourceDepositName = "Resource01", ResourceDepositIndex = 37, TerrainType = "TerrainType_Prairie",
                NodeFlags = "Stoppable", BaseFims = new FimsDto()
            };
            var deposit = new ResourceDepositDto
            {
                TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 42, DepositIndex = 37,
                OwnerEmpireIndex = 1, ResourceName = "Resource01", IsRansacked = true, HasExtractor = true,
                ExtractorStateKnown = true, DepositState = "BeingRansacked", ProvidedAccessCount = 7
            };
            territory.ExploredResourceDeposits.Add(deposit);
            view.Map.ExploredTerritories.Add(territory);
            view.Map.ExploredHexTiles.Add(hex);
            string Pins() => LiveMapDatabase.ExecuteMapPins(view, "deposits", null);
            string Hex() => LiveMapDatabase.ExecuteMapHex(view, 2, 1, null, null, 0);
            Assert(Pins().Contains("BeingRansacked") && !Pins().Contains("ProvidedAccess="),
                "A visible foreign resource must never expose its owner's access count.");
            hex.VisibilityState = "Detected";
            Assert(!Pins().Contains("BeingRansacked") && !Hex().Contains("BeingRansacked"),
                "Detection alone must hide a stale foreign state.");
            territory.OwnerEmpireIndex = deposit.OwnerEmpireIndex = 2;
            deposit.DepositState = "Disrupted";
            deposit.IsRansacked = false;
            deposit.ProvidedAccessCount = 0;
            Assert(Pins().Contains("DepositState=Disrupted,ProvidedAccess=0") && !Pins().Contains("BeingRansacked"),
                "Disrupted and a real zero access count must remain distinct from a ransack.");
            deposit.DepositState = "";
            Assert(!Pins().Contains("DepositState="), "Unknown status is not the engine state None.");
            resource.HasAppeared = false;
            deposit.DepositState = "Destroyed";
            Assert(!Pins().Contains("Destroyed") && !Hex().Contains("Destroyed"), "Unrevealed deposits carry no status.");
        });

        Run("Map inputs / ranking accepts only complete ordered sets and projects visible hexes", () =>
        {
            int[] ids = { 104, 108, 117 };
            var visible = new HashSet<int> { 104, 117 };
            foreach (var rank in new[] { new[] { 2, 1, 0, 999 }, new[] { 117, 108, 104 } })
                Assert(MapPlacementOrdering.VisibleOrder(rank, ids, visible).SequenceEqual(new[] { 117, 104 }),
                    "The hidden tile and unused array tail cannot affect the projected rank.");
            foreach (var rank in new[] { new[] { 2, 1, 1 }, new[] { 1, 2 }, new[] { 117, 104, 8 } })
                Assert(MapPlacementOrdering.VisibleOrder(rank, ids, visible).Count == 0, "Ignore invalid rank.");
            Assert(MapPlacementOrdering.VisibleOrder(new[] { 1, 0 }, new[] { 1, 0 }, new() { 0, 1 }).Count == 0,
                "Ambiguous index spaces must not imply a ranking.");
        });

        Run("Map inputs / a delayed placement response cannot reintroduce a fogged or mismatched tile", () =>
        {
            var view = BuildBaseEra1View();
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 2, Column = 2, VisibilityState = "Detected" },
                new() { TileIndex = 3, Column = 3, VisibilityState = "LiveVisible" }
            };
            var visible = InspectionAndMetaToolHandler.ProjectLivePlacementTiles(view, new()
            {
                new() { TileIndex = 2, Column = 2 }, new() { TileIndex = 3, Column = 4 },
                new() { TileIndex = 4, Column = 4 }, new() { TileIndex = 3, Column = 3 }
            });
            Assert(visible.Count == 1 && visible[0].Column == 3, "Only the matching live tile can reach the shared view.");
        });

        Run("Map inputs / a live empty placement result clears counts, limits and outdated candidates", () =>
        {
            var ac = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Luxury", ValidPlacementTilesTotalCount = 103,
                ValidPlacementTilesLimit = 64, ValidPlacementTilesTruncated = true
            };
            InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(ac,
                new() { new() { TileIndex = 7 }, new() { TileIndex = 9 } }, new[] { 9, 7 });
            Assert(ac.ValidPlacementTiles.First().TileIndex == 9 && ac.ValidPlacementTilesTotalCount == 2 &&
                ac.ValidPlacementTilesTruncated==false && ac.ValidPlacementTilesLimit == null &&
                ac.ValidPlacementTileOrder == "EngineFimsSorted", "Snapshot metadata must expire with the tile list.");
            InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(ac, new());
            Assert(ac.ValidPlacementTiles.Count == 0 && ac.ValidPlacementTilesTotalCount == 0 &&
                   ac.ValidPlacementTileOrder == "EngineEvaluation", "An empty successful evaluation is not a timeout.");
        });

        Run("Map inputs / real net zero, tile replacement and outpost relocation are separate values", () =>
        {
            var tile = new DistrictPlacementOptionDto
            {
                Column = 4, Row = 7, HasExactEngineBreakdown = true, OverallFims = new FimsDto { Food = 0, Industry = 0, Money = 0, Science = 0, Faith = 0 },
                SettlementGain = new FimsDto { Food = 0, Industry = 0, Money = 0, Science = 0, Faith = 0 },
                PreviousFimsOnTile = new() { Industry = 18 }, OverallLosses = new() { Industry = 23 }
            };
            string Tooltip() => LiveMapDatabase.FormatPlacementBreakdown(tile, 4, 7);
            var partialTile=new DistrictPlacementOptionDto{Column=4,Row=7,BreakdownRequestStatus="Completed",BreakdownDistrictGain=new(){Industry=0,Food=2}};
            string partialText=LiveMapDatabase.FormatPlacementBreakdown(partialTile,4,7);
            Assert(partialText.Contains("DistrictGain=") && !partialText.Contains("EngineNetDelta=") &&
                !LiveMapDatabase.FormatPlacementBreakdown(partialTile,5,7).Contains("DistrictGain="),
                "A verified district component was replaced with a total, or appeared on another tile.");
            Assert(LiveMapDatabase.HasUsableEngineBreakdown(tile) && Tooltip().Contains("RelocationLoss=Unknown"),
                "A real zero net gain does not supply relocation loss.");
            tile.RelocationLoss = new FimsDto();
            Assert(Tooltip().Contains("RelocationLoss=[Unknown]"), "An unobserved component set became a real zero.");
            tile.RelocationLoss = new FimsDto { Food = 0, Industry = 0, Money = 0, Science = 0, Faith = 0 };
            Assert(Tooltip().Contains("RelocationLoss=[0]"), "A measured zero must remain zero.");
            tile.RelocationLoss = new FimsDto { Industry = -3 };
            Assert(Tooltip().Contains("-3") && !Tooltip().Contains("18") && !Tooltip().Contains("23") &&
                LiveMapDatabase.FormatPlacementBreakdown(tile, 5, 7).Contains("Unknown"),
                "Never use replacement losses, global losses or a different hex for relocation.");
        });
    }
}
