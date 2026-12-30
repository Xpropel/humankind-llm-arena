using System;
using System.Linq;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // EmpireInfo.Synchronize uses DepartmentOfScience.ComputeTechnologiesCountByTechnologyState.
        // Synchronous L1 invokes that exact read-only method on the verified viewer's DepartmentOfScience
        // (eliminating ZeroRender 1Hz PresentationData lag), falling back to EmpireInfo only when L1
        // is unavailable. The AI planning list has a separate lifetime. A stale UI or an internal
        // definition must not introduce an extra available item into the player's ledger.
        private static int? ReadAvailableTechnologyCount(EmpireCompleteHumanView view,AIEmpire me)
        {
            try
            {
                var m=view.Meta;
                var t=view.Technology;
                var game=AISnapshots.Game;
                if(game==null || !me.IsAlive || !m.IsAlive || m.EmpireIndex!=me.EmpireIndex ||
                    m.EmpireGuid==0 || (ulong)me.SimulationEntityGUID!=m.EmpireGuid ||
                    m.Turn!=game.Turn || m.SandboxFrame!=game.SandboxFrame || !ReferenceEquals(game,AISnapshots.Game) ||
                    t.AllTechnologies.Count==0 ||
                    t.AllTechnologies.Any(n=>string.IsNullOrEmpty(n.DefinitionName) || string.IsNullOrEmpty(n.State)) ||
                    t.AllTechnologies.Select(n=>n.DefinitionName).Distinct(StringComparer.Ordinal).Count()!=t.AllTechnologies.Count)
                    return null;

                bool hasL1Counts=TryReadL1TechnologyCounts(m,out int l1Available,out int l1Researched,out bool l1Ready);
                if(l1Ready)
                {
                    if(!hasL1Counts || l1Researched<0 || l1Researched!=t.CompletedCount || l1Available<0 ||
                        t.AllTechnologies.Count(n=>n.State=="Completed")!=l1Researched ||
                        t.AllTechnologies.Count(n=>n.State=="Available")!=l1Available ||
                        !ReferenceEquals(game,AISnapshots.Game) || game.Turn!=m.Turn || game.SandboxFrame!=m.SandboxFrame)
                        return null;
                    return l1Available;
                }

                var data=Snapshots.GameSnapshot?.PresentationData;
                if(data==null || data.CurrentTurn!=m.Turn)return null;
                var who=TryGetEmpireInfo(data,m.EmpireIndex);
                if(!who.HasValue)return null;
                var ui=who.Value;
                if(!ui.IsAlive || ui.EmpireIndex!=m.EmpireIndex || (ulong)ui.SimulationEntityGuid!=m.EmpireGuid ||
                    ui.ResearchedTechnologiesCount<0 || ui.ResearchedTechnologiesCount!=t.CompletedCount ||
                    ui.AvailableTechnologiesCount<0 ||
                    t.AllTechnologies.Count(n=>n.State=="Completed")!=ui.ResearchedTechnologiesCount ||
                    t.AllTechnologies.Count(n=>n.State=="Available")!=ui.AvailableTechnologiesCount)return null;
                if(!ReferenceEquals(game,AISnapshots.Game) || !ReferenceEquals(data,Snapshots.GameSnapshot?.PresentationData) ||
                    data.CurrentTurn!=m.Turn || game.Turn!=m.Turn || game.SandboxFrame!=m.SandboxFrame)return null;
                return ui.AvailableTechnologiesCount;
            }
            catch(Exception) { SocietyRead.Unavailable(); return null; }
        }

        private static bool TryReadL1TechnologyCounts(
            TurnMetaAndVictoryState m,out int available,out int researched,out bool l1Ready)
        {
            available=-1;
            researched=-1;
            l1Ready=false;
            if(!SandboxManager.IsStarted || SimMajorEmpireFactsType==null || FiSimMajorDeptScience==null ||
                ScienceCensus.ComputeCount==null || ScienceCensus.Guid==null || ScienceCensus.Index==null ||
                ScienceCensus.IsAlive==null || ScienceCensus.AgencyEmpire==null || ResearchFields.Owner==null)
                return false;

            object simMajor=SandboxAccess.TryGetSimMajorEmpire(m.EmpireIndex);
            if(simMajor==null || !SimMajorEmpireFactsType.IsInstanceOfType(simMajor) ||
                !(ScienceCensus.IsAlive.GetValue(simMajor) is true) ||
                !(ScienceCensus.Index.GetValue(simMajor) is int simIndex) || simIndex!=m.EmpireIndex ||
                !(ScienceCensus.Guid.GetValue(simMajor) is SimulationEntityGUID simGuid) ||
                (ulong)simGuid!=m.EmpireGuid)
                return false;

            object science=FiSimMajorDeptScience.GetValue(simMajor);
            if(science==null || ScienceCensus.AgencyDisposed?.GetValue(science) is true ||
                !ReferenceEquals(ScienceCensus.AgencyEmpire.GetValue(science),simMajor) ||
                !ReferenceEquals(ResearchFields.Owner.GetValue(science),simMajor))
                return false;

            l1Ready=true;
            if(!(ScienceCensus.ComputeCount.Invoke(science,new object[]{TechnologyStates.Available}) is int avail) ||
                !(ScienceCensus.ComputeCount.Invoke(science,new object[]{TechnologyStates.Completed}) is int done) ||
                !ReferenceEquals(simMajor,SandboxAccess.TryGetSimMajorEmpire(m.EmpireIndex)) ||
                !ReferenceEquals(science,FiSimMajorDeptScience.GetValue(simMajor)))
                return false;
            available=avail;
            researched=done;
            return true;
        }

        private static class ScienceCensus
        {
            private static FieldInfo Field(Type t,string name) => t==null ? null : AccessTools.Field(t,name);
            private static readonly Type SimEntityType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
            private static readonly Type SimEmpireType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            private static readonly Type SimAgencyType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
            internal static readonly FieldInfo Guid=Field(SimEntityType,"GUID");
            internal static readonly FieldInfo Index=Field(SimEmpireType,"Index");
            internal static readonly FieldInfo IsAlive=Field(SimEmpireType,"IsAlive");
            internal static readonly FieldInfo AgencyEmpire=Field(SimAgencyType,"Empire");
            internal static readonly FieldInfo AgencyDisposed=Field(SimAgencyType,"disposed");
            internal static readonly MethodInfo ComputeCount=SimDeptScienceFactsType?.GetMethod(
                "ComputeTechnologiesCountByTechnologyState",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,
                new[]{typeof(TechnologyStates)},null);
            internal static readonly MethodInfo Finished=SimDeptScienceFactsType?.GetMethod(
                "AreAllTechnologyResearched",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,
                Type.EmptyTypes,null);
            internal static readonly PropertyInfo Length=ScienceAccess.Technologies?.FieldType.GetProperty("Length");
        }

        // Independently reads native AreAllTechnologyResearched() from the viewer's
        // DepartmentOfScience so AllTechnologiesResearched is populated even on AI-queue fallback.
        private static void ReadTechnologyCompletion(EmpireCompleteHumanView view, int seat, object owner, object science)
        {
            try
            {
                var t = view?.Technology;
                if (t == null || t.AllTechnologiesResearched.HasValue || seat < 0 ||
                    view.Meta?.EmpireIndex != seat || owner == null || science == null ||
                    FiSimMajorDeptScience == null || ScienceAccess.Technologies == null ||
                    ScienceAccess.Data == null || ScienceAccess.Definition == null ||
                    ScienceAccess.State == null || ScienceAccess.Enqueued == null) return;
                if (!ReferenceEquals(owner, SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                    !ReferenceEquals(owner, ResearchFields.Owner?.GetValue(science)) ||
                    !ReferenceEquals(science, FiSimMajorDeptScience.GetValue(owner)) ||
                    !(ScienceAccess.Data.GetValue(ScienceAccess.Technologies.GetValue(science)) is Array techs))
                    return;
                var unique = t.AllTechnologies
                    .Where(n => n != null && !string.IsNullOrEmpty(n.DefinitionName))
                    .GroupBy(n => n.DefinitionName, StringComparer.Ordinal)
                    .Where(g => g.Count() == 1)
                    .Select(g => g.First())
                    .ToArray();
                bool Bound() => view.Meta.EmpireIndex == seat &&
                    AISnapshots.Game.SandboxFrame == view.Meta.SandboxFrame &&
                    ReferenceEquals(owner, SandboxAccess.TryGetSimMajorEmpire(seat)) &&
                    ReferenceEquals(owner, ResearchFields.Owner?.GetValue(science)) &&
                    ReferenceEquals(science, FiSimMajorDeptScience.GetValue(owner)) &&
                    ReferenceEquals(techs, ScienceAccess.Data.GetValue(ScienceAccess.Technologies.GetValue(science)));
                ReadTechnologyCompletion(view, science, techs, unique, Bound);
            }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        // The game tests the logical technology table and ignores invisible definitions.
        // Only its boolean verdict can establish completion. A truncated list cannot.
        private static void ReadTechnologyCompletion(EmpireCompleteHumanView view,object science,
            Array techs,TechnologyNodeDto[] unique,Func<bool> bound)
        {
            try
            {
                var t=view.Technology;
                if(!bound() || unique.Length==0 || unique.Length!=t.AllTechnologies.Count ||
                    !(ScienceCensus.Length?.GetValue(ScienceAccess.Technologies.GetValue(science),null) is int count) ||
                    count<=0 || count>techs.Length || ScienceCensus.Finished==null)return;
                bool deptQueue = t.QueueSource == ResearchVisibility.Department;
                var remaining=unique.ToDictionary(x=>x.DefinitionName,StringComparer.Ordinal);
                for(int i=0;i<count;i++)
                {
                    var row=techs.GetValue(i);
                    if(!(ScienceAccess.Definition.GetValue(row) is TechnologyDefinition definition))return;
                    if(definition.Visibility==0)continue;
                    string name=definition.Name.ToString();
                    if(!remaining.TryGetValue(name,out var node) ||
                        node.State!=ScienceAccess.State.GetValue(row)?.ToString() ||
                        !(ScienceAccess.Enqueued.GetValue(row) is bool queued) ||
                        (deptQueue && node.IsInQueue!=queued))return;
                    remaining.Remove(name);
                }
                if(remaining.Count!=0 || !bound() ||
                    !(ScienceCensus.Finished.Invoke(science,null) is bool complete) || !bound() ||
                    !ResearchVisibility.CompletionMatches(view,complete))return;
                t.AllTechnologiesResearched=complete;
            }
            catch(Exception) { SocietyRead.Unavailable(); }
        }
    }
}
