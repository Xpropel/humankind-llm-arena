using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class MapParityTests
{
    public static void Run()
    {
        Check(LiveMapDatabase.FormatFimsCompact(null) == "Unknown" &&
              LiveMapDatabase.FormatFimsCompact(new FimsDto()) == "Unknown" &&
              LiveMapDatabase.FormatFimsCompact(new FimsDto { Food=0, Industry=0, Money=0, Science=0, Faith=0 }) == "0",
              "Missing yield must be distinguishable from a measured zero.");
        foreach (int viewer in new[] { 0, 1, 2, 3 })
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = viewer, WorldWidth = 8, WorldHeight = 8, NumberOfMajorEmpires = 4 }
            };
            view.Map.HexTilesIncluded = true;
            view.EraAndCulture.CurrentEraIndex = 6;
            var territory = new TerritoryCompleteState
            {
                TerritoryIndex = 1, OwnerEmpireIndex = (viewer + 1) % 4, ExploredRatio = 0.5f,
                TotalTileCount = 4, NumberOfDistricts = 99, SettlementGuid = 900123, SettlementStatus = "City"
            };
            view.Map.ExploredTerritories.Add(territory);
            var cell = new HexTileCompleteState
            {
                TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 1, VisibilityState = "Detected",
                PoiName = "POI_ResourceDeposit03", ResourceDepositIndex = 7109, MovementCost = 0,
                DistrictName = "Extension_Base_CityCenter", NodeFlags = "Stoppable", TerrainType = "TerrainType_Prairie"
            };
            view.Map.ExploredHexTiles.Add(cell);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 2, Column = 2, TerritoryIndex = 1, VisibilityState = "GodOmniscient",
                TerrainType = "TerrainType_HiddenSentinel"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 3, Column = 3, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grass"
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = territory.OwnerEmpireIndex!.Value, TileIndex = 2, DefinitionName = "HiddenSite", Cost = 999
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                TileIndex = 1, BesiegerEmpireIndex = (viewer + 1) % 4, DefenderEmpireIndex = (viewer + 2) % 4,
                ViewerRole = "ThirdPartyVisible", IsVisibleToViewer = false, SettlementName = "HiddenSiege"
            });

            Check(!LiveMapDatabase.IsResourceRevealed("Strategic03", LiveMapDatabase.BuildAppearedResourceSet(view)),
                "An empty resource ledger must reveal nothing.");
            var iron = new EmpireResourceStateDto
            {
                Name = "Strategic03", HasAppeared = false, IsStrategic = true, IsExtractionUnlocked = true, TotalAccessCount = 8
            };
            view.Economy.Resources.Add(iron);
            var appeared = LiveMapDatabase.BuildAppearedResourceSet(view);
            var map = LiveMapDatabase.BuildHexLookup(view);
            var extractor = new AvailableConstructionDto { DefinitionName = "Extension_Base_Strategic03" };
            Check(!map.ContainsKey(2) && !LiveMapDatabase.IsResourceRevealed("Resource03", appeared),
                "Spectator tiles, trade access, late eras and extractor technologies cannot grant map visibility.");
            Check(LiveMapDatabase.ResolvePureEngineValidPlacementOptions(new(), extractor, new() { territory }, map, 8, appeared).Count == 0,
                "Extractor placement fallback disclosed a hidden POI.");
            string MapOutputs() => string.Join("\n",
                LiveMapDatabase.ExecuteMapAtlas(view, "all", null),
                LiveMapDatabase.ExecuteMapCity(view, "Terr#1", null),
                LiveMapDatabase.ExecuteMapHex(view, null, null, null, 1),
                LiveMapDatabase.ExecuteMapPins(view, "all", null));
            var hidden = MapOutputs();
            foreach (string token in new[] { "HiddenSite", "HiddenSentinel", "HiddenSiege", "depId=7109",
                "Strategic03", "MainPlaza@", "Built:", "Move=0", "Reported=`99`", "900123" })
                Check(!hidden.Contains(token), $"Viewer {viewer} received hidden token '{token}'.");
            Check(LiveMapDatabase.ExecuteMapCity(view, "900123", null).StartsWith("ERROR:"),
                "Guessing a hidden foreign GUID matched a territory.");
            iron.HasAppeared = true;
            var revealed = MapOutputs();
            Check(revealed.Contains("depId=7109") && revealed.Contains("Extractor=`Unknown (fog)`"),
                "Revealed resources should retain coordinates without current foreign extractor status.");
            cell.VisibilityState = "LiveVisible";
            Check(MapOutputs().Contains("MainPlaza@(1,0)"), "A visible district was suppressed.");

            var army = new ArmyCompleteState { ArmyGuid = 100, OwnerEmpireIndex = viewer, TileIndex = 0 };
            view.Military.OwnArmies.Add(army);
            var preview = new RoutePreviewResponseDto
            {
                ViewerEmpireIndex = viewer, ArmyGuid = 100, TargetTileIndex = 3, Succeeded = true, TurnsRequired = 650,
                TotalSteps = 654, StepTileIndices = new() { 1, 2, 3 }, UnexploredBoundaryTileIndex = 2
            };
            void CheckPrefix()
            {
                string result = LiveMapDatabase.FormatRoutePreview(view, army, 3, 0, preview);
                Check(result.Contains("TRUNCATED AT UNEXPLORED FRONTIER") && result.Contains("(1,0)") &&
                    !result.Contains("(2,0)") && !result.Contains("650") && !result.Contains("654") && !result.Contains("REACHABLE"),
                    "Route disclosed geometry or totals beyond the first unobserved step.");
            }
            CheckPrefix();
            foreach (int tile in preview.StepTileIndices)
                preview.Steps.Add(new RouteStepDto { TileIndex = tile, Column = tile, IsExplored = true, TurnIndex = tile == 1 ? 1 : 650 });
            CheckPrefix();
            preview.ViewerEmpireIndex = (viewer + 1) % 4;
            Check(!LiveMapDatabase.FormatRoutePreview(view, army, 3, 0, preview).Contains("(1,0)"),
                "A different player's route was accepted.");
        }
        Check(LiveMapDatabase.EstimateWrappedHexDistance(0, 0, 1, 1, 8, false) == 2 &&
              LiveMapDatabase.EstimateWrappedHexDistance(0, 0, 7, 1, 8, true) == 1,
              "Odd-row diagonal or east-west wrap distance is wrong.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
