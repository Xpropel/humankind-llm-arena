using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Audit;

namespace HumankindArena.ScenarioBank;

public static partial class ClassifyPort
{
    // Fixed paths only. Hash the very bytes that were parsed. The campaign audit additionally
    // replays journal prefixes and the adjacent turn metrics, independent of the strict native CLI.
    private static string? CheckBoundaryFiles(string root, JsonElement man, JsonElement entry,
        HashSet<int> players, SortedDictionary<int,string> pauses)
    {
        int turn = entry.GetProperty("Turn").GetInt32();
        string folder = Path.Combine(root,"operator_pauses");
        string path = Path.Combine(folder,FormattableString.Invariant($"before_{turn:D4}.json"));
        ScenarioJson.NoSymlink(folder);
        if (!File.Exists(path)) return "IN_PLACE_RESUME_PAUSE_FILE_MISSING";
        if (!File.Exists(path + ".claimed")) return "IN_PLACE_RESUME_PAUSE_CLAIM_MISSING";

        static JsonElement ReadStrict(byte[] bytes)
        {
            ScenarioJson.ReadStrictObjectFromBytes(bytes);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.Clone();
        }
        var bytes = ScenarioJson.ReadAllBytesNoSymlink(path);
        var hash = ScenarioJson.Sha256HexUpper(bytes);
        var record = ReadStrict(bytes);
        var claim = ReadStrict(ScenarioJson.ReadAllBytesNoSymlink(path + ".claimed"));
        var referenceBytes = ScenarioJson.ReadAllBytesNoSymlink(Path.Combine(root,"scenario_reference.json"));
        var reference = ReadStrict(referenceBytes);
        string? game = ContinuationRules.Text(man,"GameId"), load = ContinuationRules.Text(man,"LastLoadId");
        if (game != ContinuationRules.Text(reference,"GameId") || load != ContinuationRules.Text(reference,"LoadId") ||
            !reference.TryGetProperty("Verified",out var verified) || verified.ValueKind != JsonValueKind.True ||
            !ContinuationRules.Integer(reference,"FingerprintVersion",out int version) || version < 13 ||
            !ContinuationRules.Integer(reference,"Turn",out int start) || start != man.GetProperty("FirstRecordedTurn").GetInt32() ||
            !reference.TryGetProperty("Build",out var stamp) || !man.TryGetProperty("Build",out var manifestBuild) ||
            ContinuationRules.ReadBuild(stamp) != ContinuationRules.ReadBuild(manifestBuild) ||
            !reference.TryGetProperty("Players",out var roster) || roster.ValueKind != JsonValueKind.Array ||
            roster.GetArrayLength() != players.Count ||
            roster.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.Number || !i.TryGetInt32(out _)) ||
            !players.SetEquals(roster.EnumerateArray().Select(i => i.GetInt32())))
            return "IN_PLACE_RESUME_PAUSE_REFERENCE_MISMATCH";
        string? issue = ContinuationRules.CheckBoundary(record,claim,entry,hash,ContinuationRules.Text(man,"RunId"),
            game,load,ContinuationRules.Text(reference,"Id"),players);
        if (issue != null) return issue;

        ScenarioJson.NoSymlink(Path.Combine(root,"operator_control"));
        string controlPath = FormattableString.Invariant($"operator_control/turn_{turn-1:D4}.json");
        var journals = record.GetProperty("Journals");
        if (ContinuationRules.Text(journals,"scenario_reference.json") != ScenarioJson.Sha256HexUpper(referenceBytes) ||
            ContinuationRules.Text(journals,controlPath) != ScenarioJson.Sha256HexUpper(
                ScenarioJson.ReadAllBytesNoSymlink(Path.Combine(root,controlPath))))
            return "IN_PLACE_RESUME_PAUSE_JOURNAL_MISMATCH";
        if (!pauses.TryAdd(turn,hash)) return "IN_PLACE_RESUME_DUPLICATE";
        return null;
    }

    private static string? CheckPauseIndex(string root, JsonObject manifest, SortedDictionary<int,string> pauses)
    {
        string folder = Path.Combine(root,"operator_pauses");
        ScenarioJson.NoSymlink(folder);
        if (pauses.Count == 0)
        {
            if (manifest["BoundaryPauseSha256"] != null ||
                Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                return "IN_PLACE_RESUME_PAUSE_ROW_MISSING";
            return null;
        }
        if (pauses.Last().Value != ScenarioJson.GetStrOrNull(manifest,"BoundaryPauseSha256"))
            return "IN_PLACE_RESUME_FINAL_PAUSE_MISMATCH";
        var expected = pauses.Keys.Select(t => FormattableString.Invariant($"before_{t:D4}.json"))
            .SelectMany(name => new[]{name,name+".claimed"}).ToHashSet(StringComparer.Ordinal);
        return expected.SetEquals(Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)))
            ? null : "IN_PLACE_RESUME_PAUSE_INDEX_MISMATCH";
    }
}
