#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Viewer-only vassal/liege tribute extraction from the viewer's own
    /// <c>Economy.MoneyBreakdown</c> <c>Effect_Vassal_Tribute</c> modifiers.
    /// Never walks foreign vassal settlements.
    /// </summary>
    public static class VassalTributeScope
    {
        public const string VassalTributeDescriptorName = "Effect_Vassal_Tribute";

        public static void TryReadFromMoneyBreakdown(
            IList<PropertyBreakdownLineDto> moneyBreakdown,
            out decimal? tributeReceivedFromVassalsExact,
            out decimal? tributePaidToLiegeExact)
        {
            tributeReceivedFromVassalsExact = null;
            tributePaidToLiegeExact = null;
            if (moneyBreakdown == null) return;

            decimal receivedSum = 0m;
            bool hasReceived = false;
            decimal paidSum = 0m;
            bool hasPaid = false;

            for (int i = 0; i < moneyBreakdown.Count; i++)
            {
                var line = moneyBreakdown[i];
                if (line == null || !line.GainExact.HasValue) continue;
                if (!string.Equals(line.DescriptorName, VassalTributeDescriptorName, StringComparison.Ordinal))
                    continue;

                decimal gain = line.GainExact.Value;
                if (string.Equals(line.Operation, "Add", StringComparison.OrdinalIgnoreCase) && gain >= 0m)
                {
                    receivedSum += gain;
                    hasReceived = true;
                }
                else if (string.Equals(line.Operation, "Percent", StringComparison.OrdinalIgnoreCase) && gain <= 0m)
                {
                    paidSum += -gain;
                    hasPaid = true;
                }
            }

            if (hasReceived) tributeReceivedFromVassalsExact = receivedSum;
            if (hasPaid) tributePaidToLiegeExact = paidSum;
        }
    }
}
