#nullable disable
using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A positive whole number in the dedicated supremacy slot is also the
    // required count shown in the unmet luxury tooltip. No rounding or inference
    // from the number of deposits, the share setting or the player's stock.
    public static class ResourceSupremacyScope
    {
        public static int? VisibleCount(TurnMetaAndVictoryState meta,EmpireResourceStateDto row)
        {
            if (meta==null || meta.EmpireIndex<0 || meta.NumberOfMajorEmpires<=meta.EmpireIndex ||
                meta.KnownFameStandings==null || meta.NumberOfMajorEmpires-1>meta.KnownFameStandings.Count ||
                row==null || !row.IsDiscovered || !row.HasAppeared || row.IsStrategic ||
                row.HaveGodAccess!=false || row.IsWondrous!=false || row.WondrousOwnerEmpireIndex.HasValue ||
                row.HasResourceSupremacy!=false || row.WondrousTechnologyKnown!=true ||
                row.WondrousTechnologyResearched!=true || string.IsNullOrWhiteSpace(row.WondrousTechnologyName) ||
                string.IsNullOrWhiteSpace(row.Name) || string.IsNullOrWhiteSpace(row.MapResourceName) ||
                string.IsNullOrWhiteSpace(row.WondrousDefinitionName) || !(row.WorldTotalDepositsCount>0) ||
                row.WorldTotalDepositsCount==int.MaxValue || !(row.ResourceDepositSupremacyRatioExact>0) ||
                row.SupremacyRequiredCount.HasValue || !(row.SupremacyConstructionMinimum is decimal number) ||
                number<=0 || number>=int.MaxValue || number!=(int)number ||
                row.SupremacyConstructionOptimal!=number || !(row.ProducedAccessCount>=0) ||
                row.ProducedAccessCount>=number)return null;
            for (int i=0;i<meta.NumberOfMajorEmpires;i++)
                if (!DiplomaticViewerRules.KnowsMajor(meta,i))return null;
            return (int)number;
        }
    }
}
