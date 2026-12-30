using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    // Keep the timeout a failure. Never quote an arbitrary engine message, a
    // configuration value, an earlier panel or a partially evaluated effect.
    private static (string ErrorCode, string Text) InspectTimeoutFailure(DefinitionInspectionRequestDto? request,
        DefinitionInspectionDto result, EmpireCompleteHumanView? view)
    {
        const string code = "DefinitionInspectTimedOut";
        const string prefix = "TerritoryPollution_";
        var text = new StringBuilder(640);
        text.AppendLine($"ERROR [{code}]: `inspect_definition` failed (reason=`TimedOut`, Succeeded=false).");
        bool bound = request != null && view != null &&
            result is { Succeeded: false, CacheHit: false, FailureReason: DefinitionInspectionCodes.FailureReasonTimedOut } &&
            request.DefinitionName == result.DefinitionName &&
            DefinitionInspectionSession.MatchesRequest(request, result, view);
        static bool Token(string? s) => s is { Length: > 0 and <= 112 } &&
            s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        int? budget = bound && request is { DefinitionType: DefinitionInspectionCodes.DefinitionTypeStatus,
                ChoiceName: "", ContextCityId: "", ContextArmyId: "", ContextUnitId: "", ContextTileIndex: -1,
                DurationTurns: null, MaxLines: null } &&
            Token(result.DefinitionName) && result.DefinitionName.Length > prefix.Length &&
            result.DefinitionName.StartsWith(prefix, StringComparison.Ordinal) &&
            view?.Meta is { BridgeVersion: "0.6.20", IsAlive: true, WorldSeed: null, Turn: > 0, EmpireGuid: > 0,
                SeatObservationSequence: > 0 } meta && meta.EmpireIndex < meta.NumberOfMajorEmpires &&
            meta.CapturedAtUtc != default && view.UnavailableSections is { Count: 0 } &&
            result is { ChoiceName: "", ContextCityId: "", ContextArmyId: "", ContextUnitId: "",
                Source: "", CacheStatus: "", ResolvedFromParticipationName: "", Groups.Count: 0, Requirements.Count: 0, Warnings.Count: 0,
                SourceWarnings.Count: 0, Truncated: false, TotalLineCount: null, EffectiveDurationTurns: null,
                GameSpeedMultiplier: null } ? ReturnedCleanup(result) : null;
        if (budget.HasValue)
            text.AppendLine($"- Type=`status` | Name=`{result.DefinitionName}`");
        if (budget is int ms)
            text.AppendLine($"- Evaluation incomplete (budget {ms.ToString(CultureInfo.InvariantCulture)} ms). Cleanup callback returned. Full cancellation unverified.");
        else
            text.AppendLine("- No complete card returned. Cause and cleanup unconfirmed.");
        text.AppendLine("- READ-ONLY: no order was dispatched.");
        text.Append("- Next steps: ");
        if (budget.HasValue)
            text.Append("Check this match's Territory Pollution Tiers first. If missing, see view_panel(tab=\"rules\",targetId=\"pollution\"). " +
                "Match the exact AppliedStatus ID (possibly in parentheses). Use only a unique match's next indented Effects line. Otherwise leave effects unknown. " +
                "Rules alone cannot confirm active status or duration. ");
        text.Append("Only retry on a later round if the card is still needed.");
        return (code, Cap(text.ToString()));
    }

    // Bridge 0.6.20 reports a completed cancellation handshake, even when
    // individual Cancel or RaiseTickets calls threw. This is a stage budget.
    private static int? ReturnedCleanup(DefinitionInspectionDto result)
    {
        const string begin = "The engine definition evaluation did not complete within ";
        const string end = "ms; the timed-out operation(s) were cancelled and drained on the Unity main thread before returning. " +
            "No result was read or cached (the game may be busy loading/synchronizing). Retry later.";
        string? s = result.Message;
        if (s == null || s.Length - begin.Length - end.Length is < 2 or > 4 ||
            !s.StartsWith(begin, StringComparison.Ordinal) || !s.EndsWith(end, StringComparison.Ordinal)) return null;
        string value = s[begin.Length..^end.Length];
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) ||
            ms is < 50 or > 2500 || ms.ToString(CultureInfo.InvariantCulture) != value ||
            result.ElapsedMs is not int elapsed || elapsed < ms) return null;
        return ms;
    }
}
