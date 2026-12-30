using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class TerritoryActionAdvice
{
    // A territory query, a formation button, the movement cursor and
    // the empire's affinity use distinct game checks.
    public static string ForArmy(EmpireCompleteHumanView view,ulong army,int? frame) =>
        ForRead(view,army,frame,false);

    public static string ForRead(EmpireCompleteHumanView view,ulong army,int? frame,bool replyOnly)
    {
        const string rule="StealTerritory needs a different LiveVisible destination and the full roster. ";
        string unknown=(replyOnly ? "Check view_panel(tab=\"cultures\"). No affinity orders in this reply. "
            : "Check view_panel(tab=\"cultures\") for the current affinity before considering use_affinity. ")+
            "OrderToggleArmyStealTerritoryAction is the Expansionist current-tile toggle.";
        if (army==0 || view?.Meta is not {IsAlive:true,EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0} m || frame!=m.SandboxFrame ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0} ||
            FieldIdentity.Army(view,army)==null || !AffinityChoices.Scoped(view))return rule+unknown;
        var table=view.EraAndCulture.AffinityTargets;
        if (table.Ability!=AffinityChoices.Expansionist)
            return rule+$"Your current affinity action is {table.Ability}. It cannot issue expansionist_annex.";
        var selected=table.Targets.SingleOrDefault(x=>x.TargetId==army);
        if (selected?.Annexing==true)
            return rule+"This army is already annexing. Repeating the current-tile affinity order requests cancellation.";
        if (selected?.Annexing==false && AffinityChoices.Ready(selected))
            return rule+"The current-tile expansionist_annex check passed. "+
                (replyOnly ? "No affinity orders in this reply." : "Review the cultures panel before using use_affinity with this army.");
        return rule+"The current-tile expansionist_annex action is unconfirmed for this army. Review the cultures panel.";
    }
}
