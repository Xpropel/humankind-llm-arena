using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-24 ScenarioBank crossover test-port retargeting suite:
    /// - SR24-SocDiplo-1: SbTestCrossoverPort (Part2/Part3/Part4) and SbTestCrossover20Port delegate directly to production CrossoverPort APIs with zero stale clones remaining.
    /// - SR24-SocDiplo-2: Restored #517 assertions (RepeatedByTool.Count == 1, bool-as-seat Players check, Mixed provider message, LoadProfileTemplates, full-disk 3-arm CompareArms, ResultsPort.AttachCrossover, ResultsPort.Render HTML secret-free check).
    /// - SR24-SocDiplo-3: Line-cap (&lt;=500L ports, &lt;=1000L test), pure-LF, zero-BOM, balanced delimiters, secret-free, and strict purity across SR-24 owned files.
    /// </summary>
    public static class SR24SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR24-SocDiplo-1: Crossover test ports retargeted directly onto production CrossoverPort with stale clones deleted", () =>
            {
                string repo = FindRepoRoot();
                string p1 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverPort.cs");
                string p2 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverPort.Part2.cs");
                string p3 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverPort.Part3.cs");
                string p4 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverPort.Part4.cs");
                string x20 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossover20Port.cs");

                Assert(p1.Contains("CrossoverPort.Choices(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.ValidateProfile(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.ProfileSignatures(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.CheckPair(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.OpeningRequest(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.ConfirmJsonCalls(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.ValidBuild(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.BuildHistory(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.Envelope(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.CompleteSum(", StringComparison.Ordinal) &&
                       p1.Contains("CrossoverPort.ValidateManifest(", StringComparison.Ordinal),
                    "SbTestCrossoverPort must invoke production CrossoverPort APIs directly.");

                Assert(!p2.Contains("internal static JsonObject ValidateManifest(", StringComparison.Ordinal) &&
                       !p2.Contains("internal static string ValidateProfile(", StringComparison.Ordinal) &&
                       !p2.Contains("internal static Dictionary<string, Dictionary<int, string>> Choices(", StringComparison.Ordinal) &&
                       !p3.Contains("internal static JsonObject CompareArms(", StringComparison.Ordinal) &&
                       !p3.Contains("internal static bool RecordedInputs(", StringComparison.Ordinal) &&
                       !p4.Contains("internal static bool ValidBuild(", StringComparison.Ordinal) &&
                       !p4.Contains("internal static List<string>? BuildHistory(", StringComparison.Ordinal) &&
                       !p4.Contains("internal static void ConfirmJsonCalls(", StringComparison.Ordinal),
                    "Stale cloned CrossoverPort helpers must remain deleted from Part2/Part3/Part4.");

                Assert(x20.Contains("CrossoverPort.CompareArms(", StringComparison.Ordinal) &&
                       x20.Contains("CrossoverPort.OpeningRequest(", StringComparison.Ordinal) &&
                       x20.Contains("CrossoverPort.TransportRecord(", StringComparison.Ordinal) &&
                       x20.Contains("CrossoverPort.RecordedInputs(", StringComparison.Ordinal) &&
                       x20.Contains("CrossoverPort.TurnCallStride(", StringComparison.Ordinal) &&
                       x20.Contains("CrossoverPort.ProfileSignatures(", StringComparison.Ordinal) &&
                       !x20.Contains("SbTestCrossoverPort.CompareArms(", StringComparison.Ordinal) &&
                       !x20.Contains("SbTestCrossoverPort.RecordedInputs(", StringComparison.Ordinal),
                    "SbTestCrossover20Port must invoke production CrossoverPort APIs directly.");
            });

            run("SR24-SocDiplo-2: Restored #517 assertions across Crossover, MultiModel, and R24CrossoverResults ports", () =>
            {
                string repo = FindRepoRoot();
                string p1 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverPort.cs");
                string mm = ReadRel(repo, "tools/ScenarioBank/Src/SbTestCrossoverMultiModelPort.cs");
                string r24 = ReadRel(repo, "tools/ScenarioBank/Src/SbTestR24CrossoverResultsPort.cs");

                Assert(p1.Contains("res.RepeatedByTool.Count == 1", StringComparison.Ordinal) &&
                       p1.Contains("new JsonArray(1, true)", StringComparison.Ordinal) &&
                       p1.Contains("ExpectFailMsg(() => CrossoverPort.Envelope(tmp, normDefault), \"Mixed provider\"", StringComparison.Ordinal),
                    "SbTestCrossoverPort must assert RepeatedByTool.Count == 1, bool-as-seat rejection, and Mixed provider error text.");

                Assert(mm.Contains("CrossoverPort.LoadProfileTemplates(", StringComparison.Ordinal) &&
                       mm.Contains("CrossoverPort.CompareArms(", StringComparison.Ordinal) &&
                       mm.Contains("\"secret-prompt\"", StringComparison.Ordinal),
                    "SbTestCrossoverMultiModelPort must test LoadProfileTemplates, full-disk CompareArms, and secret-prompt non-leak.");

                Assert(r24.Contains("CrossoverPort.CompareArms(", StringComparison.Ordinal) &&
                       r24.Contains("ResultsPort.AttachCrossover(", StringComparison.Ordinal) &&
                       r24.Contains("ResultsPort.Render(", StringComparison.Ordinal) &&
                       r24.Contains("\"secret-prompt\"", StringComparison.Ordinal),
                    "SbTestR24CrossoverResultsPort must test CompareArms -> AttachCrossover -> Render HTML secret-free output.");
            });

            run("SR24-SocDiplo-3: Owned SR-24 files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("tools/ScenarioBank/Src/SbTestCrossoverPort.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestCrossoverPort.Part2.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestCrossoverPort.Part3.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestCrossoverPort.Part4.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestCrossover20Port.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestCrossoverMultiModelPort.cs", 500),
                    ("tools/ScenarioBank/Src/SbTestR24CrossoverResultsPort.cs", 500),
                    ("src/HumankindArena.Orchestrator/Tests/SR24SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "unsafe-getvalue", Rx: new Regex(@"\.GetValue<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>\(")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    string negAssign = "= " + "-1";
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static string ReadRel(string repo, string rel) =>
            File.ReadAllText(Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar)), Utf8NoBom);

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
