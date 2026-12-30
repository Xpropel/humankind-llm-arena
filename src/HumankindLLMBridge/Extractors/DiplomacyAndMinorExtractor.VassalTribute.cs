using System.Collections.Generic;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Strictly viewer-own & FoW-safe (P0-5 / Auditor C P0-2):
        // Reads ONLY the viewer's own Economy.MoneyBreakdown "Effect_Vassal_Tribute" lines
        // (positive Add sum -> LiegeTributeReceivedFromVassalsExact; negative Percent sum ->
        // VassalTributePaidToLiegeExact). Never traverses foreign vassal settlements.
        // Per-vassal attribution is populated only when a single confirmed living vassal exists;
        // when multiple vassals exist, per-vassal VassalTributeMoneyPerTurnExact is omitted (null).
        private static void ExtractViewerVassalAndLiegeTribute(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            if (view?.Meta == null || view.Diplomacy == null || view.Economy == null ||
                me == null || gameSnap?.MajorEmpires == null)
                return;

            VassalTributeScope.TryReadFromMoneyBreakdown(
                view.Economy.MoneyBreakdown,
                out decimal? receivedExact,
                out decimal? paidExact);

            var dip = view.Diplomacy;
            int viewer = me.EmpireIndex;

            if (paidExact.HasValue &&
                dip.LiegeEmpireIndex >= 0 && dip.LiegeEmpireIndex != viewer &&
                DiplomaticViewerRules.KnowsMajor(view.Meta, dip.LiegeEmpireIndex))
            {
                dip.VassalTributePaidToLiegeExact = paidExact.Value;
                for (int i = 0; i < dip.MajorRelations.Count; i++)
                {
                    var r = dip.MajorRelations[i];
                    if (r != null && r.OtherEmpireIndex == dip.LiegeEmpireIndex)
                    {
                        r.VassalTributeMoneyPerTurnExact = paidExact.Value;
                        break;
                    }
                }
            }

            if (receivedExact.HasValue && dip.VassalEmpireIndices != null && dip.VassalEmpireIndices.Count > 0)
            {
                var confirmedVassals = new List<int>(dip.VassalEmpireIndices.Count);
                for (int v = 0; v < dip.VassalEmpireIndices.Count; v++)
                {
                    int vassalIdx = dip.VassalEmpireIndices[v];
                    if (vassalIdx < 0 || vassalIdx == viewer || vassalIdx >= gameSnap.MajorEmpires.Length)
                        continue;
                    var vassalEmp = gameSnap.MajorEmpires[vassalIdx];
                    if (vassalEmp == null || !vassalEmp.IsAlive || vassalEmp.LiegeIndex != viewer ||
                        !DiplomaticViewerRules.KnowsMajor(view.Meta, vassalIdx))
                        continue;
                    if (!confirmedVassals.Contains(vassalIdx))
                        confirmedVassals.Add(vassalIdx);
                }

                if (confirmedVassals.Count > 0)
                {
                    dip.LiegeTributeReceivedFromVassalsExact = receivedExact.Value;

                    // Only attribute per-vassal tribute when exactly one vassal exists;
                    // with multiple vassals, viewer-own Effect_Vassal_Tribute is aggregate only.
                    if (dip.VassalEmpireIndices.Count == 1 && confirmedVassals.Count == 1)
                    {
                        int soleVassal = confirmedVassals[0];
                        for (int i = 0; i < dip.MajorRelations.Count; i++)
                        {
                            var r = dip.MajorRelations[i];
                            if (r != null && r.OtherEmpireIndex == soleVassal)
                            {
                                r.VassalTributeMoneyPerTurnExact = receivedExact.Value;
                                break;
                            }
                        }
                    }
                }
            }
        }
    }
}
