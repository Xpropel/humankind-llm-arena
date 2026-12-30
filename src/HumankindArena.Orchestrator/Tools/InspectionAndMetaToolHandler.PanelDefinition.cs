using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // Cards that depend on the current player's public panels or game rules.
    private static async Task<string?> ReadPanelDefinitionAsync(ToolSessionContext ctx,EmpireCompleteHumanView view,
        DefinitionInspectionRequestDto request,CancellationToken ct)
    {
        if (EnginePanelInspector.InspectNationalProjectFamily(view,request) is string familyCard)
            return familyCard;
        if (await ReadEraStarAsync(ctx,view,request,ct) is {} starRule)
            return starRule;
        if (await ReadStabilityBandAsync(ctx,view,request,ct) is {} ruleBand)
            return ruleBand;
        if (request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeStatus &&
            request.DefinitionName==TreasuryReading.Effect && request.ContextUnitId.Length==0 &&
            PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return "This is a treasury effect. It has no independent status duration. "+TreasuryReading.Explain(view);
        return null;
    }
}
