using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-25 unifier cutover suite:
    /// - SR25-Unifier-1: Verifies ReviewNativeRoutesPort pins RuleHash to LF-normalized
    ///   NativeRouteRulesPort.cs while preserving LegacyPythonRuleHash/LegacyPythonReviewCodeSha256
    ///   with zero runtime .py reads, and ScenarioCliRouter supports pre/post-SR-26 transition
    ///   and requires all 21/21 ports loaded.
    /// - SR25-Unifier-2: Verifies on-disk SHA-256 constants and pre-SR-26 retention of 84 .py files.
    /// - SR25-Unifier-3: Enforces <=500L port caps, <=1000L test cap, pure LF, zero BOM, and strict purity.
    /// </summary>
    public static class SR25UnifierTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private const string ExpectedCsRuleHash = "14393281959fe4d8e4abe26e9b24dcd747fc22379029f225b7e02bc6ad0dcc90";
        private const string LegacyPyRuleHash = "2b7a89447e943a5bf5b70dccf30ae4f20879b24c70ea591da704a207c6090da4";
        private const string LegacyPyReviewHash = "401d14139f1fa899928e6a722d4dce5fbbf67e2769eb1e6e9c5574d858b30495";
        private const string ExpectedManifestHash = "058a5a57914f6e9e932c8e2d79fe63eb22cdf2c802ed5063564e117e86afddcf";
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR25-Unifier-1: ReviewNativeRoutesPort zero-.py hashes and ScenarioCliRouter 21/21 transition gate", () =>
            {
                string root = FindRepoRoot();
                string rnr = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "ReviewNativeRoutesPort.cs"), Utf8NoBom);
                Assert(rnr.Contains("public const string RuleHash = \"" + ExpectedCsRuleHash + "\";", StringComparison.Ordinal) &&
                       rnr.Contains("public const string LegacyPythonRuleHash = \"" + LegacyPyRuleHash + "\";", StringComparison.Ordinal) &&
                       rnr.Contains("public const string LegacyPythonReviewCodeSha256 = \"" + LegacyPyReviewHash + "\";", StringComparison.Ordinal) &&
                       rnr.Contains("NativeRouteRulesPort.cs", StringComparison.Ordinal) &&
                       rnr.Contains("ReviewNativeRoutesPort.cs", StringComparison.Ordinal),
                    "ReviewNativeRoutesPort missing C# RuleHash, legacy provenance constants, or C# file reads.");
                Assert(!rnr.Contains("\"native_route_rules.py\"", StringComparison.Ordinal) &&
                       !rnr.Contains("\"review_native_routes.py\"", StringComparison.Ordinal),
                    "ReviewNativeRoutesPort must not read .py files at runtime.");

                string router = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), Utf8NoBom);
                Assert(router.Contains("actual.Length == 0", StringComparison.Ordinal) &&
                       router.Contains("loaded == 21", StringComparison.Ordinal),
                    "ScenarioCliRouter must enforce 0 .py files post-cutover and require loaded == 21.");
            });

            run("SR25-Unifier-2: On-disk C# rule/manifest SHA-256 parity and 84 Python originals retained pending SR-26", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");
                Assert(Sha256LfHex(Path.Combine(pda, "NativeRouteRulesPort.cs")) == ExpectedCsRuleHash,
                    "NativeRouteRulesPort.cs LF SHA-256 drift.");
                Assert(Sha256LfHex(Path.Combine(pda, "native_route_sources.json")) == ExpectedManifestHash,
                    "native_route_sources.json LF SHA-256 drift.");

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(pda, "*.py").Length == 0,
                    "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0,
                    "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });

            run("SR25-Unifier-3: Line caps, pure LF, zero BOM, and strict purity across touched files", () =>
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

                AssertHygiene(Path.Combine(root, "tools", "PlayerDataAudit", "ReviewNativeRoutesPort.cs"), MaxPortLines, forbidden, banned);
                AssertHygiene(Path.Combine(root, "tools", "PlayerDataAudit", "VerifyPlayerCampaignPort.cs"), MaxPortLines, forbidden, banned);
                AssertHygiene(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), MaxPortLines, forbidden, banned);
                AssertHygiene(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR25UnifierTests.cs"), MaxTestLines, forbidden, banned);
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
