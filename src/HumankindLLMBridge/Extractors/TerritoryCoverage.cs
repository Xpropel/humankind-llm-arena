using System.Collections.Generic;
using Amplitude.Mercury.Interop.AI.Data;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AITerritory = Amplitude.Mercury.Interop.AI.Entities.Territory;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Per-extraction, per-viewer only. A world territory's counters and connections are
        // omniscient even when ComputeTerritoryExploredPercentage reports a nonzero ratio.
        private sealed class TerritoryCoverage
        {
            internal bool AllExplored;
            internal bool AllVisible;
            internal readonly HashSet<int> ObservedBorders = new HashSet<int>();
        }

        private static TerritoryCoverage InspectTerritoryCoverage(
            AITerritory territory, AIWorldSnapshot world, AIGameSnapshot game, int viewer, bool godView)
        {
            var coverage = new TerritoryCoverage();
            if (godView)
            {
                coverage.AllExplored = coverage.AllVisible = true;
                return coverage;
            }
            var indexes = territory.TileIndexes;
            if (game == null || world?.Tiles == null || world.TileInfo == null ||
                indexes == null || indexes.Length == 0 || viewer < 0)
                return coverage;

            coverage.AllVisible = coverage.AllExplored = true;
            int count = world.Tiles.Length;
            var members = new HashSet<int>();
            foreach (int index in indexes)
            {
                if (index < 0 || index >= count || index >= world.TileInfo.Length ||
                    !game.IsPositionExploredFor(index, viewer) || !members.Add(index) ||
                    world.TileInfo[index].TerritoryIndex != (int)territory.TerritoryIndex)
                {
                    coverage.AllVisible = coverage.AllExplored = false;
                    continue;
                }
                if (!game.IsPositionVisibleFor(index, viewer)) coverage.AllVisible = false;
                var tile = world.Tiles[index];
                if (tile.AdjacentTiles == null) continue;
                foreach (var neighbor in tile.AdjacentTiles)
                {
                    int next = neighbor.TileIndex;
                    if (next < 0 || next >= count || next >= world.TileInfo.Length ||
                        !game.IsPositionExploredFor(next, viewer)) continue;
                    int adjacent = world.TileInfo[next].TerritoryIndex;
                    if (adjacent >= 0 && adjacent != (int)territory.TerritoryIndex)
                        coverage.ObservedBorders.Add(adjacent);
                }
            }
            return coverage;
        }

        private static bool AreAdjacentTilesExplored(Tile tile, AIGameSnapshot game, int viewer, int tileCount)
        {
            if (tile.AdjacentTiles == null || game == null || viewer < 0) return false;
            foreach (var neighbor in tile.AdjacentTiles)
            {
                int next = neighbor.TileIndex;
                if (next >= 0 && next < tileCount && !game.IsPositionExploredFor(next, viewer)) return false;
            }
            return true;
        }
    }
}
