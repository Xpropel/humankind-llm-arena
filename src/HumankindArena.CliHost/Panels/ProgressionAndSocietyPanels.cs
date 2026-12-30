using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string FormatResearchCompactSummary(EmpireCompleteHumanView view)
    {
        var avail = view.Technology.AllTechnologies
            .Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view,t)==false)
            .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t))
            .ToList();
        if (avail.Count == 0 && view.Technology.AllTechnologies.Any(t=>t.State=="Available" && ResearchQueueTiming.Listed(view,t)==null))
            return "- Available technologies have unverified queue membership. Inspect the research panel.";
        if (avail.Count == 0 && IsAllTechnologiesResearched(view, out int allDoneCompleted, out int allDoneTotal))
            return ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                ? $"- **Technology Research**: All technologies researched ({allDoneCompleted}/{allDoneTotal} listed)."
                : $"- **Technology Research**: All technologies researched ({allDoneCompleted}/{allDoneTotal} — end of technology tree; Science has no further tech sink).";
        if (avail.Count==0 && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
            return "- No unqueued, available technologies were confirmed. Native tree completion=" +
                (NativeTreeCompletion(view)?.ToString()??"unknown") + ".";
        if (avail.Count == 0)
            return "- **Other Available Unqueued Technologies**: `0` (all currently unlocked technologies are already queued or completed; call `view_panel(tab=\"research\")` to inspect future branches).";

        string items = string.Join(", ", avail.Take(8).Select(t =>
        {
            var cost = ResearchQueueTiming.Cost(t);
            string turns = ResearchQueueTiming.NodeEta(view,t) ?? ResearchQueueTiming.Preview(view,cost, ResearchQueueTiming.Invested(t));
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(t.DefinitionName, t.LocalizedName) ?? t.DefinitionName;
            return $"{title}(`{t.DefinitionName}`, `{ResearchQueueTiming.Value(cost)}` Sci, `{turns}`)";
        }));
        return $"- **Other Available Unqueued Technologies (`{avail.Count}` — call `view_panel(tab=\"research\")` for full tree & unlocks)**: {items}{(avail.Count > 8 ? $", +{avail.Count - 8} more" : "")}";
    }

    public static string FormatResearchSelectableMenu(EmpireCompleteHumanView view)
    {
        var allTechs = view.Technology.AllTechnologies.Where(t => t != null && !string.IsNullOrWhiteSpace(t.DefinitionName)).ToList();
        var avail = allTechs
            .Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view,t)!=true)
            .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t))
            .ToList();

        var sb = new StringBuilder(2048);
        string availCountTag = view.Technology.AvailableCount.HasValue ? $", EngineAvailable=`{view.Technology.AvailableCount.Value}`" : string.Empty;
        sb.AppendLine($"#### Available Technologies (`{CityReadings.SignedRate(ResearchQueueTiming.Rate(view))}` Sci/turn, Stock=`{ResearchQueueTiming.Stock(view.Technology)}`{availCountTag}{ResearchQueueTiming.Source(view.Technology)})");
        if (avail.Count == 0)
        {
            if (allTechs.Count == 0)
            {
                sb.AppendLine("- No technologies are listed in this observation.");
                return sb.ToString().TrimEnd();
            }
            var lookup = allTechs.GroupBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            int completedCount = allTechs.Count(IsTechNodeCompleted);
            var queuedAvail = allTechs.Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view, t) == true).ToList();
            var locked = allTechs.Where(t => !IsTechNodeCompleted(t) && !string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase))
                .OrderBy(t => t.EraIndex).ThenBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase).ToList();
            if (queuedAvail.Count == 0 && locked.Count == 0 && completedCount > 0)
            {
                if(IsAllTechnologiesResearched(view,out _,out _))
                    sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                        ? $"- All technologies researched ({completedCount}/{allTechs.Count} completed)."
                        : $"- All technologies researched ({completedCount}/{allTechs.Count} completed — end of technology tree; Science has no further tech sink).");
                else
                    sb.AppendLine($"- {completedCount}/{allTechs.Count} listed technologies completed. Tree completion unconfirmed.");
                return sb.ToString().TrimEnd();
            }
            if (queuedAvail.Count > 0)
                sb.AppendLine($"- All {queuedAvail.Count} currently available technology(ies) are in the active Research Queue.");
            if (locked.Count > 0)
            {
                string lockedList = string.Join("; ", locked.Take(12).Select(t => FormatLockedTechDiagnostic(t, lookup)));
                sb.AppendLine($"- Locked technologies remaining ({locked.Count}): {lockedList}{(locked.Count > 12 ? $"; +{locked.Count - 12} more" : string.Empty)}");
            }
            return sb.ToString().TrimEnd();
        }

        foreach (var t in avail)
        {
            var cost = ResearchQueueTiming.Cost(t);
            string turnsLabel = ResearchQueueTiming.NodeEta(view,t) ?? ResearchQueueTiming.Preview(view,cost, ResearchQueueTiming.Invested(t));
            string unlocks = FormatTechUnlocksWithSpecialActions(t);
            string membership=ResearchQueueTiming.Listed(view,t)==null ? " | Queue status unavailable" : "";
            sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)} (Era {t.EraIndex}){membership} | Cost=`{ResearchQueueTiming.Value(ResearchQueueTiming.Invested(t))}/{ResearchQueueTiming.Value(cost)}` Sci (**{turnsLabel}**){ResearchQueueTiming.Gauge(view,t)} | Unlocks: {unlocks}");
        }
        return sb.ToString().TrimEnd();
    }

    private static void CollectCoveredUnlockIds(string entry, HashSet<string> coveredIds)
    {
        string trimmed = entry.Trim();
        if (trimmed.Length == 0) return;
        coveredIds.Add(trimmed);
        int open = trimmed.IndexOf('(');
        while (open >= 0)
        {
            int close = trimmed.IndexOf(')', open + 1);
            if (close <= open + 1) break;
            string inside = trimmed[(open + 1)..close].Trim().Trim('`');
            if (inside.Length > 0 && inside.IndexOf(' ') < 0)
                coveredIds.Add(inside);
            open = trimmed.IndexOf('(', close + 1);
        }
        int colon = trimmed.IndexOf(':');
        if (colon > 0 && colon + 1 < trimmed.Length)
        {
            string rhs = trimmed[(colon + 1)..].Trim().Trim('`');
            if (rhs.Length > 0 && rhs.IndexOf(' ') < 0)
                coveredIds.Add(rhs);
        }
    }

    private static string? DedupeNarrativeUnlockToken(string raw, HashSet<string> coveredIds)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length == 0) return null;
        if (coveredIds.Count == 0) return trimmed;
        int colon = trimmed.IndexOf(':');
        if (colon <= 0 || colon + 1 >= trimmed.Length) return trimmed;
        string prefix = trimmed[..colon];
        if (!prefix.Equals("UnlockConstructible", StringComparison.OrdinalIgnoreCase) &&
            !prefix.Equals("UnlockResource", StringComparison.OrdinalIgnoreCase) &&
            !prefix.Equals("UnlockAction", StringComparison.OrdinalIgnoreCase) &&
            !prefix.Equals("Descriptor", StringComparison.OrdinalIgnoreCase) &&
            !prefix.Equals("Constructible", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        string rhs = trimmed[(colon + 1)..].Trim();
        if (rhs.Length == 0 || rhs.Any(char.IsWhiteSpace)) return trimmed;
        var kept = new List<string>();
        foreach (string part in rhs.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string id = part.Trim();
            if (id.Length == 0 || coveredIds.Contains(id)) continue;
            coveredIds.Add(id);
            kept.Add(id);
        }
        return kept.Count == 0 ? null : $"{prefix}:{string.Join(",", kept)}";
    }

    internal static string FormatTechUnlocksWithSpecialActions(TechnologyNodeDto t)
    {
        var items = new List<string>();
        var coveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (t.NativeUnlocks != null)
        {
            foreach (var row in t.NativeUnlocks)
            {
                items.Add(PlayerUnlockFacts.Describe(row));
                if (!string.IsNullOrWhiteSpace(row.UnlockElementName))
                    coveredIds.Add(row.UnlockElementName.Trim());
            }
        }
        else if (t.ExactUnlocks.Count > 0)
        {
            foreach (var eu in t.ExactUnlocks)
            {
                if (string.IsNullOrWhiteSpace(eu)) continue;
                items.Add(eu);
                CollectCoveredUnlockIds(eu, coveredIds);
            }
        }
        else if (t.UnlockedConstructibles.Count > 0)
        {
            foreach (var u in t.UnlockedConstructibles)
            {
                if (string.IsNullOrWhiteSpace(u)) continue;
                items.Add(OfficialEnglishLocalization.FormatDefinitionLabel(null, u));
                coveredIds.Add(u.Trim());
            }
        }

        foreach (var action in t.UnlockedActions.Concat(t.UnlockedBy).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(action)) continue;
            if (t.NativeUnlocks?.Any(x => x.UnlockType == "Action" && x.UnlockElementName == action) == true) continue;
            if (coveredIds.Contains(action.Trim())) continue;
            items.Add("Action: " + action);
            coveredIds.Add(action.Trim());
        }
        items.AddRange(PlayerUnlockFacts.Slots(t).Select(slot => "Army slot: " + slot));
        foreach (var fx in NarrativeEffects.Technology(t))
        {
            if (string.IsNullOrWhiteSpace(fx)) continue;
            string? deduped = DedupeNarrativeUnlockToken(fx, coveredIds);
            if (!string.IsNullOrWhiteSpace(deduped))
                items.Add(deduped);
        }

        if (items.Count > 0)
            return string.Join(", ", items);
        return t.NativeUnlocks == null ? "No unlock reading available" : "No unlocks listed on this technology";
    }


    private static string RenderResearchPanel(EmpireCompleteHumanView view, string? targetId = null)
    {
        string selection = targetId?.Trim() ?? "";
        if (selection.Equals("completed", StringComparison.OrdinalIgnoreCase))
            return RenderCompletedTechnologiesPanel(view);
        bool expandCompleted = selection.Equals("all", StringComparison.OrdinalIgnoreCase);
        if (selection.Length > 0 && !expandCompleted && !selection.Equals("overview", StringComparison.OrdinalIgnoreCase))
            return ResearchSelection(view, selection);
        var tech = view.Technology;
        var sb = new StringBuilder(6144);
        string availHdr = tech.AvailableCount.HasValue ? $", Available=`{tech.AvailableCount.Value}`" : string.Empty;
        sb.AppendLine($"## Technology & Research Tree Panel (`{CityReadings.SignedRate(ResearchQueueTiming.Rate(view))}` Sci/turn, Completed=`{tech.CompletedCount}`{availHdr}, Stock=`{ResearchQueueTiming.Stock(tech)}`{ResearchQueueTiming.Source(view.Technology)})");

        if(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
            sb.AppendLine("- Native tree completion=" + (NativeTreeCompletion(view)?.ToString()??"unknown"));
        sb.AppendLine(ResearchHint);
        sb.AppendLine("Era index (tech counts): " + string.Join(", ", tech.AllTechnologies.GroupBy(t => t.EraIndex)
            .OrderBy(g => g.Key).Select(g => $"era:{g.Key} ({g.Count()})")));
        if (FormatTechnologyEraUnlockStatesLine(tech) is { Length: > 0 } eraUnlockLine)
            sb.AppendLine(eraUnlockLine);
        // Batch 3 (P1): a deferred UNCONFIRMED next-Era culture choice is NOT applied at Turn End
        // (TurnEndPass_ChangeFactionIfNecessary requires isNextFactionConfirmed) and hard-locks end_turn;
        // render it distinctly from the historic confirmed banner.
        string pendingCultureConfirmation = FormatPendingCultureConfirmationPanelLine(view);
        if (pendingCultureConfirmation.Length > 0)
        {
            sb.AppendLine(pendingCultureConfirmation);
        }
        else if (LiveEraReadout.Current(view))
        {
            string observed=LiveEraReadout.Transition(view);
            if(observed.Length>0)sb.AppendLine("- "+observed);
        }
        else if (TryGetNextFactionChoicePanelState(view, out _, out bool nextFactionConfirmed, out _) && nextFactionConfirmed)
        {
            string nextCult = !string.IsNullOrWhiteSpace(view.EraAndCulture.NextFactionName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(null, view.EraAndCulture.NextFactionName)
                : $"Era {view.EraAndCulture.CurrentEraIndex + 1}";
            sb.AppendLine($"- **Pending Era Transition (Effective at Turn End)**: Era `{view.EraAndCulture.CurrentEraIndex} -> {view.EraAndCulture.CurrentEraIndex + 1}` as **{nextCult}** is confirmed (`TurnEndPass_ChangeFactionIfNecessary`). Next-Era technologies remain `LockedByEra` until turn resolution — `research_queue` cannot pre-stage them mid-turn and unlocks them at the start of next turn.");
        }

        var indModeCities = view.Settlements
            .Where(s => s.IndustryModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase)))
            .Select(s => MapIdentity.Name(s.Name, $"City_{s.SettlementGuid}"))
            .ToList();
        if (indModeCities.Count > 0)
        {
            sb.AppendLine($"- **Active Affinity Conversion Notice**: `{string.Join(", ", indModeCities)}` currently has `IndustryMode` (Builder Affinity) active. Check current yields in the cities panel.");
        }

        bool allTechsResearched = IsAllTechnologiesResearched(view, out int allDoneCompleted, out _);
        if (!ResearchQueueTiming.Observed(view))
            sb.AppendLine("- **Active Research Queue** unavailable");
        else if (tech.Queue.Count > 0)
        {
            if (BoundScienceAdvice(view) && tech.Queue.Any(q => q.InvestedScienceExact == 0m))
                sb.AppendLine("Queue rows show invested Science / cost. A zero-investment entry can still be pending. Check targetId=\"completed\" to confirm research.");
            sb.AppendLine("- **Active Research Queue**: " + string.Join(" -> ", tech.Queue.Select(q =>
            {
                var node = tech.AllTechnologies.FirstOrDefault(n => n.DefinitionName.Equals(q.DefinitionName, StringComparison.OrdinalIgnoreCase));
                string uStr = node != null ? FormatTechUnlocksWithSpecialActions(node) : string.Empty;
                string uTag = !string.IsNullOrEmpty(uStr) && uStr != "Passive/Structural Unlock" ? $", Unlocks: {uStr}" : string.Empty;
                return $"[#{q.QueueIndex}] {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)} (`{ResearchQueueTiming.Progress(view, q)}` Sci, {ResearchQueueTiming.Label(view, q)}{uTag}){ResearchQueueTiming.Dependencies(tech,q.DefinitionName)}{ResearchQueueTiming.Gauge(view,node)}";
            })));
        }
        else if (allTechsResearched)
        {
            sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                ? $"- **Active Research Queue**: Complete ({allDoneCompleted} listed technologies researched)"
                : $"- **Active Research Queue**: Complete (all {allDoneCompleted} technologies researched — Science has no further tech sink)");
        }
        else
        {
            sb.AppendLine("- **Active Research Queue**: EMPTY");
        }

        sb.AppendLine();
        sb.AppendLine(FormatResearchSelectableMenu(view));

        var allLocked = tech.AllTechnologies
            .Where(t => t != null && !string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && !IsTechNodeCompleted(t))
            .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t))
            .ToList();
        if (LiveEraReadout.Current(view) && allLocked.Count>0)
        {
            sb.AppendLine("### Technology states outside the available and completed lists");
            foreach(var group in allLocked.GroupBy(t=>t.EraIndex))
            {
                var states=group.GroupBy(t=>t.State).Select(g=>$"{(string.IsNullOrWhiteSpace(g.Key)?"unreported":g.Key)}={g.Count()}");
                sb.AppendLine($"- targetId=era:{group.Key} | {string.Join(", ",states)}");
            }
            sb.AppendLine("Use add/top only for unqueued entries. Adding a LockedByTechnology entry may queue prerequisites. LockedByEra is unavailable for queueing.");
        }
        else if (!LiveEraReadout.Current(view))
        {
            var upcoming = allLocked
                .Where(t => t.EraIndex <= view.EraAndCulture.CurrentEraIndex + 1)
                .Take(24)
                .ToList();
            if (upcoming.Count == 0 && allLocked.Count > 0)
                upcoming = allLocked.Take(24).ToList();

            if (upcoming.Count > 0)
            {
                sb.AppendLine("### Upcoming Locked Technologies (Current & Next Era, up to 24; use era:N for all)");
                foreach (var t in upcoming)
                {
                    var upcomingCost = ResearchQueueTiming.Cost(t);
                    string turnsPart = ResearchQueueTiming.NodeEta(view,t) ?? ResearchQueueTiming.Preview(view,upcomingCost, ResearchQueueTiming.Invested(t));
                    string prereqs = string.Join(" OR ", t.Prerequisites.Select(p => OfficialEnglishLocalization.FormatDefinitionLabel(null, p)));
                    var missing=TurnPromptAssembler.ResolveUnsatisfiedPrerequisites(t,null);
                    string missingPart = missing.Count > 0
                        ? $" | Missing: [{string.Join(" OR ", missing)}]" : string.Empty;
                    string unlocks = FormatTechUnlocksWithSpecialActions(t);
                    sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)} (Era {t.EraIndex}, {t.State}, Cost=`{ResearchQueueTiming.Value(upcomingCost)}`, {turnsPart}) | Requires: [{prereqs}]{missingPart} | Unlocks: [{unlocks}]");
                }
                if (allLocked.Count > upcoming.Count)
                    sb.AppendLine($"- +{allLocked.Count - upcoming.Count} additional locked technology(ies) in later eras (use era:N to inspect).");
            }
        }

        var completed = tech.AllTechnologies
            .Where(IsTechNodeCompleted)
            .OrderBy(t => t.EraIndex).ThenBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (completed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"### Completed Technologies ({completed.Count})");
            if (!expandCompleted && (allTechsResearched || completed.Count > 12))
            {
                var eraSummary = tech.AllTechnologies
                    .Where(t => t != null && !string.IsNullOrWhiteSpace(t.DefinitionName))
                    .GroupBy(t => t.EraIndex)
                    .OrderBy(g => g.Key)
                    .Select(g => (Era: g.Key, Done: g.Count(IsTechNodeCompleted), Total: g.Count()))
                    .Where(e => e.Done > 0)
                    .Select(e => $"Era {e.Era} ({e.Done}/{e.Total})");
                int lastEra = completed[^1].EraIndex;
                sb.AppendLine($"- Completed by Era: {string.Join(", ", eraSummary)} — pass `targetId=\"completed\"` or `targetId=\"Era{lastEra}\"` to list individual tech names.");
            }
            else
            {
                sb.AppendLine("- " + string.Join(", ", completed.Select(t =>
                    OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName))));
            }
        }

        sb.AppendLine("- *Native Previews*: " + EmpireNativeBreakdownPanels.FormatResearchUnlockFailHint());
        return sb.ToString().TrimEnd();
    }

    private static string RenderCulturesPanel(EmpireCompleteHumanView view, string? targetId = null)
    {
        var ec = view.EraAndCulture;
        string filter = (targetId ?? string.Empty).Trim().ToLowerInvariant();
        if (filter=="investments")return InvestmentPanel.Render(view);
        bool starsOnly = filter is "stars" or "era_stars" or "erastars" or "progress" or "compact";
        bool optionsOnly = filter is "options" or "evolution" or "gallery" or "cultures";

        var sb = new StringBuilder(starsOnly ? 1536 : 4096);
        string modeSuffix = starsOnly ? " [Filter=stars]" : (optionsOnly ? " [Filter=options]" : string.Empty);
        bool isFinalEra = CurrentRulesPanel.IsFinalEraReached(view, null);
        string starProgressText = isFinalEra && ec.EraStarsEarned >= 0
            ? $"{ec.EraStarsEarned} earned (final era — no further era evolution)"
            : HumankindArena.CliHost.EraDisplay.StarProgress(ec.EraStarsEarned, ec.EraStarsRequired);
        sb.AppendLine($"## Era Stars & Culture Evolution Panel (Current Era `{ec.CurrentEraIndex}`, Stars `{starProgressText}`, NextEraUnlocked=`{ec.IsNextEraUnlocked?.ToString() ?? "unknown"}`){modeSuffix}");

        var validEraStars = ec.EraStars.Where(EraProgress.Visible).ToList();
        if (!optionsOnly && validEraStars.Count > 0)
        {
            // Match 6 Patrol #24 (FB#25): Compact single-line snapshot of all Era Star scores, thresholds, tiers,
            // and next-tier Fame right at line 2 so even aggressive continuation compaction never hides Era Stars.
            string snapshotStrip = string.Join(" | ", validEraStars.Select(s =>
            {
                bool maxed = s.UnlockedLevel >= s.MaxLevel;
                string ori = !string.IsNullOrWhiteSpace(s.LocalizedOrientation)
                    ? s.LocalizedOrientation.Trim()
                    : (!string.IsNullOrWhiteSpace(s.Orientation) ? s.Orientation : OfficialEnglishLocalization.ToPureEnglishName(s.LocalizedName, s.DefinitionName));
                string aff = IsAffinityEraStar(s, ec.AffinityOrientation) ? "*" : string.Empty;
                if (s.IsLocked==true && !maxed) return $"{ori}{aff} {s.UnlockedLevel}/{s.MaxLevel} (LOCKED; Score={EraProgress.ScoreText(s)})";
                return maxed
                    ? $"{ori}{aff} {s.UnlockedLevel}/{s.MaxLevel} (MAX; Score={EraProgress.ScoreText(s)}{FormatMaxedNegativeScoreWrapNote(s)})"
                    : $"{ori}{aff} {s.UnlockedLevel}/{s.MaxLevel}({EraProgress.ScoreText(s)}/{EraProgress.TargetText(s)},{EraProgress.Reward(s)}F)";
            }));
            sb.AppendLine($"- **Era Star Snapshot** (`*`=Affinity): {snapshotStrip}");
        }
        if (EraProgress.AwardWindow(view) is {Length:>0} awardWindow)
            sb.AppendLine("- **Era Star Fame** · "+awardWindow);
        if (!optionsOnly)
        {
            string unlockGapLine = LiveEraReadout.Current(view) ? string.Empty :
                FormatNextEraUnlockGapLine(ec, isFinalEra, validEraStars);
            if (!string.IsNullOrEmpty(unlockGapLine))
                sb.AppendLine(unlockGapLine);
        }

        sb.AppendLine($"- **Current Culture**: {OfficialEnglishLocalization.FormatDefinitionLabel(ec.CurrentFactionLocalizedName, ec.CurrentFactionName)} (`{ec.AffinityOrientation}`, AffinityFameMultiplier=`x{CityReadings.Text(CityReadings.Value(ec.CulturalEraStarFameMultiplierExact, ec.CulturalEraStarFameMultiplier))}`)");
        if (!starsOnly && !string.IsNullOrWhiteSpace(ec.CurrentFactionName))
            sb.AppendLine($"- Current culture card · view_panel(tab=\"cultures\", targetId=\"effects:{ec.CurrentFactionName}\")");
        if (!starsOnly && CultureCardText.Selected(ec) is string pendingCard &&
            !string.Equals(pendingCard,ec.CurrentFactionName,StringComparison.OrdinalIgnoreCase))
            sb.AppendLine($"- Selected culture card · view_panel(tab=\"cultures\", targetId=\"effects:{pendingCard}\")");
        if (!starsOnly && !optionsOnly && ec.HistoricalFactionNames!=null)
            foreach (string previous in ec.HistoricalFactionNames.Where(name=>!string.IsNullOrWhiteSpace(name) &&
                !string.Equals(name,ec.CurrentFactionName,StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal))
                sb.AppendLine($"- Earlier culture card · view_panel(tab=\"cultures\", targetId=\"effects:{previous}\")");
        if (!starsOnly && !optionsOnly)
        {
            if (ec.CurrentEmblematicQuarterNames is { Count:>0 } quarters)
                sb.AppendLine("- **Current Emblematic Quarters**: " + string.Join(" | ", quarters.Select(q => FormatCurrentEmblematicQuarterEntry(view, q))));
            if (ec.CurrentEmblematicQuarterNames?.Count>0 || ec.EmblematicUnitNames.Count>0 || ec.LegacyTraitNames.Count>0)
                sb.AppendLine("- Read one current quarter, unit or legacy trait with effects:<memberId>.");
            if (HumankindArena.PlayerScope.EmpirePreviewChecks.CurrentLegacyOffered(view))
                sb.AppendLine("- Current era collection · view_panel(tab=\"cultures\", targetId=\"legacy_current\")");
            sb.AppendLine($"- **Active Legacy Traits**: {string.Join(", ", ec.LegacyTraitNames.Select(lt => OfficialEnglishLocalization.FormatDefinitionLabel(null, lt)))}");
            sb.AppendLine($"- **Emblematic Units**: {string.Join(", ", ec.EmblematicUnitNames.Select(eu => OfficialEnglishLocalization.FormatDefinitionLabel(null, eu)))}");
        }
        // v0.6.5 (P1-7 / ACT-01): legal-target list + cooldown/budget for the active affinity ability so a
        // rejected `use_affinity` call can be re-targeted without trial-and-error (viewer-safe DTO facts only).
        if (!optionsOnly)
        {
            string affinityTargetLine = FormatCulturesAffinitySummary(view);
            if (!string.IsNullOrEmpty(affinityTargetLine))
                sb.AppendLine($"- **`use_affinity` Target Legality** (`{ec.AffinityOrientation}` — engine own-target/adjacency/sphere/cooldown/budget facts): {affinityTargetLine}");
            string affinityUsageLine = FormatUseAffinityUsageGuidance(ec.AffinityOrientation, compact: starsOnly);
            if (!string.IsNullOrEmpty(affinityUsageLine))
            {
                if (ec.AffinityTargets?.Ability == AffinityChoices.Expansionist && AffinityChoices.Scoped(view))
                    affinityUsageLine += " Read Target Legality above for this empire order. `unitAbility` expects an engine unit ability ID.";
                sb.AppendLine(affinityUsageLine);
            }
        }

        // Batch 3 (P1): next-Era culture-choice state machine (chosen/confirmed/can-confirm/can-cancel/
        // failure flags + pending-since-turn) rendered from the consolidated NextFactionChoice DTO with
        // the legacy fields as fallback. Viewer-own pending state only; never foreign data.
        string nextFactionChoiceSection = FormatNextFactionChoicePanelSection(view);
        if (!string.IsNullOrEmpty(nextFactionChoiceSection))
            sb.AppendLine(nextFactionChoiceSection);
        if (LiveEraReadout.FormatCulturePanelWarnings(view) is { Length: > 0 } eraWarnings)
            sb.AppendLine(eraWarnings);

        foreach (var legacy in EraProgress.LegacyChoices(view, detailed: true)) sb.AppendLine(legacy);
        if (!optionsOnly)
        {
            sb.AppendLine("### Era Star Progress");
            var ownCityTerrsPanel = view.Settlements
                .Where(s => s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                .SelectMany(s =>
                {
                    var ids = new List<int>(s.AttachedTerritoryIndices ?? new List<int>());
                    if (s.MainTerritoryIndex >= 0) ids.Add(s.MainTerritoryIndex);
                    return ids;
                })
                .Distinct()
                .OrderBy(id => id)
                .ToList();
            foreach (var s in validEraStars)
            {
                bool isMaxed = s.UnlockedLevel >= s.MaxLevel;
                string sLabel = OfficialEnglishLocalization.FormatDefinitionLabel(s.LocalizedName, s.DefinitionName);
                string orientDisplay = !string.IsNullOrWhiteSpace(s.LocalizedOrientation) ? s.LocalizedOrientation.Trim() : s.Orientation;
                bool liveExpFormat = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17);
                bool expBelowPeak = string.Equals(s.Orientation, "Expansionist", StringComparison.OrdinalIgnoreCase) &&
                                    ownCityTerrsPanel.Count > 0 &&
                                    EraProgress.Score(s) is decimal expPeak &&
                                    ownCityTerrsPanel.Count < expPeak;
                decimal? expLiveNeed = expBelowPeak && EraProgress.Target(s) is decimal expTgtMetric
                    ? Math.Max(0m, expTgtMetric - ownCityTerrsPanel.Count)
                    : (decimal?)null;
                string expPeakMetricNote = expBelowPeak
                    ? (expLiveNeed.HasValue
                        ? $" (engine's \"current value\" = historical peak {EraProgress.ScoreText(s)}; live={ownCityTerrsPanel.Count}, need +{expLiveNeed.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} live)"
                        : $" (engine's \"current value\" = historical peak {EraProgress.ScoreText(s)}; live={ownCityTerrsPanel.Count})")
                    : string.Empty;
                string era0Metric = !string.IsNullOrWhiteSpace(s.LocalizedDescription)
                    ? $" [Metric: {s.LocalizedDescription.Trim()}{expPeakMetricNote}]{FormatMaxedNegativeScoreWrapNote(s)}"
                    : (ec.CurrentEraIndex == 0 || (s.DefinitionName?.Contains("Prehistoric", StringComparison.OrdinalIgnoreCase) ?? false)
                        ? $" [Metric: {GetEra0NeolithicStarMetric(s)}]"
                        : string.Empty);
                string affTag = EraProgress.AffinityBadge(s, validEraStars, ec.AffinityOrientation);
                string thresholdsTag = FormatEraStarThresholdsTag(s);
                string expTerrList = ownCityTerrsPanel.Count > 0
                    ? string.Join(",", ownCityTerrsPanel.Select(id => $"#{id}"))
                    : string.Empty;
                string expDetail = string.Equals(s.Orientation, "Expansionist", StringComparison.OrdinalIgnoreCase) && ownCityTerrsPanel.Count > 0
                    ? (!expBelowPeak
                        ? $" | LiveCityTerritories=`{ownCityTerrsPanel.Count}` [{expTerrList}]"
                        : (!liveExpFormat
                            ? $" | LiveCityTerritories=`{ownCityTerrsPanel.Count}` [{expTerrList}] (PeakHighWater=`{EraProgress.ScoreText(s)}` — live City territories must exceed `{EraProgress.ScoreText(s)}` to advance further)"
                            : string.Empty))
                    : string.Empty;
                if (!isMaxed && s.IsLocked==true)
                    sb.AppendLine($"- **{sLabel}** ({orientDisplay}){era0Metric}{affTag} Level {s.UnlockedLevel}/{s.MaxLevel} (LOCKED) | Score {EraProgress.ScoreText(s)}{expDetail}{thresholdsTag}");
                else if (isMaxed)
                {
                    string maxedScorePart = expBelowPeak && liveExpFormat
                        ? $"HighWaterScore={EraProgress.ScoreText(s)} (L{s.UnlockedLevel}; LiveCityTerritories={ownCityTerrsPanel.Count} [{expTerrList}] — non-decreasing peak)"
                        : $"Score `{EraProgress.ScoreText(s)}`{FormatMaxedNegativeScoreWrapNote(s)}{expDetail}";
                    sb.AppendLine($"- **{sLabel}** (`{orientDisplay}`){era0Metric}{affTag}: Level `{s.UnlockedLevel}/{s.MaxLevel}` (MAXED) | {maxedScorePart}{thresholdsTag} | No further tier or Fame reward in current Era");
                }
                else
                {
                    string activeScorePart;
                    if (expBelowPeak && liveExpFormat && EraProgress.Target(s) is decimal expTarget)
                    {
                        decimal needLive = Math.Max(0m, expTarget - ownCityTerrsPanel.Count);
                        string needText = needLive.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                        string extraPeakNote = string.IsNullOrWhiteSpace(s.LocalizedDescription) ? expPeakMetricNote : string.Empty;
                        activeScorePart = $"HighWaterScore={EraProgress.ScoreText(s)}/{EraProgress.TargetText(s)} (L{s.UnlockedLevel}; LiveCityTerritories={ownCityTerrsPanel.Count} [{expTerrList}] — non-decreasing peak, need +{needText} live City territories to reach {EraProgress.TargetText(s)} for L{s.UnlockedLevel + 1}){extraPeakNote}";
                    }
                    else
                    {
                        activeScorePart = $"Score `{EraProgress.ScoreText(s)} / {EraProgress.TargetText(s)}`{expDetail}";
                    }
                    sb.AppendLine($"- **{sLabel}** (`{orientDisplay}`){era0Metric}{affTag}: Level `{s.UnlockedLevel}/{s.MaxLevel}` | {activeScorePart} | Next Reward `{EraProgress.Reward(s)}` Fame (for L{s.UnlockedLevel + 1}){thresholdsTag}");
                    if (!isFinalEra && ViewerEraStars.LegacyPreview(view.Meta.BridgeVersion) &&
                        CityReadings.Value(s.ExtraThresholdExact, s.ExtraThreshold) is decimal extra &&
                        extra > 0m)
                    {
                        // ExtraThreshold advances this star's occurrence parameter in the
                        // base expression. The actual next target also depends on the score
                        // and delta at that time, and the star may not recur next era.
                        string meaning=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)
                            ? "Base threshold for this star's next occurrence (actual target may differ)"
                            : "Next-era L1 preview";
                        sb.AppendLine($"  - {meaning}: {extra.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");
                    }
                    if (ConstructionDuration.ObservedAmount(s.CurrentRewardBeforeFameBonusExact, s.CurrentRewardBeforeFameBonus) is decimal raw && raw != EraProgress.RewardAmount(s))
                        sb.AppendLine(LiveEraReadout.RewardRoundingNote(s, raw));
                }
                if (s.Orientation == "Farmer" && EraProgress.AgrarianNote(view) is { Length: > 0 } agrarian)
                    sb.AppendLine("  " + agrarian);
                if(s.Orientation=="Cultural" && EraProgress.InfluenceNote(view) is {Length:>0} influence)
                    sb.AppendLine("  "+influence);
                string history = EraProgress.History(s, view.Meta.Turn);
                if (history.Length > 0) sb.AppendLine(history);
            }
            var catchupStars = EraProgress.CatchUpLevel(view);
            if (catchupStars > 0)
            {
                string? definition = view.Meta.EmpireInfo?.EraStarCatchupInfos?.FirstOrDefault(x => x.Level == catchupStars)?.EraStarCatchupDefinitionName;
                string name = string.IsNullOrWhiteSpace(definition) ? "" : $" (`{definition}`)";
                sb.AppendLine($"- **Competitive Spirit Era Star{name} [Catch-Up]**: `+{catchupStars}` star(s) earned (Fame not reported) | {EraCatchUp.Describe(view.Meta)}.");
            }
            else if (ec.CurrentEraIndex >= 1 && ec.IsNextEraUnlocked==false)
            {
                string catchupState = EraCatchUp.Describe(view.Meta);
                sb.AppendLine($"- **Era Star Catch-Up (Competitive Spirit)**: `{catchupStars?.ToString() ?? "unknown"}` held | {catchupState}.");
            }

            if (ec.CurrentEraIndex == 0)
                sb.AppendLine($"- *Era 0 Neolithic Rule*: {EraProgress.OpeningObjectives(view)}");
            if (starsOnly)
            {
                sb.AppendLine("- *Filter=`stars`*: Gallery omitted (`targetId=\"options\"` for choices; omit for full).");
                return sb.ToString().TrimEnd();
            }

            if (ec.CurrentEraIndex > 0 && !LiveEraReadout.Current(view))
            {
                sb.AppendLine("- *Rule*: Match-cumulative category scores do NOT reset to 0 on Era advance. Earned tiers reset for the new Era and unearned tiers close. `Builder` counts completed Districts, Extractors and Wonders, including `ReplacesBuilt` overbuilds. It tracks completions throughout the match.");
                sb.AppendLine("- **Era-Advance Threshold Rule**: The game uses your score on entering the new Era. For the standard tiers, `L1 = Min(EraBase, ScoreAtEntry + Delta1)`, `L2 = Max(ScoreAtEntry, L1) + Delta2` and `L3 = L2 + Delta3`. Each target rounds down to a whole point.");
                sb.AppendLine("- If `ScoreAtEntry + Delta1 < EraBase`, partial progress toward an unearned current-Era tier does NOT carry over. Each additional point raises the new target by the same amount. Once L1 reaches the EraBase cap, excess progress counts toward L1. The native UI does not preview next-Era numeric thresholds.");
                sb.AppendLine("- In the current Era, every unmaxed `Next Reward` is real & earnable if its target is reached before the era closes. Displayed rewards already include this empire's Fame bonus.");
            }
            sb.AppendLine("- *Narrow Filter Tip*: Pass `view_panel(tab=\"cultures\", targetId=\"stars\")` for compact Era Star progress only, or `targetId=\"options\"` for Next-Era Culture choices only. *Merchant Star Rule*: accrues positive `MoneyNet` income ONLY per turn at turn start (lump-sum Money gains credit `MoneyStock` only and do NOT increment the `Merchant` Era Star; spending Money Stock never subtracts).");
            var activeOsmosis = view.CultureAndCivics?.ActiveOsmosisEvents;
            if (activeOsmosis != null && activeOsmosis.Count > 0)
            {
                sb.AppendLine("### Active Cultural Osmosis Events");
                sb.AppendLine("- *Order Routing*: `OrderPurchaseCulturalOsmosisEvent` applies strictly to `{3=TechnologyForSale, 5=CivicsShakedown}` (not `2=ScientificOsmosis`).");
                for (int oi = 0; oi < activeOsmosis.Count; oi++)
                {
                    var os = activeOsmosis[oi]; if (os == null) continue;
                    string originTag = os.SpyingOsmosis == true ? " [SPY OSMOSIS]"
                        : (os.SpyingOsmosis == false ? " [Organic Osmosis]" : string.Empty);
                    string fromTag = os.InfluencerEmpireIndex >= 0 ? $"E{os.InfluencerEmpireIndex}" : "unidentified";
                    string terrTag = os.TerritoryIndex >= 0 ? $", Terr#{os.TerritoryIndex}" : string.Empty;
                    string itemPart = !string.IsNullOrWhiteSpace(os.ItemName) ? $", Item=`{os.ItemName}`" : string.Empty;
                    string choicePart = !string.IsNullOrWhiteSpace(os.CivicChoiceName) ? $", Choice=`{os.CivicChoiceName}`" : string.Empty;
                    string detailsPart = !os.Receiver.HasValue && !string.IsNullOrWhiteSpace(os.Details) ? $" ({os.Details})" : string.Empty;
                    sb.AppendLine(FormatActiveOsmosisEventLine(view, os, oi, originTag, fromTag, terrTag, itemPart, choicePart, detailsPart));
                }
            }
        }

        if (ec.NextEraCultureOptions.Count > 0)
        {
            sb.AppendLine("### Next-Era Culture Options (`advance_era`; `defer=true` reserves without confirming)");
            sb.AppendLine("- Engine cards accept effects:<FactionName> or effects:<memberId>. Use a listed legacy trait, quarter or unit ID. For a shared ID, use effects:<FactionName>:<memberId>. Viewing a card does not unlock it.");
            TryGetNextFactionChoicePanelState(view, out _, out _, out bool cultureChoicePending);
            if (cultureChoicePending)
            {
                sb.AppendLine("- A culture is RESERVED. The gallery is for reference while confirmation is pending.");
            }
            bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
            foreach (var c in ec.NextEraCultureOptions.Where(x =>
                         !string.Equals(x.FactionName, ec.CurrentFactionName, StringComparison.OrdinalIgnoreCase)))
            {
                void ListReferences(string title, List<CultureDefinitionReference>? cards, string legacy, List<string>? details)
                {
                    var cleanedDetails = new List<string>();
                    if (details is { Count: > 0 })
                    {
                        foreach (string rawDetail in details)
                        {
                            string? clean = OfficialEnglishLocalization.SanitizeLiveEffectLine(rawDetail);
                            if (string.IsNullOrWhiteSpace(clean)) continue;
                            if (!cleanedDetails.Any(d => d.Equals(clean, StringComparison.OrdinalIgnoreCase)))
                                cleanedDetails.Add(clean);
                        }
                    }

                    if (cards == null)
                    {
                        if (!string.IsNullOrWhiteSpace(legacy))
                            sb.AppendLine($"  - {title} **{legacy}**" + (cleanedDetails.Count > 0 ? " · " + string.Join("; ", cleanedDetails) : ""));
                        return;
                    }

                    var shownDescriptions = new List<string>();
                    foreach (var reference in cards)
                    {
                        string name = CultureCardText.Title(reference);
                        string? cardDesc = CultureCardText.Description(reference, 480, allowLegacyDb: !live0620);
                        string? description = null;
                        if (cards.Count == 1 && cleanedDetails.Count > 0)
                        {
                            var merged = new List<string>(cleanedDetails);
                            if (!string.IsNullOrWhiteSpace(cardDesc) &&
                                !merged.Any(d => d.Contains(cardDesc, StringComparison.OrdinalIgnoreCase) ||
                                                 cardDesc.Contains(d, StringComparison.OrdinalIgnoreCase)))
                            {
                                merged.Add(cardDesc);
                            }
                            description = TruncateWonderTextAtWordBoundary(string.Join("; ", merged), 600);
                        }
                        else
                        {
                            description = cardDesc;
                        }
                        if (!string.IsNullOrWhiteSpace(description))
                            shownDescriptions.Add(description);
                        sb.AppendLine($"  - {title} **{name}** [`{reference.DefinitionName}`]" +
                            (!string.IsNullOrWhiteSpace(description) ? " · " + description
                                : $" · effects:{c.FactionName}:{reference.DefinitionName}"));
                    }

                    if (cards.Count > 1 && cleanedDetails.Count > 0)
                    {
                        var remaining = cleanedDetails
                            .Where(d => !shownDescriptions.Any(s => s.Contains(d, StringComparison.OrdinalIgnoreCase)))
                            .ToList();
                        if (remaining.Count > 0)
                            sb.AppendLine($"  - {title} Effects · {TruncateWonderTextAtWordBoundary(string.Join("; ", remaining), 600)}");
                    }
                }

                string lockTag = c.LockingEmpireIndex is int owner && SocietyVisibility.VisibleCultureLock(view.Meta,c,owner)
                    ? $", LockedBy=`Empire #{owner}`" : string.Empty;
                sb.AppendLine($"- **{OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.FactionName)}** | FactionName=`{c.FactionName}` | Affinity=`{c.Orientation}` | Available=`{c.IsAvailable}` (`{c.Status}`{lockTag})");
                ListReferences("Legacy Trait",c.LegacyTraits,c.LegacyTraitName,c.LegacyTraitEffects);
                ListReferences("Emblematic Quarter",c.EmblematicQuarters,c.EmblematicQuarterName,c.EmblematicQuarterEffects);
                if (c.EmblematicUnits != null && c.EmblematicUnits.Count > 0)
                    ListReferences("Emblematic Unit", c.EmblematicUnits, string.Empty, new List<string>());
                else if (c.EmblematicUnitNames.Count > 0)
                    sb.AppendLine($"  - Emblematic Units: {string.Join(", ", c.EmblematicUnitNames.Select(eu => OfficialEnglishLocalization.FormatDefinitionLabel(null, eu)))}");
            }
            var retain = ec.NextEraCultureOptions.FirstOrDefault(c =>
                string.Equals(c.FactionName, ec.CurrentFactionName, StringComparison.OrdinalIgnoreCase));
            if (retain != null)
            {
                bool canRetain = retain.IsAvailable && ActionAvailabilityEvaluator.EvaluateToolAvailability("advance_era", view).IsAvailable;
                string action = canRetain ? "`advance_era(transcend=true)`" : $"unavailable ({retain.Status})";
                sb.AppendLine($"- **Transcendence Option**: Re-selecting your current Culture is identical to Transcending. Current availability: {action}.");
            }
        }
        else if (optionsOnly)
        {
            sb.AppendLine("- No Next-Era Culture options are currently listed (already in final Era or catalog unavailable).");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatEraStarThresholdsTag(EraStarDto s)
    {
        int exactCount = s.AllThresholdsExact != null ? s.AllThresholdsExact.Count : 0;
        int rawCount = s.AllThresholds != null ? s.AllThresholds.Count : 0;
        int count = Math.Max(exactCount, rawCount);
        if (count <= 0) return string.Empty;
        var tiers = new List<string>(count);
        for (int ti = 0; ti < count; ti++)
        {
            if (EraProgress.Threshold(s, ti) is decimal tv)
                tiers.Add($"L{ti + 1}:{CityReadings.Text(tv)}");
        }
        return tiers.Count > 0 ? $" | Thresholds: {string.Join(", ", tiers)}" : string.Empty;
    }

    private static string FormatCurrentEmblematicQuarterEntry(EmpireCompleteHumanView view, string defName)
    {
        if (string.IsNullOrWhiteSpace(defName)) return string.Empty;
        string def = defName.Trim();
        AvailableConstructionDto? match = null;
        if (view?.Settlements != null)
        {
            foreach (var city in view.Settlements)
            {
                if (city?.AvailableConstructions == null) continue;
                var found = city.AvailableConstructions.FirstOrDefault(a =>
                    a != null && string.Equals(a.DefinitionName, def, StringComparison.OrdinalIgnoreCase));
                if (found == null) continue;
                if (match == null || (match.EffectLines is not { Count: > 0 } && found.EffectLines is { Count: > 0 }))
                    match = found;
                if (match.EffectLines is { Count: > 0 } && !string.IsNullOrWhiteSpace(match.LocalizedName))
                    break;
            }
        }
        string label = OfficialEnglishLocalization.FormatDefinitionLabel(match?.LocalizedName, def);
        if (match?.EffectLines is { Count: > 0 })
        {
            var cleanFx = match.EffectLines
                .Select(OfficialEnglishLocalization.SanitizeLiveEffectLine)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => l!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (cleanFx.Count > 0)
                return $"{label}: {string.Join("; ", cleanFx)}";
        }
        return label;
    }

    private static string FormatMaxedNegativeScoreWrapNote(EraStarDto s) =>
        s != null && s.MaxLevel > 0 && s.UnlockedLevel >= s.MaxLevel &&
        EraProgress.Score(s) is decimal sc && sc < 0m
            ? " [engine 32-bit FixedPoint wrap on maxed total]"
            : string.Empty;

    public static string FormatNextEraUnlockGapLine(EraAndCultureState ec, bool isFinalEra, List<EraStarDto> validEraStars) => FormatNextEraUnlockGapLine(ec, isFinalEra, validEraStars, showOverflowCount: false);
    public static string FormatNextEraUnlockGapLine(EraAndCultureState ec, bool isFinalEra, List<EraStarDto> validEraStars, bool showOverflowCount)
    {
        if (ec == null || isFinalEra || ec.IsNextEraUnlocked == true ||
            ec.EraStarsRequired <= 0 || ec.EraStarsEarned < 0 || ec.EraStarsEarned >= ec.EraStarsRequired)
            return string.Empty;

        int needed = ec.EraStarsRequired - ec.EraStarsEarned;
        string eraPart = ec.CurrentEraIndex >= 0 ? $" for Era `{ec.CurrentEraIndex + 1}`" : string.Empty;
        string header = $"- **Next-Era Unlock Gap**: Need `{needed}` more Era Star{(needed == 1 ? "" : "s")} (`{ec.EraStarsEarned}/{ec.EraStarsRequired}`){eraPart}";

        var candidates = new List<(string Label, int NextLevel, decimal Score, decimal Target, decimal Remaining, decimal Ratio)>();
        if (validEraStars != null)
        {
            foreach (var s in validEraStars)
            {
                if (s == null || s.IsLocked==true || s.MaxLevel <= 0 || s.UnlockedLevel >= s.MaxLevel)
                    continue;
                if (EraProgress.Score(s) is not decimal score)
                    continue;
                if (EraProgress.Target(s) is not decimal target || target <= 0m)
                    continue;
                decimal remaining = Math.Max(0m, target - score);
                decimal ratio = remaining / target;
                string label = !string.IsNullOrWhiteSpace(s.LocalizedOrientation)
                    ? s.LocalizedOrientation.Trim()
                    : (!string.IsNullOrWhiteSpace(s.Orientation)
                        ? s.Orientation.Trim()
                        : OfficialEnglishLocalization.ToPureEnglishName(s.LocalizedName, s.DefinitionName));
                candidates.Add((label, s.UnlockedLevel + 1, score, target, remaining, ratio));
            }
        }

        if (candidates.Count == 0)
            return header + ".";

        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var closest = candidates.OrderBy(c => c.Ratio).ThenBy(c => c.Remaining).ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase).Take(3)
            .Select(c => $"{c.Label} L{c.NextLevel} ({c.Score.ToString("0.###", ci)}/{c.Target.ToString("0.###", ci)}, +{c.Remaining.ToString("0.###", ci)})");
        return $"{header} — closest: {string.Join(", ", closest)}{(showOverflowCount && candidates.Count > 3 ? $" (+{candidates.Count - 3} more)" : string.Empty)}.";
    }

    public static string GetEra0NeolithicStarMetric(EraStarDto? st)
    {
        if (st == null) return "Neolithic progress";
        if (!string.IsNullOrWhiteSpace(st.LocalizedDescription))
            return st.LocalizedDescription.Trim();
        string def = st.DefinitionName ?? string.Empty;
        string ori = st.Orientation ?? string.Empty;
        if (def.Contains("Growth", StringComparison.OrdinalIgnoreCase) ||
            ori.Equals("Farmer", StringComparison.OrdinalIgnoreCase) ||
            ori.Equals("Agrarian", StringComparison.OrdinalIgnoreCase))
            return "Tribe Pop (grown via Food Curiosities & hunts)";
        if (def.Contains("Knowledge", StringComparison.OrdinalIgnoreCase) ||
            ori.Equals("Scientist", StringComparison.OrdinalIgnoreCase))
            return "Knowledge Curiosities collected — NOT technologies";
        if (def.Contains("Military", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("Hunter", StringComparison.OrdinalIgnoreCase) ||
            ori.Equals("Warmonger", StringComparison.OrdinalIgnoreCase) ||
            ori.Equals("Militarist", StringComparison.OrdinalIgnoreCase))
            return "Animals hunted / units defeated";
        return "Neolithic progress";
    }

    public static string FormatEra0NeolithicStarShortLabel(EraStarDto st)
    {
        string name = !string.IsNullOrWhiteSpace(st.LocalizedName)
            ? OfficialEnglishLocalization.ToPureEnglishName(st.LocalizedName, st.DefinitionName)
            : (!string.IsNullOrWhiteSpace(st.LocalizedOrientation)
                ? st.LocalizedOrientation.Trim()
                : OfficialEnglishLocalization.ToPureEnglishName(st.Orientation, st.DefinitionName));
        string ori = !string.IsNullOrWhiteSpace(st.LocalizedOrientation)
            ? st.LocalizedOrientation.Trim()
            : OfficialEnglishLocalization.ToPureEnglishName(st.Orientation, st.DefinitionName);
        string metric = GetEra0NeolithicStarMetric(st);
        return $"{name} [`{ori}` / {metric}]";
    }

    public static bool IsAffinityEraStar(EraStarDto? star, string? empireAffinityOrientation)
    {
        if (star == null) return false;
        if (star.IsAffinityStar.HasValue) return star.IsAffinityStar.Value;
        return IsAffinityEraStar(star.Orientation, empireAffinityOrientation);
    }

    public static bool IsAffinityEraStar(string? starOrientation, string? empireAffinityOrientation)
    {
        if (string.IsNullOrWhiteSpace(starOrientation) || string.IsNullOrWhiteSpace(empireAffinityOrientation))
            return false;
        static string Norm(string s) => s.Trim().ToLowerInvariant() switch
        {
            "aesthete" or "cultural" or "culture" => "aesthete",
            "militarist" or "warmonger" or "military" => "militarist",
            "agrarian" or "farmer" or "food" => "agrarian",
            "builder" or "industry" => "builder",
            "scientist" or "science" => "scientist",
            "merchant" or "money" => "merchant",
            "expansionist" or "expansion" => "expansionist",
            "diplomat" or "diplomatic" => "diplomat",
            var x => x
        };
        return string.Equals(Norm(starOrientation), Norm(empireAffinityOrientation), StringComparison.Ordinal);
    }

    public static string HumanizeAffinityFailureFlags(
        string? rawFlags,
        EmpireCompleteHumanView? view = null,
        bool compact = false) =>
        V065RenderFacts.HumanizeAffinityFailureFlags(rawFlags, view, compact);

    public static string FormatAffinityTargetAvailability(EmpireCompleteHumanView? view) =>
        view != null ? FormatCulturesAffinitySummary(view) : string.Empty;

    private static string FormatUseAffinityUsageGuidance(string? affinityOrientation, bool compact = false)
    {
        if (string.IsNullOrWhiteSpace(affinityOrientation))
            return string.Empty;
        if (affinityOrientation.Trim().Equals("Merchant", StringComparison.OrdinalIgnoreCase))
            return "- **`use_affinity` Usage**: `use_affinity(ability=\"merchant_power_investor\", x=<int>, y=<int>)` — inspect eligible deposits via `view_panel(tab=\"cultures\", targetId=\"investments\")` (not `diplomacy/ability_fx`).";
        string ability = AffinityChoices.Current(affinityOrientation);
        if (string.IsNullOrEmpty(ability))
            return string.Empty;
        string param = AffinityChoices.Param(ability);
        string paramTarget = param switch
        {
            "territoryId" => "<own integer territoryId>",
            "armyId" => "<own armyId on foreign Outpost/AdminCenter>",
            _ => "<own cityId>"
        };
        string toggleNote = ability is AffinityChoices.Builder or AffinityChoices.Scientist
            ? (compact ? "; re-call on active city to toggle off" : (ability == AffinityChoices.Builder ? " (IndustryMode: diverts Science and Money toward Industry, max 1 city empire-wide; re-call on active city to toggle off once MinActiveLockTurns=0; exact diversion is not pre-simulated pre-order)" : " (ScienceMode: diverts Industry and Money toward Science, max 1 city empire-wide; re-call on active city to toggle off once MinActiveLockTurns=0; exact diversion is not pre-simulated pre-order)"))
            : (ability == AffinityChoices.Expansionist ? "; re-call on annexing army to stop" : string.Empty);
        return $"- **`use_affinity` Usage**: `use_affinity(ability=\"{ability}\", {param}={paramTarget})`{toggleNote} — use listed `{param}` targets above (costs/cooldowns are live here, not `diplomacy/ability_fx`).";
    }

    private static string FormatCulturesAffinitySummary(EmpireCompleteHumanView view) =>
        FormatCulturesAffinitySummaryWithLimit(view, LegacySharedCooldownSampleLimit);

    private static string FormatIndividualAffinityTargets(EmpireCompleteHumanView view)
    {
        var ec = view.EraAndCulture;
        string rendered = LiveSocietyReadout.Current(view) ? AffinityChoicePanel.Overview(view, int.MaxValue)
            : ec.AffinityTargets != null ? AffinityChoicePanel.Render(view, int.MaxValue)
            : V065RenderFacts.FormatAffinityTargetAvailability(view);
        if (ec.AffinityTargets == null && !string.IsNullOrEmpty(rendered) &&
            rendered.Contains("ActionNotReady", StringComparison.OrdinalIgnoreCase) &&
            !rendered.Contains("next ready", StringComparison.OrdinalIgnoreCase) &&
            ec.AffinityStatus != null &&
            ec.AffinityStatus.TryGetValue("CooldownTurns", out string? cdRaw) &&
            int.TryParse(cdRaw, out int empCd) && empCd > 0)
        {
            rendered += $" [RemainingCooldownTurns=`{empCd}t`, next ready Turn `T{view.Meta.Turn + empCd}`]";
        }
        return rendered;
    }
}
