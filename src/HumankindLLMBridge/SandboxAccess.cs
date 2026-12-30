using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.AI;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using WorldPosition = Amplitude.Mercury.WorldPosition;
using HarmonyLib;
using HumankindArena.Contracts;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Cached reflection accessors for internal Amplitude.Mercury.Sandbox.Sandbox,
    /// SimulationEntityRepository, BaseSimulationEntity.FillPropertyModifier, and
    /// strike/aftermath repositories.
    /// </summary>
    internal static partial class SandboxAccess
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type AIControllerType = AccessTools.TypeByName("Amplitude.Mercury.AI.AIController");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type DistrictSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly Type ArmySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type TerritorySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
        private static readonly Type WorldSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type DeptCommType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCommunication");
        private static readonly Type DeptInteriorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type DeptForeignAffairsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
        private static readonly Type DeptTreasuryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury");
        private static readonly Type EditablePropertyType = AccessTools.TypeByName("Amplitude.Framework.Simulation.EditableProperty");
        private static readonly PropertyInfo PiEditablePropertyValue = EditablePropertyType != null ? AccessTools.Property(EditablePropertyType, "Value") : null;
        private static readonly Type SimPropertyType = AccessTools.TypeByName("Amplitude.Framework.Simulation.Property");
        private static readonly PropertyInfo PiSimPropertyValue = SimPropertyType != null ? AccessTools.Property(SimPropertyType, "Value") : null;
        private static readonly Type UnitCollectionSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type UnitSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type ConstructibleHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type AffinityActionHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AffinityActionHelper");
        private static readonly Type SimEntityRepoType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntityRepository");
        private static readonly Type ISimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ISimulationEntity");
        private static readonly Type SimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type StatusManagerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StatusManager");
        private static readonly Type StatusCollectionType = AccessTools.TypeByName("Amplitude.Mercury.Interop.StatusCollection");
        private static readonly Type CompetitiveDeedsMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.CompetitiveDeedsManager");
        private static readonly Type NarrativeEventSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NarrativeEvent");
        private static readonly Type NarrativeEventMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NarrativeEventManager");
        private static readonly Type LocalizedStringParamType = AccessTools.TypeByName("Amplitude.Framework.Localization.LocalizedStringParameter");
        private static readonly Type AirStrikeRepoType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrikeRepository");
        private static readonly Type ArtilleryStrikeRepoType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArtilleryStrikeRepository");
        private static readonly Type AirStrikeType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrike");
        private static readonly Type ArtilleryStrikeType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArtilleryStrike");

        private static readonly FieldInfo FiGameId = SandboxType != null ? AccessTools.Field(SandboxType, "GameID") : null;
        private static readonly FieldInfo FiWorldSeed = SandboxType != null ? AccessTools.Field(SandboxType, "WorldSeed") : null;
        private static readonly FieldInfo FiNumberOfMajorEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "NumberOfMajorEmpires") : null;
        private static readonly FieldInfo FiNumberOfMinorEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "NumberOfMinorEmpires") : null;
        private static readonly FieldInfo FiAIController = SandboxType != null ? AccessTools.Field(SandboxType, "AIController") : null;
        private static readonly FieldInfo FiEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "Empires") : null;
        private static readonly FieldInfo MajorSeatIndex = EmpireSimType == null ? null : AccessTools.Field(EmpireSimType, "Index");
        private static readonly FieldInfo FiMajorEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "MajorEmpires") : null;
        private static readonly FieldInfo FiWorld = SandboxType != null ? AccessTools.Field(SandboxType, "World") : null;
        private static readonly FieldInfo FiSimEntityRepo = SandboxType != null ? AccessTools.Field(SandboxType, "SimulationEntityRepository") : null;
        private static readonly FieldInfo FiStatusManager = SandboxType != null ? AccessTools.Field(SandboxType, "StatusManager") : null;
        private static readonly FieldInfo FiStatusCollectionIndex = SimEntityType != null ? AccessTools.Field(SimEntityType, "StatusCollectionIndex") : null;
        private static readonly FieldInfo FiStatusCollectionAllocator = StatusManagerType != null ? AccessTools.Field(StatusManagerType, "StatusCollectionAllocator") : null;
        private static readonly FieldInfo FiStatusCollectionStatuses = StatusCollectionType != null ? AccessTools.Field(StatusCollectionType, "Statuses") : null;
        private static readonly FieldInfo FiStatusCollectionCount = StatusCollectionType != null ? AccessTools.Field(StatusCollectionType, "NumberOfStatuses") : null;
        private static readonly PropertyInfo PiPoolCapacity = FiStatusCollectionAllocator != null ? AccessTools.Property(FiStatusCollectionAllocator.FieldType, "Capacity") : null;
        private static readonly PropertyInfo PiPoolIndexer = FiStatusCollectionAllocator != null ? AccessTools.Property(FiStatusCollectionAllocator.FieldType, "Item") : null;
        private static readonly FieldInfo FiCompetitiveDeedsMgr = SandboxType != null ? AccessTools.Field(SandboxType, "CompetitiveDeedsManager") : null;
        private static readonly FieldInfo FiCompetitiveDeedInfoArr = CompetitiveDeedsMgrType != null ? AccessTools.Field(CompetitiveDeedsMgrType, "CompetitiveDeedInfo") : null;
        private static readonly FieldInfo FiCompetitiveDeedInfoData = FiCompetitiveDeedInfoArr != null ? AccessTools.Field(FiCompetitiveDeedInfoArr.FieldType, "Data") : null;
        private static readonly PropertyInfo PiCompetitiveDeedInfoLength = FiCompetitiveDeedInfoArr != null ? AccessTools.Property(FiCompetitiveDeedInfoArr.FieldType, "Length") : null;
        private static readonly FieldInfo FiNarrativeEventManager = SandboxType != null ? AccessTools.Field(SandboxType, "NarrativeEventManager") : null;
        private static readonly FieldInfo FiLocParamStringValue = LocalizedStringParamType != null ? AccessTools.Field(LocalizedStringParamType, "StringValue") : null;
        private static readonly FieldInfo FiAirStrikeRepo = SandboxType != null ? AccessTools.Field(SandboxType, "AirStrikeRepository") : null;
        private static readonly FieldInfo FiArtilleryStrikeRepo = SandboxType != null ? AccessTools.Field(SandboxType, "ArtilleryStrikeRepository") : null;
        private static readonly FieldInfo FiSimulationEvaluator = SandboxType != null ? AccessTools.Field(SandboxType, "SimulationEvaluator") : null;
        private static readonly PropertyInfo PiArmyIsLocked = ArmySimType != null ? AccessTools.Property(ArmySimType, "IsLocked") : null;
        // v0.6.7 (B-H1): PoolAllocationIndex is declared on Simulation.UnitCollection (World.ArmyInfo pool index), not SimulationEntity; Army exposes it via IDamageableEntity.PoolAllocationIndex.
        private static readonly PropertyInfo PiArmyPoolAllocIndex = AccessTools.Property(AccessTools.TypeByName("Amplitude.Mercury.Simulation.IDamageableEntity"), "PoolAllocationIndex");
        private static readonly FieldInfo FiArmyPoolAllocIndex = UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, "PoolAllocationIndex") : null;
        private static readonly FieldInfo FiUnitCollectionUnits = UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, "Units") : null;
        private static readonly FieldInfo FiUnitCollectionWorldPos = UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, "WorldPosition") : null;
        private static readonly FieldInfo FiUnitGuid = SimEntityType != null ? AccessTools.Field(SimEntityType, "GUID") : null;
        private static readonly FieldInfo FiUnitHealthRatio = UnitSimType != null ? AccessTools.Field(UnitSimType, "HealthRatio") : null;
        private static readonly FieldInfo FiUnitDefinition = UnitSimType != null ? AccessTools.Field(UnitSimType, "UnitDefinition") : null;
        private static readonly FieldInfo FiDistrictDefinition = DistrictSimType != null ? AccessTools.Field(DistrictSimType, "DistrictDefinition") : null;
        private static readonly FieldInfo FiMajorEraLevel = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "EraLevel") : null;
        private static readonly FieldInfo FiMajorDeptForeignAffairs = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfForeignAffairs") : null;
        private static readonly FieldInfo FiMajorDeptTreasury = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfTheTreasury") : null;
        private static readonly MethodInfo MiHasHealUnitAbilityAt = DeptForeignAffairsType != null ? AccessTools.Method(DeptForeignAffairsType, "HasHealUnitAbilityAt", new[] { typeof(int) }) : null;
        private static readonly MethodInfo MiGetHealCost = (DeptTreasuryType != null && UnitSimType != null) ? AccessTools.Method(DeptTreasuryType, "GetHealCost", new[] { UnitSimType }) : null;
        private static readonly MethodInfo MiCanAfford = DeptTreasuryType != null ? AccessTools.Method(DeptTreasuryType, "CanAfford", new[] { typeof(FixedPoint) }) : null;
        // v0.6.6: MoneyStock lives on MajorEmpire (EditableProperty); DepartmentOfTheTreasury has no MoneyStock field.
        private static readonly FieldInfo FiMajorMoneyStock = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "MoneyStock") : null;
        private static readonly FieldInfo FiMajorSumOfPopulationAndUnits = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "SumOfPopulationAndUnits") : null;
        private static readonly FieldInfo FiMajorSumOfUnits = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "SumOfUnits") : null;
        private static readonly FieldInfo FiUnitDefResPrereqs = typeof(UnitDefinition).GetField("ResourceAccessPrerequisites", BindingFlags.Public | BindingFlags.Instance);
        private static readonly MethodInfo MiCheckResourcePrereq = (ConstructibleHelperType != null && EmpireSimType != null && FiUnitDefResPrereqs != null)
            ? AccessTools.Method(ConstructibleHelperType, "CheckPrerequisite", new[] { FiUnitDefResPrereqs.FieldType, EmpireSimType })
            : null;

        private static readonly FieldInfo FiDeptComm = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "DepartmentOfCommunication") : null;
        private static readonly FieldInfo FiDeptInterior = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "DepartmentOfTheInterior") : null;
        private static readonly FieldInfo FiNotifications = DeptCommType != null ? AccessTools.Field(DeptCommType, "Notifications") : null;
        private static readonly FieldInfo CulturalTerritories=WorldSimType==null?null:AccessTools.Field(WorldSimType,"TerritoryInfo");
        private static readonly FieldInfo FiWorldTerritories = WorldSimType != null ? AccessTools.Field(WorldSimType, "Territories") : null;

        private static readonly FieldInfo FiApiMutex = AIControllerType != null ? AccessTools.Field(AIControllerType, "apiMutex") : null;
        private static readonly MethodInfo MiSetBinding = AIControllerType != null
            ? AccessTools.Method(AIControllerType, "SetControlledByHumanStateBinding", new[] { typeof(ControlledByHumanBinding) })
            : null;
        private static readonly MethodInfo MiSetHuman = AIControllerType != null
            ? AccessTools.Method(AIControllerType, "SetControlledByHuman", new[] { typeof(int), typeof(bool) })
            : null;

        private static readonly MethodInfo MiTryGetSimEntity = (SimEntityRepoType != null && ISimEntityType != null)
            ? AccessTools.Method(SimEntityRepoType, "TryGetSimulationEntity", new[] { typeof(SimulationEntityGUID), ISimEntityType.MakeByRefType() })
            : null;

        private static readonly MethodInfo MiCanCityBeMergedIntoCity = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanCityBeMergedIntoCity", new[] { SettlementSimType, SettlementSimType, typeof(FixedPoint).MakeByRefType() })
            : null;

        private static readonly MethodInfo MiGetForeignTerritoryBuyoutFailures = (AffinityActionHelperType != null && MajorEmpireSimType != null && TerritorySimType != null && SettlementSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetForeignTerritoryBuyoutFailureFlags", new[] { MajorEmpireSimType, TerritorySimType, SettlementSimType, typeof(FixedPoint).MakeByRefType() })
            : null;

        private static readonly MethodInfo MiGetStealPopFailures = (AffinityActionHelperType != null && MajorEmpireSimType != null && SettlementSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetStealPopulationFailureFlags", new[] { MajorEmpireSimType, SettlementSimType })
            : null;
        private static readonly MethodInfo MiGetStealPopCost = (AffinityActionHelperType != null && MajorEmpireSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetStealPopulationCost", new[] { MajorEmpireSimType })
            : null;
        private static readonly MethodInfo MiGetRaiseReservistFailures = (AffinityActionHelperType != null && MajorEmpireSimType != null && SettlementSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetRaiseSettlementReservistArmyFailureFlags", new[] { MajorEmpireSimType, SettlementSimType })
            : null;
        private static readonly MethodInfo MiGetCulturalAffInfos = (AffinityActionHelperType != null && MajorEmpireSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetCulturalAffinityActionInfos", new[] { MajorEmpireSimType, typeof(AffinityActionFailureFlags).MakeByRefType(), typeof(int).MakeByRefType(), typeof(FixedPoint).MakeByRefType() })
            : null;
        private static readonly MethodInfo MiGetCulturalAffTerrFailures = (AffinityActionHelperType != null && MajorEmpireSimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetCulturalAffinityActionTerritoryFailureFlags", new[] { MajorEmpireSimType, typeof(int) })
            : null;
        private static readonly MethodInfo MiGetStealTerrFailures = (AffinityActionHelperType != null && MajorEmpireSimType != null && ArmySimType != null)
            ? AccessTools.Method(AffinityActionHelperType, "GetStealTerritoryFailureFlags", new[] { MajorEmpireSimType, ArmySimType })
            : null;

        private static readonly FieldInfo FiSimStealPopCooldown = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "StealPopulationCooldown") : null;
        private static readonly FieldInfo FiSimRaiseReservistCooldown = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "RaiseReservistCooldown") : null;
        private static readonly FieldInfo FiSimStealTerrCooldown = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "StealTerritoryActionCooldown") : null;

        private static readonly FieldInfo FiAirStrikesList = AirStrikeRepoType != null ? AccessTools.Field(AirStrikeRepoType, "AirStrikes") : null;
        private static readonly FieldInfo FiArtilleryStrikesList = ArtilleryStrikeRepoType != null ? AccessTools.Field(ArtilleryStrikeRepoType, "ArtilleryStrikes") : null;
        private static readonly FieldInfo FiAirAck = AirStrikeType == null ? null : AccessTools.Field(AirStrikeType, "empireIndexAcknowledge");
        private static readonly FieldInfo FiAirStrikeGuid = AirStrikeType != null ? AccessTools.Field(AirStrikeType, "GUID") : null;
        private static readonly FieldInfo FiAirStrikeFinished = AirStrikeType != null ? AccessTools.Field(AirStrikeType, "IsFinished") : null;
        private static readonly FieldInfo FiAirStrikeState = AirStrikeType != null ? AccessTools.Field(AirStrikeType, "AirStrikeState") : null;
        private static readonly FieldInfo FiArtilleryAck = ArtilleryStrikeType == null ? null : AccessTools.Field(ArtilleryStrikeType, "empireIndexAcknowledge");
        private static readonly FieldInfo FiArtilleryStrikeGuid = ArtilleryStrikeType != null ? AccessTools.Field(ArtilleryStrikeType, "GUID") : null;
        private static readonly FieldInfo FiArtilleryStrikeFinished = ArtilleryStrikeType != null ? AccessTools.Field(ArtilleryStrikeType, "IsFinished") : null;
        private static readonly FieldInfo FiArtilleryStrikeState = ArtilleryStrikeType != null ? AccessTools.Field(ArtilleryStrikeType, "ArtilleryStrikeState") : null;

        public static string GameId => SnapshotSyncHook.Closing || !Amplitude.Mercury.Sandbox.SandboxManager.IsStarted ? string.Empty : FiGameId?.GetValue(null) as string ?? string.Empty;
        public static int? WorldSeed => FiWorldSeed?.GetValue(null) as int?;
        public static int? NumberOfMajorEmpires => FiNumberOfMajorEmpires?.GetValue(null) as int?;
        public static int? NumberOfMinorEmpires => FiNumberOfMinorEmpires?.GetValue(null) as int?;

        public static object GetAIController() => FiAIController?.GetValue(null);

        public static object GetAiApiMutex()
        {
            var ctrl = GetAIController();
            return ctrl != null ? FiApiMutex?.GetValue(ctrl) : null;
        }

        public static void SetControlledByHumanStateBinding(ControlledByHumanBinding binding)
        {
            var ctrl = GetAIController();
            if (ctrl != null && MiSetBinding != null)
            {
                MiSetBinding.Invoke(ctrl, new object[] { binding });
            }
        }

        public static void SetControlledByHuman(int empireIndex, bool isHuman)
        {
            var ctrl = GetAIController();
            if (ctrl != null && MiSetHuman != null)
            {
                MiSetHuman.Invoke(ctrl, new object[] { empireIndex, isHuman });
            }
        }

        public static IList GetEmpireNotificationsList(int empireIndex)
        {
            if (FiEmpires == null || FiDeptComm == null || FiNotifications == null || empireIndex < 0)
                return null;

            var empiresObj = FiEmpires.GetValue(null) as Array;
            if (empiresObj == null || empireIndex >= empiresObj.Length)
                return null;

            var emp = empiresObj.GetValue(empireIndex);
            if (emp == null)
                return null;

            var deptComm = FiDeptComm.GetValue(emp);
            if (deptComm == null)
                return null;

            return FiNotifications.GetValue(deptComm) as IList;
        }

        public static object TryGetRawSimulationEntityObject(ulong guid)
        {
            if (guid == 0UL || FiSimEntityRepo == null || MiTryGetSimEntity == null) return null;
            try
            {
                var repo = FiSimEntityRepo.GetValue(null);
                if (repo == null) return null;
                object[] args = { new SimulationEntityGUID(guid), null };
                if ((bool)MiTryGetSimEntity.Invoke(repo, args))
                {
                    return args[1];
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return null;
        }

        public static BaseSimulationEntity TryGetSimulationEntity(ulong guid)
        {
            return TryGetRawSimulationEntityObject(guid) as BaseSimulationEntity;
        }

        public static object TryGetSimMajorEmpire(int empireIndex)
        {
            if (empireIndex < 0 || FiMajorEmpires == null) return null;
            try
            {
                var arr = FiMajorEmpires.GetValue(null) as Array;
                if (arr == null || empireIndex >= arr.Length) return null;
                var entry=arr.GetValue(empireIndex);
                return entry!=null && MajorEmpireSimType?.IsInstanceOfType(entry)==true &&
                    MajorSeatIndex?.GetValue(entry) is int index && index==empireIndex ? entry : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return null;
        }

        // Resolves any live Simulation.Empire (Major or Minor) by global Empire.Index.
        public static object TryGetSimEmpire(int empireIndex)
        {
            if (empireIndex < 0 || FiEmpires == null) return null;
            try
            {
                var arr = FiEmpires.GetValue(null) as Array;
                if (arr == null || empireIndex >= arr.Length) return null;
                var entry = arr.GetValue(empireIndex);
                return entry != null && EmpireSimType?.IsInstanceOfType(entry) == true &&
                    MajorSeatIndex?.GetValue(entry) is int index && index == empireIndex ? entry : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return null;
        }

        public static object TryGetSimTerritory(int territoryIndex)
        {
            if (territoryIndex < 0 || FiWorld == null || FiWorldTerritories == null) return null;
            try
            {
                var world = FiWorld.GetValue(null);
                if (world == null) return null;
                var terrs = FiWorldTerritories.GetValue(world) as Array;
                if (terrs != null && territoryIndex < terrs.Length)
                    return terrs.GetValue(territoryIndex);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return null;
        }

        /// <summary>
        /// Calls the engine's native BaseSimulationEntity.FillPropertyModifier to extract exact
        /// unmodified tooltip breakdowns (e.g. PublicOrderTarget, GrowthNet, ProductionNet,
        /// MoneyNet, ScienceNet, InfluenceNet, ResearchNet), in native order with the original descriptor and operation.
        /// </summary>
        public static List<PropertyBreakdownLineDto> ExtractPropertyBreakdown(ulong entityGuid, string propertyName)
        {
            var result = new List<PropertyBreakdownLineDto>();
            if (entityGuid == 0UL || string.IsNullOrEmpty(propertyName)) return result;

            try
            {
                var entity = TryGetSimulationEntity(entityGuid);
                if (entity == null) return result;

                var col = new ModifierInfoCollection(32);
                entity.FillPropertyModifier(propertyName, col);
                if (col.Modifiers == null || col.Length == 0) return result;

                int count = Math.Min(col.Length, col.Modifiers.Length);
                for (int i = 0; i < count; i++)
                {
                    var mod = col.Modifiers[i];
                    if (!mod.IsValid) continue;
                    string desc = StaticString.IsNullOrEmpty(mod.DescriptorName) ? null : mod.DescriptorName.ToString();
                    string sourceType = mod.Source?.GetType().Name;
                    string label = desc ?? sourceType ?? string.Empty;
                    string localized = desc == null ? null : LocalizationResolver.LocalizeKey(desc, desc);
                    if (desc == null && mod.Source != null && DistrictSimType != null &&
                        DistrictSimType.IsInstanceOfType(mod.Source) && FiDistrictDefinition != null)
                    {
                        var distDef = FiDistrictDefinition.GetValue(mod.Source) as DistrictDefinition;
                        if (distDef != null && !StaticString.IsNullOrEmpty(distDef.Name))
                        {
                            desc = distDef.Name.ToString();
                            label = desc;
                            localized = LocalizationResolver.LocalizeConstructible(distDef.Name);
                        }
                    }
                    result.Add(new PropertyBreakdownLineDto
                    {
                        Label = string.IsNullOrWhiteSpace(localized) || localized == desc ? label : $"{localized} [{desc}]",
                        DescriptorName = desc,
                        SourceType = sourceType,
                        Gain = NativeValue.Number(mod.Gain),
                        GainRaw = NativeValue.Present(mod.Gain) ? (int?)mod.Gain.Raw : null,
                        GainExact = NativeValue.Exact(mod.Gain),
                        Operation = mod.Operation.ToString()
                    });
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal: never crash snapshot extraction if sandbox simulation is mutating
            }
            return result;
        }

        /// <summary>
        /// Reads active timed and permanent Statuses (e.g. Status_City_Defiant, Status_Settlement_Procession,
        /// Narrative Event city modifiers) from Sandbox.StatusManager for a player-owned SimulationEntity.
        /// </summary>
        public static List<ActiveStatusDto> ExtractActiveStatuses(ulong entityGuid)
        {
            var result = new List<ActiveStatusDto>();
            if (entityGuid == 0UL || SimEntityType == null || FiStatusManager == null || FiStatusCollectionIndex == null ||
                FiStatusCollectionAllocator == null || FiStatusCollectionStatuses == null || FiStatusCollectionCount == null ||
                PiPoolCapacity == null || PiPoolIndexer == null)
            {
                return result;
            }

            try
            {
                var entity = TryGetSimulationEntity(entityGuid);
                if (entity == null || !SimEntityType.IsInstanceOfType(entity)) return result;

                int colIdx = (int)FiStatusCollectionIndex.GetValue(entity);
                if (colIdx < 0) return result;

                var statusMgr = FiStatusManager.GetValue(null);
                if (statusMgr == null) return result;

                var allocator = FiStatusCollectionAllocator.GetValue(statusMgr);
                if (allocator == null) return result;

                int capacity = (int)PiPoolCapacity.GetValue(allocator);
                if (colIdx >= capacity) return result;

                var boxed = PiPoolIndexer.GetValue(allocator, new object[] { colIdx });
                if (boxed == null) return result;

                var statuses = FiStatusCollectionStatuses.GetValue(boxed) as StatusInfo[];
                int numStatuses = (int)FiStatusCollectionCount.GetValue(boxed);
                if (statuses == null || numStatuses <= 0)
                    return result;

                Amplitude.Framework.IDatabase<Amplitude.UI.UIMapper> uiMapperDb = null;
                Amplitude.Framework.IDatabase<StatusDefinition> statusDb = null;
                Amplitude.Framework.IDatabase<StatusCategory> statusCategoryDb = null;
                try { uiMapperDb = Amplitude.Framework.Databases.GetDatabase<Amplitude.UI.UIMapper>(false); } catch { CaptureDiagnostics.Unavailable(); }
                try { statusDb = Amplitude.Framework.Databases.GetDatabase<StatusDefinition>(false); } catch { CaptureDiagnostics.Unavailable(); }
                try { statusCategoryDb = Amplitude.Framework.Databases.GetDatabase<StatusCategory>(false); } catch { CaptureDiagnostics.Unavailable(); }

                int count = Math.Min(numStatuses, statuses.Length);
                for (int i = 0; i < count; i++)
                {
                    var st = statuses[i];
                    if (StaticString.IsNullOrEmpty(st.StatusDefinitionName)) continue;
                    if (IsStatusCategoryHidden(st.StatusCategoryDefinitionName, st.StatusDefinitionName, statusCategoryDb, statusDb))
                        continue;
                    string defName = st.StatusDefinitionName.ToString();
                    string loc = ResolveActiveStatusLocalizedName(st, defName, uiMapperDb, statusDb);
                    result.Add(new ActiveStatusDto
                    {
                        DefinitionName = defName,
                        LocalizedName = string.IsNullOrWhiteSpace(loc) ? defName : loc,
                        CategoryName = StaticString.IsNullOrEmpty(st.StatusCategoryDefinitionName)
                            ? string.Empty
                            : st.StatusCategoryDefinitionName.ToString(),
                        RemainingTurns = st.Duration,
                        InitialDuration = st.InitialDuration,
                        TurnWhenApplied = st.TurnWhenApplied,
                        State = st.State.ToString()
                    });
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal: never interrupt snapshot extraction
            }

            return result;
        }

        internal static bool IsStatusCategoryHidden(
            StaticString categoryName,
            StaticString statusDefName,
            Amplitude.Framework.IDatabase<StatusCategory> statusCategoryDb,
            Amplitude.Framework.IDatabase<StatusDefinition> statusDb)
        {
            if (statusCategoryDb == null)
                return true;

            if (!StaticString.IsNullOrEmpty(categoryName) &&
                statusCategoryDb.TryGetValue(categoryName, out StatusCategory category) &&
                category != null)
            {
                return category.Hidden;
            }

            if (statusDb != null && !StaticString.IsNullOrEmpty(statusDefName) &&
                statusDb.TryGetValue(statusDefName, out StatusDefinition statusDef) &&
                statusDef != null && !StaticString.IsNullOrEmpty(statusDef.Category.ElementName) &&
                statusCategoryDb.TryGetValue(statusDef.Category.ElementName, out StatusCategory defCategory) &&
                defCategory != null)
            {
                return defCategory.Hidden;
            }

            return true;
        }

        private static string TryResolveStatusUiMapperTitle(
            Amplitude.Framework.IDatabase<Amplitude.UI.UIMapper> uiMapperDb,
            StaticString key)
        {
            if (uiMapperDb == null || StaticString.IsNullOrEmpty(key)) return null;
            if (!uiMapperDb.TryGetValue(key, out Amplitude.UI.UIMapper mapper) || mapper == null ||
                string.IsNullOrEmpty(mapper.Title))
                return null;
            string resolved = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(mapper.Title);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();
            string fallback = LocalizationResolver.LocalizeKey(mapper.Title, string.Empty);
            if (!string.IsNullOrWhiteSpace(fallback) &&
                !fallback.StartsWith("%", StringComparison.Ordinal) &&
                !string.Equals(fallback, mapper.Title, StringComparison.Ordinal))
                return fallback.Trim();
            return null;
        }

        private static string ResolveActiveStatusLocalizedName(
            StatusInfo st,
            string defName,
            Amplitude.Framework.IDatabase<Amplitude.UI.UIMapper> uiMapperDb,
            Amplitude.Framework.IDatabase<StatusDefinition> statusDb)
        {
            // (1) UIMapper lookup by StatusCategoryDefinitionName (native StatusTooltipTarget path)
            string resolved = TryResolveStatusUiMapperTitle(uiMapperDb, st.StatusCategoryDefinitionName);
            // (2) Fallback UIMapper lookup by StatusDefinitionName
            if (resolved == null)
                resolved = TryResolveStatusUiMapperTitle(uiMapperDb, st.StatusDefinitionName);
            // (3) Fallback via StatusDefinition.Category / StatusDefinition.Descriptor
            if (resolved == null && statusDb != null &&
                statusDb.TryGetValue(st.StatusDefinitionName, out StatusDefinition statusDef) && statusDef != null)
            {
                if (!StaticString.IsNullOrEmpty(statusDef.Category.ElementName))
                    resolved = TryResolveStatusUiMapperTitle(uiMapperDb, statusDef.Category.ElementName);
                if (resolved == null && !StaticString.IsNullOrEmpty(statusDef.Descriptor.ElementName))
                    resolved = TryResolveStatusUiMapperTitle(uiMapperDb, statusDef.Descriptor.ElementName);
            }
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;
            string loc = LocalizationResolver.LocalizeKey(defName, defName);
            return string.IsNullOrWhiteSpace(loc) ? defName : loc;
        }

        public static bool TryCheckMergeCity(int empireIndex, ulong cityToMergeGuid, ulong targetCityGuid, out decimal? cost, out string failureFlags)
        {
            cost = null;
            failureFlags = "Unavailable";
            try
            {
                decimal? localCost = null;
                string localFlags = "Unavailable";
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var simEmp = TryGetSimMajorEmpire(empireIndex);
                    var deptInt = simEmp != null && FiDeptInterior != null ? FiDeptInterior.GetValue(simEmp) : null;
                    var cityToMerge = TryGetSimulationEntity(cityToMergeGuid);
                    var targetCity = TryGetSimulationEntity(targetCityGuid);
                    if (deptInt == null || cityToMerge == null || targetCity == null || MiCanCityBeMergedIntoCity == null)
                        return false;
                    if (SettlementSimType != null && (!SettlementSimType.IsInstanceOfType(cityToMerge) || !SettlementSimType.IsInstanceOfType(targetCity)))
                        return false;

                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(cityToMerge,simEmp) ||
                        !CompleteHumanStateExtractor.OwnsLiveSettlement(targetCity,simEmp))return false;
                    object[] args = { cityToMerge, targetCity, FixedPoint.MaxValue };
                    var flags = (SimFailureFlags)MiCanCityBeMergedIntoCity.Invoke(deptInt, args);
                    if (args[2] is FixedPoint value)localCost=NativeValue.ExactPrice(value);
                    localFlags = NativeFlags.Describe(flags);
                    return true;
                }, out bool ok) || !ok)
                    return false;
                cost = localCost;
                failureFlags = localFlags;
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        public static bool TryCheckBuyNeighbourTerritory(int empireIndex, int territoryIndex, ulong receivingSettlementGuid, out decimal? cost, out string failureFlags)
        {
            cost = null;
            failureFlags = "Unavailable";
            try
            {
                decimal? localCost = null;
                string localFlags = "Unavailable";
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var simEmp = TryGetSimMajorEmpire(empireIndex);
                    var terr = TryGetSimTerritory(territoryIndex);
                    var recv = TryGetSimulationEntity(receivingSettlementGuid);
                    if (simEmp == null || terr == null || recv == null || MiGetForeignTerritoryBuyoutFailures == null)
                        return false;
                    if (SettlementSimType != null && !SettlementSimType.IsInstanceOfType(recv))
                        return false;

                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(recv,simEmp))return false;
                    object[] args = { simEmp, terr, recv, FixedPoint.MaxValue };
                    var flags = (SimFailureFlags)MiGetForeignTerritoryBuyoutFailures.Invoke(null, args);
                    if (args[3] is FixedPoint value)localCost=NativeValue.ExactPrice(value);
                    localFlags = NativeFlags.Describe(flags);
                    return true;
                }, out bool ok) || !ok)
                    return false;
                cost = localCost;
                failureFlags = localFlags;
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        public static bool RequiresAnimationReceipt(int seat)
        {
            return seat >= 0 && Equals(AccessTools.Property(EmpireSimType,"IsControlledByHuman")
                ?.GetValue(TryGetSimMajorEmpire(seat),null),true);
        }

        /// <summary>
        /// Fallback accessor reading Sandbox.CompetitiveDeedsManager.CompetitiveDeedInfo when
        /// AISnapshots.Game.CompetitiveDeedInfo temporarily empties after a Competitive Deed completes.
        /// </summary>
        public static CompetitiveDeedInfo[] TryGetCompetitiveDeedInfos(out int length)
        {
            length = 0;
            if (FiCompetitiveDeedsMgr == null || FiCompetitiveDeedInfoArr == null || FiCompetitiveDeedInfoData == null)
                return null;
            try
            {
                var mgr = FiCompetitiveDeedsMgr.GetValue(null);
                if (mgr == null) return null;
                var arrWrap = FiCompetitiveDeedInfoArr.GetValue(mgr);
                if (arrWrap == null) return null;
                var data = FiCompetitiveDeedInfoData.GetValue(arrWrap) as CompetitiveDeedInfo[];
                if (data == null || data.Length == 0) return null;
                int len = PiCompetitiveDeedInfoLength != null ? (int)PiCompetitiveDeedInfoLength.GetValue(arrWrap) : data.Length;
                length = Math.Min(Math.Max(0, len), data.Length);
                return data;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return null;
            }
        }

        public static bool TryGetFarmerStealPopDiagnostics(int empireIndex,ulong settlementGuid,
            out string failureFlags,out int? cooldown,out decimal? influenceCost)
        {
            failureFlags=null; cooldown=null; influenceCost=null;
            try
            {
                if (settlementGuid==0 || MiGetStealPopFailures==null || FiSimStealPopCooldown==null || MiGetStealPopCost==null)return false;
                string localFlags=null;
                int? localCd=null;
                decimal? localCost=null;
                bool ok=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var me=TryGetSimMajorEmpire(empireIndex);
                    var city=TryGetSimulationEntity(settlementGuid);
                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(city,me) ||
                        !(MiGetStealPopFailures.Invoke(null,new[]{me,city}) is AffinityActionFailureFlags flags) ||
                        !(FiSimStealPopCooldown.GetValue(me) is int cd) ||
                        !(MiGetStealPopCost.Invoke(null,new[]{me}) is FixedPoint amount))return false;
                    localFlags=flags.ToString();
                    localCd=NativeValue.FiniteTurns(cd);
                    localCost=NativeValue.ExactPrice(amount);
                    return true;
                }, out bool ran) && ran;
                if (!ok)return false;
                failureFlags=localFlags;
                cooldown=localCd;
                influenceCost=localCost;
                return true;
            }
            catch (Exception) { failureFlags=null; cooldown=null; influenceCost=null; return false; }
        }

        public static bool TryGetMilitaristRaiseMilitiaDiagnostics(int empireIndex,ulong settlementGuid,
            out string failureFlags,out int? cooldown)
        {
            failureFlags=null; cooldown=null;
            try
            {
                if (settlementGuid==0 || MiGetRaiseReservistFailures==null || FiSimRaiseReservistCooldown==null)return false;
                string localFlags=null; int? localCd=null;
                bool Read()
                {
                    var me=TryGetSimMajorEmpire(empireIndex);
                    var city=TryGetSimulationEntity(settlementGuid);
                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(city,me) ||
                        !(MiGetRaiseReservistFailures.Invoke(null,new[]{me,city}) is AffinityActionFailureFlags flags) ||
                        !(FiSimRaiseReservistCooldown.GetValue(me) is int cd))return false;
                    localFlags=flags.ToString(); localCd=NativeValue.FiniteTurns(cd);
                    return true;
                }
                bool ok=SnapshotSyncHook.IsOffSyncFallbackCaptureActive ? Read()
                    : (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => Read(), out bool ran) && ran);
                if (!ok)return false;
                failureFlags=localFlags; cooldown=localCd;
                return true;
            }
            catch (Exception) { failureFlags=null; cooldown=null; return false; }
        }

        // This is also the guard for rejection diagnostics. Do not call the native
        // territory predicate until this seat's map and the live controller agree.
        internal static bool OwnExploredTerritory(int seat,int index)
        {
            object mutex=GetAiApiMutex();
            bool locked=false;
            try
            {
                if (seat<0 || seat>=sizeof(int)*8 || index<0 || mutex==null)return false;
                System.Threading.Monitor.TryEnter(mutex,0,ref locked);
                if (!locked || !ReferenceEquals(mutex,GetAiApiMutex()))return false;
                var game=Amplitude.Mercury.Interop.AI.Snapshots.Game;
                var world=Amplitude.Mercury.Interop.AI.Snapshots.World;
                if (game?.Empires==null || seat>=game.Empires.Length ||
                    !(game.Empires[seat] is Amplitude.Mercury.Interop.AI.Entities.MajorEmpire me) ||
                    me.EmpireIndex!=seat || unchecked((uint)me.EmpireBits)!=(1u<<seat) ||
                    world?.Territories==null || index>=world.Territories.Length)return false;
                var area=world.Territories[index];
                if (area==null || area.TerritoryIndex!=index || area.Settlement?.Empire?.EmpireIndex!=seat ||
                    !(game.ComputeTerritoryExploredPercentage(area,me.EmpireBits)>0f))return false;
                var live=FiWorld?.GetValue(null);
                if (live==null || !(CulturalTerritories?.GetValue(live) is ArrayWithFrame<TerritoryInfo> rows) ||
                    rows.Data==null || index>=rows.Length || index>=rows.Data.Length)return false;
                var row=rows.Data[index];
                return AffinityGuard.CurrentTerritory(seat,index,(int)area.TerritoryIndex,true,
                    area.Settlement.Empire.EmpireIndex,row.TerritoryIndex,row.Claimed,row.EmpireIndex) &&
                    row.SettlementGUID!=0 && row.SettlementGUID==(ulong)area.Settlement.SimulationEntityGUID;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            finally { if (locked) System.Threading.Monitor.Exit(mutex); }
        }

        internal static bool TryGetCulturalAffinityDiagnostics(int empireIndex,int territoryIndex,
            out string failureFlags,out int? cooldown,out decimal? moneyCost,
            EmpireCompleteHumanView view,out CulturalInfluencePreview estimate)
        {
            failureFlags=null; cooldown=null; moneyCost=null;estimate=null;
            CulturalInfluencePreview preview=null;
            try
            {
                if (!OwnExploredTerritory(empireIndex,territoryIndex) ||
                    MiGetCulturalAffInfos==null || MiGetCulturalAffTerrFailures==null)return false;
                string localFlags=null;
                int? localCd=null;
                decimal? localCost=null;
                bool ok=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var simEmp=TryGetSimMajorEmpire(empireIndex);
                    if (simEmp==null)return false;
                    object[] args={simEmp,null,null,null};
                    MiGetCulturalAffInfos.Invoke(null,args);
                    if (!(args[1] is AffinityActionFailureFlags empire) ||
                        !(MiGetCulturalAffTerrFailures.Invoke(null,new object[]{simEmp,territoryIndex})
                            is AffinityActionFailureFlags territory))return false;
                    if (AffinitySource.CulturalQuoteRead(empire))
                    {
                        if (args[2] is int clock)localCd=NativeValue.FiniteTurns(clock);
                        if (args[3] is FixedPoint cost)localCost=NativeValue.ExactPrice(cost);
                    }
                    localFlags=(empire|territory).ToString();
                    if(view!=null && localFlags=="None" && localCd==0 && localCost.HasValue)
                        preview=ReadCulturalPreview(view,empireIndex,territoryIndex,simEmp,localCost.Value);
                    return true;
                }, out bool ran) && ran;
                if (!ok)return false;
                failureFlags=localFlags;
                cooldown=localCd;
                moneyCost=localCost;
                estimate=preview;
                return true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        public static bool TryGetExpansionistAnnexDiagnostics(int empireIndex,ulong armyGuid,
            out string failureFlags,out int? cooldown)
        {
            failureFlags=null; cooldown=null;
            try
            {
                if (armyGuid==0 || ArmySimType==null || MiGetStealTerrFailures==null || FiSimStealTerrCooldown==null)return false;
                string localFlags=null; int? localCd=null;
                bool Read()
                {
                    var me=TryGetSimMajorEmpire(empireIndex);
                    var army=TryGetSimulationEntity(armyGuid);
                    if (me==null || !ArmySimType.IsInstanceOfType(army) ||
                        !(MiGetStealTerrFailures.Invoke(null,new object[]{me,army}) is AffinityActionFailureFlags flags) ||
                        !(FiSimStealTerrCooldown.GetValue(me) is int cd))return false;
                    localFlags=flags.ToString(); localCd=NativeValue.FiniteTurns(cd);
                    return true;
                }
                bool ok=SnapshotSyncHook.IsOffSyncFallbackCaptureActive ? Read()
                    : (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => Read(), out bool ran) && ran);
                if (!ok)return false;
                failureFlags=localFlags; cooldown=localCd;
                return true;
            }
            catch (Exception) { failureFlags=null; cooldown=null; return false; }
        }

        /// <summary>
        /// Verifies an army GUID is still live (allocated and non-empty) in Sandbox.SimulationEntityRepository,
        /// filtering out ghost destroyed LesserEmpire/Wildlife armies lingering in AISnapshots after InstantResolve.
        /// </summary>
        internal static List<object> ReadReferenceCollection(object col)
        {
            var items = new List<object>();
            if (col == null) return items;
            if (col is IList ilist)
            {
                for (int i = 0; i < ilist.Count; i++) items.Add(ilist[i]);
                return items;
            }
            var t = col.GetType();
            var countProp = t.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
            var itemProp = t.GetProperty("Item", BindingFlags.Public | BindingFlags.Instance);
            if (countProp != null && itemProp != null)
            {
                int count = (int)countProp.GetValue(col, null);
                for (int i = 0; i < count; i++) items.Add(itemProp.GetValue(col, new object[] { i }));
                return items;
            }
            if (col is IEnumerable enumerable)
            {
                foreach (var obj in enumerable) items.Add(obj);
            }
            return items;
        }

        public static bool IsArmyLiveInSandbox(ulong armyGuid)
        {
            if (armyGuid == 0UL) return false;
            try
            {
                var simObj = TryGetSimulationEntity(armyGuid);
                if (simObj == null) return false;
                if (ArmySimType == null || !ArmySimType.IsInstanceOfType(simObj) ||
                    (FiArmyPoolAllocIndex==null && PiArmyPoolAllocIndex==null) || FiUnitCollectionUnits==null)return false;
                if (FiArmyPoolAllocIndex != null && (int)FiArmyPoolAllocIndex.GetValue(simObj) < 0) return false;
                if (PiArmyPoolAllocIndex != null && (int)PiArmyPoolAllocIndex.GetValue(simObj) < 0) return false;
                if (FiUnitCollectionUnits != null && ReadReferenceCollection(FiUnitCollectionUnits.GetValue(simObj)).Count == 0)
                    return false;
                return true;
            }
            catch(Exception ex)
            {
                Plugin.Log?.LogWarning("[Army] unable to verify live membership: "+ex.GetType().Name);
                return false;
            }
        }

        /// <summary>v0.6.6: reads a FixedPoint from a raw FixedPoint or EditableProperty box (Value is a property, not a field).</summary>
        private static bool TryReadEditableFixedPoint(object boxed, out FixedPoint value)
        {
            value = FixedPoint.Zero;
            if (boxed is FixedPoint fp) { value = fp; return true; }
            if (boxed == null || PiEditablePropertyValue == null) return false;
            try
            {
                value = (FixedPoint)PiEditablePropertyValue.GetValue(boxed, null);
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        private static bool TryReadSimulationFixedPoint(object boxed, out FixedPoint value)
        {
            value = FixedPoint.Zero;
            if (boxed is FixedPoint fp) { value = fp; return true; }
            if (boxed == null) return false;
            try
            {
                var boxType = boxed.GetType();
                PropertyInfo valueProp = null;
                if (SimPropertyType != null && SimPropertyType.IsAssignableFrom(boxType))
                    valueProp = PiSimPropertyValue;
                else if (EditablePropertyType != null && EditablePropertyType.IsAssignableFrom(boxType))
                    valueProp = PiEditablePropertyValue;
                if (valueProp != null && valueProp.GetValue(boxed, null) is FixedPoint propVal)
                {
                    value = propVal;
                    return true;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return false;
        }

        private static decimal? TryReadMajorEmpireExactProperty(int viewerEmpireIndex, ulong expectedGuid, FieldInfo propertyField)
        {
            if (viewerEmpireIndex < 0 || expectedGuid == 0UL || propertyField == null || FiUnitGuid == null)
                return null;
            try
            {
                var simEmp = TryGetSimMajorEmpire(viewerEmpireIndex);
                if (simEmp == null) return null;
                if (!(FiUnitGuid.GetValue(simEmp) is SimulationEntityGUID actualGuid) || (ulong)actualGuid != expectedGuid)
                    return null;
                object rawProp = propertyField.GetValue(simEmp);
                if (!TryReadSimulationFixedPoint(rawProp, out FixedPoint fp))
                    return null;
                return NativeValue.ExactPrice(fp);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return null;
            }
        }

        public static decimal? TryReadMajorEmpireSumOfPopulationAndUnits(int viewerEmpireIndex, ulong expectedGuid) =>
            TryReadMajorEmpireExactProperty(viewerEmpireIndex, expectedGuid, FiMajorSumOfPopulationAndUnits);

        public static decimal? TryReadMajorEmpireSumOfUnits(int viewerEmpireIndex, ulong expectedGuid) =>
            TryReadMajorEmpireExactProperty(viewerEmpireIndex, expectedGuid, FiMajorSumOfUnits);
    }
}
