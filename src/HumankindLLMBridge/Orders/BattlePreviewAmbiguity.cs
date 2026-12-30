using Amplitude.Mercury.Interop;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class BattlePreviewOrders
    {
        private static bool RejectAmbiguousTarget(PresentationLookup presentation, AIArmy foreignArmy,
            DistrictInfo occupied, int tileIndex, out string reason, out string message)
        {
            // An early failure bypasses the completed preview's identity checks.
            // Require both prior contacts and never echo a raw engine handle here.
            var seen=FieldIdentity.Visible(presentation.Before,tileIndex);
            if (seen==null || seen.VisibleDistrictGuid!=(ulong)occupied.SimulationEntityGUID ||
                seen.VisibleArmyGuid!=(ulong)foreignArmy.SimulationEntityGUID ||
                !PreviewVisibility.MatchesArmy(presentation.Before,foreignArmy.SimulationEntityGUID,
                    foreignArmy.EmpireIndex,tileIndex))
            {
                reason=message=ReasonNotVisible;
                return false;
            }
            reason="AmbiguousTarget";
            message="The selected cell has two visible targets. Select targetArmyId or targetDistrictId from your current view.";
            return false;
        }
    }
}
