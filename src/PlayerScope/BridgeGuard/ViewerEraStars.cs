#nullable disable
using System;

namespace HumankindArena.PlayerScope
{
    // The UI copies every pool position. The viewer AI array contains only
    // allocated positions, compacted in the original slot order. Compare the
    // exact underlying FixedPoint bits before attaching the detailed fields.
    public static class ViewerEraStars
    {
        // Historical recordings may include the next-occurrence evaluation.
        // The wiki exposes a rule definition, never that computed private value.
        public static bool LegacyPreview(string bridgeVersion) =>
            Version.TryParse(bridgeVersion,out var v) && v<new Version(0,6,20);

        public static bool SameRow(int slot,int allocated,
            (string name,string orientation,int levels,int level,int score,int target) detail,
            (string name,string orientation,int levels,int level,int score,int target) current) =>
            slot>=0 && allocated==slot && !string.IsNullOrWhiteSpace(detail.name) &&
            !string.IsNullOrWhiteSpace(detail.orientation) &&
            detail.levels>0 && detail.level>=0 && detail.level<=detail.levels && detail.Equals(current);

        public static int? EarnedTurn(int[] unlocks,int index,int earned,int turn)
        {
            if (unlocks==null || index<0 || index>=earned || index>=unlocks.Length ||
                earned==int.MaxValue || unlocks[index]<0 || unlocks[index]>turn || turn==int.MaxValue)
                return null;
            return unlocks[index];
        }
    }
}
