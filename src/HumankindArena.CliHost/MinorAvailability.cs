using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    /// <summary>
    /// Verified in Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs:
    /// - Unexplored minor city tile sets PatronizeFailures='NotVisible' (cannot enact OpenContact or patronize yet).
    /// - Once the minor's City tile is explored, 'NotInContactWithMinor' simply means MinorTreaty.OpenContact
    ///   ((CurrentPermission &amp; AllowInvestment) == 0) has not been enacted yet — and minor_action(op='treaty', treaty='OpenContact')
    ///   IS the exact action required to establish Open Contact (costs Influence, requires Era 1+).
    /// </summary>
    public static bool CanInteractWithMinorNow(EmpireCompleteHumanView v, MinorFactionRelationDto? mf)
    {
        if (mf == null) return false;
        if (SupportsBridgeVersion(v,0,6,16) && mf.LiveTreatyQuotes.HasValue)
        {
            if (mf.PatronizeFailures=="None" && mf.InvestmentTiers.Count>0)return true;
            if (!mf.EnactedTreatiesKnown)return false;
            for (int i=0;i<mf.EnactTreatyFailures.Count;i++)
            {
                var row=mf.EnactTreatyFailures[i].Split('=');
                if (row.Length!=2 || row[1]!="None" || mf.EnactedTreaties.Contains(row[0]))continue;
                var quote=mf.TreatyInfluenceCostExact(i);
                if (quote>=0 && (quote==0 || quote<=BalanceReading.Influence(v.Economy)))return true;
            }
            return false;
        }
        if (v.EraAndCulture.CurrentEraIndex < 1)return false;

        string pf = mf.PatronizeFailures ?? string.Empty;
        if (string.IsNullOrWhiteSpace(pf) || pf.Equals("None", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(mf.CurrentPermission) &&
            !mf.CurrentPermission.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool hardBlocked = pf.Contains("NotVisible", StringComparison.OrdinalIgnoreCase) ||
                           pf.Contains("NoCity", StringComparison.OrdinalIgnoreCase) ||
                           pf.Contains("MinorFactionInDecline", StringComparison.OrdinalIgnoreCase) ||
                           pf.Contains("MinorEmpireNotValidState", StringComparison.OrdinalIgnoreCase) ||
                           pf.Contains("MinorCrisisFromSourceEmpire", StringComparison.OrdinalIgnoreCase);
        if (hardBlocked)
            return false;

        // OpenContact treaty unlocks AllowInvestment when only NotInContactWithMinor is present
        if (!pf.Contains("NotInContactWithMinor",StringComparison.OrdinalIgnoreCase))return false;
        int slot=mf.EnactTreatyFailures.FindIndex(row=>row.StartsWith("OpenContact=",StringComparison.OrdinalIgnoreCase));
        if (slot<0)return !SupportsBridgeVersion(v,0,6,16);
        return mf.EnactTreatyFailures[slot].EndsWith("=None",StringComparison.OrdinalIgnoreCase) &&
            mf.TreatyInfluenceCostExact(slot) is decimal price && (price==0 || price<=BalanceReading.Influence(v.Economy));
    }

}
