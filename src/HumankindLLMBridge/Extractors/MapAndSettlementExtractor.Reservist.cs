using System;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static SettlementActionDto MapRaiseReservistAction(SettlementActionInfo info, AIEmpire me)
        {
            var dto = MapSettlementAction("RaiseReservist", info);
            if (dto != null && me != null && AffinitySource.ReservistPrice(me.MilitaristAffinityInfo) == null)
            {
                dto.PopulationCost = null;
                dto.PopulationCostExact = null;
                if (string.Equals(dto.CurrencyType, "Population", StringComparison.Ordinal))
                {
                    dto.Cost = null;
                    dto.CostExact = null;
                    dto.CurrencyType = string.Empty;
                }
            }
            return dto;
        }

        // Mirrors OnOwnTile for air squadrons so tile.Squadron markers stay aligned with
        // MilitaryAndCombatExtractor's live simulation entity check (prevents stale A04 markers).
        private static bool OnOwnSquadronTile(int ownerEmpireIndex, ulong squadronGuid, int tileIndex)
        {
            if (ownerEmpireIndex < 0 || squadronGuid == 0UL || tileIndex < 0) return false;
            try
            {
                object entity = SandboxAccess.TryGetSimulationEntity(squadronGuid);
                if (entity == null || ArmySightMembers.Squadron == null ||
                    !ArmySightMembers.Squadron.IsInstanceOfType(entity) ||
                    TryGetUnitGuid(entity) != squadronGuid ||
                    !(ArmySightMembers.Slot?.GetValue(entity) is int slot) || slot < 0 ||
                    !(ArmySightMembers.SquadronOwner?.GetValue(entity, null) is int actualOwner) ||
                    actualOwner != ownerEmpireIndex ||
                    !(FiUnitCollectionWorldPos?.GetValue(entity) is WorldPosition pos) ||
                    !pos.IsWorldPositionValid() || pos.ToTileIndex() != tileIndex)
                    return false;
                return true;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }
    }
}
