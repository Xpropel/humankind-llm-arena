using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B): cached, read-only reflection access to the HUMANKIND L1 wonder / empire-wide-construction
    /// state. All game types below (<c>Simulation.ArtificialWonder</c>, <c>Simulation.ArtificialWonderManager</c>,
    /// <c>Simulation.World</c>, <c>Simulation.EmpireWideConstruction</c>) are non-public in the game assemblies,
    /// therefore every read goes through <c>object</c> + cached <see cref="FieldInfo"/>/<see cref="MethodInfo"/>
    /// (same pattern as <see cref="SandboxAccess"/>). Everything is fail-open: an unreadable member returns
    /// false/unknown so the extractor can fall back instead of fabricating values.
    ///
    /// Sources (all viewer-local L1, reached inside the existing AI-sync safe boundary):
    ///  - <c>Sandbox.ArtificialWonderManager.ArtificialWonders</c> (ArrayWithFrame&lt;Simulation.ArtificialWonder&gt;)
    ///  - <c>ArtificialWonderManager.CanClaimArtificialWonder / CanUnclaimArtificialWonder / CanClaimAnyArtificialWonder</c>
    ///  - <c>ArtificialWonderManager.CanEmpireBuildArtificialWonder</c> (already-claimed placement predicate)
    ///  - <c>Sandbox.World.EmpireWideConstructions</c> (PoolAllocator&lt;Simulation.EmpireWideConstruction&gt;)
    ///  - <c>Sandbox.Empires[i].DepartmentOfIndustry.GetEmpireWideConstructionProductionCost(def)</c>
    ///  - <c>MajorEmpire.WonderCulturalThreshold.Value</c> (same value the AI snapshot exposes as WonderInfluenceThreshold)
    /// </summary>
    internal static partial class SandboxWondersL1Access
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type WonderManagerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArtificialWonderManager");
        private static readonly Type WorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type DepartmentOfIndustryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfIndustry");

        private static readonly FieldInfo FiWonderManager = SafeField(SandboxType, "ArtificialWonderManager");
        private static readonly FieldInfo FiWorld = SafeField(SandboxType, "World");
        private static readonly FieldInfo FiEmpires = SafeField(SandboxType, "Empires");
        private static readonly FieldInfo FiMajorEmpires = SafeField(SandboxType, "MajorEmpires");
        private static readonly FieldInfo FiManagerWonders = SafeField(WonderManagerType, "ArtificialWonders");
        private static readonly FieldInfo FiWonderIndexByName = SafeField(WonderManagerType, "ArtificialWonderIndexPerName");
        private static readonly FieldInfo FiWorldEwcPool = SafeField(WorldType, "EmpireWideConstructions");
        private static readonly FieldInfo FiEmpireDeptIndustry = SafeField(EmpireSimType, "DepartmentOfIndustry");
        private static readonly FieldInfo FiMajorWonderThreshold = SafeField(MajorEmpireSimType, "WonderCulturalThreshold");

        private static readonly MethodInfo MiCanClaimWonder = FindMethod(WonderManagerType, "CanClaimArtificialWonder",
            ps => ps.Length == 3 && ps[1].ParameterType == typeof(int) && ps[2].ParameterType.IsByRef);
        private static readonly MethodInfo MiCanUnclaimWonder = FindMethod(WonderManagerType, "CanUnclaimArtificialWonder",
            ps => ps.Length == 3 && ps[1].ParameterType == typeof(int) && ps[2].ParameterType.IsByRef);
        private static readonly MethodInfo MiCanClaimAnyWonder = FindMethod(WonderManagerType, "CanClaimAnyArtificialWonder",
            ps => ps.Length == 2 && ps[1].ParameterType.IsByRef);
        private static readonly MethodInfo MiCanBuildWonder = FindMethod(WonderManagerType, "CanEmpireBuildArtificialWonder",
            ps => ps.Length == 2 && ps[1].ParameterType == typeof(int));
        private static readonly MethodInfo MiGetEwcProductionCost = FindMethod(DepartmentOfIndustryType, "GetEmpireWideConstructionProductionCost",
            ps => ps.Length == 1 && ps[0].ParameterType == typeof(EmpireWideConstructionDefinition));

        private static readonly MethodInfo NativeProjectGain = FindMethod(
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.EmpireWideConstructionAncillary"),
            "GetProductionGainPerTurnFor", ps => ps.Length == 1 && ps[0].ParameterType.IsByRef &&
                ps[0].ParameterType.GetElementType()?.FullName == "Amplitude.Mercury.Simulation.EmpireWideConstruction");

        internal struct OwnEwcProgressL1
        {
            public decimal? ProductionInvestedRatio;
            public float? InvestedPercent;
            public decimal? ProductionGainRatio;
            public decimal? ProductionGainPerTurnExact;
            public int? RawProductionTimer;
            public int? RemainingTurns;
        }

        private static bool TryReadOwnProjectGainRaw(
            int viewer, int slot, string definitionName, List<ulong> participations, out FixedPoint gain)
        {
            gain = default(FixedPoint);
            if (NativeProjectGain == null || !NativeProjectGain.IsStatic || viewer < 0 || slot < 0 ||
                string.IsNullOrEmpty(definitionName) || participations == null ||
                !_ewcFieldsResolved || _fiEwcEmpire == null || _fiEwcDefinition == null || _fiEwcPoolIndex == null)
                return false;
            try
            {
                var owner = SandboxAccess.TryGetSimMajorEmpire(viewer);
                bool SameRow(object entry)
                {
                    if (entry == null || ReadInt(_fiEwcPoolIndex, entry, -1) != slot || ReadInt(_fiEwcEmpire, entry, -1) != viewer ||
                        !(_fiEwcDefinition.GetValue(entry) is EmpireWideConstructionDefinition def) ||
                        def.Name.ToString() != definitionName ||
                        !(_fiEwcParticipations?.GetValue(entry) is List<ulong> ids) ||
                        ids.Count != participations.Count) return false;
                    for (int j = 0; j < ids.Count; j++)
                        if (ids[j] == 0 || ids[j] != participations[j] ||
                            !CompleteHumanStateExtractor.OwnsLiveSettlement(SandboxAccess.TryGetSimulationEntity(ids[j]), owner)) return false;
                    return true;
                }
                if (owner == null || !TryGetEwcContainer(out var rows) || slot >= rows.Length) return false;
                object native = rows.GetValue(slot);
                if (!SameRow(native) || !(NativeProjectGain.Invoke(null, new[] { native }) is FixedPoint nativeGain)) return false;
                if (!ReferenceEquals(owner, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !TryGetEwcContainer(out var current) || !ReferenceEquals(current, rows) || !SameRow(current.GetValue(slot))) return false;
                gain = nativeGain;
                return true;
            }
            catch (Exception) { SocietyRead.Unavailable(); return false; }
        }

        internal static decimal? ReadOwnProjectGain(int viewer, EmpireWideConstructionDto row)
        {
            if (row == null || row.EmpireIndex != viewer || row.VisibleSiteOnly != false ||
                row.ParticipantsObserved != true) return null;
            return TryReadOwnProjectGainRaw(viewer, row.PoolAllocationIndex, row.DefinitionName,
                row.ParticipatingSettlementGuids, out FixedPoint gain)
                ? NativeValue.Exact(gain) : null;
        }

        /// <summary>
        /// Exact FixedPoint port of <c>GameSnapshot.SynchronizeEmpireWideConstruction</c> (IL_018E..IL_0251)
        /// for the viewer's own construction row.
        /// </summary>
        internal static bool TryComputeOwnEwcProgress(
            bool hasRawCost, FixedPoint cost,
            bool hasRawInvested, FixedPoint invested,
            int statusRaw,
            FixedPoint? productionGain,
            out OwnEwcProgressL1 progress)
        {
            progress = default(OwnEwcProgressL1);
            if (!hasRawCost || !NativeValue.Present(cost)) return false;

            if (cost > FixedPoint.Zero)
            {
                if (!hasRawInvested || !NativeValue.Cost(invested)) return false;
                FixedPoint investedRatio = invested / cost;
                progress.ProductionInvestedRatio = NativeValue.ExactPrice(investedRatio);
                progress.InvestedPercent = (float?)progress.ProductionInvestedRatio;

                if (statusRaw == (int)EmpireWideConstructionStatuses.InConstruction)
                {
                    if (productionGain.HasValue && NativeValue.Present(productionGain.Value))
                    {
                        FixedPoint gain = productionGain.Value;
                        progress.ProductionGainPerTurnExact = NativeValue.Exact(gain);
                        progress.ProductionGainRatio = NativeValue.Exact(gain / cost);
                        int rawTimer = gain > FixedPoint.Zero
                            ? (int)FixedPoint.Ceiling((cost - invested) / gain)
                            : int.MaxValue;
                        progress.RawProductionTimer = rawTimer;
                        progress.RemainingTurns = NativeValue.FiniteTurns(rawTimer);
                    }
                }
                else if (statusRaw == (int)EmpireWideConstructionStatuses.Freezed)
                {
                    progress.ProductionGainRatio = 0m;
                    progress.RawProductionTimer = int.MaxValue;
                    progress.RemainingTurns = NativeValue.FiniteTurns(int.MaxValue);
                }

                return progress.ProductionInvestedRatio.HasValue || progress.RawProductionTimer.HasValue;
            }

            // Cost <= 0: already satisfied without dividing by zero.
            progress.ProductionInvestedRatio = 1m;
            progress.InvestedPercent = 1f;
            progress.ProductionGainRatio = 0m;
            return true;
        }

        internal static bool TryReadOwnEwcProgress(int viewer, EwcL1View row, out OwnEwcProgressL1 progress)
        {
            progress = default(OwnEwcProgressL1);
            if (viewer < 0 || row.EmpireIndex != viewer || !row.IsInConstruction ||
                row.PoolAllocationIndex < 0 || !row.HasDefinition)
                return false;

            FixedPoint? gain = null;
            if (row.HasRawCost && NativeValue.Present(row.RawCost) && row.RawCost > FixedPoint.Zero &&
                row.StatusRaw == (int)EmpireWideConstructionStatuses.InConstruction &&
                TryReadOwnProjectGainRaw(viewer, row.PoolAllocationIndex, row.DefinitionName,
                    row.SettlementParticipations, out FixedPoint nativeGain))
            {
                gain = nativeGain;
            }

            return TryComputeOwnEwcProgress(
                row.HasRawCost, row.RawCost,
                row.HasRawInvested, row.RawInvestedResource,
                row.StatusRaw, gain, out progress);
        }

        // EmpireWideConstruction struct fields (resolved lazily from the runtime element type).
        private static FieldInfo _fiEwcDefinition, _fiEwcEmpire, _fiEwcTileIndex, _fiEwcConstructionInfoIndex, _fiEwcCost;
        private static FieldInfo _fiEwcInvested, _fiEwcParticipations, _fiEwcStatus, _fiEwcFailureFlags, _fiEwcPoolIndex;
        private static bool _ewcFieldsResolved;

        /// <summary>One L1 <c>Simulation.EmpireWideConstruction</c> row copied out of the world pool.</summary>
        internal struct EwcL1View
        {
            public int PoolAllocationIndex;
            public int ConstructionInfoIndex;
            public bool HasDefinition;
            public EmpireWideConstructionDefinition Definition;
            public string DefinitionName;
            public string ParticipationDefinitionName;
            public int EmpireIndex;
            public int TileIndex;
            public float? Cost;
            public decimal? CostExact;
            public decimal? InvestedExact;
            public float? InvestedResource;
            public bool HasRawCost;
            public FixedPoint RawCost;
            public bool HasRawInvested;
            public FixedPoint RawInvestedResource;
            public int StatusRaw;
            public string StatusName;
            public string FailureFlags;
            public bool IsInConstruction;
            public List<ulong> SettlementParticipations;
        }

        private static bool IsFinishedStatus(int statusRaw) => statusRaw == (int)EmpireWideConstructionStatuses.Finished || statusRaw == (int)EmpireWideConstructionStatuses.BoughtOut;
        private static bool IsCancelledStatus(int statusRaw) => statusRaw == (int)EmpireWideConstructionStatuses.Cancelled;

        /// <summary>
        /// L1 <c>DepartmentOfIndustry.GetEmpireWideConstructionProductionCost(definition)</c> - the real Industry
        /// cost the engine charges this empire for the wonder/shared project (identical source the forbidden
        /// wonder UI snapshot used to fill ProductionCost).
        /// </summary>
        internal static bool TryGetEmpireWideConstructionCost(int empireIndex, EmpireWideConstructionDefinition definition, out decimal? exact)
        {
            exact=null;
            if (definition == null || MiGetEwcProductionCost == null || FiEmpireDeptIndustry == null) return false;
            string defName = StaticString.IsNullOrEmpty(definition.Name) ? string.Empty : definition.Name.ToString();
            if (!MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
            {
                if (!string.IsNullOrEmpty(defName) &&
                    SandboxCostCache.TryGetEwcProductionCost(empireIndex, defName, out decimal cachedCost))
                {
                    exact = cachedCost;
                    return true;
                }
                return false;
            }
            try
            {
                var empire = TryGetSimEmpire(empireIndex);
                if (empire == null) return false;
                var department = FiEmpireDeptIndustry.GetValue(empire);
                if (department == null) return false;
                var ret = MiGetEwcProductionCost.Invoke(department, new object[] { definition });
                if (ret is FixedPoint fixedValue)
                {
                    exact=NativeValue.ExactPrice(fixedValue);
                    if (exact.HasValue && !string.IsNullOrEmpty(defName))
                        SandboxCostCache.StoreEwcProductionCost(empireIndex, defName, exact.Value);
                    return exact.HasValue;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                // fail-open
            }
            return false;
        }

        /// <summary>Reads every active L1 <c>World.EmpireWideConstructions</c> row (Finished/Cancelled excluded).
        /// Returns true whenever the L1 pool was readable, even if 0 rows are currently active.</summary>
        internal static bool TryGetEwcPoolRows(out List<EwcL1View> rows)
        {
            return TryReadEwcRowsInternal(out rows, requireNonEmpty: false);
        }

        /// <summary>Reads every active L1 <c>World.EmpireWideConstructions</c> row (Finished/Cancelled excluded).</summary>
        internal static bool TryGetEwcRows(out List<EwcL1View> rows)
        {
            return TryReadEwcRowsInternal(out rows, requireNonEmpty: true);
        }

        private static bool TryReadEwcRowsInternal(out List<EwcL1View> rows, bool requireNonEmpty)
        {
            rows = new List<EwcL1View>();
            try
            {
                if (!TryGetEwcContainer(out var container)) return false;

                if (!_ewcFieldsResolved)
                {
                    var elementType = container.GetType().GetElementType();
                    _fiEwcDefinition = FindInstanceField(elementType, "Definition");
                    _fiEwcEmpire = FindInstanceField(elementType, "EmpireIndex");
                    _fiEwcTileIndex = FindInstanceField(elementType, "TileIndex");
                    _fiEwcConstructionInfoIndex = FindInstanceField(elementType, "ConstructionInfoIndex");
                    _fiEwcCost = FindInstanceField(elementType, "Cost");
                    _fiEwcInvested = FindInstanceField(elementType, "InvestedResource");
                    _fiEwcParticipations = FindInstanceField(elementType, "SettlementParticipations");
                    _fiEwcStatus = FindInstanceField(elementType, "Status");
                    _fiEwcFailureFlags = FindInstanceField(elementType, "FailureFlags");
                    _fiEwcPoolIndex = FindInstanceField(elementType, "PoolAllocationIndex");
                    _ewcFieldsResolved = true;
                }
                if (_fiEwcDefinition == null || _fiEwcStatus == null) return false;

                for (int i = 0; i < container.Length; i++)
                {
                    object boxed;
                    try { boxed = container.GetValue(i); }
                    catch { SocietyRead.Unavailable(); continue; }
                    if (boxed == null) continue;

                    var view = new EwcL1View { PoolAllocationIndex = -1, ConstructionInfoIndex = -1, EmpireIndex = -1, TileIndex = -1 };
                    try
                    {
                        var status = _fiEwcStatus.GetValue(boxed);
                        view.StatusRaw = status != null ? Convert.ToInt32(status) : -1;
                        view.StatusName = status != null ? status.ToString() : string.Empty;
                        if (IsFinishedStatus(view.StatusRaw) || IsCancelledStatus(view.StatusRaw)) continue;

                        view.PoolAllocationIndex = ReadInt(_fiEwcPoolIndex, boxed, -1);
                        if (view.PoolAllocationIndex != i) continue;
                        view.Definition = _fiEwcDefinition.GetValue(boxed) as EmpireWideConstructionDefinition;
                        if (view.Definition == null || StaticString.IsNullOrEmpty(view.Definition.Name)) continue;
                        view.HasDefinition = true;
                        view.DefinitionName = view.Definition.Name.ToString();
                        view.ParticipationDefinitionName = view.Definition.ParticipationDefinitionName.ToString();
                        view.EmpireIndex = ReadInt(_fiEwcEmpire, boxed, -1);
                        view.TileIndex = ReadInt(_fiEwcTileIndex, boxed, -1);
                        view.ConstructionInfoIndex = ReadInt(_fiEwcConstructionInfoIndex, boxed, -1);
                        if (_fiEwcCost?.GetValue(boxed) is FixedPoint nativeCost)
                        {
                            view.HasRawCost = NativeValue.Present(nativeCost);
                            view.RawCost = nativeCost;
                            view.CostExact = NativeValue.ExactPrice(nativeCost);
                        }
                        if (_fiEwcInvested?.GetValue(boxed) is FixedPoint nativeInvested)
                        {
                            view.HasRawInvested = NativeValue.Present(nativeInvested);
                            view.RawInvestedResource = nativeInvested;
                            view.InvestedExact = NativeValue.ExactPrice(nativeInvested);
                        }
                        view.Cost = (float?)view.CostExact;
                        view.InvestedResource = (float?)view.InvestedExact;
                        var failureFlags = _fiEwcFailureFlags?.GetValue(boxed);
                        view.FailureFlags = NativeFlags.Describe(failureFlags) ?? string.Empty;
                        if (_fiEwcParticipations?.GetValue(boxed) is List<ulong> participations)
                            view.SettlementParticipations = new List<ulong>(participations);
                        view.IsInConstruction = view.StatusRaw == (int)EmpireWideConstructionStatuses.InConstruction ||
                            view.StatusRaw == (int)EmpireWideConstructionStatuses.Freezed;
                    }
                    catch
                    {
                        SocietyRead.Unavailable();
                        continue;
                    }
                    rows.Add(view);
                }
                return requireNonEmpty ? rows.Count > 0 : true;
            }
            catch
            {
                SocietyRead.Unavailable();
                rows = new List<EwcL1View>();
                return false;
            }
        }

        // =====================================================================================
        // Participation/queue real-cost lookup (extractor-facing; L1 first, snapshot fallbacks)
        // =====================================================================================

        /// <summary>
        /// Resolves the viewer's parent empire-wide construction for a construction-queue participation /
        /// available-construction row. L1 <c>World.EmpireWideConstructions</c> is authoritative for both total cost
        /// and invested amount. Never reverse a rounded display percentage into an invested amount.
        /// </summary>
        internal static bool TryFindOwnEmpireWideConstructionForParticipation(
            AIWorldSnapshot worldSnap,
            int empireIndex,
            ConstructibleDefinition constructibleDef,
            string participationDefinitionName,
            out decimal? realCost,
            out decimal? realInvested)
        {
            realCost = null;
            realInvested = null;

            string parentDefinitionName = string.Empty;
            try
            {
                if (constructibleDef is EmpireWideConstructionParticipationDefinition participationDefinition)
                {
                    var parentReference = participationDefinition.EmpireWideConstructionReference.ElementName;
                    if (!StaticString.IsNullOrEmpty(parentReference)) parentDefinitionName = parentReference.ToString();
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                parentDefinitionName = string.Empty;
            }

            if (TryFindOwnEwcForParticipation(empireIndex, parentDefinitionName, participationDefinitionName,
                    out decimal? l1Cost, out decimal? l1Invested, out int parentIndex))
            {
                realCost = l1Cost;
                realInvested = l1Invested;
                return true;
            }

            if (parentIndex >= 0 || worldSnap?.EmpireWideConstructions.Data == null) return false;
            var pool = worldSnap.EmpireWideConstructions;
            int count = Math.Min(pool.Length, pool.Data.Length);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var ewc = pool.Data[i];
                if (ewc.PoolAllocationIndex != i || ewc.EmpireIndex != empireIndex ||
                    (ewc.Status != EmpireWideConstructionStatuses.InConstruction && ewc.Status != EmpireWideConstructionStatuses.Freezed) ||
                    !EwcDefinitionMatches(ewc.Definition, parentDefinitionName, participationDefinitionName)) continue;
                if (found || !NativeValue.Cost(ewc.Cost) || !NativeValue.Cost(ewc.InvestedResource)) return false;
                realCost = NativeValue.ExactPrice(ewc.Cost);
                realInvested = NativeValue.ExactPrice(ewc.InvestedResource);
                found = true;
            }
            return found;
        }

        // =====================================================================================
        // Structured L4 placement prerequisites (replaces the old wonder-name -> terrain heuristic)
        // =====================================================================================

        /// <summary>
        /// Fills the DTO terrain/river/mountain/biome/POI/territory/holy-site structure from the wonder definition.
        /// Preserve enum values and identifiers in source order, including forbidden sets.
        /// </summary>
        internal static void PopulateWonderPlacementStructures(ArtificialWonderDto dto, ArtificialWonderDefinition definition)
        {
            if (dto == null) return;
            dto.PlacementRulesKnown = false;
            dto.Prerequisites = null;
            if (definition == null) return;
            dto.PlacementRequirements = ReadPlacementText(definition, out var special);
            dto.SpecialEffectsText = special;
            try
            {
                dto.ExtractResource = definition.ExtractResource;
                dto.IsHolySite = definition.IsHolySite;
                dto.ProvidedAccessCount = SocietyRead.Count(definition.NumberOfProvidedAccess);

                string resourceName = string.Empty;
                try
                {
                    var elementName = definition.ArtificialResourceType.ElementName;
                    if (!StaticString.IsNullOrEmpty(elementName))
                        resourceName = LocalizationResolver.LocalizeKey(elementName.ToString(), elementName.ToString());
                }
                catch
                {
                    SocietyRead.Unavailable();
                    resourceName = string.Empty;
                }
                dto.ProvidedResourceName = resourceName ?? string.Empty;

                string[] Names(StaticString[] source) => source==null ? null :
                    Array.ConvertAll(source,id=>StaticString.IsNullOrEmpty(id) ? string.Empty : id.ToString());
                dto.Prerequisites = new WonderPrerequisitesDto
                {
                    Oceanic = definition.TerritoryTypePrerequisite.IsOceanic.ToString(),
                    Terrain = definition.TerrainPrerequisite.Constraint.ToString(),
                    TerrainTypes = Names(definition.TerrainPrerequisite.TerrainTypes),
                    Mountain = definition.MountainPrerequisite.Constraint.ToString(),
                    River = definition.RiverPrerequisite.Constraint.ToString(),
                    Biome = definition.BiomePrerequisite.Constraint.ToString(),
                    BiomeNames = Names(definition.BiomePrerequisite.BiomeNames),
                    PointOfInterest = definition.PointOfInterestPrerequisite.Constraint.ToString(),
                    PointOfInterestNames = Names(definition.PointOfInterestPrerequisite.PointOfInterestNames),
                    Cliff = definition.CliffPrerequisite.Constraint.ToString()
                };
                dto.RequiresMountain = definition.MountainPrerequisite.Constraint == MountainPrerequisite.MountainConstraint.Mandatory;
                dto.RequiresRiver = definition.RiverPrerequisite.Constraint == RiverPrerequisite.RiverConstraint.HasToBePresent;
                dto.RequiresLuxuryDeposit = definition.PointOfInterestPrerequisite.Constraint == PointOfInterestPrerequisite.POIConstraint.AnyLuxuryDeposit;
                dto.PlacementRulesKnown = true;
            }
            catch (Exception) { SocietyRead.Unavailable(); dto.Prerequisites=null; }
        }
    }
}
