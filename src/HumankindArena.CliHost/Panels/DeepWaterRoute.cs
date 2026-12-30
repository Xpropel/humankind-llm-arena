using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string? FurtherRouteRead(EmpireCompleteHumanView view)
    {
        if (ArmyReadinessOptions.Continuing(view) is not {Length:>0} rows) return null;
        var list = string.Join(",", rows.Select(a=>a.ArmyGuid.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return $"CanFurtherGoToAction=True for {list}. Route orders are unavailable in this reply.";
    }

    private static string DeepWaterRoute(ArmyCompleteState a, bool replyOnly)
    {
        var facts=a.OwnCondition;
        if(facts?.HasGoToAction==false)
            return " [Destination listed, HasGoToAction=False. No active movement to cancel. Check orders.]";
        if(facts?.HasGoToAction!=true)
            return " [Destination listed, route status unknown. Check movement before relying on it.]";
        if (replyOnly)
            return $" [Active `MultiTurnGoTo`. CanFurtherGoToAction={facts.CanFurtherGoToAction?.ToString()??"unknown"}. " +
                "Movement may spend refreshed MP. Check at turn start. Route orders are unavailable in this reply.]";
        string next=facts.CanFurtherGoToAction switch{
            true=>"Continuation available now.",
            false=>"Continuation unavailable now.",
            null=>"Current continuation unknown."
        };
        return $" [Active `MultiTurnGoTo`. {next} Movement may spend refreshed MP. Check at turn start. "+
            "To stop this route use `army_upkeep(op=\"cancel_move\", armyId=\""+a.ArmyGuid+"\")`.]";
    }
}
