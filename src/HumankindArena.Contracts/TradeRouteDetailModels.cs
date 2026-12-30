using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class TradePartnerStateDto
    {
        // Viewer-only visibility of the entire public category, independent of
        // the other empire's stock. Not a statement of legality or price.
        public bool? LuxuryCatalogVisible { get; set; }
        public bool? StrategicCatalogVisible { get; set; }
    }

    /// <summary>
    /// Viewer-scoped active trade route economics, disruption status, and explored transit path.
    /// Extracted from L1 <c>Sandbox.TradeController</c> (<c>ExternalTradeRelations</c> /
    /// <c>BaseTradeRelation</c> / <c>ExternalTradeExchange</c>, or legacy <c>TradeRoadInfo</c>).
    /// Pure game-data forwarding: nullable measurements distinguish unknown/unavailable from 0 or false,
    /// and unmet empire indices are masked as -1.
    /// </summary>
    public sealed class TradeRouteDetailDto
    {
        [NativeSentinel("Native invalid or FoW-masked origin empire index sentinel (-1 = unknown).")]
        public int OriginEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid or FoW-masked destination empire index sentinel (-1 = unknown).")]
        public int DestinationEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid or FoW-masked deposit owner empire index sentinel (-1 = unknown).")]
        public int DepositOwnerIndex { get; set; } = -1;
        public string ResourceType { get; set; }
        public string ResourceName { get; set; }
        // Current exchanges report purchased licenses only. In older recordings a
        // positive raw access count could include shared copies even with no purchase.
        public int? TradedAccessCount { get; set; }
        public decimal? DeliveredAccessCount { get; set; }
        // Historical estimate only. A ResourceTraded notice belongs to the seller
        // and buyer and has no resource key. It cannot be assigned to a route.
        public decimal? SellerGainExact { get; set; }
        // Current import offer per copy, never evidence of a debit or permission to buy.
        public decimal? SetupCostExact { get; set; }
        // One partner link. Do not add this amount across resources on the same link.
        public decimal? LinkUpkeepExact { get; set; }
        /// <summary>Partner-level total link upkeep shared across every resource row on this buyer-seller exchange (never sum across rows on the same partner).</summary>
        public decimal? PartnerLinkUpkeepExact { get; set; }
        public bool? IsForwardTrade { get; set; }
        public string TradeRoadStatus { get; set; }
        public string TradeRoadFlags { get; set; }
        public bool? IsLeeched { get; set; }
        public bool? IsPathIntercepted { get; set; }
        public bool? IsShortSupplied { get; set; }
        public bool? IsSharedResource { get; set; }
        public List<int> ExploredTransitTerritoryIndices { get; set; } = new List<int>();
        public int? UnexploredTransitHopsCount { get; set; }
    }

    public sealed partial class ViewerTradeNetworkDto
    {
        public List<TradeRouteDetailDto> ActiveTradeRoutes { get; set; } = new List<TradeRouteDetailDto>();
    }

    public sealed partial class EmpireResourceStateDto
    {
        /// <summary>Native resource prerequisites for this viewer's corresponding wondrous construction.</summary>
        public decimal? SupremacyConstructionMinimum { get; set; }
        public decimal? SupremacyConstructionOptimal { get; set; }
        /// <summary>Since 0.6.19, only the selected player's dedicated, unmet luxury supremacy
        /// prerequisite when it is a positive exact tooltip count. Ignore older computed values.</summary>
        public int? NativeSupremacyRequiredCount { get; set; }
        /// <summary>Native first-access (flat, non-stacking) luxury effect lines evaluated by Bridge (Descriptor.Category == ResourceFirstAccess).</summary>
        public List<string> FlatEffectLines { get; set; } = new List<string>();
        /// <summary>Native per-copy (scaled) luxury effect lines evaluated by Bridge.</summary>
        public List<string> ScaledEffectLines { get; set; } = new List<string>();
    }
}
