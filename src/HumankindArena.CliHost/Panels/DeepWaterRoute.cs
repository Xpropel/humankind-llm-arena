using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string DeepWaterRoute(ArmyCompleteState a)
    {
        var facts=a.OwnCondition;
        if(facts?.HasGoToAction==false)
            return " [Destination listed, HasGoToAction=False. No active movement to cancel. Check orders.]";
        if(facts?.HasGoToAction!=true)
            return " [Destination listed, route status unknown. Check movement before relying on it.]";
        string next=facts.CanFurtherGoToAction switch{
            true=>"Continuation available now.",
            false=>"Continuation unavailable now.",
            null=>"Current continuation unknown."
        };
        return $" [Active `MultiTurnGoTo`. {next} Movement may spend refreshed MP. Check at turn start. "+
            "To stop this route use `army_upkeep(op=\"cancel_move\", armyId=\""+a.ArmyGuid+"\")`.]";
    }
}
