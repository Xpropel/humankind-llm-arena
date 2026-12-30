using System;
using Amplitude.Mercury.Interop;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // City evaluators are the same native requests used by the tooltip bricks. Resource
    // requests implicitly read Sandbox.LocalEmpireIndex, so never use those for another seat.
    internal static class SandboxTooltipEvaluators
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type MajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type WorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type DeptResourcesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
        private static readonly Type DeptScienceType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
        private static readonly FieldInfo FiEvaluator = SandboxType == null ? null : AccessTools.Field(SandboxType, "SimulationEvaluator");

        private static readonly FieldInfo FiMajorEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "MajorEmpires") : null;
        private static readonly FieldInfo FiNumberOfMajorEmpires = SandboxType != null ? AccessTools.Field(SandboxType, "NumberOfMajorEmpires") : null;
        private static readonly FieldInfo FiWorld = SandboxType != null ? AccessTools.Field(SandboxType, "World") : null;
        private static readonly FieldInfo FiDepositAccessSumPerResources = WorldType != null ? AccessTools.Field(WorldType, "DepositAccessSumPerResources") : null;

        private static readonly FieldInfo FiDeptResources = MajorEmpireType != null ? AccessTools.Field(MajorEmpireType, "DepartmentOfResources") : null;
        private static readonly FieldInfo FiDeptScience = MajorEmpireType != null ? AccessTools.Field(MajorEmpireType, "DepartmentOfScience") : null;
        private static readonly FieldInfo FiSupremacyRatio = MajorEmpireType != null ? AccessTools.Field(MajorEmpireType, "ResourceDepositSupremacyRatio") : null;
        private static readonly MethodInfo MiGetProducedResourceAccessCount = MajorEmpireType != null
            ? AccessTools.Method(MajorEmpireType, "GetProducedResourceAccessCount", new[] { typeof(ResourceType) })
            : null;
        private static readonly MethodInfo MiHaveGodAccess = DeptResourcesType == null ? null :
            AccessTools.Method(DeptResourcesType, "HaveGodAccess", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResourceAccess = DeptResourcesType == null ? null :
            AccessTools.Method(DeptResourcesType, "GetResourceAccess", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResourceUnlocked = DeptScienceType == null ? null :
            AccessTools.Method(DeptScienceType, "IsResourceUnlocked", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiAccessFor = AccessTools.Method(
            "Amplitude.Mercury.Simulation.DepartmentOfIndustry:FillResourceAccessInfoFor");
        private static readonly MethodInfo MiSupremacy = AccessTools.Method(
            "Amplitude.Mercury.Simulation.ConstructibleHelper:CheckResourceSupremacyPrerequisite");
        private static readonly MethodInfo MiIsResourceWondrous = DeptResourcesType != null
            ? AccessTools.Method(DeptResourcesType, "IsResourceWondrous", new[] { typeof(ResourceType) })
            : null;
        private static readonly FieldInfo FiWondrousExtractorName = DeptResourcesType != null
            ? AccessTools.Field(DeptResourcesType, "WondrousExtractorConstructibleName")
            : null;
        private static readonly MethodInfo MiFindTechIdxForUnlock = DeptScienceType != null
            ? AccessTools.Method(DeptScienceType, "FindTechnologyIndexForConstructibleUnlock", new[] { typeof(StaticString) })
            : null;
        private static readonly FieldInfo FiTechnologies = DeptScienceType != null
            ? AccessTools.Field(DeptScienceType, "Technologies")
            : null;

        // The displayed ledger name and map enum are separate keys. Revalidate the
        // unique data-table mapping before querying this player's resource details.
        internal static bool TryResolveResourceType(EmpireResourceStateDto row, out ResourceType resourceType)
        {
            resourceType = default;
            if (row == null || !row.HasAppeared || string.IsNullOrWhiteSpace(row.Name) ||
                string.IsNullOrWhiteSpace(row.MapResourceName)) return false;
            string raw = ResourceAliases.MapName(row.Name);
            return raw == row.MapResourceName && Enum.TryParse(raw, false, out resourceType) &&
                (int)resourceType>=0 && (int)resourceType<(int)ResourceType.Count &&
                Enum.IsDefined(typeof(ResourceType),resourceType) && resourceType.ToString() == raw;
        }

        public static void TryPopulateResourceSupremacyTooltip(TurnMetaAndVictoryState viewer, EmpireResourceStateDto dto, int slot)
        {
            if (viewer == null || viewer.EmpireIndex < 0 || dto==null || !dto.IsDiscovered ||
                dto.HaveGodAccess==true || !TryResolveResourceType(dto,out var rt) || (int)rt!=slot)return;
            object me=SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex);
            if (me==null)return;
            object Read(MethodInfo method,object target)
            {
                if (target==null || method==null)return null;
                try { return method.Invoke(target,new object[]{rt}); }
                catch (Exception) { SocietyRead.Unavailable(); return null; }
            }
            try
            {
                var resources=FiDeptResources?.GetValue(me);
                if (Read(MiHaveGodAccess,resources) is bool god)dto.HaveGodAccess=god;
                if (dto.HaveGodAccess!=false)return;
                // The AI copy only contains a Single. Prefer the original fixed-point value
                // from the matching UI row, or from this same empire's resource department.
                if (!dto.TotalAccessCountExact.HasValue && Read(MiResourceAccess,resources) is FixedPoint access)
                {
                    dto.TotalAccessCountExact=NativeValue.ExactPrice(access);
                    dto.TotalAccessCount=NativeValue.Price(access);
                }
                if (Read(MiGetProducedResourceAccessCount,me) is FixedPoint produced)
                    dto.ProducedAccessCount=NativeValue.ExactPrice(produced);
                var science=FiDeptScience?.GetValue(me);
                if (Read(MiResourceUnlocked,science) is bool unlocked)dto.IsResourceUnlocked=unlocked;
                if (dto.IsStrategic)return;

                int? owner=null;
                bool complete=false;
                if (FiMajorEmpires?.GetValue(null) is Array majors && FiNumberOfMajorEmpires?.GetValue(null) is int count &&
                    count>viewer.EmpireIndex && count<=majors.Length)
                {
                    complete=true;
                    for (int i=0;i<count;i++)
                    {
                        if (!DiplomaticViewerRules.KnowsMajor(viewer,i)){ complete=false;continue; }
                        var actor=SandboxAccess.TryGetSimMajorEmpire(i);
                        if (actor==null || !(Read(MiIsResourceWondrous,FiDeptResources?.GetValue(actor)) is bool built))
                        { complete=false;continue; }
                        if (i==viewer.EmpireIndex)dto.IsWondrous=built;
                        if (!built)continue;
                        if (owner.HasValue){ complete=false;owner=null;break; }
                        owner=i;
                    }
                }
                dto.WondrousOwnerEmpireIndex=owner;
                if (owner.HasValue || dto.IsWondrous==true || science==null)return;
                if (string.IsNullOrWhiteSpace(dto.WondrousDefinitionName)) return;
                if (FiWondrousExtractorName?.GetValue(null) is StaticString name && !StaticString.IsNullOrEmpty(name) &&
                    MiFindTechIdxForUnlock?.Invoke(science,new object[]{name}) is int index && index>=0)
                {
                    var pool=FiTechnologies?.GetValue(science);
                    if (pool!=null && AccessTools.Field(pool.GetType(),"Data")?.GetValue(pool) is Array rows &&
                        index<rows.Length && rows.GetValue(index) is object tech &&
                        AccessTools.Field(tech.GetType(),"TechnologyState")?.GetValue(tech) is object state)
                    {
                        var definition=AccessTools.Field(tech.GetType(),"TechnologyDefinition")?.GetValue(tech);
                        if (definition!=null)
                        {
                            dto.WondrousTechnologyName=AccessTools.Property(definition.GetType(),"Name")?.GetValue(definition,null)?.ToString();
                            dto.WondrousTechnologyKnown=true;
                            dto.WondrousTechnologyResearched=state.ToString()=="Completed";
                        }
                    }
                }
                if (me is BaseSimulationEntity entity && entity.TryGetPropertyValue("ResourceDepositSupremacyRatio",out var ratio))
                    dto.ResourceDepositSupremacyRatioExact=NativeValue.ExactPrice(ratio);
                else
                {
                    var property=FiSupremacyRatio?.GetValue(me);
                    if (property?.GetType().GetProperty("Value")?.GetValue(property,null) is FixedPoint raw)
                        dto.ResourceDepositSupremacyRatioExact=NativeValue.ExactPrice(raw);
                }
                dto.ResourceDepositSupremacyRatio=(float?)dto.ResourceDepositSupremacyRatioExact;
                // The native tooltip implicitly uses LocalEmpireIndex. Invoke the actual
                // prerequisite check for this player and never expose an unseen owner's identity.
                if (dto.WondrousTechnologyResearched!=true || string.IsNullOrWhiteSpace(dto.WondrousDefinitionName) ||
                    !dto.ProducedAccessCount.HasValue || MiSupremacy==null)return;
                object[] args={new[]{rt},me,null,null};
                if (!(MiSupremacy.Invoke(null,args) is bool met))return;
                dto.HasResourceSupremacy=met;
                // The UI only prints the world denominator when no manufactory owner is
                // known to exist, the technology is complete, and supremacy was not reached.
                if (met || !complete || !(args[3] is bool missingLuxury) || !missingLuxury)return;
                var world=FiWorld?.GetValue(null);
                if (world!=null && FiDepositAccessSumPerResources?.GetValue(world) is int[] sums &&
                    (int)rt>=0 && (int)rt<sums.Length && sums[(int)rt]>=0 && sums[(int)rt]<int.MaxValue)
                {
                    dto.WorldTotalDepositsCount=sums[(int)rt];
                    ReadSupremacyConstructionInputs(viewer.EmpireIndex,me,rt,dto);
                    dto.NativeSupremacyRequiredCount=ResourceSupremacyScope.VisibleCount(viewer,dto);
                }
            }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        // Sandbox.ProcessRequest(RequestConstructibleResourcePrerequisites) uses this seat-aware
        // API. These quantities describe the construction row. Keep the verdict from the separate
        // native prerequisite check, which can apply additional rules.
        private static void ReadSupremacyConstructionInputs(int viewer,object me,ResourceType type,EmpireResourceStateDto dto)
        {
            if (MiAccessFor == null || !MiAccessFor.IsStatic || dto.WorldTotalDepositsCount<=0 ||
                dto.HasResourceSupremacy != false || !ReferenceEquals(me,SandboxAccess.TryGetSimMajorEmpire(viewer))) return;
            var catalog=AISnapshots.Data?.Constructibles;
            if (catalog==null) return;
            ExtensionDistrictDefinition definition=null;
            foreach (var item in catalog)
            {
                if (!(item.Definition is ExtensionDistrictDefinition def) || !def.IsWondrous ||
                    def.WondrousResourceType!=type || def.Name.ToString()!=dto.WondrousDefinitionName) continue;
                if (definition!=null) return;
                definition=def;
            }
            if (definition?.ResourceSupremacyPrerequisite==null || definition.ResourceAccessPrerequisites==null)return;
            // UpdateResourceAccessInfoIfNeeded appends one native result per
            // supremacy prerequisite after the ordinary access rows. A matching
            // ordinary resource requirement is a different quantity.
            var types=definition.ResourceSupremacyPrerequisite;
            int offset=Array.IndexOf(types,type);
            if (offset<0 || Array.LastIndexOf(types,type)!=offset)return;
            int ordinary=definition.ResourceAccessPrerequisites.Length;
            // FillResourceAccessInfoFor copies into a private, caller-owned
            // output array. Only that copy receives the current player's values.
            object[] args={definition,me,Array.Empty<ResourceAccessInfo>()};
            MiAccessFor.Invoke(null,args);
            if (!(args[2] is ResourceAccessInfo[] readings) ||
                !ReferenceEquals(me,SandboxAccess.TryGetSimMajorEmpire(viewer))) return;
            if (readings.Length!=ordinary+types.Length)return;
            var match=readings[ordinary+offset];
            if (match.Resource!=type || match.ResourceDefinitionName.ToString()!=dto.Name)return;
            dto.SupremacyConstructionMinimum=NativeValue.ExactPrice(match.MinimalLevelAccess);
            dto.SupremacyConstructionOptimal=NativeValue.ExactPrice(match.OptimalLevelAccess);
        }

        private static object ResolveReference(object instance, string field)
        {
            if (instance == null) return null;
            object reference = AccessTools.Field(instance.GetType(), field)?.GetValue(instance);
            return reference == null ? null : AccessTools.Property(reference.GetType(), "Entity")?.GetValue(reference, null);
        }

        private static bool OwnsContext(int viewer, ulong id, int? territory)
        {
            if (viewer < 0 || id == 0) return false;
            var city = SandboxAccess.TryGetSimulationEntity(id);
            if (!CompleteHumanStateExtractor.OwnsLiveSettlement(city, SandboxAccess.TryGetSimMajorEmpire(viewer))) return false;
            if (!territory.HasValue) return true;
            int index = territory.Value;
            var world = AISnapshots.World;
            if (index < 0 || world?.TerritoryInfo == null || index >= world.TerritoryInfo.Length ||
                (ulong)world.TerritoryInfo[index].SettlementGUID != id) return false;
            var region = ResolveReference(SandboxAccess.TryGetSimTerritory(index), "Region");
            return ReferenceEquals(city, ResolveReference(region, "Settlement"));
        }

        private static class Binding<T>
        {
            internal static readonly MethodInfo Evaluate = FiEvaluator == null ? null :
                AccessTools.Method(FiEvaluator.FieldType, "Evaluate", new[] { typeof(T) });
        }

        // Fresh request/output per invocation. Executes strictly on the Sandbox sync thread
        // so the Sandbox.SimulationEvaluator singleton is never mutated off-sync; fails closed (null) if unavailable.
        private static List<PropertyBreakdownLineDto> Read<T>(int viewer, ulong id, T request,
            PropertyBreakdownOutput output, int? territory = null)
        {
            try
            {
                if (output == null) return null;
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    if (!OwnsContext(viewer, id, territory)) return (List<PropertyBreakdownLineDto>)null;
                    var evaluator = FiEvaluator?.GetValue(null);
                    if (evaluator == null || Binding<T>.Evaluate == null) return (List<PropertyBreakdownLineDto>)null;
                    Binding<T>.Evaluate.Invoke(evaluator, new object[] { request });
                    if (output.Lines == null || !OwnsContext(viewer, id, territory)) return (List<PropertyBreakdownLineDto>)null;
                    var lines = new List<PropertyBreakdownLineDto>(output.Lines.Count);
                    foreach (var line in output.Lines)
                    {
                        lines.Add(new PropertyBreakdownLineDto
                        {
                            Label = line.Line,
                            Gain = NativeValue.Number(line.Gain),
                            GainRaw = NativeValue.Present(line.Gain) ? (int?)line.Gain.Raw : null,
                            GainExact = NativeValue.Exact(line.Gain),
                            BaseValue = line.BaseValue.ToString(),
                            BaseValueCode = (int)line.BaseValue,
                            TerritoryIndex = territory
                        });
                    }
                    return lines;
                }, out List<PropertyBreakdownLineDto> evaluated))
                {
                    return null;
                }
                return evaluated;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; } // Callers record failure separately from a successful empty list.
        }

        internal static List<PropertyBreakdownLineDto> ExtractInfrastructureGainPreview(
            int viewer, ulong id, SettlementImprovementDefinition definition)
        {
            if (definition == null) return null;
            var request = new RequestSettlementImprovementGainsEvaluation
            {
                ContextGuid = new SimEntityGUID(id), DatatableElement = definition, Output = new PropertyBreakdownOutput()
            };
            return Read(viewer, id, request, request.Output);
        }

        internal static void ReadCityBreakdowns(int viewer, SettlementCompleteState city)
        {
            ulong id = city.SettlementGuid;
            // Native dispatch checks TerritoryIndex before SettlementGuid. Its ctor leaves the index at 0.
            var influence = new RequestInfluenceBreakdown { SettlementGuid = new SimEntityGUID(id), TerritoryIndex = -1 };
            var lines = Read(viewer, id, influence, influence.PropertyBreakdownOutput);
            city.InfluenceBreakdownAvailable = lines != null;
            if (lines != null) city.InfluenceBreakdown = lines;

            if (string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase))
            {
                // Matches EmpireAndSocietyPreviews.Extended: Settlement uses BreakdownOptions.None (0)
                // pending native UI caller IL proof (see property_breakdown.il.txt for enum values).
                var stability = new RequestPropertyBreakdownEvaluation
                {
                    SimulationEntityGuid = new SimEntityGUID(id),
                    PropertyName = "PublicOrderTarget",
                    Options = Amplitude.Mercury.Simulation.BreakdownOptions.None
                };
                var stabLines = Read(viewer, id, stability, stability.PropertyBreakdownOutput);
                if (stabLines != null) city.StabilityTooltipBreakdown = stabLines;
            }

            var seen = new HashSet<int>();
            foreach (int index in city.AttachedTerritoryIndices)
            {
                if (!seen.Add(index)) continue;
                var pollution = new RequestPollutionTerritoryBreakdown { TerritoryIndex = index };
                var sources = Read(viewer, id, pollution, pollution.PropertyBreakdownOutput, index);
                if (sources == null) continue;
                city.PollutionBreakdownTerritories.Add(index);
                city.PollutionBreakdown.AddRange(sources);
            }
            city.PollutionBreakdownAvailable = seen.Count > 0 && seen.Count == city.PollutionBreakdownTerritories.Count;
        }
    }
}
