#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ResourceReceiptDtoExtensions
    {

        // The UI totals and the separate fixed-point ledger may legitimately differ.
        private static bool Count(int n) => n >= 0 && n < int.MaxValue;
        private static bool BonusCount(decimal? n) => !n.HasValue || (n.Value >= 0m && n.Value < int.MaxValue);

        public static bool Fits(this ResourceReceiptDto source, float? access) =>
            source != null && Count(source.Cities) && Count(source.Outposts) && Count(source.Foreign) &&
            Count(source.Spy) && Count(source.Leech) &&
            BonusCount(source.UnlockedBonusAccess) && BonusCount(source.GameDifficultyAccess) &&
            (!access.HasValue || access>=0 && !float.IsInfinity(access.Value));
    }
}
