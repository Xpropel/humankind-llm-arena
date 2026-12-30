using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Only the client projects the clock shown by AffinityStealTerritoryPin.Refresh.</summary>
public static class ArmyActionTime
{
    public readonly record struct Pin(int Left,int Total,int Start,int Observed)
    {
        public string Display => $"{Left}/{Total} turns left [client calculation from UI pin, started T{Start}, observed T{Observed}]";
    }

    public static Pin? Annexation(int? start,int? total,int? observed,int? expectedTurn)
    {
        if (start is not (>=0 and <int.MaxValue) || total is not (>=0 and <int.MaxValue) ||
            observed is not (>=0 and <int.MaxValue) || observed!=expectedTurn || start>observed)return null;
        // IL_0023–002c uses start - current + duration. Retain a real zero.
        long remaining=(long)start.Value-observed.Value+total.Value;
        return remaining<0 || remaining>total.Value ? null : new Pin((int)remaining,total.Value,start.Value,observed.Value);
    }

    public static Pin? OwnAnnexation(EmpireCompleteHumanView? view,ArmyCompleteState? army)
    {
        if (view?.Meta==null || view.Meta.EmpireIndex<0 || army==null || army.ArmyGuid==0 ||
            army.OwnerEmpireIndex!=view.Meta.EmpireIndex || army.State!="StealingTerritory" ||
            army.TileIndex<0 || army.TerritoryIndex<0 || army.OwnCondition?.OwnRosterVerified!=true ||
            army.OwnCondition.Annexation is not { } raw || view.Military?.OwnArmies==null)return null;
        var rows=view.Military.OwnArmies.Where(a=>a!=null && a.ArmyGuid==army.ArmyGuid).Take(2).ToArray();
        return rows.Length==1 && ReferenceEquals(army,rows[0])
            ? Annexation(raw.TurnAtStart,raw.TotalTurns,raw.ObservedTurn,view.Meta.Turn) : null;
    }

    public static int? NativeRemaining(ArmyCompleteState? army)
    {
        int? turns=army?.State switch
        {
            "Ransacking" or "Infiltrating"=>army.OvertimeRemainingTurns,
            "CuttingForest" when army.OwnCondition?.OwnRosterVerified==true=>army.OwnCondition.CutForest?.RemainingTurns,
            _=>null
        };
        return turns is >=0 and <int.MaxValue ? turns : null;
    }

    public static string? Display(EmpireCompleteHumanView? view,ArmyCompleteState? army) =>
        NativeRemaining(army) is int turns
            ? ((army!.State=="Ransacking" || army.State=="Infiltrating") &&
               army.OvertimeTurnsEstimatedAtStart is int est && est>=0 && est<int.MaxValue
                ? $"{turns}/{est}t left"
                : $"{turns}t left")
            : OwnAnnexation(view,army)?.Display;
}
