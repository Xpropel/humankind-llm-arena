using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>
/// C# port of tools/PlayerDataAudit/verify_player_campaign.py + test_player_campaign.py scope checks.
/// All fixtures are synthetic and confined to temporary directories (zero game or provider calls).
/// </summary>
public static partial class VerifyPlayerCampaignPort
{
    private const string CampaignMode = "--player-campaign";
    private static readonly string[] IdKeys = { "Host", "Bridge", "Contracts", "Simulation", "Client", "ManualsSha256" };
    private static readonly IReadOnlyDictionary<string, string> ModeLabels = AuditReportLabels.Modes;

    public static int RunSelfTest(string repoRoot)
    {
        string root = Path.GetFullPath(repoRoot);
        string release = ReadReleaseVersion(root);
        int fpVersion = ReadFingerprintVersion(root);
        RunScopeGateSelfTests(release);
        TerminalPublicationCases(release, fpVersion);
        string toolDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
        if (!File.Exists(toolDll))
        {
            string asmPath = typeof(VerifyPlayerCampaignPort).Assembly.Location;
            if (!string.IsNullOrEmpty(asmPath) && Path.GetFileName(asmPath).Equals("PlayerDataAudit.dll", StringComparison.OrdinalIgnoreCase) && File.Exists(asmPath))
                toolDll = asmPath;
            else
                throw new FileNotFoundException("PlayerDataAudit.dll not found; refusing to silently skip campaign trials.", toolDll);
        }
        RunCampaignTrials(root, toolDll, release, fpVersion);
        return 0;
    }
    public static void Verify(string repoRoot, string toolDll, int? fingerprintVersion = null)
    {
        string root = Path.GetFullPath(repoRoot);
        string release = ReadReleaseVersion(root);
        int fpVersion = fingerprintVersion ?? ReadFingerprintVersion(root);
        RunCampaignTrials(root, Path.GetFullPath(toolDll), release, fpVersion);
    }

    private static string ReadReleaseVersion(string root)
    {
        var doc = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        string? ver = doc.Root?.Element("PropertyGroup")?.Element("ArenaReleaseVersion")?.Value;
        if (string.IsNullOrEmpty(ver) || !Regex.IsMatch(ver, @"\A[0-9]+\.[0-9]+\.[0-9]+\z"))
            throw new InvalidDataException("Missing or invalid ArenaReleaseVersion.");
        return ver;
    }

    private static int ReadFingerprintVersion(string root)
    {
        string text = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Scenarios", "OpeningDecisions.cs"), Encoding.UTF8);
        var m = Regex.Match(text, @"const\s+int\s+Version\s*=\s*(\d+)");
        if (!m.Success) throw new InvalidDataException("OpeningDecisions.Version not found.");
        return int.Parse(m.Groups[1].Value);
    }

    private static void RunScopeGateSelfTests(string release)
    {
        int passed = 0;
        string temp = Path.Combine(Path.GetTempPath(), "arena-pc-scope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string csvPath = Path.Combine(temp, "sample.csv");
            string proofPath = csvPath + ".evidence.json";
            JsonObject BaseScope() => Obj(("Schema", 1), ("Boundary", "HeldAtStop"), ("FingerprintVersion", 13),
                ("FirstTurn", 1), ("LastTurn", 3), ("TurnsPlayed", 3), ("ObservedUntilTurn", 4), ("EndFrame", 91),
                ("NumberOfMajorEmpires", 4), ("AssignedPlayers", 3), ("AllMajorSeatsSelected", false),
                ("AdjacentSeatTurns", 5), ("LivingPerTurn", Arr(3, 3, 2)), ("ManualControlWitness", "HookBound"),
                ("Continuations", 0), ("ArchiveSha256", new string('B', 64)));
            JsonObject BaseMeta(string sha) => Obj(("Schema", 1), ("Version", release), ("Mode", CampaignMode),
                ("Fields", 3), ("Frames", 8), ("Sha256", sha),
                ("Build", Obj(IdKeys.Select(k => (k, (object?)new string('a', k == "ManualsSha256" ? 64 : 32))).ToArray())),
                ("FrameKeys", new JsonArray(Enumerable.Range(1, 8).Select(n => (JsonNode)JsonValue.Create(n.ToString("x64"))!).ToArray())));
            string WriteCsv(int pairs = 5, int changed = 5, int empChanges = 0, int alive = 8, bool archived = false, bool wrongLanguage = false)
            {
                var sb = new StringBuilder();
                sb.Append(archived ? string.Join(",", new[] { 1, 2, 8, 19, 9, 20, 7, 16, 17 }.Select(i => AuditReportLabels.LegacyFields[i]))
                    : "Model,Field,SeenFrames,NonNullFramesIncludingZeroAndFalse,NonNullNonzeroFrames,SampleSource,SampleFrames,ComparableAdjacentSeatObjectPairs,Changes").Append("\r\n");
                string label = archived != wrongLanguage ? AuditReportLabels.LegacyMode(CampaignMode) : ModeLabels[CampaignMode];
                sb.Append($"TurnMetaAndVictoryState,Turn,8,8,0,{label},8,{pairs},{changed}\r\n");
                sb.Append($"TurnMetaAndVictoryState,EmpireIndex,8,8,0,{label},8,{pairs},{empChanges}\r\n");
                sb.Append($"TurnMetaAndVictoryState,IsAlive,8,{alive},0,{label},8,{pairs},0\r\n");
                byte[] raw = new UTF8Encoding(true).GetBytes(sb.ToString());
                File.WriteAllBytes(csvPath, raw);
                return Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
            }
            (JsonObject Info, Dictionary<(string, string), (int Nn, int Pairs, int Changed)> Rows) CheckScope(JsonObject meta, JsonObject? scope)
            {
                var copy = meta.DeepClone().AsObject();
                if (scope != null) copy["Campaign"] = scope.DeepClone();
                File.WriteAllText(proofPath, copy.ToJsonString(), new UTF8Encoding(false));
                return ValidateCheckedCsv(csvPath, release);
            }
            void ExpectFail(Action act, string why)
            {
                bool failed = false;
                try { act(); } catch (InvalidDataException) { failed = true; }
                if (!failed) throw new InvalidOperationException("Expected rejection: " + why);
                passed++;
            }

            string sha = WriteCsv();
            var meta = BaseMeta(sha);
            var (okInfo, _) = CheckScope(meta, BaseScope());
            if (GetInt(okInfo, "Frames") != 8 || okInfo["Campaign"]!["Boundary"]!.GetValue<string>() != "HeldAtStop")
                throw new InvalidOperationException("Short run baseline mismatch.");
            passed++;
            var endScope = BaseScope(); endScope["Boundary"] = "NativeScoreboard"; endScope["ObservedUntilTurn"] = 3;
            if (GetInt(CheckScope(meta, endScope).Info["Campaign"]!.AsObject(), "ObservedUntilTurn") != 3)
                throw new InvalidOperationException("NativeScoreboard ObservedUntilTurn mismatch.");
            passed++;
            var legacyScope = BaseScope(); legacyScope["FingerprintVersion"] = 12; legacyScope["ManualControlWitness"] = "LegacyNoHookEvidence";
            if (CheckScope(meta, legacyScope).Rows[("TurnMetaAndVictoryState", "Turn")].Changed != 5)
                throw new InvalidOperationException("Legacy v12 scope check failed.");
            passed++;

            ExpectFail(() => CheckScope(meta, null), "missing Campaign");
            string dupRaw = "{\"Mode\":\"--live\"," + File.ReadAllText(proofPath).Substring(1);
            File.WriteAllText(proofPath, dupRaw, new UTF8Encoding(false));
            ExpectFail(() => ValidateCheckedCsv(csvPath, release), "duplicate JSON key");
            var wrongMode = BaseMeta(sha); wrongMode["Mode"] = "--journey";
            ExpectFail(() => CheckScope(wrongMode, BaseScope()), "wrong mode with Campaign");

            int negOne = 0 - 1;
            var badScopes = new (string Key, JsonNode? Val)[]
            {
                ("Schema", JsonValue.Create(true)), ("LivingPerTurn", Arr(4, 2, 2)), ("LivingPerTurn", Arr(3, 3, 1)),
                ("LivingPerTurn", Arr(3, 3, 2, 0)), ("LivingPerTurn", new JsonArray(3, true, 4)),
                ("NumberOfMajorEmpires", JsonValue.Create(2)), ("AssignedPlayers", JsonValue.Create(4)),
                ("AllMajorSeatsSelected", JsonValue.Create(true)), ("TurnsPlayed", JsonValue.Create(4)),
                ("LastTurn", JsonValue.Create(4)), ("AdjacentSeatTurns", JsonValue.Create(4)),
                ("AdjacentSeatTurns", JsonValue.Create(6)), ("ObservedUntilTurn", JsonValue.Create(3)),
                ("EndFrame", JsonValue.Create(negOne)), ("FingerprintVersion", JsonValue.Create(11)),
                ("Boundary", JsonValue.Create("InferredWinner")), ("ManualControlWitness", JsonValue.Create("LegacyNoHookEvidence")),
                ("Continuations", JsonValue.Create(negOne)), ("ArchiveSha256", JsonValue.Create(new string('0', 64)))
            };
            foreach (var (k, v) in badScopes)
            {
                var sc = BaseScope(); sc[k] = v?.DeepClone();
                ExpectFail(() => CheckScope(meta, sc), $"bad scope {k}");
            }
            foreach (var (pairs, chg, emp, alive) in new[] { (6, 5, 0, 8), (5, 4, 0, 8), (5, 5, 1, 8), (5, 5, 0, 7) })
            {
                string badSha = WriteCsv(pairs, chg, emp, alive);
                var m2 = BaseMeta(badSha);
                ExpectFail(() => CheckScope(m2, BaseScope()), $"bad csv counts {pairs},{chg},{emp},{alive}");
            }
            var prior = CheckScope(BaseMeta(WriteCsv(archived: true)), BaseScope());
            if (prior.Rows[("TurnMetaAndVictoryState", "Turn")] != (8, 5, 5)) throw new InvalidOperationException("Archived counters changed.");
            passed++;
            ExpectFail(() => CheckScope(BaseMeta(WriteCsv(archived: true, wrongLanguage: true)), BaseScope()), "mixed campaign labels");
            Console.WriteLine($"VerifyPlayerCampaignPort scope gate self-test passed {passed} checks.");
        }
        finally { try { Directory.Delete(temp, recursive: true); } catch (Exception ex) { Console.Error.WriteLine("Cleanup warning: " + ex.Message); } }
    }

    private static void RunCampaignTrials(string root, string toolDll, string release, int version)
    {
        var stamp = JsonNode.Parse(RunDotnetCapture(root, new[] { toolDll, root, "--build-id" }))!.AsObject();
        int passed = 0, rejected = 0;

        void RunCase(string title, Action<string>? modify = null, string? terminal = null, string resumeMode = "none", bool blockedOutput = false)
        {
            string work = Path.Combine(Path.GetTempPath(), "arena-pc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string run = Path.Combine(work, "fixture");
                BuildFixture(run, stamp, release, version, terminal, resumeMode);
                modify?.Invoke(run);
                string dest = blockedOutput ? Path.Combine(run, "match_manifest.json") : Path.Combine(work, "fields.csv");
                byte[]? orig = File.Exists(dest) ? File.ReadAllBytes(dest) : null;
                string proof = dest + ".evidence.json";
                var (code, stdout, stderr) = RunDotnetFull(root, new[] { toolDll, root, dest, "--player-campaign", run });
                if (stdout.Contains("PRIVATE_TEST_SENTINEL", StringComparison.Ordinal) || stderr.Contains("PRIVATE_TEST_SENTINEL", StringComparison.Ordinal))
                    throw new InvalidOperationException("Private content in diagnostics.");
                if (modify != null || blockedOutput)
                {
                    bool same = orig == null ? !File.Exists(dest) : File.Exists(dest) && File.ReadAllBytes(dest).SequenceEqual(orig);
                    if (code != 4 || !same || File.Exists(proof))
                        throw new InvalidOperationException($"Expected exit 4 for {title}, got {code}.");
                    rejected++;
                    return;
                }
                if (code != 0) throw new InvalidOperationException($"Failed {title} ({code}): {stderr}");
                if (File.ReadAllText(dest, Encoding.UTF8).Contains("PRIVATE_TEST_SENTINEL", StringComparison.Ordinal) ||
                    File.ReadAllText(proof, Encoding.UTF8).Contains("PRIVATE_TEST_SENTINEL", StringComparison.Ordinal))
                    throw new InvalidOperationException("Private text appeared in report.");
                var (info, rows) = ValidateCheckedCsv(dest, release);
                var sum = info["Campaign"]!.AsObject();
                bool ok = GetInt(info, "Frames") == 8 && sum["LivingPerTurn"]!.AsArray().Select(AsStrictInt).SequenceEqual(new[] { 3, 3, 2 }) &&
                    GetInt(sum, "AssignedPlayers") == 3 && !AsStrictBool(sum["AllMajorSeatsSelected"]) &&
                    GetInt(sum, "AdjacentSeatTurns") == 5 &&
                    AsStrictStr(sum, "Boundary") == (terminal != null ? "NativeScoreboard" : "HeldAtStop") &&
                    GetInt(sum, "Continuations") == (resumeMode != "none" ? 1 : 0) &&
                    rows[("ArmyCompleteState", "HealthRatio")] == (8, 5, 5);
                if (!ok) throw new InvalidOperationException(title + ": wrong scope or temporal count.");
                passed++;
            }
            finally { try { Directory.Delete(work, recursive: true); } catch (Exception ex) { Console.Error.WriteLine("Cleanup warning: " + ex.Message); } }
        }

        RunCase("held");
        RunCase("same-build continuation", resumeMode: "same");
        foreach (string end in new[] { "last", "next", "marker" }) RunCase("official " + end, terminal: end);
        RunCase("output collision", blockedOutput: true);

        void MutateFrame(string run, string[] path, JsonNode? val)
        {
            string p = OpeningPath(run, 2, 0);
            var payload = JsonNode.Parse(DecompressGzip(File.ReadAllBytes(p)))!.AsObject();
            SetPath(payload, path, val?.DeepClone());
            byte[] raw = Encoding.UTF8.GetBytes(payload.ToJsonString());
            File.WriteAllBytes(p, CompressGzip(raw));
            MutateJson(AuthorityPath(run, 2), o => SetPath(o, new[] { "ArchiveSeatSha256", "0", "Sha256" }, JsonValue.Create(DigestUpper(raw))));
        }

        var frameBad = new (string[] Path, JsonNode? Val)[] { (new[] { "Meta", "EmpireIndex" }, 3), (new[] { "Meta", "Turn" }, 1), (new[] { "Meta", "SandboxFrame" }, 19), (new[] { "Meta", "GameId" }, "other"), (new[] { "Meta", "LoadId" }, "reloaded"), (new[] { "Meta", "BridgeVersion" }, "0.6.18"), (new[] { "Meta", "WorldSeed" }, 0), (new[] { "Meta", "IsAlive" }, false), (new[] { "Meta", "EmpireGuid" }, 999), (new[] { "Meta", "CapturedAtUtc" }, "2026-01-01T01:00:05Z"), (new[] { "Meta", "WorldWidth" }, 21), (new[] { "Meta", "EndGame", "RankedEmpires" }, new JsonArray(new JsonObject())), (new[] { "Meta", "GlobalEndGameStatus" }, "EndGame"), (new[] { "Economy", "Resources", "0", "HaveGodAccess" }, true), (new[] { "UnavailableSections" }, new JsonArray("hidden")), (new[] { "Map", "HexTilesIncluded" }, false), (new[] { "MemoryScratchpad", "EmpireIndex" }, 1), (new[] { "Diplomacy", "GrievanceViewerEmpireIndex" }, 2), (new[] { "IncomingTelegrams" }, new JsonArray(new JsonObject())), (new[] { "LateWarTelemetry", "ViewerEmpireIndex" }, 3), (new[] { "LateSocietyEconomy", "ViewerEmpireIndex" }, 3), (new[] { "AllTelegrams" }, new JsonArray()), (new[] { "GodView" }, new JsonObject()) };
        foreach (var (p, v) in frameBad) RunCase("unsafe frame " + string.Join(".", p), r => MutateFrame(r, p, v));
        JsonObject ValidTg() => Obj(("TelegramId", 5), ("Turn", 2), ("SenderEmpireIndex", 1), ("RecipientEmpireIndex", 0), ("IsPublicBroadcast", false), ("MailboxEmpireIndex", 0), ("MailboxLoadId", "fixture-load"), ("Message", "ok"));
        var badTgs = new (string Label, JsonArray Rows)[] { ("foreign mailbox seat", new(With(ValidTg(), "MailboxEmpireIndex", 1))), ("wrong mailbox load", new(With(ValidTg(), "MailboxLoadId", "other-load"))), ("non-increasing telegram id", new(ValidTg(), ValidTg())), ("future telegram turn", new(With(ValidTg(), "Turn", 3))), ("third-party private telegram", new(With(With(ValidTg(), "SenderEmpireIndex", 1), "RecipientEmpireIndex", 2))), ("broadcast non-negative recipient", new(With(With(ValidTg(), "IsPublicBroadcast", true), "RecipientEmpireIndex", 0))) };
        foreach (var (lbl, rows) in badTgs) RunCase("invalid tg " + lbl, r => MutateFrame(r, new[] { "IncomingTelegrams" }, rows));
        var ctrlBad = new (string[] Path, JsonNode? Val)[] { (new[] { "Turn" }, 1), (new[] { "BarrierEnabled" }, false), (new[] { "BarrierFrame" }, 11), (new[] { "RequireModelDecisions" }, false), (new[] { "Modules", "Simulation" }, new string('f', 32)), (new[] { "Modules", "Contracts" }, new string('e', 32)), (new[] { "Modules", "Bridge" }, new string('a', 32)), (new[] { "Control", "0", "IsAlive" }, false), (new[] { "Control", "0", "IsEngineReady" }, true), (new[] { "Control", "0", "IsLlmControlled" }, false), (new[] { "Control", "1", "EmpireIndex" }, 0), (new[] { "Config", "LlmControlledEmpireIndices" }, Arr(0, 1, 1)), (new[] { "Config", "SuppressNativeAiBrainOnLlmEmpires" }, false), (new[] { "Config", "AutoDelegateActiveBattlesOnEndTurn" }, true), (new[] { "ArchiveSeatSha256", "0", "Seat" }, 1), (new[] { "ArchiveSeatSha256", "0", "Sha256" }, new string('D', 64)), (new[] { "RunId" }, "alt") };
        foreach (var (p, v) in ctrlBad) RunCase("unbound ctrl " + string.Join(".", p), r => MutateJson(AuthorityPath(r, 2), o => SetPath(o, p, v?.DeepClone())));
        if (version >= 13) RunCase("manual hook", r => MutateJson(AuthorityPath(r, 2), o => SetPath(o, new[] { "ManualBattleWait", "HookBound" }, false)));
        var refBad = new (string[] Path, JsonNode? Val)[] { (new[] { "Build", "ManualsSha256" }, new string('b', 64)), (new[] { "Build", "Host" }, new string('e', 32)), (new[] { "Build", "Client" }, new string('a', 32)), (new[] { "Verified" }, false), (new[] { "FingerprintVersion" }, version + 1), (new[] { "Players" }, Arr(0, 0, 1)) };
        foreach (var (p, v) in refBad) RunCase("ref " + string.Join(".", p), r => MutateJson(Path.Combine(r, "scenario_reference.json"), o => SetPath(o, p, v?.DeepClone())));
        RunCase("seat override", r => MutateJson(Path.Combine(r, "match_manifest.json"), o => SetPath(o, new[] { "RedactedConfig", "PlayerSeats" }, Arr(0, 1, 3))));
        RunCase("opening mismatch", r => MutateJson(BoundaryPath(r, 1), o => SetPath(o, new[] { "ArchiveSeatSha256", "0" }, new string('e', 64))));
        RunCase("result held", r => MutateJson(BoundaryPath(r, 4), o => SetPath(o, new[] { "AllSeatsHeld" }, false)));
        RunCase("mixed game", r => MutateJson(BoundaryPath(r, 4), o => SetPath(o, new[] { "GameId" }, "other")));

        if (version >= 13)
        {
            RunCase("boundary", resumeMode: "boundary");
            RunCase("boundary wrong time", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => SetPath(o, new[] { "NextFrame" }, 17)), resumeMode: "boundary");
            RunCase("boundary mixed mode", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => o["Waves"] = 0), resumeMode: "boundary");
            RunCase("pause wrong build", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => SetPath(o, new[] { "Build", "Host" }, new string('e', 32))), resumeMode: "boundary");
            RunCase("pause digest", r => MutateJson(Path.Combine(r, "match_manifest.json"), o => SetPath(o, new[] { "BoundaryPauseSha256" }, new string('b', 64))), resumeMode: "boundary");
            RunCase("pause claim", r => File.Delete(Path.Combine(r, "operator_pauses", "before_0002.json.claimed")), resumeMode: "boundary");
            RunCase("pause wrong load", r => MutateJson(Path.Combine(r, "operator_pauses", "before_0002.json.claimed"), o => SetPath(o, new[] { "LoadId" }, "copy")), resumeMode: "boundary");
            RunCase("pause repeated", r => { string p = Path.Combine(r, "trial_continuations.jsonl"); byte[] b = File.ReadAllBytes(p); File.WriteAllBytes(p, b.Concat(b).ToArray()); }, resumeMode: "boundary");
            foreach (string j in new[] { "llm_calls", "action_audit", "tool_calls" })
                RunCase("prior " + j, r => { string p = Path.Combine(r, j + ".jsonl"); File.WriteAllText(p, File.ReadAllText(p).Replace("prior", "fake", StringComparison.Ordinal)); }, resumeMode: "boundary");
            RunCase("late prior", r => WriteLines(Path.Combine(r, "llm_calls.jsonl"), Obj(("Turn", 1), ("Part", "prior")), Obj(("Turn", 2)), Obj(("Turn", 1))), resumeMode: "boundary");
        }
        RunCase("repeat same resume", r => { var p = Path.Combine(r, "trial_continuations.jsonl"); File.AppendAllText(p, File.ReadAllText(p)); }, resumeMode: "same");
        RunCase("resume wrong load", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => o["LoadId"] = "wrong"), resumeMode: "same");
        RunCase("resume wrong mode", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => o["Mode"] = "unknown"), resumeMode: "same");
        RunCase("changed resume", r => MutateJson(Path.Combine(r, "trial_continuations.jsonl"), o => SetPath(o, new[] { "Build", "Host" }, new string('e', 32))), resumeMode: "same");

        void MutateMetric(string run, int idx, string[] path, JsonNode? val)
        {
            string p = Path.Combine(run, "turn_metrics.jsonl");
            var rows = File.ReadAllLines(p).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
            SetPath(rows[idx], path, val?.DeepClone());
            WriteLines(p, rows);
        }
        RunCase("no auto release", r => MutateMetric(r, 1, new[] { "RoundCapAutoFinalizedSessions" }, 1));
        RunCase("before release before barrier", r => MutateMetric(r, 1, new[] { "BeforeRelease", "Frame" }, 20));
        RunCase("before release after following", r => MutateMetric(r, 1, new[] { "BeforeRelease", "Frame" }, 27));
        RunCase("before release wrong turn", r => MutateMetric(r, 1, new[] { "BeforeRelease", "Turn" }, 3));
        RunCase("barrier after following", r => MutateJson(AuthorityPath(r, 2), o => SetPath(o, new[] { "BarrierFrame" }, 27)));
        RunCase("following before opening", r => MutateMetric(r, 1, new[] { "Following", "Frame" }, 19));
        RunCase("wrong transition", r => MutateMetric(r, 1, new[] { "Following", "Turn" }, 4));
        RunCase("unconfirmed same turn end", r => MutateMetric(r, 2, new[] { "Following", "Status" }, "NotEnded"), terminal: "last");
        RunCase("ended before later players", r => MutateMetric(r, 1, new[] { "Following", "Status" }, "EndGame"));
        RunCase("bad seat list", r => MutateMetric(r, 1, new[] { "Empires", "0", "EmpireIndex" }, 3));
        RunCase("fewer calls than seats", r => MutateMetric(r, 1, new[] { "LlmCallCount" }, 1));
        RunCase("same-turn recovery drift", r => MutateMetric(r, 1, new[] { "OpeningFrame" }, 21), resumeMode: "same");
        RunCase("incomplete marker", r => MutateMetric(r, 3, new[] { "LlmCallCount" }, 1), terminal: "marker");
        RunCase("manual drift", r => MutateJson(Path.Combine(r, "match_manifest.json"), o => SetPath(o, new[] { "RedactedConfig", "RequireManualBattles" }, false)));
        RunCase("wrong controller build", r => MutateJson(AuthorityPath(r, 2), o => o["Build"] = new JsonObject()));
        RunCase("partial file", r => File.WriteAllBytes(OpeningPath(r, 3, 0), Encoding.UTF8.GetBytes("truncated")));
        RunCase("missing living player", r => File.Delete(OpeningPath(r, 2, 0)));
        RunCase("missing controller", r => File.Delete(AuthorityPath(r, 2)));
        RunCase("extra controller", r => File.Copy(AuthorityPath(r, 2), AuthorityPath(r, 9)));
        RunCase("native seat", r => CopyDir(Path.GetDirectoryName(OpeningPath(r, 2, 0))!, Path.GetDirectoryName(OpeningPath(r, 2, 3))!));
        RunCase("eliminated seat", r => CopyDir(Path.GetDirectoryName(OpeningPath(r, 2, 2))!, Path.GetDirectoryName(OpeningPath(r, 3, 2))!));
        RunCase("missing middle metric", r => { string p = Path.Combine(r, "turn_metrics.jsonl"); var rows = File.ReadAllLines(p).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!.AsObject()).ToArray(); WriteLines(p, rows[0], rows[2]); });
        RunCase("duplicate JSON key", r => { string p = AuthorityPath(r, 2); byte[] b = File.ReadAllBytes(p); File.WriteAllBytes(p, Encoding.UTF8.GetBytes("{\"Turn\":2,").Concat(b.Skip(1)).ToArray()); });
        RunCase("false native result", r => WriteJson(Path.Combine(r, "game_result.json"), new JsonObject()));
        RunCase("wrong winner", r => MutateJson(Path.Combine(r, "game_result.json"), o => o["FirstPlaceEmpireIndex"] = 0), terminal: "last");
        foreach (var (p, v) in new (string[], JsonNode?)[] { (new[] { "FinalScoreboard", "RankedEmpireIndexes" }, Arr(0, 3, 2, 1)), (new[] { "FinalScoreboard", "FinalFamePerEmpireIndex", "2" }, 1.5), (new[] { "EndGameStatus" }, "LastTurn"), (new[] { "LoadId" }, "different"), (new[] { "SandboxFrame" }, 18) })
            RunCase("podium " + string.Join(".", p), r => MutateJson(Path.Combine(r, "native_scoreboard.json"), o => SetPath(o, p, v?.DeepClone())), terminal: "next");
        RunCase("missing scoreboard", r => File.Delete(Path.Combine(r, "native_scoreboard.json")), terminal: "marker");
        Console.WriteLine($"Synthetic campaign checks passed {passed} accepted fixtures and {rejected} rejected variants");
    }

    private static void BuildFixture(string run, JsonObject stamp, string release, int version, string? terminal, string resumeMode)
    {
        var modules = Obj(("Bridge", stamp["Bridge"]!.GetValue<string>()), ("Contracts", stamp["Contracts"]!.GetValue<string>()), ("Simulation", stamp["Simulation"]!.GetValue<string>()));
        var build = Obj(("Game", modules.DeepClone()), ("Contracts", stamp["Contracts"]!.GetValue<string>()), ("Host", stamp["Host"]!.GetValue<string>()), ("Client", stamp["Client"]!.GetValue<string>()), ("ManualsSha256", stamp["ManualsSha256"]!.GetValue<string>()));
        string gameId = "offline-test", loadId = "fixture-load", prep = new string('a', 32), fp = DigestUpper(Encoding.UTF8.GetBytes("fixture only"));
        int stop = terminal != null ? 8 : 4;
        var players = Arr(0, 1, 2);
        var manifest = Obj(("GameId", gameId), ("LastLoadId", loadId), ("RunId", "test"), ("Status", "Completed"), ("NumberOfMajorEmpires", 4),
            ("Build", build.DeepClone()), ("FirstRecordedTurn", 1), ("LastRecordedTurn", terminal == "marker" ? 4 : 3), ("TotalTurnsCompleted", 3), ("TotalLlmCalls", 8),
            ("ConfirmedGameEnd", terminal != null), ("GameResult", null), ("WorldWidth", 30), ("WorldHeight", 20), ("FinalStandings", new JsonArray()),
            ("RedactedConfig", Obj(("PlayerSeats", players.DeepClone()), ("EnableTacticalBattles", true), ("RequireManualBattles", true), ("RequireModelDecisions", true), ("MaxTurns", stop - 1))));
        WriteJson(Path.Combine(run, "scenario_reference.json"), Obj(("GameId", gameId), ("LoadId", loadId), ("Id", prep), ("Turn", 1), ("StopTurn", stop),
            ("SandboxFrame", 10), ("Fingerprint", fp), ("FingerprintVersion", version), ("Players", players.DeepClone()), ("RequireManualBattles", true), ("Build", build.DeepClone()), ("Verified", true)));
        var metrics = new List<JsonObject>(); JsonArray firstKeys = new(); JsonArray lastSeats = new();
        for (int t = 1; t <= 3; t++)
        {
            var seats = new JsonArray(Enumerable.Range(0, 4).Select(i => (JsonNode)Obj(("EmpireIndex", i), ("IsAlive", !(i == 2 && t == 3)))).ToArray());
            lastSeats = seats;
            var ctrls = new JsonArray(seats.Select(s => { int idx = AsStrictInt(s!["EmpireIndex"]); return (JsonNode)Obj(("EmpireIndex", idx), ("IsAlive", AsStrictBool(s["IsAlive"])), ("IsLlmControlled", idx < 3), ("IsEngineReady", false), ("HasSubmittedEndTurnForCurrentTurn", false), ("SuppressedAiBrainRunCount", 0), ("BlockedOrderEmpireReadyCount", 0)); }).ToArray());
            var keys = new JsonArray();
            for (int peer = 0; peer < 3; peer++)
            {
                if (!AsStrictBool(seats[peer]!["IsAlive"])) continue;
                var armies = new JsonArray(Obj(("ArmyGuid", 9), ("HealthRatio", t == 1 ? 0 : (t == 2 ? 1 : 0.5))), Obj(("ArmyGuid", 7), ("HealthRatio", 0.2)), Obj(("ArmyGuid", 0), ("HealthRatio", 0.7)));
                if (t == 2) { armies = new JsonArray(armies.Reverse().Select(n => n!.DeepClone()).ToArray()); armies.Add(Obj(("ArmyGuid", 7), ("HealthRatio", null))); }
                var meta = Obj(("GameId", gameId), ("LoadId", loadId), ("BridgeVersion", release), ("Turn", t), ("SandboxFrame", 10 * t), ("NumberOfMajorEmpires", 4), ("EmpireIndex", peer), ("EmpireGuid", 100 + peer), ("WorldWidth", 30), ("WorldHeight", 20), ("WorldSeed", null), ("CapturedAtUtc", $"2026-01-01T01:00:0{t}Z"), ("IsAlive", true), ("IsReady", false), ("GlobalEndGameStatus", "NotEnded"), ("SandboxStateName", "SandboxState_TurnMain"), ("EndGame", Obj(("EndGameStatus", "NotEnded"), ("FinalRankingsAvailable", false), ("RankedEmpires", new JsonArray()), ("FinalRankedEmpireIndexes", new JsonArray()))));
                var payload = Obj(("RenameChoices", new JsonArray()), ("Meta", meta), ("EraAndCulture", new JsonObject()), ("Economy", Obj(("Resources", new JsonArray(Obj(("HaveGodAccess", false)))))), ("Settlements", new JsonArray()), ("Technology", new JsonObject()), ("CultureAndCivics", new JsonObject()), ("Religion", new JsonObject()), ("Map", Obj(("HexTilesIncluded", true))), ("Military", Obj(("OwnArmies", armies))), ("Diplomacy", Obj(("GrievanceViewerEmpireIndex", peer))), ("WondersAndProjects", new JsonObject()), ("EventsAndNotifications", new JsonObject()), ("LateWarTelemetry", Obj(("ViewerEmpireIndex", peer))), ("LateSocietyEconomy", Obj(("ViewerEmpireIndex", peer))), ("IncomingTelegrams", new JsonArray()), ("MemoryScratchpad", Obj(("EmpireIndex", peer), ("UpdatedTurn", t), ("StrategicGoals", "PRIVATE_TEST_SENTINEL"))), ("UnavailableSections", new JsonArray()), ("ExtractionDurationMs", 0), ("DiagnosticsWarnings", new JsonArray()));
                byte[] raw = Encoding.UTF8.GetBytes(payload.ToJsonString());
                string h = DigestUpper(raw); keys.Add(Obj(("Seat", peer), ("Sha256", h))); if (t == 1) firstKeys.Add(h);
                string op = OpeningPath(run, t, peer); Directory.CreateDirectory(Path.GetDirectoryName(op)!); File.WriteAllBytes(op, CompressGzip(raw));
            }
            if (t == 1) firstKeys.Add(DigestUpper(Encoding.UTF8.GetBytes("native opening")));
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(OpeningPath(run, t, 0)))!, "god_view_summary.json.gz"), Encoding.UTF8.GetBytes("not a player"));
            var proof = Obj(("GameId", gameId), ("LoadId", loadId), ("Schema", 1), ("PluginVersion", release), ("NumberOfMajorEmpires", 4), ("Modules", modules.DeepClone()), ("Build", build.DeepClone()), ("RunId", "test"), ("Mode", "IndependentPlayerOpening"), ("Turn", t), ("PreparationId", prep), ("SandboxFrame", 10 * t), ("BarrierFrame", 10 * t + 1), ("BarrierEnabled", true), ("RequireModelDecisions", true), ("Config", Obj(("Enabled", true), ("LlmControlledEmpireIndices", players.DeepClone()), ("HoldTurnUntilLlmReady", true), ("SuppressNativeAiBrainOnLlmEmpires", true), ("RequireManualBattles", true), ("EnableTacticalBattles", true), ("AutoDelegateActiveBattlesOnEndTurn", false))), ("Control", ctrls), ("ArchiveSeatSha256", keys));
            if (version >= 13) proof["ManualBattleWait"] = Obj(("Enabled", true), ("HookBound", true));
            WriteJson(AuthorityPath(run, t), proof);
            bool done = (terminal == "next" || terminal == "last") && t == 3;
            metrics.Add(Obj(("Turn", t), ("OpeningFrame", 10 * t), ("Played", true), ("Empires", seats.DeepClone()), ("BeforeRelease", Obj(("Turn", t), ("Frame", 10 * t + 3), ("Status", "NotEnded"), ("Empires", seats.DeepClone()))), ("Following", Obj(("Turn", terminal == "last" && t == 3 ? t : t + 1), ("Frame", 10 * t + 6), ("Status", done ? "EndGame" : "NotEnded"), ("Empires", seats.DeepClone()))), ("LlmCallCount", keys.Count), ("RoundCapAutoFinalizedSessions", 0), ("RoundCapAutoFinalizedEmpires", new JsonArray()), ("EndGameStatus", "NotEnded")));
        }
        if (resumeMode == "same") { metrics[1]["LlmCallCount"] = 1; WriteLines(Path.Combine(run, "trial_continuations.jsonl"), Obj(("Turn", 2), ("Build", build.DeepClone()), ("GameId", gameId), ("LoadId", loadId), ("OriginalOpeningFrame", 20), ("ResumeFrame", 22), ("ClosingPending", new JsonArray()), ("ReviewPending", new JsonArray()), ("TacticalContinuationSeats", new JsonArray()), ("Waves", 1), ("Pending", Arr(1)), ("TacticalPending", new JsonArray()), ("DraftPending", new JsonArray()), ("Time", "2026-01-01T01:00:06Z"))); }
        if (terminal == "marker") metrics.Add(Obj(("Turn", 4), ("OpeningFrame", 37), ("Played", false), ("BeforeRelease", null), ("Following", null), ("EndGameStatus", "EndGame"), ("LlmCallCount", 0), ("Empires", lastSeats.DeepClone())));
        WriteLines(Path.Combine(run, "turn_metrics.jsonl"), metrics.ToArray());
        var note = Obj(("GameId", gameId), ("LoadId", loadId), ("Schema", 1), ("PluginVersion", release), ("NumberOfMajorEmpires", 4), ("Modules", modules.DeepClone()), ("Mode", "PlayerOpening"), ("Turn", 1), ("SandboxFrame", 10), ("PreparationId", prep), ("StartTurn", 1), ("StopTurn", stop), ("OpeningDigest", fp), ("ObservedDigest", fp), ("FingerprintVersion", version), ("ArchiveSeatSha256", firstKeys), ("Build", build.DeepClone()), ("CurrentSandboxState", "SandboxState_TurnMain"), ("AllSeatsHeld", true));
        WriteJson(BoundaryPath(run, 1), note);
        if (terminal == null) { var n2 = note.DeepClone().AsObject(); n2["Mode"] = "PlayerResult"; n2["Turn"] = 4; n2["SandboxFrame"] = 40; n2["ObservedDigest"] = DigestUpper(Encoding.UTF8.GetBytes("held")); n2["ArchiveSeatSha256"] = new JsonArray(Enumerable.Range(0, 4).Select(i => (JsonNode)JsonValue.Create(DigestUpper(new[] { (byte)i }))!).ToArray()); WriteJson(BoundaryPath(run, 4), n2); }
        else { int turn = terminal == "last" ? 3 : 4; int[] order = { 3, 2, 0, 1 }; double[] scores = { 1.5, 0.5, 1.499, 1.5 }; var board = Obj(("DefinitionName", "Test"), ("TriggeredConditionType", "Test"), ("EndGameStatus", "EndGame"), ("RankedEmpireIndexes", Arr(order)), ("FinalFamePerEmpireIndex", new JsonArray(scores.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()))); var result = Obj(("GameId", gameId), ("LoadId", loadId), ("DefinitionName", "Test"), ("TriggeredConditionType", "Test"), ("Turn", turn), ("SandboxFrame", 38), ("FirstPlaceEmpireIndex", 3), ("Standings", new JsonArray(order.Select((e, k) => (JsonNode)Obj(("Rank", k + 1), ("EmpireIndex", e), ("FinalFame", scores[e]))).ToArray()))); manifest["GameResult"] = result.DeepClone(); manifest["FinalStandings"] = new JsonArray(order.Select((e, k) => (JsonNode)Obj(("EmpireIndex", e), ("FameRank", k + 1), ("FameExact", scores[e]))).ToArray()); WriteJson(Path.Combine(run, "native_scoreboard.json"), Obj(("GameId", gameId), ("LoadId", loadId), ("Schema", 1), ("PluginVersion", release), ("NumberOfMajorEmpires", 4), ("Modules", modules.DeepClone()), ("Mode", "NativeScoreboard"), ("RunId", "test"), ("Turn", turn), ("SandboxFrame", 38), ("EndGameStatus", "EndGame"), ("CurrentSandboxState", "SandboxState_GameOver"), ("FinalScoreboard", board))); WriteJson(Path.Combine(run, "game_result.json"), result); }
        if (resumeMode == "boundary")
        {
            foreach (string j in new[] { "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl" }) WriteLines(Path.Combine(run, j), Obj(("Turn", 1), ("Part", "prior")), Obj(("Turn", 2), ("Part", "new")));
            var claim = Obj(("GameId", gameId), ("LoadId", loadId), ("RunId", "test"), ("PreparationId", prep), ("NextTurn", 2), ("NextFrame", 16));
            var hashes = new JsonObject();
            foreach (string rel in new[] { "scenario_reference.json", "turn_metrics.jsonl", "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl", "operator_control/turn_0001.json" })
            {
                byte[] b = File.ReadAllBytes(Path.Combine(run, rel.Replace('/', Path.DirectorySeparatorChar)));
                int nl = Array.IndexOf(b, (byte)'\n'); byte[] first = nl >= 0 ? b.Take(nl + 1).ToArray() : b;
                hashes[rel] = DigestUpper(first);
            }
            var pause = claim.DeepClone().AsObject(); pause["Memories"] = new JsonArray(Enumerable.Range(0, 3).Select(i => (JsonNode)Obj(("Seat", i), ("Proposals", new JsonArray()), ("Rejections", new JsonArray()))).ToArray()); pause["Journals"] = hashes;
            string wp = Path.Combine(run, "operator_pauses", "before_0002.json"); WriteJson(wp, pause); string pSha = DigestUpper(File.ReadAllBytes(wp));
            manifest["BoundaryPauseSha256"] = pSha; WriteJson(wp + ".claimed", claim);
            WriteLines(Path.Combine(run, "trial_continuations.jsonl"), Obj(("Turn", 2), ("Mode", "BetweenTurns"), ("NextFrame", 16), ("Time", "2026-01-01T01:00:06Z"), ("Build", build.DeepClone()), ("PauseSha256", pSha)));
        }
        WriteJson(Path.Combine(run, "match_manifest.json"), manifest);
    }

    internal static (JsonObject Info, Dictionary<(string, string), (int Nn, int Pairs, int Changed)> Rows) ValidateCheckedCsv(string csvPath, string expectedRelease)
    {
        byte[] proofBytes = File.ReadAllBytes(csvPath + ".evidence.json");
        AssertNoDuplicateKeys(proofBytes);
        var receipt = JsonNode.Parse(Encoding.UTF8.GetString(proofBytes).TrimStart('\uFEFF'))!.AsObject();
        string mode = AsStrictStr(receipt, "Mode");
        if (GetInt(receipt, "Schema") != 1 || !ModeLabels.TryGetValue(mode, out string? modeLabel))
            throw new InvalidDataException("Uncertified sample mode.");
        if (AsStrictStr(receipt, "Version") != expectedRelease) throw new InvalidDataException("Unsupported release.");
        var build = receipt["Build"] as JsonObject ?? throw new InvalidDataException("Invalid module identity.");
        if (build.Count != IdKeys.Length || !IdKeys.All(k => IsHexNonZero(build.TryGetPropertyValue(k, out var bv) && bv is JsonValue bjv && bjv.GetValueKind() == JsonValueKind.String ? bjv.GetValue<string>() : null, k == "ManualsSha256" ? 64 : 32)))
            throw new InvalidDataException("Invalid module identity.");
        byte[] rawCsv = File.ReadAllBytes(csvPath);
        if (!string.Equals(DigestUpper(rawCsv), AsStrictStr(receipt, "Sha256"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("CSV has changed since collection.");
        int n = GetInt(receipt, "Frames");
        var keys = receipt["FrameKeys"] as JsonArray ?? throw new InvalidDataException("Inconsistent frame identities.");
        var keyStrs = keys.Select(k => k is JsonValue kv && kv.GetValueKind() == JsonValueKind.String ? kv.GetValue<string>() : throw new InvalidDataException("Inconsistent frame identities.")).ToArray();
        if (n < 2 || keyStrs.Length != n || !keyStrs.All(k => IsHexNonZero(k, 64)) || keyStrs.Select(k => k.ToLowerInvariant()).Distinct().Count() != n)
            throw new InvalidDataException("Inconsistent frame identities.");
        JsonObject? camp = ValidateCampaignScope(receipt, n);
        string csvText = DecodeStrictCsvText(rawCsv);
        var csv = VerifyRecordingPort.ParseCsvRows(csvText);
        if (csv.Count < 2) throw new InvalidDataException("Empty CSV.");
        if (AuditReportLabels.NormalizeColumns(csv[0])) modeLabel = AuditReportLabels.LegacyMode(mode);
        var idx = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int c = 0; c < csv[0].Length; c++)
            if (!idx.TryAdd(csv[0][c], c)) throw new InvalidDataException("Duplicate CSV header.");
        var rows = new Dictionary<(string, string), (int, int, int)>();
        for (int i = 1; i < csv.Count; i++)
        {
            var r = csv[i];
            if (r.Length == 1 && r[0].Length == 0) throw new InvalidDataException("Blank CSV row.");
            string m = r[idx["Model"]], f = r[idx["Field"]];
            if (m.Length == 0 || f.Length == 0 || rows.ContainsKey((m, f))) throw new InvalidDataException("Empty or repeated field identity.");
            int seen = int.Parse(r[idx["SeenFrames"]]), nn = int.Parse(r[idx["NonNullFramesIncludingZeroAndFalse"]]), nz = int.Parse(r[idx["NonNullNonzeroFrames"]]);
            int tot = int.Parse(r[idx["SampleFrames"]]), pairs = int.Parse(r[idx["ComparableAdjacentSeatObjectPairs"]]), chg = int.Parse(r[idx["Changes"]]);
            if (r[idx["SampleSource"]] != modeLabel || tot != n || nz < 0 || nz > nn || nn > seen || seen > n || chg < 0 || chg > pairs || (nn == 0 && pairs != 0) ||
                ((mode != "--live" && mode != "--journey" && mode != "--player-trial" && mode != CampaignMode) && pairs != 0) ||
                (camp != null && pairs != 0 && (GetInt(camp, "AdjacentSeatTurns") <= 0 || nn < 2)))
                throw new InvalidDataException("Inconsistent evidence counters.");
            rows[(m, f)] = (nn, pairs, chg);
        }
        if (camp != null)
        {
            int p = GetInt(camp, "AdjacentSeatTurns");
            bool MatchRow(string f, (int, int, int) exp) => rows.TryGetValue(("TurnMetaAndVictoryState", f), out var got) && got == exp;
            if (!MatchRow("Turn", (n, p, p)) || !MatchRow("EmpireIndex", (n, p, 0)) || !MatchRow("IsAlive", (n, p, 0)))
                throw new InvalidDataException("Opening counts do not match player or adjacent turn evidence.");
        }
        if (GetInt(receipt, "Fields") != rows.Count || rows.Count == 0) throw new InvalidDataException("Incomplete audit.");
        return (receipt, rows);
    }

    private static JsonObject? ValidateCampaignScope(JsonObject receipt, int n)
    {
        if (receipt["Mode"]?.GetValue<string>() != CampaignMode)
        {
            if (receipt.ContainsKey("Campaign")) throw new InvalidDataException("Unexpected campaign evidence.");
            return null;
        }
        if (receipt["Campaign"] is not JsonObject r || GetInt(r, "Schema") != 1) throw new InvalidDataException("Missing campaign scope.");
        string b = r["Boundary"]?.GetValue<string>() ?? "";
        if ((b != "HeldAtStop" && b != "NativeScoreboard") || !IsHexNonZero(r["ArchiveSha256"]?.GetValue<string>(), 64))
            throw new InvalidDataException("Invalid campaign boundary or archive hash.");
        int fpv = GetInt(r, "FingerprintVersion"), first = GetInt(r, "FirstTurn"), last = GetInt(r, "LastTurn"), turns = GetInt(r, "TurnsPlayed");
        int obs = GetInt(r, "ObservedUntilTurn"), endFrame = GetInt(r, "EndFrame"), seats = GetInt(r, "NumberOfMajorEmpires");
        int players = GetInt(r, "AssignedPlayers"), adj = GetInt(r, "AdjacentSeatTurns"), cont = GetInt(r, "Continuations");
        bool allSel = r["AllMajorSeatsSelected"] is JsonValue av && av.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? av.GetValueKind() == JsonValueKind.True : throw new InvalidDataException("AllMajorSeatsSelected must be boolean.");
        string wit = r["ManualControlWitness"]?.GetValue<string>() ?? "";
        var sizesArr = r["LivingPerTurn"] as JsonArray ?? throw new InvalidDataException("Missing LivingPerTurn.");
        int[] sizes = sizesArr.Select(x => AsStrictInt(x)).ToArray();
        int obsDelta = obs - last;
        bool obsOk = b == "HeldAtStop" ? obsDelta == 1 : (obsDelta == 0 || obsDelta == 1);
        string reqWit = fpv >= 13 ? "HookBound" : "LegacyNoHookEvidence";
        if (seats < 2 || seats > 10 || players < 1 || players > seats || allSel != (players == seats) || first < 0 || turns < 1 ||
            last != first + turns - 1 || !obsOk || endFrame < 0 || fpv < 12 || cont < 0 || (wit != "NotRequested" && wit != reqWit) ||
            sizes.Length != turns || sizes.Any(x => x < 1 || x > players) || sizes[0] != players || sizes.Sum() != n)
            throw new InvalidDataException("Incomplete or contradictory campaign.");
        int lo = 0, hi = 0;
        for (int i = 0; i < sizes.Length - 1; i++) { lo += Math.Max(0, sizes[i] + sizes[i + 1] - players); hi += Math.Min(sizes[i], sizes[i + 1]); }
        if (adj < lo || adj > hi) throw new InvalidDataException("Invalid adjacent seat count.");
        return r;
    }

    private static void AssertNoDuplicateKeys(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? utf8.AsSpan(3) : utf8.AsSpan());
        var stack = new Stack<HashSet<string>?>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) stack.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.StartArray) stack.Push(null);
            else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray) stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName && stack.Peek() is { } keys && !keys.Add(reader.GetString()!))
                throw new InvalidDataException("Duplicate key in evidence receipt.");
        }
    }

    private static string DecodeStrictCsvText(byte[] rawCsv)
    {
        var body = rawCsv.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? rawCsv.AsSpan(3) : rawCsv.AsSpan();
        if (body.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) throw new InvalidDataException("Duplicate UTF-8 BOM in CSV.");
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(body); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid UTF-8 in CSV: " + ex.Message); }
    }
    private static string AsStrictStr(JsonObject o, string key) => o.TryGetPropertyValue(key, out var n) && n is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : throw new InvalidDataException("Non-string field: " + key);
    private static int GetInt(JsonObject o, string key) => o.TryGetPropertyValue(key, out var n) ? AsStrictInt(n) : throw new InvalidDataException("Missing int: " + key);
    private static int AsStrictInt(JsonNode? n) => n is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number && jv.TryGetValue<int>(out int v) ? v : throw new InvalidDataException("Non-integer field.");
    private static bool AsStrictBool(JsonNode? n) => n is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? jv.GetValueKind() == JsonValueKind.True : throw new InvalidDataException("Non-boolean field.");
    private static bool IsHexNonZero(string? s, int len) => s != null && s.Length == len && s.All(c => Uri.IsHexDigit(c)) && s.Any(c => c != '0');
    private static string DigestUpper(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private static string OpeningPath(string run, int turn, int seat) => Path.Combine(run, "turns", $"turn_{turn:D4}", $"empire_{seat}", "human_view.json.gz");
    private static string AuthorityPath(string run, int turn) => Path.Combine(run, "operator_control", $"turn_{turn:D4}.json");
    private static string BoundaryPath(string run, int turn) => Path.Combine(run, "scenario", "turns", $"turn_{turn:D4}", "observation.json");
    private static JsonObject Obj(params (string K, object? V)[] pairs) { var o = new JsonObject(); foreach (var (k, v) in pairs) o[k] = ToNode(v); return o; }
    private static JsonObject With(JsonObject src, string k, object? v) { var c = src.DeepClone().AsObject(); c[k] = ToNode(v); return c; }
    private static JsonArray Arr(params int[] vals) => new(vals.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
    private static JsonNode? ToNode(object? v) => v switch { null => null, JsonNode n => n, string s => JsonValue.Create(s), bool b => JsonValue.Create(b), int i => JsonValue.Create(i), double d => JsonValue.Create(d), _ => throw new InvalidDataException("Unsupported node type.") };
    private static void SetPath(JsonNode root, string[] path, JsonNode? val) { JsonNode cur = root; for (int i = 0; i < path.Length - 1; i++) cur = cur is JsonArray a ? a[int.Parse(path[i])]! : cur[path[i]]!; string last = path[^1]; if (cur is JsonArray ta) ta[int.Parse(last)] = val; else cur[last] = val; }
    private static void WriteJson(string path, JsonNode node) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, node.ToJsonString(), new UTF8Encoding(false)); }
    private static void WriteLines(string path, params JsonObject[] rows) => File.WriteAllText(path, string.Concat(rows.Select(r => r.ToJsonString() + "\n")), new UTF8Encoding(false));
    private static void MutateJson(string path, Action<JsonObject> edit) { var o = JsonNode.Parse(File.ReadAllText(path))!.AsObject(); edit(o); WriteJson(path, o); }
    private static byte[] CompressGzip(byte[] raw) { using var ms = new MemoryStream(); using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) gz.Write(raw, 0, raw.Length); return ms.ToArray(); }
    private static string DecompressGzip(byte[] data) { using var ms = new MemoryStream(data); using var gz = new GZipStream(ms, CompressionMode.Decompress); using var sr = new StreamReader(gz, Encoding.UTF8); return sr.ReadToEnd(); }
    private static void CopyDir(string src, string dst) { Directory.CreateDirectory(dst); foreach (string f in Directory.EnumerateFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true); foreach (string d in Directory.EnumerateDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d))); }
    private static string RunDotnetCapture(string cwd, string[] args) { var (c, o, e) = RunDotnetFull(cwd, args); if (c != 0) throw new InvalidOperationException($"dotnet exited {c}: {e}"); return o; }
    private static (int Code, string Stdout, string Stderr) RunDotnetFull(string cwd, string[] args)
    {
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = cwd, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        proc.StandardInput.Close(); var oTask = proc.StandardOutput.ReadToEndAsync(); var eTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120000)) { proc.Kill(entireProcessTree: true); throw new InvalidOperationException("dotnet timed out."); }
        return (proc.ExitCode, oTask.GetAwaiter().GetResult(), eTask.GetAwaiter().GetResult());
    }
}
