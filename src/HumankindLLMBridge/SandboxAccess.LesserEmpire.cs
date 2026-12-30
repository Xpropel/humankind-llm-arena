using System;
using System.Reflection;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static readonly FieldInfo FiLesserEmpire = SandboxType != null ? AccessTools.Field(SandboxType, "LesserEmpire") : null;

        // Strictly internal check against singleton Sandbox.LesserEmpire (disjoint from all MinorEmpires).
        // Never expose LesserEmpire.Index globally on player snapshots (would leak minor-empire count).
        internal static bool? IsLesserEmpireIndex(int empireIndex)
        {
            if (empireIndex < 0 || FiLesserEmpire == null || MajorSeatIndex == null) return null;
            try
            {
                object lesser = FiLesserEmpire.GetValue(null);
                if (lesser == null || !(MajorSeatIndex.GetValue(lesser) is int lesserIndex) || lesserIndex < 0)
                    return null;
                if (NumberOfMajorEmpires is int majors && majors > 0 && lesserIndex < majors)
                    return null;
                return empireIndex == lesserIndex;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
