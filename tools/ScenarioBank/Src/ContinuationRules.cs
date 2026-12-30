using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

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

// A terminal signal and the final podium can be observed on different frames.
// Collect scalar evidence during the caller's existing, duplicate-checked metric pass.
// Never retain a borrowed row or count a terminal attachment as a played turn.
internal sealed class TerminalPublicationClock(JsonObject manifest, JsonObject reference)
{
    private int count, previousOpening, previousFinish, last, lower, observed;
    private bool valid = true, terminal;
    private readonly Dictionary<int, (decimal Fame, bool Alive)> following = new();

    private static int? Index(JsonNode? value)
    {
        if (value is JsonValue n && n.GetValueKind() == JsonValueKind.Number)
        {
            if (n.TryGetValue<int>(out int i) && i >= 0) return i;
            if (n.TryGetValue<long>(out long l) && l is >= 0 and <= int.MaxValue) return (int)l;
        }
        return null;
    }

    private static string? Word(JsonObject row, string key) =>
        row[key] is JsonValue n && n.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
    private static bool Yes(JsonObject row, string key) => row[key]?.GetValueKind() == JsonValueKind.True;
    private static bool Playable(string? status) => status is "NotEnded" or "InProgress" or "None" or "LastTurn" or "Undefined";
    private static decimal? Fame(JsonNode? value) =>
        value is JsonValue n && n.GetValueKind() == JsonValueKind.Number &&
        decimal.TryParse(n.ToJsonString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                         CultureInfo.InvariantCulture, out var amount) ? amount : null;

    private bool Same(JsonObject row, bool optional = false) =>
        ((optional && !row.ContainsKey("GameId")) || Word(row, "GameId") == Word(manifest, "GameId")) &&
        ((optional && !row.ContainsKey("LoadId")) || Word(row, "LoadId") == Word(manifest, "LastLoadId")) &&
        (!row.ContainsKey("RunId") || Word(row, "RunId") == Word(manifest, "RunId"));

    internal void Observe(JsonObject row)
    {
        valid = valid && !terminal && ReadWindow(row);
    }

    private bool ReadWindow(JsonObject row)
    {
        if (!Yes(row, "Played") || Index(row["Turn"]) is not int turn || turn <= 0 ||
            Index(row["OpeningFrame"]) is not int opening || opening <= previousOpening || opening < previousFinish ||
            !Same(row, true) || !Playable(Word(row, "EndGameStatus")) || row["Following"] is not JsonObject next ||
            !Same(next, true) || Index(next["Turn"]) is not int nextTurn || Index(next["Frame"]) is not int finish ||
            finish < opening || !row.ContainsKey("BeforeRelease")) return false;

        if (count == 0)
        {
            if (Index(reference["Turn"]) != turn || Index(manifest["FirstRecordedTurn"]) != turn ||
                Index(reference["SandboxFrame"]) != opening) return false;
        }
        else if (turn != observed) return false;

        terminal = Word(next, "Status") == "EndGame";
        if ((!terminal && !Playable(Word(next, "Status"))) ||
            (nextTurn != (long)turn + 1 && !(terminal && nextTurn == turn))) return false;
        lower = opening;
        if (row["BeforeRelease"] is JsonObject before)
        {
            if (Index(before["Turn"]) != turn || Index(before["Frame"]) is not int release ||
                !Same(before, true) || !Playable(Word(before, "Status")) || release < opening || release > finish)
                return false;
            lower = release;
        }
        else if (row["BeforeRelease"] != null || terminal || row.ContainsKey("BeforeReadyWait")) return false;
        if (row.TryGetPropertyValue("BeforeReadyWait", out var barrier))
        {
            if (barrier is not JsonObject wait || !Same(wait, true) || Index(wait["Turn"]) != turn ||
                Index(wait["BarrierFrame"]) is not int held || held < lower || held > finish) return false;
            lower = held;
        }

        ++count;
        previousOpening = opening;
        previousFinish = finish;
        last = turn;
        observed = nextTurn;
        if (!terminal) return true;
        if (next["Empires"] is not JsonArray seats || seats.Count is < 2 or > 64) return false;
        foreach (var seat in seats)
            if (seat is not JsonObject r || Index(r["EmpireIndex"]) is not int id || id >= seats.Count ||
                Fame(r["FameExact"]) is not decimal score || r["IsAlive"] is not JsonValue flag ||
                !flag.TryGetValue<bool>(out bool alive) || !following.TryAdd(id, (score, alive))) return false;
        return true;
    }

    private bool ResultClock(JsonObject result) =>
        Same(result) && Index(result["Turn"]) == observed && Index(result["SandboxFrame"]) == previousFinish;

    internal bool Matches(JsonObject witness, JsonObject result)
    {
        if (!valid || !terminal || Index(reference["FingerprintVersion"]) != 14 || !Yes(reference, "Verified") ||
            Word(manifest, "GameId") == null || Word(manifest, "LastLoadId") == null || Word(manifest, "RunId") == null ||
            !Same(reference) || !Same(witness) || Word(witness, "RunId") != Word(manifest, "RunId") ||
            Word(manifest, "Status") != "Completed" || !Yes(manifest, "ConfirmedGameEnd") ||
            Index(manifest["LastRecordedTurn"]) != last || Index(manifest["TotalTurnsCompleted"]) != count ||
            Index(manifest["StandingsObservedTurn"]) != observed || Index(manifest["StandingsObservedFrame"]) != previousFinish ||
            !ResultClock(result) || manifest["GameResult"] is not JsonObject official || !ResultClock(official) ||
            !ResultClock(witness) || Index(witness["Schema"]) != 1 || Word(witness, "Mode") != "NativeScoreboard" ||
            Word(witness, "PluginVersion") == null || Word(witness, "PluginVersion") != Word(manifest, "PluginVersion") ||
            Word(witness, "EndGameStatus") != "EndGame" || Word(witness, "CurrentSandboxState") != "SandboxState_GameOver" ||
            !Yes(witness, "NativeTieBreakRuleMatched") || witness["Modules"] is not JsonObject modules ||
            Word(modules, "Bridge") == null || Word(modules, "Contracts") == null || Word(modules, "Simulation") == null ||
            witness["FinalScoreboard"] is not JsonObject board || !Same(board, true) || Word(board, "EndGameStatus") != "EndGame" ||
            witness["InitialEndSignal"] is not JsonObject signal || signal.Count != 4 ||
            Index(signal["Turn"]) != observed || Index(signal["SandboxFrame"]) is not int first ||
            first < lower || first >= previousFinish) return false;

        string? status = Word(signal, "EndGameStatus"), state = Word(signal, "CurrentSandboxState");
        if (!(state == "SandboxState_GameOver" && (status == "EndGame" || status == "LastTurn")) &&
            !(state == "SandboxState_TurnFinish" && status == "EndGame")) return false;
        return Index(witness["NumberOfMajorEmpires"]) == following.Count && Standings(board);
    }

    // Match the existing native cross-check: LatestStandings uses zero-based
    // ranks, FinalStandings uses one-based ranks. Only published fame is valid.
    private bool Standings(JsonObject board)
    {
        int n = following.Count;
        if (Index(manifest["NumberOfMajorEmpires"]) != n ||
            board["RankedEmpireIndexes"] is not JsonArray order || order.Count != n ||
            board["FinalFamePerEmpireIndex"] is not JsonArray scores || scores.Count != n ||
            manifest["LatestStandings"] is not JsonArray latest || latest.Count != n ||
            manifest["FinalStandings"] is not JsonArray final || final.Count != n) return false;
        var live = new Dictionary<int, JsonObject>();
        foreach (var seat in latest)
            if (seat is not JsonObject row || Index(row["EmpireIndex"]) is not int key || !live.TryAdd(key, row))
                return false;
        for (int i = 0; i < n; ++i)
        {
            if (Index(order[i]) is not int id || !live.Remove(id, out var current) ||
                !following.TryGetValue(id, out var recorded) || final[i] is not JsonObject ranked ||
                Index(current["FameRank"]) != i || Index(ranked["FameRank"]) != i + 1 ||
                Index(ranked["EmpireIndex"]) != id || Fame(scores[id]) != recorded.Fame ||
                Fame(current["FameExact"]) != recorded.Fame || Fame(ranked["FameExact"]) != recorded.Fame ||
                current["IsAlive"] is not JsonValue c || !c.TryGetValue<bool>(out bool a) || a != recorded.Alive ||
                ranked["IsAlive"] is not JsonValue r || !r.TryGetValue<bool>(out bool b) || b != recorded.Alive)
                return false;
        }
        return true;
    }
}
