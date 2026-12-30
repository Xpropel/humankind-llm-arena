using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// MR-30 Gamma final-seal verification suite:
    /// - MR30-Gamma-1: Zero-fallback strict gate seal (Build-Arena.ps1 strict flags without --include-python,
    ///   exactly 4 permanent allowlist entries, NativeArenaCli cmd_audit_run.cpp wire-match and 1017 gates).
    /// - MR30-Gamma-2: Zero-giant-file seal (all .cs under src/ &lt;= 1,000 lines), global
    ///   docs/mr*_scenarios/*.json TimeoutSeconds uniqueness (including 22200 and 22500), and
    ///   MR-30 ScenarioPlan contract validation against verified MR-28/MR-29 baselines.
    /// - MR30-Gamma-3: Observer Python purity seal (validate_late_game retained, zero
    ///   positional numeric/bool defaults and zero silent/bare excepts in non-test scripts).
    /// - MR30-Gamma-4: FormalResearchGate=false truthfulness seal, zero real secret literals,
    ///   and MR-30 Gamma file hygiene (LF, no UTF-8 BOM, balanced braces, line caps).
    /// </summary>
    public static class MR30FinalZeroFallbackAndPuritySealTests
    {
        private const string T356File = "mr30_final_seal_t356_3way_war_2turns.json";
        private const string T420File = "mr30_final_seal_t420_era6_endgame_2turns.json";
        private const string T356Baseline = "mr28_scenarios/mr28_4seat_t356_3way_war_2turns.json";
        private const string T420Baseline = "mr29_scenarios/mr29_4seat_t420_era6_endgame_2turns.json";
        private const string T356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
        private const string T420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
        private const int T356Timeout = 22200;
        private const int T420Timeout = 22500;
        private const int MaxCsLines = 1000;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] ExpectedAllowlistSymbols =
        {
            "BattleAckShimPlanner.PlanClientOrderAcks",
            "BattleAckShimPlanner.PlanEndUnstack",
            "BattleQueryViewer.ForRequest",
            "PlayerEventIdentity.Offer"
        };

        private static readonly HashSet<string> SkippedScanDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "obj", "__pycache__", "node_modules", ".git", ".vs"
        };

        private static readonly HashSet<string> BinaryExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp",
            ".dll", ".exe", ".pdb", ".so", ".dylib",
            ".zip", ".gz", ".tar", ".7z", ".ctr", ".bin", ".pdf",
            ".woff", ".woff2", ".ttf", ".otf", ".eot", ".mp3", ".mp4", ".wav"
        };

        public static void Register(Action<string, Action> run)
        {
            run("MR30-Gamma-1: Zero-fallback strict gate seal (Build-Arena.ps1, 4 permanent allowlist entries, NativeArenaCli cmd_audit_run.cpp)", () =>
            {
                string root = FindRepoRoot();

                // 1. Build-Arena.ps1 must invoke strict fallback audit with DTO sentinel flag and without retired --include-python.
                string buildScript = File.ReadAllText(Path.Combine(root, "scripts", "Build-Arena.ps1"), Utf8NoBom);
                Assert(buildScript.Contains("PlayerDataAudit.dll", StringComparison.Ordinal) &&
                       buildScript.Contains("--fallback-audit", StringComparison.Ordinal) &&
                       buildScript.Contains("FallbackAuditAllowlist.json", StringComparison.Ordinal) &&
                       buildScript.Contains("--mode strict --include-dto-sentinels", StringComparison.Ordinal) &&
                       !buildScript.Contains("--include-python", StringComparison.Ordinal),
                    "scripts/Build-Arena.ps1 must invoke PlayerDataAudit --fallback-audit --mode strict --include-dto-sentinels without --include-python.");

                // 2. FallbackAuditAllowlist.json must retain exactly the 4 permanent entries.
                string allowlistPath = Path.Combine(root, "docs", "FallbackAuditAllowlist.json");
                using (var doc = JsonDocument.Parse(File.ReadAllText(allowlistPath, Utf8NoBom)))
                {
                    var rootObj = doc.RootElement;
                    Assert(string.Equals(rootObj.GetProperty("schemaVersion").GetString(), "MR06-FallbackAuditAllowlist-v1", StringComparison.Ordinal),
                        "FallbackAuditAllowlist.json schemaVersion mismatch.");
                    var entries = rootObj.GetProperty("entries");
                    Assert(entries.ValueKind == JsonValueKind.Array && entries.GetArrayLength() == 4,
                        "FallbackAuditAllowlist.json must contain exactly 4 entries.");
                    var actualSymbols = new List<string>();
                    foreach (var entry in entries.EnumerateArray())
                    {
                        string expiry = entry.GetProperty("expiresOrPermanent").GetString() ?? string.Empty;
                        Assert(string.Equals(expiry, "permanent", StringComparison.Ordinal),
                            "Every FallbackAuditAllowlist.json entry must be marked permanent.");
                        string sym = entry.GetProperty("symbol").GetString() ?? string.Empty;
                        Assert(!string.IsNullOrWhiteSpace(sym), "Allowlist entry symbol must be non-empty.");
                        actualSymbols.Add(sym);
                    }
                    actualSymbols.Sort(StringComparer.Ordinal);
                    Assert(actualSymbols.SequenceEqual(ExpectedAllowlistSymbols, StringComparer.Ordinal),
                        "Allowlist symbols drifted: [" + string.Join(", ", actualSymbols) + "].");
                }

                // 3. tools/NativeArenaCli/cmd_audit_run.cpp must enforce --require-wire-matches and zeroCallsTo1017.
                string auditorPath = Path.Combine(root, "tools", "NativeArenaCli", "cmd_audit_run.cpp");
                Assert(File.Exists(auditorPath), "tools/NativeArenaCli/cmd_audit_run.cpp must exist.");
                string auditorSrc = File.ReadAllText(auditorPath, Utf8NoBom);
                Assert(auditorSrc.Contains("--require-wire-matches", StringComparison.Ordinal) &&
                       auditorSrc.Contains("LLM_WIRE_MATCH_MISSING", StringComparison.Ordinal) &&
                       auditorSrc.Contains("LLM_WIRE_MATCH_FAILED", StringComparison.Ordinal) &&
                       auditorSrc.Contains("!wn->is_bool() || !wn->bool_val", StringComparison.Ordinal),
                    "tools/NativeArenaCli/cmd_audit_run.cpp must enforce strict --require-wire-matches verification.");
                Assert(auditorSrc.Contains("zeroCallsTo1017", StringComparison.Ordinal) &&
                       auditorSrc.Contains("callsTo1017Count", StringComparison.Ordinal) &&
                       auditorSrc.Contains("zero_1017", StringComparison.Ordinal),
                    "tools/NativeArenaCli/cmd_audit_run.cpp must enforce zeroCallsTo1017 tracking.");
            });

            run("MR30-Gamma-2: Zero-giant-file seal (src/**/*.cs <= 1000L) and global scenario TimeoutSeconds uniqueness with MR-30 specs", () =>
            {
                string root = FindRepoRoot();

                // 1. Zero .cs files under src/ (excluding bin/obj) may exceed 1,000 lines.
                string srcRoot = Path.Combine(root, "src");
                int csCount = 0;
                var oversized = new List<string>();
                foreach (string path in EnumerateFilesSkippingDirs(srcRoot, ".cs"))
                {
                    csCount++;
                    int lines = CountLines(File.ReadAllText(path, Utf8NoBom));
                    if (lines > MaxCsLines)
                    {
                        oversized.Add(ToRelative(root, path) + "=" + lines);
                    }
                }
                Assert(csCount > 0, "Expected at least one .cs file under src/.");
                Assert(oversized.Count == 0,
                    "Oversized .cs files exceeding " + MaxCsLines + " lines: " + string.Join(", ", oversized));

                // 2. Global docs/mr*_scenarios/*.json uniqueness for TimeoutSeconds, and zero SHA-256 collisions for MR-30 specs.
                string docsDir = Path.Combine(root, "docs");
                string mr30Dir = Path.Combine(docsDir, "mr30_scenarios");
                Assert(Directory.Exists(mr30Dir), "docs/mr30_scenarios directory must exist.");
                string[] expectedFiles = { T356File, T420File };
                string[] actualFiles = Directory.GetFiles(mr30Dir, "*.json")
                    .Select(p => Path.GetFileName(p))
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                Assert(actualFiles.SequenceEqual(expectedFiles, StringComparer.Ordinal),
                    "Unexpected files in docs/mr30_scenarios: " + string.Join(", ", actualFiles));

                var mr30FileSha = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string mr30Name in expectedFiles)
                {
                    string mr30Path = Path.Combine(mr30Dir, mr30Name);
                    string mr30Sha = Sha256Hex(File.ReadAllBytes(mr30Path));
                    Assert(!mr30FileSha.ContainsKey(mr30Sha),
                        "Duplicate SHA-256 inside docs/mr30_scenarios for " + mr30Name + ".");
                    mr30FileSha[mr30Sha] = "docs/mr30_scenarios/" + mr30Name;
                }

                var seenTimeouts = new Dictionary<int, string>();
                int scenarioCount = 0;
                foreach (string dir in Directory.GetDirectories(docsDir, "mr*_scenarios").OrderBy(d => d, StringComparer.Ordinal))
                {
                    bool isMr30 = string.Equals(Path.GetFileName(dir), "mr30_scenarios", StringComparison.Ordinal);
                    foreach (string jsonPath in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.Ordinal))
                    {
                        scenarioCount++;
                        string rel = ToRelative(root, jsonPath);
                        if (!isMr30)
                        {
                            string sha = Sha256Hex(File.ReadAllBytes(jsonPath));
                            Assert(!mr30FileSha.ContainsKey(sha),
                                "MR-30 scenario collides by file SHA-256 with " + rel + ".");
                        }

                        using (var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Utf8NoBom)))
                        {
                            if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                            {
                                Assert(!seenTimeouts.ContainsKey(tVal),
                                    "Duplicate TimeoutSeconds=" + tVal + " between " + rel + " and " + (seenTimeouts.ContainsKey(tVal) ? seenTimeouts[tVal] : string.Empty) + ".");
                                seenTimeouts[tVal] = rel;
                            }
                        }
                    }
                }
                Assert(scenarioCount >= 80, "Expected >= 80 scenario files across docs/mr*_scenarios/, got " + scenarioCount + ".");
                Assert(seenTimeouts.ContainsKey(T356Timeout) && seenTimeouts.ContainsKey(T420Timeout),
                    "Global scenario timeouts must include both 22200 and 22500.");

                // 3. Validate both docs/mr30_scenarios/*.json specs and baseline Require parity.
                ValidateMr30Scenario(root, T356File, "auto-save 1829", T356Sha, 356, T356Timeout, T356Baseline);
                ValidateMr30Scenario(root, T420File, "auto-save 1819", T420Sha, 420, T420Timeout, T420Baseline);
            });

            run("MR30-Gamma-3: Observer Python purity seal (validate_late_game, zero PY-GET-DEFAULT, zero silent/bare excepts)", () =>
            {
                string root = FindRepoRoot();
                string obsDir = Path.Combine(root, "tools", "Observer");
                string obsValidatorsPath = Path.Combine(obsDir, "Src", "ExportWatchValidators.cs");
                string obsLateGamePath = Path.Combine(obsDir, "Src", "ExportWatchValidators.LateGame.cs");
                string obsReconcilePath = Path.Combine(obsDir, "Src", "ReconcilePort.cs");
                Assert(File.Exists(obsValidatorsPath) && File.Exists(obsLateGamePath) && File.Exists(obsReconcilePath),
                    "Observer C# validator/reconcile ports must exist.");
                string obsValidators = File.ReadAllText(obsValidatorsPath, Utf8NoBom);
                string obsLateGame = File.ReadAllText(obsLateGamePath, Utf8NoBom);
                string obsReconcile = File.ReadAllText(obsReconcilePath, Utf8NoBom);

                Assert(obsLateGame.Contains("internal static void ValidateLateGame(", StringComparison.Ordinal) &&
                       obsValidators.Contains("ValidateLateGame(lg, scope, frame, count, live);", StringComparison.Ordinal),
                    "ExportWatchValidators C# ports must retain and invoke ValidateLateGame.");
                Assert(obsReconcile.Contains("internal static bool VerifyNativeScoreboardOrder(JsonArray standings)", StringComparison.Ordinal) &&
                       obsValidators.Contains("DisallowedRegex", StringComparison.Ordinal),
                    "Observer C# ports must retain VerifyNativeScoreboardOrder and DisallowedRegex redaction guard.");

                Assert(Directory.GetFiles(obsDir, "*.py").Length == 0, "Expected 0 Observer .py modules post-cutover.");
                string obsSrcDir = Path.Combine(obsDir, "Src");
                var emptyCatchRx = new Regex(@"catch\s*(?:\([^)]*\))?\s*\x7b\s*\x7d", RegexOptions.CultureInvariant);
                var swallowRx = new Regex(@"catch\s*\x7b\s*(?:continue|return)\b", RegexOptions.CultureInvariant);
                int checkedCs = 0;
                foreach (string csPath in Directory.GetFiles(obsSrcDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                {
                    string name = Path.GetFileName(csPath);
                    if (name == null || name.StartsWith("ObserverSelfTest", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    checkedCs++;
                    string content = File.ReadAllText(csPath, Utf8NoBom);
                    Assert(!emptyCatchRx.IsMatch(content), name + " contains a forbidden empty catch block.");
                    Assert(!swallowRx.IsMatch(content), name + " contains a forbidden swallowing catch block.");
                }
                Assert(checkedCs >= 5, "Expected >= 5 non-test Observer C# modules, checked " + checkedCs + ".");
            });

            run("MR30-Gamma-4: FormalResearchGate=false truthfulness seal, zero real secret literals, and Gamma file hygiene", () =>
            {
                string root = FindRepoRoot();

                // 1. FormalResearchGate must remain false everywhere declared in scripts/, docs/, and src/.
                var trueGateAssignRx = new Regex(@"\bFormalResearchGate\b[`""'\*\s]*[:=][`""'\*\s]*true\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var trueGateProseRx = new Regex(@"\bFormalResearchGate\b[`""'\*\s]*(?:is|为)\s*[`""'\*\s]*true\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                int falseGateMentions = 0;
                foreach (string sub in new[] { "scripts", "docs", "src" })
                {
                    string dir = Path.Combine(root, sub);
                    if (!Directory.Exists(dir)) continue;
                    foreach (string path in EnumerateTextFiles(dir))
                    {
                        string text = File.ReadAllText(path, Utf8NoBom);
                        if (text.IndexOf("FormalResearchGate", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                        string rel = ToRelative(root, path);
                        Assert(!trueGateAssignRx.IsMatch(text) && !trueGateProseRx.IsMatch(text),
                            rel + " declares FormalResearchGate as true.");
                        if (!rel.EndsWith("/MR30FinalZeroFallbackAndPuritySealTests.cs", StringComparison.Ordinal) &&
                            Regex.IsMatch(text, @"\bFormalResearchGate\b[^\r\n]{0,24}\bfalse\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        {
                            falseGateMentions++;
                        }
                    }
                }
                Assert(falseGateMentions >= 2,
                    "Expected >= 2 docs explicitly keeping FormalResearchGate=false (R42/R43), found " + falseGateMentions + ".");

                // 2. Zero real relay secret literals (constructed prefix avoids self-hit).
                string secretPrefix = "sk-" + "st-";
                var secretKeyRx = new Regex(secretPrefix + @"[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant);
                var badSecretHits = new List<string>();
                foreach (string sub in new[] { "src", "docs", "scripts", "tools", "manuals" })
                {
                    string dir = Path.Combine(root, sub);
                    if (!Directory.Exists(dir)) continue;
                    foreach (string path in EnumerateTextFiles(dir))
                    {
                        string text = File.ReadAllText(path, Utf8NoBom);
                        if (text.IndexOf(secretPrefix, StringComparison.Ordinal) < 0)
                        {
                            continue;
                        }
                        string rel = ToRelative(root, path);
                        Assert(!secretKeyRx.IsMatch(text), rel + " contains a real-looking secret literal.");
                        string[] lines = text.Split('\n');
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (lines[i].IndexOf(secretPrefix, StringComparison.Ordinal) < 0) continue;
                            bool isDetectorRegex = string.Equals(rel, "tools/NativeArenaCli/secret_scan.cpp", StringComparison.Ordinal) &&
                                                   lines[i].Contains("sk_st_prefix", StringComparison.Ordinal) &&
                                                   lines[i].Contains("line_is_detector_regex_def", StringComparison.Ordinal);
                            if (!isDetectorRegex)
                            {
                                badSecretHits.Add(rel + ":" + (i + 1));
                            }
                        }
                    }
                }
                Assert(badSecretHits.Count == 0,
                    "Unexpected relay secret prefix occurrences: " + string.Join(", ", badSecretHits));

                // 3. Self-hygiene: pure LF, zero UTF-8 BOM, balanced braces, line caps on MR-30 Gamma files.
                string[] gammaFiles =
                {
                    "docs/mr30_scenarios/" + T356File,
                    "docs/mr30_scenarios/" + T420File,
                    "src/HumankindArena.Orchestrator/Tests/MR30FinalZeroFallbackAndPuritySealTests.cs"
                };
                foreach (string rel in gammaFiles)
                {
                    string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), "Missing MR-30 Gamma file: " + rel);
                    byte[] bytes = File.ReadAllBytes(full);
                    bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                    Assert(!hasBom, rel + " must not have a UTF-8 BOM.");
                    Assert(!ContainsByte(bytes, (byte)'\r'), rel + " must use pure LF line endings.");
                    string content = Utf8NoBom.GetString(bytes);
                    int lines = CountLines(content);
                    Assert(lines <= MaxCsLines, rel + " exceeds " + MaxCsLines + " lines (" + lines + ").");
                    Assert(CountChar(content, '{') == CountChar(content, '}'), rel + " braces are unbalanced.");
                }
            });
        }

        private static void ValidateMr30Scenario(
            string root,
            string fileName,
            string expectedTitle,
            string expectedSaveSha,
            int expectedTurn,
            int expectedTimeout,
            string baselineRel)
        {
            string path = Path.Combine(root, "docs", "mr30_scenarios", fileName);
            using (var doc = ScenarioPlan.Read(path))
            {
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                if (plan == null)
                {
                    throw new InvalidOperationException("MR30-Gamma assertion failed: " + fileName + " deserialized to null.");
                }
                plan.Validate();
                var players = plan.Players;
                if (players == null)
                {
                    throw new InvalidOperationException("MR30-Gamma assertion failed: " + fileName + " missing Players block.");
                }
                Assert(plan.SourceTitle == expectedTitle &&
                       plan.SourceFile != null &&
                       plan.SourceFile.EndsWith("/" + expectedTitle + ".ctr", StringComparison.Ordinal) &&
                       string.Equals(plan.SourceSha256, expectedSaveSha, StringComparison.OrdinalIgnoreCase),
                    fileName + " must pin verified save " + expectedTitle + " and SHA-256.");
                Assert(plan.SourceTurn == expectedTurn && plan.TargetTurn == expectedTurn && plan.SeatCount == 4,
                    fileName + " must pin Turn=" + expectedTurn + " and SeatCount=4.");
                Assert(plan.TimeoutSeconds == expectedTimeout,
                    fileName + " must use TimeoutSeconds=" + expectedTimeout + ".");
                Assert(players.Turns == 2 &&
                       players.Seats.OrderBy(s => s).SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                       !players.ManualBattles &&
                       plan.AtHandoff.Count == 0 &&
                       plan.Require.Count == 4,
                    fileName + " must keep 4-seat, 2-turn, ManualBattles=false, empty AtHandoff, 4 Require rows.");
                Assert(checked(plan.TargetTurn + players.Turns) - 1 == expectedTurn + 1,
                    fileName + " MaxTurns arithmetic mismatch.");
            }

            string baselinePath = Path.Combine(root, "docs", baselineRel.Replace('/', Path.DirectorySeparatorChar));
            var mr30Node = JsonNode.Parse(File.ReadAllText(path, Utf8NoBom));
            var baseNode = JsonNode.Parse(File.ReadAllText(baselinePath, Utf8NoBom));
            if (mr30Node == null || baseNode == null)
            {
                throw new InvalidOperationException("MR30-Gamma assertion failed: failed parsing JSON for " + fileName + " or " + baselineRel + ".");
            }
            Assert(JsonNode.DeepEquals(mr30Node["Require"], baseNode["Require"]),
                fileName + " Require block drifted from docs/" + baselineRel + ".");
        }

        private static IEnumerable<string> EnumerateFilesSkippingDirs(string rootDir, string extension)
        {
            var stack = new Stack<string>();
            stack.Push(rootDir);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                foreach (string sub in Directory.GetDirectories(current))
                {
                    string dirName = Path.GetFileName(sub);
                    if (dirName != null && SkippedScanDirs.Contains(dirName)) continue;
                    stack.Push(sub);
                }
                foreach (string file in Directory.GetFiles(current))
                {
                    if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return file;
                    }
                }
            }
        }

        private static IEnumerable<string> EnumerateTextFiles(string rootDir)
        {
            var stack = new Stack<string>();
            stack.Push(rootDir);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                foreach (string sub in Directory.GetDirectories(current))
                {
                    string dirName = Path.GetFileName(sub);
                    if (dirName != null && SkippedScanDirs.Contains(dirName)) continue;
                    stack.Push(sub);
                }
                foreach (string file in Directory.GetFiles(current))
                {
                    string ext = Path.GetExtension(file);
                    if (ext != null && BinaryExtensions.Contains(ext)) continue;
                    yield return file;
                }
            }
        }

        private static int CountLines(string content)
        {
            if (content.Length == 0) return 0;
            int count = content.Split('\n').Length;
            if (content.EndsWith("\n", StringComparison.Ordinal)) count--;
            return count;
        }

        private static bool ContainsByte(byte[] data, byte target)
        {
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] == target) return true;
            }
            return false;
        }

        private static int CountChar(string text, char target)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == target) count++;
            }
            return count;
        }

        private static string Sha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
            }
        }

        private static string ToRelative(string root, string fullPath)
        {
            string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string rel = fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                ? fullPath.Substring(normalizedRoot.Length)
                : fullPath;
            return rel.Replace('\\', '/');
        }

        private static string FindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                {
                    return dir.FullName;
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("MR30-Gamma assertion failed: " + message);
            }
        }
    }
}
