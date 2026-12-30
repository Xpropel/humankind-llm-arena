using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Viewer-owned live Tier-4 MajorEmpire evaluated rule multipliers, Empire base internal rules,
    /// non-Property cooldowns/flags, and current global minor-era rule.
    /// Strictly seat-bound via Bound() before and after reading; never touches another empire's state.
    /// </summary>
    internal static class EmpireLiveRulesFacts
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type TimelineType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Timeline");
        private static readonly Type MinorFactionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorFactionManager");

        private static readonly FieldInfo FiEmpireIndex = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "Index") : null;
        private static readonly FieldInfo FiSbTimeline = SandboxType != null ? AccessTools.Field(SandboxType, "Timeline") : null;
        private static readonly FieldInfo FiSbMinorMgr = SandboxType != null ? AccessTools.Field(SandboxType, "MinorFactionManager") : null;
        private static readonly FieldInfo FiSbFrame = SandboxType != null ? AccessTools.Field(SandboxType, "Frame") : null;
        private static readonly MethodInfo MiTimelineGlobalEra = TimelineType != null ? AccessTools.Method(TimelineType, "GetGlobalEraIndex", Type.EmptyTypes) : null;
        private static readonly FieldInfo FiMinorCurrentEraDef = MinorFactionMgrType != null ? AccessTools.Field(MinorFactionMgrType, "CurrentMinorFactionEraDefinition") : null;
        private static readonly PropertyInfo PiMinorGlobalEra = MinorFactionMgrType != null ? AccessTools.Property(MinorFactionMgrType, "GlobalEra") : null;

        // Verified verbatim against 02_live_property_inventory.json (MajorEmpire Property & EditableProperty).
        private static readonly string[] Tier4MultiplierNames =
        {
            // Original 19 (100% preserved for ABI/test compatibility)
            "CityCap",
            "ExtensionCostCoef",
            "CulturalInfluenceCityCapUpkeep",
            "CivicCostMultiplier",
            "CivicCancelCostMultiplier",
            "ProductionBuyoutCostMultiplier",
            "ResourceDepositSupremacyRatio",
            "SurrenderMoneyMultiplier",
            "GrievanceMoneyMultiplier",
            "MinorFactionTreatyCostMultiplier",
            "LeverageActionCostMultiplier",
            "AgentHardCap",
            "ForeignReligionStrengthMultiplier",
            "StealthDetectionGlobalBonus",
            "FameGainBonus",
            "CulturalEraStarFameMultiplier",
            "StabilityImpactPerNonFollower",
            "BonusPublicOrderOnSettlement",
            "ChangeCapitalCooldown",
            // MR03 P0 MajorEmpire additions
            "CityCountingTowardCap",
            "ExtraCityCount",
            "ConsecutiveTurnEndedWithExtraCities",
            "TechnologyCostReductionFactorByLeechedTechnology",
            "TechnologicalEraOffset",
            "UnlockedStrategicResourcesAccessBonus",
            "UnitCollectionUpkeep",
            "UnitCollectionUpkeepLowUpkeepReduction",
            "TradeUpkeep",
            "WonderCulturalThreshold",
            "WonderCulturalThresholdFactor",
            "WonderCulturalClaimedCount",
            "PrebuiltSiegeEngine",
            "AgentCountingTowardHardCap",
            "OverallQueuedAgent",
            // MR03 P1 MajorEmpire additions
            "KnowledgeThreshold",
            "ResourceDepositInvestmentStock",
            "ResourceDepositInvestmentThreshold",
            "RansackOwnershipFactor",
            "BonusMoneyFromSpoilOfWars",
            "BonusFamePerRansack",
            "BonusFoodPerRansack",
            "BonusInfluencePerRansack",
            "BonusMoneyPerRansack",
            "BonusPopulationPerRansack",
            "BonusSciencePerRansack",
            "BonusMoneyWhenBeingRansacked",
            "BonusInfluencePerIntelCollect",
            "BonusSciencePerIntelCollect",
            "BonusLeveragePerBattleWinWithoutLoss",
            "MoneyBoostFromCultureAffinity",
            "ScienceBoostFromCultureAffinity",
            "WonderBoostFromCultureAffinity",
            "FoodWorkplaceBonusGain",
            "IndustryWorkplaceBonusGain",
            "MoneyWorkplaceBonusGain",
            "ScienceWorkplaceBonusGain",
            "MinorFactionPatronageBonusOnLiberateSettlement",
            "TotalMoneyPerPopPerInfluencedTerritoryOnCapitalIncrease",
            "TotalSciencePerPopPerInfluencedTerritoryOnCapitalIncrease",
            // MR03 P2 MajorEmpire additions
            "RevolutionPointNet",
            "RevolutionPointStock",
            "RevolutionTimer",
            "ConsecutiveTurnEndedInMoneyDeficit",
            "ConsecutiveTurnEndedInInfluenceDeficit",
            "ObservationSatellitesCount",
            "NumberOfAvailableTechnologies",
            "NumberOfLockedByEraTechnologies",
            "NumberOfLockedByTechnologyTechnologies",
            "NumberOfUnlockedTechnologies",
            "GodCityCap"
        };

        // Verified verbatim against 02_live_property_inventory.json (Empire base class, many internal).
        private static readonly string[] EmpireBaseFieldNames =
        {
            "ArmyMaximumSize",
            "ArmyReinforcementCap",
            "AirportUseOilPrerequisite",
            "BuyerLicenseCostReduction",
            "BuyerLicenseCostBonusGain",
            "SellerLicenseCostReduction",
            "SellerLicenseCostBonusGain",
            "GameSpeedMultiplier",
            "InvertedGameSpeedMultiplier",
            "NomadicArmyGrowthLimit",
            "PollutionNet",
            "PollutionStock",
            "LoanedArmyCount",
            "RentedArmyCount",
            "TimeSinceLastReligionChange"
        };

        // Verified verbatim against 07_mr03_05_gaps.il.txt:L1961-1979 (MajorEmpire internal scalars).
        private static readonly string[] CooldownIntFieldNames =
        {
            "TurnWhenLastCapitalChanged",
            "CultureAffinityCooldown",
            "StealTerritoryActionCooldown",
            "StealPopulationCooldown",
            "RaiseReservistCooldown",
            "DemilitarizeTerritoryCooldown",
            "TurnToggleScienceMode",
            "TurnToggleIndustryMode",
            "EliminationCountdown"
        };

        private static readonly string[] FlagEnumFieldNames =
        {
            "ExoticAbilityFlags",
            "MiscFlags"
        };

        private static readonly KeyValuePair<string, FieldInfo>[] Tier4MultiplierFields = BuildFields(MajorEmpireSimType, Tier4MultiplierNames);
        private static readonly KeyValuePair<string, FieldInfo>[] EmpireBaseFields = BuildFields(EmpireSimType, EmpireBaseFieldNames);
        private static readonly KeyValuePair<string, FieldInfo>[] CooldownIntFields = BuildFields(MajorEmpireSimType, CooldownIntFieldNames);
        private static readonly KeyValuePair<string, FieldInfo>[] FlagEnumFields = BuildFields(MajorEmpireSimType, FlagEnumFieldNames);
        private static readonly FieldInfo FiBattleAutoDeployment = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "BattleAutoDeployment") : null;

        private static KeyValuePair<string, FieldInfo>[] BuildFields(Type ownerType, string[] names)
        {
            var list = new List<KeyValuePair<string, FieldInfo>>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                FieldInfo fi = ownerType != null ? AccessTools.Field(ownerType, name) : null;
                list.Add(new KeyValuePair<string, FieldInfo>(name, fi));
            }
            return list.ToArray();
        }

        private static decimal? ReadPropertyExact(object owner, FieldInfo fi)
        {
            if (fi == null || owner == null) return null;
            object raw = fi.GetValue(owner);
            if (raw is Property prop)
                return NativeValue.Exact(prop.Value);
            if (raw is EditableProperty editProp)
                return NativeValue.Exact(editProp.Value);
            return null;
        }

        internal static EmpireLiveRulesDto Extract(int empireIndex)
        {
            if (empireIndex < 0 || !SandboxManager.IsStarted)
                return null;

            if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                    () => ExtractOnSandboxSyncThread(empireIndex),
                    out EmpireLiveRulesDto result,
                    MainThreadWork.DefaultTimeoutMs) || result == null)
            {
                return null;
            }
            return result;
        }

        private static EmpireLiveRulesDto ExtractOnSandboxSyncThread(int seat)
        {
            if (seat < 0 || !SandboxManager.IsStarted)
                return null;

            string gameId = SandboxAccess.GameId;
            string loadId = SnapshotSyncHook.CurrentRulesLoadId;
            if (string.IsNullOrEmpty(gameId))
                return null;

            int? turn = AISnapshots.Game != null && AISnapshots.Game.Turn >= 0 ? (int?)AISnapshots.Game.Turn : (int?)null;
            int? frame = ReadSandboxFrame();
            object owner = SandboxAccess.TryGetSimMajorEmpire(seat);

            bool Bound()
            {
                if (!SandboxManager.IsStarted || owner == null || FiEmpireIndex == null)
                    return false;
                if (!SnapshotSyncHook.MatchesLoad(loadId) || AISnapshots.Game?.Turn != turn ||
                    !string.Equals(SandboxAccess.GameId, gameId, StringComparison.Ordinal))
                    return false;
                if (!ReferenceEquals(owner, SandboxAccess.TryGetSimMajorEmpire(seat)))
                    return false;
                if (!(FiEmpireIndex.GetValue(owner) is int ownerSeat) || ownerSeat != seat)
                    return false;
                int? liveFrame = ReadSandboxFrame();
                if (frame.HasValue && liveFrame.HasValue && liveFrame.Value != frame.Value)
                    return false;
                return true;
            }

            if (!Bound())
                return null;

            var multipliers = new Dictionary<string, decimal?>(
                Tier4MultiplierFields.Length + EmpireBaseFields.Length, StringComparer.Ordinal);
            for (int i = 0; i < Tier4MultiplierFields.Length; i++)
                multipliers[Tier4MultiplierFields[i].Key] = ReadPropertyExact(owner, Tier4MultiplierFields[i].Value);

            var empireBaseProps = new Dictionary<string, decimal?>(EmpireBaseFields.Length, StringComparer.Ordinal);
            for (int i = 0; i < EmpireBaseFields.Length; i++)
            {
                string key = EmpireBaseFields[i].Key;
                decimal? val = ReadPropertyExact(owner, EmpireBaseFields[i].Value);
                empireBaseProps[key] = val;
                if (!multipliers.ContainsKey(key))
                    multipliers[key] = val;
            }

            var liveCooldowns = new Dictionary<string, int?>(CooldownIntFields.Length, StringComparer.Ordinal);
            for (int i = 0; i < CooldownIntFields.Length; i++)
            {
                FieldInfo fi = CooldownIntFields[i].Value;
                liveCooldowns[CooldownIntFields[i].Key] = fi != null && fi.GetValue(owner) is int cd ? (int?)cd : null;
            }

            var liveFlags = new Dictionary<string, string>(FlagEnumFields.Length, StringComparer.Ordinal);
            for (int i = 0; i < FlagEnumFields.Length; i++)
            {
                FieldInfo fi = FlagEnumFields[i].Value;
                object raw = fi != null ? fi.GetValue(owner) : null;
                liveFlags[FlagEnumFields[i].Key] = raw?.ToString();
            }

            bool? battleAutoDeploy = FiBattleAutoDeployment != null && FiBattleAutoDeployment.GetValue(owner) is bool bad
                ? (bool?)bad
                : null;

            int? globalEra = null;
            object tl = FiSbTimeline != null ? FiSbTimeline.GetValue(null) : null;
            if (tl != null && MiTimelineGlobalEra != null && MiTimelineGlobalEra.Invoke(tl, null) is int ge)
                globalEra = ge;

            MinorEraRuleDto activeMinorEra = null;
            object minorMgr = FiSbMinorMgr != null ? FiSbMinorMgr.GetValue(null) : null;
            if (minorMgr != null)
            {
                if (!globalEra.HasValue && PiMinorGlobalEra != null && PiMinorGlobalEra.GetValue(minorMgr, null) is int mge)
                    globalEra = mge;
                if (FiMinorCurrentEraDef != null && FiMinorCurrentEraDef.GetValue(minorMgr) is MinorFactionEraDefinition mdef)
                    activeMinorEra = MatchRulesExtractor.BuildMinorEraRule(mdef);
            }

            if (!Bound())
                return null;

            return new EmpireLiveRulesDto
            {
                GameId = gameId,
                LoadId = loadId,
                Turn = turn,
                EmpireIndex = seat,
                SandboxFrame = frame,
                GlobalEraIndex = globalEra,
                ActiveMinorEraRule = activeMinorEra,
                EvaluatedMultipliers = multipliers,
                ExtendedRules = new EmpireExtendedLiveRulesDto
                {
                    EmpireBaseProperties = empireBaseProps,
                    LiveCooldowns = liveCooldowns,
                    LiveFlags = liveFlags,
                    BattleAutoDeployment = battleAutoDeploy
                }
            };
        }

        private static int? ReadSandboxFrame()
        {
            if (AISnapshots.Game != null && AISnapshots.Game.SandboxFrame >= 0)
                return AISnapshots.Game.SandboxFrame;
            if (FiSbFrame != null && FiSbFrame.GetValue(null) is int f && f >= 0)
                return f;
            return null;
        }
    }
}
