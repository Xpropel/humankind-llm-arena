#nullable disable
namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Pure client-side constants and helpers for megacity merge quote metadata (Bug B9).
    /// Named MergeCityQuoteRules (not ExpansionQuote) to avoid colliding with HumankindArena.CliHost.ExpansionQuote.
    /// Never recomputes native CanCityBeMergedIntoCity quotes.
    /// </summary>
    public static class MergeCityQuoteRules
    {
        /// <summary>Raw Amplitude.Mercury.Data.Simulation.EmpireMiscFlags.BuyOutpostWithMoney bit (1UL &lt;&lt; 21 = 2097152).</summary>
        public const ulong BuyOutpostWithMoneyFlag = 2097152UL;

        /// <summary>
        /// Returns true when merge_city runs in Influence mode and the engine's Money vs Influence
        /// instant-cost speed multipliers differ (Humankind Bug B9: native Influence path applies
        /// MoneyInstantCostMultiplier instead of InfluenceInstantCostMultiplier).
        /// Fails closed (false) when Money currency is active or either multiplier is unavailable.
        /// </summary>
        public static bool ShouldWarnMergeCityB9(bool usesMoneyCurrency, decimal? moneyMult, decimal? influenceMult)
        {
            if (usesMoneyCurrency || !moneyMult.HasValue || !influenceMult.HasValue)
                return false;
            return moneyMult.Value != influenceMult.Value;
        }
    }
}
