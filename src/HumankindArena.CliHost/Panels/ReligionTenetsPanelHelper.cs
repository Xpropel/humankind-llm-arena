using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Renders the Religious Tenets section of <c>view_panel(tab="religion")</c>,
/// compacting already-claimed foreign tenets and unpicked tenets in closed/filled tiers
/// on large catalogs (>= 10 tenets) without losing any tenet ID, owner, or active/open effect.
/// </summary>
internal static class ReligionTenetsPanelHelper
{
    internal static void AppendTenetsSection(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        ReligionCompleteState rel,
        ReligionSummaryDto? myRel,
        Dictionary<string, string> tenetLocalizedByDef,
        (bool IsLocked, string ChoiceLabel, bool IsStateAtheism) irrelLock,
        (bool IsAvailable, string Reason) pick,
        decimal? totalEmpirePop,
        bool live,
        bool live0620,
        bool highCapacity = false)
    {
        int currentTier = ActionAvailabilityEvaluator.ResolveCurrentTenetTier(rel, view);
        int maxTier = ActionAvailabilityEvaluator.ResolveMaxTenetTier(rel, view);
        int activeSelectableTier = rel.StateReligionIndex < 0 ? 0 : currentTier + 1;
        string curFollowers = myRel?.FollowersCount?.ToString() ?? "?";

        var myAdoptedSet = new HashSet<string>(
            myRel?.AdoptedTenetNames ?? new List<string>(),
            StringComparer.OrdinalIgnoreCase);
        bool tenetsPopulatedByBridge = rel.TenetsEffectsPopulatedByBridge == true || live0620;
        var validTenets = (rel.Tenets ?? new List<TenetDto>()).Where(t => t != null && t.TierIndex >= 0).ToList();
        bool compactClosedAndClaimed = !highCapacity && validTenets.Count >= 10;
        bool anyCompacted = false;

        sb.AppendLine("### All Religious Tenets" + (maxTier >= 0 ? $" (Tiers 0–{maxTier})" : ""));
        if (!irrelLock.IsLocked && rel.StateReligionIndex >= 0 && maxTier >= 0 && currentTier >= maxTier)
            sb.AppendLine($"- **All Tenet Tiers (0–{maxTier}) Maxed**");
        if (rel.NextTierFailureFlags != null)
            sb.AppendLine($"- Next-tier action flags `{rel.NextTierFailureFlags}`. Founding uses a separate action.");

        foreach (var grp in validTenets.GroupBy(t => t.TierIndex).OrderBy(g => g.Key))
        {
            int threshold = ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(rel, grp.Key, view);
            string tierReqFollowers = threshold >= 0 ? threshold.ToString() : "?";
            string engineTierDetail = grp.Key == 0 && rel.CanCreateFirstReligion.HasValue
                ? string.Empty
                : V065FollowupRenderFacts.FormatTenetTierPanelDetail(rel, grp.Key);
            string tierFilledNote = !irrelLock.IsLocked && rel.StateReligionIndex >= 0 && grp.Key <= currentTier
                ? " — **ALREADY FILLED BY YOUR RELIGION**"
                : string.Empty;
            sb.AppendLine($"#### Tier {grp.Key} ({(grp.Key == 0 ? "Pantheon Founding" : $"Requires {tierReqFollowers} State Religion Followers")}){(engineTierDetail.Length > 0 ? $" — engine: {engineTierDetail}" : string.Empty)}{tierFilledNote}");

            var claimedCompact = new List<string>();
            var closedCompact = new List<string>();
            foreach (var t in grp)
            {
                bool isOwnAdopted = !irrelLock.IsLocked &&
                    (myAdoptedSet.Contains(t.DefinitionName) ||
                     (rel.StateReligionIndex >= 0 && t.OwnerReligionIndex == rel.StateReligionIndex));
                bool isForeignClaimed = !isOwnAdopted && (!t.IsAvailable || t.OwnerReligionIndex >= 0);
                bool isFilledOrIrrelClosed = !isOwnAdopted && !isForeignClaimed &&
                    (irrelLock.IsLocked || (rel.StateReligionIndex >= 0 && t.TierIndex <= currentTier));

                if (compactClosedAndClaimed && isForeignClaimed)
                {
                    string lbl = EnginePanelInspector.FormatTenetDisplayLabel(t.DefinitionName, tenetLocalizedByDef, live);
                    string owner = t.OwnerReligionIndex >= 0 ? $"Rel#{t.OwnerReligionIndex}" : "locked";
                    claimedCompact.Add($"{lbl} [{owner}]");
                    anyCompacted = true;
                    continue;
                }
                if (compactClosedAndClaimed && isFilledOrIrrelClosed)
                {
                    closedCompact.Add(EnginePanelInspector.FormatTenetDisplayLabel(t.DefinitionName, tenetLocalizedByDef, live));
                    anyCompacted = true;
                    continue;
                }

                string status;
                if (isOwnAdopted)
                {
                    status = "**ADOPTED BY YOUR RELIGION**";
                }
                else if (isForeignClaimed)
                {
                    status = t.OwnerReligionIndex >= 0
                        ? $"Claimed by Rel#{t.OwnerReligionIndex}"
                        : "Locked by a religion (identity unavailable)";
                }
                else if (irrelLock.IsLocked)
                {
                    status = $"Currently locked by `{irrelLock.ChoiceLabel}`";
                }
                else if (rel.StateReligionIndex >= 0 && t.TierIndex <= currentTier)
                {
                    status = $"Tier {t.TierIndex} Already Filled (CurrentTier=`{currentTier}`)";
                }
                else if (pick.IsAvailable && ActionAvailabilityEvaluator.IsTenetCandidate(t, activeSelectableTier))
                {
                    status = "**SELECTABLE NOW (`pick_tenet`)**";
                }
                else if (t.TierIndex == activeSelectableTier && pick.IsAvailable)
                {
                    status = $"Gated ({t.ChooseFailureFlags ?? "check unavailable"})";
                }
                else if (t.TierIndex > 0 && t.TierIndex == activeSelectableTier && !pick.IsAvailable)
                {
                    status = $"Unclaimed — Gated ({pick.Reason})";
                }
                else if (rel.StateReligionIndex < 0)
                {
                    status = t.TierIndex == 0
                        ? (rel.CanCreateFirstReligion.HasValue
                            ? $"Unclaimed — Gated ({pick.Reason})"
                            : $"Unclaimed — Gated (`{ActionAvailabilityEvaluator.FoundingPopulation(rel, totalEmpirePop, view)}` Total Empire Pop)")
                        : $"Unclaimed — Gated (Found Tier 0 Pantheon first, then `{tierReqFollowers}` Followers)";
                }
                else
                {
                    status = $"Unclaimed — Gated (`{curFollowers}/{tierReqFollowers}` Followers, CurrentTier=`{currentTier}`)";
                }

                string? desc = EnginePanelInspector.ResolveTenetEffectDescription(t, tenetsPopulatedByBridge, highCapacity ? int.MaxValue : 360);
                string holyUnlock = live ? string.Empty : t.DefinitionName.Equals("ReligionTenet_Tier0_Tenet01", StringComparison.OrdinalIgnoreCase)
                    ? " [Unlocks Holy Site: `Obelisk of the Gods`]"
                    : (t.DefinitionName.Equals("ReligionTenet_Tier0_Tenet02", StringComparison.OrdinalIgnoreCase)
                        ? " [Unlocks Holy Site: `Stone Circle`]"
                        : string.Empty);
                sb.AppendLine($"- {EnginePanelInspector.FormatTenetDisplayLabel(t.DefinitionName, tenetLocalizedByDef, live)} [{status}]{(string.IsNullOrWhiteSpace(desc) ? "" : $" — {desc}")}{holyUnlock}{(live ? "" : V065FollowupRenderFacts.FormatTenetPrereqTag(t))}");
            }

            if (claimedCompact.Count > 0)
                sb.AppendLine($"- *Claimed by Others ({claimedCompact.Count})*: {string.Join(", ", claimedCompact)}");
            if (closedCompact.Count > 0)
            {
                string closedReason = irrelLock.IsLocked
                    ? $"locked by `{irrelLock.ChoiceLabel}`"
                    : $"Tier {grp.Key} already filled";
                sb.AppendLine($"- *Closed/Unpicked ({closedCompact.Count}; {closedReason})*: {string.Join(", ", closedCompact)}");
            }
        }

        if (anyCompacted)
            sb.AppendLine("- *Tenet Compaction Note*: Effects of already-claimed and closed-tier tenets are omitted (own adopted & open tiers shown in full; use `inspect_definition(definitionType=\"tenet\", definitionName=\"...\")` for any specific tenet).");
    }
}
