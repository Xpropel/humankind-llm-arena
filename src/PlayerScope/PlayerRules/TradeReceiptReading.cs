using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope;

public readonly record struct ExchangeDeliveryReading(
    int Delivered,
    int Expected,
    bool IsFrozen,
    bool IsShortSupplied,
    bool IsLeeched);

public static class TradeReceiptReading
{
    // Only an unambiguous entitlement can be assigned to a paid license. Never fall back
    // to a legacy number when a newer snapshot contains incomplete or conflicting evidence.
    public static int? Received(this TradedResourceOfferDto offer)
    {
        if (offer == null || offer.PurchasedCount <= 0 || offer.IsSharedExchange == true) return null;
        var active = offer.ValidAccesses;
        var frozen = offer.FrozenAccesses;
        if (offer.NativeDeliveredAccessCount is decimal nd)
        {
            if (offer.ReceivedCount.HasValue || offer.SharedCount != 0 || active == null || frozen == null)
                return null;
            if (nd < 0m || nd != decimal.Truncate(nd) || nd > offer.PurchasedCount)
                return null;
            if ((offer.ExchangeRoadStatus == "Destroyed" || offer.ExchangeRoadStatus == "None") &&
                active.Count == 0 && frozen.Count == 0 && nd == 0m)
                return 0;
            if ((long)active.Count + frozen.Count != 1) return null;
            var row = active.Count == 1 ? active[0] : frozen[0];
            if (row == null || row.Value != offer.PurchasedCount || row.ShortSupply < 0 ||
                row.LeechedResources < 0) return null;
            if (frozen.Count == 1)
                return nd == 0m && (offer.ExchangeRoadStatus == null || offer.ExchangeRoadStatus == "Suspended")
                    ? 0 : null;
            if (offer.ExchangeRoadStatus is "Suspended" or "Destroyed" or "None") return null;
            long computed = (long)row.Value - row.ShortSupply - row.LeechedResources;
            if (computed < 0 || computed != (long)nd) return null;
            return (int)nd;
        }
        if (active == null && frozen == null)
            return offer.ReceivedCount is int n && n >= 0 && n <= offer.PurchasedCount ? n : null;
        if (active == null || frozen == null || offer.SharedCount != 0 ||
            (long)active.Count + frozen.Count != 1) return null;
        var line = active.Count == 1 ? active[0] : frozen[0];
        if (line == null || line.Value != offer.PurchasedCount || line.ShortSupply < 0 ||
            line.LeechedResources < 0) return null;
        long value = (long)line.Value - line.ShortSupply - line.LeechedResources;
        if (value < 0) return null;
        return frozen.Count == 1 ? 0 : (int)value;
    }

    // Native shared-resource exchanges replace paid bought counts with seller-produced shared
    // copies. Legacy mixed rows without IsSharedExchange stay null so paid/shared never conflate.
    public static ExchangeDeliveryReading? SharedDelivery(this TradedResourceOfferDto offer)
    {
        if (offer == null || offer.ReceivedCount.HasValue || offer.SharedCount < 0) return null;
        bool applies = offer.IsSharedExchange == true ||
            (offer.IsSharedExchange == null && offer.PurchasedCount == 0 && offer.SharedCount > 0);
        if (!applies) return null;
        var active = offer.ValidAccesses;
        var frozen = offer.FrozenAccesses;
        if (active == null || frozen == null) return null;
        if (offer.IsSharedExchange == true &&
            (offer.ExchangeRoadStatus == "Destroyed" || offer.ExchangeRoadStatus == "None") &&
            active.Count == 0 && frozen.Count == 0 && offer.NativeDeliveredAccessCount == 0m)
        {
            int zeroExpected = offer.SharedCount > 0 ? offer.SharedCount : offer.AvailableCount;
            return zeroExpected > 0 ? new ExchangeDeliveryReading(0, zeroExpected, false, false, false) : null;
        }
        if ((long)active.Count + frozen.Count != 1) return null;
        var line = active.Count == 1 ? active[0] : frozen[0];
        if (line == null || line.Value <= 0 || line.ShortSupply < 0 || line.LeechedResources < 0)
            return null;
        int expected;
        if (offer.IsSharedExchange == true)
        {
            if (frozen.Count == 1)
            {
                if (offer.SharedCount > 0 && offer.SharedCount != line.Value &&
                    offer.ExchangeRoadStatus != "Suspended")
                    return null;
                expected = line.Value;
            }
            else if (offer.SharedCount > 0)
            {
                if (line.Value != offer.SharedCount)
                {
                    if (!(offer.NativeDeliveredAccessCount is decimal activeNd &&
                          offer.AvailableCount > 0 && line.Value == offer.AvailableCount &&
                          (long)line.Value - line.ShortSupply - line.LeechedResources == activeNd))
                        return null;
                }
                expected = line.Value;
            }
            else
            {
                if (!(offer.NativeDeliveredAccessCount is decimal activeNd &&
                      (offer.AvailableCount <= 0 || line.Value == offer.AvailableCount) &&
                      (long)line.Value - line.ShortSupply - line.LeechedResources == activeNd))
                    return null;
                expected = line.Value;
            }
        }
        else
        {
            if (line.Value != offer.SharedCount) return null;
            expected = offer.SharedCount;
        }
        if (frozen.Count == 1)
        {
            if (offer.NativeDeliveredAccessCount is decimal fnd && fnd != 0m) return null;
            if (offer.ExchangeRoadStatus != null && offer.ExchangeRoadStatus != "Suspended") return null;
            return new ExchangeDeliveryReading(0, expected, true, false, false);
        }
        if (offer.ExchangeRoadStatus is "Suspended" or "Destroyed" or "None") return null;
        long val = (long)line.Value - line.ShortSupply - line.LeechedResources;
        if (val < 0 || val > int.MaxValue) return null;
        if (offer.NativeDeliveredAccessCount is decimal nd && nd != val) return null;
        return new ExchangeDeliveryReading((int)val, expected, false, line.ShortSupply > 0, line.LeechedResources > 0);
    }
}
