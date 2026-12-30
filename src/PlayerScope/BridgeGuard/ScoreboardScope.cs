using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Rank order is supplied by the native scoreboard, even when fame ties.
    public static class ScoreboardScope
    {
        public static bool Complete(string status,FinalScoreboardDto result,int? count)
        {
            if (status!="EndGame" || result?.EndGameStatus!=status || !(count>0) ||
                result.RankedEmpireIndexes?.Length!=count || result.FinalFamePerEmpireIndex?.Length!=count)
                return false;
            var seats=new HashSet<int>();
            foreach (int seat in result.RankedEmpireIndexes)
                if (seat<0 || seat>=count || !seats.Add(seat) || !result.FinalFamePerEmpireIndex[seat].HasValue)
                    return false;
            return true;
        }

        // Pure audit helper matching FameRankingController.FameScoreEmpireSorter (RVA=0x500AC):
        // truncates fame toward zero to integer descending; ties break by higher EmpireIndex winning.
        // Never used to re-sort native RankedEmpireIndexes.
        public static int CompareFinalFame(decimal leftFame, int leftEmpireIndex, decimal rightFame, int rightEmpireIndex)
        {
            decimal leftTrunc = decimal.Truncate(leftFame);
            decimal rightTrunc = decimal.Truncate(rightFame);
            int fameCmp = rightTrunc.CompareTo(leftTrunc);
            if (fameCmp != 0)
                return fameCmp;
            return rightEmpireIndex.CompareTo(leftEmpireIndex);
        }

        public static bool MatchesNativeTieBreakRule(IReadOnlyList<(int EmpireIndex, decimal Fame)> ordered)
        {
            if (ordered == null || ordered.Count == 0)
                return false;
            var seen = new HashSet<int>();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].EmpireIndex < 0 || !seen.Add(ordered[i].EmpireIndex))
                    return false;
                if (i > 0 && CompareFinalFame(
                        ordered[i - 1].Fame, ordered[i - 1].EmpireIndex,
                        ordered[i].Fame, ordered[i].EmpireIndex) > 0)
                    return false;
            }
            return true;
        }
    }
}
