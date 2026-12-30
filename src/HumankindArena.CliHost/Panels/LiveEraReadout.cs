using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class LiveEraReadout
{
    public static bool Current(EmpireCompleteHumanView v) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20);

    // A transcend card may represent the existing culture. A card's era
    // cannot be used as the empire's next era or as a technology prerequisite.
    public static string Transition(EmpireCompleteHumanView view)
    {
        if(!Current(view) || view.EraAndCulture is not {} e || !e.HasReservation())return "";
        string current=$"CurrentEra={e.CurrentEraIndex} | CurrentCulture={e.CurrentFactionName}";
        if(e.MissingChoiceDetails() || CultureCardText.Selected(e) is not string selection || e.Confirmation() is not bool confirmed)
            return current+" | Reservation details unavailable. Refresh cultures.";
        string line=current+$" | SelectedCulture={selection} | IsConfirmed={confirmed}";
        if(!confirmed)
        {
            string eraWarn=EraLimitConfirmationWarning(view);
            return line+" | "+LiveSocietyReadout.CultureActions(view)+(eraWarn.Length>0?" | "+eraWarn:"");
        }
        return line+". Recheck your culture and research tree after turn resolution."+Locks(view);
    }

    public static string Locks(EmpireCompleteHumanView view)
    {
        if(!Current(view) || view.Technology?.AllTechnologies==null)return "";
        var grouped=view.Technology.AllTechnologies.Where(t=>t!=null && t.State=="LockedByEra")
            .GroupBy(t=>t.EraIndex).OrderBy(g=>g.Key).Select(g=>$"era:{g.Key} ({g.Count()})").ToArray();
        return grouped.Length==0 ? "" : " LockedByEra now in "+string.Join(", ",grouped)+
            ". These entries cannot be queued while locked. Inspect the current state in the research panel.";
    }

    public static string CultureLockWarnings(EmpireCompleteHumanView? view)
    {
        var raw=view?.EraAndCulture?.CultureLockLeakWarnings;
        if(raw==null || raw.Count==0)return "";
        var items=raw.Where(w=>!string.IsNullOrWhiteSpace(w)).Select(w=>w.Trim()).ToList();
        if(items.Count==0)return "";
        return "- **[B5] Orphaned Culture Lock Warning**: "+string.Join("; ",items)+
            " (viewer-owned `CivilizationsManager` lock only; reachable via `IgnoreFactionStatus`/dev bypass or pre-existing save state, not normal `OrderChangeFaction`).";
    }

    public static string EraLimitConfirmationWarning(EmpireCompleteHumanView? view)
    {
        if(view?.EraAndCulture is not {} ec)return "";
        var cond=view.Meta?.EndGame?.Conditions?.FirstOrDefault(c=>
            c!=null && !c.IsHidden && c.IsEnabled==true &&
            string.Equals(c.TypeName,"EraLimit",StringComparison.OrdinalIgnoreCase) &&
            c.ParameterNotes?.Any(n=>string.Equals(n?.Trim(),"Trigger=FactionConfirmation",StringComparison.OrdinalIgnoreCase))==true);
        if(cond==null)return "";
        if(cond.EraLimit is int limit && limit>0)
        {
            if(ec.CurrentEraIndex<limit-1)return "";
            return $"WARNING [EraLimit]: Era {ec.CurrentEraIndex}->{ec.CurrentEraIndex+1} (EraLimit={limit}, Trigger=FactionConfirmation) — `confirm_culture_change` jumps directly to EndGameStatus=2 (`SandboxState_GameOver`, bypassing `LastTurn`)!";
        }
        return "WARNING [EraLimit]: Trigger=FactionConfirmation is active (ending era unknown) — `confirm_culture_change` into the ending era jumps directly to EndGameStatus=2 (`SandboxState_GameOver`, bypassing `LastTurn`).";
    }

    public static string FormatCulturePanelWarnings(EmpireCompleteHumanView? view)
    {
        if(view?.EraAndCulture is not {} ec)return "";
        var lines=new List<string>(2);
        string lockWarn=CultureLockWarnings(view);
        if(lockWarn.Length>0)lines.Add(lockWarn);
        if(ec.IsNextEraUnlocked==true || (ec.HasReservation() && ec.Confirmation()==false))
        {
            string eraWarn=EraLimitConfirmationWarning(view);
            if(eraWarn.Length>0)lines.Add("- "+eraWarn);
        }
        return string.Join("\n",lines);
    }

    public static string RewardRoundingNote(EraStarDto star, decimal rawBeforeBonus) =>
        EraProgress.RewardAmount(star) is decimal withBonus && withBonus!=rawBeforeBonus
            ? $"  - Before Fame bonus: {rawBeforeBonus:0.###} Fame (engine rounds base CurrentReward first, then multiplies by 1+FameGainBonus without re-rounding)."
            : $"  - Before Fame bonus: {rawBeforeBonus:0.###} Fame.";

    public static string EraThresholdWarning(EraRuleDto era) =>
        era.BaseGlobalEraThreshold is int gThr && gThr>0 && era.TheoreticalTurnCount is int tTurns && tTurns<=0
            ? " [B10 div-by-zero: native clamps Infinity to 1.0f]"
            : era.BaseGlobalEraThreshold is int gSkip && gSkip<=0
                ? " [native skips div when GlobalThreshold<=0, keeps 1.0f]"
                : string.Empty;
}
