using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class PropertyBreakdownLineDto
    {
        public string Label { get; set; } = string.Empty;
        public float? Gain { get; set; }
        public string BaseValue { get; set; } = string.Empty;
        public int? GainRaw { get; set; }
        public decimal? GainExact { get; set; }
        public int? TerritoryIndex { get; set; }
        public int? BaseValueCode { get; set; }
        public string DescriptorName { get; set; }
        public string SourceType { get; set; }
        public string Operation { get; set; }
    }

    public sealed class HexNeighborEdgeDto
    {
        public string Direction { get; set; } = string.Empty;
        [NativeSentinel("Native invalid neighbor tile index sentinel (-1 = unavailable/off-map).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public bool? HasRidge { get; set; }
        // Historical recordings only. The AI debug flag can identify hidden spawn points.
        public bool? IsExploitable { get; set; }
        // Direct comparison with the native downstream direction. A movement
        // penalty is available only on a specific engine route.
        public bool? FlowsToNeighbour { get; set; }
        /// <summary>Rendered route types pointing at this live neighbour. Null means unobserved.
        /// An empty array means no such type on this direction. Never contains a raw direction mask.</summary>
        public string[] VisibleRoadTypes { get; set; }
        // Legacy recordings only.
        public bool? CrossesRiver { get; set; }
        public int? RiverDownstreamMask { get; set; }
    }

    public sealed class FimsDto
    {
        public float? Food { get; set; }
        public float? Industry { get; set; }
        public float? Money { get; set; }
        public float? Science { get; set; }
        public float? Influence { get; set; }
        public float? Faith { get; set; }
        public float? Stability { get; set; }
        public float? Pollution { get; set; }
        public float? StealthDetection { get; set; }
    }

    public sealed partial class MapVisionState
    {
        public int TotalWorldTiles { get; set; }
        public int ExploredTileCount { get; set; }
        public int VisibleTileCount { get; set; }
        public int? DetectedTileCount { get; set; }
        public bool HexTilesIncluded { get; set; }
        public bool? RawTileYieldsFilteredInBridge { get; set; }
        /// <summary>Additional occupation evidence for already visible city centers.
        /// The list can be partial. No construction, production or command state.</summary>
        public System.Collections.Generic.List<OccupiedCityObservationDto> VisibleOccupiedCities {get;set;}
        public List<string> DeedContinentNames { get; set; } // Only the named, viewer-bound deed targets. No area mapping.
        public List<TerritoryCompleteState> ExploredTerritories { get; set; } = new List<TerritoryCompleteState>();
        public List<HexTileCompleteState> ExploredHexTiles { get; set; } = new List<HexTileCompleteState>();
        public List<CuriosityDto> VisibleCollectibles { get; set; } = new List<CuriosityDto>();
    }

    public sealed class TerritoryCompleteState
    {
        public int TerritoryIndex { get; set; }
        public string Name { get; set; }
        public int? ContinentIndex { get; set; }
        public string ContinentName { get; set; }
        public bool? IsOcean { get; set; }
        public bool? IsCoastal { get; set; }
        public bool? IsIsland { get; set; }
        public bool? IsNewWorld { get; set; }
        public int VisualCenterColumn { get; set; }
        public int VisualCenterRow { get; set; }
        public int VisualCenterTileIndex { get; set; }
        // Both readings require full exploration. A fractional ratio reveals the hidden denominator.
        public int? TotalTileCount { get; set; }
        public float? ExploredRatio { get; set; }
        public bool? AnyClaimableTile { get; set; }

        /// <summary>Seat-visible current holder/occupier ID (reflects Settlement.Empire, NOT permanent peace/surrender treaty ownership when CityFlags.Captured is set), -1 for unclaimed, null for an unidentified owner or missing reading.</summary>
        public int? OwnerEmpireIndex { get; set; }
        public ulong SettlementGuid { get; set; }
        /// <summary>Owning settlement's center, possibly in another territory. Foreign centers require live sight.</summary>
        [NativeSentinel("Native invalid or FoW-masked owning settlement center tile index sentinel (-1 = none/hidden).")]
        public int SettlementCenterTileIndex { get; set; } = -1;
        public string SettlementName { get; set; }
        public string SettlementStatus { get; set; }
        public bool? IsOwnedByCity { get; set; }
        public bool? HasHarbour { get; set; }
        public bool? HasAirport { get; set; }
        public bool? HasAirField { get; set; }
        public bool? HasTrainStation { get; set; }
        public bool? HasMissileSilo { get; set; }
        public bool? HasMilitaryDistrict { get; set; }
        /// <summary>Counts and facilities are null outside the viewer’s current coverage.</summary>
        public int? NumberOfDistricts { get; set; }
        /// <summary>Counts are null while part of the territory remains unexplored. Use named explored tiles.</summary>
        public int? NaturalWonderCount { get; set; }
        public int? LandmarkCount { get; set; }
        public bool? IsBeingTakenAway { get; set; }
        public float? SettleInfluenceCost { get; set; }
        /// <summary>Dead/unpopulated on v0.6.17: engine synchronizer writes placeholder <c>0</c> rather than a genuine per-territory quote; left <c>null</c> on live frames for binary/archive compatibility.</summary>
        public float? StealTerritoryCost { get; set; }

        // v0.6.5 (P1-6 / SRC-054, Interop.TerritoryInfo): public territorial status the human map
        // shows for explored territories. Measurements unavailable to this viewer remain null.
        public bool? Claimed { get; set; }

        /// <summary>True when at least one empire currently patrols the territory (derived from the bitmask).</summary>
        public bool? Patrolled { get; set; }

        /// <summary>Raw engine <c>PatrolledByEmpires</c> empire bitmask. Null is unknown, zero means none.</summary>
        public int? PatrolledByEmpireBits { get; set; }

        /// <summary>Engine <c>AdministrativeDistrictTileIndex</c> (admin center); -1 = none/unknown.</summary>
        [NativeSentinel("Native AdministrativeDistrictTileIndex sentinel (-1 = none/unknown).")]
        public int AdminCenterTileIndex { get; set; } = -1;

        /// <summary>Engine <c>DemilitarizedByEmpireIndex</c>; -1 = none/unknown.</summary>
        [NativeSentinel("Native DemilitarizedByEmpireIndex sentinel (-1 = not demilitarized/unknown).")]
        public int DemilitarizedByEmpireIndex { get; set; } = -1;

        /// <summary>Engine <c>RoundHouseIndex</c>; -1 = none/unknown.</summary>
        [NativeSentinel("Native RoundHouseIndex sentinel (-1 = none/unknown).")]
        public int RoundHouseIndex { get; set; } = -1;

        [NativeSentinel("Native invalid or unresolved dominant culture empire index sentinel (-1 = none/unknown).")]
        public int DominantCultureEmpireIndex { get; set; } = -1;
        // Batch 1 (P0-A): raw InfluencerBeliefIndex kept when belief -> empire resolution fails (-1 empire).
        [NativeSentinel("Native InfluencerBeliefIndex sentinel (-1 = none/unknown; retained when belief-to-empire lookup fails).")]
        public int DominantCultureBeliefIndex { get; set; } = -1;
        [NativeSentinel("Native invalid dominant religion index sentinel (-1 = none/unknown).")]
        public int DominantReligionIndex { get; set; } = -1;

        public List<TerritoryAdjacencyDto> Adjacencies { get; set; } = new List<TerritoryAdjacencyDto>();
        public List<ResourceDepositDto> ExploredResourceDeposits { get; set; } = new List<ResourceDepositDto>();
        public List<ulong> VisibleArmyGuids { get; set; } = new List<ulong>();
    }

    public sealed class TerritoryAdjacencyDto
    {
        public int AdjacentTerritoryIndex { get; set; }
        public string TransitionType { get; set; }
    }

    public sealed class ResourceDepositDto
    {
        public int DepositIndex { get; set; }
        public string ResourceName { get; set; }
        public string LocalizedResourceName { get; set; }
        public bool IsStrategic { get; set; }
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TerritoryIndex { get; set; }
        /// <summary>False when the player knows this deposit but cannot observe its current improvements.</summary>
        public bool ExtractorStateKnown { get; set; }
        /// <summary>DistrictInfo.ExtractResource on a verified tile. Missing/hidden observations remain null.</summary>
        public bool? HasExtractor { get; set; }
        /// <summary>Exact current ResourceDepositStates name. Empty means unknown or out of sight.</summary>
        public string DepositState { get; set; } = string.Empty;
        /// <summary>Active ransack only. Interpret only when DepositState is known.</summary>
        public bool? IsRansacked { get; set; }
        /// <summary>Own deposit's observed provided access count. Foreign or unavailable readings stay null.</summary>
        public int? ProvidedAccessCount { get; set; }
        /// <summary>Seat-visible current holder/occupier ID (reflects Settlement.Empire, NOT permanent peace/surrender treaty ownership when CityFlags.Captured is set), -1 for unclaimed, null for an unidentified owner or missing reading.</summary>
        public int? OwnerEmpireIndex { get; set; }
    }

    public sealed class CuriosityDto
    {
        public int CollectibleIndex { get; set; }
        public string CollectibleType { get; set; }
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TerritoryIndex { get; set; }
        public bool DetectedThroughFog { get; set; }
        public bool? IsAvailableToCollect { get; set; }

        // v0.6.5 (P1-6 / SRC-060): canonical collectible surface. CuriosityDto is the existing Contract
        // class for Interop.CollectibleInfo rows (Map.VisibleCollectibles); DefinitionName is the
        // canonical alias of CollectibleType and IsVisible/IsCollected mirror the per-viewer bits
        // (EmpireAvailabilityBits / EmpireCollectedBits). Fail-closed: empty/false = unknown.
        public string DefinitionName { get; set; } = string.Empty;
        public bool IsVisible { get; set; }
        public bool IsCollected { get; set; }
    }

    public sealed class HexTileCompleteState
    {
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TerritoryIndex { get; set; }
        /// <summary>ExploredFogged | LiveVisible | Detected | GodOmniscient</summary>
        public string VisibilityState { get; set; }
        public string Biome { get; set; } = string.Empty;
        public string TerrainType { get; set; }
        public int Elevation { get; set; }
        public int RidgeBitmask { get; set; }
        public bool IsWater { get; set; }
        public bool HasRiver { get; set; }
        public bool? IsChokePoint { get; set; }
        public bool? HigherThanNeighbours { get; set; }
        public string MovementType { get; set; }
        public float? MovementCost { get; set; }
        public string NodeFlags { get; set; }
        /// <summary>Raw terrain, river and viewer-revealed POI yields. Excludes empire and settlement modifiers.
        /// Null if native components are unavailable. This is neither a site preview nor the settlement's output.</summary>
        public FimsDto BaseFims { get; set; }
        public string LandmarkName { get; set; } = string.Empty;
        /// <summary>Raw Point-Of-Interest definition name (e.g. POI_NaturalModifier08). Separate from
        /// LandmarkName (true landmark) so consumers such as Natural Reserve placement rules can detect
        /// natural-modifier POIs without masquerading them as landmarks.</summary>
        public string PoiName { get; set; } = string.Empty;
        public string NaturalWonderName { get; set; } = string.Empty;
        public string DistrictName { get; set; }
        [NativeSentinel("Native Tile.ResourceDepositIndex sentinel (-1 = no deposit/unknown).")]
        public int ResourceDepositIndex { get; set; } = -1;
        public string ResourceDepositName { get; set; }
        [NativeSentinel("Native Tile.CollectibleIndex sentinel (-1 = no collectible/unknown).")]
        public int CollectibleIndex { get; set; } = -1;
        public ulong? VisibleDistrictGuid { get; set; }
        public ulong VisibleArmyGuid { get; set; }
        public ulong VisibleSquadronGuid { get; set; }
        public int? BattleUnitIndex { get; set; }
        public int BorderDistance { get; set; }
        public List<HexNeighborEdgeDto> Neighbors { get; set; } = new List<HexNeighborEdgeDto>();
    }

    /// <summary>
    /// Batch 2 (P0-B): one row of the unified city-admin availability summary
    /// (<see cref="SettlementCompleteState.SettlementActionSummaries"/>). Target-specific merge quotes
    /// are reported separately in <see cref="SettlementCompleteState.AbsorbableCities"/>. Fail-closed defaults:
    /// <see cref="CanDoNow"/>=false and empty strings mean "unknown / not proven available".
    /// </summary>
    public sealed class SettlementActionSummaryDto
    {
        /// <summary>Tool-facing operation name (e.g. "procession", "merge_city", "buy_territory").</summary>
        public string OperationName { get; set; } = string.Empty;

        /// <summary>Engine <c>SettlementActionInfo</c>/definition name backing this op; empty = unknown.</summary>
        public string ActionName { get; set; } = string.Empty;

        /// <summary>Item/definition the action would use (wonder, project, policy, revolution state...).</summary>
        public string ItemName { get; set; } = string.Empty;

        /// <summary>True for a current verdict, false when unavailable, null on legacy rows without explicit evidence.</summary>
        public bool? AvailabilityKnown { get; set; }

        /// <summary>True only when the engine-reported validity/flags prove the op can be issued now.</summary>
        public bool CanDoNow { get; set; }

        /// <summary>Raw engine validity flag (AI snapshot <c>IsValid</c>); false also covers unknown.</summary>
        public bool IsAvailable { get; set; }

        /// <summary>Merged single-currency cost kept for legacy renderers. Null if unavailable.</summary>
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        public decimal? MoneyCostExact { get; set; }
        public decimal? InfluenceCostExact { get; set; }
        public decimal? PopulationCostExact { get; set; }

        public float? MoneyCost { get; set; }
        public float? InfluenceCost { get; set; }
        public float? PopulationCost { get; set; }

        /// <summary>Money | Influence | Population | "" (unknown).</summary>
        public string CurrencyType { get; set; } = string.Empty;

        public string FailureFlags { get; set; } = string.Empty;
        public int? CooldownDuration { get; set; }
        public int? RemainingCooldown { get; set; }

        /// <summary>"Type|Name|SubElement" unlock source; empty = none/unknown.</summary>
        public string UnlockSource { get; set; } = string.Empty;

        /// <summary>Readable unlock requirement; empty = unknown.</summary>
        public string UnlockRequirement { get; set; } = string.Empty;

        public string WarningFlags { get; set; } = string.Empty;
        public string StatusDefinitionName { get; set; } = string.Empty;
        public bool IsToggledOn { get; set; }

        /// <summary>Reserved/unpopulated on v0.6.17 (default <c>0</c>). Now null. Target-specific quotes are emitted in <see cref="SettlementCompleteState.AbsorbableCities"/> and <see cref="SettlementCompleteState.PurchasableTerritories"/>.</summary>
        public ulong? TargetGuid { get; set; }
        /// <summary>Reserved/unpopulated on v0.6.17 (default <c>-1</c>). Now null. Target-specific territory quotes are emitted in <see cref="SettlementCompleteState.PurchasableTerritories"/>.</summary>
        public int? TargetTerritoryIndex { get; set; }
        [NativeSentinel("Reserved legacy target empire index sentinel (unpopulated, future int?; -1 = unpopulated/unknown).")]
        public int TargetEmpireIndex { get; set; } = -1;
    }

    /// <summary>
    /// Batch 2 (P0-B): one resource prerequisite of an available construction
    /// (L4 <c>ConstructibleDefinition.ResourceAccessPrerequisites</c> / L1 <c>ResourceAccessInfo</c>).
    /// </summary>
    public sealed class ResourceRequirementDto
    {
        public string ResourceName { get; set; } = string.Empty;
        public string ResourceDefinitionName { get; set; } = string.Empty;
        public bool IsStrategic { get; set; }
        public float? MinimalLevelAccess { get; set; }
        public float? OptimalLevelAccess { get; set; }
    }

    /// <summary>Revealed deposit on a currently visible tile of an owned settlement.
    /// Each validator reports its own result. Missing, false and zero are distinct.</summary>
    public sealed class DepositDevelopmentOptionDto
    {
        [NativeSentinel("Native invalid resource deposit index sentinel (-1 = unknown).")]
        public int DepositIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unavailable).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unavailable).")]
        public int Row { get; set; } = -1;
        [NativeSentinel("Native invalid territory index sentinel (-1 = unavailable).")]
        public int TerritoryIndex { get; set; } = -1;
        public string ResourceName { get; set; }
        public string NormalizedResourceId { get; set; }
        public string LocalizedResourceName { get; set; }
        public bool? IsStrategic { get; set; }
        public string ExtractorDefinitionName { get; set; }
        public string ExtractorLocalizedName { get; set; }
        public bool? ExtractionUnlocked { get; set; }
        public bool? IsInSettlementCatalog { get; set; }
        // Counts of rows matching this definition in the viewer's own catalogs.
        // A missing catalog is unknown. A row may have multiple providers.
        public int? CatalogMatchCount { get; set; }
        public int? SimulationCatalogMatchCount { get; set; }
        public bool? IsAvailable { get; set; }
        public bool? IsPlacementValid { get; set; }
        public string FailureFlags { get; set; }
        public string FullFailureFlags { get; set; }
        public string PlacementFailureFlags { get; set; }
        public EngineFlags FailureMask { get; set; }
        public EngineFlags FullFailureMask { get; set; }
        public EngineFlags PlacementMask { get; set; }
        public bool? AlreadyExtracted { get; set; }
        public float? InfluenceInstantCost { get; set; }
        public float? InfluenceBuyoutCost { get; set; }
        public float? InfluenceTotalCost { get; set; }
        public decimal? InfluenceTotalExact { get; set; }
        public float? MoneyInstantCost { get; set; }
        public float? MoneyBuyoutCost { get; set; }
        public float? MoneyTotalCost { get; set; }
        public decimal? MoneyTotalExact { get; set; }
        public float? PopulationInstantCost { get; set; }
        public float? PopulationCost { get; set; }
        public bool? CanAffordInfluence { get; set; }
        public bool? CanAffordMoneyInstant { get; set; }
        public bool? CanAffordMoney { get; set; }
        public bool? CanAffordPopulation { get; set; }
        // New snapshots expose both stages. CanBuyWith* is the intersection.
        // Legacy recordings carry only the site order validator.
        public DepositPurchaseChecks PurchaseChecks { get; set; }
        public bool? CanBuyWithMoney { get; set; }
        public bool? CanBuyWithInfluence { get; set; }
        public bool? CanBuyWithPopulation { get; set; }

        // Older recordings used one aggregate prediction plus advice. New snapshots leave them null.
        public bool? CanDevelopNow { get; set; }
        public string BlockReason { get; set; }
        public string RecommendedAction { get; set; }
    }

    public sealed partial class DistrictPlacementOptionDto
    {
        public string BreakdownRequestStatus { get; set; }
        public string BreakdownFailureFlags { get; set; }
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TerritoryIndex { get; set; }

        /// <summary>
        /// Same raw terrain, river and viewer-revealed POI components as HexTileCompleteState.BaseFims.
        /// Excludes empire and settlement modifiers. Use SettlementGain for the placement delta.
        /// </summary>
        public FimsDto RawTileFims { get; set; }

        public bool HasExactEngineBreakdown { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive alias of engine <c>ValidTile.OverallFims</c>.</summary>
        public FimsDto SettlementGain { get; set; }

        // Historical projection. The bridge now returns only visible native inputs.
        public FimsDto ExploitationGain { get; set; }
        // The definition's ExploitedFIMS. Missing if the area cannot be verified in full.
        public EngineFlags ExploitationRuleFims { get; set; }
        public FimsDto SynergyOnDistrictGain { get; set; }
        public FimsDto SynergyOnNeighbourGain { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive net placement delta (<c>ValidTile.OverallFims</c>).</summary>
        public FimsDto OverallFims { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>OutpostRelocationLoss</c> breakdown.</summary>
        public FimsDto RelocationLoss { get; set; }
        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy empire-scope <c>RequestDistrictPlacementBreakdown</c> gain.</summary>
        public FimsDto BreakdownEmpireGain { get; set; }
        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy settlement-scope <c>RequestDistrictPlacementBreakdown</c> gain.</summary>
        public FimsDto BreakdownSettlementGain { get; set; }
        /// <summary>District-scope gain from <c>RequestDistrictPlacementBreakdown</c> (viewer-safe when completed; do not sum with legacy net fields).</summary>
        public FimsDto BreakdownDistrictGain { get; set; }

        /// <summary>
        /// On-demand placement-preview only (never emitted on periodic snapshots; distinct from frozen 0.6.18
        /// FoW-withheld <see cref="OverallFims"/>): direct copy of native <c>ValidTile.OverallFims</c> from
        /// <c>SimulationEvaluator.MakeValidTileSums</c> (never summed in C#), gated on explored/revealed inputs
        /// and live-visible synergy neighbours.
        /// </summary>
        public FimsDto NativeNetDelta { get; set; }

        /// <summary>
        /// On-demand placement-preview only (never emitted on periodic snapshots; distinct from frozen 0.6.18
        /// FoW-withheld <see cref="PreviousFimsOnTile"/>): direct copy of native <c>ValidTile.PreviousFimsOnTile</c>
        /// gated identically to <see cref="NativeNetDelta"/>.
        /// </summary>
        public FimsDto NativeExistingSiteFims { get; set; }

        // Batch 2 (P0-B): legacy/archive exact engine breakdown pieces (FoW-withheld as null on v0.6.17).
        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>ValidTile.PreviousFimsOnTile</c>.</summary>
        public FimsDto PreviousFimsOnTile { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>ValidTile.FimsOnTile</c>.</summary>
        public FimsDto FimsOnTile { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>OverallGains</c>.</summary>
        public FimsDto OverallGains { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>OverallLosses</c>.</summary>
        public FimsDto OverallLosses { get; set; }

        /// <summary>FoW-withheld on v0.6.17 (<c>PlayerViewBoundary.SafePlacementComponents</c> enforces <c>null</c>); legacy archive <c>ValidTile.FimsTier</c>.</summary>
        public int? FimsTier { get; set; }

        public float? BuildTime { get; set; }
        public decimal? BuildTimeExact { get; set; }
        public bool? Showable { get; set; }

        /// <summary>Viewer-visible components only. Null means the engine did not provide the collection.</summary>
        public List<PlacementExploitationDto> ExploitationTiles { get; set; }
        public List<PlacementSynergyDto> Synergies { get; set; }

        /// <summary>Engine <c>ValidTile.Resource</c> (resource name when the tile holds an extractable deposit); empty = none/unknown.</summary>
        public string BonusResource { get; set; } = string.Empty;
    }

    public sealed class PlacementExploitationDto
    {
        public int TileIndex { get; set; }
        public bool HasExploitationDistrict { get; set; }
        public FimsDto RawTerrain { get; set; }
        public EngineFlags CurrentExploitFims { get; set; }
        public List<PlacementProviderDto> Providers { get; set; }
        // Historical masked values for old recordings.
        public FimsDto TerrainGains { get; set; }
        public FimsDto PreviousTerrainGains { get; set; }
    }

    // Only explored, same-settlement extension districts can supply an exploitation rule.
    public sealed class PlacementProviderDto
    {
        public int? TileIndex { get; set; }
        public EngineFlags ExploitedFims { get; set; }
    }

    public sealed class PlacementSynergyDto
    {
        public int TileIndex { get; set; }
        public string Direction { get; set; }
        public string SynergyState { get; set; }
        public FimsDto NewDistrictGains { get; set; }
        public FimsDto NeighbourGains { get; set; }
    }

    /// <summary>Position from the city's placement snapshot, without a corresponding sandbox evaluation.</summary>
    public sealed class SnapshotPlacementSiteDto
    {
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TerritoryIndex { get; set; }
    }

    public sealed class DistrictPlacementPreviewRequestDto
    {
        public PlacementScope Scope {get;set;}
        public ulong SettlementGuid { get; set; }
        public string DistrictDefinitionName { get; set; } = string.Empty;
        /// <summary>Optional tooltip for one evaluated, explored site in the player's own city.</summary>
        public int? BreakdownColumn { get; set; }
        public int? BreakdownRow { get; set; }
    }

    public sealed class DistrictPlacementPreviewResponseDto
    {
        /// <summary>Primary site evaluation status, distinct from the optional single-site breakdown.</summary>
        public string RequestStatus {get;set;}
        /// <summary>Coarse failure category. No coordinates, foreign identities or engine exception text.</summary>
        public string ObservationIssue {get;set;}
        public PlacementScope Scope {get;set;}
        [NativeSentinel("Native invalid simulation SandboxFrame sentinel (-1 = unavailable/unpopulated).")]
        public int ResultFrame {get;set;}=-1;
        public int? BreakdownColumn {get;set;}
        public int? BreakdownRow {get;set;}
        public BoroughLayout Boroughs {get;set;}
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        public ulong SettlementGuid { get; set; }
        public string DistrictDefinitionName { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
        public string Message { get; set; } = string.Empty;
        /// <summary>Only the sandbox evaluation may supply a placement preview and a tooltip target.</summary>
        public List<DistrictPlacementOptionDto> ValidTiles { get; set; } = new List<DistrictPlacementOptionDto>();

        /// <summary>Additional own explored locations from DistrictPlacementSnapshot. Null if the comparison
        /// was unavailable. They do not establish eligibility and carry no cost, synergy or gain fields.</summary>
        public List<SnapshotPlacementSiteDto> SnapshotOnlyTiles { get; set; }

        /// <summary>
        /// Batch 2 (P0-B): engine FIMS-sorted order of valid tile indexes
        /// (<c>DistrictPlacementEvaluation.FimsSortedValidTileIndexes</c>); empty = engine order unavailable.
        /// Used to reorder <see cref="ValidTiles"/> into the human-UI Top-N order without client-side scoring.
        /// </summary>
        public List<int> EngineFimsSortedTileIndices { get; set; } = new List<int>();
    }
}
