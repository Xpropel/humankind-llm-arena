using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope;

public static class ArmyReadinessOptions
{
    public static bool Known(string? value) => value is "Awake" or "SkipOneTurn" or "Sleep" or "SleepUntilHealed";

    public static ArmyCompleteState[]? Continuing(EmpireCompleteHumanView view)
    {
        var own=view.Military?.OwnArmies;
        if(own==null || own.Any(a=>a==null || a.ArmyGuid==0 || a.OwnerEmpireIndex!=view.Meta.EmpireIndex ||
            a.OwnCondition?.HasGoToAction==null ||
            a.OwnCondition.HasGoToAction==true && a.OwnCondition.CanFurtherGoToAction==null) ||
            own.GroupBy(a=>a.ArmyGuid).Any(g=>g.Count()!=1))return null;
        return own.Where(a=>a.OwnCondition.HasGoToAction==true && a.OwnCondition.CanFurtherGoToAction==true)
            .OrderBy(a=>a.ArmyGuid).ToArray();
    }

    public static string Destination(ArmyCompleteState a,int width,int height)
    {
        if (a.GoToDestinationTileIndex is int tile && tile>=0)
            return width>0 && height>0 && tile<(long)width*height ? $"({tile%width},{tile/width})" : "Unknown";
        return a.OwnCondition?.HasGoToAction==false && a.GoToDestinationTurn is null or <0 ? "None" : "Unknown";
    }

    public static string MovementNotice(ArmyCompleteState a,float? remaining)
    {
        if (remaining!=0)return "";
        if (a.OwnCondition?.HasGoToAction==true)
            return " [0 MP left. GoTo is active. Check turn-start auto-GoTo before choosing a new route.]";
        return a.GoToDestinationTileIndex>=0 && a.OwnCondition?.HasGoToAction==null
            ? " [0 MP left. A GoTo destination is listed. Check turn-start auto-GoTo status in the military panel.]"
            : " [0 MP left this turn]";
    }

    private const string Missing=", AwakeState=unknown, HasGoToAction=unknown, CanFurtherGoToAction=unknown";

    public static string Visible(ArmyCompleteState a)
    {
        var facts=a.OwnCondition;
        if(facts==null)return Missing;
        string state=Known(facts.AwakeState) ? facts.AwakeState : "unknown";
        return $", AwakeState={state}, HasGoToAction={facts.HasGoToAction?.ToString()??"unknown"}, CanFurtherGoToAction={facts.CanFurtherGoToAction?.ToString()??"unknown"}";
    }

    public static string VisibleCompact(ArmyCompleteState a)
    {
        var facts = a?.OwnCondition;
        if (facts == null) return Missing;
        string state = Known(facts.AwakeState) ? facts.AwakeState! : "unknown";
        var parts = new List<string>(3);
        if (state != "Awake")
            parts.Add($"AwakeState={state}");
        if (facts.HasGoToAction != false)
            parts.Add($"HasGoToAction={facts.HasGoToAction?.ToString() ?? "unknown"}");
        if (facts.CanFurtherGoToAction != false)
            parts.Add($"CanFurtherGoToAction={facts.CanFurtherGoToAction?.ToString() ?? "unknown"}");
        return parts.Count == 0 ? "" : ", " + string.Join(", ", parts);
    }

    public static string? FurtherControl(EmpireCompleteHumanView view)
    {
        if(Continuing(view) is not { Length:>0 } choices)return null;
        string list=string.Join(",",choices.Select(a=>a.ArmyGuid.ToString(CultureInfo.InvariantCulture)));
        return $"Continue existing routes for this seat together with army_upkeep(op=\"continue_routes\", armyIds=\"{list}\"). No end-turn order.";
    }
}
