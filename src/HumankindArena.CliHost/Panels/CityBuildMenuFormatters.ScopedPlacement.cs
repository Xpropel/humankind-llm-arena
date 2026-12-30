using System.Text;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static void AppendPlacementLegend(List<string> legendParts, ulong cityId, bool includesReplacements,
        IReadOnlyList<string> snapshotOverbuildDefs, int zeroSnapshotCount, bool hasLiveOverbuildOnly)
    {
        if (includesReplacements)
        {
            legendParts.Add("Snapshot sites can include `ReplacesBuilt`. Check the exact city and item in `map_city` before placing. Sites do not transfer between items.");
        }
        else if (snapshotOverbuildDefs.Count > 0)
        {
            string previewArg = snapshotOverbuildDefs.Count == 1 ? snapshotOverbuildDefs[0] : "<Def>";
            legendParts.Add($"free snapshot hexes only, excludes `ReplacesBuilt` overbuilds; call `map_city(cityId=\"{cityId}\", previewItem=\"{previewArg}\", compact=true)` for full Free + `ReplacesBuilt` overbuild candidates");
        }
        if (zeroSnapshotCount > 0)
        {
            legendParts.Add("`0` unqueued hexes in turn-start AI snapshot: snapshot can omit newly valid Free/`Ruin` hexes & `ReplacesBuilt` overbuilds — inspect live Free, `Ruin`, and `ReplacesBuilt` overbuild candidates via `map_city`");
        }
        if (hasLiveOverbuildOnly)
        {
            legendParts.Add("`free 0, ReplacesBuilt N` = 0 empty hexes remain, but N built quarters of other types can still be legally overbuilt (destroyed yields shown in `Loses:...`)");
        }
    }

    // A page can start at any row. Keep a complete site and its city/item together even
    // when the cost row and placement rows fall on different pages of the catalog.
    private static void AppendCatalogSites(StringBuilder output, ulong city, string item,
        string summary, IEnumerable<string> candidates, bool requiresSiteOrder)
    {
        const int lineLimit = 1900;
        // The row with the project badge can be on an earlier catalog page.
        string scope = $"[cityId={city} item={item}]" + (requiresSiteOrder ? " [op=start_shared]" : "");
        int start = output.Length;
        output.Append(summary).Append(' ').Append(scope).Append(": ");
        int emitted = 0;
        foreach (string candidate in candidates)
        {
            if (emitted > 0 && output.Length - start + 2 + candidate.Length > lineLimit)
            {
                output.AppendLine();
                start = output.Length;
                output.Append("    - ").Append(scope).Append(" sites continued: ");
                emitted = 0;
            }
            if (emitted > 0) output.Append("; ");
            output.Append(candidate);
            emitted++;
        }
        output.AppendLine();
    }
}
