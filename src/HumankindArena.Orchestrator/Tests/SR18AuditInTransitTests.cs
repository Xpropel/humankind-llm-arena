using System;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 unifier suite covering:
    /// - SR18-AIT-1: audit_in_transit.{hpp,cpp} wiring, <=600L C++17 caps, zero <tuple>,
    ///   and fail-closed ACTION_AUDIT_PENDING_ORDER / MANIFEST_PENDING_ORDERS_NONZERO guards.
    /// - SR18-AIT-2: ScenarioBank default DeepModel cutover to deepseek-v4.1-flash-1214
    ///   with zero default 1017 model references in CrossoverPort.Manifest.cs / ReadbackPort.cs.
    /// - SR18-AIT-3: Hygiene (pure LF, 0 BOM, balanced delimiters, strict purity, 0 *.py files).
    /// </summary>
    public static class SR18AuditInTransitTests
    {
        private const int MaxCppLines = 600;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR18-AIT-1: audit_in_transit wired into NativeArenaCli with strict fail-closed predicates", () =>
            {
                string root = FindRepoRoot();
                string cli = Path.Combine(root, "tools", "NativeArenaCli");
                string hpp = ReadClean(Path.Combine(cli, "audit_in_transit.hpp"), MaxCppLines);
                string cpp = ReadClean(Path.Combine(cli, "audit_in_transit.cpp"), MaxCppLines);
                string term = ReadClean(Path.Combine(cli, "audit_terminal.cpp"), MaxCppLines);
                string extras = ReadClean(Path.Combine(cli, "audit_extras.cpp"), MaxCppLines);
                string extrasHpp = ReadClean(Path.Combine(cli, "audit_extras.hpp"), MaxCppLines);
                string cmdAudit = ReadClean(Path.Combine(cli, "cmd_audit_run.cpp"), MaxCppLines);
                string sm = ReadClean(Path.Combine(cli, "audit_scoreboard_manifest.cpp"), MaxCppLines);
                string buildMac = ReadClean(Path.Combine(cli, "build_mac.sh"), MaxCppLines);
                string buildWin = ReadClean(Path.Combine(cli, "build_win.ps1"), MaxCppLines);

                Assert(hpp.Contains("audit_classify_in_transit_pending", StringComparison.Ordinal) &&
                       extrasHpp.Contains("verified_in_transit_count", StringComparison.Ordinal) &&
                       extrasHpp.Contains("unresolved_pending_count", StringComparison.Ordinal) &&
                       extras.Contains("++out_summary.unresolved_pending_count;", StringComparison.Ordinal) &&
                       cmdAudit.Contains("audit_classify_in_transit_pending(run_dir, aa_rows, actions);", StringComparison.Ordinal) &&
                       sm.Contains("\\\"verifiedInTransitOrderCount\\\"", StringComparison.Ordinal) &&
                       sm.Contains("\\\"unresolvedPendingOrderCount\\\"", StringComparison.Ordinal),
                    "audit_in_transit counters or call sites missing in NativeArenaCli.");

                Assert(cpp.Contains("\"OrderGoToAndSettle\"", StringComparison.Ordinal) &&
                       cpp.Contains("\"HasGoToAction\"", StringComparison.Ordinal) &&
                       cpp.Contains("\"GoToDestinationTileIndex\"", StringComparison.Ordinal) &&
                       cpp.Contains("\"GoToDestinationTurn\"", StringComparison.Ordinal) &&
                       cpp.Contains("is_safe_action_view_rel_path", StringComparison.Ordinal) &&
                       cpp.Contains("fs::is_symlink", StringComparison.Ordinal) &&
                       cpp.Contains("has_later_intervening_action", StringComparison.Ordinal),
                    "audit_in_transit.cpp missing strict predicate, symlink guard, or cross-turn stall check.");

                Assert(term.Contains("if (actions.unresolved_pending_count > 0)", StringComparison.Ordinal) &&
                       term.Contains("actions.verified_in_transit_count + actions.verified_deferred_settled_count", StringComparison.Ordinal) &&
                       term.Contains("manifest.pending_orders != verified_pending", StringComparison.Ordinal),
                    "audit_terminal.cpp must gate pending failures strictly on unresolved/verified counts.");

                Assert(buildMac.Contains("/audit_in_transit.cpp", StringComparison.Ordinal) &&
                       buildWin.Contains("'audit_in_transit.cpp'", StringComparison.Ordinal),
                    "Build scripts must compile audit_in_transit.cpp.");

                foreach (string c in new[] { hpp, cpp, term, extras, extrasHpp, cmdAudit, sm })
                {
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal), "Disallowed <tuple> include in C++17 module.");
                    Assert(!c.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix detected in C++17 module.");
                }
            });

            run("SR18-AIT-2: ScenarioBank default DeepModel updated to deepseek-v4.1-flash-1214", () =>
            {
                string root = FindRepoRoot();
                string manifest = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "CrossoverPort.Manifest.cs"), MaxPortLines);
                string readback = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ReadbackPort.cs"), MaxPortLines);
                string activeModel = "deepseek-v4.1-flash-1214";
                string legacyTail = "10" + "17";

                Assert(manifest.Contains($"public const string DeepModel = \"{activeModel}\";", StringComparison.Ordinal),
                    "CrossoverPort.Manifest.cs DeepModel must default to deepseek-v4.1-flash-1214.");
                Assert(!readback.Contains(legacyTail, StringComparison.Ordinal) &&
                       readback.Contains("CrossoverPort.DeepModel", StringComparison.Ordinal),
                    "ReadbackPort.cs must not hardcode legacy 1017 model constant.");
                Assert(manifest.Contains("[\"thinking\"] = new JsonObject { [\"type\"] = \"enabled\" }", StringComparison.Ordinal),
                    "BuildDefaultManifest must preserve strict RequestFields fixture compatibility for SbTestCrossoverPort.");
            });

            run("SR18-AIT-3: SR18AuditInTransitTests self-hygiene and zero legacy .py files", () =>
            {
                string root = FindRepoRoot();
                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18AuditInTransitTests.cs");
                string text = ReadClean(selfPath, MaxTestLines);
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix literal detected.");
                Assert(!text.Contains("?? " + "0", StringComparison.Ordinal) &&
                       !text.Contains("?? int." + "MaxValue", StringComparison.Ordinal) &&
                       !text.Contains("catch " + "{ }", StringComparison.Ordinal) &&
                       !text.Contains("GetValue" + "OrDefault(", StringComparison.Ordinal),
                    "Strict purity violation in SR18AuditInTransitTests.cs.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools"), "*.py", SearchOption.AllDirectories).Length == 0 &&
                       Directory.GetFiles(Path.Combine(root, "scripts"), "*.py", SearchOption.AllDirectories).Length == 0,
                    "Expected zero *.py files across tools/ and scripts/.");
            });
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Unexpected BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "Unexpected CR/CRLF in " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
            Assert(lines <= maxLines, $"{Path.GetFileName(path)} has {lines} lines (cap {maxLines}).");
            Assert(HasBalancedLexicalBraces(text), $"Unbalanced braces in {Path.GetFileName(path)}.");
            return text;
        }

        private static bool HasBalancedLexicalBraces(string src)
        {
            int depth = 0;
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    int nl = src.IndexOf('\n', i + 2);
                    if (nl < 0) break;
                    i = nl;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    int end = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) return false;
                    i = end + 1;
                    continue;
                }
                if (c == '@' && i + 1 < src.Length && src[i + 1] == '"')
                {
                    i += 2;
                    while (i < src.Length)
                    {
                        if (src[i] == '"')
                        {
                            if (i + 1 < src.Length && src[i + 1] == '"') { i += 2; continue; }
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    while (i < src.Length)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '"') break;
                        i++;
                    }
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < src.Length)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '\'') break;
                        i++;
                    }
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}' && --depth < 0) return false;
            }
            return depth == 0;
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir, "tools", "NativeArenaCli")))
                    return dir;
                DirectoryInfo? parent = Directory.GetParent(dir);
                dir = parent?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + message);
        }
    }
}
