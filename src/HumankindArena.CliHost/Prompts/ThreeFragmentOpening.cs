using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A single normal prompt build. No public text fields, database access or changes
// to the persisted DTO. The prior turn hands over only three SHA-256 values.
public sealed class ThreeFragmentOpening(string first, string second, string end)
{
    private string? ordinary, whole, scope;
    internal bool HasPreparedExpansion => ordinary != null && whole != null && scope != null;

    private static string Scope(EmpireCompleteHumanView v)
    {
        var m = v.Meta;
        return Convert.ToHexString(SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            m.GameId, m.LoadId, m.Turn, m.EmpireIndex, m.EmpireGuid, m.SandboxFrame, m.SeatObservationSequence,
            m.CapturedAtUtc, m.IsAlive, m.IsReady, m.WorldSeed, v.UnavailableSections, v.MemoryScratchpad
        })));
    }
    private readonly string[] pins = [first, second, end];

    // Only the producer's exact canonical form or one exact invariant turn label.
    // A different turn and a nested label are not ordinary unlabelled text.
    private static bool HasTurnTag(string value)
    {
        int start = value.StartsWith('[') ? 1 : 0;
        if (value.Length <= start || value[start] is not ('T' or 't')) return false;
        int i = start + 1;
        while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
        return i > start + 1 && i < value.Length && value[i] == (start == 0 ? ':' : ']');
    }
    public static string? FragmentPin(int turn, string raw)
    {
        if (turn < 1 || string.IsNullOrWhiteSpace(raw)) return null;
        var one = new EmpireStrategicNotebookDto();
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(one, turn, raw, false);
        if (one.ShortenedChronicleTurn != null || one.CurrentTurnFragments is not [string value] ||
            value.Length == 0 || value.Trim() != value || HasTurnTag(value) ||
            raw != value && raw != FormattableString.Invariant($"T{turn}: ") + value) return null;
        // Bind both spellings and the turn, even if normalization yields identical bodies.
        string payload = FormattableString.Invariant($"{turn}/{raw.Length}/") + raw + value;
        return Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false, true).GetBytes(payload)));
    }

    // The recorded turn and seat are also checked by the session before Prepare
    // and before the already assembled envelope is considered for replacement.
    internal void Prepare(EmpireStrategicNotebookDto book, EmpireCompleteHumanView view,
        PromptBudgetPolicy policy, bool opening, int level, string layer, long outside)
    {
        ordinary = whole = scope = null;
        try
        {
            int turn = book.LastUpdatedTurn;
            if (!opening || level != 0 || book.FinalBatch is { Count: > 0 } || book.FinalBatchBinding != null ||
                book.ShortenedChronicleTurn != null || book.ShortenedPinTurn != null ||
                book.TurnChronicle is not [string entry] || book.CurrentTurnFragments is not [string a, string b, string c] ||
                pins.Any(string.IsNullOrWhiteSpace) || pins.Distinct(StringComparer.Ordinal).Count() != 3 ||
                view.MemoryScratchpad is not { RecentTurnNotes: [string old, string recent] } pad ||
                pad.EmpireIndex != book.EmpireIndex || pad.UpdatedTurn != turn ||
                pad.GrudgeAndPromiseLedger != book.DiplomacyAndMilitaryLedger ||
                entry.Contains("[compacted to the prompt budget", StringComparison.OrdinalIgnoreCase) ||
                entry.Contains("session paused during provider call", StringComparison.OrdinalIgnoreCase) ||
                entry.Contains("Your previous action receipts", StringComparison.OrdinalIgnoreCase) ||
                entry.Contains("Previous tool messages were not restored.", StringComparison.OrdinalIgnoreCase) ||
                entry.Contains("Previous Turn Unresolved Tool Errors", StringComparison.OrdinalIgnoreCase) ||
                entry.Contains("InvalidToolBatch", StringComparison.OrdinalIgnoreCase)) return;
            var goals = string.Join("\n\n", new[]
            {
                string.IsNullOrWhiteSpace(book.GrandStrategyAndEraPlan) ? null : "[STRATEGY] "+book.GrandStrategyAndEraPlan,
                string.IsNullOrWhiteSpace(book.CityAndEconomyPlan) ? null : "[CITIES] "+book.CityAndEconomyPlan,
                string.IsNullOrWhiteSpace(book.ResearchSocietyAndReligionPlan) ? null : "[TECH/SOCIETY] "+book.ResearchSocietyAndReligionPlan
            }.Where(x => x != null));
            string tag = FormattableString.Invariant($"[T{turn}] ");
            string label = FormattableString.Invariant($"T{turn}: ");
            string prefix = old.StartsWith(tag + label, StringComparison.Ordinal) ? label : "";
            if (pad.StrategicGoals != goals || old != tag + prefix + a || recent != tag + prefix + b ||
                FragmentPin(turn, prefix + a) != pins[0] || FragmentPin(turn, prefix + b) != pins[1] ||
                FragmentPin(turn, prefix + c) != pins[2]) return;
            string candidate = StrategicNotebookPromptRenderer.FillBoundChronicle(book, view, policy,
                opening, level, layer, outside, true);
            if (candidate.Length <= layer.Length) return;
            scope = Scope(view);
            ordinary = layer;
            whole = candidate;
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            ordinary = whole = scope = null;
            System.Diagnostics.Trace.TraceWarning("Retained the notebook excerpt because validation of the previous turn failed ({0}).", e.GetType().Name);
        }
    }

    // Pure formatting only. The orchestrator independently checks the final
    // messages, tool set, wire bytes and all budgeting before actually accepting.
    public bool TryRender(EmpireCompleteHumanView current, string original, out string updated, out int layerTokens)
    {
        updated = original;
        layerTokens = 0;
        if (ordinary == null || whole == null || scope != Scope(current)) return false;
        string nl = Environment.NewLine;
        const string marker = "<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
        if (!ordinary.StartsWith(marker + nl + "## [L4] ", StringComparison.Ordinal) ||
            original.IndexOf("## [L4]", StringComparison.OrdinalIgnoreCase) != original.LastIndexOf("## [L4]", StringComparison.OrdinalIgnoreCase) ||
            !original.EndsWith(nl + ordinary + nl, StringComparison.Ordinal) ||
            original.IndexOf(marker, StringComparison.Ordinal) != original.Length - ordinary.Length - nl.Length ||
            original.LastIndexOf(marker, StringComparison.Ordinal) != original.IndexOf(marker, StringComparison.Ordinal))
            return false;
        updated = original[..^(ordinary.Length + nl.Length)] + whole + nl;
        layerTokens = ManualRepository.EstimateTokens(whole);
        return true;
    }
}
