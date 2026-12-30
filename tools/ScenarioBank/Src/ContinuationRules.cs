using System.Text.Json;

namespace HumankindArena.Audit;

// Linked into ScenarioBank and PlayerDataAudit. Inputs have already passed duplicate-key rejection.
internal static partial class ContinuationRules
{
    internal sealed record Build(string Bridge, string Contracts, string Simulation, string Host, string Client, string Manuals);
    internal static string? Text(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static bool Digest(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit) && value.Any(c => c != '0');

    internal static bool Id(string? text) =>
        text is { Length: 32 } && Guid.TryParseExact(text,"N",out var id) && id != Guid.Empty;

    internal static Build? ReadBuild(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != 5 ||
            !value.TryGetProperty("Game",out var game) || game.ValueKind != JsonValueKind.Object ||
            game.EnumerateObject().Count() != 3) return null;
        string? bridge = Text(game,"Bridge"), contracts = Text(game,"Contracts"), simulation = Text(game,"Simulation");
        string? host = Text(value,"Host"), client = Text(value,"Client"), manuals = Text(value,"ManualsSha256");
        if (!Id(bridge) || !Id(contracts) || !Id(simulation) || !Id(host) || !Id(client) ||
            Text(value,"Contracts") != contracts || !Digest(manuals)) return null;
        return new Build(bridge!,contracts!,simulation!,host!,client!,manuals!);
    }

    internal static bool Integer(JsonElement row, string key, out int n)
    {
        n = default;
        return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var v) &&
            v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out n);
    }

    internal sealed class Journal(int first, int last, string? game, string? load, IReadOnlyCollection<int> players)
    {
        private static readonly string[] Recipients =
            ["Pending","TacticalPending","DraftPending","ClosingPending","ReviewPending","TacticalContinuationSeats"];
        private readonly HashSet<int> boundaries = [];
        private readonly HashSet<(int Turn,int Frame)> resumed = [];
        private int? previousTurn, previousFrame, previousOpening;

        public string? Check(JsonElement entry, bool requireJournalFields, bool legacy = false)
        {
            if (!Integer(entry,"Turn",out int turn) || first < 1 || turn < first || turn > last)
                return "IN_PLACE_RESUME_INVALID_TURN";
            bool Has(string key) => entry.TryGetProperty(key,out _);
            bool between = Has("Mode");
            int frame;
            int? opening = null;
            if (between)
            {
                if (Text(entry,"Mode") != "BetweenTurns") return "IN_PLACE_RESUME_UNKNOWN_MODE";
                if (turn == first || Recipients.Any(Has) || Has("Waves") || Has("OriginalOpeningFrame") ||
                    Has("ResumeFrame") || Has("GameId") || Has("LoadId")) return "IN_PLACE_RESUME_CONFLICTING_MODE";
                if (!Integer(entry,"NextFrame",out frame) || frame < 0) return "IN_PLACE_RESUME_INVALID_FRAME";
                if (Text(entry,"PauseSha256") is not { Length: 64 } sha || !sha.All(Uri.IsHexDigit))
                    return "IN_PLACE_RESUME_INVALID_PAUSE_SHA";
                if (!boundaries.Add(turn)) return "IN_PLACE_RESUME_DUPLICATE";
            }
            else
            {
                if (Has("NextFrame") || Has("PauseSha256")) return "IN_PLACE_RESUME_CONFLICTING_MODE";
                bool old = legacy && !Has("OriginalOpeningFrame") && !Has("ResumeFrame") && !Has("GameId") && !Has("LoadId");
                if (!old)
                {
                    if (!Integer(entry,"OriginalOpeningFrame",out int original) || original < 0 ||
                        !Integer(entry,"ResumeFrame",out frame) || frame < original) return "IN_PLACE_RESUME_INVALID_FRAME";
                    opening = original;
                    string? gid = Text(entry,"GameId"), lid = Text(entry,"LoadId");
                    if (string.IsNullOrWhiteSpace(gid) || string.IsNullOrWhiteSpace(lid) ||
                        string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load))
                        return "IN_PLACE_RESUME_MISSING_IDENTITY";
                    if (gid != game || lid != load) return "IN_PLACE_RESUME_IDENTITY_MISMATCH";
                    if (!resumed.Add((turn,frame))) return "IN_PLACE_RESUME_DUPLICATE";
                }
                else frame = default;
                if (requireJournalFields || Has("Time") || Has("Waves") || Recipients.Any(Has))
                {
                    if (!Integer(entry,"Waves",out int waves) || waves < 0) return "IN_PLACE_RESUME_INVALID_WAVES";
                    foreach (string name in Recipients)
                    {
                        if (legacy && !Has(name) && name is "ClosingPending" or "ReviewPending" or "TacticalContinuationSeats") continue;
                        if (!entry.TryGetProperty(name,out var values) || values.ValueKind != JsonValueKind.Array)
                            return "IN_PLACE_RESUME_INVALID_PENDING";
                        var seats = new HashSet<int>();
                        foreach (var value in values.EnumerateArray())
                            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int seat) ||
                                !players.Contains(seat) || !seats.Add(seat)) return "IN_PLACE_RESUME_INVALID_PENDING";
                    }
                }
            }
            if (requireJournalFields || Has("Time") || Has("Waves"))
            {
                if (!entry.TryGetProperty("Time",out var time) || time.ValueKind != JsonValueKind.String ||
                    !time.TryGetDateTimeOffset(out var stamp) || stamp == default) return "IN_PLACE_RESUME_INVALID_TIME";
            }
            if (turn < previousTurn || frame < previousFrame || turn == previousTurn &&
                (between || previousOpening.HasValue && previousOpening != opening))
                return "IN_PLACE_RESUME_OUT_OF_ORDER";
            previousTurn = turn;
            previousFrame = frame;
            previousOpening = opening;
            return null;
        }
    }

    internal static string? CheckBoundary(JsonElement record, JsonElement claim, JsonElement entry, string hash,
        string? run, string? game, string? load, string? prep, IReadOnlyCollection<int> players)
    {
        if (hash != Text(entry,"PauseSha256")) return "IN_PLACE_RESUME_PAUSE_SHA_MISMATCH";
        if (!Integer(entry,"Turn",out int turn) || !Integer(entry,"NextFrame",out int frame) ||
            string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || string.IsNullOrWhiteSpace(run) ||
            !Id(prep) || players.Count == 0) return "IN_PLACE_RESUME_MISSING_IDENTITY";
        foreach (var row in new[]{record,claim})
            if (Text(row,"GameId") != game || Text(row,"LoadId") != load || Text(row,"RunId") != run ||
                Text(row,"PreparationId") != prep || !Integer(row,"NextTurn",out int nextTurn) || nextTurn != turn ||
                !Integer(row,"NextFrame",out int nextFrame) || nextFrame != frame)
                return "IN_PLACE_RESUME_PAUSE_IDENTITY_MISMATCH";
        var seen = new HashSet<int>();
        if (!record.TryGetProperty("Memories",out var memories) || memories.ValueKind != JsonValueKind.Array ||
            memories.GetArrayLength() != players.Count) return "IN_PLACE_RESUME_PAUSE_ROSTER_MISMATCH";
        foreach (var memory in memories.EnumerateArray())
        {
            if (!Integer(memory,"Seat",out int seat) || !players.Contains(seat) || !seen.Add(seat) ||
                !memory.TryGetProperty("Proposals",out var proposals) || proposals.ValueKind != JsonValueKind.Array)
                return "IN_PLACE_RESUME_PAUSE_ROSTER_MISMATCH";
            foreach (var proposal in proposals.EnumerateArray())
                if (!Integer(proposal,"SenderEmpireIndex",out int sender) || sender != seat ||
                    !Integer(proposal,"TurnSent",out int sent) || sent >= turn)
                    return "IN_PLACE_RESUME_PAUSE_SENDER_MISMATCH";
        }
        var required = JournalNames(turn);
        if (!record.TryGetProperty("Journals",out var journals) || journals.ValueKind != JsonValueKind.Object ||
            journals.EnumerateObject().Count() != required.Length || required.Any(key => !Digest(Text(journals,key))))
            return "IN_PLACE_RESUME_PAUSE_JOURNALS_INVALID";
        return null;
    }

    internal static string[] JournalNames(int turn) =>
        ["scenario_reference.json","turn_metrics.jsonl","llm_calls.jsonl","tool_calls.jsonl",
         "action_audit.jsonl",FormattableString.Invariant($"operator_control/turn_{turn-1:D4}.json")];
}
