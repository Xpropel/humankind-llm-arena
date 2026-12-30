using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class SettlementCompleteState
    {
        public ulong SettlementGuid { get; set; }
        public string Name { get; set; }
        public string Status { get; set; }
        public string CityFlags { get; set; }
        public bool IsCapital { get; set; }
        public bool IsAbleToProduce { get; set; }
        [NativeSentinel("Native invalid original owner empire index sentinel (-1 = none/unknown).")]
        public int OriginalEmpireIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public int TileIndex { get; set; }
        public int MainTerritoryIndex { get; set; }
        public int FoundationTurn { get; set; }
        /// <summary>Static Expansionist annexation duration from <c>Settlement.TurnToSteal</c> via <c>AffinityActionHelper.GetNumberOfTurnToStealTerritory</c> (e.g., 5 for City, 3 for Camp). NOT an active steal countdown.</summary>
        public int TurnsToBeStolen { get; set; }
        public bool HasHarbour { get; set; }
        public bool HasAirport { get; set; }
        public float? Fortification { get; set; }
        public int MilitiaCount { get; set; }
        public List<int> AttachedTerritoryIndices { get; set; } = new List<int>();
        public List<DetachOptionDto> DetachOptions { get; set; } = new List<DetachOptionDto>();
        public List<AttachableTerritoryDto> AttachableTerritories { get; set; } = new List<AttachableTerritoryDto>();

        // Yields & Population & Stability
        public FimsDto Yields { get; set; } = new FimsDto();
        public float? FoodProduced { get; set; }
        public float? PopulationConsumption { get; set; }
        public float? GrowthNet { get; set; }
        public float? GrowthStock { get; set; }
        public float? GrowthLimit { get; set; }
        // Missing on archived frames. Never derive a cap or a prior yield from the current rate.
        public float? MaxPopulationGainedPerTurn { get; set; }
        public float? ProductionNetBeforeAffinityBonus { get; set; }
        public float? ScienceNetBeforeAffinityBonus { get; set; }
        public SettlementUiInputsDto UiInputs { get; set; }
        public SettlementLiveMeasuresDto LiveMeasures { get; set; }
        public float? Population { get; set; }
        public float? PopulationLimit { get; set; }
        public int? QueuedPopulation { get; set; }
        public float? StabilityCurrent { get; set; }
        public float? StabilityTarget { get; set; }
        public string CurrentPublicOrderState { get; set; }
        public string TargetPublicOrderState { get; set; }
        public bool? IsInCrisis { get; set; }
        public string PublicOrderEffectDefinitionName { get; set; }

        // Special Modes & Settlement Actions
        public bool ScienceModeActive { get; set; }
        public bool MoneyModeActive { get; set; }
        public bool IndustryModeActive { get; set; }
        public SettlementActionDto EvolveCityAction { get; set; }
        public SettlementActionDto RaiseReservistAction { get; set; }
        public SettlementActionDto ProcessionAction { get; set; }
        public SettlementActionDto InquisitionAction { get; set; }
        public SettlementActionDto BanishAction { get; set; }
        public SettlementActionDto SacrificeAction { get; set; }
        public List<ActiveStatusDto> ActiveStatuses { get; set; } = new List<ActiveStatusDto>();

        public SiegeSummaryDto ActiveSiege { get; set; }

        // Workplaces (Specialists) & Assignment Policy
        /// <summary>Legacy (Batch 1) field kept for old-JSON compatibility; may stay empty.</summary>
        public string AssignmentPolicyName { get; set; } = string.Empty;

        /// <summary>
        /// Native policy definition, mirrored to AssignmentPolicyName for older clients.
        /// Verify the four weights before interpreting an empty name as Expert.
        /// </summary>
        public string PopulationAssignmentPolicyName { get; set; } = string.Empty;

        /// <summary>
        /// Batch 2 (P0-B): per-op city_admin availability/cost/failure/cooldown/unlock summaries
        /// with target-specific evidence listed under AbsorbableCities and PurchasableTerritories.
        /// Empty = not extracted for this settlement.
        /// </summary>
        public List<SettlementActionSummaryDto> SettlementActionSummaries { get; set; } = new List<SettlementActionSummaryDto>();

        /// <summary>
        /// Batch 2 (P0-B): per-deposit develop_deposit diagnostics for own camps/cities
        /// (READY / LOCKED(reason) / ALREADY EXTRACTED). Never populated for foreign settlements.
        /// </summary>
        public List<DepositDevelopmentOptionDto> DepositDevelopmentOptions { get; set; } = new List<DepositDevelopmentOptionDto>();

        public List<WorkplaceSlotDto> Workplaces { get; set; } = new List<WorkplaceSlotDto>();
        public List<string> WorkplacePriorityOrder { get; set; } = new List<string>();
        public List<AvailableSpawnDto> AvailableSpawns { get; set; } = new List<AvailableSpawnDto>();

        /// <summary>
        /// Batch 3 (P1): per-spawn-type CURRENT spawn slots (engine
        /// <c>Settlement.UnitSpawnPositionsPerUnitSpawnType</c>, normally at most one row per
        /// Land / Maritime / Air / Missile type). Extracted for the viewer's own settlements only
        /// (foreign settlements always leave it empty). This is the state that
        /// <c>change_unit_spawn_position</c> mutates; <see cref="AvailableSpawns"/> remains the
        /// separate list of engine-offered candidate/selectable pins. Fail-closed: an empty list
        /// means "not extracted", never "this city has no spawn points".
        /// </summary>
        public List<UnitSpawnSlotDto> UnitSpawnSlots { get; set; } = new List<UnitSpawnSlotDto>();

        /// <summary>Individual quotes for absorbing this settlement into the named target. A different target requires its own quote.</summary>
        public List<MergeCityOptionDto> AbsorbableCities { get; set; } = new List<MergeCityOptionDto>();
        public List<BuyTerritoryOptionDto> PurchasableTerritories { get; set; } = new List<BuyTerritoryOptionDto>();

        // Districts, Infrastructures, Queue & Full Valid Build Menu
        public int ExtensionDistrictsCount { get; set; }
        public List<PropertyBreakdownLineDto> StabilityBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> FoodBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> IndustryBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> MoneyBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> ScienceBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public bool? InfluenceBreakdownAvailable { get; set; }
        public bool? PollutionBreakdownAvailable { get; set; }
        public List<int> PollutionBreakdownTerritories { get; set; } = new List<int>();
        public List<PropertyBreakdownLineDto> InfluenceBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> PollutionBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<DistrictCompleteState> Districts { get; set; } = new List<DistrictCompleteState>();
        // Confirmed from the complete native built list, including a real empty list.
        public bool? BuiltInfrastructuresObserved { get; set; }
        public List<BuiltInfrastructureDto> BuiltInfrastructures { get; set; } = new List<BuiltInfrastructureDto>();
        // ConstructionQueue.CurrentResourceStock is a Single reserve, independent of
        // the FixedPoint invested into the first queued order or shared project.
        public float? CurrentProductionStock { get; set; }
        public decimal? CurrentProductionInvested { get; set; }

        /// <summary>
        /// Engine count of the settlement's own districts. Null when unavailable (the
        /// <see cref="Districts"/> list may be capped, so its Count is not the true total).
        /// </summary>
        public int? OwnDistrictsTotalCount { get; set; }
        public List<QueuedConstructionDto> ConstructionQueue { get; set; } = new List<QueuedConstructionDto>();
        public List<AvailableConstructionDto> AvailableConstructions { get; set; } = new List<AvailableConstructionDto>();
    }

    public sealed class DetachOptionDto
    {
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex {get;set;}=-1;
        /// <summary>Native detachment flags. A failed read leaves both fields null.</summary>
        public string FailureFlags {get;set;}
        public bool? CanDetachNow {get;set;}
    }

    public sealed class AttachableTerritoryDto
    {
        public ulong CampSettlementGuid {get;set;}
        public string AttachCurrency {get;set;}="";
        public int TerritoryIndex { get; set; }
        public float? AttachCost { get; set; }
        public decimal? AttachCostExact { get; set; }
        public string FailureFlags { get; set; }
        /// <summary>Current department verdict, independent of price. If null, cost and flags
        /// may come from the player's listed option and do not authorize an order.</summary>
        public bool? CanAttachNow { get; set; }
    }

    public sealed class AvailableSpawnDto
    {
        [NativeSentinel("Native invalid spawn tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public string UnitSpawnType { get; set; } = string.Empty;
        public string FailureFlags { get; set; } = string.Empty;

        /// <summary>
        /// Batch 3 (P1): true when this candidate tile is the settlement's currently selected spawn
        /// point for <see cref="UnitSpawnType"/> (i.e. it equals the matching
        /// <see cref="UnitSpawnSlotDto.TileIndex"/>). Fail-closed: false for old Bridge snapshots
        /// that do not extract spawn facts.
        /// </summary>
        public bool IsSelected { get; set; }

        /// <summary>
        /// Batch 3 (P1): true only when <see cref="FailureFlags"/> is empty, mirroring the human UI
        /// condition under which a spawn pin is clickable. Fail-closed: false for old Bridge snapshots
        /// (<c>change_unit_spawn_position</c> must stay hidden for those).
        /// </summary>
        public bool CanSelectNow { get; set; }
    }

    /// <summary>
    /// Batch 3 (P1): one current spawn slot of a viewer-owned settlement (engine
    /// <c>Settlement.UnitSpawnPositionsPerUnitSpawnType</c>). Coexists with
    /// <see cref="SettlementCompleteState.AvailableSpawns"/> (the candidate pin list); extractors keep
    /// both views consistent. Fail-closed defaults: -1 / empty / false means "unknown / not extracted",
    /// never a fabricated spawn position.
    /// </summary>
    public sealed class UnitSpawnSlotDto
    {
        /// <summary>Canonical engine UnitSpawnType name: Land | Maritime | Air | Missile; "" = unknown.</summary>
        public string UnitSpawnType { get; set; } = string.Empty;

        /// <summary>
        /// True when the engine stores a valid spawn position for this type
        /// (<c>SpawnPosition.IsWorldPositionValid()</c>). False = no spawn district / unknown.
        /// </summary>
        public bool HasSpawnPoint { get; set; }

        /// <summary>Current spawn tile index (-1 = unknown / no stored position).</summary>
        [NativeSentinel("Native invalid spawn tile index sentinel (-1 = unknown/no stored position).")]
        public int TileIndex { get; set; } = -1;

        /// <summary>Current spawn tile column (-1 = unknown / no stored position).</summary>
        [NativeSentinel("Native invalid spawn hex column sentinel (-1 = unknown/no stored position).")]
        public int Column { get; set; } = -1;

        /// <summary>Current spawn tile row (-1 = unknown / no stored position).</summary>
        [NativeSentinel("Native invalid spawn hex row sentinel (-1 = unknown/no stored position).")]
        public int Row { get; set; } = -1;

        /// <summary>
        /// True when this row is the engine's currently selected spawn position for
        /// <see cref="UnitSpawnType"/> (the human UI would render it as the selected pin). False =
        /// no selected position / not extracted (fail-closed).
        /// </summary>
        public bool IsSelected { get; set; }

        /// <summary>
        /// True when at least one engine-offered candidate for this spawn type can be selected right
        /// now (a matching <see cref="SettlementCompleteState.AvailableSpawns"/> row with empty
        /// FailureFlags). This is the signal used to mount <c>change_unit_spawn_position</c> and to
        /// hint alternatives; false = no selectable candidate / not extracted (fail-closed).
        /// </summary>
        public bool CanSelectNow { get; set; }

        /// <summary>
        /// True when the CURRENT stored tile of this slot is itself still a selectable candidate
        /// (matching candidate row with empty FailureFlags), i.e. the saved selection is valid now.
        /// False = stale/blocked/no position (fail-closed).
        /// </summary>
        public bool IsValidForSelection { get; set; }

        /// <summary>
        /// Engine failure flags of the current slot when it is not selectable (matching candidate's
        /// Failures; "NotASpawnDistrict" when no candidate row matches). Empty = none / unknown.
        /// </summary>
        public string FailureFlags { get; set; } = string.Empty;

        /// <summary>
        /// Engine unlock source providing this spawn type (district / technology name); empty = not
        /// extracted / unknown. Purely informational, never inferred.
        /// </summary>
        public string UnlockSource { get; set; } = string.Empty;

        /// <summary>
        /// Optional L1 <c>Settlement.HasAvailableUnitPerSpawnType</c> fact: true when the viewer has a
        /// unit available to build for this spawn type. False = unknown / not extracted (fail-closed).
        /// </summary>
        public bool HasAvailableUnitToBuild { get; set; }
        public bool BuildAvailabilityKnown { get; set; }
    }

    public sealed class MergeCityOptionDto
    {
        public ulong TargetCityGuid { get; set; }
        public string TargetCityName { get; set; } = string.Empty;
        public bool CanMergeNow { get; set; }
        public string FailureFlags { get; set; } = string.Empty;
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        /// <summary>
        /// True when live Influence-mode merge_city runs under differing Money vs Influence
        /// instant-cost speed multipliers (engine quirk B9); null when flags or multipliers are unreadable.
        /// </summary>
        public bool? UsesMoneySpeedMultiplierOnInfluence { get; set; }
    }

    public sealed class BuyTerritoryOptionDto
    {
        [NativeSentinel("Native invalid seller empire index sentinel (-1 = unknown).")]
        public int TargetEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex { get; set; } = -1;
        public bool CanBuyNow { get; set; }
        public string FailureFlags { get; set; } = string.Empty;
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
    }

    public sealed class SettlementActionDto
    {
        public int? EffectDurationTurns {get;set;}
        public bool? EffectIsPermanent {get;set;}
        public string ActionName { get; set; }
        public bool IsAvailable { get; set; }
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        public decimal? MoneyCostExact { get; set; }
        public decimal? InfluenceCostExact { get; set; }
        public decimal? PopulationCostExact { get; set; }
        public string CurrencyType { get; set; }
        public string FailureFlags { get; set; }

        // Batch 2 (P0-B): per-op legality detail (L1 SettlementActionInfo / department predicates).
        // Nullable native currency amounts, preserving reported zero. The merged Cost/CurrencyType above remain the legacy surface.
        public float? MoneyCost { get; set; }
        public float? PopulationCost { get; set; }
        public float? InfluenceCost { get; set; }
        public int? CooldownDuration { get; set; }
        public int? RemainingCooldown { get; set; }
        public string StatusDefinitionName { get; set; } = string.Empty;
        public bool IsToggledOn { get; set; }

        /// <summary>"Type|Name|SubElement" unlock source from <c>ActionUnlockInfo</c>; empty = none/unknown.</summary>
        public string UnlockSource { get; set; } = string.Empty;

        /// <summary>Readable unlock requirement (e.g. "Era 2" / "Technology_X"); empty = unknown.</summary>
        public string UnlockRequirement { get; set; } = string.Empty;

        /// <summary>Engine <c>SettlementActionWarning</c> flags; empty = none/unknown.</summary>
        public string WarningFlags { get; set; } = string.Empty;
    }

    public sealed class ActiveStatusDto
    {
        public string DefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public int RemainingTurns { get; set; }
        public int InitialDuration { get; set; }
        public int TurnWhenApplied { get; set; }
        public string State { get; set; } = string.Empty;
    }

    /// <summary>
    /// Batch 2 (P0-B): siege state. Full viewer-safe field set mirrors <c>Interop.SiegeInfo</c>
    /// (the same data the human siege pin / battle-screen siege panel reads), filtered by the Bridge:
    /// besieger/defender get full fields; a third party only gets fields for a tile it can currently
    /// see (otherwise the whole siege row — including its count — is dropped). Numeric unknowns are -1;
    /// string unknowns are empty. Legacy Batch 1 fields are kept at the top.
    /// </summary>
    public sealed partial class SiegeSummaryDto
    {
        // ---- Batch 1 legacy fields (kept; extractor may mirror the new fields into them) ----
        public int MainBesiegerEmpireIndex { get; set; }
        /// <summary>Global allocation index, exposed only in a host-only snapshot.</summary>
        public int? NativeBattleIndex { get; set; }
        /// <summary>Index into this viewer’s ActiveBattles. No relation to the global allocation order.</summary>
        public int? ViewerBattleSlot { get; set; }
        public int? MilitiaUnitsCount { get; set; }
        public int? SiegeEnginesCount { get; set; }
        public List<ulong> BesiegingArmyGuids { get; set; } = new List<ulong>();
        public List<ulong> DefendingArmyGuids { get; set; } = new List<ulong>();

        // ---- Batch 2 (P0-B): full viewer-safe SiegeInfo surface ----
        public ulong SiegeGuid { get; set; }

        /// <summary>Siege battle GUID — pass as <c>siege_command(battleId=...)</c>; 0 = unknown.</summary>
        public ulong BattleGuid { get; set; }

        public ulong SettlementGuid { get; set; }
        public string SettlementName { get; set; } = string.Empty;

        /// <summary>None | WaitTurn | Sortie | Assault | "" (unknown) (<c>Interop.SiegeStates</c>).</summary>
        public string SiegeState { get; set; } = string.Empty;

        [NativeSentinel("Native invalid siege tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid siege hex column sentinel (-1 = unavailable).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid siege hex row sentinel (-1 = unavailable).")]
        public int Row { get; set; } = -1;
        [NativeSentinel("Native invalid besieger empire index sentinel (-1 = unknown).")]
        public int BesiegerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid defender empire index sentinel (-1 = unknown).")]
        public int DefenderEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid original owner empire index sentinel (-1 = none/unknown).")]
        public int OriginalOwnerEmpireIndex { get; set; } = -1;

        /// <summary>Besieger | Defender | ThirdPartyVisible | "" (unknown).</summary>
        public string ViewerRole { get; set; } = string.Empty;

        public float? SettlementFortification { get; set; }
        public decimal? SettlementFortificationExact { get; set; }
        public float? SiegeWorksStock { get; set; }
        public float? SiegeWorksNet { get; set; }
        public float? SiegeWorksMax { get; set; }
        public bool? CanLaunchSortie { get; set; }
        public bool? CanLaunchAssault { get; set; }
        public bool? WaitingForBesiegerFirstAction { get; set; }

        /// <summary>Engine <c>SiegeEngineFailureFlags</c> (e.g. "None"/"CoastalSiege"); empty = unknown.</summary>
        public string SiegeEngineFailureFlags { get; set; } = string.Empty;

        public string MilitiaDefinitionName { get; set; } = string.Empty;
        public string MilitiaLocalizedName { get; set; } = string.Empty;
        public int? CurrentMilitiaCount { get; set; }
        public float? MilitiaFatigueStock { get; set; }
        public float? MilitiaFatigueNet { get; set; }
        public float? MilitiaFatigueMax { get; set; }

        // v0.6.5 (P0-1 / SRC-001/LIVE-01): canonical militia maximum size (engine
        // SiegeInfo.MilitiaMaximumSize); -1 = unknown. MilitiaFatigueMax above keeps its true
        // "fatigue cap" semantics - the extractor must never mirror the militia SIZE into it.
        public float? MilitiaMaximumSize { get; set; }

        /// <summary>
        /// v0.6.5 (P0-1): provenance of the emitted siege values: "UI" | "L1" | "Merged" | "" (unknown).
        /// Lets renderers show whether a ZeroRender session fell back to live L1 facts.
        /// </summary>
        public string SiegeDataSource { get; set; } = string.Empty;

        /// <summary>v0.6.5 (P0-1): true when the row is stale (UI frame empty / L1 fallback used).</summary>
        public bool SiegeDataStale { get; set; }
        public float? BesiegersCombatStrength { get; set; }
        public decimal? BesiegersCombatStrengthExact { get; set; }
        public float? DefendersCombatStrength { get; set; }
        public decimal? DefendersCombatStrengthExact { get; set; }
        public string FortificationImprovementDefinitionName { get; set; } = string.Empty;
        public string FortificationLocalizedName { get; set; } = string.Empty;
        public bool IsVisibleToViewer { get; set; }

        /// <summary>Main besieger army GUID (0 = unknown).</summary>
        public ulong BesiegerArmyGuid { get; set; }

        /// <summary>Native <c>DepartmentOfTheInterior.IsCityBreached(settlement)</c>; null for non-participants or when unavailable.</summary>
        public bool? IsCityBreached { get; set; }

        /// <summary>True when <see cref="MilitiaFatigueMax"/> came from the live speed-scaled formula (<c>100 * DefaultGameSpeedMultiplier</c>); null when unavailable or non-participant.</summary>
        public bool? MilitiaFatigueMaxSpeedScaled { get; set; }

        /// <summary>Concise reason showing which <c>CanEmpireLaunchAssault</c> OR-branch holds or why assault is blocked; null for non-participants or when unavailable.</summary>
        public string SiegeAssaultReason { get; set; }

        /// <summary>Ceiling turns until next militia attrition loss (<c>Math.Ceiling(MilitiaFatigueStock / MilitiaFatigueNet)</c>) when stock &gt;= 0 and net &gt; 0; null otherwise or for non-participants.</summary>
        public int? TurnsUntilMilitiaLoss { get; set; }

        public static float? ComputeSpeedScaledMilitiaFatigueMax(decimal? gameSpeedMultiplier)
        {
            if (!gameSpeedMultiplier.HasValue || gameSpeedMultiplier.Value <= 0m || gameSpeedMultiplier.Value > decimal.MaxValue / 100m)
                return null;
            float scaled = (float)(100m * gameSpeedMultiplier.Value);
            if (float.IsNaN(scaled) || float.IsInfinity(scaled) || scaled <= 0f)
                return null;
            return scaled;
        }

        public static int? ComputeTurnsUntilMilitiaLoss(float? stock, float? net)
        {
            if (!stock.HasValue || !net.HasValue)
                return null;
            float s = stock.Value;
            float n = net.Value;
            if (float.IsNaN(s) || float.IsInfinity(s) || float.IsNaN(n) || float.IsInfinity(n))
                return null;
            if (s < 0f || n <= 0f)
                return null;
            double turns = Math.Ceiling((double)s / (double)n);
            if (double.IsNaN(turns) || double.IsInfinity(turns) || turns < 0d || turns > int.MaxValue)
                return null;
            return (int)turns;
        }

        public static string FormatSiegeAssaultReason(bool? canLaunchAssault, bool viewerIsBesieger, int? enginesCount, bool? isCityBreached)
            => FormatSiegeAssaultReason(canLaunchAssault, viewerIsBesieger, enginesCount, isCityBreached, null);

        public static string FormatSiegeAssaultReason(bool? canLaunchAssault, bool viewerIsBesieger, int? enginesCount, bool? isCityBreached, string siegeState)
        {
            if (string.Equals(siegeState, "Assault", StringComparison.OrdinalIgnoreCase))
                return "active:assault_in_progress";
            if (!canLaunchAssault.HasValue)
                return null;
            if (!canLaunchAssault.Value)
                return viewerIsBesieger
                    ? "blocked:no_engines_unbreached_no_land_or_artillery"
                    : "blocked:not_attacker";

            var reasons = new List<string>(3);
            if (enginesCount.HasValue && enginesCount.Value > 0)
                reasons.Add("engines=" + enginesCount.Value);
            if (isCityBreached == true)
                reasons.Add("breached");
            if (reasons.Count == 0)
                reasons.Add("land/CanBreach/Artillery");
            return "allowed:" + string.Join("+", reasons);
        }
    }

    public sealed class WorkplaceSlotDto
    {
        public string WorkplaceType { get; set; }
        /// <summary>Current native assignment weight. Unavailable on older views, camps and incomplete reads.</summary>
        public int? AssignmentPriority { get; set; }
        public float? AssignedPopulation { get; set; }
        public float? MaxSlots { get; set; }
        public float? GainPerPopulation { get; set; }
    }

    public sealed partial class DistrictCompleteState
    {
        public string Unicity { get; set; }
        public bool? AllowsBoroughExtension {get;set;}
        public ulong DistrictGuid { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string DistrictType { get; set; }
        public string Status { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public int TileIndex { get; set; }
        public bool IsMainBorough { get; set; }
        public bool IsFortified { get; set; }
        public bool IsAdministrative { get; set; }
        public float? RansackHealthRatio { get; set; }
        public float? StealthDetection { get; set; }
        // Batch 1 (P0-A): inactive flags string, fortification level and live health ratio (human-visible only).
        public string InactiveFlags { get; set; }
        public int? FortificationLevel { get; set; }
        public float? HealthRatio { get; set; }
        // Per-district contributions. Missing game properties remain null even
        // when the legacy aggregate Yields object needs a nonnullable number.
        public float? PublicOrderNet { get; set; }
        public float? PollutionNet { get; set; }
        public float? PollutionHealingNet { get; set; }
        public FimsDto Yields { get; set; } = new FimsDto();
    }

    public sealed class BuiltInfrastructureDto
    {
        public string FamilyName { get; set; }
        public bool? IsLastOfFamily { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
    }

    // Populated only when the native Settlement screen agrees with the viewer,
    // queue ID, position and definition for every entry. Null means no UI quote.
    public sealed class QueuePresentationDto
    {
        public bool MoneyAllowed {get;set;}
        public bool MoneyAffordable {get;set;}
        public bool PopulationAllowed {get;set;}
        public bool? PopulationButtonVisible {get;set;}
        public bool PopulationAffordable {get;set;}
        public bool InfluenceAllowed {get;set;}
        public bool InfluenceAffordable {get;set;}
        public float? InfluenceCost {get;set;}
        public decimal? InfluenceCostExact {get;set;}
        // Legacy only. FillConstructionInfoFor does not populate the per-entry ConstructionFrame.
        public int? ConstructionFrame {get;set;}
        // Native ISimulationEntityWithFrame.Frame of the verified owner's ConstructionQueue.
        // This is neither an individual order's creation time nor the sandbox frame.
        public int? ConstructionQueueFrame {get;set;}
        public decimal? ProductionCostExact {get;set;}
        public decimal? ProductionInvestedExact {get;set;}
        public decimal? ProductionGainExact {get;set;}
        public string FailureFlags {get;set;}
        public int InitialPopulationCost {get;set;}
        public bool InitialPopulationAffordable {get;set;}
        public bool Started {get;set;}
        public bool Frozen {get;set;}
        public float? PopulationBuyoutIndustry {get;set;}
        public float? ProductionGain {get;set;}
        public int? RemainingProductionTurns {get;set;}
        public int? ProductionTurns {get;set;}
    }
}
