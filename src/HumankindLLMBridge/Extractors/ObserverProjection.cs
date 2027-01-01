#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Local to one capture. A zero sight count is valid only after the world
    // and both player masks cover the grid. Detection is an optional reading.
    internal readonly struct SnapshotTileCoverage
    {
        private readonly Array tiles, exploration, visibility;
        private readonly int width, height;
        internal SnapshotTileCoverage(int width, int height, Array tiles, Array exploration, Array visibility)
        {
            this.width = width;
            this.height = height;
            this.tiles = tiles;
            this.exploration = exploration;
            this.visibility = visibility;
        }

        internal bool Complete => width > 0 && height > 0 && tiles != null &&
            (long)width * height == tiles.Length && exploration != null && visibility != null &&
            exploration.Length >= tiles.Length && visibility.Length >= tiles.Length;

        // The snapshot objects can survive a replacement of their backing arrays.
        internal bool Matches(SnapshotTileCoverage next) =>
            Complete && width == next.width && height == next.height &&
            ReferenceEquals(tiles, next.tiles) && ReferenceEquals(exploration, next.exploration) &&
            ReferenceEquals(visibility, next.visibility);

        // One identity per active publication. Do not root a replaced world or its masks.
        // The capture itself still holds strong references until the commit check.
        internal readonly struct Fingerprint
        {
            private readonly WeakReference<object> game, world, tiles, exploration, visibility;
            private readonly int width, height;

            internal Fingerprint(object game, object world, SnapshotTileCoverage grid)
            {
                this.game = new WeakReference<object>(game);
                this.world = new WeakReference<object>(world);
                tiles = new WeakReference<object>(grid.tiles);
                exploration = new WeakReference<object>(grid.exploration);
                visibility = new WeakReference<object>(grid.visibility);
                width = grid.width;
                height = grid.height;
            }

            private static bool Same(WeakReference<object> prior, object current) =>
                current != null && prior != null && prior.TryGetTarget(out var previous) &&
                ReferenceEquals(previous, current);

            internal bool Matches(object currentGame, object currentWorld, SnapshotTileCoverage grid) =>
                grid.Complete && grid.width == width && grid.height == height &&
                Same(game, currentGame) && Same(world, currentWorld) && Same(tiles, grid.tiles) &&
                Same(exploration, grid.exploration) && Same(visibility, grid.visibility);
        }

        internal Fingerprint Bind(object game, object world) =>
            game != null && world != null && Complete ? new Fingerprint(game, world, this) : default;
    }

    // Only a newly built, complete world may set the full-map flag. This runs
    // before RefreshGate on both construction paths. The eager path has not yet
    // assigned LoadId or unified the seat clocks. TryComplete and Covers do that.
    internal static class ObserverProjection
    {
        // Only the unpublished summary owns this replacement list. The source seats and
        // the last complete map still need their tiles. TryComplete stamps the shared
        // metadata after an eager capture, so a copied or substituted clock is unsafe.
        internal static bool DetachSummary(SpectatorGodViewDto summary,
            Func<EmpireCompleteHumanView, EmpireCompleteHumanView> withoutHexes)
        {
            if (summary?.HexTilesIncluded != false || summary.AllGodHexTiles?.Count != 0 ||
                summary.MajorEmpireViews == null || withoutHexes == null) return false;
            var seats = new List<EmpireCompleteHumanView>(summary.MajorEmpireViews.Count);
            foreach (var source in summary.MajorEmpireViews)
            {
                if (source?.Meta == null || source.Map == null) return false;
                var seat = source.Map.HexTilesIncluded ? withoutHexes(source) : source;
                if (seat?.Map == null || seat.Map.HexTilesIncluded || seat.Map.ExploredHexTiles?.Count != 0 ||
                    !ReferenceEquals(seat.Meta, source.Meta)) return false;
                seats.Add(seat);
            }
            summary.MajorEmpireViews = seats;
            return true;
        }

        private static bool Sized(SpectatorGodViewDto view)
        {
            var header = view?.Overview;
            if (!(header?.WorldWidth is int width) || !(header.WorldHeight is int height)) return false;
            return width > 0 && height > 0 && (long)width * height == view.AllGodHexTiles?.Count;
        }

        internal static SpectatorGodViewDto Check(GameOverviewDto expected, SpectatorGodViewDto built, bool hexes)
        {
            if (expected == null || built == null || !ReferenceEquals(expected, built.Overview)) return null;
            if (!hexes)
                return !built.HexTilesIncluded && built.AllGodHexTiles?.Count == 0 ? built : null;
            if (!Sized(built) || built.AllTerritories == null || built.AllCuriosities == null ||
                built.DiagnosticsWarnings == null) return null;
            foreach (var warning in built.DiagnosticsWarnings)
                if (warning != null && warning.StartsWith("GodView.AllTerritories:", StringComparison.Ordinal))
                    return null;
            foreach (var region in built.AllTerritories)
            {
                if (region == null) return null;
                if (region.ExploredResourceDeposits != null)
                    foreach (var deposit in region.ExploredResourceDeposits)
                        if (deposit == null) return null;
            }

            int width = expected.WorldWidth.Value;
            var tiles = built.AllGodHexTiles;
            bool[] seen = null;
            for (int i = 0; i < tiles.Count; i++)
            {
                var tile = tiles[i];
                if (tile == null || tile.VisibilityState != "GodOmniscient") return null;
                int index = tile.TileIndex;
                if (index < 0 || index >= tiles.Count || tile.Column != index % width || tile.Row != index / width)
                    return null;
                // Native extraction emits ascending rows. Only a permutation needs storage.
                if (seen == null)
                {
                    if (index == i) continue;
                    seen = new bool[tiles.Count];
                    for (int prior = 0; prior < i; prior++) seen[prior] = true;
                }
                if (seen[index]) return null;
                seen[index] = true;
            }
            built.HexTilesIncluded = true;
            return built;
        }

        // Cache selection may fall back to a summary when no retained map exists.
        // Published maps are immutable. Do not scan the world again on cache reads.
        internal static bool CanServe(SpectatorGodViewDto current, bool hexes) =>
            current?.Overview != null && (!hexes || current.HexTilesIncluded && Sized(current));
    }
}
