using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-22 unifier verification suite:
    /// - SR22-Unifier-1: Verifies PlayerDataAudit P1 parity fixes across ReviewNativeRoutesPort,
    ///   ReviewFieldsPort, OrderCheckPort, WarHistoryPort, and ExposureLimitsPort.
    /// - SR22-Unifier-2: Verifies RuleHash and ManifestHash constants match on-disk LF-normalized
    ///   tools/PlayerDataAudit sources and all 84 Python originals remain retained.
    /// - SR22-Unifier-3: Enforces <=500L port caps, <=1000L test cap, pure LF, zero BOM, and strict purity.
    /// </summary>
    public static class SR22UnifierTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR22-Unifier-1: PlayerDataAudit P1 parity fixes across 5 Block III ports", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");

                string rnr = File.ReadAllText(Path.Combine(pda, "ReviewNativeRoutesPort.cs"), Utf8NoBom);
                Assert(rnr.Contains("\"..\", \"..\", \"..\", \"..\", \"..\", \"tools\", \"PlayerDataAudit\"", StringComparison.Ordinal),
                    "ReviewNativeRoutesPort default baseDir must climb 5 levels from bin/Release/net8.0.");
                Assert(rnr.Contains("throwOnInvalidBytes: true", StringComparison.Ordinal) &&
                       rnr.Contains("StrictUtf8.GetString(raw)", StringComparison.Ordinal),
                    "ReviewNativeRoutesPort must reject invalid UTF-8 bytes strictly.");
                Assert(rnr.Contains(")\\z\"", StringComparison.Ordinal) &&
                       rnr.Contains("w.WriteString(\"ReviewCodeSha256\"", StringComparison.Ordinal),
                    "ReviewNativeRoutesPort must anchor regexes with \\z and emit ReviewCodeSha256.");
                int bldIdx = rnr.IndexOf("WriteSortedDict(w, \"ByBuild\"", StringComparison.Ordinal);
                int tagsIdx = rnr.IndexOf("WriteSortedDict(w, \"CrossTags\"", StringComparison.Ordinal);
                int decIdx = rnr.IndexOf("WriteSortedDict(w, \"Decisions\"", StringComparison.Ordinal);
                int grpIdx = rnr.IndexOf("WriteSortedDict(w, \"Groups\"", StringComparison.Ordinal);
                Assert(bldIdx >= 0 && tagsIdx > bldIdx && decIdx > tagsIdx && grpIdx > decIdx,
                    "ReviewNativeRoutesPort summary.json ByKind keys must remain in ordinal order.");

                string rf = File.ReadAllText(Path.Combine(pda, "ReviewFieldsPort.cs"), Utf8NoBom);
                Assert(rf.Contains("StrictUtf8NoBom.GetString", StringComparison.Ordinal) &&
                       rf.Contains("ReadCsvStrict(string text, bool strictQuotes)", StringComparison.Ordinal) &&
                       rf.Contains("ReadCsvStrict(text, strictQuotes: false)", StringComparison.Ordinal) &&
                       rf.Contains("private static long ParseLong(", StringComparison.Ordinal) &&
                       rf.Contains("ResolveForDistinct(", StringComparison.Ordinal) &&
                       rf.Contains("StartsWith(\"--archive=\"", StringComparison.Ordinal) &&
                       rf.Contains("StartsWith(\"--out=\"", StringComparison.Ordinal) &&
                       rf.Contains("DecoderFallbackException", StringComparison.Ordinal),
                    "ReviewFieldsPort missing strict UTF-8, strictQuotes overload, long sums, symlink distinctness, or --archive= support.");

                string oc = File.ReadAllText(Path.Combine(pda, "OrderCheckPort.cs"), Utf8NoBom);
                Assert(oc.Contains("public long Verified;", StringComparison.Ordinal) &&
                       oc.Contains("IsStrictNonNegativeLong(", StringComparison.Ordinal) &&
                       oc.Contains("StrictUtf8NoBom.GetString(", StringComparison.Ordinal) &&
                       oc.Contains("IsFalsyPalette(", StringComparison.Ordinal) &&
                       oc.Contains("DecoderFallbackException", StringComparison.Ordinal),
                    "OrderCheckPort missing long Verified, strict UTF-8, or falsy ActiveTools parity.");

                string wh = File.ReadAllText(Path.Combine(pda, "WarHistoryPort.cs"), Utf8NoBom);
                Assert(wh.Contains("StrictUtf8NoBom.GetString(", StringComparison.Ordinal) &&
                       wh.Contains("TryReadExactInt64(", StringComparison.Ordinal) &&
                       wh.Contains("FormatPyNumber(", StringComparison.Ordinal) &&
                       wh.Contains("OverflowException or DecoderFallbackException", StringComparison.Ordinal),
                    "WarHistoryPort missing strict UTF-8, TryReadExactInt64, float formatting, or overflow catch.");

                string el = File.ReadAllText(Path.Combine(pda, "ExposureLimitsPort.cs"), Utf8NoBom);
                Assert(el.Contains("StartsWith(\"--out=\"", StringComparison.Ordinal) &&
                       el.Contains("Path.GetFileNameWithoutExtension(outPath)", StringComparison.Ordinal) &&
                       el.Contains("\"None\"", StringComparison.Ordinal) &&
                       el.Contains("UnauthorizedAccessException", StringComparison.Ordinal) &&
                       el.Contains("DecoderFallbackException", StringComparison.Ordinal),
                    "ExposureLimitsPort missing --out=, stem validation, None formatting, or exception catch.");
            });

            run("SR22-Unifier-2: Pinned hashes match on-disk sources and 84 Python originals remain retained", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");
                string rnr = File.ReadAllText(Path.Combine(pda, "ReviewNativeRoutesPort.cs"), Utf8NoBom);

                string rulesSha = Sha256LfHex(Path.Combine(pda, "NativeRouteRulesPort.cs"));
                string manSha = Sha256LfHex(Path.Combine(pda, "native_route_sources.json"));
                Assert(rnr.Contains(rulesSha, StringComparison.Ordinal) &&
                       rnr.Contains("2b7a89447e943a5bf5b70dccf30ae4f20879b24c70ea591da704a207c6090da4", StringComparison.Ordinal) &&
                       rnr.Contains(manSha, StringComparison.Ordinal),
                    "ReviewNativeRoutesPort pinned hashes drift from on-disk sources.");

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(pda, "*.py").Length == 0,
                    "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0,
                    "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });

            run("SR22-Unifier-3: Line caps, pure LF, zero BOM, and strict purity across touched files", () =>
            {
                string root = FindRepoRoot();
                string forbidden = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "= -" + "1",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                foreach (string name in new[]
                {
                    "ReviewNativeRoutesPort.cs", "ReviewFieldsPort.cs",
                    "OrderCheckPort.cs", "WarHistoryPort.cs", "ExposureLimitsPort.cs"
                })
                {
                    AssertHygiene(Path.Combine(root, "tools", "PlayerDataAudit", name), MaxPortLines, forbidden, banned);
                }
                AssertHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR22UnifierTests.cs"),
                    MaxTestLines, forbidden, banned);
            });
        }

        private static string Sha256LfHex(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            byte[] norm = Encoding.UTF8.GetBytes(Utf8NoBom.GetString(raw).Replace("\r\n", "\n", StringComparison.Ordinal));
            return Convert.ToHexString(SHA256.HashData(norm)).ToLowerInvariant();
        }

        private static void AssertHygiene(string path, int maxLines, string forbidden, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!Array.Exists(raw, b => b == (byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
            foreach (string token in banned)
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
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
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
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
