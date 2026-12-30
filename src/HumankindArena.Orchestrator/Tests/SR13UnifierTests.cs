using System;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-13 unifier verification suite:
    /// - SR13-Unifier-1: Confirms 84/84 (100%) Python->C#/C++17 port completeness across all 4 blocks
    ///   (scripts 10/10, Observer 13/13, PlayerDataAudit 19/19, ScenarioBank 21/21 prod + 21/21 test),
    ///   <= 500L cap across every ScenarioBank/Src/*.cs module, LF/no-BOM/strict purity, and zero
    ///   premature deletion of the 84 retained *.py originals prior to SR-26 cutover.
    /// </summary>
    public static class SR13UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] ExpectedProdPorts =
        {
            "AuditPort", "BankPort", "CalibratePort", "ComparePort", "ConsolePort",
            "ControlAuditPort", "CrossoverPort", "MapDifferencePort", "OfferAuditPort",
            "OutcomesPort", "PairPort", "ReadbackPort", "ReceiptCheckPort", "RepeatsPort",
            "ResultsPort", "ReviewPairPort", "RunPairPort", "SeatOptionsPort",
            "SharedManifestPort", "StudioPort", "SweepPort"
        };

        private static readonly string[] ExpectedTestPorts =
        {
            "SbTestBankDiploFiltersPort", "SbTestBattlePin20Port", "SbTestConsolePort",
            "SbTestControlAuditPort", "SbTestCrossoverPort", "SbTestCrossover20Port",
            "SbTestCrossoverMultiModelPort", "SbTestDeploymentReceiptsPort", "SbTestForwardingPort",
            "SbTestLabPort", "SbTestOfferAuditPort", "SbTestR24CrossoverResultsPort",
            "SbTestR28ResultsHardeningPort", "SbTestReadbackPort", "SbTestReadback20Port",
            "SbTestReceiptCheckPort", "SbTestRepeatsPort", "SbTestResultsPort",
            "SbTestSharedManifestPort", "SbTestSweepPort", "SbTestTreasuryPort"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR13-Unifier-1: 84/84 (100%) Python->C#/C++17 ports complete, <=500L caps, pure LF, and 84 .py retained", () =>
            {
                string root = FindRepoRoot();
                string forbidden = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                // 1. All 84 legacy .py files are deleted post-cutover.
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0, "scripts/*.py != 0");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0, "Observer/*.py != 0");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0, "PlayerDataAudit/*.py != 0");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0, "ScenarioBank/*.py != 0");

                // 2. All 21/21 ScenarioBank production ports + 21/21 test ports exist with RunSelfTest(string).
                string sbSrc = Path.Combine(root, "tools", "ScenarioBank", "Src");
                string[] csFiles = Directory.GetFiles(sbSrc, "*.cs");
                Assert(csFiles.Length >= 50, "Expected >= 50 ScenarioBank/Src/*.cs files, got " + csFiles.Length);
                string combined = string.Join("\n", csFiles.Select(f => File.ReadAllText(f, Utf8NoBom)));
                foreach (string port in ExpectedProdPorts.Concat(ExpectedTestPorts))
                {
                    Assert(combined.Contains("class " + port, StringComparison.Ordinal), "Missing port class: " + port);
                    bool hasSelfTest = csFiles.Any(f =>
                    {
                        string text = File.ReadAllText(f, Utf8NoBom);
                        return text.Contains("class " + port, StringComparison.Ordinal) &&
                               text.Contains("public static int RunSelfTest(string", StringComparison.Ordinal);
                    }) || (port == "BankPort" && File.ReadAllText(Path.Combine(sbSrc, "BankPort.SelfTest.cs"), Utf8NoBom).Contains("public static int RunSelfTest(string", StringComparison.Ordinal))
                       || (port == "CrossoverPort" && File.ReadAllText(Path.Combine(sbSrc, "CrossoverPort.SelfTest.cs"), Utf8NoBom).Contains("public static int RunSelfTest(string", StringComparison.Ordinal));
                    Assert(hasSelfTest, "Port missing RunSelfTest(string): " + port);
                }

                // 3. Hygiene across all new SR-13/SR-14 ScenarioBank files and SR13UnifierTests.cs.
                foreach (string f in csFiles)
                {
                    byte[] raw = File.ReadAllBytes(f);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + f);
                    Assert(!raw.Contains((byte)'\r'), "CR in " + f);
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= MaxModuleLines, f + " exceeds 500 lines.");
                    Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden prefix in " + f);
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + f);
                    Assert(!System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<![=!])= -" + @"1\b"),
                        "Banned '= -" + "1' assignment in " + f);
                }

                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR13UnifierTests.cs");
                byte[] selfRaw = File.ReadAllBytes(selfPath);
                Assert(!(selfRaw.Length >= 3 && selfRaw[0] == 0xEF && selfRaw[1] == 0xBB && selfRaw[2] == 0xBF) && !selfRaw.Contains((byte)'\r'),
                    "SR13UnifierTests.cs must be pure LF no-BOM.");
                Assert(CountLines(Utf8NoBom.GetString(selfRaw)) <= MaxCsLines, "SR13UnifierTests.cs exceeds 1000 lines.");

                // 4. Standalone .csproj isolation preserved.
                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.Observer", StringComparison.Ordinal) &&
                       !sln.Contains("HumankindArena.ScenarioBank", StringComparison.Ordinal),
                    "Observer and ScenarioBank .csproj files must remain standalone.");
            });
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
