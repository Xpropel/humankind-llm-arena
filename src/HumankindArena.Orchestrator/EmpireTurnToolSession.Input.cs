using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    internal void ContinueInterrupted(TrialReplies.ProviderPause pause)
    {
        if (_spentRounds != 0 || !pause.Valid(_empireIndex, _turn, Math.Clamp(_config.PlayerRoundsPerTurn, 1, 100)))
            throw new InvalidDataException("Invalid player interruption.");
        var activity = new List<string>();
        foreach (var row in pause.History)
        {
            if (!TurnToolCatalog.TryGetSpec(row.ToolName, out var spec)) continue;
            _toolCallCounts[spec.Name] = _toolCallCounts.GetValueOrDefault(spec.Name) + 1;
            if (row.Succeeded && row.VerifiedActions > 0)
                _ctx.MarkCardinalitySuccess(spec, row.TargetKey ?? "", "");
            if (row.PendingVerification || row.VerifiedActions > 0)
                activity.Add($"R{row.Round} {spec.Name} · verified {row.VerifiedActions}" +
                    (row.PendingVerification ? " · verification pending" : ""));
        }
        _spentRounds = pause.Spent;
        _interruption = $"Your T{_turn} E{_empireIndex} session paused during provider call {_spentRounds}. " +
            "That request returned no orders. Earlier actions remain in effect. Check the refreshed player state and your own notes. " +
            "Do not repeat earlier changes or unconfirmed orders. Continue with the remaining calls and finish explicitly." +
            (activity.Count == 0 ? "" : "\nYour previous action receipts · " + string.Join(", ", activity));
    }

    internal static int ComputeTurnCallStride(int configuredPlayerRoundsPerTurn, int configuredTacticalWakeUpRounds = 1) =>
        Math.Max(20, Math.Max(Math.Clamp(configuredPlayerRoundsPerTurn, 1, 100), Math.Clamp(configuredTacticalWakeUpRounds, 1, 40)));

    internal static int ComputeCallIndexWithinTurn(int subPhaseIndex, int round, int maxRounds, int configuredPlayerRoundsPerTurn, int configuredTacticalWakeUpRounds = 1) =>
        (subPhaseIndex - 1) * ComputeTurnCallStride(configuredPlayerRoundsPerTurn, configuredTacticalWakeUpRounds) + round;

    internal static bool ShouldOfferPostResolutionBattlePinRound(
        EmpireCompleteHumanView? currentView,
        IReadOnlySet<int> initialBattlePinIds,
        bool alreadyOffered,
        bool isClosingReview)
    {
        if (alreadyOffered || isClosingReview || currentView == null) return false;
        var active = BattlePin.Active(currentView);
        for (int i = 0; i < active.Count; i++)
        {
            if (!initialBattlePinIds.Contains(active[i].NotificationId))
                return true;
        }
        return false;
    }

    // The Bridge catches section failures. An empty list in an unavailable
    // decision section is not proof that the player has nothing to answer.
    internal static bool HasDecisionFrame(EmpireCompleteHumanView view) =>
        view.Meta?.MandatoryTurnBlockers != null && view.EraAndCulture != null &&
        view.CultureAndCivics?.ActiveOsmosisEvents != null && view.Diplomacy?.MajorRelations != null &&
        view.Diplomacy.PendingGifts != null && view.Diplomacy.SurrenderPropositions != null &&
        view.Military?.ActiveBattles != null && view.EventsAndNotifications?.PendingNarrativeEvents != null &&
        view.UnavailableSections?.Any(name => name is "Domain1.Meta" or "Domain2.EraAndCulture" or
            "Domain6.CultureAndCivics" or "Domain9.Military" or "Domain10.Diplomacy" or
            "Domain12.EventsAndNotifications" or "Map.ViewerIdentity") == false;

    // Some OpenAI-compatible providers use stop instead of tool_calls.
    // A partial SSE body can contain a syntactically complete first order.
    internal static bool HasCompleteCallEnvelope(LlmStreamCallResult response)
    {
        if (!response.Succeeded) return false;
        if (response.ToolCalls.Count == 0) return true;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return response.FinishReason is "stop" or "tool_calls" or "function_call" &&
            response.ToolCalls.All(t => !string.IsNullOrWhiteSpace(t.Id) && ids.Add(t.Id));
    }

    // A tool registered for another seat, phase or client may be absent from
    // this request. Validate the entire response before dispatching its first
    // member. Each accepted order still requires its own live engine checks.
    internal static string? ValidateOfferedCalls(IReadOnlyList<LlmToolCall> calls,
        IReadOnlyList<string> offered,out LlmToolCall? terminal,out string summary)
    {
        terminal=null;
        summary=string.Empty;
        var menu=new HashSet<string>(offered,StringComparer.Ordinal);
        if (menu.Count!=offered.Count || menu.Any(string.IsNullOrWhiteSpace) ||
            calls.Any(c=>c==null || !menu.Contains(c.Name)))
            return "ERROR [InvalidToolBatch] No calls executed. Use only exact function names supplied in this response's tool list.";
        return ValidateRoundCalls(calls,out terminal,out summary);
    }

    internal static string? ValidateRoundCalls(IReadOnlyList<LlmToolCall> calls,
        out LlmToolCall? terminal, out string summary)
    {
        terminal = null;
        summary = string.Empty;
        const string malformed = "ERROR [InvalidToolBatch] No calls executed. Use a JSON object with unique keys at every level. Omit unused parameters. Telegrams require one empireId and string subject and body.";
        const string invalidEnd = "ERROR [InvalidToolBatch] No calls executed. Include `end_turn` at most once, last, with exactly one non-empty string `summary`.";
        var events=new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < calls.Count; i++)
        {
            var call = calls[i];
            if (call==null || string.IsNullOrWhiteSpace(call.Name))return malformed;
            if (!TurnToolCatalog.TryReadToolObject(call.Name,call.ArgumentsJson,out var args,out var repeated))
            {
                if (repeated==null)return malformed;
                string fix=call.Name=="save_notes" && repeated=="pinMilestone"
                    ? " Supply one pinMilestone per save_notes call. Use separate calls within your remaining quota."
                    : " Supply each field only once.";
                return $"ERROR [InvalidToolBatch] No calls executed. Call {i+1} of {calls.Count} ({call.Name}) repeated {repeated}." +
                    " Use unique keys at every level."+fix;
            }
            if (string.Equals(call.Name.Trim(),"resolve_event",StringComparison.OrdinalIgnoreCase) &&
                (!args.TryGetValue("eventId",out var eventId) || !PendingChoiceBatch.Add(events,eventId)))
                return "ERROR [InvalidToolBatch] Submit one explicit choice per event. No calls executed.";
            if (!string.Equals(call.Name.Trim(),"end_turn",StringComparison.OrdinalIgnoreCase))continue;
            if (call.Name!="end_turn" || i!=calls.Count-1 || args.Count!=1 ||
                !args.TryGetValue("summary",out string? text) || string.IsNullOrWhiteSpace(text))return invalidEnd;
            terminal=call;
            summary=text.Trim();
        }
        return null;
    }

    // OpenAI-compatible gateways require valid JSON objects in assistant tool_calls.function.arguments
    // when replaying prior turns in messages history; sanitize malformed raw text while keeping the
    // original tc.ArgumentsJson untouched for tool_calls.jsonl audit provenance.
    internal static List<LlmToolCall> SanitizeToolCallsForHistory(IReadOnlyList<LlmToolCall> calls)
    {
        var list = new List<LlmToolCall>(calls.Count);
        for (int i = 0; i < calls.Count; i++)
        {
            var tc = calls[i];
            list.Add(new LlmToolCall
            {
                Id = tc.Id,
                Name = tc.Name,
                ArgumentsJson = SanitizeArgumentsJsonForHistory(tc.ArgumentsJson)
            });
        }
        return list;
    }

    internal static string SanitizeArgumentsJsonForHistory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "{}";
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return raw;
        }
        catch (JsonException ex)
        {
            Console.Error.WriteLine($"[EmpireTurnToolSession] Preserving malformed tool arguments JSON verbatim in history: {ex.Message}");
        }
        string clipped = raw.Length > 512 ? raw[..512] : raw;
        return JsonSerializer.Serialize(new Dictionary<string, string> { ["_malformed_raw"] = clipped });
    }
}
