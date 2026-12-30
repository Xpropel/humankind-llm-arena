using System;
using System.Collections.Generic;
using System.Threading;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using UnityEngine;

namespace HumankindLLMBridge
{
    // Resolve the very same status references used by ProcessOrderSettlement*.
    // Database and speed-controller calls run on Unity's main thread only.
    internal static class CityStatusDurations
    {
        private sealed class Table
        {
            internal readonly string Key;
            internal readonly Dictionary<string,(string id,int? duration)> Rows=
                new Dictionary<string,(string,int?)>(StringComparer.Ordinal);
            internal Table(string key){ Key=key; }
        }
        private static Table current;
        private static float next;
        private static readonly (string op,string field)[] Links={
            ("Procession","SettlementProcessionStatusName"),("Banish","BanishStatusName"),
            ("Inquisition","InquisitionStatusName"),("Sacrifice","SacrificialFestivalCityStatusName")
        };

        internal static void Reset()
        {
            Volatile.Write(ref current, null);
            Volatile.Write(ref next, 0f);
        }

        internal static void Tick()
        {
            float now=Time.realtimeSinceStartup;
            if (now<Volatile.Read(ref next))return;
            Volatile.Write(ref next, now+0.5f);
            if (!SandboxManager.IsStarted || SessionController.GetStatus().LoadingScreenVisible)return;
            try
            {
                string key=SnapshotSyncHook.CacheKey;
                if (string.IsNullOrEmpty(key))return;
                var old=Volatile.Read(ref current);
                if (old!=null && old.Key==key && old.Rows.Count==Links.Length)return;
                Volatile.Write(ref next, now+3f);
                var type=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
                if (type==null)return;
                var table=new Table(key);
                foreach (var pair in Links)
                {
                    var id=AccessTools.Field(type,pair.field)?.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(id))continue;
                    if (!DefinitionDatabaseResolver.TryResolve(DefinitionInspectionCodes.DefinitionTypeStatus,id,"",null,
                        out var resolved,out _,out _))continue;
                    int? duration=resolved.EffectiveDurationTurns>=0 &&
                        resolved.SourceWarnings.Contains("DurationFromGameSpeedController")
                        ? (int?)resolved.EffectiveDurationTurns : null;
                    if (duration!=null || resolved.BaseDurationTurns<=0)table.Rows[pair.op]=(id,duration);
                }
                if (key==SnapshotSyncHook.CacheKey)Volatile.Write(ref current,table);
            }
            catch (Exception) { Volatile.Write(ref next, now+5f); }
        }

        internal static void Apply(SettlementActionDto action)
        {
            var t=Volatile.Read(ref current);
            if (action==null || t==null || !t.Rows.TryGetValue(action.ActionName,out var record) ||
                t.Key!=SnapshotSyncHook.CacheKey || !string.IsNullOrEmpty(action.StatusDefinitionName) &&
                action.StatusDefinitionName!=record.id)return;
            action.StatusDefinitionName=record.id;
            if (action.EffectDurationTurns.HasValue || action.EffectIsPermanent == true || !record.duration.HasValue) return;
            action.EffectIsPermanent = record.duration == StatusDefinition.Forever;
            action.EffectDurationTurns = NativeValue.FiniteTurns(record.duration);
        }
    }
}
