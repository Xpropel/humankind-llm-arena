using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B) read-only legality diagnostics on top of the L1 simulation.
    /// <para>
    /// Mirrors the engine's own order-validation preconditions for the viewer's OWN entities only:
    /// army upgrade (<c>DepartmentOfDefense.ValidateOrderUpgradeUnits</c>), settlement administration
    /// predicates (<c>DepartmentOfTheInterior.Can*</c>), available-construction buyout legality /
    /// cost (<c>Simulation.Settlement.AvailableConstructions</c> + <c>DepartmentOfTheTreasury</c>),
    /// and resource-deposit development (<c>ConstructibleHelper.IsValid</c> /
    /// <c>FillDistrictPlacementEvaluationFailureFlags</c> + <c>DepartmentOfResources</c>).
    /// </para>
    /// <para>
    /// All calls are read-only; every public entry point is fail-open (returns false / unknown
    /// defaults) and never throws into the extractor. Nothing here writes simulation state and no
    /// E0/cursor UI snapshot is touched. Types in <c>Amplitude.Mercury.Simulation.*</c> are internal
    /// to the game, so they are accessed through cached Harmony
    /// <see cref="AccessTools"/> reflection handles (same pattern as <see cref="SandboxAccess"/>).
    /// </para>
    /// </summary>
    internal static partial class SandboxLegalityAccess
    {
        // ------------------------------------------------------------------ type handles
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type ConstructibleHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type DeptInteriorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type DeptTreasuryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury");
        private static readonly Type DeptCultureType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");
        private static readonly Type DeptResourcesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
        private static readonly Type DeptDevelopmentType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
        private static readonly Type WorldSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type SimAvailableConstructionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AvailableConstruction");
        private static readonly Type SimEndGameControllerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.EndGameController");
        private static readonly Type SimEndGameConditionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.EndGameCondition");

        // ------------------------------------------------------------------ Sandbox / World handles
        private static readonly FieldInfo FiSandboxWorld = SandboxType != null ? AccessTools.Field(SandboxType, "World") : null;
        private static readonly FieldInfo FiSandboxEndGameController = SandboxType != null ? AccessTools.Field(SandboxType, "EndGameController") : null;

        private static readonly FieldInfo FiWorldExtractorDefinitionPerResourceType = (WorldSimType ?? FiSandboxWorld?.FieldType) != null
            ? AccessTools.Field(WorldSimType ?? FiSandboxWorld.FieldType, "ExtractorDefinitionPerResourceType")
            : null;

        // ------------------------------------------------------------------ empire -> department handles
        private static readonly FieldInfo FiEmpireDeptInterior = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "DepartmentOfTheInterior") : null;
        private static readonly FieldInfo FiEmpireDeptResources = EmpireSimType != null ? AccessTools.Field(EmpireSimType, "DepartmentOfResources") : null;
        private static readonly FieldInfo FiMajorDeptTreasury = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfTheTreasury") : null;
        private static readonly FieldInfo FiMajorDeptCulture = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfCulture") : null;
        private static readonly FieldInfo FiMajorDeptDevelopment = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfDevelopment") : null;

        // ------------------------------------------------------------------ settlement handles
        private static readonly FieldInfo FiAvailableBySpawn = SettlementSimType != null
            ? AccessTools.Field(SettlementSimType, "HasAvailableUnitPerSpawnType") : null;

        internal static bool[] TryReadOwnBuildSlots(ulong cityGuid, int viewer)
        {
            if (cityGuid == 0 || FiAvailableBySpawn == null) return null;
            try
            {
                var city = SandboxAccess.TryGetSimulationEntity(cityGuid);
                var owner = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(city, owner)) return null;
                var available = FiAvailableBySpawn.GetValue(city) as bool[];
                return available != null && CompleteHumanStateExtractor.OwnsLiveSettlement(city, owner)
                    ? (bool[])available.Clone() : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static readonly FieldInfo FiSettlementAvailableConstructions = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "AvailableConstructions") : null;
        private static readonly FieldInfo FiSettlementAvailableConstructionsCount = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "AvailableConstructionsCount") : null;
        private static readonly FieldInfo FiSettlementUnitSpawnPositions = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "UnitSpawnPositions") : null;
        private static readonly FieldInfo FiSettlementPopulationAssignmentPolicy = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "PopulationAssignmentPolicyDefinitionName") : null;
        private static readonly PropertyInfo PiSettlementPriorityOrderedWorkplaces = SettlementSimType != null ? AccessTools.Property(SettlementSimType, "PriorityOrderedWorkplaces") : null;

        // ------------------------------------------------------------------ L1 AvailableConstruction element handles
        private static readonly Type AcElementType = SimAvailableConstructionType ?? FiSettlementAvailableConstructions?.FieldType.GetElementType();
        private static readonly FieldInfo FiAcConstructibleDefinition = AcElementType != null ? AccessTools.Field(AcElementType, "ConstructibleDefinition") : null;
        private static readonly FieldInfo FiAcConstructibleDefinitionName = AcElementType != null ? AccessTools.Field(AcElementType, "ConstructibleDefinitionName") : null;
        private static readonly FieldInfo FiAcFailureFlags = AcElementType != null ? AccessTools.Field(AcElementType, "FailureFlags") : null;
        private static readonly FieldInfo FiAcTurns = AcElementType == null ? null : AccessTools.Field(AcElementType,"NumberOfProductionTurns");
        private static readonly FieldInfo FiAcProvider = AcElementType == null ? null : AccessTools.Field(AcElementType,"ProviderEmpireIndex");
        private static readonly FieldInfo FiAcPopBuyout = AcElementType == null ? null : AccessTools.Field(AcElementType,"BuyoutWithPopulationCost");
        private static readonly FieldInfo FiAcMoneyCompletionCost = AcElementType == null ? null : AccessTools.Field(AcElementType,"MoneyCompletionCost");
        private static readonly FieldInfo FiAcMoneyInstantCost = AcElementType != null ? AccessTools.Field(AcElementType, "MoneyInstantCost") : null;
        private static readonly FieldInfo FiAcInfluenceInstantCost = AcElementType != null ? AccessTools.Field(AcElementType, "InfluenceInstantCost") : null;
        private static readonly FieldInfo FiAcPopulationInstantCost = AcElementType != null ? AccessTools.Field(AcElementType, "PopulationInstantCost") : null;
        private static readonly FieldInfo FiAcBuyoutWithMoneyCost = AcElementType != null ? AccessTools.Field(AcElementType, "BuyoutWithMoneyCost") : null;
        private static readonly FieldInfo FiAcBuyoutWithInfluenceCost = AcElementType != null ? AccessTools.Field(AcElementType, "BuyoutWithInfluenceCost") : null;
        private static readonly FieldInfo FiAcCanAffordMoneyBoughtOut = AcElementType != null ? AccessTools.Field(AcElementType, "CanAffordMoneyBoughtOut") : null;
        private static readonly FieldInfo FiAcCanAffordInfluenceBoughtOut = AcElementType != null ? AccessTools.Field(AcElementType, "CanAffordInfluenceBoughtOut") : null;
        private static readonly FieldInfo FiAcCanAffordPopulationBoughtOut = AcElementType != null ? AccessTools.Field(AcElementType, "CanAffordPopulationBoughtOut") : null;
        private static readonly FieldInfo FiAcResourceAccessInfo = AcElementType != null ? AccessTools.Field(AcElementType, "ResourceAccessInfo") : null;

        private static readonly MethodInfo MiTreasuryCanAfford = DeptTreasuryType != null
            ? AccessTools.Method(DeptTreasuryType, "CanAfford", new[] { typeof(FixedPoint) })
            : null;

        // ------------------------------------------------------------------ available-construction legality handles
        private static readonly MethodInfo MiGetConstructibleInfluenceInstantCost = (DeptTreasuryType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptTreasuryType, "GetConstructibleInfluenceInstantCost", new[] { SettlementSimType, typeof(ConstructibleDefinition) })
            : null;
        private static readonly MethodInfo MiGetInfluenceBuyoutCost = (DeptTreasuryType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptTreasuryType, "GetInfluenceBuyoutCost", new[] { SettlementSimType, typeof(ConstructibleDefinition) })
            : null;
        private static readonly MethodInfo MiGetConstructibleMoneyInstantCost = (DeptTreasuryType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptTreasuryType, "GetConstructibleMoneyInstantCost", new[] { SettlementSimType, typeof(ConstructibleDefinition) })
            : null;
        private static readonly MethodInfo MiGetConstructiblePopulationCost = (DeptTreasuryType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptTreasuryType, "GetConstructiblePopulationCost", new[] { SettlementSimType, typeof(ConstructibleDefinition) })
            : null;
        private static readonly MethodInfo MiCanAffordPopulationCost = (DeptTreasuryType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptTreasuryType, "CanAffordPopulationCost", new[] { SettlementSimType, typeof(ConstructibleDefinition) })
            : null;
        private static readonly MethodInfo MiCanAffordWithInfluence = DeptCultureType != null
            ? AccessTools.Method(DeptCultureType, "CanAffordWithInfluence", new[] { typeof(FixedPoint) })
            : null;

        // ------------------------------------------------------------------ deposit / extractor handles
        private static readonly MethodInfo MiIsResourceExtractionUnlocked = DeptResourcesType != null
            ? AccessTools.Method(DeptResourcesType, "IsResourceExtractionUnlocked", new[] { typeof(ResourceType) })
            : null;
        private static readonly FieldInfo FiLuxuryExtractorExtensionName = DeptCultureType != null
            ? AccessTools.Field(DeptCultureType, "LuxuryExtractorExtensionName")
            : null;
        private static readonly MethodInfo MiConstructibleIsValid = (ConstructibleHelperType != null && SettlementSimType != null)
            ? AccessTools.Method(ConstructibleHelperType, "IsValid", new[] { typeof(ConstructibleDefinition), SettlementSimType, typeof(int) })
            : null;
        private static readonly MethodInfo MiFillDistrictPlacementFailureFlags = (ConstructibleHelperType != null)
            ? AccessTools.Method(ConstructibleHelperType, "FillDistrictPlacementEvaluationFailureFlags", new[]
            {
                typeof(int),
                typeof(ExtensionDistrictDefinition),
                typeof(int),
                typeof(SimEntityGUID),
                typeof(DistrictPlacementFailureFlags).MakeByRefType()
            })
            : null;

        // ------------------------------------------------------------------ settlement admin predicates
        private static readonly MethodInfo MiCanChangeCapital = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanChangeCapital", new[] { SettlementSimType })
            : null;
        private static readonly MethodInfo MiCanLiberateSettlement = (DeptInteriorType != null && EmpireSimType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanLiberateSettlement", new[] { EmpireSimType, SettlementSimType })
            : null;
        private static readonly MethodInfo MiCanStartProcession = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanStartProcessionOnSettlement", new[] { SettlementSimType })
            : null;
        private static readonly MethodInfo MiCanDoInquisition = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanSettlementDoInquisition", new[] { SettlementSimType })
            : null;
        private static readonly MethodInfo MiCanBanishPopulation = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanSettlementBanishPopulation", new[] { SettlementSimType })
            : null;
        private static readonly MethodInfo MiCanSacrificePopulation = (DeptInteriorType != null && SettlementSimType != null)
            ? AccessTools.Method(DeptInteriorType, "CanSettlementSacrificePopulation", new[] { SettlementSimType })
            : null;

        // ------------------------------------------------------------------ revolution state
        private static readonly FieldInfo FiRevolutionState = DeptDevelopmentType != null
            ? AccessTools.Field(DeptDevelopmentType, "revolutionState")
            : null;

        // ------------------------------------------------------------------ end-game controller handles
        private static readonly Type EndGameCtrlT = SimEndGameControllerType ?? FiSandboxEndGameController?.FieldType;
        private static readonly FieldInfo FiEndGameStatus = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "EndGameStatus") : null;
        private static readonly FieldInfo FiEndGameConditionType = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "EndGameConditionType") : null;
        private static readonly FieldInfo FiEndGameDefinition = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "EndGameDefinition") : null;
        private static readonly FieldInfo FiEndGameConditionActivation = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "EndGameConditionActivation") : null;
        private static readonly FieldInfo FiEndGameTurnLimit = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "TurnLimit") : null;
        private static readonly FieldInfo FiEndGameBlockContinue = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "BlockContinueGame") : null;
        private static readonly FieldInfo FiEndGameIsInPostEndGame = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "IsInPostEndGame") : null;
        private static readonly FieldInfo FiEndGameConditions = EndGameCtrlT != null ? AccessTools.Field(EndGameCtrlT, "endGameConditions") : null;
        private static readonly PropertyInfo PiSimConditionType = SimEndGameConditionType != null
            ? AccessTools.Property(SimEndGameConditionType, "EndGameConditionType")
            : null;

        private static int? TryResolveSimSpawnTile(object simSettlement, UnitSpawnType spawnType)
        {
            if (simSettlement == null || FiSettlementUnitSpawnPositions == null)
                return null;
            try
            {
                var positions = FiSettlementUnitSpawnPositions.GetValue(simSettlement) as Amplitude.Mercury.WorldPosition[];
                int idx = (int)spawnType;
                if (positions == null || idx < 0 || idx >= positions.Length)
                    return null;
                return positions[idx].IsWorldPositionValid() ? (int?)positions[idx].ToTileIndex() : null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static bool IsSaneCost(FixedPoint value) => NativeValue.Cost(value);

        private static int CatalogSize(object owner,Array storage)
        {
            if (storage==null || FiSettlementAvailableConstructionsCount==null)return 0;
            object n=FiSettlementAvailableConstructionsCount.GetValue(owner);
            return n is int size && size>=0 && size<=storage.Length ? size : 0;
        }

        private static bool IsSettlementInstance(object obj)
        {
            return obj != null && (SettlementSimType == null || SettlementSimType.IsInstanceOfType(obj));
        }

        /// <summary>Renders an engine flags enum without relying on a [Flags] attribute (same shape as the extractor helper).</summary>
        internal static string FormatEngineFlags(object flagsValue) => NativeFlags.Describe(flagsValue);

        // =========================================================================================
        // Settlement: population assignment policy, workplace priority, per-construction legality
        // =========================================================================================
        // Pure engine predicates only. Never dispatch an order to discover availability.
        internal static bool? ValidateOwnCityAction(int viewer, ulong id, string operation, string policy)
        {
            if (viewer < 0 || id == 0 || DeptInteriorType == null) return null;
            try
            {
                var owner = SandboxAccess.TryGetSimMajorEmpire(viewer);
                var city = SandboxAccess.TryGetSimulationEntity(id);
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(city, owner)) return null;
                var department = FiEmpireDeptInterior?.GetValue(owner);
                if (department == null) return null;
                object order;
                if (operation == "policy" && !string.IsNullOrEmpty(policy))
                    order = new OrderSetAssignmentPolicyDefinition { SettlementGUID = new SimEntityGUID(id),
                        PopulationAssignmentPolicyDefinitionName = new StaticString(policy) };
                else return null;
                var check = AccessTools.Method(DeptInteriorType, "Validate" + order.GetType().Name, new[] { order.GetType() });
                if (check?.Invoke(department, new[] { order }) is bool ok &&
                    CompleteHumanStateExtractor.OwnsLiveSettlement(city, owner)) return ok;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* No verified predicate for this city. */ }
            return null;
        }

        internal sealed class SettlementL1Facts
        {
            public bool Valid;
            public string PopulationAssignmentPolicyName = string.Empty;
            public int? QueuedPopulation;
            public int[] AssignmentWeights;
            public List<string> WorkplacePriorityOrder = new List<string>();
            public Dictionary<(string Name, int Provider), AvailableConstructionL1Facts> AvailableConstructions =
                new Dictionary<(string, int), AvailableConstructionL1Facts>();
        }

        internal sealed class AvailableConstructionL1Facts
        {
            public string FullFailureFlags = string.Empty;
            public int? NumberOfProductionTurns;
            public decimal? BuyoutPopulationExact;
            public CatalogBuyoutInputs BuyoutInputs;
            public CatalogBuyoutPrices UiBuyoutPrices;
            public decimal? OrderMoneyBuyoutExact;
            public decimal? OrderInfluenceBuyoutExact;
            public bool? Overbuildable;
            public bool? CanAffordInfluenceBuyout;
            public bool? CanAffordMoneyBuyout;
            public bool? CanAffordPopulationBuyout;
            public bool? CanAffordOrderPopulationBuyout;
            public decimal? InfluenceInstantCost;
            public decimal? InfluenceBuyoutCost;
            public decimal? InfluenceTotalCost;
            public decimal? MoneyInstantCost;
            public decimal? PopulationInstantCost;
            public List<ResourceRequirementDto> ResourceAccessInfos = new List<ResourceRequirementDto>();
        }

        /// <summary>
        /// Reads the viewer-owned L1 <c>Simulation.Settlement</c>: real assignment-policy name,
        /// priority-ordered workplaces and the per-available-construction legality surface
        /// (raw failure flags, exact Influence instant+buyout total, affordability, resource access).
        /// Own settlement only; never throws.
        /// </summary>
        public static SettlementL1Facts TryGetSettlementL1Facts(ulong settlementGuid, int empireIndex)
        {
            var facts = new SettlementL1Facts();
            if (settlementGuid == 0UL) return facts;
            try
            {
                var simSettlement = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                var simEmpire = SandboxAccess.TryGetSimMajorEmpire(empireIndex);
                if (!IsSettlementInstance(simSettlement) ||
                    !CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire)) return facts;

                facts.Valid = true;
                facts.QueuedPopulation = ReadSettlementQueuedPopulation(simSettlement);
                FixedPoint? simSettlementPop = ReadSettlementEditableFixedPoint(FiSettlementPopulation, simSettlement);

                if (FiSettlementPopulationAssignmentPolicy != null)
                {
                    object raw = FiSettlementPopulationAssignmentPolicy.GetValue(simSettlement);
                    if (raw is StaticString policy && !StaticString.IsNullOrEmpty(policy))
                        facts.PopulationAssignmentPolicyName = policy.ToString();
                }

                if (PiSettlementPriorityOrderedWorkplaces != null)
                {
                    object raw = PiSettlementPriorityOrderedWorkplaces.GetValue(simSettlement, null);
                    if (raw is Array arr)
                    {
                        for (int i = 0; i < arr.Length; i++)
                        {
                            object v = arr.GetValue(i);
                            if (v != null) facts.WorkplacePriorityOrder.Add(v.ToString());
                        }
                    }
                }

                facts.AssignmentWeights = ReadAssignmentWeights(simSettlement, simEmpire, facts);
                if (FiSettlementAvailableConstructions != null)
                {
                    var array = FiSettlementAvailableConstructions.GetValue(simSettlement) as Array;
                    if (array != null)
                    {
                        int count=CatalogSize(simSettlement,array);
                        var actions=ReadCityBuyoutActions(simSettlement,simEmpire);
                        var replaceableExtensionTiles=CollectReplaceableExtensionTiles(simSettlement);
                        for (int i = 0; i < count; i++)
                        {
                            object ac = array.GetValue(i);
                            if (ac == null) continue;
                            var def = FiAcConstructibleDefinition?.GetValue(ac) as ConstructibleDefinition;
                            string name = def != null
                                ? def.Name.ToString()
                                : (FiAcConstructibleDefinitionName?.GetValue(ac) is StaticString n ? n.ToString() : string.Empty);
                            if (string.IsNullOrEmpty(name) || !(FiAcProvider?.GetValue(ac) is int provider)) continue;
                            var key = (name, provider);
                            facts.AvailableConstructions[key] = facts.AvailableConstructions.ContainsKey(key) ? null :
                                BuildAvailableConstructionFacts(empireIndex, settlementGuid, ac, def, simSettlement, simEmpire, actions, simSettlementPop, replaceableExtensionTiles);
                        }
                    }
                }
            }
            catch
            {
                facts.Valid = false; facts.AssignmentWeights = null; facts.WorkplacePriorityOrder.Clear(); facts.AvailableConstructions.Clear(); CaptureDiagnostics.Unavailable(); // Fail-closed: discard partial L1 reads; caller falls back to AI-snapshot masked flags.
            }
            return facts;
        }

        private static AvailableConstructionL1Facts BuildAvailableConstructionFacts(
            int empireIndex,
            ulong settlementGuid,
            object ac,
            ConstructibleDefinition definition,
            object simSettlement,
            object simEmpire,
            CatalogBuyoutInputs actions,
            FixedPoint? simSettlementPop,
            List<int> replaceableExtensionTiles)
        {
            var facts = new AvailableConstructionL1Facts();
            if(definition!=null)
            {
                var industry=FiMajorIndustry?.GetValue(simEmpire);
                facts.UiBuyoutPrices = ReadCatalogPrices(ac);
                facts.Overbuildable = EvaluateHasValidOverbuildTile(simSettlement, definition, replaceableExtensionTiles);
                facts.BuyoutInputs=new CatalogBuyoutInputs
                {
                    SettlementStatus=actions.SettlementStatus,Captured=actions.Captured,
                    BuyConstructionWithInfluence=actions.BuyConstructionWithInfluence,
                    BuyoutWithMoney=actions.BuyoutWithMoney,BuyoutWithPopulation=actions.BuyoutWithPopulation,
                    BuyoutWithInfluence=actions.BuyoutWithInfluence,
                    MoneyActionEnabledByScenario=actions.MoneyActionEnabledByScenario,
                    MoneyActionRequiresUnlock=actions.MoneyActionRequiresUnlock,
                    MoneyActionUnlockVisible=actions.MoneyActionUnlockVisible,
                    InfluenceActionEnabledByScenario=actions.InfluenceActionEnabledByScenario,
                    InfluenceActionRequiresUnlock=actions.InfluenceActionRequiresUnlock,
                    InfluenceActionUnlockVisible=actions.InfluenceActionUnlockVisible,
                    PopulationActionEnabledByScenario=actions.PopulationActionEnabledByScenario,
                    PopulationActionRequiresUnlock=actions.PopulationActionRequiresUnlock,
                    PopulationActionUnlockVisible=actions.PopulationActionUnlockVisible,
                    DefinitionAllowsBuyout=definition.CanBeBoughtOut,
                    DefinitionAllowsPopulation=definition.CanBeBoughtOutWithPopulation,
                    MoneyOnly=DepositRead<bool>(OnlyMoney,industry,simSettlement,definition),
                    InfluenceOnly=DepositRead<bool>(OnlyInfluence,industry,simSettlement,definition)
                };
            }

            try
            {
                if (FiAcFailureFlags != null)
                {
                    object rawFlags = FiAcFailureFlags.GetValue(ac);
                    if (rawFlags is Amplitude.Mercury.Simulation.ConstructionFailureFlags cff &&
                        definition is UnitDefinition unitDef)
                    {
                        int? spawnTile = TryResolveSimSpawnTile(simSettlement, unitDef.SpawnType);
                        rawFlags = CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlagsByTile(
                            cff, definition, spawnTile.HasValue ? spawnTile.Value : -1, empireIndex);
                    }
                    facts.FullFailureFlags = FormatEngineFlags(rawFlags);
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal.
            }

            FixedPoint? popBuyoutFp = null;
            FixedPoint? popInstantFp = null;
            try
            {
                facts.NumberOfProductionTurns = FiAcTurns?.GetValue(ac) as int?;
                if (FiAcPopBuyout?.GetValue(ac) is FixedPoint popBuyout && NativeValue.Cost(popBuyout))
                {
                    popBuyoutFp = popBuyout;
                    facts.BuyoutPopulationExact = NativeValue.ExactPrice(popBuyout);
                }
                facts.CanAffordMoneyBuyout = FiAcCanAffordMoneyBoughtOut?.GetValue(ac) as bool?;
                facts.CanAffordInfluenceBuyout = FiAcCanAffordInfluenceBoughtOut?.GetValue(ac) as bool?;
                facts.CanAffordPopulationBuyout = FiAcCanAffordPopulationBoughtOut?.GetValue(ac) as bool?;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal.
            }

            try
            {
                if (FiAcMoneyInstantCost != null && FiAcMoneyInstantCost.GetValue(ac) is FixedPoint moneyInstant && NativeValue.Cost(moneyInstant))
                    facts.MoneyInstantCost = NativeValue.ExactPrice(moneyInstant);
                if (FiAcInfluenceInstantCost != null && FiAcInfluenceInstantCost.GetValue(ac) is FixedPoint influenceInstant && NativeValue.Cost(influenceInstant))
                    facts.InfluenceInstantCost = NativeValue.ExactPrice(influenceInstant);
                if (FiAcPopulationInstantCost != null && FiAcPopulationInstantCost.GetValue(ac) is FixedPoint populationInstant && NativeValue.Cost(populationInstant))
                {
                    popInstantFp = populationInstant;
                    facts.PopulationInstantCost = NativeValue.ExactPrice(populationInstant);
                }
                if (FiAcBuyoutWithInfluenceCost != null && FiAcBuyoutWithInfluenceCost.GetValue(ac) is FixedPoint influenceBuyout && NativeValue.Cost(influenceBuyout))
                    facts.InfluenceBuyoutCost = NativeValue.ExactPrice(influenceBuyout);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal.
            }

            try
            {
                if (FiAcResourceAccessInfo != null && FiAcResourceAccessInfo.GetValue(ac) is ResourceAccessInfo[] accesses)
                {
                    for (int i = 0; i < accesses.Length; i++)
                    {
                        facts.ResourceAccessInfos.Add(new ResourceRequirementDto
                        {
                            ResourceName = accesses[i].Resource.ToString(),
                            IsStrategic = CompleteHumanStateExtractor.TryResolveResourceIsStrategic(accesses[i].Resource),
                            ResourceDefinitionName = accesses[i].ResourceDefinitionName.ToString(),
                            MinimalLevelAccess = NativeValue.Price(accesses[i].MinimalLevelAccess),
                            OptimalLevelAccess = NativeValue.Price(accesses[i].OptimalLevelAccess)
                        });
                    }
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal.
            }

            // Exact engine costs / affordability from the owning departments (the engine validation
            // compares influenceInstant + influenceBuyout; using the raw Construction cost alone would
            // understate the requirement). Invoke mutating Treasury cost helpers strictly on Sandbox sync thread!
            try
            {
                if (definition != null && simSettlement != null && simEmpire != null)
                {
                    PopulateSettlementConstructibleCosts(
                        empireIndex, settlementGuid, definition, simSettlement, simEmpire,
                        facts, simSettlementPop, ref popInstantFp, popBuyoutFp,
                        out decimal? orderMoneyBuyoutExact, out decimal? orderInfluenceBuyoutExact);
                    if (orderMoneyBuyoutExact.HasValue) facts.OrderMoneyBuyoutExact = orderMoneyBuyoutExact;
                    if (orderInfluenceBuyoutExact.HasValue) facts.OrderInfluenceBuyoutExact = orderInfluenceBuyoutExact;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal: raw AvailableConstruction fields above remain the fallback.
            }
            if (!facts.CanAffordOrderPopulationBuyout.HasValue)
            {
                facts.CanAffordOrderPopulationBuyout = ComputeCanAffordOrderPopulationBuyout(
                    simSettlementPop, popInstantFp, popBuyoutFp);
            }

            return facts;
        }

        internal static string ReadRevolutionState(int viewer)
        {
            try
            {
                if (viewer < 0) return string.Empty;
                var dept = FiMajorDeptDevelopment?.GetValue(SandboxAccess.TryGetSimMajorEmpire(viewer));
                if (dept != null && FiRevolutionState?.GetValue(dept) is RevolutionState state &&
                    Enum.IsDefined(typeof(RevolutionState), state)) return state.ToString();
            }
            catch { CaptureDiagnostics.Unavailable(); /* The older binary UI flag alone cannot distinguish None from PostRevolution. */ }
            return string.Empty;
        }

        // =========================================================================================
        // Settlement admin predicates (city_admin ops without an AI SettlementActionInfo mirror)
        // =========================================================================================
        internal sealed class SettlementActionLegality
        {
            public bool Available;
            public string FailureFlags = string.Empty;
        }

        /// <summary>
        /// Evaluates the engine's own settlement-administration predicate for one op of the viewer's
        /// own settlement: legitimize/liberate/change_capital/procession/inquisition/banish/sacrifice.
        /// Returns false when the L1 predicate is unavailable (caller must not fabricate flags).
        /// </summary>
        public static bool TryGetSettlementAdminLegality(int empireIndex, ulong settlementGuid, string operation, out SettlementActionLegality legality)
        {
            legality = new SettlementActionLegality();
            if (string.IsNullOrEmpty(operation) || settlementGuid == 0UL) return false;
            try
            {
                var simSettlement = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                if (!IsSettlementInstance(simSettlement)) return false;
                var simEmpire = SandboxAccess.TryGetSimMajorEmpire(empireIndex);
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire)) return false;
                var interior = FiEmpireDeptInterior?.GetValue(simEmpire);
                if (interior == null) return false;

                MethodInfo method;
                object[] args;
                switch (operation)
                {
                    case "liberate":
                        method = MiCanLiberateSettlement; args = new[] { simEmpire, simSettlement }; break;
                    case "change_capital":
                        method = MiCanChangeCapital; args = new[] { simSettlement }; break;
                    case "procession":
                        method = MiCanStartProcession; args = new[] { simSettlement }; break;
                    case "inquisition":
                        method = MiCanDoInquisition; args = new[] { simSettlement }; break;
                    case "banish":
                        method = MiCanBanishPopulation; args = new[] { simSettlement }; break;
                    case "sacrifice":
                        method = MiCanSacrificePopulation; args = new[] { simSettlement }; break;
                    default:
                        return false;
                }
                if (method == null) return false;

                object raw = method.Invoke(interior, args);
                if (raw == null || !CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire)) return false;
                var flags = (SimFailureFlags)raw;
                legality.FailureFlags = FormatEngineFlags(flags);
                legality.Available = flags == SimFailureFlags.None;
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        // =========================================================================================
        // Resource deposit / extractor definitions
        // =========================================================================================
        /// <summary>
        /// Authoritative extractor definition name for a resource: L1
        /// <c>World.ExtractorDefinitionPerResourceType[resource]</c>, with the engine's own
        /// <c>DepartmentOfCulture.LuxuryExtractorExtensionName</c> fallback for luxury deposits.
        /// Never guesses from the resource name.
        /// </summary>
        public static bool TryGetExtractorDefinitionName(ResourceType resource, bool isLuxury, out string extractorDefinitionName)
        {
            extractorDefinitionName = string.Empty;
            try
            {
                if (FiSandboxWorld != null && FiWorldExtractorDefinitionPerResourceType != null)
                {
                    object world = FiSandboxWorld.GetValue(null);
                    if (world != null)
                    {
                        var table = FiWorldExtractorDefinitionPerResourceType.GetValue(world) as Array;
                        int index = (int)resource;
                        if (table != null && index >= 0 && index < table.Length)
                        {
                            if (table.GetValue(index) is ExtensionDistrictDefinition definition
                                && !StaticString.IsNullOrEmpty(definition.Name))
                            {
                                extractorDefinitionName = definition.Name.ToString();
                                return true;
                            }
                        }
                    }
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fall through to the luxury constant.
            }

            if (isLuxury && FiLuxuryExtractorExtensionName != null)
            {
                try
                {
                    object raw = FiLuxuryExtractorExtensionName.GetValue(null);
                    if (raw is StaticString name && !StaticString.IsNullOrEmpty(name))
                    {
                        extractorDefinitionName = name.ToString();
                        return !string.IsNullOrEmpty(extractorDefinitionName);
                    }
                }
                catch
                {
                    CaptureDiagnostics.Unavailable(); // Non-fatal.
                }
            }
            return false;
        }

        /// <summary>L1 <c>DepartmentOfResources.IsResourceExtractionUnlocked</c> for the viewer empire.</summary>
        public static bool TryGetResourceExtractionUnlocked(int empireIndex, ResourceType resource, out bool unlocked)
        {
            unlocked = false;
            try
            {
                var simEmpire = SandboxAccess.TryGetSimMajorEmpire(empireIndex);
                var resources = FiEmpireDeptResources?.GetValue(simEmpire);
                if (resources == null || MiIsResourceExtractionUnlocked == null) return false;
                object raw = MiIsResourceExtractionUnlocked.Invoke(resources, new object[] { resource });
                if (raw is bool value)
                {
                    unlocked = value;
                    return true;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal.
            }
            return false;
        }

        private static readonly FieldInfo FiMajorIndustry=MajorEmpireSimType==null?null:
            AccessTools.Field(MajorEmpireSimType,"DepartmentOfIndustry");
        private static readonly MethodInfo OnlyMoney=FiMajorIndustry==null || SettlementSimType==null?null:
            AccessTools.Method(FiMajorIndustry.FieldType,"IsConstructibleBuyoutMoneyOnly",new[]{SettlementSimType,typeof(ConstructibleDefinition)});
        private static readonly MethodInfo OnlyInfluence=FiMajorIndustry==null || SettlementSimType==null?null:
            AccessTools.Method(FiMajorIndustry.FieldType,"IsConstructibleBuyoutInfluenceOnly",new[]{SettlementSimType,typeof(ConstructibleDefinition)});
        private static readonly MethodInfo MiDepositPurchase=FiMajorIndustry==null?null:
            AccessTools.Method(FiMajorIndustry.FieldType,"ValidateOrderBuyoutAvailableConstruction",
                new[]{typeof(OrderBuyoutAvailableConstruction)});
        private static readonly MethodInfo MiDepositPopulation=FiMajorIndustry==null?null:
            AccessTools.Method(FiMajorIndustry.FieldType,"ValidateOrderBuyoutAvailableConstructionWithPopulation",
                new[]{typeof(OrderBuyoutAvailableConstructionWithPopulation)});
        private static readonly MethodInfo MiDepositMoneyBuyout=DeptTreasuryType==null || SettlementSimType==null?null:
            AccessTools.Method(DeptTreasuryType,"GetBuyoutCost",new[]{SettlementSimType,typeof(ConstructibleDefinition)});

        // Each read is independent. A missing member or unavailable measurement must not turn
        // an unobserved condition into either "allowed" or "blocked".
        private static T? DepositRead<T>(MethodInfo method,object instance,params object[] arguments) where T : struct
        {
            try
            {
                if (method==null || !method.IsStatic && instance==null)return null;
                return method.Invoke(instance,arguments) is T value?value:(T?)null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static void ReadDepositPurchases(int viewer,ulong city,DepositDevelopmentOptionDto row,
            int? provider,out bool conflict)
        {
            try { ReadDepositPurchaseDetails(viewer,city,row,provider,out conflict); }
            catch (Exception)
            {
                // A failed binding affects only this deposit. Do not complete a
                // partial catalog join with a quote from another provider.
                conflict=true;
                CaptureDiagnostics.Unavailable();
            }
        }

        private static void ReadDepositPurchaseDetails(int viewer,ulong city,DepositDevelopmentOptionDto row,
            int? provider,out bool conflict)
        {
            conflict=false;
            if (row==null || string.IsNullOrWhiteSpace(row.ExtractorDefinitionName))return;
            var owner=SandboxAccess.TryGetSimMajorEmpire(viewer);
            var settlement=SandboxAccess.TryGetSimulationEntity(city);
            int tile=row.TileIndex;
            if (!CompleteHumanStateExtractor.OwnsLiveSettlement(settlement,owner) ||
                !CompleteHumanStateExtractor.IsVisibleCityPlacement(Amplitude.Mercury.Interop.AI.Snapshots.Game,
                    Amplitude.Mercury.Interop.AI.Snapshots.World,viewer,city,tile,out var territory) ||
                territory!=row.TerritoryIndex)return;
            var name=new StaticString(row.ExtractorDefinitionName);
            var guid=new SimEntityGUID(city);
            var position=new Amplitude.Mercury.WorldPosition(tile);
            var industry=FiMajorIndustry?.GetValue(owner);
            bool onSandboxSync=MetaEraL1Facts.IsOnSandboxSyncThreadSafe();
            // Both validators invoke mutating Treasury/ConstructibleHelper scratch buffers; Sandbox sync thread only.
            bool? Validate(OrderBuyoutAvailableConstruction.CurrencyTypes currency)=>
                onSandboxSync ? DepositRead<bool>(MiDepositPurchase,industry,new OrderBuyoutAvailableConstruction
                {
                    SettlementGUID=guid,ConstructibleName=name,WorldPosition=position,CurrencyType=currency
                }) : (bool?)null;
            row.CanBuyWithMoney=Validate(OrderBuyoutAvailableConstruction.CurrencyTypes.Money);
            row.CanBuyWithInfluence=Validate(OrderBuyoutAvailableConstruction.CurrencyTypes.Influence);
            row.CanBuyWithPopulation=onSandboxSync ? DepositRead<bool>(MiDepositPopulation,industry,
                new OrderBuyoutAvailableConstructionWithPopulation
                {
                    SettlementGUID=guid,ConstructibleName=name,WorldPosition=position
                }) : (bool?)null;

            if (!(FiSettlementAvailableConstructions?.GetValue(settlement) is Array catalog))return;
            if (!(FiSettlementAvailableConstructionsCount?.GetValue(settlement) is int count) ||
                count < 0 || count > catalog.Length) return;
            ExtensionDistrictDefinition definition=null;
            object matched=null;
            int matches=0;
            int? source=null;
            for (int i=0;i<count;i++)
            {
                var item=catalog.GetValue(i);
                if (item==null || !(FiAcConstructibleDefinition?.GetValue(item) is ExtensionDistrictDefinition d) ||
                    d.Name!=name) continue;
                definition=d;
                matched=item;
                matches++;
                source=FiAcProvider?.GetValue(item) as int?;
            }
            row.SimulationCatalogMatchCount=matches;
            // These order validators above are independent of our catalog join.
            // Never attach the first provider's price or placement to another row.
            conflict=matches>1 || row.CatalogMatchCount>1 ||
                (matches==1 && provider.HasValue && provider!=source);
            if (conflict || definition==null)return;
            if (onSandboxSync)
            {
                row.IsPlacementValid=DepositRead<bool>(MiConstructibleIsValid,null,definition,settlement,tile);
                if (MiFillDistrictPlacementFailureFlags!=null)
                {
                    object[] args={tile,definition,viewer,guid,null};
                    try
                    {
                        MiFillDistrictPlacementFailureFlags.Invoke(null,args);
                        if (args[4]!=null)
                        {
                            row.PlacementFailureFlags=NativeFlags.Describe(args[4]);
                            row.PlacementMask=NativeFlags.Read(args[4]);
                        }
                    }
                    catch (Exception) { CaptureDiagnostics.Unavailable(); }
                }
            }
            var treasury=FiMajorDeptTreasury?.GetValue(owner);
            var culture=FiMajorDeptCulture?.GetValue(owner);
            FixedPoint? Price(MethodInfo method)
            {
                if (!onSandboxSync) return null;
                var value=DepositRead<FixedPoint>(method,treasury,settlement,definition);
                return value.HasValue && NativeValue.Cost(value.Value)?value:null;
            }
            var i1=Price(MiGetConstructibleInfluenceInstantCost);
            var i2=Price(MiGetInfluenceBuyoutCost);
            if (i1.HasValue)row.InfluenceInstantCost=(float)i1.Value;
            if (i2.HasValue)row.InfluenceBuyoutCost=(float)i2.Value;
            if (i1.HasValue && i2.HasValue && NativeValue.TryTotal(i1.Value,i2.Value,out var it))
            {
                row.InfluenceTotalCost=(float)it;
                row.InfluenceTotalExact=NativeValue.ExactPrice(it);
                row.CanAffordInfluence=DepositRead<bool>(MiCanAffordWithInfluence,culture,it);
            }
            var m1=Price(MiGetConstructibleMoneyInstantCost);
            var m2=Price(MiDepositMoneyBuyout);
            if (m1.HasValue)
            {
                row.MoneyInstantCost=(float)m1.Value;
                row.CanAffordMoneyInstant=DepositRead<bool>(MiTreasuryCanAfford,treasury,m1.Value);
            }
            if (m2.HasValue)row.MoneyBuyoutCost=(float)m2.Value;
            if (m1.HasValue && m2.HasValue && NativeValue.TryTotal(m1.Value,m2.Value,out var mt))
            {
                row.MoneyTotalCost=(float)mt;
                row.MoneyTotalExact=NativeValue.ExactPrice(mt);
                row.CanAffordMoney=DepositRead<bool>(MiTreasuryCanAfford,treasury,mt);
            }
            if(FiAcPopulationInstantCost?.GetValue(matched) is FixedPoint upfront)
                row.PopulationInstantCost=NativeValue.Price(upfront);
            // PopulationInstantCost and CanAffordPopulationCost cover the
            // initial construction charge, not the population buyout.
            if (definition.CanBeBoughtOutWithPopulation && FiAcPopBuyout?.GetValue(matched) is FixedPoint cost)
            {
                row.PopulationCost=NativeValue.Price(cost);
                row.CanAffordPopulation=FiAcCanAffordPopulationBoughtOut?.GetValue(matched) as bool?;
            }
        }

        // =========================================================================================
        // End-game controller (read-only; never calls CheckEndConditions/IsValid/TryNotify)
        // =========================================================================================
        internal sealed class EndGameConditionRuleFacts
        {
            public EndGameConditionType Type = EndGameConditionType.None;
            public bool TypeKnown;
            public bool Hidden;
            public bool? Enabled;
            public Amplitude.Mercury.Data.Simulation.EndGameCondition DefinitionData;
        }

        internal sealed class EndGameControllerFacts
        {
            public bool Available;
            public string DefinitionName = string.Empty;
            public bool? IsEndless;
            public EndGameStatus? Status;
            public EndGameConditionType? TriggeredType;
            public int? TurnLimit;
            public bool? BlockContinueGame;
            public bool? IsInPostEndGame;
            public List<EndGameConditionRuleFacts> Conditions = new List<EndGameConditionRuleFacts>();
        }

        /// <summary>
        /// Read-only snapshot of <c>Sandbox.EndGameController</c>: configured definition / activation
        /// switches / runtime status. Strictly field reads 閳?the engine's trigger and validity methods
        /// are never invoked.
        /// </summary>
        public static EndGameControllerFacts TryGetEndGameControllerFacts()
        {
            var facts = new EndGameControllerFacts();
            try
            {
                if (FiSandboxEndGameController == null) return facts;
                object controller = FiSandboxEndGameController.GetValue(null);
                if (controller == null) return facts;

                Amplitude.Mercury.Data.Simulation.EndGameDefinition definition = null;
                if (FiEndGameDefinition != null)
                    definition = FiEndGameDefinition.GetValue(controller) as Amplitude.Mercury.Data.Simulation.EndGameDefinition;
                if (definition != null)
                {
                    facts.DefinitionName = definition.Name != null ? definition.Name.ToString() : string.Empty;
                    facts.IsEndless = definition.IsEndless;
                }

                if (FiEndGameStatus != null && FiEndGameStatus.GetValue(controller) is EndGameStatus status)
                    facts.Status = status;
                if (FiEndGameConditionType != null && FiEndGameConditionType.GetValue(controller) is EndGameConditionType triggered)
                    facts.TriggeredType = triggered;
                if (FiEndGameTurnLimit != null && FiEndGameTurnLimit.GetValue(controller) is int turnLimit)
                    facts.TurnLimit = turnLimit > 0 && turnLimit < int.MaxValue ? (int?)turnLimit : null;
                if (FiEndGameBlockContinue != null && FiEndGameBlockContinue.GetValue(controller) is bool blockContinue)
                    facts.BlockContinueGame = blockContinue;
                if (FiEndGameIsInPostEndGame != null && FiEndGameIsInPostEndGame.GetValue(controller) is bool postEndGame)
                    facts.IsInPostEndGame = postEndGame;
                // EndGameSnapshot.Synchronize copies EndGameConditionType. The pending
                // end-of-turn field is not the public trigger and must never replace it.

                bool[] activation = null;
                if (FiEndGameConditionActivation != null)
                    activation = FiEndGameConditionActivation.GetValue(controller) as bool[];

                var conditions = FiEndGameConditions?.GetValue(controller) as Array;
                if (conditions != null)
                {
                    for (int i = 0; i < conditions.Length; i++)
                    {
                        var rule = new EndGameConditionRuleFacts();
                        if (activation != null && i < activation.Length) rule.Enabled = activation[i];

                        object condition = conditions.GetValue(i);
                        if (condition != null && PiSimConditionType != null)
                        {
                            try
                            {
                                object raw = PiSimConditionType.GetValue(condition, null);
                                if (raw is EndGameConditionType type)
                                {
                                    rule.Type = type;
                                    rule.TypeKnown = true;
                                }
                            }
                            catch
                            {
                                CaptureDiagnostics.Unavailable(); // Non-fatal: type falls back to the definition data class.
                            }
                        }

                        if (definition?.EndGameConditions != null && i < definition.EndGameConditions.Length)
                        {
                            var data = definition.EndGameConditions[i];
                            rule.DefinitionData = data;
                            if (data != null) rule.Hidden = data.Hidden;
                        }

                        facts.Conditions.Add(rule);
                    }
                }
                facts.Available=facts.Status.HasValue && facts.TriggeredType.HasValue;
            }
            catch (Exception)
            {
                return new EndGameControllerFacts();
            }
            return facts;
        }

        // =========================================================================================
    }
}
