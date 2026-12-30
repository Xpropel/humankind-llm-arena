using HumankindArena.Contracts;
#nullable disable

namespace HumankindLLMBridge
{
    /// <summary>
    /// Central Batch-1 fairness gate that strips non-human-visible (private / future) information from
    /// foreign army, unit and squadron DTOs.
    /// <para>
    /// A real human player can inspect a <b>visible</b> foreign army's location, territory, total
    /// combat strength, health, unit definitions/types, movement speed, visible stance and whether it
    /// is fighting — but never its upkeep, experience/veterancy, stealth values, upgrade offers,
    /// multi-turn go-to plans, overtime actions or damage/death countdowns. Those are AI-internal
    /// state, so exposing them to another LLM empire is a cross-empire information leak.
    /// </para>
    /// <para>
    /// The policy switch lives in <see cref="BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats"/>
    /// (T1) and is applied centrally here instead of per-field so a future DTO field cannot silently
    /// leak by forgetting an inline ternary.
    /// </para>
    /// </summary>
    internal static class ForeignArmyDesensitizer
    {
        /// <summary>True only for the viewer's own army; all foreign/minor army private stats are stripped.</summary>
        public static bool ShouldExposePrivateStats(bool isOwnArmy)
        {
            return BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(isOwnArmy);
        }

        /// <summary>Strips AI-private fields in place. Call only for a foreign army.</summary>
        public static void Sanitize(ArmyCompleteState army)
        {
            if (army == null) return;

            // Economy / upkeep ledger: never visible for a foreign army.
            army.Upkeep = null;
            army.UpkeepExact = null;

            // Stealth system internals (value/max/detection) are hidden AI state.
            army.OwnCondition = null;
            army.StealthValue = null;
            army.StealthMax = null;
            army.StealthDetection = null;

            // Multi-turn order / overtime actions are the owner's plans (future information).
            army.OvertimeRemainingTurns = null;
            army.ActiveOvertimeAction = string.Empty;
            army.GoToDestinationTileIndex = null;
            army.GoToDestinationTurn = null;

            // Transport and naval damage counters belong to the acting seat.
            army.AircraftCarrierArmyGuid = null;
            army.LostAtSeaDamageRatio = null;
            army.IsLostAtSeaFatal = null;
            army.TurnsBeforeDyingInDeepWater = null;

            // AI flags can repeat a private order even after the typed fields have been cleared.
            // Mission state has no public counterpart tied to this observer.
            army.Flags = string.Empty;
            army.IsAutoExplore = null;
            army.IsLocked = null;
            army.IsInvisible = null;
            army.IsIntelGatherer = null;
            army.MercenaryDurationInTurns = null;
            army.State = null;
            army.IsLostAtSea = null;
            army.OvertimeTurnsEstimatedAtStart = null;
            army.CanUpgradeAnyNow = null;
            army.UpgradeReadyUnitCount = null;
            army.UpgradeCandidateUnitCount = null;
            army.UpgradeTotalCost = null;
            army.UpgradeBudgetLimited = null;
            army.UpgradeFailureFlags = string.Empty;
            army.HealFailureFlags = string.Empty;
            army.HasUpgradeRightHere = null;

            // Unit-tag availability can reveal hidden abilities; human UI does not list them for enemies.
            if (army.AvailableUnitTags != null) army.AvailableUnitTags.Clear();

            // Heal diagnostics & nomadic growth bar are own-only private state.
            army.CanHealNow = null;
            army.HealCost = null;
            army.HealCostExact=null; army.HealMasks=null; army.UpgradeMasks=null;
            army.HealCostKnown = null;
            army.HealFailureReason = string.Empty;
            army.NomadicGrowthStock = null;
            army.NomadicGrowthLimit = null;

            if (army.Units == null) return;
            for (int i = 0; i < army.Units.Count; i++)
            {
                Sanitize(army.Units[i]);
            }
        }

        /// <summary>Strips AI-private unit fields in place (upkeep, XP/veterancy, upgrades, remaining MP, heal).</summary>
        public static void Sanitize(UnitCompleteState unit)
        {
            if (unit == null) return;

            unit.UnitGuid = null;
            unit.CustomName = null;
            unit.PopCost = null;
            unit.Upkeep = null;
            unit.UpkeepExact = null;
            unit.OwnAbilityTags = null;
            unit.Operations = null;
            unit.OwnCondition = null;
            unit.IsPatrolling = null;
            unit.Experience = null;
            unit.VeterancyLevel = null;

            unit.UpgradeFailureFlags = string.Empty;
            unit.UpgradeBlockedReason = string.Empty;
            unit.HealFailureFlags = string.Empty;
            unit.HasUpgradeRightHere = null;
            unit.HasUpgrade = null;
            unit.CanUpgradeNow = null;
            unit.UpgradeDefinitionName = string.Empty;
            unit.UpgradeCost = null;
            unit.UpgradeRequirementsFor = string.Empty;
            unit.UpgradeRequirements?.Clear();

            unit.CanHealNow = null;
            unit.HealCost = null;
            unit.HealCostExact=null; unit.HealMasks=null; unit.UpgradeMasks=null;
            unit.UpgradeCostExact=null; unit.HealResourcesMet=null; unit.UpgradeResourcesMet=null;
            unit.HealCostKnown = null;

            // Remaining movement points are not part of the human-visible enemy tooltip
            // (only the unit type's movement SPEED is knowable); strip the live ratio.
            unit.MovementRatio = null;
            unit.MovementRatioExact = null;
        }

        /// <summary>Strips AI-private squadron fields in place (upkeep, per-unit upkeep/veterancy, remaining MP).</summary>
        public static void Sanitize(SquadronCompleteState squadron)
        {
            if (squadron == null) return;

            squadron.IsLockedByAirStrike = null;
            squadron.OwnCarrierArmyGuid = null;
            squadron.AircraftCarrierArmyGuid = null;
            squadron.MaxUnitCapacity = null;
            squadron.OwnRosterVerified = null;
            squadron.OwnHealthRegen = null;
            squadron.OwnStealthDetection = null;
            squadron.OwnStealthValueExact = null;
            squadron.OwnStealthMaxExact = null;
            squadron.OwnStealthRegenExact = null;
            squadron.OwnTurnsToReplenishStealth = null;
            squadron.OwnTurnsToDepleteStealth = null;
            squadron.OwnStealthRegenFailures = null;
            squadron.OwnUncoveredCauseFlags = null;
            squadron.OwnAirfieldDistrictGuid = null;
            squadron.OwnAirfieldStatus = null;
            squadron.OwnAirfieldInactiveFlags = null;
            squadron.OwnPatrolQueuedUnitGuids = null;
            squadron.OwnAwakeState = null;
            squadron.OwnSquadronType = null;
            squadron.CanFlyWholeSquadronNow = null;
            squadron.OwnPatrolCoveredTerritoryIndices = null;
            squadron.SquadronState = string.Empty;
            squadron.IsLockedByBattle = null;
            squadron.IsInvisible = null;
            squadron.Upkeep = null;
            squadron.UpkeepExact = null;
            squadron.MovementRatio = null;
            squadron.MovementRatioExact = null;

            if (squadron.Units == null) return;
            for (int i = 0; i < squadron.Units.Count; i++)
            {
                Sanitize(squadron.Units[i]);
            }
        }
    }
}
