using System.Diagnostics;
using HumankindArena.Audit;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Read-only admission classifier (SR-31): inspects a sealed or paused run directory
/// and invokes NativeArenaCli audit-run --strict-admission (when available) to emit a
/// deterministic JSON stratum label without mutating any file under runDir.
/// </summary>
public static partial class ClassifyPort
{
    public sealed record ClassificationResult(
        string Schema,
        string RunDir,
        string Stratum,
        bool StrictAuditPassed,
        bool ConfirmedGameEnd,
        int? FirstRecordedTurn,
        int? LastRecordedTurn,
        bool NativePrePlayDetected,
        string SeatModelPattern,
        IReadOnlyList<string> FailureCodes,
        bool FirstPlayableTurnProofVerified = false,
        bool HasInPlaceResume = false,
        bool InPlaceResumeVerified = false);

    private static readonly HashSet<string> PausedStatuses = new(StringComparer.Ordinal)
    {
        "PausedForPlayerInput", "PausedProviderOutage", "Paused", "Aborted", "Interrupted"
    };

    private static readonly HashSet<string> PendingOnlyCodes = new(StringComparer.Ordinal)
    {
        "ACTION_AUDIT_PENDING_ORDER", "MANIFEST_PENDING_ORDERS_NONZERO", "MANIFEST_PENDING_ORDERS_MISMATCH"
    };

    private static readonly HashSet<string> NonTerminalAllowedCodes = new(StringComparer.Ordinal)
    {
        "GAME_RESULT_MISSING", "MANIFEST_GAME_END_NOT_CONFIRMED", "SCOREBOARD_MISSING", "MANIFEST_MANUAL_BATTLES_DISABLED"
    };

    public static int RunCli(string[] args, string repoRoot)
    {
        string? runDir = null;
        string? cliOverride = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--cli" && i + 1 < args.Length) cliOverride = args[++i];
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown classify-admission option: " + args[i]);
            else if (runDir == null) runDir = args[i];
            else throw new InvalidDataException("Unexpected extra argument: " + args[i]);
        }
        if (string.IsNullOrWhiteSpace(runDir)) throw new InvalidDataException("Usage: classify-admission <runDir> [--cli <path>]");
        ClassificationResult res = Classify(Path.GetFullPath(runDir), repoRoot, cliOverride);
        Console.WriteLine(JsonSerializer.Serialize(res, ScenarioJson.IndentedJson));
        return res.Stratum is "FullAutonomousFromT1" or "FullAutonomousFromT1WithInPlaceResume" or "LateTakeoverTerminalValidated" ? 0 : 1;
    }

    public static ClassificationResult Classify(string runDir, string repoRoot, string? cliOverride = null)
    {
        string full = Path.GetFullPath(runDir);
        if (!Directory.Exists(full)) throw new InvalidDataException("NotDirectory: " + full);
        string manPath = Path.Combine(full, "match_manifest.json");
        if (!File.Exists(manPath)) throw new InvalidDataException("Missing match_manifest.json");
        JsonObject manifest = ScenarioJson.ReadStrictObject(manPath, rejectDuplicateKeys: true);

        string refPath = Path.Combine(full, "scenario_reference.json");
        JsonObject? refDoc = File.Exists(refPath) ? ScenarioJson.ReadStrictObject(refPath, rejectDuplicateKeys: true) : null;

        string status = ScenarioJson.GetStrOrNull(manifest, "Status") ?? string.Empty;
        bool confirmedEnd = manifest.TryGetPropertyValue("ConfirmedGameEnd", out JsonNode? ce) &&
                            ce is JsonValue cv && cv.TryGetValue(out bool cEnd) && cEnd;
        int? firstTurn = ScenarioJson.IsExactInt(manifest["FirstRecordedTurn"], out long ft) && ft is >= 0 and <= int.MaxValue ? (int)ft : null;
        int? lastTurn = ScenarioJson.IsExactInt(manifest["LastRecordedTurn"], out long lt) && lt is >= 0 and <= int.MaxValue ? (int)lt : null;
        bool nativePrePlay = (firstTurn.HasValue && firstTurn.Value > 1) ||
                             (refDoc != null && ScenarioJson.IsExactInt(refDoc["Turn"], out long rt) && rt > 1);

        var (seatModels, pattern) = ExtractSeatModels(full, manifest, refDoc);
        var (strictOk, codes) = RunStrictCliAudit(full, repoRoot, cliOverride, seatModels);
        var (t1ProofOk, t1Issues) = CheckOpening(full, seatModels.Select(p => p.Seat).ToList(), manifest, refDoc);
        var (hasResume, resumeOk, resumeIssues) = CheckJournal(full, manifest, requireJournalFields: true);

        var mergedCodes = new SortedSet<string>(codes, StringComparer.Ordinal);
        if (confirmedEnd && !nativePrePlay && strictOk && !t1ProofOk)
            foreach (string issue in t1Issues) mergedCodes.Add(issue);
        if (hasResume && !resumeOk)
            foreach (string issue in resumeIssues) mergedCodes.Add(issue);

        string stratum = DetermineStratum(status, confirmedEnd, nativePrePlay, strictOk, codes, t1ProofOk, hasResume, resumeOk);
        return new ClassificationResult(
            "ScenarioBank-ClassifyAdmission-v1",
            full,
            stratum,
            strictOk,
            confirmedEnd,
            firstTurn,
            lastTurn,
            nativePrePlay,
            pattern,
            mergedCodes.ToList(),
            t1ProofOk,
            hasResume,
            resumeOk);
    }

    public static string DetermineStratum(string status, bool confirmedEnd, bool nativePrePlay, bool strictOk, IReadOnlyList<string> codes) =>
        DetermineStratum(status, confirmedEnd, nativePrePlay, strictOk, codes, t1ProofVerified: false, hasInPlaceResume: false, inPlaceResumeVerified: false);

    public static string DetermineStratum(
        string status,
        bool confirmedEnd,
        bool nativePrePlay,
        bool strictOk,
        IReadOnlyList<string> codes,
        bool t1ProofVerified,
        bool hasInPlaceResume,
        bool inPlaceResumeVerified)
    {
        if (PausedStatuses.Contains(status)) return "PausedOrInterrupted";
        if (confirmedEnd)
        {
            if (strictOk)
            {
                if (hasInPlaceResume && !inPlaceResumeVerified) return "AuditRejected";
                if (nativePrePlay) return "LateTakeoverTerminalValidated";
                if (!t1ProofVerified) return "AuditRejected";
                if (hasInPlaceResume) return inPlaceResumeVerified ? "FullAutonomousFromT1WithInPlaceResume" : "AuditRejected";
                return "FullAutonomousFromT1";
            }
            if (codes.Count > 0 && codes.All(c => PendingOnlyCodes.Contains(c))) return "TerminalWithUnverifiedOrders";
            return "AuditRejected";
        }
        if (string.Equals(status, "Completed", StringComparison.Ordinal))
        {
            if (strictOk || (codes.Count > 0 && codes.All(c => NonTerminalAllowedCodes.Contains(c))))
                return "MidGameEngineeringSegment";
            return "AuditRejected";
        }
        return "AuditRejected";
    }

    private static bool IsOne(JsonNode? node) => ScenarioJson.IsExactInt(node, out long value) && value == 1;

    public static (bool Verified, List<string> Issues) CheckFirstPlayableTurnProof(string runDir, IReadOnlyList<int> expectedSeats)
    {
        try
        {
            return CheckOpening(runDir, expectedSeats,
                ScenarioJson.ReadStrictObject(Path.Combine(runDir, "match_manifest.json")),
                ScenarioJson.ReadStrictObject(Path.Combine(runDir, "scenario_reference.json")));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return (false, ["T1_PROOF_BINDINGS_MISSING_OR_INVALID"]);
        }
    }

    private static (bool Verified, List<string> Issues) CheckOpening(string runDir, IReadOnlyList<int> expectedSeats,
        JsonObject manifest, JsonObject? reference)
    {
        var issues = new List<string>();
        string t1Path = Path.Combine(runDir, "operator_control", "turn_0001.json");
        if (!File.Exists(t1Path))
        {
            issues.Add("T1_FIRST_PLAYABLE_PROOF_MISSING");
            return (false, issues);
        }
        JsonObject t1Doc;
        try
        {
            ScenarioJson.NoSymlink(Path.Combine(runDir, "operator_control"));
            t1Doc = ScenarioJson.ReadStrictObject(t1Path, rejectDuplicateKeys: true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            issues.Add("T1_FIRST_PLAYABLE_PROOF_INVALID_JSON");
            return (false, issues);
        }
        if (t1Doc["FirstPlayableTurnProof"] is not JsonObject proof)
        {
            issues.Add("T1_FIRST_PLAYABLE_PROOF_MISSING");
            return (false, issues);
        }
        CheckOpeningIdentity(t1Doc, proof, manifest, reference, issues);
        if (!IsOne(proof["Schema"]) || !IsOne(t1Doc["Schema"]) ||
            ScenarioJson.GetStrOrNull(t1Doc, "Mode") != "IndependentPlayerOpening")
            issues.Add("T1_PROOF_INVALID_SCHEMA");
        if (!IsOne(proof["TargetTurn"])) issues.Add("T1_PROOF_INVALID_TARGET_TURN");
        if (!IsOne(proof["FirstObservedSandboxTurn"])) issues.Add("T1_PROOF_INVALID_OBSERVED_TURN");
        if (!IsOne(t1Doc["Turn"]) || t1Doc["MetricOpening"] is not JsonObject metric || !IsOne(metric["Turn"]) ||
            !ScenarioJson.IsExactInt(t1Doc["SandboxFrame"], out long frame) || frame is < 0 or > int.MaxValue ||
            !ScenarioJson.IsExactInt(metric["Frame"], out long metricFrame) || frame != metricFrame ||
            !ScenarioJson.IsExactInt(t1Doc["BarrierFrame"], out long barrierFrame) || barrierFrame < frame || barrierFrame > int.MaxValue)
            issues.Add("T1_PROOF_INVALID_OPENING_CLOCK");
        bool preArmed = proof.TryGetPropertyValue("PreArmedBeforeTurn1", out JsonNode? pa) &&
                        pa is JsonValue pav && pav.TryGetValue(out bool paVal) && paVal;
        if (!preArmed) issues.Add("T1_PROOF_NOT_PRE_ARMED");
        if (!ScenarioJson.GetBoolOrFalse(proof,"EnableAllAiPreserved"))
            issues.Add("T1_PROOF_ALL_AI_NOT_PRESERVED");
        if (proof["Seats"] is not JsonArray seatsArr || seatsArr.Count == 0)
        {
            issues.Add("T1_PROOF_SEATS_MISSING");
            return (false, issues);
        }
        var expectedSet = expectedSeats.ToHashSet();
        CheckOpeningRoster(t1Doc, manifest, reference, expectedSet, expectedSeats.Count, issues);
        var seen = new HashSet<int>();
        foreach (JsonNode? item in seatsArr)
        {
            if (item is not JsonObject so || !ScenarioJson.IsExactInt(so["Seat"], out long seatLong) || seatLong is < 0 or > int.MaxValue)
            {
                issues.Add("T1_PROOF_SEAT_ENTRY_INVALID");
                continue;
            }
            int seat = (int)seatLong;
            if (!expectedSet.Contains(seat)) issues.Add("T1_PROOF_UNEXPECTED_SEAT");
            if (!IsOne(so["Turn"])) issues.Add("T1_PROOF_SEAT_WRONG_TURN");
            if (!seen.Add(seat))
            {
                issues.Add("T1_PROOF_DUPLICATE_SEAT");
                continue;
            }
            if (!ScenarioJson.IsExactInt(so["PreArmUnsuppressedAiBrainRunCount"], out long priorRuns) || priorRuns != 0)
                issues.Add("T1_PROOF_UNSUPPRESSED_AI_NONZERO_OR_MISSING");
            if (!ScenarioJson.IsExactInt(so["ArmyCount"], out long armies) || armies is < 1 or > int.MaxValue)
                issues.Add("T1_PROOF_ARMY_EVIDENCE_MISSING");
            if (!ScenarioJson.IsExactInt(so["PriorMovedUnitsCount"], out long priorMoved) || priorMoved != 0)
                issues.Add("T1_PROOF_PRIOR_MOVED_UNITS_NONZERO_OR_MISSING");
            if (!ScenarioJson.IsExactInt(so["NativeAiOrdersOnControlledSeats"], out long nativeAi) || nativeAi != 0)
                issues.Add("T1_PROOF_NATIVE_AI_ORDERS_NONZERO_OR_MISSING");
        }
        foreach (int expected in expectedSeats)
            if (!seen.Contains(expected)) issues.Add("T1_PROOF_MISSING_CONTROLLED_SEAT");
        return (issues.Count == 0, issues.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList());
    }

    // The standalone identity check also accepts a frame-only probe. Admission requires the full journal.
    public static (bool HasResume, bool Verified, List<string> Issues) CheckInPlaceResume(string runDir, JsonObject manifest) =>
        CheckJournal(runDir, manifest, requireJournalFields: false);

    private static (bool HasResume, bool Verified, List<string> Issues) CheckJournal(string runDir, JsonObject manifest,
        bool requireJournalFields)
    {
        try
        {
            string journal = Path.Combine(runDir,"trial_continuations.jsonl");
            string changes = Path.Combine(runDir,"provider_changes.jsonl");
            ScenarioJson.NoSymlink(journal);
            ScenarioJson.NoSymlink(changes);
            var utf8 = new System.Text.UTF8Encoding(false,true);
            bool changed = File.Exists(changes) && File.ReadLines(changes,utf8).Any(l => !string.IsNullOrWhiteSpace(l));
            if (!File.Exists(journal))
            {
                if (changed) return (true,false,["IN_PLACE_RESUME_PROVIDER_CHANGED"]);
                if (manifest["BoundaryPauseSha256"] != null || Directory.Exists(Path.Combine(runDir,"operator_pauses")) ||
                    Directory.Exists(journal)) return (true,false,["IN_PLACE_RESUME_MISSING_JOURNAL"]);
                return (false,false,[]);
            }
            var issues = new SortedSet<string>(StringComparer.Ordinal);
            if (changed) issues.Add("IN_PLACE_RESUME_PROVIDER_CHANGED");
            var expectedBuild = ContinuationRules.ReadBuild(JsonSerializer.SerializeToElement(manifest["Build"]));
            if (expectedBuild == null) issues.Add("IN_PLACE_RESUME_INVALID_MANIFEST_BUILD");
            var man = JsonSerializer.SerializeToElement(manifest);
            if (!ScenarioJson.IsExactInt(manifest["FirstRecordedTurn"],out long first) || first is < 1 or > int.MaxValue ||
                !ScenarioJson.IsExactInt(manifest["LastRecordedTurn"],out long last) || last < first || last > int.MaxValue)
                return (true,false,["IN_PLACE_RESUME_INVALID_INTERVAL"]);
            var players = new HashSet<int>();
            if (ScenarioJson.GetObj(manifest,"RedactedConfig")?["PlayerSeats"] is JsonArray seats)
                foreach (var seat in seats)
                    if (!ScenarioJson.IsExactInt(seat,out long id) || id is < 0 or > 9 || !players.Add((int)id))
                        issues.Add("IN_PLACE_RESUME_INVALID_ROSTER");
            if (requireJournalFields && players.Count == 0) issues.Add("IN_PLACE_RESUME_INVALID_ROSTER");
            var pauses = new SortedDictionary<int,string>();
            var sequence = new ContinuationRules.Journal((int)first,(int)last,ContinuationRules.Text(man,"GameId"),
                ContinuationRules.Text(man,"LastLoadId"),players);
            bool found = false;
            foreach (string line in File.ReadLines(journal,utf8))
            {
                if (string.IsNullOrWhiteSpace(line)) { issues.Add("IN_PLACE_RESUME_EMPTY_ROW"); continue; }
                found = true;
                ScenarioJson.ReadStrictObjectFromBytes(utf8.GetBytes(line));
                using var doc = JsonDocument.Parse(line);
                var entry = doc.RootElement;
                if (!entry.TryGetProperty("Build",out var build))
                    issues.Add("IN_PLACE_RESUME_MISSING_BUILD");
                else if (ContinuationRules.ReadBuild(build) is not { } actualBuild)
                    issues.Add("IN_PLACE_RESUME_INVALID_BUILD");
                else if (actualBuild != expectedBuild)
                    issues.Add("IN_PLACE_RESUME_BUILD_DRIFT");
                if (sequence.Check(entry,requireJournalFields) is { } issue) issues.Add(issue);
                else if (entry.TryGetProperty("Mode",out _) &&
                         CheckBoundaryFiles(runDir,man,entry,players,pauses) is { } fault) issues.Add(fault);
            }
            if (!found) issues.Add("IN_PLACE_RESUME_EMPTY_JOURNAL");
            if (CheckPauseIndex(runDir,manifest,pauses) is { } indexIssue) issues.Add(indexIssue);
            return (true,issues.Count == 0,issues.ToList());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException
            or System.Text.DecoderFallbackException)
        {
            return (true,false,["IN_PLACE_RESUME_INVALID_JOURNAL"]);
        }
    }

    private static (List<(int Seat, string Model)> SeatModels, string Pattern) ExtractSeatModels(string runDir, JsonObject manifest, JsonObject? refDoc)
    {
        var seats = new SortedSet<int>();
        string defaultModel = string.Empty;
        var overrides = new Dictionary<int, string>();
        if (manifest["RedactedConfig"] is JsonObject cfg)
        {
            if (cfg["DefaultModelProfile"] is JsonObject dp)
                defaultModel = ScenarioJson.GetStrOrNull(dp, "Model") ?? string.Empty;
            if (cfg["EmpireModelOverrides"] is JsonObject ov)
            {
                foreach (var kv in ov)
                {
                    if (int.TryParse(kv.Key, out int s) && s >= 0 && kv.Value is JsonObject po)
                    {
                        string? m = ScenarioJson.GetStrOrNull(po, "Model");
                        if (!string.IsNullOrWhiteSpace(m)) overrides[s] = m;
                    }
                }
            }
            if (cfg["PlayerSeats"] is JsonArray ps)
            {
                foreach (JsonNode? n in ps)
                    if (ScenarioJson.IsExactInt(n, out long s) && s is >= 0 and <= int.MaxValue) seats.Add((int)s);
            }
        }
        if (seats.Count == 0 && refDoc?["Players"] is JsonArray rp)
        {
            foreach (JsonNode? n in rp)
                if (ScenarioJson.IsExactInt(n, out long s) && s is >= 0 and <= int.MaxValue) seats.Add((int)s);
        }
        if (seats.Count == 0 && ScenarioJson.IsExactInt(manifest["NumberOfMajorEmpires"], out long nMaj) && nMaj is >= 2 and <= 10)
        {
            for (int i = 0; i < (int)nMaj; i++) seats.Add(i);
        }
        var llmServed = new Dictionary<int, string>();
        string llmPath = Path.Combine(runDir, "llm_calls.jsonl");
        if (File.Exists(llmPath))
        {
            foreach (string line in File.ReadLines(llmPath, ScenarioJson.Utf8NoBom))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (doc.RootElement.TryGetProperty("EmpireIndex", out JsonElement se) && se.TryGetInt32(out int s) && s >= 0)
                    {
                        if (seats.Count == 0) seats.Add(s);
                        if (!llmServed.ContainsKey(s) && doc.RootElement.TryGetProperty("ServedModel", out JsonElement sm) && sm.ValueKind == JsonValueKind.String)
                            llmServed[s] = sm.GetString() ?? string.Empty;
                    }
                }
                catch (JsonException) { return (new List<(int, string)>(), string.Empty); }
            }
        }
        var pairs = new List<(int Seat, string Model)>();
        var chars = new List<char>();
        foreach (int s in seats)
        {
            string m = overrides.TryGetValue(s, out string? ovM) ? ovM : (defaultModel.Length > 0 ? defaultModel : (llmServed.TryGetValue(s, out string? lm) ? lm : string.Empty));
            if (m.Length > 0) pairs.Add((s, m));
            chars.Add(ModelCodeChar(m));
        }
        return (pairs, new string(chars.ToArray()));
    }

    private static char ModelCodeChar(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return '?';
        string low = model.ToLowerInvariant();
        if (low.Contains("deepseek", StringComparison.Ordinal)) return 'D';
        if (low.Contains("qwen", StringComparison.Ordinal)) return 'Q';
        if (low.Contains("glm", StringComparison.Ordinal)) return 'G';
        return char.ToUpperInvariant(model[0]);
    }

    private static (bool Passed, List<string> Codes) RunStrictCliAudit(string runDir, string repoRoot, string? cliOverride, List<(int Seat, string Model)> seatModels)
    {
        string? cli = FindCli(repoRoot, cliOverride);
        if (cli == null) return (false, new List<string> { "NATIVE_CLI_UNAVAILABLE" });
        var psi = new ProcessStartInfo(cli)
        {
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, StandardOutputEncoding = ScenarioJson.Utf8NoBom, StandardErrorEncoding = ScenarioJson.Utf8NoBom
        };
        foreach (string a in new[] { "audit-run", runDir, "--strict-admission", "--require-action-audit", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--require-request-proof" })
            psi.ArgumentList.Add(a);
        if (seatModels.Count > 0)
        {
            psi.ArgumentList.Add("--min-seats");
            psi.ArgumentList.Add(seatModels.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--expected-models");
            psi.ArgumentList.Add(string.Join(",", seatModels.Select(p => p.Seat + "=" + p.Model)));
        }
        using Process? proc = Process.Start(psi);
        if (proc == null) return (false, new List<string> { "NATIVE_CLI_LAUNCH_FAILED" });
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120000)) { proc.Kill(entireProcessTree: true); return (false, new List<string> { "NATIVE_CLI_TIMEOUT" }); }
        string stdout = outTask.GetAwaiter().GetResult();
        _ = errTask.GetAwaiter().GetResult();
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        bool pass = proc.ExitCode == 0;
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (doc.RootElement.TryGetProperty("status", out JsonElement st))
                pass = pass && string.Equals(st.GetString(), "PASS", StringComparison.Ordinal);
            if (doc.RootElement.TryGetProperty("failures", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement f in arr.EnumerateArray())
                    if (f.TryGetProperty("code", out JsonElement c) && c.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(c.GetString()))
                        codes.Add(c.GetString()!);
            }
        }
        catch (JsonException) { return (false, new List<string> { "NATIVE_CLI_INVALID_JSON" }); }
        return (pass && codes.Count == 0, codes.ToList());
    }

    private static string? FindCli(string repoRoot, string? cliOverride)
    {
        if (!string.IsNullOrWhiteSpace(cliOverride))
            return File.Exists(cliOverride) ? Path.GetFullPath(cliOverride) : null;
        string binDir = Path.Combine(repoRoot, "tools", "NativeArenaCli", "bin");
        foreach (string name in new[] { "native_arena_cli.exe", "native_arena_cli" })
        {
            string p = Path.Combine(binDir, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static int RunSelfTest(string repoRoot)
    {
        ScenarioJson.Check(DetermineStratum("PausedForPlayerInput", false, true, false, new[] { "X" }) == "PausedOrInterrupted", "paused stratum");
        ScenarioJson.Check(DetermineStratum("Completed", true, false, true, Array.Empty<string>()) == "AuditRejected", "T1 without proof fails closed");
        ScenarioJson.Check(DetermineStratum("Completed", true, false, true, Array.Empty<string>(), true, false, false) == "FullAutonomousFromT1", "full autonomous T1 stratum");
        ScenarioJson.Check(DetermineStratum("Completed", true, false, true, Array.Empty<string>(), true, true, true) == "FullAutonomousFromT1WithInPlaceResume", "full autonomous T1 with resume stratum");
        ScenarioJson.Check(DetermineStratum("Completed", true, false, true, Array.Empty<string>(), true, true, false) == "AuditRejected", "unverified resume fails closed");
        ScenarioJson.Check(DetermineStratum("Completed", true, true, true, Array.Empty<string>()) == "LateTakeoverTerminalValidated", "late takeover stratum");
        ScenarioJson.Check(DetermineStratum("Completed", true, true, false, new[] { "ACTION_AUDIT_PENDING_ORDER", "MANIFEST_PENDING_ORDERS_NONZERO" }) == "TerminalWithUnverifiedOrders", "pending terminal stratum");
        ScenarioJson.Check(DetermineStratum("Completed", false, true, false, new[] { "GAME_RESULT_MISSING", "MANIFEST_GAME_END_NOT_CONFIRMED" }) == "MidGameEngineeringSegment", "midgame stratum");
        ScenarioJson.Check(DetermineStratum("Completed", true, true, false, new[] { "ACTION_AUDIT_HASH_MISMATCH" }) == "AuditRejected", "audit rejected stratum");

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_classify_");
        try
        {
            string man = "{\"RunId\":\"r1\",\"Status\":\"Completed\",\"ConfirmedGameEnd\":true,\"GameId\":\"g1\",\"LastLoadId\":\"l1\",\"FirstRecordedTurn\":74,\"LastRecordedTurn\":75,\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"},\"3\":{\"Model\":\"glm-5.4\"}}}}\n";
            File.WriteAllText(Path.Combine(tmp, "match_manifest.json"), man, ScenarioJson.Utf8NoBom);
            var manObj = ScenarioJson.ReadStrictObject(Path.Combine(tmp, "match_manifest.json"));
            var (pairs, pat) = ExtractSeatModels(tmp, manObj, null);
            ScenarioJson.Check(pat == "DQDG" && pairs.Count == 4, "seatModelPattern DQDG");
            ClassificationResult res = Classify(tmp, repoRoot, cliOverride: Path.Combine(tmp, "missing_cli"));
            ScenarioJson.Check(res.Stratum == "AuditRejected" && res.NativePrePlayDetected && res.SeatModelPattern == "DQDG" && res.FailureCodes.Contains("NATIVE_CLI_UNAVAILABLE"), "read-only classify without CLI fails closed");

            int total = 11 + AdmissionTests.Run(tmp);
            Console.WriteLine($"ClassifyPort self-test: {total}/{total} passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }
}
