using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Collections;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Same read-only check used by UpdateTechnologiesState. A list of
        // parent names is not the department's verdict. Do not infer a truth
        // value when a definition cannot be read or a different state is live.
        private static class ScienceAccess
        {
            private static readonly Type Science=FiSimMajorDeptScience?.FieldType;
            internal static readonly MethodInfo Prerequisite=Science?.GetMethod("CheckTechnologyPrerequisite",
                BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(TechnologyPrerequisite)},null);
            internal static readonly FieldInfo Technologies=Science?.GetField("Technologies");
            internal static readonly FieldInfo Data=Technologies?.FieldType.GetField("Data");
            private static readonly Type Item=Data?.FieldType.GetElementType();
            internal static readonly FieldInfo Definition=Item?.GetField("TechnologyDefinition");
            internal static readonly FieldInfo EraIndex=Item?.GetField("EraIndex");
            internal static readonly FieldInfo State=Item?.GetField("TechnologyState");
            internal static readonly FieldInfo Cost=Item?.GetField("Cost");
            internal static readonly FieldInfo InvestedResource=Item?.GetField("InvestedResource");
            internal static readonly FieldInfo Unlocks=Item?.GetField("UnlockInfo");
            internal static readonly FieldInfo Contributors=Item?.GetField("OtherEmpireContributingFlag");
            internal static readonly FieldInfo Enqueued=Item?.GetField("IsInQueue");
            internal static readonly FieldInfo TechnologicalEras=Science?.GetField("TechnologicalEras");
            internal static readonly FieldInfo TechnologicalErasData=TechnologicalEras?.FieldType.GetField("Data");
            private static readonly Type EraItem=TechnologicalErasData?.FieldType.GetElementType();
            internal static readonly FieldInfo EraState=EraItem?.GetField("TechnologicalEraState");
            internal static readonly FieldInfo EraDefinition=EraItem?.GetField("EraDefinition");
            internal static readonly FieldInfo Queue=Science?.GetField("TechnologyQueue");
            internal static readonly FieldInfo Indices=Queue?.FieldType.GetField("TechnologyIndices");
            internal static readonly FieldInfo Links=Queue?.FieldType.GetField("QueuedTechnologyConstraints");
            private static readonly Type Link=Links?.FieldType.GetGenericArguments().FirstOrDefault();
            internal static readonly FieldInfo Parent=Link?.GetField("ParentTechnologyIndex");
            internal static readonly FieldInfo Child=Link?.GetField("ChildTechnologyIndex");
            internal static readonly FieldInfo ArmySlotUnlocks=Science?.GetField("ArmyUnitSlotUnlockInfo",
                BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
        }

        private static string FormatViewerUnlock(TechnologyUnlockDto row)
        {
            if (row==null || string.IsNullOrEmpty(row.UnlockElementName)) return null;
            string name = row.UnlockElementName;
            if (row.UnlockType==nameof(Amplitude.Mercury.Simulation.UnlockTypes.Constructible))
            {
                string loc = LocalizationResolver.LocalizeConstructible(new StaticString(name));
                return !string.IsNullOrEmpty(loc) && !string.Equals(loc, name, StringComparison.OrdinalIgnoreCase) && !loc.StartsWith("%", StringComparison.Ordinal)
                    ? loc + " (" + name + ")" : name;
            }
            if (row.UnlockType==nameof(Amplitude.Mercury.Simulation.UnlockTypes.Resource))
            {
                string loc = LocalizationResolver.Localize(new StaticString(name));
                return !string.IsNullOrEmpty(loc) && !string.Equals(loc, name, StringComparison.OrdinalIgnoreCase) && !loc.StartsWith("%", StringComparison.Ordinal)
                    ? "Resource: " + loc + " (" + name + ")" : "Resource: " + name;
            }
            if (row.UnlockType==nameof(Amplitude.Mercury.Simulation.UnlockTypes.Action))
                return "Action: " + name;
            return string.IsNullOrEmpty(row.UnlockType) ? name : row.UnlockType + ": " + name;
        }

        private static Dictionary<string, List<string>> ReadArmySlotLabelsByTech()
        {
            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var rows = ScienceAccess.ArmySlotUnlocks?.GetValue(null) as ArmyUnitSlotUnlockInfo[];
            if (rows == null) return map;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row.UnlockedByDatatableElementType == null ||
                    !typeof(TechnologyDefinition).IsAssignableFrom(row.UnlockedByDatatableElementType) ||
                    StaticString.IsNullOrEmpty(row.UnlockedByDatatableElementName))
                    continue;
                string techName = row.UnlockedByDatatableElementName.ToString();
                string slotLabel = !StaticString.IsNullOrEmpty(row.UnlockedBySubElementName)
                    ? row.UnlockedBySubElementName.ToString()
                    : (row.EraIndex >= 0 ? "Era" + row.EraIndex : "ArmySlot");
                if (!map.TryGetValue(techName, out var list))
                {
                    list = new List<string>(2);
                    map[techName] = list;
                }
                if (!list.Contains(slotLabel)) list.Add(slotLabel);
            }
            return map;
        }

        // Interop.TechnologyInfo.Synchronize copies this exact array from the
        // selected major empire's Simulation.Technology, including repeated entries.
        private static List<TechnologyUnlockDto> ReadUnlockList(UnlockInfo[] input)
        {
            if(input==null)return null;
            var output=new List<TechnologyUnlockDto>(input.Length);
            foreach(var row in input)
                output.Add(new TechnologyUnlockDto{
                    UnlockType=row.UnlockType.ToString(),UnlockCategory=row.UnlockCategory.ToString(),
                    UnlockElementName=row.UnlockElementName.ToString(),Amount=NativeValue.Exact(row.Amount)});
            return output;
        }

        private struct L1TechnologyRow
        {
            internal TechnologyDefinition Definition;
            internal int EraIndex;
            internal string State;
            internal FixedPoint Cost;
            internal FixedPoint InvestedResource;
        }

        private static bool TryReadL1TechnologiesAndEras(
            int seat,
            out List<L1TechnologyRow> l1Techs,
            out List<TechnologyEraStateDto> l1Eras)
        {
            l1Techs = null;
            l1Eras = null;
            if (seat < 0 || FiSimMajorDeptScience == null ||
                ScienceAccess.Technologies == null || ScienceAccess.Data == null ||
                ScienceAccess.Definition == null || ScienceAccess.EraIndex == null ||
                ScienceAccess.State == null || ScienceAccess.Cost == null ||
                ScienceAccess.InvestedResource == null)
            {
                return false;
            }
            try
            {
                var owner = SandboxAccess.TryGetSimMajorEmpire(seat);
                var science = owner == null ? null : FiSimMajorDeptScience.GetValue(owner);
                if (science == null || !ReferenceEquals(ResearchFields.Owner?.GetValue(science), owner))
                    return false;

                var techBox = ScienceAccess.Technologies.GetValue(science);
                if (!(ScienceAccess.Data.GetValue(techBox) is Array techs))
                    return false;

                var rows = new List<L1TechnologyRow>(techs.Length);
                for (int i = 0; i < techs.Length; i++)
                {
                    object item = techs.GetValue(i);
                    if (item == null) continue;
                    var def = ScienceAccess.Definition.GetValue(item) as TechnologyDefinition;
                    if (def == null) continue;
                    if (!(ScienceAccess.EraIndex.GetValue(item) is int eraIdx) ||
                        !(ScienceAccess.Cost.GetValue(item) is FixedPoint cost) ||
                        !(ScienceAccess.InvestedResource.GetValue(item) is FixedPoint invested))
                    {
                        l1Techs = null;
                        l1Eras = null;
                        return false;
                    }
                    string state = ScienceAccess.State.GetValue(item)?.ToString() ?? string.Empty;
                    rows.Add(new L1TechnologyRow
                    {
                        Definition = def,
                        EraIndex = eraIdx,
                        State = state,
                        Cost = cost,
                        InvestedResource = invested
                    });
                }
                l1Techs = rows;

                if (ScienceAccess.TechnologicalEras != null && ScienceAccess.TechnologicalErasData != null &&
                    ScienceAccess.EraState != null && ScienceAccess.EraDefinition != null)
                {
                    var eraBox = ScienceAccess.TechnologicalEras.GetValue(science);
                    if (ScienceAccess.TechnologicalErasData.GetValue(eraBox) is Array eras && eras.Length > 0)
                    {
                        var eraRows = new List<TechnologyEraStateDto>(eras.Length);
                        for (int i = 0; i < eras.Length; i++)
                        {
                            object eraItem = eras.GetValue(i);
                            if (eraItem == null) continue;
                            var eraDef = ScienceAccess.EraDefinition.GetValue(eraItem) as EraDefinition;
                            string eraDefName = eraDef != null && !StaticString.IsNullOrEmpty(eraDef.Name)
                                ? eraDef.Name.ToString()
                                : string.Empty;
                            string eraLoc = eraDef != null && !StaticString.IsNullOrEmpty(eraDef.Name)
                                ? LocalizationResolver.Localize(eraDef.Name)
                                : string.Empty;
                            int eraIndex = eraDef != null && eraDef.EraIndex >= 0 ? eraDef.EraIndex : i;
                            string eraState = ScienceAccess.EraState.GetValue(eraItem)?.ToString() ?? string.Empty;
                            if (string.IsNullOrEmpty(eraDefName) && string.IsNullOrEmpty(eraState)) continue;
                            eraRows.Add(new TechnologyEraStateDto
                            {
                                EraIndex = eraIndex,
                                EraDefinitionName = eraDefName,
                                LocalizedName = eraLoc,
                                State = eraState
                            });
                        }
                        l1Eras = eraRows;
                    }
                }
                return true;
            }
            catch
            {
                l1Techs = null;
                l1Eras = null;
                return false;
            }
        }

        private static void ReadPlayerScience(EmpireCompleteHumanView view,int seat)
        {
            if (seat<0 || view?.Meta?.EmpireIndex!=seat || view.Technology==null ||
                FiSimMajorDeptScience==null)return;
            try
            {
                var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
                var science=owner==null?null:FiSimMajorDeptScience.GetValue(owner);
                if (science==null || !ReferenceEquals(ResearchFields.Owner?.GetValue(science),owner) ||
                    !(ScienceAccess.Data?.GetValue(ScienceAccess.Technologies.GetValue(science)) is Array techs) ||
                    ScienceAccess.Definition==null || ScienceAccess.State==null || ScienceAccess.Enqueued==null)return;
                TechnologyDefinition Definition(object row)=>ScienceAccess.Definition.GetValue(row) as TechnologyDefinition;
                var names=new Dictionary<string,int>(StringComparer.Ordinal);
                for(int i=0;i<techs.Length;i++)
                {
                    var definition=Definition(techs.GetValue(i));
                    string key=definition?.Name.ToString();
                    if(!string.IsNullOrEmpty(key))names[key]=names.ContainsKey(key)?-1:i;
                }
                var t=view.Technology;
                var visible=new HashSet<string>(t.AllTechnologies.Select(x=>x.DefinitionName),StringComparer.Ordinal);
                var slotsByTech = ReadArmySlotLabelsByTech();
                var unique=t.AllTechnologies.GroupBy(n=>n.DefinitionName,StringComparer.Ordinal)
                    .Where(g=>g.Count()==1).Select(g=>g.First()).ToArray();
                foreach(var n in unique)
                {
                    if(string.IsNullOrEmpty(n.DefinitionName) ||
                        !names.TryGetValue(n.DefinitionName,out int i) || i<0)continue;
                    var item=techs.GetValue(i);
                    if(ScienceAccess.State.GetValue(item)?.ToString()!=n.State)continue;
                    n.NativeUnlocks=ReadUnlockList(ScienceAccess.Unlocks?.GetValue(item) as UnlockInfo[]);
                    if(n.NativeUnlocks!=null)
                        foreach(var row in n.NativeUnlocks)
                        {
                            if(string.IsNullOrEmpty(row.UnlockElementName))continue;
                            if(row.UnlockType==nameof(Amplitude.Mercury.Simulation.UnlockTypes.Constructible))
                                n.UnlockedConstructibles.Add(row.UnlockElementName);
                            string exactUnlock = FormatViewerUnlock(row);
                            if (!string.IsNullOrEmpty(exactUnlock) && !n.ExactUnlocks.Contains(exactUnlock))
                                n.ExactUnlocks.Add(exactUnlock);
                        }
                    if (slotsByTech.TryGetValue(n.DefinitionName, out var slotLabels))
                        foreach (var slotLabel in slotLabels)
                            if (!n.UnlockedArmySlots.Contains(slotLabel))
                                n.UnlockedArmySlots.Add(slotLabel);
                    if(ScienceAccess.Contributors?.GetValue(item) is int mask)
                    {
                        n.AnonymousResearchContributors=ResearchVisibility.Project(view.Meta,seat,n.DefinitionName,mask,out var safeMask);
                        n.OtherEmpireContributingFlag=safeMask;
                    }
                    if(ScienceAccess.Prerequisite==null)continue;
                    var test=Definition(item).TechnologyPrerequisite;
                    var parents=test.TechnologyNames;
                    int parentCount = parents != null ? parents.Length : 0;
                    if (parentCount != n.Prerequisites.Count ||
                        parents!=null && !parents.Select(p=>p.ToString()).SequenceEqual(n.Prerequisites) ||
                        n.Prerequisites.Any(p=>!visible.Contains(p) || !names.TryGetValue(p,out int index) || index<0))
                        continue;
                    if(ScienceAccess.Prerequisite.Invoke(science,new object[]{test}) is bool ok)
                        ResearchVisibility.RecordPrerequisite(n,ok);
                }
                ReadDepartmentQueue(view,seat,owner,science,techs,names,unique);
                if (ResearchFields.Duration != null)
                {
                    foreach (var n in unique)
                    {
                        // Published queue rows already have one atomic source. Never add
                        // a department read to an AI fallback row or replace a missing timer.
                        if (n.ExactTurnsRemaining.HasValue || n.State == "Completed" ||
                            n.IsInQueue==true || t.Queue?.Any(row=>row?.DefinitionName==n.DefinitionName)==true ||
                            string.IsNullOrEmpty(n.DefinitionName) ||
                            !names.TryGetValue(n.DefinitionName, out int i) || i < 0)
                            continue;
                        var item = techs.GetValue(i);
                        if (ScienceAccess.State.GetValue(item)?.ToString() != n.State) continue;
                        if (!(ScienceAccess.Enqueued.GetValue(item) is bool queued) || queued)continue;
                        if (ResearchFields.Duration.Invoke(science, new[] { item }) is int timer)
                        {
                            n.ExactTurnsRemaining=PublicTimer(timer);
                            n.TurnsRemainingEstimate=ResearchVisibility.DurationMirror(n.ExactTurnsRemaining);
                        }
                    }
                }
            }
            catch(Exception error)
            {
                view.DiagnosticsWarnings.Add("Technology.NativePrerequisiteRead."+error.GetType().Name);
            }
        }
    }
}
