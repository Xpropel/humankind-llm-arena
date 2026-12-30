using Amplitude.Mercury.Interop;

namespace HumankindLLMBridge
{
    internal static class AffinitySource
    {
        // GetCulturalAffinityActionInfos initializes both outputs first. The
        // scenario and DepartmentOfDevelopment checks can return before the
        // cooldown test or the RPN cost read. Only these two bits are set
        // after that point. The territory check is a separate query.
        internal static bool CulturalQuoteRead(AffinityActionFailureFlags empire) =>
            (empire & ~(AffinityActionFailureFlags.ActionNotReady |
                AffinityActionFailureFlags.NotEnoughMoney))==0;

        // Synchronize multiplies by a literal zero if no reservist unit
        // definition exists. A real unit may itself have a zero price.
        internal static decimal? ReservistPrice(MilitaristAffinityInfo info) =>
            info.ReservistArmyUnitDefinition==null ? null :
                NativeValue.ExactPrice(info.RaiseReservistArmyPopulationInstantCost);
    }
}
