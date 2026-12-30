using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIMajorEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // All reflection handles are local to this partial file (*CityEcon suffix)
        // in strict declaration order to guarantee zero cross-partial static-init dependencies.
        private static readonly Type SandboxTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type EmpireTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SettlementTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type TerritoryTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
        private static readonly Type ArmyTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type SquadronTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly Type UnitTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type UnitCollectionTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type ReligionTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Religion");
        private static readonly Type ReligionManagerTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ReligionManager");
        private static readonly Type DeptInteriorTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type DeptCultureTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");
        private static readonly Type AffinityHelperTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AffinityActionHelper");
        private static readonly Type ConstructibleHelperTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type ArmyActionHelperTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
        private static readonly Type SquadronActionHelperTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SquadronActionHelper");
        private static readonly Type UnitHelperTypeCityEcon = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitHelper");
        private static readonly Type FixedPointRefTypeCityEcon = typeof(FixedPoint).MakeByRefType();
        private static readonly Type WorldPosRefTypeCityEcon = typeof(WorldPosition).MakeByRefType();
        private static readonly Type ArmyMaskRefTypeCityEcon = typeof(ArmyActionFailureFlags).MakeByRefType();
        private static readonly Type SquadronMaskRefTypeCityEcon = typeof(SquadronActionFailureFlags).MakeByRefType();
        private static readonly Type DepositInfoRefTypeCityEcon = typeof(ResourceDepositInvestmentInfo).MakeByRefType();

        private static readonly FieldInfo FiSandboxReligionManagerCityEcon =
            SandboxTypeCityEcon == null ? null : AccessTools.Field(SandboxTypeCityEcon, "ReligionManager");
        private static readonly FieldInfo FiMajorTurnToggleIndustryModeCityEcon =
            MajorEmpireTypeCityEcon == null ? null : AccessTools.Field(MajorEmpireTypeCityEcon, "TurnToggleIndustryMode");
        private static readonly FieldInfo FiMajorTurnToggleScienceModeCityEcon =
            MajorEmpireTypeCityEcon == null ? null : AccessTools.Field(MajorEmpireTypeCityEcon, "TurnToggleScienceMode");
        private static readonly FieldInfo FiUnitCollectionEmpireCityEcon =
            UnitCollectionTypeCityEcon == null ? null : AccessTools.Field(UnitCollectionTypeCityEcon, "Empire");
        private static readonly FieldInfo FiUnitCollectionWorldPosCityEcon =
            UnitCollectionTypeCityEcon == null ? null : AccessTools.Field(UnitCollectionTypeCityEcon, "WorldPosition");
        private static readonly FieldInfo FiUnitParentCollectionCityEcon =
            UnitTypeCityEcon == null ? null : AccessTools.Field(UnitTypeCityEcon, "UnitCollection");
        private static readonly FieldInfo FiReligionLeaderCityEcon =
            ReligionTypeCityEcon == null ? null : AccessTools.Field(ReligionTypeCityEcon, "Leader");
        private static readonly FieldInfo FiSettlementCityFlagsCityEcon =
            SettlementTypeCityEcon == null ? null : AccessTools.Field(SettlementTypeCityEcon, "CityFlags");
        private static readonly FieldInfo FiSettlementSiegeCityEcon =
            SettlementTypeCityEcon == null ? null : AccessTools.Field(SettlementTypeCityEcon, "Siege");
        private static readonly PropertyInfo PiSettlementSiegeEntityCityEcon =
            FiSettlementSiegeCityEcon?.FieldType == null ? null : AccessTools.Property(FiSettlementSiegeCityEcon.FieldType, "Entity");

        private static readonly MethodInfo MiCanEvolveToCityCityEcon =
            (DeptInteriorTypeCityEcon == null || EmpireTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanEvolveToCity", new[] { EmpireTypeCityEcon, SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanCityAttachTerritoriesCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanCityAttachTerritories", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanTerritoryBeAttachedToCityCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanTerritoryBeAttachedToCity",
                new[] { SettlementTypeCityEcon, SettlementTypeCityEcon, FixedPointRefTypeCityEcon });
        private static readonly MethodInfo MiCanDetachTerritoryFromCityCityEcon =
            (DeptInteriorTypeCityEcon == null || TerritoryTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanDetachTerritoryFromCity", new[] { TerritoryTypeCityEcon, SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanCityAbsorbOtherCitiesCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanCityAbsorbOtherCities", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanCityBeMergedIntoCityCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanCityBeMergedIntoCity",
                new[] { SettlementTypeCityEcon, SettlementTypeCityEcon, FixedPointRefTypeCityEcon });
        private static readonly MethodInfo MiGetForeignTerritoryBuyoutFlagsCityEcon =
            (AffinityHelperTypeCityEcon == null || MajorEmpireTypeCityEcon == null || TerritoryTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(AffinityHelperTypeCityEcon, "GetForeignTerritoryBuyoutFailureFlags",
                new[] { MajorEmpireTypeCityEcon, TerritoryTypeCityEcon, SettlementTypeCityEcon, FixedPointRefTypeCityEcon });
        private static readonly MethodInfo MiCanLiberateSettlementCityEcon =
            (DeptInteriorTypeCityEcon == null || EmpireTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanLiberateSettlement", new[] { EmpireTypeCityEcon, SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanDetachAllTerritoriesCityEcon =
            (DeptInteriorTypeCityEcon == null || EmpireTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanDetachAllTerritories", new[] { EmpireTypeCityEcon, SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanChangeCapitalCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanChangeCapital", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanStartProcessionCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanStartProcessionOnSettlement", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanDoInquisitionCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanSettlementDoInquisition", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanBanishPopulationCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanSettlementBanishPopulation", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiCanSacrificePopulationCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "CanSettlementSacrificePopulation", new[] { SettlementTypeCityEcon });
        private static readonly MethodInfo MiGetCityModeFailureFlagsCityEcon =
            (DeptInteriorTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(DeptInteriorTypeCityEcon, "GetCityModeFailureFlags",
                new[] { typeof(CityFlags), SettlementTypeCityEcon, typeof(int) });
        private static readonly MethodInfo MiCheckSpawnPositionCityEcon =
            (ConstructibleHelperTypeCityEcon == null || SettlementTypeCityEcon == null) ? null :
            AccessTools.Method(ConstructibleHelperTypeCityEcon, "CheckSpawnPosition",
                new[] { SettlementTypeCityEcon, typeof(UnitSpawnType), WorldPosRefTypeCityEcon });
        private static readonly MethodInfo MiSettlementRenameFlagsCityEcon =
            (SettlementTypeCityEcon == null || MajorEmpireTypeCityEcon == null) ? null :
            AccessTools.Method(SettlementTypeCityEcon, "GetCanBeRenamedByFailureFlags", new[] { MajorEmpireTypeCityEcon });
        private static readonly MethodInfo MiArmyFillRenameFailuresCityEcon =
            (ArmyActionHelperTypeCityEcon == null || EmpireTypeCityEcon == null || ArmyTypeCityEcon == null) ? null :
            AccessTools.Method(ArmyActionHelperTypeCityEcon, "FillRenameFailures",
                new[] { EmpireTypeCityEcon, ArmyTypeCityEcon, ArmyMaskRefTypeCityEcon });
        private static readonly MethodInfo MiSquadronFillRenameFailuresCityEcon =
            (SquadronActionHelperTypeCityEcon == null || SquadronTypeCityEcon == null) ? null :
            AccessTools.Method(SquadronActionHelperTypeCityEcon, "FillRenameFailures",
                new[] { SquadronTypeCityEcon, SquadronMaskRefTypeCityEcon });
        private static readonly MethodInfo MiUnitFillRenameFailuresCityEcon =
            (UnitHelperTypeCityEcon == null || EmpireTypeCityEcon == null || UnitTypeCityEcon == null) ? null :
            AccessTools.Method(UnitHelperTypeCityEcon, "FillCanEmpireRenamedUnitFailureFlags",
                new[] { EmpireTypeCityEcon, UnitTypeCityEcon, ArmyMaskRefTypeCityEcon });
        private static readonly MethodInfo MiReligionCanBeRenamedByCityEcon =
            (ReligionManagerTypeCityEcon == null || ReligionTypeCityEcon == null || EmpireTypeCityEcon == null) ? null :
            AccessTools.Method(ReligionManagerTypeCityEcon, "CanReligionBeRenamedBy",
                new[] { ReligionTypeCityEcon, EmpireTypeCityEcon });
        private static readonly MethodInfo MiDepositGlobalFailuresCityEcon =
            DeptCultureTypeCityEcon == null ? null :
            AccessTools.Method(DeptCultureTypeCityEcon, "GetResourceDepositInvestmentGlobalFailures",
                new[] { FixedPointRefTypeCityEcon });
        private static readonly MethodInfo MiDepositComputeInfosCityEcon =
            DeptCultureTypeCityEcon == null ? null :
            AccessTools.Method(DeptCultureTypeCityEcon, "ComputeResourceDepositInvestmentInfos",
                new[] { typeof(int), DepositInfoRefTypeCityEcon });

        private static void MaskCityEcon(List<OrderValidationReading> rows, string source, object raw)
        {
            var mask = NativeFlags.Read(raw);
            if (mask != null)
                Record(rows, source, new List<EngineFlags> { mask });
        }

        // MR-18 Cecil-verified wonder/EWC failure flags & ProductionCostType contract:
        // - ArtificialWonderFailureFlags.ArtificialWonderTooLateToUnclaim = 1024
        // - ArtificialWonderFailureFlags.MissingTechnology = 2048
        // - EmpireWideConstructionFailureFlags.EmpireWideConstructionFrozen = 2048
        // - ProductionCostType: None = 0, Production = 1, TurnBased = 2, Infinite = 3, Transfert = 4
        // NativeFlags.Read preserves all non-sensitive flag names losslessly (neither 1024 nor 2048 is masked).
        internal static EngineFlags ReadWonderFailureFlagsCityEcon(object rawFlags)
        {
            return NativeFlags.Read(rawFlags);
        }

        private static bool TryInvokeSyncCityEcon(MethodInfo method, object instance, object[] args, out object result)
        {
            result = null;
            if (method == null) return false;
            return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                () => method.Invoke(instance, args),
                out result);
        }

        private static object InvokeSyncCityEcon(MethodInfo method, object instance, object[] args)
        {
            return TryInvokeSyncCityEcon(method, instance, args, out object res) ? res : null;
        }

        // IL-verified, read-only native validators and *FailureFlags for City Admin,
        // Expansion, Queue Edit, Workforce, Spawn Position, City Affinity Mode & Deposit Orders.
        // All entities, territories and deposits are seat-ownership and FoW verified before probing.
        internal static void ReadCityAndEconomy(List<OrderValidationReading> rows, int seat, Order order)
        {
            if (rows == null || order == null || seat < 0) return;
            var owner = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (owner == null) return;

            switch (order)
            {
                // ---- Settlement Expansion & Territory Lifecycle ----
                case OrderSettlementEvolveToCity evolve:
                {
                    var camp = OwnedCity(seat, evolve.SettlementGUID);
                    if (camp == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", evolve);
                    MaskCityEcon(rows, "DepartmentOfTheInterior.CanEvolveToCity",
                        InvokeSyncCityEcon(MiCanEvolveToCityCityEcon, null, new[] { owner, camp }));
                    return;
                }

                case OrderAttachTerritoryToCity attach:
                {
                    var camp = OwnedCity(seat, attach.CampSettlementGUID);
                    var city = OwnedCity(seat, attach.CitySettlementGUID);
                    if (camp == null || city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", attach);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior == null) return;
                    MaskCityEcon(rows, "DepartmentOfTheInterior.CanCityAttachTerritories",
                        InvokeSyncCityEcon(MiCanCityAttachTerritoriesCityEcon, interior, new[] { city }));
                    if (attach.CampSettlementGUID != attach.CitySettlementGUID)
                    {
                        object[] args = { camp, city, FixedPoint.Zero };
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanTerritoryBeAttachedToCity",
                            InvokeSyncCityEcon(MiCanTerritoryBeAttachedToCityCityEcon, interior, args));
                    }
                    return;
                }

                case OrderDetachTerritoryFromCity detach:
                {
                    var city = OwnedCity(seat, detach.CityGUID);
                    if (city == null || !SandboxAccess.OwnExploredTerritory(seat, detach.TerritoryToDetach)) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", detach);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    var terr = SandboxAccess.TryGetSimTerritory(detach.TerritoryToDetach);
                    if (interior != null && terr != null && TerritoryTypeCityEcon?.IsInstanceOfType(terr) == true)
                    {
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanDetachTerritoryFromCity",
                            InvokeSyncCityEcon(MiCanDetachTerritoryFromCityCityEcon, interior, new[] { terr, city }));
                    }
                    return;
                }

                case OrderMergeCityIntoCity merge:
                {
                    var cityToMerge = OwnedCity(seat, merge.CityToMergeGUID);
                    var targetCity = OwnedCity(seat, merge.CityGUID);
                    if (cityToMerge == null || targetCity == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", merge);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior == null) return;
                    MaskCityEcon(rows, "DepartmentOfTheInterior.CanCityAbsorbOtherCities",
                        InvokeSyncCityEcon(MiCanCityAbsorbOtherCitiesCityEcon, interior, new[] { targetCity }));
                    if (merge.CityToMergeGUID != merge.CityGUID)
                    {
                        object[] args = { cityToMerge, targetCity, FixedPoint.Zero };
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanCityBeMergedIntoCity",
                            InvokeSyncCityEcon(MiCanCityBeMergedIntoCityCityEcon, interior, args));
                    }
                    return;
                }

                case OrderBuyNeighbourTerritoryWithMoney buyTerr:
                {
                    var city = OwnedCity(seat, buyTerr.ReceivingSettlementGUID);
                    if (city == null || !IsExploredBuyoutTerritoryCityEcon(seat, buyTerr.TerritoryIndex)) return;
                    var terr = SandboxAccess.TryGetSimTerritory(buyTerr.TerritoryIndex);
                    if (terr == null || TerritoryTypeCityEcon?.IsInstanceOfType(terr) != true) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", buyTerr);
                    object[] args = { owner, terr, city, FixedPoint.Zero };
                    MaskCityEcon(rows, "AffinityActionHelper.GetForeignTerritoryBuyoutFailureFlags",
                        InvokeSyncCityEcon(MiGetForeignTerritoryBuyoutFlagsCityEcon, null, args));
                    return;
                }

                // ---- City Administration & Population Rituals ----
                case OrderLiberateSettlement liberate:
                {
                    var city = OwnedCity(seat, liberate.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", liberate);
                    // IL of ValidateOrderLiberateSettlement checks CanDetachAllTerritories when
                    // DetachAllTerritories is true AND unconditionally falls through to CanLiberateSettlement.
                    if (liberate.DetachAllTerritories)
                    {
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanDetachAllTerritories",
                            InvokeSyncCityEcon(MiCanDetachAllTerritoriesCityEcon, null, new[] { owner, city }));
                    }
                    MaskCityEcon(rows, "DepartmentOfTheInterior.CanLiberateSettlement",
                        InvokeSyncCityEcon(MiCanLiberateSettlementCityEcon, null, new[] { owner, city }));
                    return;
                }

                case OrderChangeCapital capital:
                {
                    var city = OwnedCity(seat, capital.NewCapitalGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", capital);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null)
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanChangeCapital",
                            MiCanChangeCapitalCityEcon?.Invoke(interior, new[] { city }));
                    return;
                }

                case OrderSettlementStartProcession procession:
                {
                    var city = OwnedCity(seat, procession.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", procession);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null)
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanStartProcessionOnSettlement",
                            MiCanStartProcessionCityEcon?.Invoke(interior, new[] { city }));
                    return;
                }

                case OrderSettlementLaunchInquisition inquisition:
                {
                    var city = OwnedCity(seat, inquisition.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", inquisition);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null)
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanSettlementDoInquisition",
                            MiCanDoInquisitionCityEcon?.Invoke(interior, new[] { city }));
                    return;
                }

                case OrderSettlementBanishPopulation banish:
                {
                    var city = OwnedCity(seat, banish.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", banish);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null)
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanSettlementBanishPopulation",
                            MiCanBanishPopulationCityEcon?.Invoke(interior, new[] { city }));
                    return;
                }

                case OrderSacrificePopulation sacrifice:
                {
                    var city = OwnedCity(seat, sacrifice.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", sacrifice);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null)
                        MaskCityEcon(rows, "DepartmentOfTheInterior.CanSettlementSacrificePopulation",
                            MiCanSacrificePopulationCityEcon?.Invoke(interior, new[] { city }));
                    return;
                }

                case OrderRemoveSettlementImprovement removeImp:
                    if (OwnedCity(seat, removeImp.SettlementGUID) == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", removeImp);
                    return;

                case OrderRenameSimulationEntity rename:
                    ReadRenameCityEcon(rows, seat, owner, rename);
                    return;

                // ---- City Affinity Mode Toggles & Unit Spawn Position ----
                case OrderToggleIndustryModeAt industryMode:
                {
                    var city = OwnedCity(seat, industryMode.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfIndustry", industryMode);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null && FiMajorTurnToggleIndustryModeCityEcon?.GetValue(owner) is int turnToggle)
                    {
                        MaskCityEcon(rows, "DepartmentOfTheInterior.GetCityModeFailureFlags",
                            InvokeSyncCityEcon(MiGetCityModeFailureFlagsCityEcon, interior, new object[] { CityFlags.IndustryMode, city, turnToggle }));
                    }
                    return;
                }

                case OrderToggleScienceModeAt scienceMode:
                {
                    var city = OwnedCity(seat, scienceMode.SettlementGUID);
                    if (city == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfScience", scienceMode);
                    var interior = OwnAgency(seat, "DepartmentOfTheInterior");
                    if (interior != null && FiMajorTurnToggleScienceModeCityEcon?.GetValue(owner) is int turnToggle)
                    {
                        MaskCityEcon(rows, "DepartmentOfTheInterior.GetCityModeFailureFlags",
                            InvokeSyncCityEcon(MiGetCityModeFailureFlagsCityEcon, interior, new object[] { CityFlags.ScienceMode, city, turnToggle }));
                    }
                    return;
                }

                case OrderChangeUnitSpawnPosition spawn:
                {
                    var city = OwnedCity(seat, spawn.SettlementGUID);
                    if (city == null || !spawn.WorldPosition.IsWorldPositionValid()) return;
                    int tile = spawn.WorldPosition.ToTileIndex();
                    if (!CityRead.Locked(() => CompleteHumanStateExtractor.IsVisibleCityPlacement(
                            AISnapshots.Game, AISnapshots.World, seat, spawn.SettlementGUID, tile, out _)))
                        return;
                    NativeVerdict(rows, seat, "DepartmentOfDefense", spawn);
                    object[] args = { city, spawn.UnitSpawnType, spawn.WorldPosition };
                    MaskCityEcon(rows, "ConstructibleHelper.CheckSpawnPosition",
                        MiCheckSpawnPositionCityEcon?.Invoke(null, args));
                    return;
                }

                // ---- Workforce & Population Assignment Policy ----
                case OrderSetAssignmentPolicyDefinition policyDef:
                    if (OwnedCity(seat, policyDef.SettlementGUID) == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", policyDef);
                    return;

                case OrderSetAssignmentPolicyExpert policyExp:
                    if (OwnedCity(seat, policyExp.SettlementGUID) == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", policyExp);
                    return;

                case OrderMoveWorkplacePopulation movePop:
                    if (OwnedCity(seat, movePop.SettlementGUID) == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", movePop);
                    return;

                // AI-only (see docs/NativeOrders17.md:17: AssignPopulationToWorkplaces.CreateOrder; never constructed for player sessions).
                case OrderChangeWorkplacePopulation changePop:
                    if (OwnedCity(seat, changePop.SettlementGUID) == null) return;
                    NativeVerdict(rows, seat, "DepartmentOfTheInterior", changePop);
                    return;

                // ---- Construction Queue Editing, Shared Project Exit & Tech Queue At ----
                case OrderRemoveConstructionAt removeAt:
                    ReadQueueEditCityEcon(rows, seat, removeAt.SettlementGUID, removeAt);
                    return;

                case OrderRemoveConstructionByGuid removeByGuid:
                    ReadQueueEditCityEcon(rows, seat, removeByGuid.SettlementGUID, removeByGuid);
                    return;

                case OrderRemoveConstructionsByName removeByName:
                    ReadQueueEditCityEcon(rows, seat, removeByName.SettlementGUID, removeByName);
                    return;

                case OrderMoveConstructionInConstructionQueue moveQueue:
                    ReadQueueEditCityEcon(rows, seat, moveQueue.SettlementGUID, moveQueue);
                    return;

                case OrderRemoveTechnologyAt removeTechAt:
                    NativeVerdict(rows, seat, "DepartmentOfScience", removeTechAt);
                    return;

                // ---- Resource Deposit Merchant Investment & Buyout ----
                // IL-verified: DepartmentOfCulture.ValidateOrderResourceDepositInvestment*
                // mutates instance scratch field DepartmentOfCulture.workingDepositInvestmentInfo,
                // so we invoke ONLY the strictly read-only global + local-struct deposit diagnostics.
                case OrderResourceDepositInvestment invest:
                    ReadDepositInvestmentCityEcon(rows, seat, invest.DepositIndex);
                    return;

                case OrderResourceDepositInvestmentBuyout buyout:
                    ReadDepositInvestmentCityEcon(rows, seat, buyout.DepositIndex);
                    return;

                // ---- Artificial Wonders (primary path in SandboxOrderDiagnostics.Collect) ----
                // Reached only when SandboxWondersL1Access.ReadClaimCheck returned false; fail closed
                // without duplicating reflection probes. Valid readings preserve ArtificialWonderTooLateToUnclaim=1024
                // and MissingTechnology=2048 verbatim via ReadWonderFailureFlagsCityEcon / NativeFlags.Read.
                case OrderClaimArtificialWonder _:
                case OrderUnclaimArtificialWonder _:
                    return;
            }
        }

        private static void ReadQueueEditCityEcon(List<OrderValidationReading> rows, int seat, ulong settlementGuid, Order order)
        {
            var settlement = OwnedCity(seat, settlementGuid);
            if (settlement == null) return;
            NativeVerdict(rows, seat, "DepartmentOfIndustry", order);
            if (FiSettlementCityFlagsCityEcon != null &&
                FiSettlementCityFlagsCityEcon.GetValue(settlement) is CityFlags cityFlags &&
                cityFlags != CityFlags.None)
            {
                MaskCityEcon(rows, "Settlement.CityFlags", cityFlags);
            }
            if (FiSettlementSiegeCityEcon != null && PiSettlementSiegeEntityCityEcon != null)
            {
                var siegeRef = FiSettlementSiegeCityEcon.GetValue(settlement);
                if (siegeRef != null && PiSettlementSiegeEntityCityEcon.GetValue(siegeRef, null) != null)
                    Record(rows, "Settlement.SiegeActive", null, accepted: false);
            }
        }

        private static void ReadRenameCityEcon(List<OrderValidationReading> rows, int seat, object owner, OrderRenameSimulationEntity order)
        {
            ulong id = (ulong)order.SimulationEntityGUID;
            if (id == 0UL) return;

            var settlement = OwnedCity(seat, id);
            if (settlement != null)
            {
                NativeVerdict(rows, seat, "DepartmentOfTheInterior", order);
                MaskCityEcon(rows, "Settlement.GetCanBeRenamedByFailureFlags",
                    MiSettlementRenameFlagsCityEcon?.Invoke(settlement, new[] { owner }));
                return;
            }

            if (OwnArmy(seat, id, out var army, out _, out _))
            {
                NativeVerdict(rows, seat, "DepartmentOfTheInterior", order);
                if (MiArmyFillRenameFailuresCityEcon != null)
                {
                    object[] args = { owner, army, ArmyActionFailureFlags.None };
                    MiArmyFillRenameFailuresCityEcon.Invoke(null, args);
                    if (args[2] is ArmyActionFailureFlags flags)
                        Record(rows, "ArmyActionHelper.FillRenameFailures", OrderExecutor.PlayerFlags(flags));
                }
                return;
            }

            var raw = SandboxAccess.TryGetRawSimulationEntityObject(id);
            if (raw == null) return;

            if (SquadronTypeCityEcon?.IsInstanceOfType(raw) == true)
            {
                if (!ReferenceEquals(ReadReferenceEntity(FiUnitCollectionEmpireCityEcon?.GetValue(raw)), owner) ||
                    !(FiUnitCollectionWorldPosCityEcon?.GetValue(raw) is WorldPosition pos) ||
                    !pos.IsWorldPositionValid() ||
                    !CompleteHumanStateExtractor.TryOwnCollection(seat, id, pos.ToTileIndex(), true, out _))
                    return;
                NativeVerdict(rows, seat, "DepartmentOfTheInterior", order);
                if (MiSquadronFillRenameFailuresCityEcon != null)
                {
                    object[] args = { raw, SquadronActionFailureFlags.None };
                    MiSquadronFillRenameFailuresCityEcon.Invoke(null, args);
                    if (args[1] is SquadronActionFailureFlags flags)
                        Record(rows, "SquadronActionHelper.FillRenameFailures", OrderExecutor.PlayerFlags(flags));
                }
                return;
            }

            if (UnitTypeCityEcon?.IsInstanceOfType(raw) == true)
            {
                var parent = ReadReferenceEntity(FiUnitParentCollectionCityEcon?.GetValue(raw));
                if (parent == null || !ReferenceEquals(ReadReferenceEntity(FiUnitCollectionEmpireCityEcon?.GetValue(parent)), owner))
                    return;
                NativeVerdict(rows, seat, "DepartmentOfTheInterior", order);
                if (MiUnitFillRenameFailuresCityEcon != null)
                {
                    object[] args = { owner, raw, ArmyActionFailureFlags.None };
                    MiUnitFillRenameFailuresCityEcon.Invoke(null, args);
                    if (args[2] is ArmyActionFailureFlags flags)
                        Record(rows, "UnitHelper.FillCanEmpireRenamedUnitFailureFlags", OrderExecutor.PlayerFlags(flags), unit: id);
                }
                return;
            }

            if (ReligionTypeCityEcon?.IsInstanceOfType(raw) == true)
            {
                if (!ReferenceEquals(ReadReferenceEntity(FiReligionLeaderCityEcon?.GetValue(raw)), owner))
                    return;
                NativeVerdict(rows, seat, "DepartmentOfTheInterior", order);
                var mgr = FiSandboxReligionManagerCityEcon?.GetValue(null);
                if (mgr != null)
                {
                    MaskCityEcon(rows, "ReligionManager.CanReligionBeRenamedBy",
                        MiReligionCanBeRenamedByCityEcon?.Invoke(mgr, new[] { raw, owner }));
                }
            }
        }

        private static void ReadDepositInvestmentCityEcon(List<OrderValidationReading> rows, int seat, int depositIndex)
        {
            var culture = OwnAgency(seat, "DepartmentOfCulture");
            if (culture == null) return;

            if (MiDepositGlobalFailuresCityEcon != null)
            {
                object[] globalArgs = { FixedPoint.Zero };
                if (TryInvokeSyncCityEcon(MiDepositGlobalFailuresCityEcon, culture, globalArgs, out object globalRaw))
                {
                    MaskCityEcon(rows, "DepartmentOfCulture.GetResourceDepositInvestmentGlobalFailures", globalRaw);
                }
            }

            if (MiDepositComputeInfosCityEcon == null || !IsObservedDepositCityEcon(seat, depositIndex))
                return;

            object[] depositArgs = { depositIndex, default(ResourceDepositInvestmentInfo) };
            if (TryInvokeSyncCityEcon(MiDepositComputeInfosCityEcon, culture, depositArgs, out _) &&
                depositArgs[1] is ResourceDepositInvestmentInfo info)
            {
                MaskCityEcon(rows, "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos.FailureFlags", info.FailureFlags);
                MaskCityEcon(rows, "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos.AffinityFailureFlags", info.AffinityFailureFlags);
            }
        }

        private static bool IsExploredBuyoutTerritoryCityEcon(int seat, int territoryIndex)
        {
            if (seat < 0 || seat >= sizeof(int) * 8 || territoryIndex < 0) return false;
            return CityRead.Locked(() =>
            {
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.Empires == null || seat >= game.Empires.Length ||
                    !(game.Empires[seat] is AIMajorEmpire me) ||
                    me.EmpireIndex != seat || unchecked((uint)me.EmpireBits) != (1u << seat) ||
                    world?.Territories == null || territoryIndex >= world.Territories.Length ||
                    world.TerritoryInfo == null || territoryIndex >= world.TerritoryInfo.Length)
                    return false;

                var area = world.Territories[territoryIndex];
                var tInfo = world.TerritoryInfo[territoryIndex];
                if (area == null || (int)area.TerritoryIndex != territoryIndex || tInfo.TerritoryIndex != territoryIndex)
                    return false;
                if (!(game.ComputeTerritoryExploredPercentage(area, me.EmpireBits) > 0f))
                    return false;

                var settlement = area.Settlement;
                // A missing settlement owner is an incomplete observation. Treat it as
                // unknown instead of allowing city-economy diagnostics through the gate.
                if (settlement?.Empire == null) return false;
                int ownerIdx = settlement.Empire.EmpireIndex;
                if (ownerIdx == seat) return true;

                int adminTile = tInfo.AdministrativeDistrictTileIndex;
                if (adminTile < 0 || game.ExplorationMap == null || adminTile >= game.ExplorationMap.Length ||
                    !game.IsPositionExploredFor(adminTile, seat))
                    return false;

                if (settlement.Empire is AIMajorEmpire)
                {
                    if (me.EmbassiesByEmpireIndex == null || ownerIdx < 0 || ownerIdx >= me.EmbassiesByEmpireIndex.Length)
                        return false;
                    var link = me.EmbassiesByEmpireIndex[ownerIdx];
                    if (link == null || link.OwnerEmpireIndex != seat || link.OtherEmpireIndex != ownerIdx || !link.IsKnown)
                        return false;
                }
                return true;
            });
        }

        private static bool IsObservedDepositCityEcon(int seat, int depositIndex)
        {
            if (seat < 0 || seat >= sizeof(int) * 8 || depositIndex < 0) return false;
            return CityRead.Locked(() =>
            {
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (game?.Empires == null || seat >= game.Empires.Length ||
                    !(game.Empires[seat] is AIMajorEmpire me) ||
                    me.EmpireIndex != seat || unchecked((uint)me.EmpireBits) != (1u << seat) ||
                    world?.Tiles == null || world.TileInfo == null || world.ResourceDeposits == null ||
                    world.Territories == null || depositIndex >= world.ResourceDeposits.Length)
                    return false;

                var deposit = world.ResourceDeposits[depositIndex];
                int tile = deposit.TileIndex;
                if (tile < 0 || tile >= world.Tiles.Length || tile >= world.TileInfo.Length ||
                    world.Tiles[tile].ResourceDepositIndex != depositIndex)
                    return false;

                int territory = world.TileInfo[tile].TerritoryIndex;
                if (territory < 0 || territory >= world.Territories.Length) return false;
                var here = world.Territories[territory];
                if (here?.ResourceDeposits == null || (int)here.TerritoryIndex != territory) return false;

                bool matched = false;
                foreach (var row in here.ResourceDeposits)
                {
                    if (row.TileIndex != tile) continue;
                    if (matched || row.Resource != deposit.Resource) return false;
                    matched = true;
                }
                if (!matched) return false;

                int resIdx = (int)deposit.Resource;
                if (me.Resources == null || resIdx < 0 || resIdx >= me.Resources.Length) return false;
                var resInfo = me.Resources[resIdx];
                if (!resInfo.HasAppeared || !resInfo.IsDiscovered) return false;
                string mapped = StaticString.IsNullOrEmpty(resInfo.Name) ? null : ResourceAliases.MapName(resInfo.Name.ToString());
                if (string.IsNullOrEmpty(mapped) || !string.Equals(mapped, deposit.Resource.ToString(), StringComparison.OrdinalIgnoreCase))
                    return false;

                if (game.ExplorationMap == null || tile >= game.ExplorationMap.Length || !game.IsPositionExploredFor(tile, seat))
                    return false;

                bool own = world.TerritoryInfo != null && territory < world.TerritoryInfo.Length &&
                    world.TerritoryInfo[territory].EmpireIndex == seat;
                return own || game.IsPositionVisibleFor(tile, seat);
            });
        }
    }
}
