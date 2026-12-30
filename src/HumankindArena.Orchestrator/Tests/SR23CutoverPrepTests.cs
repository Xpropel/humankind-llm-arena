using System;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-23 PlayerDataAudit P1 parity fixes verification suite (portable Mac + Windows):
    /// - SR23-CutoverPrep-1: CoverageGatePort supports long (>2^31-1) campaign frame/turn/continuation counts,
    ///   hardens CompareReports against malformed prior JSON, and catches InvalidOperationException/OverflowException in RunCli.
    /// - SR23-CutoverPrep-2: CampaignPathPort preserves exact arbitrary-precision int equality (10**20 vs 10**20+1),
    ///   separates JSON null vs literal "null" in OpeningStatuses, parses PlayerRow strictly, and catches exceptions in RunCli.
    /// - SR23-CutoverPrep-3: VerifyPlayerCampaignPort fails closed on missing PlayerDataAudit.dll, rejects double-BOM /
    ///   invalid UTF-8 / duplicate CSV headers / blank rows / non-string receipt fields, and uses async pipe draining.
    /// - SR23-CutoverPrep-4: Hygiene, 500L/1000L caps, LF, 0 BOM, balanced delimiters, strict purity, and 84 .py retention.
    /// </summary>
    public static class SR23CutoverPrepTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR23-CutoverPrep-1: CoverageGatePort supports long campaign fields and hardens CompareReports/RunCli", () =>
            {
                string root = FindRepoRoot();
                string cov = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "CoverageGatePort.cs"), StrictUtf8NoBom);
                string models = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "CoverageGatePort.Models.cs"), StrictUtf8NoBom);

                foreach (string req in new[]
                {
                    "internal static long ReadStrictLong(JsonElement obj, string prop)",
                    "internal static double ReadStrictFiniteDouble(JsonElement obj, string prop)",
                    "internal static string? ReadStrictOptString(JsonElement obj, string prop)",
                    "int pRaw = ReadStrictInt(prev, \"Observed\");",
                    "double pRawPct = ReadStrictFiniteDouble(prev, \"RawPct\");",
                    "PriorVersion = ReadStrictOptString(prior, \"Version\")"
                })
                    Assert(models.Contains(req, StringComparison.Ordinal), "CoverageGatePort.Models.cs missing: " + req);

                foreach (string req in new[]
                {
                    "long firstTurn = ReadStrictLong(r, \"FirstTurn\");",
                    "long endFrame = ReadStrictLong(r, \"EndFrame\");",
                    "long cont = ReadStrictLong(r, \"Continuations\");",
                    "checked(firstTurn + turns - 1)",
                    "ex is InvalidOperationException || ex is OverflowException"
                })
                    Assert(cov.Contains(req, StringComparison.Ordinal), "CoverageGatePort.cs missing: " + req);
            });

            run("SR23-CutoverPrep-2: CampaignPathPort keeps exact large-int equality and separates null vs literal null", () =>
            {
                string root = FindRepoRoot();
                string camp = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "CampaignPathPort.cs"), StrictUtf8NoBom);

                foreach (string req in new[]
                {
                    "IsPlainIntToken(ra) && IsPlainIntToken(rb)",
                    "NormalizeIntText(ra)",
                    "OpeningStatusKey(string? endStatus)",
                    "var v = ParseUniqueJson(raw);",
                    "or InvalidOperationException or OverflowException",
                    "100000000000000000000",
                    "100000000000000000001",
                    "null vs string null key"
                })
                    Assert(camp.Contains(req, StringComparison.Ordinal), "CampaignPathPort.cs missing: " + req);
            });

            run("SR23-CutoverPrep-3: VerifyPlayerCampaignPort fails closed on missing DLL and malformed CSV/receipt", () =>
            {
                string root = FindRepoRoot();
                string vpc = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "VerifyPlayerCampaignPort.cs"), StrictUtf8NoBom);

                foreach (string req in new[]
                {
                    "throw new FileNotFoundException(\"PlayerDataAudit.dll not found; refusing to silently skip campaign trials.\", toolDll);",
                    "DecodeStrictCsvText(byte[] rawCsv)",
                    "Duplicate UTF-8 BOM in CSV.",
                    "Duplicate CSV header.",
                    "Blank CSV row.",
                    "AsStrictStr(JsonObject o, string key)",
                    "ReadToEndAsync()",
                    "Kill(entireProcessTree: true)"
                })
                    Assert(vpc.Contains(req, StringComparison.Ordinal), "VerifyPlayerCampaignPort.cs missing: " + req);
                Assert(!vpc.Contains("skipping subprocess campaign trials", StringComparison.OrdinalIgnoreCase),
                    "VerifyPlayerCampaignPort must not silently skip subprocess trials.");
            });

            run("SR23-CutoverPrep-4: Hygiene, caps, balanced delimiters, purity, and 84 .py retention", () =>
            {
                string root = FindRepoRoot();
                foreach (string rel in new[]
                {
                    "tools/PlayerDataAudit/CoverageGatePort.Models.cs",
                    "tools/PlayerDataAudit/CoverageGatePort.cs",
                    "tools/PlayerDataAudit/CampaignPathPort.cs",
                    "tools/PlayerDataAudit/VerifyPlayerCampaignPort.cs"
                })
                    AssertFileClean(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), MaxPortLines);
                AssertFileClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR23CutoverPrepTests.cs"), MaxTestLines);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0, "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0, "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0, "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0, "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });
        }

        private static void AssertFileClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in " + path);
            foreach (string tok in new[] { "?" + "? 0", "= -" + "1", "?" + "? int.MaxValue", "catch {" + " }", "catch{" + "}", "GetValue" + "OrDefault" })
                Assert(!text.Contains(tok, StringComparison.Ordinal), "Banned pattern '" + tok + "' in " + path);
            AssertBalanced(text, Path.GetFileName(path));
        }

        private static void AssertBalanced(string src, string label)
        {
            int braces = 0, parens = 0, brackets = 0;
            int i = 0, n = src.Length;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (c == '/' && next == '/') { i += 2; while (i < n && src[i] != '\n') i++; continue; }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '@' && next == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"') { if (i + 1 < n && src[i + 1] == '"') i += 2; else { i++; break; } }
                        else i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char q = c; i++;
                    while (i < n && src[i] != q) { if (src[i] == '\\' && i + 1 < n) i += 2; else i++; }
                    i++;
                    continue;
                }
                if (c == '{') braces++;
                else if (c == '}') braces--;
                else if (c == '(') parens++;
                else if (c == ')') parens--;
                else if (c == '[') brackets++;
                else if (c == ']') brackets--;
                Assert(braces >= 0 && parens >= 0 && brackets >= 0, "Unbalanced closing delimiter in " + label);
                i++;
            }
            Assert(braces == 0 && parens == 0 && brackets == 0, "Unbalanced delimiters in " + label);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR23-CutoverPrep assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
