#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Resolve engine ranking without assigning a score or revealing filtered map positions.</summary>
    public static class MapPlacementOrdering
    {
        // Do not assume the index space is ValidTiles slots or map indices. Require a complete, unambiguous
        // permutation of the active prefix before translating to viewer-visible tile IDs.
        public static List<int> VisibleOrder(int[] sorted, int[] tileIds, HashSet<int> visible)
        {
            var result = new List<int>();
            if (sorted == null || tileIds == null || visible == null || tileIds.Length == 0 ||
                sorted.Length < tileIds.Length) return result;
            var ids = new HashSet<int>(tileIds);
            if (ids.Count != tileIds.Length || !visible.IsSubsetOf(ids)) return result;
            bool slots = true, world = true, identical = true;
            var seen = new HashSet<int>();
            for (int i = 0; i < tileIds.Length; i++)
            {
                int id = sorted[i];
                if (id < 0 || !seen.Add(id)) return result;
                slots &= id < tileIds.Length;
                world &= ids.Contains(id);
                identical &= id < tileIds.Length && tileIds[id] == id;
            }
            if ((!slots && !world) || (slots && world && !identical)) return result;
            for (int i = 0; i < tileIds.Length; i++)
            {
                int id = slots ? tileIds[sorted[i]] : sorted[i];
                if (visible.Contains(id)) result.Add(id);
            }
            return result;
        }
    }
}
