using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class EraProgress
{
    // The active star and the population totals have separate native counters.
    // Compare only exact fields in this view. The roster cannot explain a difference.
    internal static string AgrarianNote(EmpireCompleteHumanView view)
    {
        if (view?.Meta is not { EmpireInfo: {} info, IsAlive: true, Turn: > 0, SandboxFrame: >= 0,
                SeatObservationSequence: > 0, EmpireGuid: > 0 } m || !LiveEraReadout.Current(view) ||
            m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires || m.WorldSeed.HasValue ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not { Count: 0 } ||
            view.EraAndCulture is not { CurrentEraIndex: > 0, EraStars: {} rows } ||
            rows.Any(x => x == null) ||
            rows.Where(x => x.Orientation == "Farmer" || x.DefinitionName == "Fame_EraStar_Farmer")
                .Take(2).ToArray() is not [var star] ||
            star.Orientation != "Farmer" || star.DefinitionName != "Fame_EraStar_Farmer" ||
            star.IsLocked == true || star.UnlockedLevel < 0 || star.UnlockedLevel >= star.MaxLevel ||
            star.CurrentScoreExact is not decimal score || score < 0 || star.CurrentScore != (float)score ||
            star.NextThresholdExact is not decimal goal || goal <= score || star.NextThreshold != (float)goal ||
            info.PopulationTotalExact is not decimal pop || pop < 0 || info.PopulationTotal != (float)pop ||
            view.Economy?.TotalUnitsCountExact is not decimal units || units < 0 ||
            view.Economy.TotalPopulationAndUnitsExact is not decimal total ||
            total < units || total - units != pop || total == score) return "";

        int tier = star.UnlockedLevel;
        if (star.AllThresholdsExact is { Count: > 0 } exact && (exact.Count != star.MaxLevel || exact[tier] != goal) ||
            star.AllThresholds is { Count: > 0 } shown && (shown.Count != star.MaxLevel || shown[tier] != (float)goal))
            return "";
        return FormattableString.Invariant($"F{m.SandboxFrame} | Agrarian progress uses the star score {score:G29}/{goal:G29} (gap {goal - score:G29}). Empire population {total:G29} (settlements {pop:G29}, units {units:G29}).");
    }

    // The public objective is expressed in Influence units but has its own
    // settled counter. Never derive a star update from a wallet difference.
    public static string InfluenceNote(EmpireCompleteHumanView view)
    {
        if(view?.Meta is not {} m || !LiveEraReadout.Current(view) || m.EmpireIndex<0 || m.Turn<1 ||
            m.SandboxFrame<0 || !m.IsAlive || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.WorldSeed.HasValue || view.UnavailableSections?.Count!=0 ||
            view.EraAndCulture is not {CurrentEraIndex:>0,EraStars:{} rows} ||
            rows.Any(x=>x==null) ||
            rows.Where(x=>x.Orientation=="Cultural" || x.DefinitionName=="Fame_EraStar_Cultural").Take(2).ToArray()
                is not [var star] || star.Orientation!="Cultural" || star.DefinitionName!="Fame_EraStar_Cultural" ||
            star.IsLocked==true || star.MaxLevel<1 || star.UnlockedLevel<0 || star.UnlockedLevel>=star.MaxLevel ||
            star.CurrentScoreExact is not >=0 || star.NextThresholdExact is not >0 ||
            star.CurrentScoreExact>=star.NextThresholdExact || !Visible(star))return "";
        return "Aesthete tracks Influence generation at turn start. Use the displayed star score. "+
            "Do not add one-time stock gains or subtract spending.";
    }

    // This is a rule about the active era's award pool. Neither choosing
    // a card nor estimating a technology's completion settles the award.
    public static string AwardWindow(EmpireCompleteHumanView view, bool compact=false)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,
                SeatObservationSequence:>0} meta || string.IsNullOrWhiteSpace(meta.GameId) ||
            string.IsNullOrWhiteSpace(meta.LoadId) || view.UnavailableSections is not {Count:0} ||
            !LiveEraReadout.Current(view) || view.EraAndCulture is not {CurrentEraIndex:>0,
                EraStarsRequired:>0,EraStars:{Count:>0} stars} e || CurrentRulesPanel.IsFinalEraReached(view,null) ||
            e.EraStarsEarned<e.EraStarsRequired || e.MissingChoiceDetails() ||
            (e.IsNextEraUnlocked!=true && !e.HasReservation()) ||
            (!e.HasReservation() && e.Confirmation()==true) || stars.Any(s=>s==null))return "";
        // An older capture may report a tier but omit the next award. Avoid
        // suggesting there is positive Fame still available in that case.
        if(!stars.Any(s=>s.Orientation is ("Builder" or "Cultural" or "Expansionist" or "Farmer" or
                "Merchant" or "Scientist" or "Warmonger") && s.DefinitionName=="Fame_EraStar_"+s.Orientation &&
            s.UnlockedLevel>=0 && s.UnlockedLevel<s.MaxLevel && s.IsLocked!=true &&
            s.CurrentScoreExact is >=0 && s.NextThresholdExact is >0 && s.CurrentScoreExact<s.NextThresholdExact &&
            s.FameRewardKnown==true && s.FameRewardExact is >0 &&
            stars.Count(t=>t.Orientation==s.Orientation || t.DefinitionName==s.DefinitionName)==1))return "";

        const string rule="Unearned tiers expire when your era changes, even if you transcend.";
        if(compact)return rule+" Check earned tiers in cultures/stars before confirming.";
        return rule+" Earned Fame stays. Scores can carry over to new tiers with different targets and rewards."+
            " Check earned tiers before confirming. A research ETA cannot confirm a reward.";
    }

    public static decimal? Score(EraStarDto star) => CityReadings.Value(star.CurrentScoreExact, star.CurrentScore);
    public static decimal? Target(EraStarDto star) => star.MaxLevel > 0 && star.UnlockedLevel >= star.MaxLevel
        ? null : ConstructionDuration.ObservedAmount(star.NextThresholdExact, star.NextThreshold);
    public static string ScoreText(EraStarDto star) => Score(star)?.ToString("0.###") ?? "unknown";
    public static string TargetText(EraStarDto star) => Target(star)?.ToString("0.###") ?? "unknown";

    public static decimal? Threshold(EraStarDto star, int index)
    {
        if (index < 0) return null;
        return ConstructionDuration.ObservedAmount(
            star.AllThresholdsExact?.Count > index ? star.AllThresholdsExact[index] : null,
            star.AllThresholds?.Count > index ? star.AllThresholds[index] : null);
    }

    public static decimal? RewardAmount(EraStarDto star) =>
        star.FameRewardKnown == false || star.MaxLevel > 0 && star.UnlockedLevel >= star.MaxLevel ? null :
        ConstructionDuration.ObservedAmount(star.FameRewardExact, star.FameReward);

    public static bool Visible(EraStarDto star) => star.MaxLevel > 0 && (star.UnlockedLevel > 0 ||
        Target(star).HasValue || (star.FameRewardKnown.HasValue && !string.IsNullOrWhiteSpace(star.DefinitionName)));

    // A missing category can explain any gap between the total and the visible rows.
    // Only the viewer's explicit catch-up level establishes how many stars came from that rule.
    public static int? CatchUpLevel(EmpireCompleteHumanView view) =>
        view.Meta.EmpireInfo?.EraStarCatchupInfos?.FirstOrDefault(r => r?.Level is >= 0 and < int.MaxValue)?.Level;

    public static string Reward(EraStarDto star) =>
        RewardAmount(star)?.ToString("+0.###;-0.###;+0") ?? "unknown";

    public static string AffinityBadge(EraStarDto star, List<EraStarDto> stars, string affinity)
    {
        if (!EnginePanelInspector.IsAffinityEraStar(star, affinity)) return string.Empty;
        // Old captures have only the final Fame fields. Compare the current tier with its
        // recorded peers only if their amounts agree. Never project this gap onto later tiers.
        if (!star.FameRewardKnown.HasValue && star.FameReward > 0 && star.IsLocked!=true)
        {
            var peers = stars.Where(s => s.UnlockedLevel == star.UnlockedLevel && s.IsLocked!=true &&
                s.FameRewardKnown != false && !EnginePanelInspector.IsAffinityEraStar(s, affinity))
                .Select(s => s.FameReward).Distinct().ToList();
            if (peers.Count == 1 && peers[0] > 0 && star.FameReward > peers[0])
                return $" **[AFFINITY STAR: +{star.FameReward - peers[0]:0.##}/tier]** (current tier comparison)";
        }
        return " **[AFFINITY STAR]**";
    }

    public static string History(EraStarDto star, int turn)
    {
        var history = new List<string>();
        foreach (var row in star.EarnedTiers.Where(r => r.Level > 0 && r.Level <= star.UnlockedLevel))
        {
            var fields = new List<string>();
            if (row.UnlockTurn is int t && t >= 0 && t <= turn) fields.Add($"T{t}");
            if (Threshold(star, row.Level - 1) is decimal goal) fields.Add($"target {goal:0.###}");
            if (ConstructionDuration.ObservedAmount(row.UnlockedRewardExact, row.UnlockedReward) is decimal fame) fields.Add($"reward {fame:0.###} Fame");
            if (fields.Count > 0) history.Add($"L{row.Level} ({string.Join(", ", fields)})");
        }
        return history.Count > 0 ? "  - Earned: " + string.Join(" | ", history) : "";
    }

    public static string OpeningObjectives(EmpireCompleteHumanView view)
    {
        var era = view.EraAndCulture;
        string gate = era.EraStarsRequired > 0
            ? $"Stars `{HumankindArena.CliHost.EraDisplay.StarProgress(era.EraStarsEarned,era.EraStarsRequired)}`, remaining `{Math.Max(0, era.EraStarsRequired - era.EraStarsEarned)}`"
            : "Star requirement unavailable";
        string speed = view.Meta.GameSpeedMultiplier > 0 ? $", GameSpeedMultiplier={view.Meta.GameSpeedMultiplier:0.##}x" : "";
        return $"{gate}{speed}. Targets already include game speed.";
    }

    // A legacy pick is a player-visible narrative decision. The NeedsPrehistoricTraitChoice bit
    // alone supplies neither a legal order nor the choices. Never synthesize choice IDs from it.
    public static IEnumerable<string> LegacyChoices(EmpireCompleteHumanView view, bool detailed)
    {
        var era = view.EraAndCulture;
        if (era.CurrentEraIndex != 0 && era.NeedsPrehistoricTraitChoice != true) yield break;
        bool found = false;
        if (!NarrativeScope.Scoped(view))yield break;
        foreach (var ev in view.EventsAndNotifications.PendingNarrativeEvents)
        {
            bool live=LiveSocietyReadout.Current(view);
            var entries=ev.Choices.Where(c=>NarrativeEffects.LegacyTraits(c,live).Count!=0).ToList();
            if (ev.EventGuid == 0 || entries.Count == 0) continue;
            found = true;
            var choices = new List<string>();
            foreach (var c in entries)
            {
                var effects=NarrativeEffects.LegacyTraits(c,live);
                string detail = detailed ? string.Join(", ", effects.Select(el =>
                    live ? el : MandatoryDecisionService.ExpandNarrativeEffectToken(el, ev.DefinitionName))) : c.Title;
                string status = c.IsAvailable ? "available" : $"locked {c.FailureFlags}";
                choices.Add($"choice=`{c.ChoiceIndex}` [{status}] {detail}");
            }
            string route = entries.Any(c => c.IsAvailable) ? "`resolve_event`" : "unavailable";
            yield return $"- **Legacy Trait event** ({route}, eventId=`{ev.EventGuid}`) " + string.Join(" | ", choices);
        }
        if (!found && era.NeedsPrehistoricTraitChoice == true)
            yield return "- **Prehistoric trait** pending. No selectable trait event has been reported yet.";
    }
}
