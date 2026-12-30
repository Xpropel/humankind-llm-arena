using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    /// <summary>
    /// Counts placement options that replace an existing Extension district (either matching a
    /// built Extension tile on the settlement or carrying <c>OverbuiltDistrictDefinitionName</c>).
    /// </summary>
    internal static int CountCatalogReplacesBuiltPlacements(
        IReadOnlyCollection<DistrictPlacementOptionDto> resolvedOptions,
        IReadOnlyDictionary<int, DistrictCompleteState> existingExtensionsByTile)
    {
        int replacesCount = 0;
        foreach (var opt in resolvedOptions)
        {
            if (existingExtensionsByTile.ContainsKey(opt.TileIndex) ||
                !string.IsNullOrWhiteSpace(opt.OverbuiltDistrictDefinitionName))
            {
                replacesCount++;
            }
        }
        return replacesCount;
    }

    /// <summary>
    /// Formats the compact city-catalog <c>Hexes=...</c> token without ever inventing or
    /// estimating a Free vs ReplacesBuilt split. Live, non-truncated evaluations emit exact
    /// <c>FreeHexes</c> and <c>ReplacesBuiltHexes</c> counts; unhydrated snapshots or truncated
    /// tile lists explicitly emit <c>split=unknown (use map_city preview)</c>.
    /// </summary>
    internal static string FormatCompactCatalogHexCountSummary(
        AvailableConstructionDto? construction,
        IReadOnlyCollection<DistrictPlacementOptionDto> resolvedOptions,
        IReadOnlyDictionary<int, DistrictCompleteState> existingExtensionsByTile,
        bool isLiveEvaluation)
    {
        int count = resolvedOptions.Count;
        if (!isLiveEvaluation || construction?.ValidPlacementTilesTruncated == true)
            return $"Hexes={count} (split=unknown (use map_city preview))";

        int replacesCount = CountCatalogReplacesBuiltPlacements(resolvedOptions, existingExtensionsByTile);
        int freeCount = count - replacesCount;
        return $"Hexes={count} (FreeHexes={freeCount}, ReplacesBuiltHexes={replacesCount})";
    }
}
