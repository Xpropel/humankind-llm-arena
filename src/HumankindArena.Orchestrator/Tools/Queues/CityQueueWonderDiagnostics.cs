using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    internal static (string ErrorCode, string Message)? DiagnoseCityQueueWonderRequest(
        EmpireCompleteHumanView view, CityQueueWonderMatch match, SettlementCompleteState city, string op,
        string cityLabel, string targetKey, int batchItemIndex)
    {
        var w = match.Wonder;
        int seat = view.Meta.EmpireIndex;
        string name = w.DefinitionName;
        string facts = $"Status={w.Status}, CanClaimNow={w.CanClaimNow}, CanPlaceNow={w.CanPlaceNow?.ToString()??"unknown"}, " +
            $"{FormatWonderPlacementSiteState(w)}, ClaimFlags={w.ClaimFailureFlags}, ConstructionFlags={w.EwcFailureFlags}.";
        if (w.IsBuilt || w.Status is "Built" or "Finished")
            return ("WonderAlreadyBuilt",$"{name} is complete. {facts}");
        if (w.Status == "Destroyed") return ("WonderDestroyed",$"{name} was destroyed. {facts}");
        if (w.ClaimerEmpireIndex >= 0 && w.ClaimerEmpireIndex != seat ||
            w.ClaimedByEmpireIndex >= 0 && w.ClaimedByEmpireIndex != seat)
            return ("WonderClaimedByOther",$"{name} does not belong to this player. {facts}");
        if (!w.IsClaimedByViewer || w.ClaimerEmpireIndex != seat)
            return ("WonderNotClaimed",$"{name} has no confirmed claim by this player. {facts} " +
                $"If eligible, claim_wonder(wonder=\"{name}\") claims it. Placement is a separate operation.");
        if (w.IsInConstruction || w.Status is "InConstruction" or "Freezed" || w.BuiltTileIndex >= 0)
        {
            string funding = FormatWonderFundCommand(targetKey,ResolveWonderParticipationName(w));
            return ("WonderAlreadyInConstruction",$"{name} already has a site. {facts} Check participation before using {funding}.");
        }
        if (w.CanPlaceNow!=true)
            return ("WonderPlacementNotAllowedNow",$"{name} has no available placement action for this player. {facts}");
        if (match.ViaParticipationName || op != "start_shared")
            return ("WonderPlacementRequiresEmpireWideConstruction",
                $"Place the exact parent via {FormatWonderPlacementCommandExample(targetKey,name)}. {facts}");
        return null;
    }
}
