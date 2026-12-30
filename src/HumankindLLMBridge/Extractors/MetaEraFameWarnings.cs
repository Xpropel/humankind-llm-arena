using System.Collections.Generic;

namespace HumankindLLMBridge
{
    // [ERRATA-4 / B6]: FameRankingController.BaseLineFameRankEmpireSorter checks left == 1 (ldc.i4.1)
    // instead of -1 (ldc.i4.m1), breaking antisymmetry for rank 1 vs rank 0 and sorting unset ahead of rank 0.
    // FinalScoreboard does not call it; this helper only flags suspect baseline/trend readings.
    internal static class MetaEraFameWarnings
    {
        internal const string BaselineSorterBugWarning =
            "Fame.BaseLineFameRankSorterSuspect_B6: BaseLineFameRankEmpireSorter checks left == 1 instead of -1 (breaks antisymmetry); CurrentFameTrend/BaselineRank may be skewed.";

        internal static bool IsBaselineFameRankSuspect(bool isBaseLineSet, int baseLineFameRank, int currentFameRank)
            => !isBaseLineSet || baseLineFameRank == 1 || currentFameRank == 1;

        internal static void AppendBaselineRankWarning(
            List<string> warnings,
            bool isBaseLineSet,
            int baseLineFameRank,
            int currentFameRank)
        {
            if (warnings == null) return;
            if (IsBaselineFameRankSuspect(isBaseLineSet, baseLineFameRank, currentFameRank) &&
                !warnings.Contains(BaselineSorterBugWarning))
            {
                warnings.Add(BaselineSorterBugWarning);
            }
        }
    }
}
