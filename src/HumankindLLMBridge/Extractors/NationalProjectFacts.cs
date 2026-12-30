using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AIProject=Amplitude.Mercury.Interop.AI.Data.NationalProjectInfo;
using UIProject=Amplitude.Mercury.Interop.NationalProjectInfo;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ReadNationalProjects(EmpireCompleteHumanView view,AIProject[] simulation,int length,
            UIProject[] presentation,int presentationLength)
        {
            int me=view.Meta.EmpireIndex;
            var projects=view.WondersAndProjects.NationalProjects;
            int? Site(int? tile)
            {
                if (!tile.HasValue || tile<0 || tile>=(long)view.Meta.WorldWidth*view.Meta.WorldHeight)return null;
                return view.Map?.ExploredHexTiles?.Any(h=>h.TileIndex==tile &&
                        (h.VisibilityState=="LiveVisible" || h.VisibilityState=="ExploredFogged" || h.VisibilityState=="Detected"))==true ||
                    view.Settlements.Any(s=>s.Districts.Any(d=>d.TileIndex==tile)) ? tile : null;
            }
            var ui=new Dictionary<ulong,UIProject>();
            bool hasL1=TryReadL1NationalProjectInfos(me,ui);
            if (!hasL1 && presentation!=null)
            {
                var repeated=new HashSet<ulong>();
                for (int i=0;i<presentationLength;i++)
                {
                    var row=presentation[i];
                    if (row.PoolAllocationIndex!=i || row.EmpireIndex!=me || row.SimulationEntityGUID==0)continue;
                    if (ui.ContainsKey(row.SimulationEntityGUID))repeated.Add(row.SimulationEntityGUID);
                    else ui.Add(row.SimulationEntityGUID,row);
                }
                foreach (var id in repeated)ui.Remove(id);
            }
            void Append(ulong id,AIProject? live,UIProject? history)
            {
                string family=live.HasValue?live.Value.Family.ToString():history?.NationalProjectFamily.ToString();
                if (string.IsNullOrEmpty(family))return;
                // The game writes Level and IterationCount from the same property.
                // Keep the latest owner-bound AI record if presentation is still on an older iteration.
                if (live.HasValue && history.HasValue && (history.Value.NationalProjectFamily.ToString()!=family ||
                    history.Value.IterationCount!=live.Value.Level || history.Value.DistrictGUID!=live.Value.DistrictGUID ||
                    history.Value.ExclusionRadius!=live.Value.ExclusionRadius ||
                    live.Value.IsDistrictPlacedOnTerrain!=(history.Value.EmpireWideConstructionPoolAllocationIndex>=0 &&
                        history.Value.DistrictGUID!=0) ||
                    live.Value.IsDistrictPlacedOnTerrain && history.Value.CurrentTileIndex!=live.Value.TileIndex))history=null;
                int? count=history.HasValue?SocietyRead.Count(history.Value.IterationCount):null;
                bool? placed=live?.IsDistrictPlacedOnTerrain;
                // AI records the active construction site. Presentation uses the
                // family's current world position. Neither is LastCompletionTileIndex.
                int? active=placed==true ? Site(live.Value.TileIndex) : null;
                int? current=history.HasValue && history.Value.EmpireWideConstructionPoolAllocationIndex>=0 &&
                    history.Value.DistrictGUID!=0 ? Site(history.Value.CurrentTileIndex) : null;
                int? selected=active??current;
                ulong? district=live?.DistrictGUID ?? history?.DistrictGUID;
                if (!selected.HasValue || district==0 || view.Settlements.SelectMany(s=>s.Districts)
                    .Count(d=>d.TileIndex==selected && d.DistrictGuid==district)!=1)
                {
                    district=null;
                    active=null;
                    current=null;
                }
                projects.Add(new NationalProjectDto
                {
                    Guid=id,Family=family,EmpireIndex=me,IsOwnEmpire=true,
                    Level=live.HasValue?SocietyRead.Count(live.Value.Level):null,
                    IterationCount=count,CurrentTileIndex=current,TileIndex=active,
                    LastCompletionTileIndex=count>0 ? Site(history?.LastCompletionTileIndex) : null,
                    IsPlacedOnTerrain=placed,DistrictGuid=district,
                    ExclusionRadius=live.HasValue?SocietyRead.Count(live.Value.ExclusionRadius):
                        history.HasValue?SocietyRead.Count(history.Value.ExclusionRadius):null
                });
            }
            if (simulation!=null)
            {
                var emittedGuids=new HashSet<ulong>();
                foreach (var rows in simulation.Take(length).Where(x=>x.EmpireIndex==me && x.SimulationEntityGUID!=0)
                    .GroupBy(x=>x.SimulationEntityGUID))
                {
                    if (rows.Count()!=1)continue;
                    emittedGuids.Add(rows.Key);
                    Append(rows.Key,rows.Single(),ui.TryGetValue(rows.Key,out var info)?info:(UIProject?)null);
                }
                if (hasL1)
                {
                    foreach (var pair in ui)
                    {
                        if (!emittedGuids.Contains(pair.Key))
                            Append(pair.Key,null,pair.Value);
                    }
                }
            }
            else foreach (var pair in ui)Append(pair.Key,null,pair.Value);
            try { ReadNationalProjectDefinitions(view,me); }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        private static class ProjectScience
        {
            private static readonly Type Science=FiSimMajorDeptScience?.FieldType;
            internal static readonly FieldInfo Definitions=Science?.GetField("ConstructibleDefinitions",
                BindingFlags.Public|BindingFlags.Static);
            internal static readonly MethodInfo Unlocked=Read("IsConstructibleUnlocked");
            internal static readonly MethodInfo Forbidden=Read("IsConstructibleForbidden");
            private static MethodInfo Read(string name)=>Science?.GetMethod(name,
                BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(StaticString)},null);

            private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
            private static readonly Type WorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
            private static readonly Type MajorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            private static readonly Type NatProjType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NationalProject");
            private static readonly Type DistrictType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
            private static readonly Type SimEvalType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");
            internal static readonly FieldInfo SandboxWorld = SandboxType == null ? null : AccessTools.Field(SandboxType, "World");
            internal static readonly FieldInfo WorldNatProjInfo = WorldType == null ? null : AccessTools.Field(WorldType, "NationalProjectInfo");
            internal static readonly FieldInfo MajorNatProjects = MajorType == null ? null : AccessTools.Field(MajorType, "NationalProjects");
            internal static readonly MethodInfo GetNationalProject = MajorType == null ? null : AccessTools.Method(MajorType, "GetNationalProject", new[] { typeof(StaticString) });
            internal static readonly FieldInfo NpMajorEmpire = NatProjType == null ? null : AccessTools.Field(NatProjType, "MajorEmpire");
            internal static readonly PropertyInfo NpMajorEntity = NpMajorEmpire == null ? null : NpMajorEmpire.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
            internal static readonly FieldInfo NpFamily = NatProjType == null ? null : AccessTools.Field(NatProjType, "NationalProjectFamily");
            internal static readonly FieldInfo NpGuid = NatProjType == null ? null : AccessTools.Field(NatProjType, "GUID");
            internal static readonly FieldInfo NpExclusionRadius = NatProjType == null ? null : AccessTools.Field(NatProjType, "ExclusionRadius");
            internal static readonly FieldInfo NpPoolIndex = NatProjType == null ? null : AccessTools.Field(NatProjType, "PoolAllocationIndex");
            internal static readonly FieldInfo NpWorldPos = NatProjType == null ? null : AccessTools.Field(NatProjType, "WorldPosition");
            internal static readonly FieldInfo NpEwcPoolIndex = NatProjType == null ? null : AccessTools.Field(NatProjType, "EmpireWideConstructionPoolAllocationIndex");
            internal static readonly FieldInfo NpLastCompletionTile = NatProjType == null ? null : AccessTools.Field(NatProjType, "LastCompletionTileIndex");
            internal static readonly FieldInfo NpIterationCount = NatProjType == null ? null : AccessTools.Field(NatProjType, "IterationCount");
            internal static readonly FieldInfo NpDistrict = NatProjType == null ? null : AccessTools.Field(NatProjType, "District");
            internal static readonly PropertyInfo NpDistrictEntity = NpDistrict == null ? null : NpDistrict.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
            internal static readonly FieldInfo DistrictGuid = DistrictType == null ? null : AccessTools.Field(DistrictType, "GUID");
            internal static readonly FieldInfo IterationCountZero = SimEvalType == null ? null : AccessTools.Field(SimEvalType, "IterationCountZero");
        }

        // Synchronous L1 reader for MajorEmpire.NationalProjects + Sandbox.World.NationalProjectInfo
        // (matching NationalProject.OnBeforeSynchronization) so ZeroRender 1Hz PresentationData lag
        // never drops newly started mid-turn national projects.
        private static bool TryReadL1NationalProjectInfos(int viewer, Dictionary<ulong, UIProject> target)
        {
            if (viewer < 0 || target == null || !Amplitude.Mercury.Sandbox.SandboxManager.IsStarted)
                return false;
            bool readAnyL1 = false;
            var repeated = new HashSet<ulong>();
            try
            {
                object actor = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (actor != null && ProjectScience.MajorNatProjects != null &&
                    ProjectScience.NpGuid != null && ProjectScience.NpFamily != null)
                {
                    var simList = SandboxAccess.ReadReferenceCollection(ProjectScience.MajorNatProjects.GetValue(actor));
                    var temp = new Dictionary<ulong, UIProject>();
                    bool stable = true;
                    for (int i = 0; i < simList.Count; i++)
                    {
                        object np = simList[i];
                        if (np == null) continue;
                        object majRef = ProjectScience.NpMajorEmpire?.GetValue(np);
                        object majEnt = majRef != null ? ProjectScience.NpMajorEntity?.GetValue(majRef, null) : null;
                        if (!ReferenceEquals(majEnt, actor)) { stable = false; break; }
                        if (!(ProjectScience.NpGuid.GetValue(np) is SimulationEntityGUID simGuid) || (ulong)simGuid == 0UL)
                            continue;
                        ulong guid = (ulong)simGuid;
                        if (!(ProjectScience.NpFamily.GetValue(np) is StaticString family) || StaticString.IsNullOrEmpty(family))
                            continue;
                        int iterCount = int.MinValue;
                        if (ProjectScience.NpIterationCount?.GetValue(np) is EditableProperty iterProp)
                            iterCount = (int)iterProp.Value;
                        int ewcIdx = ProjectScience.NpEwcPoolIndex?.GetValue(np) is int ei ? ei : int.MinValue;
                        int exclRad = ProjectScience.NpExclusionRadius?.GetValue(np) is int er ? er : int.MinValue;
                        int lastTile = ProjectScience.NpLastCompletionTile?.GetValue(np) is int lt ? lt : int.MinValue;
                        int poolIdx = ProjectScience.NpPoolIndex?.GetValue(np) is int pi ? pi : int.MinValue;
                        int curTile = int.MinValue;
                        if (ProjectScience.NpWorldPos?.GetValue(np) is Amplitude.Mercury.WorldPosition wp && wp.IsWorldPositionValid())
                            curTile = wp.ToTileIndex();
                        ulong distGuid = 0UL;
                        object distRef = ProjectScience.NpDistrict?.GetValue(np);
                        object distEnt = distRef != null ? ProjectScience.NpDistrictEntity?.GetValue(distRef, null) : null;
                        if (distEnt != null && ProjectScience.DistrictGuid?.GetValue(distEnt) is SimulationEntityGUID dg)
                            distGuid = (ulong)dg;

                        var row = new UIProject
                        {
                            PoolAllocationIndex = poolIdx,
                            NationalProjectFamily = family,
                            SimulationEntityGUID = guid,
                            EmpireIndex = viewer,
                            IterationCount = iterCount,
                            EmpireWideConstructionPoolAllocationIndex = ewcIdx,
                            DistrictGUID = distGuid,
                            CurrentTileIndex = curTile,
                            LastCompletionTileIndex = lastTile,
                            ExclusionRadius = exclRad
                        };
                        if (temp.ContainsKey(guid)) repeated.Add(guid);
                        else temp[guid] = row;
                    }
                    if (stable && ReferenceEquals(actor, SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    {
                        foreach (var kv in temp)
                        {
                            if (!repeated.Contains(kv.Key))
                                target[kv.Key] = kv.Value;
                        }
                        readAnyL1 = true;
                    }
                }
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
            }

            try
            {
                if (ProjectScience.SandboxWorld != null && ProjectScience.WorldNatProjInfo != null)
                {
                    object simWorld = ProjectScience.SandboxWorld.GetValue(null);
                    var pool = simWorld != null
                        ? ProjectScience.WorldNatProjInfo.GetValue(simWorld) as Amplitude.Mercury.PoolAllocator<UIProject>
                        : null;
                    if (pool != null && pool.Capacity >= 0 && pool.Frame >= 0)
                    {
                        int frame0 = pool.Frame;
                        int cap = pool.Capacity;
                        var poolRows = new Dictionary<ulong, UIProject>();
                        var poolRepeated = new HashSet<ulong>();
                        for (int i = 0; i < cap; i++)
                        {
                            var row = pool[i];
                            if (row.PoolAllocationIndex != i || row.EmpireIndex != viewer || row.SimulationEntityGUID == 0UL)
                                continue;
                            if (poolRows.ContainsKey(row.SimulationEntityGUID))
                                poolRepeated.Add(row.SimulationEntityGUID);
                            else
                                poolRows[row.SimulationEntityGUID] = row;
                        }
                        if (pool.Frame == frame0)
                        {
                            foreach (var kv in poolRows)
                            {
                                if (!poolRepeated.Contains(kv.Key) && !repeated.Contains(kv.Key) && !target.ContainsKey(kv.Key))
                                    target[kv.Key] = kv.Value;
                            }
                            readAnyL1 = true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
            }

            return readAnyL1;
        }

        // Synchronous L1 exclusion radius evaluator matching DefinitionInspector.Projects.cs:269-340
        // (live MajorEmpire.GetNationalProject(family).ExclusionRadius with SimulationEvaluator.IterationCountZero fallback).
        // Never touches 1Hz PresentationData so ZeroRender always returns authoritative radii.
        internal static int? EvaluateNationalProjectExclusionRadiusL1(NationalProjectDefinition stage, int viewer)
        {
            return EvaluateNationalProjectExclusionRadiusCore(stage, viewer, true);
        }

        private static int? EvaluateNationalProjectExclusionRadiusCore(
            NationalProjectDefinition stage, int viewer, bool allowSyncRpnDispatch)
        {
            if (stage == null || viewer < 0 || StaticString.IsNullOrEmpty(stage.Family))
                return null;
            if (ProjectScience.GetNationalProject == null)
                return null;
            try
            {
                object actor = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (actor == null) return null;

                int resolved;
                object simProj = ProjectScience.GetNationalProject.Invoke(actor, new object[] { stage.Family });
                if (simProj != null)
                {
                    object majorRef = ProjectScience.NpMajorEmpire?.GetValue(simProj);
                    object majorEntity = majorRef != null ? ProjectScience.NpMajorEntity?.GetValue(majorRef, null) : null;
                    if (!ReferenceEquals(majorEntity, actor) ||
                        !(ProjectScience.NpFamily?.GetValue(simProj) is StaticString simFam) || simFam != stage.Family ||
                        !(ProjectScience.NpGuid?.GetValue(simProj) is SimulationEntityGUID simGuid) || (ulong)simGuid == 0UL ||
                        !(ProjectScience.NpExclusionRadius?.GetValue(simProj) is int simRad) || simRad < 0 || simRad == int.MaxValue)
                        return null;
                    resolved = simRad;
                }
                else
                {
                    if (StaticString.IsNullOrEmpty(stage.ExclusionRadiusRpnReference.ElementName))
                        return null;
                    if (!allowSyncRpnDispatch && !MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
                        return null;
                    if (ProjectScience.IterationCountZero == null)
                        return null;
                    var iterZero = ProjectScience.IterationCountZero.GetValue(null) as FixedPoint[];
                    if (iterZero == null || iterZero.Length == 0) return null;
                    if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                            () => (int)SimulationController.ExecuteRpnDefintion(stage.ExclusionRadiusRpnReference, null, null, iterZero),
                            out int initial) ||
                        initial < 0 || initial == int.MaxValue)
                        return null;
                    resolved = initial;
                }

                if (!ReferenceEquals(actor, SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    return null;
                return resolved;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        private static void ReadNationalProjectDefinitions(EmpireCompleteHumanView view,int me)
        {
            var wp=view.WondersAndProjects;
            if (!(ProjectScience.Definitions?.GetValue(null) is ConstructibleDefinition[] catalog))return;
            var definitions=new Dictionary<string,NationalProjectDefinition>(StringComparer.Ordinal);
            var ambiguous=new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in catalog.OfType<NationalProjectDefinition>())
            {
                if (d.IsObsolete || d.IsScenarioObsolete || StaticString.IsNullOrEmpty(d.Name) ||
                    StaticString.IsNullOrEmpty(d.Family) || d.Name==d.Family || !ActiveContent(d.DLCPrerequisite))continue;
                string name=d.Name.ToString();
                if (definitions.ContainsKey(name))ambiguous.Add(name);
                else definitions.Add(name,d);
            }
            foreach (var name in ambiguous)definitions.Remove(name);
            if (definitions.Count==0)return;
            var owner=SandboxAccess.TryGetSimMajorEmpire(me);
            object science=owner!=null && HarmonyLib.AccessTools.Field(owner.GetType(),"Index")?.GetValue(owner) is int index &&
                index==me ? FiSimMajorDeptScience.GetValue(owner) : null;
            bool? Flag(MethodInfo method,StaticString name)
            {
                if (method==null || science==null)return null;
                try { return method.Invoke(science,new object[]{name}) as bool?; }
                catch (Exception) { SocietyRead.Unavailable();return null; }
            }
            bool onSandboxSync = MetaEraL1Facts.IsOnSandboxSyncThreadSafe();
            foreach (var pair in definitions)
            {
                var d=pair.Value;
                string family=d.Family.ToString();
                int? exclusionRadius = EvaluateNationalProjectExclusionRadiusCore(d, me, onSandboxSync);
                decimal? productionCostExact = null;
                if (onSandboxSync && SandboxWondersL1Access.TryGetEmpireWideConstructionCost(me, d, out var exactCost))
                    productionCostExact = exactCost;
                else if (!onSandboxSync && SandboxCostCache.TryGetEwcProductionCost(me, pair.Key, out var cachedCost))
                    productionCostExact = cachedCost;
                var stage=new NationalProjectDefinitionDto
                {
                    ViewerEmpireIndex=me,Family=family,DefinitionName=pair.Key,
                    NationalProjectLevel=SocietyRead.Count(d.NationalProjectLevel),
                    NeedToBeUnlocked=d.NeedToBeUnlocked,LockOnCompletion=d.LockOnCompletion,
                    CanBuildProjectSite=d.CanBuildProjectSite,
                    IsUnlocked=Flag(ProjectScience.Unlocked,d.Name),IsForbidden=Flag(ProjectScience.Forbidden,d.Name),
                    ExclusionRadius=exclusionRadius,
                    ProductionCostExact=productionCostExact
                };
                var next=d.NextProject.ElementName;
                if (StaticString.IsNullOrEmpty(next))stage.HasNextProject=false;
                else if (definitions.TryGetValue(next.ToString(),out var successor) && successor.Family.ToString()==family)
                {
                    stage.HasNextProject=true;
                    stage.NextProjectDefinitionName=successor.Name.ToString();
                }
                wp.NationalProjectDefinitions.Add(stage);
            }
        }
    }
}
