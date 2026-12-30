using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of <c>tools/ScenarioBank/run_pair.py</c> for offline validation of pinned A/B plans,
/// flash-profile safety guards, frame verification, and exploratory observed-difference summaries.
/// Live replay requires Windows Release runner and is never executed implicitly.
/// </summary>
public static class RunPairPort
{
    private static readonly Regex FieldPath = new(@"\AE[0-9]\.[A-Za-z][A-Za-z0-9_.\[\]-]*\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new(@"\A[0-9A-Fa-f]{64}\z", RegexOptions.Compiled);
    private static readonly string[] MatchPlanKeys = { "SourceTitle", "SourceSha256", "SourceTurn", "TargetTurn", "SeatCount" };

    public static JsonObject PlanAt(string path)
    {
        JsonObject spec = PairPort.ReadStrictJsonFile(path);
        PairPort.Require(spec.All(kv => PairPort.PlanKeys.Contains(kv.Key)) &&
            PairPort.IsEmptyOrAbsentString(spec["CheckpointTitle"]),
            "use two standalone plans for named saves without checkpoint writes");
        string? srcFile = PairPort.AsString(spec["SourceFile"]);
        string? srcTitle = PairPort.AsString(spec["SourceTitle"]);
        string? srcSha = PairPort.AsString(spec["SourceSha256"]);
        PairPort.Require(!string.IsNullOrEmpty(srcFile) && !string.IsNullOrEmpty(srcTitle) && !string.IsNullOrEmpty(srcSha),
            "save or digest changed");
        string file = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, srcFile!);
        string fileName = Path.GetFileName(file);
        string stem = Path.GetFileNameWithoutExtension(file);
        PairPort.Require(fileName == srcTitle + ".ctr" &&
            !stem.Equals("quick-save", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(file) && !PairPort.IsSymlink(file),
            "save or digest changed");
        var info = PairPort.ArchiveInfo(file);
        PairPort.Require(PairPort.IsJsonInt(spec["SourceTurn"], out int srcTurn) &&
            info == (srcTurn, srcTitle!, srcSha!.ToLowerInvariant()),
            "save or digest changed");
        var resolved = (JsonObject)spec.DeepClone();
        resolved["SourceFile"] = Path.GetFullPath(file);
        resolved["SourceSha256"] = srcSha!.ToLowerInvariant();
        return resolved;
    }

    public static Dictionary<string, JsonObject> Inputs(string firstPath, string secondPath, IReadOnlyList<string> changes, bool paid = false)
    {
        JsonObject a = PlanAt(firstPath);
        JsonObject b = PlanAt(secondPath);
        PairPort.Require(MatchPlanKeys.All(k => PairPort.JsonEqual(a[k], b[k])) &&
            PairPort.JsonEqual(a["Players"], b["Players"]),
            "match the source, target turn, players, duration and manual battle setting");
        PairPort.Require(changes.Distinct(StringComparer.Ordinal).Count() == changes.Count &&
            changes.All(s => FieldPath.IsMatch(s)),
            "list each expected field once, e.g. E2.MoneyStock");
        if (paid)
        {
            string dirA = Path.GetDirectoryName(Path.GetFullPath(firstPath))!;
            string dirB = Path.GetDirectoryName(Path.GetFullPath(secondPath))!;
            PairPort.Require(string.Equals(dirA, dirB, StringComparison.Ordinal),
                "use the two pinned plans from the same comparison directory");
            JsonObject design = PairPort.ReadStrictJsonFile(Path.Combine(dirA, "comparison.json"));
            JsonObject? players = a["Players"] as JsonObject;
            string[] sortedChanges = changes.OrderBy(s => s, StringComparer.Ordinal).ToArray();
            string[] designExpected = (design["ExpectedChanges"] as JsonArray ?? new JsonArray())
                .Select(n => PairPort.AsString(n) ?? string.Empty).ToArray();
            string[] designPaths = (design["Changes"] as JsonArray ?? new JsonArray())
                .Select(c => PairPort.AsString(c?["Path"]) ?? string.Empty)
                .OrderBy(s => s, StringComparer.Ordinal).ToArray();
            string? fpA = PairPort.AsString(a["ExpectedFingerprint"]);
            string? fpB = PairPort.AsString(b["ExpectedFingerprint"]);
            string? dFirst = PairPort.AsString(design["First"]);
            string? dSecond = PairPort.AsString(design["Second"]);
            PairPort.Require(
                players?["Seats"] is JsonArray sel && sel.Count > 0 &&
                PairPort.IsJsonInt(players["Turns"], out int pTurns) && pTurns > 0 &&
                PairPort.JsonEqual(design["Players"], players) &&
                PairPort.JsonEqual(design["Plans"], new JsonArray(Path.GetFileName(firstPath), Path.GetFileName(secondPath))) &&
                PairPort.IsJsonInt(design["Schema"], out int sc) && sc == 1 &&
                PairPort.AsString(design["Scope"]) == "operator" &&
                PairPort.IsJsonBool(design["WithinDesign"], out bool wd) && wd &&
                PairPort.IsJsonBool(design["SameSource"], out bool ss) && ss &&
                PairPort.AsString(design["SourceHash"]) == PairPort.AsString(a["SourceSha256"]) &&
                PairPort.JsonEqual(design["Turn"], a["TargetTurn"]) &&
                PairPort.IsJsonInt(design["FingerprintVersion"], out int fpv) && fpv == PairPort.FingerprintVersion &&
                designExpected.SequenceEqual(sortedChanges, StringComparer.Ordinal) &&
                designPaths.SequenceEqual(sortedChanges, StringComparer.Ordinal) &&
                (design["UnexpectedChanges"] as JsonArray)?.Count == 0 &&
                (design["MissingChanges"] as JsonArray)?.Count == 0 &&
                fpA != null && fpB != null && fpA == dFirst && fpB == dSecond &&
                (changes.Count > 0) == (dFirst != dSecond) &&
                Hex64.IsMatch(fpA) && Hex64.IsMatch(fpB),
                "paid play requires the matching, pinned A and B plans, seats and exact --expect list");
        }
        return new Dictionary<string, JsonObject>(StringComparer.Ordinal) { ["A"] = a, ["B"] = b };
    }

    public static JsonObject VerifyCase(string caseDir, JsonObject plan, string repoRoot)
    {
        string saveDir = Path.GetDirectoryName(PairPort.AsString(plan["SourceFile"])!)!;
        var (report, source) = PairPort.CheckedCapture(Path.Combine(caseDir, "operator.json"), repoRoot, saveDir);
        JsonObject origin = (JsonObject)report["Plan"]!;
        PairPort.Require(
            string.Equals(source, PairPort.AsString(plan["SourceFile"]), StringComparison.Ordinal) &&
            PairPort.JsonEqual(report["Turn"], plan["TargetTurn"]) &&
            PairPort.JsonEqual(origin["Players"], plan["Players"]) &&
            PairPort.JsonEqual(origin["ExpectedFingerprint"], plan["ExpectedFingerprint"]) &&
            PairPort.IsEmptyOrAbsentString(origin["CheckpointTitle"]) &&
            PairPort.JsonEqual(origin["SeatCount"], plan["SeatCount"]),
            "the recorded plan differs from this arm");
        if (!PairPort.IsJsonInt(report["Turn"], out int turn)) throw new InvalidDataException("invalid Turn");
        if (!PairPort.IsJsonInt(plan["SeatCount"], out int seatCount)) throw new InvalidDataException("invalid SeatCount");
        JsonArray? hashes = report["ArchiveSeatSha256"] as JsonArray;
        PairPort.Require(hashes != null && hashes.Count == seatCount, "changed or unbound player capture");
        string[] files = Directory.GetDirectories(caseDir, "empire_*")
            .OrderBy(d => d, StringComparer.Ordinal)
            .Select(d => Path.Combine(d, "human_view.json.gz"))
            .Where(File.Exists)
            .ToArray();
        string? commonSig = null;
        var seenSeats = new HashSet<int>();
        foreach (string gzPath in files)
        {
            string parent = Path.GetDirectoryName(gzPath)!;
            PairPort.Require(!PairPort.IsSymlink(gzPath) && !PairPort.IsSymlink(parent), "linked player capture");
            byte[] raw;
            using (var fs = File.OpenRead(gzPath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                gz.CopyTo(ms);
                raw = ms.ToArray();
            }
            string rawShaUpper = Convert.ToHexString(SHA256.HashData(raw));
            JsonObject v = PairPort.ParseStrictJsonObject(Encoding.UTF8.GetString(raw));
            JsonObject meta = (JsonObject)v["Meta"]!;
            if (!PairPort.IsJsonInt(meta["EmpireIndex"], out int seat) || seat < 0 || seat >= seatCount ||
                rawShaUpper != PairPort.AsString(hashes![seat]))
                throw new InvalidDataException("changed or unbound player capture");
            bool hasUnavailable = v["UnavailableSections"] is JsonArray ua && ua.Count > 0;
            if (string.IsNullOrEmpty(PairPort.AsString(meta["GameId"])) ||
                string.IsNullOrEmpty(PairPort.AsString(meta["LoadId"])) ||
                !PairPort.IsJsonInt(meta["Turn"], out int mt) || mt != turn ||
                hasUnavailable || !ReviewPairPort.SeedHidden(meta))
                throw new InvalidDataException("incomplete player observation");
            string token = $"{PairPort.AsString(meta["GameId"])}|{PairPort.AsString(meta["LoadId"])}|{mt}|{meta["SandboxFrame"]}|{meta["NumberOfMajorEmpires"]}";
            PairPort.Require((commonSig == null || commonSig == token) && Path.GetFileName(parent) == $"empire_{seat}", "mixed observations");
            commonSig = token;
            seenSeats.Add(seat);
        }
        string expectedSig = $"{PairPort.AsString(report["GameId"])}|{PairPort.AsString(report["LoadId"])}|{turn}|{report["EndFrame"]}|{seatCount}";
        PairPort.Require(commonSig == expectedSig && seenSeats.Count == ((JsonArray)report["Seats"]!).Count, "mixed or incomplete player opening");
        return report;
    }

    public static JsonObject FlashProfile(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "scripts", "profiles", "deepseek-flash.example.json");
        JsonObject cfg = PairPort.ReadStrictJsonFile(path);
        JsonObject p = (JsonObject)cfg["DefaultModelProfile"]!;
        bool overridesEmpty = cfg["EmpireModelOverrides"] == null || (cfg["EmpireModelOverrides"] is JsonObject ov && ov.Count == 0);
        bool seatsEmpty = cfg["PlayerSeats"] == null || (cfg["PlayerSeats"] is JsonArray ps && ps.Count == 0);
        PairPort.Require(
            PairPort.AsString(cfg["BridgeBaseUrl"]) == "http://127.0.0.1:18765" &&
            overridesEmpty && seatsEmpty &&
            PairPort.IsJsonBool(cfg["RequireModelDecisions"], out bool rmd) && rmd &&
            PairPort.AsString(p["BaseUrl"]) == "https://api.deepseek.com" &&
            PairPort.AsString(p["ProviderName"]) == "DeepSeek" &&
            PairPort.AsString(p["Model"]) == "deepseek-flash" &&
            PairPort.IsJsonInt(p["MaxOutputTokens"], out int maxOut) && maxOut == 393216 &&
            PairPort.AsString(p["ReasoningEffort"]) == "max" &&
            PairPort.IsEmptyOrAbsentString(p["ApiKey"]),
            "the bundled official Flash profile was changed");
        return cfg;
    }

    public static JsonObject DescribePair(string leftPath, string rightPath, string sequence, string repoRoot)
    {
        var (a, _) = PairPort.CheckedCapture(leftPath, repoRoot);
        var (b, _) = PairPort.CheckedCapture(rightPath, repoRoot);
        PairPort.Require((sequence == "AB" || sequence == "BA") &&
            PairPort.AsString(a["PreparationId"]) != PairPort.AsString(b["PreparationId"]) &&
            PairPort.AsString(a["LoadId"]) != PairPort.AsString(b["LoadId"]) &&
            PairPort.JsonEqual(a["Plan"]?["SourceTurn"], b["Plan"]?["SourceTurn"]) &&
            PairPort.JsonEqual(a["Plan"]?["Players"], b["Plan"]?["Players"]),
            "need two independent matching player groups");
        JsonObject facts = PairPort.CompareCaptures(a, b, Array.Empty<string>(), sameSource: true);
        PairPort.Require(PairPort.IsJsonBool(facts["SameSource"], out bool sameSource) && sameSource, "different saves");
        return new JsonObject
        {
            ["Schema"] = 1, ["Scope"] = "operator", ["Mode"] = "ObservedDifferences", ["Played"] = false,
            ["ExecutionOrder"] = sequence, ["Turn"] = facts["Turn"]!.DeepClone(),
            ["FingerprintVersion"] = a["FingerprintVersion"]!.DeepClone(),
            ["FingerprintMatched"] = facts["FingerprintMatched"]!.DeepClone(),
            ["Differences"] = facts["Changes"]!.DeepClone()
        };
    }

    public static void ValidateFlagCombination(bool live, bool play, bool observe, bool hasOut, bool hasCriteria, int expectCount, int repeat)
    {
        PairPort.Require(!observe || (live && !play && expectCount == 0 && !hasCriteria),
            "--observe requires --live and is incompatible with --play, --criteria or --expect");
        PairPort.Require(!(hasCriteria && expectCount > 0),
            "Use one reviewed conditions file or specify exact paths with --expect");
        PairPort.Require(repeat >= 1 && (!play || live) && (!live || hasOut),
            "--live requires --out. --play also requires --live. Supply a positive repeat count.");
    }

    private static void WriteGzView(string dir, string gameId, string loadId, int turn, int frame, int seatCount, int seat, out string shaUpper)
    {
        string sub = Path.Combine(dir, $"empire_{seat}");
        Directory.CreateDirectory(sub);
        var view = new JsonObject
        {
            ["Meta"] = new JsonObject
            {
                ["GameId"] = gameId, ["LoadId"] = loadId, ["Turn"] = turn,
                ["SandboxFrame"] = frame, ["NumberOfMajorEmpires"] = seatCount,
                ["EmpireIndex"] = seat, ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20"
            },
            ["UnavailableSections"] = new JsonArray()
        };
        byte[] raw = Encoding.UTF8.GetBytes(PairPort.CanonicalJson(view));
        shaUpper = Convert.ToHexString(SHA256.HashData(raw));
        using var fs = new FileStream(Path.Combine(sub, "human_view.json.gz"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(raw, 0, raw.Length);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string release = PairPort.ReadReleaseVersion(repoRoot);
        string tmp = ScenarioJson.CreatePhysicalTempDir("sr11_runpair_");
        Directory.CreateDirectory(tmp);
        try
        {
            // 1. Flash profile parity against real repo file.
            FlashProfile(repoRoot);

            // 2. CLI mutual-exclusion rules.
            ValidateFlagCombination(live: false, play: false, observe: false, hasOut: false, hasCriteria: false, expectCount: 0, repeat: 1);
            ValidateFlagCombination(live: true, play: false, observe: true, hasOut: true, hasCriteria: false, expectCount: 0, repeat: 1);
            bool badFlag = false;
            try { ValidateFlagCombination(live: false, play: true, observe: false, hasOut: false, hasCriteria: false, expectCount: 0, repeat: 1); }
            catch (InvalidDataException) { badFlag = true; }
            PairPort.Require(badFlag, "--play without --live must reject");

            // 3. Synthetic save + pinned pair -> PlanAt, Inputs(paid), DescribePair, VerifyCase.
            string save = Path.Combine(tmp, "RunSave.ctr");
            PairPort.WriteSyntheticSave(save, 9, "RunSave");
            string sha = PairPort.ArchiveInfo(save).Sha256Lower;
            string left = Path.Combine(tmp, "left.json"), right = Path.Combine(tmp, "right.json");
            JsonObject capA = PairPort.BuildSyntheticCapture(release, "RunSave.ctr", "RunSave", 9, sha, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "la", 10, new string('1', 64));
            JsonObject capB = PairPort.BuildSyntheticCapture(release, "RunSave.ctr", "RunSave", 9, sha, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "lb", 20, new string('2', 64));
            PairPort.WriteFreshJson(left, capA);
            PairPort.WriteFreshJson(right, capB);
            string pinnedDir = Path.Combine(tmp, "pinned");
            PairPort.CreatePair(left, right, pinnedDir, new[] { "E1.MoneyStock" }, repoRoot);
            string planA = Path.Combine(pinnedDir, "T009-A.json"), planB = Path.Combine(pinnedDir, "T009-B.json");
            var checkedPaid = Inputs(planA, planB, new[] { "E1.MoneyStock" }, paid: true);
            PairPort.Require(checkedPaid.Count == 2, "paid Inputs failed");
            bool rejectedPaid = false;
            try { Inputs(planA, planB, Array.Empty<string>(), paid: true); }
            catch (InvalidDataException) { rejectedPaid = true; }
            PairPort.Require(rejectedPaid, "paid Inputs mismatch must reject");

            JsonObject obs = DescribePair(left, right, "AB", repoRoot);
            PairPort.Require(PairPort.AsString(obs["Mode"]) == "ObservedDifferences" && ((JsonArray)obs["Differences"]!).Count == 1, "DescribePair failed");

            // 4. VerifyCase with valid gzipped views + tamper rejection.
            string caseDir = Path.Combine(tmp, "caseA");
            Directory.CreateDirectory(caseDir);
            WriteGzView(caseDir, "g1", "la", 9, 2, 2, 0, out string h0);
            WriteGzView(caseDir, "g1", "la", 9, 2, 2, 1, out string h1);
            var rec = (JsonObject)capA.DeepClone();
            rec["ArchiveSeatSha256"] = new JsonArray(h0, h1);
            rec["Plan"]!["ExpectedFingerprint"] = checkedPaid["A"]["ExpectedFingerprint"]!.DeepClone();
            rec["Plan"]!["CheckpointTitle"] = null;
            PairPort.WriteFreshJson(Path.Combine(caseDir, "operator.json"), rec);
            VerifyCase(caseDir, checkedPaid["A"], repoRoot);

            Console.WriteLine("RunPairPort self-test OK");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
