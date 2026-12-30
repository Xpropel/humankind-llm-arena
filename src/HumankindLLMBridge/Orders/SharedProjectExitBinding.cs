using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class SandboxLegalityAccess
    {
        private static class LeaveProjectApi
        {
            internal static readonly MethodInfo Validate = FiMajorIndustry == null ? null :
                AccessTools.Method(FiMajorIndustry.FieldType,"ValidateOrderRemoveConstructionsByName",
                    new[]{typeof(OrderRemoveConstructionsByName)});
        }

        // Invoked under the final dispatch read lock after matching the viewer's
        // unique queued participation row. This is not a generic remove-by-name API.
        internal static bool CanLeaveProject(int seat, ulong city, string name, string expected,
            OrderRemoveConstructionsByName order)
        {
            var owner = SandboxAccess.TryGetSimMajorEmpire(seat);
            var industry = owner == null ? null : FiMajorIndustry?.GetValue(owner);
            if (industry == null || LeaveProjectApi.Validate == null ||
                !SandboxWondersL1Access.TryGetEwcRows(out var projects)) return false;
            bool matched = false;
            foreach (var row in projects)
            {
                if (row.EmpireIndex != seat || !row.IsInConstruction || row.ParticipationDefinitionName != name) continue;
                if (matched || row.DefinitionName == name || row.SettlementParticipations == null ||
                    row.SettlementParticipations.FindAll(id => id == city).Count != 1 ||
                    string.IsNullOrEmpty(expected) ||
                    SharedProjectExit.Bind(SnapshotSyncHook.CacheKey,seat,row.PoolAllocationIndex,row.TileIndex,
                        row.DefinitionName,row.ParticipationDefinitionName) != expected)
                    return false;
                matched = true;
            }
            return matched && LeaveProjectApi.Validate.Invoke(industry,new object[]{order}) is bool valid && valid;
        }
    }
}
