using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Interop.SimulationEventEffectInfo.Synchronize calls this same overload for the
    // two status branches. Do not evaluate targets, event variables or UI text.
    internal static class NarrativeStatusReading
    {
        private static readonly Type Sandbox=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo Controller=Sandbox==null?null:AccessTools.Field(Sandbox,"GameSpeedController");
        private static readonly MethodInfo Duration=Controller==null ? null : AccessTools.Method(
            Controller.FieldType,"GetDurationWithGameSpeed",new[]{typeof(StatusDefinition),typeof(int)});

        internal static void Bind(NarrativeEffectDto row,SimulationEventEffect source)
        {
            if (source==null || source.Hidden || row?.Kind!=source.GetType().Name ||
                row.DefinitionNames?.Count!=1 || !row.Duration.HasValue || Duration==null)return;
            var instant=source as SimulationEventEffect_ApplyStatus;
            var later=source as SimulationEventEffect_AddSettlementEventStatus;
            if (instant==null && later==null || row.Duration!=(instant!=null?instant.Duration:later.Duration))return;
            // A copy of the public reference avoids touching the original definition's cache.
            var reference=instant!=null ? instant.StatusDefinition : later.StatusToApply;
            if (StaticString.IsNullOrEmpty(reference.ElementName) || reference.ElementName.ToString()!=row.DefinitionNames[0])return;
            string load=SnapshotSyncHook.CacheKey;
            object controller=Controller.GetValue(null);
            if (string.IsNullOrEmpty(load) || controller==null)return;
            var status=reference.GetDatatableElement<StatusDefinition>();
            if (status==null || status.Name!=reference.ElementName)return;
            // Populate static descriptor / cost-modifier effect lines directly from StatusDefinition
            // via NativeDescriptorEffectFormatter (strictly static descriptors, zero EffectMapper).
            NativeDescriptorEffectFormatter.PopulateNarrativeStatusEffects(row, status);
            if (row.Duration<=0 && status.DefaultDuration<=0)return;
            // Pass the original parameter, including zero or a request for default duration.
            if (!(Duration.Invoke(controller,new object[]{status,row.Duration.Value}) is int result) ||
                result<0 || load!=SnapshotSyncHook.CacheKey || !ReferenceEquals(Controller.GetValue(null),controller))return;
            row.DurationIsPermanent=result==StatusDefinition.Forever;
            if (row.DurationIsPermanent==false)row.EffectiveDurationTurns=result;
        }
    }
}
