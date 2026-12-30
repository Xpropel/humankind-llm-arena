#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Pure arithmetic <c>[ClientEstimate]</c> sum of explicitly forwarded native
    /// <c>SurrenderPropositionDto</c> cost fields. Contains NO war-score threshold
    /// and synthesizes NO engine verdict or failure flag; native <c>OrderResponse</c> and <c>FailureFlags</c>
    /// are always authoritative. Returns <c>false</c> when <c>IncludedTermsComplete == false</c>
    /// or any required exact field is missing.
    /// </summary>
    public static class SurrenderWarScoreMath
    {
        public static bool TryComputeClientEstimateTotals(
            SurrenderPropositionDto sp,
            out decimal totalCost,
            out decimal remaining)
        {
            totalCost = 0m;
            remaining = 0m;
            if (sp == null ||
                sp.IncludedTermsComplete == false ||
                !sp.WinnerWarScoreExact.HasValue ||
                !sp.IncludedDemandCostExact.HasValue ||
                !sp.IncludedTerritoriesCostExact.HasValue)
                return false;

            decimal repCost = 0m;
            if (sp.MoneyRetributionIncluded)
            {
                if (!sp.MoneyRetributionCount.HasValue ||
                    sp.MoneyRetributionCount.Value < 0 ||
                    !sp.MoneyRetributionWarCostPerExact.HasValue)
                    return false;
                repCost = sp.MoneyRetributionCount.Value * sp.MoneyRetributionWarCostPerExact.Value;
            }

            decimal subCost = 0m;
            if (sp.SubmissionIncluded)
            {
                if (!sp.SubmissionWarCostExact.HasValue)
                    return false;
                subCost = sp.SubmissionWarCostExact.Value;
            }

            totalCost = sp.IncludedDemandCostExact.Value +
                sp.IncludedTerritoriesCostExact.Value +
                repCost +
                subCost;
            remaining = sp.WinnerWarScoreExact.Value - totalCost;
            return true;
        }
    }
}
