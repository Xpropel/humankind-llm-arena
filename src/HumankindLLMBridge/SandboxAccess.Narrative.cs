using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        // The real manager's TryLocalize clears its pending trigger buffer even on a successful
        // read. Use the event overload on a fresh, unregistered native instance. Its constructor
        // creates only private collections. Never attach it, set live fields or mix argument sources.
        internal static string[] TryGetNarrativeEventLocalizationArgs(NarrativeEventInfo info,
            int viewer,NarrativeEventDefinition definition)
        {
            try
            {
                string load=SnapshotSyncHook.CacheKey;
                var owner=TryGetSimMajorEmpire(viewer);
                var manager=FiNarrativeEventManager?.GetValue(null);
                if (string.IsNullOrEmpty(load) || viewer<0 || viewer!=info.EmpireIndex || info.Choice!=-1 ||
                    info.PoolAllocationIndex<0 || info.SimulationEntityGUID==0 || definition==null ||
                    definition.Name!=info.NarrativeEventDefinitionName || manager==null || owner==null ||
                    manager.GetType()!=NarrativeEventMgrType || FiLocParamStringValue==null)return null;
                var row=StoryRead.Find(manager,owner,info,definition);
                if (row==null || StoryRead.Resolve==null || StoryRead.Resolve.IsStatic)return null;
                object detached=Activator.CreateInstance(NarrativeEventMgrType,true);
                var buffer=StoryRead.Buffer?.GetValue(detached) as List<string>;
                if (buffer==null || buffer.Count!=0 || ReferenceEquals(manager,detached) ||
                    ReferenceEquals(buffer,StoryRead.Buffer.GetValue(manager)))return null;
                object[] args={row,null};
                if (!(StoryRead.Resolve.Invoke(detached,args) is bool ok) || !ok ||
                    !(args[1] is Array values) || values.Length==0)return null;
                var result=new string[values.Length];
                for (int i=0;i<result.Length;i++)
                {
                    result[i]=FiLocParamStringValue.GetValue(values.GetValue(i)) as string;
                    if (string.IsNullOrWhiteSpace(result[i]))return null;
                }
                return load==SnapshotSyncHook.CacheKey && ReferenceEquals(manager,FiNarrativeEventManager.GetValue(null)) &&
                    ReferenceEquals(owner,TryGetSimMajorEmpire(viewer)) &&
                    ReferenceEquals(row,StoryRead.Find(manager,owner,info,definition)) ? result : null;
            }
            catch (Exception) { SocietyRead.Unavailable();return null; }
        }

        private static class StoryRead
        {
            private static FieldInfo EventField(string name)=>AccessTools.Field(NarrativeEventSimType,name);
            private static readonly FieldInfo Rows=AccessTools.Field(NarrativeEventMgrType,"narrativeEvents");
            private static readonly FieldInfo Guid=EventField("GUID"), Owner=EventField("MajorEmpire"),
                Slot=EventField("PoolAllocationIndex"), Choice=EventField("Choice"),
                Turn=EventField("TurnWhenLastTriggered"), Description=EventField("NarrativeEventDescription");
            private static readonly FieldInfo Definition=AccessTools.Field(Description.FieldType,"NarrativeEventDefinition");
            internal static readonly FieldInfo Buffer=AccessTools.Field(NarrativeEventMgrType,"intermediateCollectionOfLocalization");
            internal static readonly MethodInfo Resolve=AccessTools.Method(NarrativeEventMgrType,"TryLocalize",
                new[]{NarrativeEventSimType,LocalizedStringParamType.MakeArrayType().MakeByRefType()});

            internal static object Find(object manager,object owner,NarrativeEventInfo info,NarrativeEventDefinition definition)
            {
                if (!(Rows?.GetValue(manager) is IList rows))return null;
                object match=null;
                foreach (object candidate in rows)
                {
                    if (candidate==null || !(Guid.GetValue(candidate) is SimulationEntityGUID id) ||
                        (ulong)id!=info.SimulationEntityGUID)continue;
                    if (match!=null || !ReferenceEquals(Owner.GetValue(candidate),owner) ||
                        !(Slot.GetValue(candidate) is int slot) || slot!=info.PoolAllocationIndex ||
                        !(Choice.GetValue(candidate) is short choice) || choice!=info.Choice ||
                        !(Turn.GetValue(candidate) is short turn) || turn!=info.TurnWhenLastTriggered ||
                        !ReferenceEquals(definition,Definition.GetValue(Description.GetValue(candidate))))return null;
                    match=candidate;
                }
                return match;
            }
        }
    }
}
