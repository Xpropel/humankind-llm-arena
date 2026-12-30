using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation;
using Amplitude.Framework.Simulation.Rpn;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Costs;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using UIMapper = Amplitude.UI.UIMapper;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using ConstructionFailureFlags = Amplitude.Mercury.Simulation.ConstructionFailureFlags;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AIAvailableConstruction = Amplitude.Mercury.Interop.AI.Data.AvailableConstruction;
using AINationalProjectInfo = Amplitude.Mercury.Interop.AI.Data.NationalProjectInfo;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        private static readonly Type ProjMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type ProjEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo FiProjEmpireIndex = ProjEmpireType != null ? AccessTools.Field(ProjEmpireType, "Index") : null;
        private static readonly FieldInfo FiProjDeptScience = ProjMajorEmpireType != null ? AccessTools.Field(ProjMajorEmpireType, "DepartmentOfScience") : null;
        private static readonly Type ProjDeptScienceType = FiProjDeptScience != null
            ? FiProjDeptScience.FieldType
            : AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
        private static readonly MethodInfo MiProjIsUnlocked = ProjDeptScienceType != null
            ? AccessTools.Method(ProjDeptScienceType, "IsConstructibleUnlocked", new[] { typeof(StaticString) }) : null;
        private static readonly MethodInfo MiProjIsForbidden = ProjDeptScienceType != null
            ? AccessTools.Method(ProjDeptScienceType, "IsConstructibleForbidden", new[] { typeof(StaticString) }) : null;
        private static readonly MethodInfo MiProjGetNationalProject = ProjMajorEmpireType != null
            ? AccessTools.Method(ProjMajorEmpireType, "GetNationalProject", new[] { typeof(StaticString) }) : null;
        private static readonly Type ProjNationalProjectType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NationalProject");
        private static readonly FieldInfo FiProjNpExclusionRadius = ProjNationalProjectType != null
            ? AccessTools.Field(ProjNationalProjectType, "ExclusionRadius") : null;
        private static readonly FieldInfo FiProjNpFamily = ProjNationalProjectType != null
            ? AccessTools.Field(ProjNationalProjectType, "NationalProjectFamily") : null;
        private static readonly FieldInfo FiProjNpMajorEmpire = ProjNationalProjectType != null
            ? AccessTools.Field(ProjNationalProjectType, "MajorEmpire") : null;
        private static readonly FieldInfo FiProjNpGuid = ProjNationalProjectType != null
            ? AccessTools.Field(ProjNationalProjectType, "GUID") : null;
        private static readonly Type ProjSimEvaluatorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");
        private static readonly FieldInfo FiProjIterationCountZero = ProjSimEvaluatorType != null
            ? AccessTools.Field(ProjSimEvaluatorType, "IterationCountZero") : null;

        private static object ReadProjRefEntity(object reference)
        {
            return reference?.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public)?.GetValue(reference, null);
        }

        private static void PopulateNationalProjectFamilyResult(
            PrepareResult result, DefinitionInspectionRequestDto request, ResolvedSocietyDefinition familyRes, int empireIndex)
        {
            if (!string.IsNullOrWhiteSpace(request.ContextArmyId) || !string.IsNullOrWhiteSpace(request.ContextUnitId))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported;
                result.FailureMessage = "contextArmyId/contextUnitId is only evaluated for definitionType=unit.";
                return;
            }
            PopulateSocietyPrepareResult(result, familyRes, empireIndex);
        }

        /// <summary>
        /// Resolves a <see cref="NationalProjectFamilyDefinition"/> (including locked/unstarted families such as
        /// <c>NationalProjectFamily_NuclearTest</c>) from live game databases with viewer-scoped unlock/forbidden flags.
        /// Strictly viewer-isolated: queries only the explicit <paramref name="viewer"/> seat.
        /// </summary>
        private static bool TryResolveNationalProjectFamily(
            AIEmpire viewer, string definitionName, SimulationEntityGUID contextCityGuid, out ResolvedSocietyDefinition resolved)
        {
            resolved = null;
            string trimmed = (definitionName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            NationalProjectFamilyDefinition famDef = FindNationalProjectFamily(trimmed);
            if (famDef == null) return false;

            string familyName = DefinitionDatabaseResolver.GetElementName(famDef, trimmed);
            UIMapper famMapper = FindUiMapper(familyName, null);
            string familyTitle = ResolveUiTitleOrFallback(famMapper, familyName);
            List<NationalProjectDefinition> stages = CollectNationalProjectFamilyStages(famDef);

            var res = new ResolvedSocietyDefinition
            {
                ResolvedName = familyName,
                LocalizedName = familyTitle,
                HasViewerScopedEffects = true
            };

            SocietyGroupBlueprint overviewBp = NewBp(
                "NationalProjectFamily",
                "National project family: " + familyTitle + " (" + familyName + ")",
                "Databases.GetDatabase<NationalProjectFamilyDefinition>(false)");
            overviewBp.SimpleLines.Add("DefinitionName: " + familyName + " | LocalizedTitle: " + familyTitle +
                " | StageCount=" + stages.Count.ToString(CultureInfo.InvariantCulture));
            AppendUiMapperLines(famMapper, overviewBp.SimpleLines);
            AppendViewerNationalProjectHistoryLine(viewer, famDef.Name, overviewBp.SimpleLines);
            if (!StaticString.IsNullOrEmpty(famDef.NextFamilyName))
                overviewBp.Notes.Add("NextFamily: " + famDef.NextFamilyName);
            overviewBp.Notes.Add("Inspect an individual stage definitionName via inspect_definition(definitionType=\"constructible\", definitionName=\"<stage>\") for full stage effects. Placement requires an unlocked stage in your city catalogue.");
            res.Groups.Add(overviewBp);

            object viewerScience = TryGetViewerDepartmentOfScience(viewer);
            AISettlement contextCity = contextCityGuid != SimulationEntityGUID.Zero
                ? FindViewerSettlement(viewer, contextCityGuid)
                : null;
            BuildStageUnlockAndProhibitMaps(stages, out Dictionary<string, List<string>> unlockSources, out Dictionary<string, List<string>> prohibitSources);

            for (int i = 0; i < stages.Count; i++)
            {
                NationalProjectDefinition stage = stages[i];
                string stageName = DefinitionDatabaseResolver.GetElementName(stage, string.Empty);
                if (string.IsNullOrEmpty(stageName)) continue;

                UIMapper stageMapper = FindUiMapper(stageName, null);
                string stageTitle = ResolveUiTitleOrFallback(stageMapper, stageName);
                bool? isUnlocked = TryReadViewerConstructibleFlag(viewerScience, MiProjIsUnlocked, stage.Name);
                bool? isForbidden = TryReadViewerConstructibleFlag(viewerScience, MiProjIsForbidden, stage.Name);

                SocietyGroupBlueprint stageBp = NewBp(
                    "NationalProjectStage_L" + stage.NationalProjectLevel.ToString(CultureInfo.InvariantCulture),
                    "Stage Level " + stage.NationalProjectLevel.ToString(CultureInfo.InvariantCulture) + ": " + stageTitle + " (" + stageName + ")",
                    "Databases.GetDatabase<NationalProjectFamilyDefinition>(false)");

                stageBp.SimpleLines.Add("DefinitionName: " + stageName + " | LocalizedTitle: " + stageTitle +
                    " | NationalProjectLevel=" + stage.NationalProjectLevel.ToString(CultureInfo.InvariantCulture));
                stageBp.SimpleLines.Add("ViewerStatus: IsUnlocked=" + FormatNullableBool(isUnlocked) +
                    " | IsForbidden=" + FormatNullableBool(isForbidden) +
                    " | NeedToBeUnlocked=" + (stage.NeedToBeUnlocked ? "True" : "False") +
                    " | LockOnCompletion=" + (stage.LockOnCompletion ? "True" : "False") +
                    " | CanBuildProjectSite=" + (stage.CanBuildProjectSite ? "True" : "False"));

                ProductionCostDefinition cost = stage.ProductionCostDefinition;
                string costRpn = DefinitionDatabaseResolver.SafeElementName(cost.RpnDefinitionReference);
                if (cost.Type != ProductionCostType.None)
                {
                    stageBp.SimpleLines.Add("ProductionCost: Type=" + cost.Type + (!string.IsNullOrEmpty(costRpn)
                        ? ", FormulaRpn=" + costRpn
                        : (cost.Constant > 0 ? ", BaseConstant=" + cost.Constant.ToString(CultureInfo.InvariantCulture) : string.Empty)));
                }
                string addCostRpn = DefinitionDatabaseResolver.SafeElementName(stage.AdditionalCostRpnReference);
                if (!string.IsNullOrEmpty(addCostRpn))
                    stageBp.SimpleLines.Add("AdditionalCostFormulaRpn: " + addCostRpn);

                string nextProj = DefinitionDatabaseResolver.SafeElementName(stage.NextProject);
                stageBp.SimpleLines.Add("NextProject: " + (string.IsNullOrEmpty(nextProj) ? "none" : nextProj));
                AppendUiMapperLines(stageMapper, stageBp.SimpleLines);
                if (contextCity != null)
                    AppendContextCityStageAvailability(contextCity, stageName, stageBp.Notes);

                AppendStagePrerequisites(stage, stageName, unlockSources, prohibitSources, stageBp.Requirements);
                AppendDistrictPlacementPrerequisites(stage, stageBp.Requirements, viewer.EmpireIndex);
                res.Groups.Add(stageBp);
            }

            if (stages.Count == 0)
                res.Warnings.Add("NationalProjectFamilyHasNoActiveStages");

            resolved = res;
            return true;
        }

        /// <summary>
        /// Appends extended district & national-project placement rules directly from live definition fields:
        /// <c>CanReplaceDistrict</c>, <c>OverADistrictPrerequisite</c>, <c>NeighbourTilesPrerequisite</c>,
        /// <c>TileVisibilityPrerequisite</c>, and <c>NationalProjectDefinition.ExclusionRadiusRpnReference</c>.
        /// </summary>
        private static void AppendExtendedDistrictPlacementPrerequisites(ConstructibleDefinition def, List<string> lines)
        {
            if (lines == null) return;
            DistrictDefinition dist = def as DistrictDefinition;
            if (dist == null) return;

            lines.Add("CanReplaceExistingDistrict=" + (dist.CanReplaceDistrict ? "True" : "False") +
                (dist.CanBeReplacedByDistrict ? string.Empty : " | CanBeReplacedByDistrict=False") +
                (dist.IsReplaceableOrDestroyable ? string.Empty : " | IsReplaceableOrDestroyable=False"));

            DistrictPrerequisite over = dist.OverADistrictPrerequisite;
            string overTags = JoinStaticStrings(over.Tags);
            if (!over.ValidIfNoDistrict || overTags.Length > 0)
            {
                string tagPart = overTags.Length > 0
                    ? ", TagOperator=" + over.TagOperator + ", Tags=[" + overTags + "]"
                    : string.Empty;
                lines.Add("OverADistrictPrerequisite: ValidIfNoDistrict=" + (over.ValidIfNoDistrict ? "True" : "False") + tagPart);
            }
            else
            {
                lines.Add("OverADistrictPrerequisite: ValidIfNoDistrict=True (no existing district required)");
            }

            NeighbourTilesPrerequisite nb = dist.NeighbourTilesPrerequisite;
            if (nb.NeighbourOperator != NeighbourTilesPrerequisite.Operators.NoPrerequisite)
            {
                var parts = new List<string>();
                parts.Add("Operator=" + nb.NeighbourOperator);
                if (nb.TerritoryConstraint != NeighbourTilesPrerequisite.TerritoryConstraints.NoConstraint)
                    parts.Add("Territory=" + nb.TerritoryConstraint);
                if (nb.TerrainPrerequisite.Constraint != TerrainPrerequisite.TerrainConstraint.None &&
                    nb.TerrainPrerequisite.TerrainTypes != null && nb.TerrainPrerequisite.TerrainTypes.Length > 0)
                    parts.Add("Terrain(" + nb.TerrainPrerequisite.Constraint + ")=[" + JoinStaticStrings(nb.TerrainPrerequisite.TerrainTypes) + "]");
                if (nb.RiverPrerequisite.Constraint != RiverPrerequisite.RiverConstraint.NoConstraint)
                    parts.Add("River=" + nb.RiverPrerequisite.Constraint);
                string nbDistTags = JoinStaticStrings(nb.DistrictPrerequisite.Tags);
                if (!nb.DistrictPrerequisite.ValidIfNoDistrict || nbDistTags.Length > 0)
                    parts.Add("District(ValidIfNoDistrict=" + (nb.DistrictPrerequisite.ValidIfNoDistrict ? "True" : "False") +
                        (nbDistTags.Length > 0 ? ", " + nb.DistrictPrerequisite.TagOperator + "=[" + nbDistTags + "]" : string.Empty) + ")");
                if (nb.IgnoreCliff) parts.Add("IgnoreCliff=True");
                if (nb.IgnoreNaturalWonder) parts.Add("IgnoreNaturalWonder=True");
                lines.Add("NeighbourTilesPrerequisite: " + string.Join(", ", parts.ToArray()));
            }

            if (dist.TileVisibilityPrerequisite.Constraint != TileVisibilityPrerequisite.VisibilityConstraints.Any)
                lines.Add("TileVisibilityPrerequisite: " + dist.TileVisibilityPrerequisite.Visibility + "=" + dist.TileVisibilityPrerequisite.Constraint);

        }

        private static readonly MethodInfo ProjectRadius = AccessTools.Method(
            "Amplitude.Mercury.Simulation.SimulationEvaluator:ComputeEmpireWideConstructionRadius");

        private static void AppendNationalProjectExclusionRadiusLine(NationalProjectDefinition stage,int viewer,List<string> lines)
        {
            // The placement evaluator chooses between this empire's existing family
            // and the game's own initial-stage logic. Never pass a made-up iteration.
            string rpn = DefinitionDatabaseResolver.SafeElementName(stage.ExclusionRadiusRpnReference);
            int? radius = ReadNationalProjectRadius(stage,viewer);
            lines.Add("ExclusionRadius=" + (radius.HasValue ? radius.Value.ToString(CultureInfo.InvariantCulture) : "unknown") +
                (string.IsNullOrEmpty(rpn) ? "" : " (RPN=" + rpn + ")"));
        }

        private static int? ReadNationalProjectRadius(NationalProjectDefinition stage,int viewer)
        {
            if (stage==null || viewer<0 || StaticString.IsNullOrEmpty(stage.Family) ||
                ProjectRadius==null || !ProjectRadius.IsStatic || ProjectRadius.ReturnType!=typeof(int))return null;
            try
            {
                int? radius=null;
                bool valid=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                {
                    object actor=SandboxAccess.TryGetSimMajorEmpire(viewer);
                    if (actor==null || !(FiProjEmpireIndex?.GetValue(actor) is int index) || index!=viewer)return false;
                    var game=Amplitude.Mercury.Interop.AI.Snapshots.Game;
                    if (game?.MajorEmpires==null)return false;
                    AIEmpire own=null;
                    foreach(var player in game.MajorEmpires)
                    {
                        if(player==null || player.EmpireIndex!=viewer)continue;
                        if(own!=null)return false;
                        own=player;
                    }
                    if(own==null)return false;
                    var live=own.NationalProjectsInfo;
                    if(live.Length<0 || live.Length>(live.Data?.Length??0))return false;
                    AINationalProjectInfo? expected=null;
                    for (int i=0;i<live.Length;i++)
                    {
                        var p=live.Data[i];
                        if(p.EmpireIndex!=viewer || p.Family!=stage.Family)continue;
                        if(expected.HasValue || p.SimulationEntityGUID==0)return false;
                        expected=p;
                    }
                    // Verify synchronous L1 project state directly on Sandbox.MajorEmpires[viewer]
                    // so ZeroRender (where 1Hz PresentationData may be null or stale) never blocks radius resolution.
                    bool hasL1Proj=false;
                    int l1Radius=-1;
                    if (MiProjGetNationalProject!=null)
                    {
                        object simProj=MiProjGetNationalProject.Invoke(actor,new object[]{stage.Family});
                        if (simProj!=null)
                        {
                            if (!ReferenceEquals(ReadProjRefEntity(FiProjNpMajorEmpire?.GetValue(simProj)),actor) ||
                                !(FiProjNpFamily?.GetValue(simProj) is StaticString simFam) || simFam!=stage.Family ||
                                !(FiProjNpGuid?.GetValue(simProj) is SimulationEntityGUID simGuid) || (ulong)simGuid==0UL ||
                                !(FiProjNpExclusionRadius?.GetValue(simProj) is int simRad) || simRad<0 || simRad==int.MaxValue)
                                return false;
                            if (expected.HasValue && ((ulong)simGuid!=expected.Value.SimulationEntityGUID || simRad!=expected.Value.ExclusionRadius))
                                return false;
                            hasL1Proj=true;
                            l1Radius=simRad;
                        }
                        else if (expected.HasValue)
                        {
                            return false;
                        }
                    }

                    var ui=Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData;
                    bool uiConsistent=ui!=null && ui.NationalProjectInfo.Length>=0 &&
                        ui.NationalProjectInfo.Length<=(ui.NationalProjectInfo.Data?.Length??0);
                    if (uiConsistent)
                    {
                        var rows=ui.NationalProjectInfo;
                        bool matched=false;
                        for(int i=0;i<rows.Length;i++)
                        {
                            var p=rows.Data[i];
                            if(p.EmpireIndex!=viewer || p.NationalProjectFamily!=stage.Family)continue;
                            if(matched || !expected.HasValue || p.PoolAllocationIndex!=i ||
                                p.SimulationEntityGUID!=expected.Value.SimulationEntityGUID ||
                                p.IterationCount!=expected.Value.Level || p.ExclusionRadius!=expected.Value.ExclusionRadius)
                            { uiConsistent=false; break; }
                            matched=true;
                        }
                        if (matched!=expected.HasValue) uiConsistent=false;
                    }

                    int resolved;
                    if (uiConsistent)
                    {
                        if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                                () => ProjectRadius.Invoke(null,new object[]{stage,viewer}),
                                out object rawRadius) ||
                            !(rawRadius is int result) ||
                            result<0 || result==int.MaxValue ||
                            (expected.HasValue && result!=expected.Value.ExclusionRadius) ||
                            (hasL1Proj && result!=l1Radius))
                            return false;
                        resolved=result;
                    }
                    else if (hasL1Proj)
                    {
                        resolved=l1Radius;
                    }
                    else if (expected.HasValue)
                    {
                        if (expected.Value.ExclusionRadius<0 || expected.Value.ExclusionRadius==int.MaxValue)
                            return false;
                        resolved=expected.Value.ExclusionRadius;
                    }
                    else
                    {
                        // Synchronous L1 + AIEmpire confirm no existing project in this family:
                        // evaluate the native initial-stage RPN using SimulationEvaluator.IterationCountZero directly.
                        var iterZero=FiProjIterationCountZero?.GetValue(null) as FixedPoint[];
                        if (iterZero==null || iterZero.Length==0)return false;
                        if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                                () => (int)SimulationController.ExecuteRpnDefintion(stage.ExclusionRadiusRpnReference,null,null,iterZero),
                                out int initial) ||
                            initial<0 || initial==int.MaxValue)
                            return false;
                        resolved=initial;
                    }
                    if (!ReferenceEquals(actor,SandboxAccess.TryGetSimMajorEmpire(viewer)))return false;
                    radius=resolved;
                    return true;
                }, out bool ok) && ok;
                return valid ? radius : null;
            }
            catch(Exception){ SocietyRead.Unavailable(); return null; }
        }

        private static NationalProjectFamilyDefinition FindNationalProjectFamily(string trimmed)
        {
            IDatabase<NationalProjectFamilyDefinition> famDb = Databases.GetDatabase<NationalProjectFamilyDefinition>(false);
            if (famDb == null) return null;
            if (famDb.TryGetValue(new StaticString(trimmed), out NationalProjectFamilyDefinition direct) && direct != null)
                return direct;

            NationalProjectFamilyDefinition fallback = null;
            foreach (NationalProjectFamilyDefinition item in famDb)
            {
                if (item == null) continue;
                string name = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (!string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase)) continue;
                if (!item.IsObsolete) return item;
                if (fallback == null) fallback = item;
            }
            return fallback;
        }

        private static List<NationalProjectDefinition> CollectNationalProjectFamilyStages(NationalProjectFamilyDefinition famDef)
        {
            var stages = new List<NationalProjectDefinition>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void TryAdd(NationalProjectDefinition stage)
            {
                if (stage == null || stage.IsObsolete || stage.IsScenarioObsolete || StaticString.IsNullOrEmpty(stage.Name))
                    return;
                if (!IsSocietyDlcActive(stage.DLCPrerequisite))
                    return;
                string name = stage.Name.ToString();
                if (seen.Add(name))
                    stages.Add(stage);
            }

            if (famDef.ConstructiblesByLevel != null)
            {
                for (int l = 0; l < famDef.ConstructiblesByLevel.Length; l++)
                {
                    NationalProjectDefinition[] elems = famDef.ConstructiblesByLevel[l].Elements;
                    if (elems == null) continue;
                    for (int k = 0; k < elems.Length; k++)
                        TryAdd(elems[k]);
                }
            }

            IDatabase<ConstructibleDefinition> cDb = Databases.GetDatabase<ConstructibleDefinition>(false);
            if (cDb != null)
            {
                foreach (ConstructibleDefinition c in cDb)
                {
                    NationalProjectDefinition np = c as NationalProjectDefinition;
                    if (np != null && np.Family == famDef.Name)
                        TryAdd(np);
                }
            }

            stages.Sort((a, b) =>
            {
                int cmp = a.NationalProjectLevel.CompareTo(b.NationalProjectLevel);
                if (cmp != 0) return cmp;
                return string.Compare(
                    DefinitionDatabaseResolver.GetElementName(a, string.Empty),
                    DefinitionDatabaseResolver.GetElementName(b, string.Empty),
                    StringComparison.Ordinal);
            });
            return stages;
        }

        private static void BuildStageUnlockAndProhibitMaps(
            List<NationalProjectDefinition> stages,
            out Dictionary<string, List<string>> unlockSources,
            out Dictionary<string, List<string>> prohibitSources)
        {
            var unlocks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var prohibits = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            unlockSources = unlocks;
            prohibitSources = prohibits;
            if (stages == null || stages.Count == 0) return;

            var stageNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < stages.Count; i++)
            {
                string n = DefinitionDatabaseResolver.GetElementName(stages[i], string.Empty);
                if (!string.IsNullOrEmpty(n)) stageNames.Add(n);
            }

            void Record(Dictionary<string, List<string>> map, string stageName, string entry)
            {
                if (string.IsNullOrEmpty(stageName) || string.IsNullOrEmpty(entry)) return;
                if (!map.TryGetValue(stageName, out List<string> list))
                {
                    list = new List<string>();
                    map[stageName] = list;
                }
                DefinitionResponse.AddUnique(list, entry);
            }

            void ScanEffects(SimulationEventEffect[] effects, string sourceLabel)
            {
                if (effects == null) return;
                for (int i = 0; i < effects.Length; i++)
                {
                    SimulationEventEffect fx = effects[i];
                    if (fx == null) continue;
                    SimulationEventEffect_UnlockConstructible unlockFx = fx as SimulationEventEffect_UnlockConstructible;
                    if (unlockFx != null && unlockFx.ConstructibleReferences != null)
                    {
                        for (int r = 0; r < unlockFx.ConstructibleReferences.Length; r++)
                        {
                            string target = DefinitionDatabaseResolver.SafeElementName(unlockFx.ConstructibleReferences[r]);
                            if (!string.IsNullOrEmpty(target) && stageNames.Contains(target))
                                Record(unlocks, target, sourceLabel);
                        }
                        continue;
                    }
                    SimulationEventEffect_ProhibitConstructibles prohibFx = fx as SimulationEventEffect_ProhibitConstructibles;
                    if (prohibFx != null && prohibFx.ConstructibleReferences != null)
                    {
                        for (int r = 0; r < prohibFx.ConstructibleReferences.Length; r++)
                        {
                            string target = DefinitionDatabaseResolver.SafeElementName(prohibFx.ConstructibleReferences[r]);
                            if (!string.IsNullOrEmpty(target) && stageNames.Contains(target))
                                Record(prohibits, target, sourceLabel);
                        }
                    }
                }
            }

            for (int i = 0; i < stages.Count; i++)
            {
                string prevName = DefinitionDatabaseResolver.GetElementName(stages[i], string.Empty);
                string nextName = DefinitionDatabaseResolver.SafeElementName(stages[i].NextProject);
                if (!string.IsNullOrEmpty(prevName) && !string.IsNullOrEmpty(nextName) && stageNames.Contains(nextName))
                    Record(unlocks, nextName, "PreviousStage: " + FormatProjectLabel(prevName));
            }

            IDatabase<TechnologyDefinition> techDb = Databases.GetDatabase<TechnologyDefinition>(false);
            if (techDb != null)
            {
                foreach (TechnologyDefinition tech in techDb)
                {
                    if (tech == null || !IsSocietyDlcActive(tech.DlcPrerequisite) || tech.SimulationEventEffects == null)
                        continue;
                    string techName = DefinitionDatabaseResolver.GetElementName(tech, string.Empty);
                    if (string.IsNullOrEmpty(techName)) continue;
                    ScanEffects(tech.SimulationEventEffects, "Technology: " + FormatProjectLabel(techName));
                }
            }

            IDatabase<CivicDefinition> civicDb = Databases.GetDatabase<CivicDefinition>(false);
            if (civicDb != null)
            {
                foreach (CivicDefinition civic in civicDb)
                {
                    if (civic == null || civic.IsObsolete || !IsSocietyDlcActive(civic.DlcPrerequisite) || civic.Choices == null)
                        continue;
                    string civicName = DefinitionDatabaseResolver.GetElementName(civic, string.Empty);
                    if (string.IsNullOrEmpty(civicName)) continue;
                    string civicLabel = FormatProjectLabel(civicName);
                    for (int c = 0; c < civic.Choices.Length; c++)
                    {
                        CivicChoice choice = civic.Choices[c];
                        if (choice == null || choice.SimulationEventEffects == null) continue;
                        string choiceName = !StaticString.IsNullOrEmpty(choice.Name)
                            ? choice.Name.ToString()
                            : (choice.SerializableName ?? string.Empty);
                        string choiceLabel = !string.IsNullOrEmpty(choiceName)
                            ? FormatProjectLabel(choiceName)
                            : ("Choice#" + c.ToString(CultureInfo.InvariantCulture));
                        ScanEffects(choice.SimulationEventEffects, "Civic: " + civicLabel + " -> Choice " + choiceLabel);
                    }
                }
            }
        }

        private static void AppendStagePrerequisites(
            NationalProjectDefinition stage,
            string stageName,
            Dictionary<string, List<string>> unlockSources,
            Dictionary<string, List<string>> prohibitSources,
            List<string> reqs)
        {
            if (stage.Unlocker != null)
            {
                string unlockerName = DefinitionDatabaseResolver.GetElementName(stage.Unlocker, string.Empty);
                if (!string.IsNullOrEmpty(unlockerName))
                    DefinitionResponse.AddUnique(reqs, "UnlockedBy: " + FormatProjectLabel(unlockerName));
            }
            if (stage.EraOfUnlock != null)
            {
                DefinitionResponse.AddUnique(reqs, "EraOfUnlock: Era " +
                    stage.EraOfUnlock.EraIndex.ToString(CultureInfo.InvariantCulture) +
                    " (" + DefinitionDatabaseResolver.GetElementName(stage.EraOfUnlock, string.Empty) + ")");
            }
            if (unlockSources.TryGetValue(stageName, out List<string> unlocks))
            {
                for (int i = 0; i < unlocks.Count; i++)
                    DefinitionResponse.AddUnique(reqs, "UnlockPrerequisite: " + unlocks[i]);
            }
            if (prohibitSources.TryGetValue(stageName, out List<string> prohibits))
            {
                for (int i = 0; i < prohibits.Count; i++)
                    DefinitionResponse.AddUnique(reqs, "ProhibitedBy: " + prohibits[i]);
            }
            if (stage.MinimalPopulationPrerequisite > 0)
                DefinitionResponse.AddUnique(reqs, "MinimalPopulation: " + stage.MinimalPopulationPrerequisite.ToString(CultureInfo.InvariantCulture));
            if (stage.ResourceAccessPrerequisites != null)
            {
                for (int i = 0; i < stage.ResourceAccessPrerequisites.Length; i++)
                {
                    ResourceAccessPrerequisite req = stage.ResourceAccessPrerequisites[i];
                    DefinitionResponse.AddUnique(reqs, "ResourcePrerequisite: " + req.Resource + " (" + FormatResourcePrereqQty(req) + ")");
                }
            }
        }

        private static void AppendViewerNationalProjectHistoryLine(AIEmpire viewer, StaticString familyName, List<string> lines)
        {
            if (viewer == null || viewer.NationalProjectsInfo.Data == null || viewer.NationalProjectsInfo.Length <= 0)
            {
                lines.Add("OwnProjectHistory: none observed for your empire.");
                return;
            }
            int limit = Math.Min(viewer.NationalProjectsInfo.Length, viewer.NationalProjectsInfo.Data.Length);
            bool found = false;
            for (int i = 0; i < limit; i++)
            {
                AINationalProjectInfo row = viewer.NationalProjectsInfo[i];
                if (row.EmpireIndex != viewer.EmpireIndex || row.Family != familyName || row.SimulationEntityGUID == 0UL)
                    continue;
                found = true;
                lines.Add("OwnProjectHistory: Level=" + row.Level.ToString(CultureInfo.InvariantCulture) +
                    " | ActiveSitePlaced=" + (row.IsDistrictPlacedOnTerrain ? "True" : "False") +
                    " | ExclusionRadius=" + row.ExclusionRadius.ToString(CultureInfo.InvariantCulture));
            }
            if (!found)
                lines.Add("OwnProjectHistory: no matching record observed.");
        }

        private static object TryGetViewerDepartmentOfScience(AIEmpire viewer)
        {
            if (viewer == null || FiProjDeptScience == null) return null;
            try
            {
                object simViewer = SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex);
                if (simViewer == null) return null;
                if (FiProjEmpireIndex == null || !(FiProjEmpireIndex.GetValue(simViewer) is int idx) || idx != viewer.EmpireIndex)
                    return null;
                return FiProjDeptScience.GetValue(simViewer);
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static bool? TryReadViewerConstructibleFlag(object deptScience, MethodInfo method, StaticString constructibleName)
        {
            if (deptScience == null || method == null || StaticString.IsNullOrEmpty(constructibleName))
                return null;
            try
            {
                object raw = method.Invoke(deptScience, new object[] { constructibleName });
                return raw is bool b ? (bool?)b : null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static AISettlement FindViewerSettlement(AIEmpire viewer, SimulationEntityGUID cityGuid)
        {
            if (viewer == null || viewer.Settlements == null || cityGuid == SimulationEntityGUID.Zero)
                return null;
            ulong targetGuid = (ulong)cityGuid;
            for (int i = 0; i < viewer.Settlements.Length; i++)
            {
                AISettlement s = viewer.Settlements[i];
                if (s != null && s.Empire != null && s.Empire.EmpireIndex == viewer.EmpireIndex &&
                    (ulong)s.SimulationEntityGUID == targetGuid)
                    return s;
            }
            return null;
        }

        private static void AppendContextCityStageAvailability(AISettlement city, string stageName, List<string> notes)
        {
            if (city == null || city.AvailableConstructions == null) return;
            int selected=-1;
            for (int i=0;i<city.AvailableConstructions.Length;i++)
            {
                var definition=city.AvailableConstructions[i].ConstructibleDefinition as NationalProjectDefinition;
                if (definition==null || definition.Name.ToString()!=stageName)continue;
                if (selected>=0)
                {
                    notes.Add("ContextCity: ambiguous project listing.");
                    return;
                }
                selected=i;
            }
            if (selected>=0)
            {
                var ac=city.AvailableConstructions[selected];
                decimal? cost=NativeValue.ExactPrice(ac.ProductionCost);
                string flags=NativeFlags.Describe(ac.FailureFlags);
                string full=NativeFlags.Describe(ac.FullFailureFlags);
                notes.Add("ContextCity(" + ((ulong)city.SimulationEntityGUID).ToString(CultureInfo.InvariantCulture) +
                    "): InCatalogue=True | IsAvailable=" + ac.IsAvailable.ToString() +
                    (cost.HasValue ? " | LiveProductionCost=" + cost.Value.ToString("G29", CultureInfo.InvariantCulture) : string.Empty) +
                    (!string.IsNullOrEmpty(flags) ? " | FailureFlags=" + flags : string.Empty) +
                    (!string.IsNullOrEmpty(full) ? " | FullFailureFlags=" + full : string.Empty));
                return;
            }
            notes.Add("ContextCity(" + ((ulong)city.SimulationEntityGUID).ToString(CultureInfo.InvariantCulture) + "): NotInCatalogue");
        }

        private static string FormatProjectLabel(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return string.Empty;
            string loc = ResolveUiTitleOrFallback(FindUiMapper(defName, null), defName);
            return string.IsNullOrEmpty(loc) || string.Equals(loc, defName, StringComparison.OrdinalIgnoreCase)
                ? defName
                : loc + " (" + defName + ")";
        }

        private static string FormatNullableBool(bool? flag)
        {
            return flag.HasValue ? (flag.Value ? "True" : "False") : "unknown";
        }
    }
}
