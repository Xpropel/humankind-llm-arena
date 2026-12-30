using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Audit;

namespace HumankindArena.ScenarioBank;

internal static partial class AdmissionTests
{
    private static void RunBoundaryChecks(string root, JsonObject original, int[] seats, string prep, Action<bool,string> check)
    {
        string directory = Path.Combine(root,"operator_pauses");
        Directory.CreateDirectory(directory);
        string pausePath = Path.Combine(directory,"before_0002.json");
        string claimPath = pausePath + ".claimed";
        string journal = Path.Combine(root,"trial_continuations.jsonl");
        string referencePath = Path.Combine(root,"scenario_reference.json");
        string reference = File.ReadAllText(referencePath);
        var claim = JsonSerializer.SerializeToNode(new
        {
            RunId = "r1", GameId = "g1", LoadId = "l1", PreparationId = prep, NextTurn = 2, NextFrame = 16
        })!.AsObject();
        var record = claim.DeepClone().AsObject();
        var hashes = new JsonObject();
        foreach (string name in ContinuationRules.JournalNames(2))
        {
            byte[] raw = name.EndsWith(".jsonl",StringComparison.Ordinal)
                ? "{\"Turn\":1}\n"u8.ToArray() : File.ReadAllBytes(Path.Combine(root,name));
            hashes[name] = ScenarioJson.Sha256HexUpper(raw);
        }
        record["Journals"] = hashes;
        record["Memories"] = JsonSerializer.SerializeToNode(seats.Select(Seat => new { Seat, Proposals = Array.Empty<object>() }));
        void Test(string label, string? error = null, Action? files = null, Action<JsonObject>? mutatePause = null,
            Action<JsonObject>? mutateManifest = null, Action<JsonObject>? mutateEntry = null)
        {
            File.WriteAllText(referencePath,reference);
            var manifest = original.DeepClone().AsObject();
            var copy = record.DeepClone().AsObject();
            mutatePause?.Invoke(copy);
            File.WriteAllText(pausePath,copy.ToJsonString());
            File.WriteAllText(claimPath,claim.ToJsonString());
            string sha = ScenarioJson.Sha256HexUpper(File.ReadAllBytes(pausePath));
            manifest["BoundaryPauseSha256"] = sha;
            mutateManifest?.Invoke(manifest);
            var entry = new JsonObject
            {
                ["Mode"]="BetweenTurns", ["Turn"]=2, ["NextFrame"]=16, ["Time"]="2026-01-01T00:00:01Z",
                ["Build"]=original["Build"]!.DeepClone(), ["PauseSha256"]=sha
            };
            mutateEntry?.Invoke(entry);
            File.WriteAllText(journal,entry.ToJsonString()+"\n");
            files?.Invoke();
            var result = ClassifyPort.CheckInPlaceResume(root,manifest);
            check(result.HasResume && (error == null ? result.Verified : !result.Verified && result.Issues.Contains(error)),
                "14 " + label + (result.Issues.Count == 0 ? "" : " " + string.Join(",",result.Issues)));
        }
        Test("bound pause and claim");
        Test("missing file with plausible hash","IN_PLACE_RESUME_PAUSE_FILE_MISSING",() => File.Delete(pausePath));
        Test("missing claim","IN_PLACE_RESUME_PAUSE_CLAIM_MISSING",() => File.Delete(claimPath));
        Test("same JSON changed bytes","IN_PLACE_RESUME_PAUSE_SHA_MISMATCH",() => File.AppendAllText(pausePath," "));
        Test("wrong digest","IN_PLACE_RESUME_PAUSE_SHA_MISMATCH",mutateEntry: x => x["PauseSha256"]=new string('a',64));
        Test("wrong latest manifest digest","IN_PLACE_RESUME_FINAL_PAUSE_MISMATCH",mutateManifest: x => x.Remove("BoundaryPauseSha256"));
        Test("rehashed wrong load","IN_PLACE_RESUME_PAUSE_IDENTITY_MISMATCH",mutatePause: x => x["LoadId"]="different");
        Test("wrong next frame","IN_PLACE_RESUME_PAUSE_IDENTITY_MISMATCH",mutateEntry: x => x["NextFrame"]=17);
        Test("wrong claim","IN_PLACE_RESUME_PAUSE_IDENTITY_MISMATCH",() => File.WriteAllText(claimPath,"{}"));
        Test("rehashed missing player","IN_PLACE_RESUME_PAUSE_ROSTER_MISMATCH",mutatePause: x => x["Memories"]!.AsArray().RemoveAt(1));
        Test("missing journal digest","IN_PLACE_RESUME_PAUSE_JOURNALS_INVALID",mutatePause: x => x["Journals"]!.AsObject().Remove("llm_calls.jsonl"));
        Test("modified reference","IN_PLACE_RESUME_PAUSE_JOURNAL_MISMATCH",() => File.AppendAllText(referencePath," "));
        Test("missing continuation","IN_PLACE_RESUME_MISSING_JOURNAL",() => File.Delete(journal));
        Test("repeated boundary","IN_PLACE_RESUME_DUPLICATE",() => File.AppendAllText(journal,File.ReadAllText(journal)));
        Test("invalid SHA length","IN_PLACE_RESUME_INVALID_PAUSE_SHA",mutateEntry: x => x["PauseSha256"]="123");
        Test("clean after mutations");
    }
}
