#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class MinorFactionDisplayExtensions
    {

        // Legacy API for older diagnostics.
        /// <remarks>@native-sentinel Returns -1f when TreatyInfluenceCostExact is null.</remarks>
        [NativeSentinel("Legacy float wrapper returning -1f when TreatyInfluenceCostExact is null.")]
        public static float TreatyInfluenceCost(this MinorFactionRelationDto source, int slot)
        {
            decimal? exact = source.TreatyInfluenceCostExact(slot);
            return exact.HasValue ? (float)exact.Value : -1f;
        }
    }
}
