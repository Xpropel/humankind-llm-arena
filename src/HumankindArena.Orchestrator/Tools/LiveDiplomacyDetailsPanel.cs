using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveDiplomacyDetailsPanel
{
    internal const string SharedUnitsKind = "shared_units";

    internal static bool TryParseSelector(string? targetId, out int partner, out string kind)
    {
        partner = -1;
        kind = string.Empty;
        if (string.IsNullOrWhiteSpace(targetId)) return false;
        string trimmed = targetId.Trim();
        int colon = trimmed.IndexOf(':');
        if (colon <= 0 || colon != trimmed.LastIndexOf(':')) return false;
        string left = trimmed[..colon].Trim();
        string right = trimmed[(colon + 1)..].Trim().ToLowerInvariant();
        if (right is not ("warscore" or "war_score" or "morale" or "warsupport" or "war_support" or "shared_units" or "sharedunits")) return false;
        if (left.StartsWith("E", StringComparison.OrdinalIgnoreCase)) left = left[1..];
        if (!int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id < 0)
            return false;
        partner = id;
        kind = right is "warscore" or "war_score"
            ? WarDiplomacyDetailChecks.WarScoreKind
            : right is "shared_units" or "sharedunits"
                ? SharedUnitsKind
                : WarDiplomacyDetailChecks.MoraleKind;
        return true;
    }

    internal static bool CanQuerySharedUnits(
        EmpireCompleteHumanView view, DiplomaticDetailRequest req, out MajorDiplomaticRelationDto? rel) =>
        WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out rel);

    internal static bool IsSharedUnitsReplySafe(
        EmpireCompleteHumanView view, DiplomaticDetailRequest req, DiplomaticDetailResponse? reply) =>
        reply != null && WarDiplomacyDetailChecks.Safe(view, req, reply);

    internal static async Task<ToolProcessOutcome> ReadAsync(
        EmpireCompleteHumanView view,
        int seat,
        int turn,
        string selector,
        string? page,
        Func<DiplomaticDetailRequest, EmpireCompleteHumanView, CancellationToken, Task<DiplomaticDetailResponse?>>? query,
        CancellationToken ct)
    {
        const string key = "diplomacy";
        ToolProcessOutcome Reject(string code, string message) => new(false, $"ERROR [{code}]: {message}", new(), view!, code, key);

        if (view?.Meta == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn)
            return Reject("DiplomacyDetailUnavailable", "Refresh your current diplomacy panel.");

        if (!TryParseSelector(selector, out int partner, out string kind))
            return Reject("InvalidDiplomacyTarget", DiplomaticTargets.Hint(view));
        if (DiplomaticTargets.Current(view) && !DiplomaticTargets.CanSuggest(view,partner))
            return Reject(kind==WarDiplomacyDetailChecks.WarScoreKind ? "WarScoreUnavailable" :
                kind==SharedUnitsKind ? "SharedUnitsUnavailable" : "MoraleDetailsUnavailable", DiplomaticTargets.Hint(view));

        var req = new DiplomaticDetailRequest
        {
            Viewer = seat,
            Partner = partner,
            GameId = view.Meta.GameId ?? string.Empty,
            LoadId = view.Meta.LoadId ?? string.Empty,
            Turn = turn,
            Kind = kind
        };

        MajorDiplomaticRelationDto? rel;
        if (kind == WarDiplomacyDetailChecks.WarScoreKind)
        {
            if (!WarDiplomacyDetailChecks.CanQueryWarScore(view, req, out rel))
            {
                var knownRel = WarDiplomacyDetailChecks.FindConfirmedFullContactRelation(view, req);
                if (knownRel != null && knownRel.IsAtWar == true &&
                    (knownRel.DiplomaticState != "War" || knownRel.WarScoreStatus != "Direct"))
                    return Reject("LinkedWarHasNoBilateralWarScore",
                        $"E{partner} is only in a linked conflict ({knownRel.DiplomaticState}); bilateral war score breakdown applies only to a direct war. Use view_panel(tab=\"diplomacy\", targetId=\"{partner}:morale\") for bilateral War Support gauges.");
                if (DiplomaticTargets.Current(view))
                    return Reject("WarScoreUnavailable",DiplomaticTargets.Hint(view));
                return Reject("WarScoreUnavailable",
                    $"No direct bilateral war with E{partner} is active for your seat. Use view_panel(tab=\"diplomacy\", targetId=\"{partner}:morale\") for bilateral War Support & peaceful diplomatic gauges.");
            }
        }
        else if (kind == SharedUnitsKind)
        {
            if (view.Diplomacy?.ExpansionActive != true)
                return Reject("DiplomacyExpansionInactive",
                    "Shared Units preview requires an active Diplomacy Expansion.");
            if (!CanQuerySharedUnits(view, req, out rel))
                return Reject("SharedUnitsUnavailable",
                    $"Shared Units preview requires confirmed full diplomatic contact with living empire E{partner}.");
        }
        else
        {
            if (!WarDiplomacyDetailChecks.CanQueryMorale(view, req, out rel))
                return Reject("MoraleDetailsUnavailable",
                    $"War Support details require confirmed full diplomatic contact with living empire E{partner}.");
        }

        if (query == null)
            return Reject("DiplomacyDetailUnavailable", "Live bridge connection is required to inspect this breakdown.");

        ct.ThrowIfCancellationRequested();
        var detail = await query(req, view, ct);
        ct.ThrowIfCancellationRequested();
        bool safe = kind == SharedUnitsKind
            ? IsSharedUnitsReplySafe(view, req, detail)
            : detail != null && WarDiplomacyDetailChecks.Safe(view, req, detail);
        if (!safe || detail == null)
        {
            // Never use any field from the rejected detail, including its frame, parties or total.
            // The viewer already owns the direct score in the current player observation.
            if (kind == WarDiplomacyDetailChecks.WarScoreKind &&
                WarDiplomacyDetailChecks.CanQueryWarScore(view,req,out var known))
            {
                bool editing=view.Diplomacy.SurrenderPropositions?.Any(s=>s!=null &&
                    s.EmpireToFill==seat && s.Status=="None" && SurrenderSelection.IsDraft(s) &&
                    (s.WinnerEmpireIndex==seat && s.LoserEmpireIndex==partner ||
                     s.WinnerEmpireIndex==partner && s.LoserEmpireIndex==seat))==true;
                return Reject("DiplomacyDetailUnavailable",
                    $"Live breakdown unverified. Your T{turn} frame {view.Meta.SandboxFrame} snapshot gives War Score " +
                    $"(you/E{partner}) {EnginePanelInspector.CurrentWarScore(known)}. " +
                    (editing ? $"Your draft with E{partner} is still unsubmitted in this snapshot. " : "") +
                    $"Review terms via view_panel(tab=\"diplomacy\", targetId=\"{partner}\"). This read sent no order.");
            }
            return Reject("DiplomacyDetailUnavailable",
                $"Live breakdown unverified. Review the available bilateral facts via view_panel(tab=\"diplomacy\", targetId=\"{partner}\").");
        }

        string formatted = kind == WarDiplomacyDetailChecks.WarScoreKind
            ? WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, rel!, detail)
            : kind == SharedUnitsKind
                ? WarDiplomacyDetailPanels.FormatSharedUnitsPanel(view, rel!, detail)
                : WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(view, rel!, detail);
        if (!PanelPages.ReadSelection(formatted, page, out var paged, false))
            return new(false, paged, new(), view, "InvalidPage", key);
        return new(true, paged, new(), view, TargetKey: key);
    }
}
