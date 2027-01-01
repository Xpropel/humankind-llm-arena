using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 Block III PlayerDataAudit C# port verification tests (4 standalone verifier ports):
/// - VerifyPlayerCampaignPort.cs (verify_player_campaign.py + test_player_campaign.py)
/// - VerifyPreviewTargetPort.cs (verify_preview_target.py)
/// - VerifyRecordingPort.cs (verify_recording.py)
/// - VerifyTelegramContactPort.cs (verify_telegram_contact.py)
/// Note: HumankindArena.Orchestrator does not reference PlayerDataAudit; ports expose
/// public static int RunSelfTest(string repoRoot) for Program.cs wiring in the next wave.
/// </summary>
public static class SR10MilAirOpsTests
{
    private static readonly string[] PortFiles =
    {
        "tools/PlayerDataAudit/VerifyPlayerCampaignPort.cs",
        "tools/PlayerDataAudit/VerifyPreviewTargetPort.cs",
        "tools/PlayerDataAudit/VerifyRecordingPort.cs",
        "tools/PlayerDataAudit/VerifyTelegramContactPort.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR10-MAO-1: Four PlayerDataAudit C# verifier ports obey <=500L, pure LF, zero BOM, balanced delimiters, strict hygiene, and RunSelfTest contract", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in PortFiles)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= 500, $"{rel} has {lines} lines (>500).");
                string code = StripCSharp(raw);
                Assert(CountDelta(code, '{', '}') == 0 && CountDelta(code, '(', ')') == 0 && CountDelta(code, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(code, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(code, @"\.GetValueOrDefault\s*\(") &&
                       !Regex.IsMatch(code, @"=\s*-1\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal),
                    rel + " violates strict hygiene gate.");
                Assert(raw.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                    rel + " must expose public static int RunSelfTest(string repoRoot).");
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                    rel + " must never reference LocalEmpire.");
            }

            // Test file self-hygiene (<=1000L, LF, zero BOM, balanced)
            string selfRel = "src/HumankindArena.Orchestrator/Tests/SR10MilAirOpsTests.cs";
            byte[] selfBytes = File.ReadAllBytes(Path.Combine(root, selfRel.Replace('/', Path.DirectorySeparatorChar)));
            Assert(!(selfBytes.Length >= 3 && selfBytes[0] == 0xEF && selfBytes[1] == 0xBB && selfBytes[2] == 0xBF), selfRel + " must not have UTF-8 BOM.");
            Assert(!selfBytes.Contains((byte)'\r'), selfRel + " must use pure LF.");
            string selfRaw = Encoding.UTF8.GetString(selfBytes);
            int selfLines = selfRaw.Split('\n').Length - (selfRaw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
            Assert(selfLines <= 1000, $"{selfRel} has {selfLines} lines (>1000).");

            // Legacy Python scripts are deleted post-cutover; C# port files remain intact.
            foreach (string py in new[]
            {
                "tools/PlayerDataAudit/verify_player_campaign.py",
                "tools/PlayerDataAudit/verify_preview_target.py",
                "tools/PlayerDataAudit/verify_recording.py",
                "tools/PlayerDataAudit/verify_telegram_contact.py",
                "tools/PlayerDataAudit/test_player_campaign.py"
            })
            {
                Assert(!File.Exists(Path.Combine(root, py.Replace('/', Path.DirectorySeparatorChar))), py + " must be deleted post-cutover.");
            }
        });

        run("SR10-MAO-2: VerifyPreviewTargetPort and VerifyTelegramContactPort maintain full isolated dotnet fixture parity", () =>
        {
            string root = FindRepoRoot();
            string preview = ReadRepo(root, "tools/PlayerDataAudit/VerifyPreviewTargetPort.cs");
            string[] previewPins =
            {
                "PreviewLockRetry.cs",
                "TryMainThreadLocked",
                "TryWorkerLocked",
                "TryReadPlayerRequestWithRetry",
                "main: free lock",
                "main: default cap changed",
                "main: deadline not respected",
                "worker: free lock",
                "worker: deadline cap",
                "req: immediate success",
                "req: waitForDispatchMutex recovers past maxAttempts with monotonic budget",
                "req: waitForDispatchMutex aborts Stale when load flips past maxAttempts",
                "req: perpetual contention returns Timeout before next sleep exceeds budget",
                "req: IsInsideDispatchedWork never sleeps or retries",
                "req: delegate overload recovers past maxAttempts",
                "<clear />",
                "DOTNET_CLI_TELEMETRY_OPTOUT"
            };
            foreach (string pin in previewPins)
                Assert(preview.Contains(pin, StringComparison.Ordinal), "VerifyPreviewTargetPort.cs missing: " + pin);

            string tg = ReadRepo(root, "tools/PlayerDataAudit/VerifyTelegramContactPort.cs");
            string[] tgPins =
            {
                "DiplomaticTelegramBus.cs",
                "PlayerTelegramHistory.cs",
                "StrictInput.cs",
                "DiplomaticViewerRules.cs",
                "BoundContact",
                "DiplomaticTelegramDto",
                "UpdateScratchpadRequest",
                "DefaultTimeoutMs",
                "lost slow valid contact",
                "one-way contact sent",
                "eliminated recipient sent",
                "cross-turn send",
                "mutex replacement",
                "a past broadcast reached a new contact",
                "operator and seat-zero mailbox mixed",
                "duplicate roster",
                "rewound clock changed a mailbox",
                "reload retained mail",
                "<clear />",
                "DOTNET_CLI_TELEMETRY_OPTOUT"
            };
            foreach (string pin in tgPins)
                Assert(tg.Contains(pin, StringComparison.Ordinal), "VerifyTelegramContactPort.cs missing: " + pin);

            foreach (var (file, source) in new[] { ("VerifyPreviewTargetPort.cs", preview), ("VerifyTelegramContactPort.cs", tg) })
            {
                int start = source.IndexOf("psi.ArgumentList.Add(\"run\");", StringComparison.Ordinal);
                int launch = source.IndexOf("Process.Start(psi)", StringComparison.Ordinal);
                Assert(start >= 0 && launch > start, file + " must build and run its isolated probe.");
                string options = source[start..launch];
                Assert(!options.Contains("psi.ArgumentList.Add(\"--\");", StringComparison.Ordinal),
                    file + " must pass the build options to the SDK.");
                foreach (string option in new[] { "--disable-build-servers", "-p:UseSharedCompilation=false", "-p:BuildInParallel=false" })
                    Assert(options.Contains("psi.ArgumentList.Add(\"" + option + "\");", StringComparison.Ordinal),
                        file + " is missing the isolated build option " + option);
            }
        });

        run("SR10-MAO-3: VerifyRecordingPort and VerifyPlayerCampaignPort preserve all mutation, receipt, duplicate-key, and sentinel checks", () =>
        {
            string root = FindRepoRoot();
            string rec = ReadRepo(root, "tools/PlayerDataAudit/VerifyRecordingPort.cs");
            string[] recPins =
            {
                "public static void Verify(string repoRoot, string sourceGroupDir)",
                "Inconsistent observation group",
                "Unexpected temporal or scalar counts for one fresh opening.",
                "Faulty cross-sectional evidence for ",
                "ArchiveSeatSha256",
                "DistinctCaptureFrames",
                "FingerprintVersion",
                "ManualsSha256",
                "SourceSha256",
                "ActiveBattles",
                "WorldSeed",
                "PASS one archive, 24 excluded variants, no adjacent pairs, scalar evidence 0/1/many"
            };
            foreach (string pin in recPins)
                Assert(rec.Contains(pin, StringComparison.Ordinal), "VerifyRecordingPort.cs missing: " + pin);

            string pc = ReadRepo(root, "tools/PlayerDataAudit/VerifyPlayerCampaignPort.cs");
            string[] pcPins =
            {
                "public static void Verify(string repoRoot, string toolDll, int? fingerprintVersion = null)",
                "ArenaReleaseVersion",
                "OpeningDecisions.cs",
                "ValidateCheckedCsv",
                "AssertNoDuplicateKeys",
                "Utf8JsonReader",
                "Duplicate key in evidence receipt.",
                "PRIVATE_TEST_SENTINEL",
                "same-build continuation",
                "output collision",
                "manual hook",
                "seat override",
                "opening mismatch",
                "result held",
                "mixed game",
                "boundary wrong time",
                "boundary mixed mode",
                "pause wrong build",
                "pause digest",
                "pause claim",
                "pause wrong load",
                "pause repeated",
                "late prior",
                "changed resume",
                "duplicate JSON key",
                "false native result",
                "wrong winner",
                "missing scoreboard",
                "LegacyNoHookEvidence",
                "HookBound",
                "AllMajorSeatsSelected must be boolean.",
                "DeepClone()"
            };
            foreach (string pin in pcPins)
                Assert(pc.Contains(pin, StringComparison.Ordinal), "VerifyPlayerCampaignPort.cs missing: " + pin);
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCSharp(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i];
            char nxt = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && nxt == '/')
            {
                while (i < n && source[i] != '\n') i++;
            }
            else if (c == '/' && nxt == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i += 2;
            }
            else if (c == '"' && nxt == '"' && i + 2 < n && source[i + 2] == '"')
            {
                int q = 0;
                while (i + q < n && source[i + q] == '"') q++;
                i += q;
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        int endQ = 0;
                        while (i + endQ < n && source[i + endQ] == '"') endQ++;
                        i += endQ;
                        if (endQ >= q) break;
                    }
                    else i++;
                }
            }
            else if (c == '$' && nxt == '"')
            {
                i += 2;
                int depth = 0;
                while (i < n)
                {
                    char ch = source[i];
                    if (ch == '\\' && depth == 0) { i += 2; continue; }
                    if (ch == '{')
                    {
                        if (i + 1 < n && source[i + 1] == '{') { i += 2; continue; }
                        depth++; sb.Append('{'); i++; continue;
                    }
                    if (ch == '}')
                    {
                        if (depth == 0 && i + 1 < n && source[i + 1] == '}') { i += 2; continue; }
                        if (depth > 0) { depth--; sb.Append('}'); i++; continue; }
                    }
                    if (ch == '"' && depth == 0) { i++; break; }
                    if (depth > 0) sb.Append(ch);
                    i++;
                }
            }
            else if (c == '@' && nxt == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; }
                        i++; break;
                    }
                    i++;
                }
            }
            else if (c == '"')
            {
                i++;
                while (i < n)
                {
                    if (source[i] == '\\') { i += 2; continue; }
                    if (source[i] == '"') { i++; break; }
                    i++;
                }
            }
            else if (c == '\'')
            {
                i++;
                while (i < n)
                {
                    if (source[i] == '\\') { i += 2; continue; }
                    if (source[i] == '\'') { i++; break; }
                    i++;
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static int CountDelta(string code, char open, char close)
    {
        int d = 0;
        foreach (char c in code)
        {
            if (c == open) d++;
            else if (c == close) d--;
        }
        return d;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR10-MilAirOps assertion failed: " + message);
    }
}
