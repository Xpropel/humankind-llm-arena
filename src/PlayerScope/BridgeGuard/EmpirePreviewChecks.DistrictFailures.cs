#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        private static HexTileCompleteState FindHexTileInView(EmpireCompleteHumanView view, int tileIndex)
        {
            if (tileIndex < 0 || view?.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
                return null;
            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h != null && h.TileIndex == tileIndex)
                    return h;
            }
            return null;
        }

        public static bool HasFailureFlagToken(string failureFlags, string token)
        {
            if (string.IsNullOrEmpty(failureFlags) || string.IsNullOrEmpty(token))
                return false;
            string[] parts = failureFlags.Split(new[] { ',', '|' });
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i].Trim(), token, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static int HexTileDistance(int tileA, int tileB, int width, bool wrap)
        {
            if (width <= 0 || tileA < 0 || tileB < 0) return int.MaxValue;
            if (tileA == tileB) return 0;
            int r0 = tileA / width;
            int c0 = tileA - r0 * width;
            int r1 = tileB / width;
            int c1 = tileB - r1 * width;
            int best = AxialHexDistance(c0, r0, c1, r1);
            if (wrap && width > 1)
            {
                int left = AxialHexDistance(c0, r0, c1 - width, r1);
                if (left < best) best = left;
                int right = AxialHexDistance(c0, r0, c1 + width, r1);
                if (right < best) best = right;
            }
            return best;
        }

        private static int AxialHexDistance(int c0, int r0, int c1, int r1)
        {
            int x0 = c0 - (r0 / 2);
            int z0 = r0;
            int x1 = c1 - (r1 / 2);
            int z1 = r1;
            int dx = Math.Abs(x0 - x1);
            int dz = Math.Abs(z0 - z1);
            int dy = Math.Abs(-x0 - z0 + x1 + z1);
            return Math.Max(dx, Math.Max(dz, dy));
        }

        public static bool HasVisibleDepositAtTile(EmpireCompleteHumanView view, int tileIndex)
        {
            var hex = FindHexTileInView(view, tileIndex);
            return hex != null && hex.ResourceDepositIndex >= 0 && !string.IsNullOrEmpty(hex.ResourceDepositName);
        }

        public static bool HasVisibleDepositOrPoiAtTile(EmpireCompleteHumanView view, int tileIndex)
        {
            var hex = FindHexTileInView(view, tileIndex);
            return hex != null &&
                   ((hex.ResourceDepositIndex >= 0 && !string.IsNullOrEmpty(hex.ResourceDepositName)) ||
                    !string.IsNullOrEmpty(hex.PoiName));
        }

        public static int ResolveNationalProjectExclusionRadius(EmpireCompleteHumanView view, string districtName)
        {
            if (string.IsNullOrEmpty(districtName)) return 0;
            var wp = view?.WondersAndProjects;
            if (wp?.NationalProjectDefinitions == null) return 0;
            int viewer = view.Meta != null ? view.Meta.EmpireIndex : -1;
            int radius = 0;
            string family = null;
            for (int i = 0; i < wp.NationalProjectDefinitions.Count; i++)
            {
                var def = wp.NationalProjectDefinitions[i];
                if (def != null && string.Equals(def.DefinitionName, districtName, StringComparison.Ordinal))
                {
                    family = def.Family;
                    if (def.ExclusionRadius.HasValue && def.ExclusionRadius.Value > radius)
                        radius = def.ExclusionRadius.Value;
                    break;
                }
            }
            if (!string.IsNullOrEmpty(family) && wp.NationalProjects != null)
            {
                for (int i = 0; i < wp.NationalProjects.Count; i++)
                {
                    var np = wp.NationalProjects[i];
                    if (np == null || !string.Equals(np.Family, family, StringComparison.Ordinal)) continue;
                    bool own = np.IsOwnEmpire || (viewer >= 0 && np.EmpireIndex.HasValue && np.EmpireIndex.Value == viewer);
                    if (own && np.ExclusionRadius.HasValue && np.ExclusionRadius.Value > radius)
                        radius = np.ExclusionRadius.Value;
                }
            }
            return radius;
        }

        public static bool IsNationalProjectDistrictName(EmpireCompleteHumanView view, string districtName)
        {
            if (string.IsNullOrEmpty(districtName))
                return false;
            if (districtName.StartsWith("Extension_NationalProject_", StringComparison.Ordinal))
                return true;
            var wp = view?.WondersAndProjects;
            if (wp?.NationalProjectDefinitions != null)
            {
                for (int i = 0; i < wp.NationalProjectDefinitions.Count; i++)
                {
                    var def = wp.NationalProjectDefinitions[i];
                    if (def != null && string.Equals(def.DefinitionName, districtName, StringComparison.Ordinal))
                        return true;
                }
            }
            if (wp?.EmpireWideConstructions != null)
            {
                for (int i = 0; i < wp.EmpireWideConstructions.Count; i++)
                {
                    var ewc = wp.EmpireWideConstructions[i];
                    if (ewc != null &&
                        string.Equals(ewc.ConstructibleType, "NationalProject", StringComparison.Ordinal) &&
                        string.Equals(ewc.DefinitionName, districtName, StringComparison.Ordinal))
                        return true;
                }
            }
            if (view?.Settlements != null)
            {
                for (int s = 0; s < view.Settlements.Count; s++)
                {
                    var acs = view.Settlements[s]?.AvailableConstructions;
                    if (acs == null) continue;
                    for (int c = 0; c < acs.Count; c++)
                    {
                        var ac = acs[c];
                        if (ac != null &&
                            string.Equals(ac.Category, "NationalProject", StringComparison.Ordinal) &&
                            string.Equals(ac.DefinitionName, districtName, StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            return false;
        }

        public static bool HasUnexploredTileInNationalProjectRadius(
            EmpireCompleteHumanView view, string districtName, int centerTile)
        {
            if (view?.Meta == null || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
                centerTile < 0 || view.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
                return false;
            int width = view.Meta.WorldWidth;
            int height = view.Meta.WorldHeight;
            long total = (long)width * height;
            if (centerTile >= total) return false;
            bool wrap = view.Meta.WorldWrap;

            int radius = ResolveNationalProjectExclusionRadius(view, districtName);
            if (radius <= 0) return false;

            var exploredTiles = new HashSet<int>();
            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h != null && h.TileIndex >= 0)
                    exploredTiles.Add(h.TileIndex);
            }
            if (!exploredTiles.Contains(centerTile)) return true;

            int cr = centerTile / width;
            int cc = centerTile - cr * width;
            int minR = Math.Max(0, cr - radius);
            int maxR = Math.Min(height - 1, cr + radius);
            int colSpan = radius + (radius / 2) + 1;
            for (int r = minR; r <= maxR; r++)
            {
                for (int dc = -colSpan; dc <= colSpan; dc++)
                {
                    int c = cc + dc;
                    if (wrap)
                    {
                        c %= width;
                        if (c < 0) c += width;
                    }
                    else if (c < 0 || c >= width)
                    {
                        continue;
                    }
                    int candidate = r * width + c;
                    if (HexTileDistance(centerTile, candidate, width, wrap) <= radius && !exploredTiles.Contains(candidate))
                        return true;
                }
            }
            return false;
        }

        public static bool HasVisibleConstructionCoveringTile(EmpireCompleteHumanView view, int viewer, int tileIndex)
        {
            if (view == null || viewer < 0 || tileIndex < 0)
                return false;
            if (view.Settlements != null)
            {
                for (int i = 0; i < view.Settlements.Count; i++)
                {
                    var s = view.Settlements[i];
                    if (s?.ConstructionQueue == null) continue;
                    for (int q = 0; q < s.ConstructionQueue.Count; q++)
                    {
                        var item = s.ConstructionQueue[q];
                        if (item != null && item.TargetTileIndex == tileIndex)
                            return true;
                    }
                }
            }
            var wp = view.WondersAndProjects;
            var natDefNames = new HashSet<string>(StringComparer.Ordinal);
            if (wp?.NationalProjectDefinitions != null)
            {
                for (int i = 0; i < wp.NationalProjectDefinitions.Count; i++)
                {
                    var nd = wp.NationalProjectDefinitions[i];
                    if (nd != null && !string.IsNullOrEmpty(nd.DefinitionName))
                        natDefNames.Add(nd.DefinitionName);
                }
            }
            int width = view.Meta != null ? view.Meta.WorldWidth : 0;
            bool wrap = view.Meta != null && view.Meta.WorldWrap;
            if (wp?.EmpireWideConstructions != null)
            {
                for (int i = 0; i < wp.EmpireWideConstructions.Count; i++)
                {
                    var ewc = wp.EmpireWideConstructions[i];
                    if (ewc == null || ewc.TileIndex < 0) continue;
                    bool own = ewc.EmpireIndex == viewer;
                    if (!own && IsFoggedTileInView(view, ewc.TileIndex)) continue;
                    if (ewc.TileIndex == tileIndex) return true;
                    if ((string.Equals(ewc.ConstructibleType, "NationalProject", StringComparison.Ordinal) ||
                         (!string.IsNullOrEmpty(ewc.DefinitionName) &&
                          (natDefNames.Contains(ewc.DefinitionName) ||
                           ewc.DefinitionName.StartsWith("Extension_NationalProject_", StringComparison.Ordinal)))) &&
                        width > 0 && HexTileDistance(ewc.TileIndex, tileIndex, width, wrap) <= 6)
                        return true;
                }
            }
            if (wp?.NationalProjects != null)
            {
                for (int i = 0; i < wp.NationalProjects.Count; i++)
                {
                    var np = wp.NationalProjects[i];
                    if (np == null) continue;
                    int site = np.CurrentTileIndex.HasValue && np.CurrentTileIndex.Value >= 0
                        ? np.CurrentTileIndex.Value
                        : (np.TileIndex.HasValue ? np.TileIndex.Value : -1);
                    if (site < 0) continue;
                    bool own = np.IsOwnEmpire || (np.EmpireIndex.HasValue && np.EmpireIndex.Value == viewer);
                    if (!own && IsFoggedTileInView(view, site)) continue;
                    int rad = np.ExclusionRadius.HasValue && np.ExclusionRadius.Value > 0 ? np.ExclusionRadius.Value : 0;
                    if (site == tileIndex || (rad > 0 && width > 0 && HexTileDistance(site, tileIndex, width, wrap) <= rad))
                        return true;
                }
            }
            if (view.Map?.HexTilesIncluded == true && view.Map.ExploredHexTiles != null && width > 0)
            {
                for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
                {
                    var h = view.Map.ExploredHexTiles[i];
                    if (h == null || h.TileIndex < 0 || string.IsNullOrEmpty(h.DistrictName)) continue;
                    if (!string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal)) continue;
                    if (!natDefNames.Contains(h.DistrictName) &&
                        !h.DistrictName.StartsWith("Extension_NationalProject_", StringComparison.Ordinal))
                        continue;
                    if (h.TileIndex == tileIndex || HexTileDistance(h.TileIndex, tileIndex, width, wrap) <= 6)
                        return true;
                }
            }
            return false;
        }

        public static bool AllTilesInNationalProjectRadiusLiveVisible(
            EmpireCompleteHumanView view, string districtName, int centerTile)
        {
            if (view?.Meta == null || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
                centerTile < 0 || view.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
                return false;
            int width = view.Meta.WorldWidth;
            int height = view.Meta.WorldHeight;
            long total = (long)width * height;
            if (centerTile >= total) return false;
            bool wrap = view.Meta.WorldWrap;

            int radius = ResolveNationalProjectExclusionRadius(view, districtName);
            if (radius <= 0) return false;

            var liveTiles = new HashSet<int>();
            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h != null && h.TileIndex >= 0 &&
                    string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal))
                    liveTiles.Add(h.TileIndex);
            }
            if (!liveTiles.Contains(centerTile)) return false;

            int cr = centerTile / width;
            int cc = centerTile - cr * width;
            int minR = Math.Max(0, cr - radius);
            int maxR = Math.Min(height - 1, cr + radius);
            int colSpan = radius + (radius / 2) + 1;
            for (int r = minR; r <= maxR; r++)
            {
                for (int dc = -colSpan; dc <= colSpan; dc++)
                {
                    int c = cc + dc;
                    if (wrap)
                    {
                        c %= width;
                        if (c < 0) c += width;
                    }
                    else if (c < 0 || c >= width)
                    {
                        continue;
                    }
                    int candidate = r * width + c;
                    if (HexTileDistance(centerTile, candidate, width, wrap) <= radius && !liveTiles.Contains(candidate))
                        return false;
                }
            }
            return true;
        }
    }
}
