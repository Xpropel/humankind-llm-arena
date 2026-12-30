#nullable disable
using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The Unity process and the orchestrator use different number formatters.
    // Preserve exact Single values, including adjacent quotes, without depending on
    // "R" text. JSON's 4200, 4200.0 and 4200.000 are the same decimal amount.
    internal static class ReviewNumber
    {
        internal static string Price(decimal? value) =>
            value.HasValue ? value.Value.ToString("G29",CultureInfo.InvariantCulture) : "?";

        // Old snapshots only recorded a Single. Never truncate or coerce an
        // invalid amount to zero, or let its conversion overflow an order check.
        internal static decimal? Charge(decimal? exact,float? displayed)
        {
            if (exact.HasValue)return exact>=0?exact:null;
            if (!displayed.HasValue || !(displayed.Value>=0) || float.IsInfinity(displayed.Value))return null;
            return decimal.TryParse(displayed.Value.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,
                CultureInfo.InvariantCulture,out var amount) && (amount!=0 || displayed==0) ? amount : (decimal?)null;
        }

        internal static decimal? Signed(decimal? exact,float? displayed) =>
            exact ?? (displayed<0 ? -Charge(null,-displayed) : Charge(null,displayed));

        internal static decimal? Total(decimal? price,int count)
        {
            if (!price.HasValue || price<0 || count<0)return null;
            try {return price.Value * count;}
            catch (OverflowException ex)
            {
                System.Diagnostics.Trace.TraceWarning("ReviewNumber.Total overflow: " + ex.GetType().Name);
                return null;
            }
        }

        internal static string Bits(float? value)
        {
            if (!value.HasValue)return "?";
            float n=value.Value;
            int bits=n==0 ? 0 : BitConverter.ToInt32(BitConverter.GetBytes(n),0);
            return bits.ToString("X8",CultureInfo.InvariantCulture);
        }
    }
}
