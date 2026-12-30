using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static class ImprovementApi
        {
            internal static readonly FieldInfo State = SettlementSimType == null ? null :
                AccessTools.Field(SettlementSimType,"SettlementStatus");
            internal static readonly FieldInfo Entries = SettlementSimType == null ? null :
                AccessTools.Field(SettlementSimType,"SettlementImprovements");
            internal static readonly FieldInfo Length = Entries == null ? null : AccessTools.Field(Entries.FieldType,"Length");
            internal static readonly FieldInfo Data = Entries == null ? null : AccessTools.Field(Entries.FieldType,"Data");
            private static readonly Type Element = Data?.FieldType.GetElementType();
            internal static readonly FieldInfo Family = Element == null ? null : AccessTools.Field(Element,"Family");
            internal static readonly FieldInfo Built = Element == null ? null : AccessTools.Field(Element,"BuiltImprovements");
            internal static readonly PropertyInfo Current = Element == null ? null : AccessTools.Property(Element,"CurrentDefinition");
            internal static readonly MethodInfo Validate = DeptInteriorType == null ? null :
                AccessTools.Method(DeptInteriorType,"ValidateOrderRemoveSettlementImprovement",new[]{typeof(OrderRemoveSettlementImprovement)});
        }

        // SettlementCursorSnapshot exposes these same fields for each constructed
        // tier. Resolve them on this seat's settlement, independent of the local cursor.
        private static List<BuiltInfrastructureDto> ReadBuiltImprovements(int seat, ulong city, out object viewer)
        {
            viewer = TryGetSimMajorEmpire(seat);
            var target = TryGetSimulationEntity(city);
            if (!CompleteHumanStateExtractor.OwnsLiveSettlement(target,viewer) ||
                !(ImprovementApi.State?.GetValue(target) is SettlementStatuses status) || status != SettlementStatuses.City)
                return null;
            var table = ImprovementApi.Entries?.GetValue(target);
            if (table == null || !(ImprovementApi.Length?.GetValue(table) is int count) || count < 0) return null;
            var data = ImprovementApi.Data?.GetValue(table) as Array;
            if (ImprovementApi.Data == null || count > 0 && (data == null || count > data.Length)) return null;
            var rows = new List<BuiltInfrastructureDto>();
            for (int i = 0; i < count; i++)
            {
                object entry = data.GetValue(i);
                if (entry == null || !(ImprovementApi.Family?.GetValue(entry) is StaticString family) ||
                    !(ImprovementApi.Current?.GetValue(entry,null) is SettlementImprovementDefinition current) ||
                    !(ImprovementApi.Built?.GetValue(entry) is List<SettlementImprovementDefinition> built) || built.Count == 0)
                    return null;
                foreach (var def in built)
                {
                    if (def == null) return null;
                    rows.Add(new BuiltInfrastructureDto { DefinitionName = def.Name.ToString(),
                        FamilyName = family.ToString(), IsLastOfFamily = current.Name == def.Name });
                }
            }
            return InfrastructureSelection.Complete(rows) && ReferenceEquals(viewer,TryGetSimMajorEmpire(seat)) &&
                ReferenceEquals(target,TryGetSimulationEntity(city)) &&
                CompleteHumanStateExtractor.OwnsLiveSettlement(target,viewer) ? rows : null;
        }

        internal static void MatchBuiltImprovements(int seat, SettlementCompleteState city)
        {
            try
            {
                var rows = ReadBuiltImprovements(seat,city.SettlementGuid,out _);
                var shown = city.BuiltInfrastructures;
                if (rows == null || rows.Count != shown.Count) return;
                for (int i=0; i<rows.Count; i++)
                    if (rows[i].DefinitionName != shown[i].DefinitionName) return;
                for (int i=0; i<rows.Count; i++)
                {
                    shown[i].FamilyName = rows[i].FamilyName;
                    shown[i].IsLastOfFamily = rows[i].IsLastOfFamily;
                }
                city.BuiltInfrastructuresObserved = true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        internal static bool CanRemoveImprovement(int seat, ulong city, string name, string expected,
            OrderRemoveSettlementImprovement order)
        {
            try
            {
                var rows = ReadBuiltImprovements(seat,city,out var viewer);
                if (rows == null || string.IsNullOrEmpty(expected) ||
                    expected != InfrastructureSelection.Bind(city,rows,name)) return false;
                var department = FiDeptInterior?.GetValue(viewer);
                return department != null && ImprovementApi.Validate != null &&
                    ImprovementApi.Validate.Invoke(department,new object[]{order}) is bool valid && valid;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
