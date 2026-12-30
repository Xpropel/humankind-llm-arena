#nullable disable
using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BalanceReading
    {
        public static decimal FromRaw(int raw,int scale)
        {
            if (scale<=0)throw new ArgumentOutOfRangeException(nameof(scale));
            if (raw==int.MinValue || raw==int.MaxValue)throw new ArgumentOutOfRangeException(nameof(raw));
            return raw/(decimal)scale;
        }

        public static bool Consistent(float? displayed,decimal? exact,int? raw=null,int? scale=null)
        {
            if (scale<=0 || raw==int.MinValue || raw==int.MaxValue)return false;
            if (scale.HasValue || raw.HasValue)
            {
                if (!scale.HasValue)return false;
                if (!raw.HasValue)return !exact.HasValue && !displayed.HasValue;
                if (exact!=FromRaw(raw.Value,scale.Value))return false;
            }
            if (!displayed.HasValue)return !exact.HasValue;
            if (float.IsNaN(displayed.Value) || float.IsInfinity(displayed.Value))return false;
            return !exact.HasValue || (float)exact.Value==displayed.Value;
        }

        // Legacy display values have no raw integer. Preserve the shortest round-trip
        // value and avoid imposing a particular game build's scale.
        public static decimal Value(float displayed,decimal? exact=null) => exact ??
            decimal.Parse(displayed.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture);

        public static decimal? Money(EconomyAndResourcesState e) => e?.MoneyStockExact ??
            (e?.MoneyStock is float n?Value(n):(decimal?)null);
        public static decimal? Influence(EconomyAndResourcesState e) => e?.InfluenceStockExact ??
            (e?.InfluenceStock is float n?Value(n):(decimal?)null);

        public static bool Matches(float? displayed,decimal? exact,decimal requested) =>
            exact.HasValue ? Consistent(displayed,exact) && exact.Value==requested :
                displayed is float n && Value(n)==requested;
    }
}
