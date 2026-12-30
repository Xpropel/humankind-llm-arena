using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class Native411MatrixBuilder
{
    private static void ApplyZeroRenderAckSync(Dictionary<string, object?> matrix, List<RouteRecord> routes)
    {
        int internalOnlyCount = routes.Count(r => Native411MatrixData.ZeroRenderAckInternalOnlyClasses.Contains(r.NativeClass));
        int totalAckCount = routes.Count(r => Native411MatrixData.ZeroRenderAckAllClasses.Contains(r.NativeClass));
        int bridgeDirect = routes.Count(r => r.HasBridgeConstructor);
        Require(internalOnlyCount == 5, $"Expected 5 internal-only ZeroRenderBattleAckShim classes, got {internalOnlyCount}");
        Require(totalAckCount == 6, $"Expected 6 total ZeroRenderBattleAckShim classes, got {totalAckCount}");
        Require(bridgeDirect + internalOnlyCount == 226, $"Expected 226 total direct constructors (221+5), got {bridgeDirect + internalOnlyCount}");

        if (matrix["routes"] is List<object?> routeObjs)
        {
            foreach (object? item in routeObjs)
            {
                if (item is not Dictionary<string, object?> dict) continue;
                string cls = dict.TryGetValue("nativeClass", out object? n) && n is string s ? s : string.Empty;
                dict["isZeroRenderAckShim"] = Native411MatrixData.ZeroRenderAckAllClasses.Contains(cls);
                dict["zeroRenderAckInternalOnly"] = Native411MatrixData.ZeroRenderAckInternalOnlyClasses.Contains(cls);
            }
        }
        if (matrix["totals"] is Dictionary<string, object?> totals)
        {
            totals["zeroRenderAckInternalOnlyCount"] = internalOnlyCount;
            totals["zeroRenderAckTotalConstructed"] = totalAckCount;
            totals["bridgeDirectPlusZeroRenderAckTotal"] = bridgeDirect + internalOnlyCount;
        }
        matrix["zeroRenderAckInternalOnlyClasses"] = Native411MatrixData.ZeroRenderAckInternalOnlyClasses
            .OrderBy(x => x, StringComparer.Ordinal).Select(x => (object?)x).ToList();
    }

    private static string RenderZeroRenderAckSection(List<RouteRecord> routes)
    {
        int internalOnly = routes.Count(r => Native411MatrixData.ZeroRenderAckInternalOnlyClasses.Contains(r.NativeClass));
        int bridgeDirect = routes.Count(r => r.HasBridgeConstructor);
        string list = string.Join(", ", Native411MatrixData.ZeroRenderAckInternalOnlyClasses.OrderBy(x => x, StringComparer.Ordinal).Select(x => "`" + x + "`"));
        return "\n## ZeroRenderBattleAckShim Sync (E18)\n\n" +
               $"- **`bridgeDirect` (player/BridgeDirect, pinned)**: `{bridgeDirect}`\n" +
               $"- **`zeroRenderAckInternalOnlyCount` (`system-internal-or-passive`, no player tool)**: `{internalOnly}` ({list})\n" +
               $"- **`bridgeDirectPlusZeroRenderAckTotal`**: `{bridgeDirect + internalOnly}` (`OrderBattleResultAcknowledge` is the 6th shim class and is already counted in `{bridgeDirect}` as `player-wired`).\n";
    }
}
