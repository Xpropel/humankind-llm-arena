using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static partial class DynamicActionSchemaPersonalizer
{
    private static void EnrichClaimWonder(JsonObject props, EmpireCompleteHumanView view)
    {
        var wonders = view.WondersAndProjects?.ArtificialWonders;
        if (wonders == null || props["wonder"] is not JsonObject wonderProp)
            return;

        string[] ready = wonders
            .Where(w => w != null && w.CanClaimNow && !string.IsNullOrWhiteSpace(w.DefinitionName))
            .Select(w => w.DefinitionName.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        if (ready.Length == 0)
            return;

        wonderProp["enum"] = JsonSerializer.SerializeToNode(ready);
        string baseDesc = StripLiveNote(wonderProp["description"]?.GetValue<string>() ?? string.Empty);
        string unclaimHint = EnginePanelInspector.WonderRelease(view) != null
            ? " Claimed unstarted wonder releasable via city_admin(op='unclaim_wonder', item='<def>')."
            : string.Empty;
        wonderProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} {ready.Length} listed. view_panel(tab=\"wonders\"). Once yours, map_city(cityId=\"<id>\",previewItem=\"<def>\").{unclaimHint}";
    }

    private static void EnrichEnactCivic(JsonObject props, EmpireCompleteHumanView view)
    {
        var civics = view.CultureAndCivics?.Civics;
        if (civics == null)
            return;

        bool live = LiveSocietyReadout.Current(view);
        var readyRows = civics
            .Where(c => c != null && c.CanEnactNow &&
                        !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                        (!live || c.Choices is { Count: > 0 }))
            .GroupBy(c => c.DefinitionName.Trim(), StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(c => c.DefinitionName.Trim(), StringComparer.Ordinal)
            .ToList();
        if (readyRows.Count == 0)
            return;

        string[] ids = readyRows.Select(c => c.DefinitionName.Trim()).ToArray();
        if (props["civic"] is JsonObject civicProp)
        {
            civicProp["enum"] = JsonSerializer.SerializeToNode(ids);
            string baseCivic = StripLiveNote(civicProp["description"]?.GetValue<string>() ?? string.Empty);
            civicProp["description"] = $"{baseCivic}{BattlePreviewLiveNoteMarker} Enactable civics ({ids.Length}).";
        }
        if (props["choice"] is JsonObject choiceProp)
        {
            var summaries = readyRows.Take(8).Select(c =>
            {
                string choiceIndices = c.Choices is { Count: > 0 }
                    ? string.Join("|", c.Choices.Where(ch => ch != null).Select(ch => ch.ChoiceIndex.ToString(CultureInfo.InvariantCulture)))
                    : "?";
                return $"{c.DefinitionName.Trim()}=[{choiceIndices}]";
            }).ToList();
            string overflow = readyRows.Count > 8 ? $"; +{readyRows.Count - 8} more" : string.Empty;
            string baseChoice = StripLiveNote(choiceProp["description"]?.GetValue<string>() ?? string.Empty);
            choiceProp["description"] = $"{baseChoice}{BattlePreviewLiveNoteMarker} Choice indices: {string.Join("; ", summaries)}{overflow}.";
        }
    }

    private static void EnrichRepealCivic(JsonObject props, EmpireCompleteHumanView view)
    {
        var cc = view.CultureAndCivics;
        if (cc?.Civics == null || props["civic"] is not JsonObject civicProp)
            return;

        bool live = LiveSocietyReadout.Current(view);
        var readyRows = cc.Civics
            .Where(c => c != null &&
                        !string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                        !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                        !ActionAvailabilityEvaluator.IsIrreversibleCivic(c, view) &&
                        (live
                            ? c.CancelFailureFlags is null or "None"
                            : ActionAvailabilityEvaluator.GetEnactedDependentChildCivics(c, cc.Civics).Count == 0))
            .GroupBy(c => c.DefinitionName.Trim(), StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(c => c.DefinitionName.Trim(), StringComparer.Ordinal)
            .ToList();
        if (readyRows.Count == 0)
            return;

        string[] ids = readyRows.Select(c => c.DefinitionName.Trim()).ToArray();
        civicProp["enum"] = JsonSerializer.SerializeToNode(ids);
        bool anyUnknownFlags = live && readyRows.Any(c => c.CancelFailureFlags == null);
        string unknownNote = anyUnknownFlags ? " Some rows have CancelFailureFlags=unknown; verify in civics panel." : string.Empty;
        string baseDesc = StripLiveNote(civicProp["description"]?.GetValue<string>() ?? string.Empty);
        civicProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Repealable enacted civics ({ids.Length}).{unknownNote}";
    }

    private static void EnrichResolveEvent(JsonObject props, EmpireCompleteHumanView view)
    {
        bool current = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19);
        var ids = new List<string>();
        var choiceNotes = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (view.EventsAndNotifications?.PendingNarrativeEvents != null)
        {
            foreach (var n in view.EventsAndNotifications.PendingNarrativeEvents)
            {
                if (n == null || n.EventGuid == 0)
                    continue;
                bool valid = current
                    ? PlayerEventReadings.CanNarrative(view, n.EventGuid)
                    : n.Choices?.Any(c => c != null && c.IsAvailable) == true;
                if (!valid)
                    continue;
                string id = n.EventGuid.ToString(CultureInfo.InvariantCulture);
                if (!seen.Add(id))
                    continue;
                ids.Add(id);
                if (n.Choices != null && choiceNotes.Count < 8)
                {
                    var validIdx = n.Choices
                        .Where(c => c != null && (current ? PlayerEventReadings.CanNarrative(view, n.EventGuid, c.ChoiceIndex) : c.IsAvailable))
                        .Select(c => c.ChoiceIndex)
                        .Distinct()
                        .OrderBy(x => x)
                        .Select(x => x.ToString(CultureInfo.InvariantCulture));
                    choiceNotes.Add($"{id}=[{string.Join("|", validIdx)}]");
                }
            }
        }

        if (view.CultureAndCivics?.ActiveOsmosisEvents != null)
        {
            for (int i = 0; i < view.CultureAndCivics.ActiveOsmosisEvents.Count; i++)
            {
                var os = view.CultureAndCivics.ActiveOsmosisEvents[i];
                if (os == null)
                    continue;
                bool valid = current
                    ? PlayerEventReadings.CanOsmosis(view, os)
                    : ActionAvailabilityEvaluator.IsActionableOsmosis(os, view.Meta.EmpireIndex, LiveSocietyReadout.Current(view));
                if (!valid)
                    continue;
                string id = current
                    ? (os.PlayerEventId ?? string.Empty).Trim()
                    : $"osmosis:{(os.PoolAllocationIndex is int idx && idx >= 0 ? idx : i)}";
                if (id.Length == 0 || !seen.Add(id))
                    continue;
                ids.Add(id);
                if (choiceNotes.Count < 8)
                {
                    var buttons = new List<string>(2);
                    if (current ? PlayerEventReadings.CanOsmosis(view, os, true) : PlayerEventReadings.Button(os, true) != false)
                        buttons.Add("purchase");
                    if (current ? PlayerEventReadings.CanOsmosis(view, os, false) : PlayerEventReadings.Button(os, false) != false)
                        buttons.Add("discard");
                    string shortId = id.Length > 20 ? id[..20] + "..." : id;
                    choiceNotes.Add($"{shortId}=[{string.Join("|", buttons)}]");
                }
            }
        }

        if (ids.Count == 0)
            return;

        if (props["eventId"] is JsonObject eventProp)
        {
            eventProp["enum"] = JsonSerializer.SerializeToNode(ids.ToArray());
            string baseEvent = StripLiveNote(eventProp["description"]?.GetValue<string>() ?? string.Empty);
            eventProp["description"] = $"{baseEvent}{BattlePreviewLiveNoteMarker} Live actionable eventId(s) ({ids.Count}).";
        }
        if (choiceNotes.Count > 0 && props["choice"] is JsonObject choiceProp)
        {
            string overflow = ids.Count > choiceNotes.Count ? $"; +{ids.Count - choiceNotes.Count} more" : string.Empty;
            string baseChoice = StripLiveNote(choiceProp["description"]?.GetValue<string>() ?? string.Empty);
            choiceProp["description"] = $"{baseChoice}{BattlePreviewLiveNoteMarker} Valid choices: {string.Join("; ", choiceNotes)}{overflow}.";
        }
    }

    private static void EnrichPickTenet(JsonObject props, EmpireCompleteHumanView view)
    {
        var rel = view.Religion;
        if (rel?.Tenets == null || props["tenet"] is not JsonObject tenetProp)
            return;

        int targetTier = rel.StateReligionIndex < 0
            ? 0
            : ActionAvailabilityEvaluator.ResolveCurrentTenetTier(rel, view) + 1;
        int maxTier = ActionAvailabilityEvaluator.ResolveMaxTenetTier(rel, view);
        if (targetTier < 0 || (maxTier >= 0 && targetTier > maxTier))
            return;

        string[] ready = rel.Tenets
            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.DefinitionName) &&
                        ActionAvailabilityEvaluator.IsTenetCandidate(t, targetTier))
            .Select(t => t.DefinitionName.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        if (ready.Length == 0)
            return;

        tenetProp["enum"] = JsonSerializer.SerializeToNode(ready);
        string baseTenet = StripLiveNote(tenetProp["description"]?.GetValue<string>() ?? string.Empty);
        tenetProp["description"] = $"{baseTenet}{BattlePreviewLiveNoteMarker} Selectable tier-{targetTier} tenets ({ready.Length}).";

        if (targetTier >= 1 && rel.AvailableReligionAffinityNames is { Count: > 0 } affinities &&
            props["religionAffinity"] is JsonObject affProp)
        {
            string[] affIds = affinities
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            if (affIds.Length > 0)
            {
                affProp["enum"] = JsonSerializer.SerializeToNode(affIds);
                string baseAff = StripLiveNote(affProp["description"]?.GetValue<string>() ?? string.Empty);
                affProp["description"] = $"{baseAff}{BattlePreviewLiveNoteMarker} Available religion affinities ({affIds.Length}).";
            }
        }
    }
}
