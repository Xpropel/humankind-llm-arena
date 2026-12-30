using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Legacy controlled saves can carry this additional assertion. It never selects
    // a row and is absent from player schemas, arguments, commands and diagnostics
    // until the translator binds the visible head to its native identity internally.
    private bool LegacyQueueAssertion(string key,string value) =>
        Tool=="city_buyout" && key=="constructionId" &&
        ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var expected) && expected>0 &&
        (!Args.TryGetValue("available",out string? flag) || bool.TryParse(flag,out bool direct) && !direct) &&
        (Args.TryGetValue("index",out string? index) ? index=="0" :
            !string.IsNullOrWhiteSpace(Args.GetValueOrDefault("item")));

    internal Dictionary<string,string> PlayerArguments(EmpireCompleteHumanView view,string callId)
    {
        var input=new Dictionary<string,string>(Args);
        if (Tool!="city_buyout" || !input.Remove("constructionId",out var expected))return input;
        if (!LegacyQueueAssertion("constructionId",expected) || view.Meta.EmpireIndex!=Seat ||
            !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
            SimulationOrderToolHandler.TranslateToBridgeCommand(callId,Tool,input,view).Cmd is not
                {ActionType:"buyout_construction"} bound ||
            !ulong.TryParse(bound.Parameters.GetValueOrDefault("constructionId"),NumberStyles.None,
                CultureInfo.InvariantCulture,out var selected) ||
            selected!=ulong.Parse(expected,CultureInfo.InvariantCulture))
            throw new InvalidDataException("The selected head does not match this controlled save. No order sent.");
        return input;
    }
}
