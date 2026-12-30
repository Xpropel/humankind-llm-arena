using System;
using System.Collections.Generic;
using System.Threading;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>R31 offline city-placement panel checks. Register with the repository test runner.</summary>
public static class Takeover31PanelTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView View(bool truncated = false, int? total = 1)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 93, SandboxFrame = 1550,
                GameId = "r31", LoadId = "r31-load", WorldWidth = 10, WorldHeight = 10,
                IsAlive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true },
            UnavailableSections = new List<string>()
        };
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 7,
            VisibilityState = "ExploredFogged", BaseFims = new FimsDto()
        });
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 7, OwnerEmpireIndex = 0, SettlementGuid = 818
        });
        v.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 818, Name = "Cahokia", Status = "City",
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_FarmersQuarter", IsPositionable = true,
                    AllowsBoroughExtension = true, IsEmpireWideConstruction = false,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 7 }
                    },
                    ValidPlacementTilesTotalCount = total,
                    ValidPlacementTilesTruncated = total.HasValue ? truncated : null,
                    ValidPlacementTileOrder = "EngineTerritoryOrder"
                }
            }
        });
        return v;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R31 offline placements expose snapshot status without enabling orders", () =>
        {
            var result = InspectionAndMetaToolHandler.ReadPlacementPage(
                View(), 0, 93, "818:placements", "1", request: null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(result.Succeeded, result.Feedback);
            Assert(result.Feedback.Contains("snapshot available", StringComparison.OrdinalIgnoreCase),
                "Complete snapshot placement must be labelled available.");
            Assert(result.Feedback.Contains("live validation=unavailable", StringComparison.OrdinalIgnoreCase),
                "Offline placement must disclose that live validation is unavailable.");
            Assert(result.Feedback.Contains("(1,1)", StringComparison.Ordinal),
                "Own snapshot candidate should be rendered.");
        });

        run("R31 truncated and unknown placement metadata fail closed", () =>
        {
            var partial = InspectionAndMetaToolHandler.ReadPlacementPage(
                View(truncated: true, total: 2), 0, 93, "818:placements", "1", request: null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(partial.Succeeded && partial.Feedback.Contains("truncated", StringComparison.OrdinalIgnoreCase) &&
                   partial.Feedback.Contains("unconfirmed", StringComparison.OrdinalIgnoreCase),
                "Truncated snapshot must disclose missing locations.");
            var unknown = InspectionAndMetaToolHandler.ReadPlacementPage(
                View(total: null), 0, 93, "818:placements", "1", request: null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(unknown.Succeeded && unknown.Feedback.Contains("unknown", StringComparison.OrdinalIgnoreCase) &&
                   !unknown.Feedback.Contains("sites 1/", StringComparison.OrdinalIgnoreCase),
                "Missing total must remain unknown and never be presented as complete.");
        });

        run("R31 placement panel keeps seat isolation", () =>
        {
            var result = InspectionAndMetaToolHandler.ReadPlacementPage(
                View(), 1, 93, "818:placements", "1", request: null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode == "PlacementUnavailable",
                "A different seat must be refused before reading placement rows.");
        });
    }
}
