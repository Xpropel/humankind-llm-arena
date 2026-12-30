#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        // NationalProjectCostReductionTooltipBrick.Bind requires a real settlement
        // context and a NationalProjectDefinition. The viewer must have this card.
        private static bool HasNationalProjectCard(EmpireCompleteHumanView view, NativeEmpireQueryRequest q)
        {
            if (!q.SettlementGuid.HasValue || !OwnsSettlement(view, q.SettlementGuid.Value) ||
                string.IsNullOrWhiteSpace(q.DefinitionName) || !SameRequest(q,new NativeEmpireQueryRequest {
                    Viewer=q.Viewer, Turn=q.Turn, GameId=q.GameId, LoadId=q.LoadId, Kind=q.Kind,
                    SettlementGuid=q.SettlementGuid, DefinitionName=q.DefinitionName })) return false;
            var city=view.Settlements.Find(c=>c?.SettlementGuid==q.SettlementGuid);
            if (city?.Status!="City" || city.AvailableConstructions==null || city.ConstructionQueue==null)
                return false;
            var cards=city.AvailableConstructions.FindAll(c=>c?.DefinitionName==q.DefinitionName);
            var queued=city.ConstructionQueue.FindAll(c=>c?.DefinitionName==q.DefinitionName);
            return cards.Count<=1 && queued.Count<=1 && cards.Count+queued.Count!=0 &&
                cards.TrueForAll(c=>c.Category=="NationalProject") && queued.TrueForAll(c=>c.Category=="NationalProject");
        }
    }
}
