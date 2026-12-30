using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using UIGameSnapshotData = Amplitude.Mercury.Interop.GameSnapshot.Data;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // All reflection handles below are strictly local to this partial file (zero cross-partial static-init deps,
        // strict seat-owner checks only). Every member is IL-verified on Amplitude.Mercury.Firstpass.dll / Amplitude.Mercury.Data.dll.
        private static readonly Type SandboxTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiSandboxMajorEmpiresCp = SandboxTypeCp != null ? AccessTools.Field(SandboxTypeCp, "MajorEmpires") : null;
        private static readonly FieldInfo FiSandboxRansackCtrlCp = SandboxTypeCp != null ? AccessTools.Field(SandboxTypeCp, "RansackController") : null;
        private static readonly FieldInfo TradeAncillary=SandboxTypeCp==null?null:AccessTools.Field(SandboxTypeCp,"StealingTradeAncillary");
        private static readonly FieldInfo TradeTheftPool=TradeAncillary==null?null:AccessTools.Field(TradeAncillary.FieldType,"StealingTradeInfoAllocator");
        private static readonly FieldInfo FiSandboxAgentAncillaryCp = SandboxTypeCp != null ? AccessTools.Field(SandboxTypeCp, "AgentAncillary") : null;
        private static readonly FieldInfo FiSandboxBattleRepoCp = SandboxTypeCp != null ? AccessTools.Field(SandboxTypeCp, "BattleRepository") : null;

        private static readonly Type SimEmpireTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo FiEmpireIndexCp = SimEmpireTypeCp != null ? AccessTools.Field(SimEmpireTypeCp, "Index") : null;
        private static readonly FieldInfo FiEmpireDeptDefenseCp = SimEmpireTypeCp != null ? AccessTools.Field(SimEmpireTypeCp, "DepartmentOfDefense") : null;
        private static readonly Type SimDeptDefenseTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly FieldInfo FiDodBestNavalTransportCp = SimDeptDefenseTypeCp != null ? AccessTools.Field(SimDeptDefenseTypeCp, "BestNavalTransportDefinition") : null;
        private static readonly FieldInfo FiDodUnitVetThresholdRpnCp = SimDeptDefenseTypeCp != null ? AccessTools.Field(SimDeptDefenseTypeCp, "UnitVeterancyThresholdRpnName") : null;
        private static readonly FieldInfo FiDodVetLevelDefsCp = SimDeptDefenseTypeCp != null ? AccessTools.Field(SimDeptDefenseTypeCp, "VeterancyLevelDefinitions") : null;

        private static readonly Type SimRansackCtrlTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.RansackController");
        private static readonly FieldInfo FiRansackAllocatorCp = SimRansackCtrlTypeCp != null ? AccessTools.Field(SimRansackCtrlTypeCp, "RansackInfoAllocator") : null;
        private static readonly Type SimAgentAncillaryTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AgentAncillary");
        private static readonly FieldInfo FiInfiltrationAllocatorCp = SimAgentAncillaryTypeCp != null ? AccessTools.Field(SimAgentAncillaryTypeCp, "InfiltrationInfoAllocator") : null;

        private static readonly Type SimArmyTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly PropertyInfo PiArmyEmpireIdxCp = SimArmyTypeCp != null ? AccessTools.Property(SimArmyTypeCp, "EmpireIndex") : null;
        private static readonly FieldInfo FiArmyEmpireRefCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "Empire") : null;
        private static readonly PropertyInfo PiArmyEmpireRefEntityCp = FiArmyEmpireRefCp != null
            ? FiArmyEmpireRefCp.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiArmyWorldPosCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "WorldPosition") : null;
        private static readonly FieldInfo FiArmySiegeWorksNetCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "SiegeWorksNet") : null;
        private static readonly FieldInfo FiArmyLandSpeedCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "LandSpeed") : null;
        private static readonly FieldInfo FiArmyNavalSpeedCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "NavalSpeed") : null;
        private static readonly FieldInfo FiArmyRoadSpeedMultCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "RoadSpeedMultiplier") : null;
        private static readonly FieldInfo FiArmyRailSpeedMultCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "RailSpeedMultiplier") : null;
        private static readonly FieldInfo FiArmyOceanSpeedMultCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "OceanSpeedMultiplier") : null;
        private static readonly FieldInfo FiArmyRansackDurRedCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "RansackDurationReduction") : null;
        private static readonly FieldInfo FiArmyRansackStrBonusCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "RansackCombatStrengthBonus") : null;
        private static readonly FieldInfo FiArmyStealTradePowerCp = SimArmyTypeCp != null ? AccessTools.Field(SimArmyTypeCp, "StealTradePower") : null;

        private static readonly Type SimUnitTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly FieldInfo FiUnitNavalTransportDefCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "NavalTransportDefinition") : null;
        private static readonly FieldInfo FiUnitSiegeWorksNetCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "SiegeWorksNet") : null;
        private static readonly FieldInfo FiUnitBombardStrBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "BombardStrengthBonus") : null;
        private static readonly FieldInfo FiUnitBombardCenterBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "BombardCenterStrengthBonus") : null;
        private static readonly FieldInfo FiUnitBombardSplashBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "BombardSplashStrengthBonus") : null;
        private static readonly FieldInfo FiUnitAmbushBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "AmbushBonusCombatStrength") : null;
        private static readonly FieldInfo FiUnitDistrictBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "DistrictCombatStrengthBonus") : null;
        private static readonly FieldInfo FiUnitRansackStrBonusCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "RansackCombatStrengthBonus") : null;
        private static readonly FieldInfo FiUnitRoadSpeedMultCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "RoadSpeedMultiplier") : null;
        private static readonly FieldInfo FiUnitRailSpeedMultCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "RailSpeedMultiplier") : null;
        private static readonly FieldInfo FiUnitOceanSpeedMultCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "OceanSpeedMultiplier") : null;
        private static readonly FieldInfo FiUnitStealTradePowerCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "StealTradePower") : null;
        private static readonly FieldInfo FiUnitLandSpeedCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "LandSpeed") : null;
        private static readonly FieldInfo FiUnitNavalSpeedCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "NavalSpeed") : null;
        private static readonly FieldInfo FiUnitTagAsAbilitiesCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "TagAsAbilities") : null;
        private static readonly FieldInfo FiUnitDefCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "UnitDefinition") : null;
        private static readonly FieldInfo FiUnitExperienceCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "Experience") : null;
        private static readonly FieldInfo FiUnitVeterancyLevelCp = SimUnitTypeCp != null ? AccessTools.Field(SimUnitTypeCp, "VeterancyLevel") : null;
        private static readonly FieldInfo FiUnitDefTagAsAbilitiesCp = AccessTools.Field(typeof(UnitDefinition), "TagAsAbilities");

        private static readonly Type SimBattleRepoTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleRepository");
        private static readonly FieldInfo FiBattleRepoBattlesCp = SimBattleRepoTypeCp != null ? AccessTools.Field(SimBattleRepoTypeCp, "Battles") : null;
        private static readonly Type SimBattleTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly FieldInfo FiBattleGuidCp = SimBattleTypeCp != null ? AccessTools.Field(SimBattleTypeCp, "GUID") : null;
        private static readonly FieldInfo FiBattleAllUnitsCp = SimBattleTypeCp != null ? AccessTools.Field(SimBattleTypeCp, "AllUnits") : null;
        private static readonly Type SimBattleUnitTypeCp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleUnit");
        private static readonly FieldInfo FiBattleUnitGuidCp = SimBattleUnitTypeCp != null ? AccessTools.Field(SimBattleUnitTypeCp, "GUID") : null;
        private static readonly PropertyInfo PiBattleUnitEmpireIdxCp = SimBattleUnitTypeCp != null ? AccessTools.Property(SimBattleUnitTypeCp, "EmpireIndex") : null;
        private static readonly FieldInfo FiBattleUnitActionDoneBattleCp = SimBattleUnitTypeCp != null ? AccessTools.Field(SimBattleUnitTypeCp, "ActionDoneInBattleFlags") : null;

        private static bool TryReadPropertyFixedPoint(object entity, FieldInfo field, out FixedPoint fp)
        {
            fp = default(FixedPoint);
            if (entity == null || field == null) return false;
            try
            {
                object raw = field.GetValue(entity);
                if (raw is Property prop)
                {
                    fp = prop.Value;
                    return true;
                }
                if (raw is EditableProperty eprop)
                {
                    fp = eprop.Value;
                    return true;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return false;
        }

        private static float? ReadPropFloat(object entity, FieldInfo field) =>
            TryReadPropertyFixedPoint(entity, field, out var fp) ? NativeValue.Number(fp) : null;

        private static decimal? ReadPropExact(object entity, FieldInfo field) =>
            TryReadPropertyFixedPoint(entity, field, out var fp) ? NativeValue.Exact(fp) : null;

        private static string ReadOdinDefinitionName(object defObj)
        {
            if (defObj is UnitDefinition ud)
            {
                var n = ud.Name;
                return StaticString.IsNullOrEmpty(n) ? null : n.ToString();
            }
            return null;
        }

        private static bool VerifyOwnSimArmyCp(object simArmy, int viewerIndex, int expectedTile)
        {
            if (simArmy == null || viewerIndex < 0 || SimArmyTypeCp == null || !SimArmyTypeCp.IsInstanceOfType(simArmy))
                return false;
            if (!(PiArmyEmpireIdxCp?.GetValue(simArmy, null) is int idxProp) || idxProp != viewerIndex)
                return false;
            if (FiArmyEmpireRefCp != null && PiArmyEmpireRefEntityCp != null && FiEmpireIndexCp != null)
            {
                object empRef = FiArmyEmpireRefCp.GetValue(simArmy);
                object empObj = empRef != null ? PiArmyEmpireRefEntityCp.GetValue(empRef, null) : null;
                if (empObj == null || !(FiEmpireIndexCp.GetValue(empObj) is int empIdx) || empIdx != viewerIndex)
                    return false;
            }
            if (FiArmyWorldPosCp != null)
            {
                if (!(FiArmyWorldPosCp.GetValue(simArmy) is WorldPosition wp) || !wp.IsWorldPositionValid() || wp.ToTileIndex() != expectedTile)
                    return false;
            }
            return true;
        }

        private static void PopulateOwnEmpireNavalTransport(MilitaryCompleteState mil, int viewerIndex)
        {
            if (mil == null || viewerIndex < 0 || FiSandboxMajorEmpiresCp == null ||
                FiEmpireIndexCp == null || FiEmpireDeptDefenseCp == null || FiDodBestNavalTransportCp == null)
                return;
            try
            {
                var majors = FiSandboxMajorEmpiresCp.GetValue(null) as Array;
                if (majors == null) return;
                for (int i = 0; i < majors.Length; i++)
                {
                    object emp = majors.GetValue(i);
                    if (emp == null || !(FiEmpireIndexCp.GetValue(emp) is int idx) || idx != viewerIndex) continue;
                    object dod = FiEmpireDeptDefenseCp.GetValue(emp);
                    if (dod == null) return;
                    string transportName = ReadOdinDefinitionName(FiDodBestNavalTransportCp.GetValue(dod));
                    if (!string.IsNullOrEmpty(transportName))
                        mil.OwnBestNavalTransportDefinitionName = transportName;
                    return;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave OwnBestNavalTransportDefinitionName null */ }
        }

        private static bool[] ReadUnitAbilityFlagsCp(object simUnit)
        {
            if (simUnit == null) return null;
            try
            {
                bool[] flags = FiUnitTagAsAbilitiesCp?.GetValue(simUnit) as bool[];
                if (flags != null && flags.Length >= (int)UnitTagAsAbility.Count)
                    return flags;
                var def = FiUnitDefCp?.GetValue(simUnit) as UnitDefinition;
                if (def != null)
                {
                    bool[] defFlags = FiUnitDefTagAsAbilitiesCp?.GetValue(def) as bool[];
                    if (defFlags != null && defFlags.Length >= (int)UnitTagAsAbility.Count)
                        return defFlags;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static bool HasUnitAbilityBitCp(bool[] flags, UnitTagAsAbility tag)
        {
            int idx = (int)tag;
            return flags != null && idx > 0 && idx < flags.Length && flags[idx];
        }

        // IL-verified (Amplitude.Mercury.Firstpass.dll):
        // ArmyActionHelper.FillBombardFailuresPerUnit gates Bombard on UnitTagAsAbility.Artillery (16);
        // SquadronActionHelper.FillAirStrikeFailuresPerUnit on AirStrike (1) || Interceptor (19);
        // FillMissileStrikeFailuresPerUnit on MissileStrike (18); ValidateOrderNuclearStrike on NuclearStrike (17).
        private static bool HasBombardCapabilityCp(bool[] flags) =>
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.Artillery) ||
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.MultiBombard) ||
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.AirStrike) ||
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.Interceptor) ||
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.MissileStrike) ||
            HasUnitAbilityBitCp(flags, UnitTagAsAbility.NuclearStrike);

        // IL-verified (Amplitude.Mercury.Firstpass.dll: DepartmentOfDefense.AddExperienceToUnit):
        // Reads static DepartmentOfDefense.VeterancyLevelDefinitions and UnitVeterancyThresholdRpnName,
        // evaluating SimulationController.ExecuteRpnDefintion(rpnName, simUnit, null, null) strictly on
        // the Sandbox sync thread for verified own units only (zero scratch mutation, variables = null).
        private static void PopulateOwnUnitVeterancyXpProgress(object simUnit, UnitCompleteState unitDto, OwnUnitConditionDto existingCond = null)
        {
            if (!SnapshotSyncHook.IsOnSandboxSyncThread || simUnit == null || unitDto == null)
                return;
            if (SimUnitTypeCp == null || !SimUnitTypeCp.IsInstanceOfType(simUnit) ||
                !(simUnit is BaseSimulationEntity baseEntity))
                return;
            if (FiDodUnitVetThresholdRpnCp == null || FiDodVetLevelDefsCp == null ||
                FiUnitExperienceCp == null || FiUnitVeterancyLevelCp == null)
                return;
            try
            {
                var vetDefs = FiDodVetLevelDefsCp.GetValue(null) as Array;
                if (vetDefs == null || vetDefs.Length <= 0)
                    return;
                if (!TryReadPropertyFixedPoint(simUnit, FiUnitVeterancyLevelCp, out var vetLevelFp) ||
                    !NativeValue.Present(vetLevelFp))
                    return;
                int vetLevel = (int)vetLevelFp;
                if (vetLevel < 0)
                    return;
                bool isMax = vetLevel >= vetDefs.Length;
                if (isMax)
                {
                    var uCond = existingCond ?? unitDto.OwnCondition ?? (unitDto.OwnCondition = new OwnUnitConditionDto());
                    uCond.IsMaxVeterancyLevel = true;
                    uCond.ExperienceToNextLevelExact = 0m;
                    return;
                }
                if (!(FiUnitExperienceCp.GetValue(simUnit) is FixedPoint exp) || !NativeValue.Present(exp))
                    return;
                if (!(FiDodUnitVetThresholdRpnCp.GetValue(null) is StaticString rpnName) || StaticString.IsNullOrEmpty(rpnName))
                    return;
                FixedPoint upper = SimulationController.ExecuteRpnDefintion(rpnName, baseEntity, null, null);
                decimal? upperExact = NativeValue.Exact(upper);
                if (!upperExact.HasValue)
                    return;
                decimal? toNextExact = upper > exp ? NativeValue.Exact(upper - exp) : 0m;
                if (!toNextExact.HasValue)
                    return;
                var cond = existingCond ?? unitDto.OwnCondition ?? (unitDto.OwnCondition = new OwnUnitConditionDto());
                cond.ExperienceThresholdExact = upperExact;
                cond.ExperienceToNextLevelExact = toNextExact;
                cond.IsMaxVeterancyLevel = false;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave XP threshold/remaining fields null */ }
        }

        private static void PopulateOwnArmyAndUnitCombatProps(int viewerIndex, ArmyCompleteState dto)
        {
            if (viewerIndex < 0 || dto == null || dto.OwnerEmpireIndex != viewerIndex || dto.ArmyGuid == 0UL)
                return;
            if (!TryOwnCollection(viewerIndex, dto.ArmyGuid, dto.TileIndex, false, out var liveUnits) || liveUnits == null)
                return;
            try
            {
                object simArmy = SandboxAccess.TryGetSimulationEntity(dto.ArmyGuid);
                if (!VerifyOwnSimArmyCp(simArmy, viewerIndex, dto.TileIndex))
                    return;

                var armyCond = dto.OwnCondition ?? (dto.OwnCondition = new OwnArmyConditionDto());
                if (TryReadPropertyFixedPoint(simArmy, FiArmySiegeWorksNetCp, out var armySiegeFp))
                {
                    armyCond.SiegeWorksNet = NativeValue.Number(armySiegeFp);
                    armyCond.SiegeWorksNetExact = NativeValue.Exact(armySiegeFp);
                }
                armyCond.LandSpeed = ReadPropFloat(simArmy, FiArmyLandSpeedCp);
                armyCond.NavalSpeed = ReadPropFloat(simArmy, FiArmyNavalSpeedCp);
                armyCond.RoadSpeedMultiplier = ReadPropFloat(simArmy, FiArmyRoadSpeedMultCp);
                armyCond.RailSpeedMultiplier = ReadPropFloat(simArmy, FiArmyRailSpeedMultCp);
                armyCond.OceanSpeedMultiplier = ReadPropFloat(simArmy, FiArmyOceanSpeedMultCp);
                armyCond.RansackDurationReduction = ReadPropFloat(simArmy, FiArmyRansackDurRedCp);
                armyCond.RansackCombatStrengthBonus = ReadPropFloat(simArmy, FiArmyRansackStrBonusCp);

                // IL-verified (StealingTradeAncillary.GetStealingTradeFailureFlags):
                // Armies containing any Diplomat or consisting solely of Civilian units cannot steal trade.
                bool anyDiplomat = false;
                bool allCivilian = true;
                int checkedUnits = 0;

                if (dto.Units != null)
                {
                    for (int i = 0; i < dto.Units.Count; i++)
                    {
                        var u = dto.Units[i];
                        if (u == null || !(u.UnitGuid is ulong uGuid) || !liveUnits.TryGetValue(uGuid, out var simUnit) || simUnit == null)
                            continue;
                        if (SimUnitTypeCp == null || !SimUnitTypeCp.IsInstanceOfType(simUnit))
                            continue;

                        bool[] uFlags = ReadUnitAbilityFlagsCp(simUnit);
                        bool isDiplomat = HasUnitAbilityBitCp(uFlags, UnitTagAsAbility.Diplomat);
                        bool isCivilian = HasUnitAbilityBitCp(uFlags, UnitTagAsAbility.Civilian);
                        if (uFlags != null)
                        {
                            checkedUnits++;
                            if (isDiplomat) anyDiplomat = true;
                            if (!isCivilian) allCivilian = false;
                        }
                        else
                        {
                            allCivilian = false;
                        }

                        var uCond = u.OwnCondition ?? (u.OwnCondition = new OwnUnitConditionDto());
                        if (TryReadPropertyFixedPoint(simUnit, FiUnitSiegeWorksNetCp, out var unitSiegeFp))
                        {
                            uCond.SiegeWorksNet = NativeValue.Number(unitSiegeFp);
                            uCond.SiegeWorksNetExact = NativeValue.Exact(unitSiegeFp);
                        }
                        // Gate bombard bonuses strictly on units with actual bombard/strike capability
                        // (base Unit descriptor sets BombardCenterStrengthBonus=+5 / Splash=-10 on all units).
                        if (HasBombardCapabilityCp(uFlags))
                        {
                            uCond.BombardStrengthBonus = ReadPropFloat(simUnit, FiUnitBombardStrBonusCp);
                            uCond.BombardCenterStrengthBonus = ReadPropFloat(simUnit, FiUnitBombardCenterBonusCp);
                            uCond.BombardSplashStrengthBonus = ReadPropFloat(simUnit, FiUnitBombardSplashBonusCp);
                        }
                        else
                        {
                            uCond.BombardStrengthBonus = null;
                            uCond.BombardCenterStrengthBonus = null;
                            uCond.BombardSplashStrengthBonus = null;
                        }
                        uCond.AmbushBonusCombatStrength = ReadPropFloat(simUnit, FiUnitAmbushBonusCp);
                        uCond.DistrictCombatStrengthBonus = ReadPropFloat(simUnit, FiUnitDistrictBonusCp);
                        uCond.RansackCombatStrengthBonus = ReadPropFloat(simUnit, FiUnitRansackStrBonusCp);
                        uCond.RoadSpeedMultiplier = ReadPropFloat(simUnit, FiUnitRoadSpeedMultCp);
                        uCond.RailSpeedMultiplier = ReadPropFloat(simUnit, FiUnitRailSpeedMultCp);
                        uCond.OceanSpeedMultiplier = ReadPropFloat(simUnit, FiUnitOceanSpeedMultCp);
                        uCond.StealTradePower = (isDiplomat || isCivilian)
                            ? (float?)null
                            : ReadPropFloat(simUnit, FiUnitStealTradePowerCp);

                        string unitTransport = ReadOdinDefinitionName(FiUnitNavalTransportDefCp?.GetValue(simUnit));
                        if (!string.IsNullOrEmpty(unitTransport))
                            uCond.NavalTransportDefinitionName = unitTransport;
                        PopulateOwnUnitVeterancyXpProgress(simUnit, u, uCond);
                        if (!u.LandSpeed.HasValue)
                            u.LandSpeed = ReadPropFloat(simUnit, FiUnitLandSpeedCp);
                        if (!u.NavalSpeed.HasValue)
                            u.NavalSpeed = ReadPropFloat(simUnit, FiUnitNavalSpeedCp);
                    }
                }

                bool armyCanStealTrade = !anyDiplomat && !(checkedUnits > 0 && allCivilian);
                armyCond.StealTradePower = armyCanStealTrade
                    ? ReadPropFloat(simArmy, FiArmyStealTradePowerCp)
                    : (float?)null;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave unread combat/mobility properties null */ }
        }

        private static void PopulateOwnBattleUnitActionDoneFlags(EmpireCompleteHumanView view, int viewerIndex)
        {
            if (view?.Military?.ActiveBattles == null || view.Military.ActiveBattles.Count == 0 || viewerIndex < 0)
                return;
            if (FiSandboxBattleRepoCp == null || FiBattleRepoBattlesCp == null || FiBattleGuidCp == null ||
                FiBattleAllUnitsCp == null || FiBattleUnitGuidCp == null || PiBattleUnitEmpireIdxCp == null ||
                FiBattleUnitActionDoneBattleCp == null)
                return;
            try
            {
                object repo = FiSandboxBattleRepoCp.GetValue(null);
                var battles = repo != null ? FiBattleRepoBattlesCp.GetValue(repo) as IList : null;
                if (battles == null || battles.Count == 0) return;

                var battleByGuid = new Dictionary<ulong, object>();
                for (int i = 0; i < battles.Count; i++)
                {
                    object b = battles[i];
                    if (b == null) continue;
                    if (FiBattleGuidCp.GetValue(b) is SimulationEntityGUID g && (ulong)g != 0UL)
                        battleByGuid[(ulong)g] = b;
                }

                for (int i = 0; i < view.Military.ActiveBattles.Count; i++)
                {
                    var bDto = view.Military.ActiveBattles[i];
                    if (bDto == null || bDto.BattleGuid == 0UL || bDto.BattleUnits == null || bDto.BattleUnits.Count == 0)
                        continue;
                    if (!battleByGuid.TryGetValue(bDto.BattleGuid, out var liveBattle))
                        continue;
                    var allUnits = FiBattleAllUnitsCp.GetValue(liveBattle) as IList;
                    if (allUnits == null || allUnits.Count == 0) continue;

                    // Strictly map viewer's OWN battle units ONLY (never expose foreign ActionDoneInBattleFlags).
                    var ownFlagsByGuid = new Dictionary<ulong, string>();
                    for (int u = 0; u < allUnits.Count; u++)
                    {
                        object bu = allUnits[u];
                        if (bu == null) continue;
                        if (!(PiBattleUnitEmpireIdxCp.GetValue(bu, null) is int owner) || owner != viewerIndex)
                            continue;
                        if (!(FiBattleUnitGuidCp.GetValue(bu) is SimulationEntityGUID buGuid) || (ulong)buGuid == 0UL)
                            continue;
                        if (FiBattleUnitActionDoneBattleCp.GetValue(bu) is BattleUnitAction[] actions && actions.Length > 0)
                        {
                            // Index 0 is the real live battle layer; index 1 is preview scratchpad.
                            string desc = NativeFlags.Describe(actions[0]);
                            if (!string.IsNullOrEmpty(desc))
                                ownFlagsByGuid[(ulong)buGuid] = desc;
                        }
                    }

                    if (ownFlagsByGuid.Count == 0) continue;
                    for (int u = 0; u < bDto.BattleUnits.Count; u++)
                    {
                        var dtoUnit = bDto.BattleUnits[u];
                        if (dtoUnit == null || dtoUnit.EmpireIndex != viewerIndex || !(dtoUnit.OwnBattleUnitGuid is ulong buId))
                            continue;
                        if (ownFlagsByGuid.TryGetValue(buId, out string flagsText))
                            dtoUnit.OwnActionDoneInBattleFlags = flagsText;
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave OwnActionDoneInBattleFlags null */ }
        }

        // Setup and active stealing use the same native allocation. A tile in
        // another empire's vision does not establish who is doing this work.
        private static void ExtractOwnTradeThefts(MilitaryCompleteState mil,AIEmpire me,AIWorldSnapshot world,
            UIGameSnapshotData ui,int size)
        {
            void Append(StealingTradeInfo row,int slot)
            {
                if (row.PoolAllocationIndex!=slot || row.StealerEmpireIndex!=me.EmpireIndex ||
                    row.TileIndex<0 || row.TileIndex>=size)return;
                if (!FieldIdentity.OwnTradeActor(mil,me.EmpireIndex,row.TileIndex))
                {
                    CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.UnmatchedOwnTradeActor");
                    return;
                }
                if (!TryReadArmyPosition(world,row.TileIndex,out var point))return;
                ulong? armyGuid=null;
                if (world?.Tiles!=null && row.TileIndex<world.Tiles.Length)
                {
                    var tileArmy=world.Tiles[row.TileIndex].Army;
                    if (tileArmy==null)
                        CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.TileArmyNull");
                    else if (tileArmy.EmpireIndex!=me.EmpireIndex)
                        CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.TileArmyForeignOwner");
                    else
                    {
                        ulong candidateGuid=(ulong)tileArmy.SimulationEntityGUID;
                        if (candidateGuid==0UL)
                            CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.TileArmyZeroGuid");
                        else if (mil.OwnArmies!=null &&
                            mil.OwnArmies.Exists(a=>a!=null && a.OwnerEmpireIndex==me.EmpireIndex &&
                                a.ArmyGuid==candidateGuid && a.TileIndex==row.TileIndex && a.State=="StealingTrade"))
                            armyGuid=candidateGuid;
                        else
                            CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.TileArmyNotStealingTrade");
                    }
                }
                else
                {
                    CaptureDiagnostics.Unavailable("ExtractOwnTradeThefts.WorldTilesUnavailable");
                }
                mil.ActiveTradeThefts.Add(new ActiveTradeTheftDto
                {
                    AllocationVerified=true,ArmyGuid=armyGuid,StealerEmpireIndex=row.StealerEmpireIndex,TileIndex=row.TileIndex,
                    Column=point.Column,Row=point.Row,SetupRemainingTurns=row.SetupDurationRemaining,IsStealing=row.IsStealing
                });
            }
            try
            {
                var source=TradeAncillary?.GetValue(null);
                if (source!=null && TradeTheftPool?.GetValue(source) is PoolAllocator<StealingTradeInfo> pool)
                {
                    int frame=pool.Frame;
                    var staged=new List<(StealingTradeInfo row,int slot)>();
                    for (int i=0;i<pool.Capacity;i++)
                    {
                        var row=pool[i];
                        if (row.PoolAllocationIndex==i && row.StealerEmpireIndex==me.EmpireIndex)staged.Add((row,i));
                    }
                    if (frame==pool.Frame)
                    {
                        foreach (var item in staged)Append(item.row,item.slot);
                        return;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); if (mil.ActiveTradeThefts.Count>0)return; }
            if (ui?.StealingTradeInfo.Data==null || ui.StealingTradeInfo.Length>ui.StealingTradeInfo.Data.Length)return;
            for (int i=0;i<ui.StealingTradeInfo.Length;i++)Append(ui.StealingTradeInfo[i],i);
        }

        private static RewardsRangePreviewDto BuildRewardsRangeCp(RewardsRange range) =>
            new RewardsRangePreviewDto
            {
                MinExact = NativeValue.Exact(range.Minimum),
                MaxExact = NativeValue.Exact(range.Maximum)
            };

        private static bool KnowsEmpireOrOwnCp(AIEmpire me, int empireIndex)
        {
            if (me == null || empireIndex < 0) return false;
            if (empireIndex == me.EmpireIndex) return true;
            return IsEmpireKnownToViewer(me, empireIndex);
        }

        private static void ExtractActiveRansacksAndInfiltrations(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap,
            UIGameSnapshotData uiGameData,
            int worldSize)
        {
            var mil = view.Military;
            var seenRansacks = new HashSet<(ulong armyGuid, int tileIndex)>();

            bool liveRansacks=false;
            var completed=new HashSet<(ulong army,int tile,int turn)>();
            void TryAddRansack(RansackInfo rk, int expectedSlot)
            {
                if (rk.PoolAllocationIndex != expectedSlot || (ulong)rk.ArmyGUID == 0UL ||
                    rk.TileIndex < 0 || rk.TileIndex >= worldSize || rk.InitialDuration <= 0)return;
                // The controller initializes TurnCompleted to -1. A finished
                // allocation survives until a later native end-turn cleanup.
                if (rk.TurnCompleted>=0)
                {
                    if (!liveRansacks || rk.ArmyEmpireIndex!=me.EmpireIndex || rk.TurnCompleted>gameSnap.Turn ||
                        !gameSnap.IsPositionExploredFor(rk.TileIndex,me.EmpireIndex) ||
                        !gameSnap.IsPositionVisibleFor(rk.TileIndex,me.EmpireIndex) ||
                        !TryReadArmyPosition(worldSnap,rk.TileIndex,out var where) ||
                        !completed.Add(((ulong)rk.ArmyGUID,rk.TileIndex,rk.TurnCompleted)))return;
                    mil.CompletedRansacks.Add(new ActiveRansackDto
                    {
                        ArmyGuid=rk.ArmyGUID, ArmyEmpireIndex=rk.ArmyEmpireIndex,
                        TileIndex=rk.TileIndex, Column=where.Column, Row=where.Row,
                        TargetType=rk.TargetType.ToString(),
                        DistrictDefinitionName=StaticString.IsNullOrEmpty(rk.DistrictDefinitionName) ? string.Empty : rk.DistrictDefinitionName.ToString(),
                        IsAdministrativeCenter=rk.IsAdministrativeCenter,
                        TurnCompleted=rk.TurnCompleted,
                        InitialDuration=rk.InitialDuration, RemainingTurns=rk.CurrentDurationRemaining,
                        ScienceRewardReceivedExact=NativeValue.Exact(rk.ScienceRewardReceived),
                        FoodRewardReceivedExact=NativeValue.Exact(rk.FoodRewardReceived),
                        MoneyRewardReceivedExact=NativeValue.Exact(rk.MoneyRewardReceived),
                        FameRewardReceivedExact=NativeValue.Exact(rk.FameRewardReceived),
                        InfluenceRewardReceivedExact=NativeValue.Exact(rk.InfluenceRewardReceived),
                        PopulationRewardReceivedExact=NativeValue.Exact(rk.PopulationRewardRecieved.Value)
                    });
                    return;
                }
                if (rk.TurnCompleted!=-1 || rk.CurrentDurationRemaining<=0)return;
                var key = ((ulong)rk.ArmyGUID, rk.TileIndex);
                if (!seenRansacks.Add(key)) return;

                bool isOwnInitiator = rk.ArmyEmpireIndex == me.EmpireIndex;
                if (isOwnInitiator && !mil.OwnArmies.Exists(a=>a.OwnerEmpireIndex==me.EmpireIndex &&
                    a.ArmyGuid==(ulong)rk.ArmyGUID && a.TileIndex==rk.TileIndex && a.State=="Ransacking"))return;
                bool isOwnTarget = rk.TargetEmpireIndex == me.EmpireIndex;
                bool visible = isOwnInitiator ||
                               isOwnTarget ||
                               (gameSnap.IsPositionVisibleFor(rk.TileIndex, me.EmpireIndex) &&
                                mil.VisibleForeignArmies.Exists(a => a.ArmyGuid == (ulong)rk.ArmyGUID && a.TileIndex == rk.TileIndex));
                if (!visible) return;
                if (!TryReadArmyPosition(worldSnap, rk.TileIndex, out var rWp)) return;

                var dto = new ActiveRansackDto
                {
                    ArmyGuid = rk.ArmyGUID,
                    ArmyEmpireIndex = rk.ArmyEmpireIndex,
                    TargetEmpireIndex = rk.TargetEmpireIndex,
                    TileIndex = rk.TileIndex,
                    Column = rWp.Column,
                    Row = rWp.Row,
                    TargetType = rk.TargetType.ToString(),
                    DistrictDefinitionName = StaticString.IsNullOrEmpty(rk.DistrictDefinitionName) ? string.Empty : rk.DistrictDefinitionName.ToString(),
                    RemainingTurns = rk.CurrentDurationRemaining,
                    InitialDuration = rk.InitialDuration,
                    IsAdministrativeCenter = rk.IsAdministrativeCenter,
                    HealthRatioExact = NativeValue.Exact(rk.HealthRatio),
                    ExtraHealthRatioExact = rk.ExtraHealthRatio >= FixedPoint.Zero ? NativeValue.Exact(rk.ExtraHealthRatio) : null,
                    AffectedTradeRouteCount = rk.TradeRoutesAffectedCount >= 0 ? (int?)rk.TradeRoutesAffectedCount : null
                };

                if (rk.TradeRoutesAffected != null && rk.TradeRoutesAffectedCount > 0)
                {
                    int routeCount = Math.Min(rk.TradeRoutesAffectedCount, rk.TradeRoutesAffected.Length);
                    var routes = new List<AffectedTradeRouteDto>(routeCount);
                    for (int t = 0; t < routeCount; t++)
                    {
                        var tr = rk.TradeRoutesAffected[t];
                        routes.Add(new AffectedTradeRouteDto
                        {
                            ResourceOwnerEmpireIndex = KnowsEmpireOrOwnCp(me, tr.ResourceOwnerEmpireIndex) ? (int?)tr.ResourceOwnerEmpireIndex : null,
                            DestinationEmpireIndex = KnowsEmpireOrOwnCp(me, tr.DestinationEmpireIndex) ? (int?)tr.DestinationEmpireIndex : null
                        });
                    }
                    dto.AffectedTradeRoutes = routes;
                }

                // Reward estimates & war-support deltas are participant-scoped (initiator or victim).
                if (isOwnInitiator || isOwnTarget)
                {
                    dto.ScienceRewardEstimated = BuildRewardsRangeCp(rk.ScienceRewardEstimated);
                    dto.FoodRewardEstimated = BuildRewardsRangeCp(rk.FoodRewardEstimated);
                    dto.MoneyRewardEstimated = BuildRewardsRangeCp(rk.MoneyRewardEstimated);
                    dto.FameRewardEstimated = BuildRewardsRangeCp(rk.FameRewardEstimated);
                    dto.InfluenceRewardEstimated = BuildRewardsRangeCp(rk.InfluenceRewardEstimated);

                    ulong rawPopDest = (ulong)rk.PopulationRewardEstimated.ResourceDestination;
                    ulong? safePopDest = isOwnInitiator && rawPopDest != 0UL &&
                        view.Settlements != null && view.Settlements.Exists(s => s != null && s.SettlementGuid == rawPopDest)
                        ? (ulong?)rawPopDest
                        : null;
                    dto.PopulationRewardEstimated = new PopulationRewardPreviewDto
                    {
                        MinExact = NativeValue.Exact(rk.PopulationRewardEstimated.ResourceEstimation.Minimum),
                        MaxExact = NativeValue.Exact(rk.PopulationRewardEstimated.ResourceEstimation.Maximum),
                        DestinationSettlementGuid = safePopDest
                    };

                    dto.DiplomaticMoralGainForInitiatorExact = NativeValue.Exact(rk.DiplomaticMoralGainForInitiator);
                    dto.DiplomaticMoralGainForTargetExact = NativeValue.Exact(rk.DiplomaticMoralGainForTarget);
                    // Actual receipts are populated only for a completed allocation.
                }

                mil.ActiveRansacks.Add(dto);
            }

            // L1 authoritative RansackController.RansackInfoAllocator (survives ZeroRender).
            try
            {
                object ctrl = FiSandboxRansackCtrlCp?.GetValue(null);
                if (ctrl != null && FiRansackAllocatorCp != null &&
                    FiRansackAllocatorCp.GetValue(ctrl) is PoolAllocator<RansackInfo> pool)
                {
                    int frame = pool.Frame;
                    var staged = new List<(RansackInfo info, int slot)>();
                    for (int i = 0; i < pool.Capacity; i++)
                    {
                        var rk = pool[i];
                        if (rk.PoolAllocationIndex != i) continue;
                        staged.Add((rk, i));
                    }
                    if (pool.Frame == frame)
                    {
                        liveRansacks=true;
                        for (int i = 0; i < staged.Count; i++)
                            TryAddRansack(staged[i].info, staged[i].slot);
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fall back cleanly to presentation snapshot */ }

            // A complete native pool, including an empty pool, supersedes
            // presentation rows. A stale UI copy must not revive an operation.
            if (!liveRansacks && uiGameData != null && uiGameData.RansackInfo.Data != null && uiGameData.RansackInfo.Length > 0)
            {
                int count = Math.Min(uiGameData.RansackInfo.Length, uiGameData.RansackInfo.Data.Length);
                for (int i = 0; i < count; i++)
                    TryAddRansack(uiGameData.RansackInfo[i], i);
            }

            // Active Stealth / Spy Infiltrations (strictly OWN operations ONLY — never leak enemy spies!)
            bool liveInfiltrations=false;
            var seenInfs = new HashSet<(ulong armyGuid, int tileIndex, InfiltrationType type)>();

            void TryAddInfiltration(InfiltrationInfo inf, int expectedSlot)
            {
                if (inf.PoolAllocationIndex != expectedSlot || (ulong)inf.ArmyGUID == 0UL ||
                    inf.InfiltrationType == InfiltrationType.None || inf.ArmyEmpireIndex != me.EmpireIndex ||
                    inf.TileIndex < 0 || inf.TileIndex >= worldSize)
                    return;
                if (inf.InfiltrationFinished && inf.InfiltratedEffectTurnsRemaining <= 0) return;
                var key = ((ulong)inf.ArmyGUID, inf.TileIndex, inf.InfiltrationType);
                if (!seenInfs.Add(key)) return;
                if (!TryReadArmyPosition(worldSnap, inf.TileIndex, out var iWp)) return;

                ulong rawUnitGuid = (ulong)inf.UnitGUID;
                ulong? safeOwnUnit = null;
                if (rawUnitGuid != 0UL && mil.OwnArmies != null)
                {
                    var ownArmy = mil.OwnArmies.Find(a => a != null && a.ArmyGuid == (ulong)inf.ArmyGUID && a.OwnerEmpireIndex == me.EmpireIndex);
                    if (ownArmy?.Units != null && ownArmy.Units.Exists(u => u != null && u.UnitGuid == rawUnitGuid))
                        safeOwnUnit = rawUnitGuid;
                }

                var rawGains = inf.InfiltrationGains;
                var fims = rawGains.FimsInfo;
                // Only ApplyInfiltrationEffects for ExploitDistrict fills this
                // payload. Do not publish default resource, income or leverage
                // values during setup, for other actions or from a reused slot.
                bool measured=inf.InfiltrationType==InfiltrationType.ExploitDistrict &&
                    inf.TurnCompleted>=0 && inf.TurnCompleted<=gameSnap.Turn &&
                    (ulong)rawGains.ModifiersTargetGUID==(ulong)inf.ArmyGUID;
                bool leverage=measured && rawGains.LeverageGain>0 &&
                    rawGains.LeverageAgainstEmpireIndex==inf.TargetEmpireIndex &&
                    KnowsEmpireOrOwnCp(me,rawGains.LeverageAgainstEmpireIndex);
                var gainsDto = !measured ? null : new InfiltrationGainsDto
                {
                    FoodExact = NativeValue.Exact(fims.Food),
                    IndustryExact = NativeValue.Exact(fims.Industry),
                    MoneyExact = NativeValue.Exact(fims.Money),
                    ScienceExact = NativeValue.Exact(fims.Science),
                    PublicOrderExact = NativeValue.Exact(fims.PublicOrder),
                    StealthDetectionExact = NativeValue.Exact(fims.StealthDetection),
                    FaithExact = NativeValue.Exact(fims.Faith),
                    InfluenceExact = NativeValue.Exact(fims.Influence),
                    ResourceAccess = rawGains.ResourceAccessCount > 0 &&
                        (int)rawGains.ResourceAccess >= 0 && rawGains.ResourceAccess < ResourceType.Count
                        ? rawGains.ResourceAccess.ToString()
                        : null,
                    ResourceAccessCount = rawGains.ResourceAccessCount>0 && (int)rawGains.ResourceAccess>=0 &&
                        rawGains.ResourceAccess<ResourceType.Count ? (int?)rawGains.ResourceAccessCount : null,
                    LeverageGain = leverage ? (int?)rawGains.LeverageGain : null,
                    LeverageAgainstEmpireIndex = leverage ? (int?)rawGains.LeverageAgainstEmpireIndex : null
                };

                mil.ActiveInfiltrations.Add(new ActiveInfiltrationDto
                {
                    ArmyGuid = inf.ArmyGUID,
                    ArmyEmpireIndex = inf.ArmyEmpireIndex,
                    TargetEmpireIndex = KnowsEmpireOrOwnCp(me,inf.TargetEmpireIndex) ? (int?)inf.TargetEmpireIndex : null,
                    TileIndex = inf.TileIndex,
                    Column = iWp.Column,
                    Row = iWp.Row,
                    InfiltrationType = inf.InfiltrationType.ToString(),
                    InfiltrationTurnsRemaining = inf.InfiltrationTurnsRemaining,
                    InfiltrationTurnsTotal = inf.InfiltrationTurnsTotal >= 0 ? (int?)inf.InfiltrationTurnsTotal : null,
                    EffectTurnsRemaining = inf.InfiltratedEffectTurnsRemaining,
                    EffectTurnsTotal = inf.InfiltratedEffectTurnsTotal >= 0 ? (int?)inf.InfiltratedEffectTurnsTotal : null,
                    TurnCompleted = inf.TurnCompleted>=0 && inf.TurnCompleted<=gameSnap.Turn ? (int?)inf.TurnCompleted : null,
                    IsFinished = inf.InfiltrationFinished,
                    OwnUnitGuid = safeOwnUnit,
                    Gains = gainsDto
                });
            }

            // L1 authoritative AgentAncillary.InfiltrationInfoAllocator (survives ZeroRender).
            try
            {
                object anc = FiSandboxAgentAncillaryCp?.GetValue(null);
                if (anc != null && FiInfiltrationAllocatorCp != null &&
                    FiInfiltrationAllocatorCp.GetValue(anc) is PoolAllocator<InfiltrationInfo> pool)
                {
                    int frame = pool.Frame;
                    var staged = new List<(InfiltrationInfo info, int slot)>();
                    for (int i = 0; i < pool.Capacity; i++)
                    {
                        var inf = pool[i];
                        if (inf.PoolAllocationIndex != i) continue;
                        staged.Add((inf, i));
                    }
                    if (pool.Frame == frame)
                    {
                        liveInfiltrations=true;
                        for (int i = 0; i < staged.Count; i++)
                            TryAddInfiltration(staged[i].info, staged[i].slot);
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fall back cleanly to snapshots */ }

            if (!liveInfiltrations && gameSnap?.InfiltrationInfo.Data != null &&
                gameSnap.InfiltrationInfo.Length>=0 && gameSnap.InfiltrationInfo.Length<=gameSnap.InfiltrationInfo.Data.Length)
            {
                int count = Math.Min(gameSnap.InfiltrationInfo.Length, gameSnap.InfiltrationInfo.Data.Length);
                for (int i = 0; i < count; i++)
                    TryAddInfiltration(gameSnap.InfiltrationInfo[i], i);
            }

            else if (!liveInfiltrations && uiGameData != null && uiGameData.InfiltrationInfo.Data != null && uiGameData.InfiltrationInfo.Length > 0)
            {
                int count = Math.Min(uiGameData.InfiltrationInfo.Length, uiGameData.InfiltrationInfo.Data.Length);
                for (int i = 0; i < count; i++)
                    TryAddInfiltration(uiGameData.InfiltrationInfo[i], i);
            }
        }
    }
}
