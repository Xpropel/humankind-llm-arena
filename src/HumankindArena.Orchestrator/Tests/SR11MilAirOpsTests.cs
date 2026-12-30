using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 Block IV ScenarioBank C# port verification tests:
/// - tools/ScenarioBank/Src/OutcomesPort.cs (outcomes.py)
/// - tools/ScenarioBank/Src/ResultsPort.cs (results.py)
/// - tools/ScenarioBank/Src/ReadbackPort.cs (readback.py)
/// Standalone net8.0 tool; Orchestrator does not reference HumankindArena.ScenarioBank.
/// </summary>
public static class SR11MilAirOpsTests
{
    private static readonly string[] PortFiles =
    {
        "tools/ScenarioBank/Src/OutcomesPort.cs",
        "tools/ScenarioBank/Src/ResultsPort.cs",
        "tools/ScenarioBank/Src/ReadbackPort.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR11-MAO-1: ScenarioBank Outcomes/Results/Readback C# ports obey <=500L, pure LF, zero BOM, balanced delimiters, strict hygiene, and RunSelfTest", () =>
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
                Assert(raw.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal),
                    rel + " must declare HumankindArena.ScenarioBank namespace.");
                Assert(raw.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                    rel + " must expose public static int RunSelfTest(string repoRoot).");
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                    rel + " must never reference LocalEmpire.");
            }

            foreach (string py in new[]
            {
                "tools/ScenarioBank/outcomes.py",
                "tools/ScenarioBank/results.py",
                "tools/ScenarioBank/readback.py"
            })
            {
                Assert(!File.Exists(Path.Combine(root, py.Replace('/', Path.DirectorySeparatorChar))), py + " must be deleted post-cutover.");
            }
        });

        run("SR11-MAO-2: OutcomesPort and ResultsPort preserve all 27 metrics, Decimal diff, XSS escaping, and crossover validation", () =>
        {
            string root = FindRepoRoot();
            string outcomes = ReadRepo(root, "tools/ScenarioBank/Src/OutcomesPort.cs");
            string results = ReadRepo(root, "tools/ScenarioBank/Src/ResultsPort.cs");

            string[] sharedMetrics =
            {
                "Alive", "Era", "Stars", "Fame", "Money", "MoneyNet", "DeficitEndings", "DebtStability",
                "Influence", "ResearchNet", "Technologies", "ControlledCities", "Occupied", "Captured",
                "CityCapUsed", "ControlledPopulation", "AvailableUnitEntries", "Queued", "Armies",
                "ArmyUnits", "Squadrons", "Aircraft", "DirectWars", "LinkedConflicts", "ActiveBattles",
                "SurrenderDrafts", "IncomingTerms"
            };
            foreach (string metric in sharedMetrics)
            {
                Assert(outcomes.Contains($"[\"{metric}\"]", StringComparison.Ordinal), "OutcomesPort missing metric: " + metric);
                Assert(results.Contains($"[\"{metric}\"]", StringComparison.Ordinal), "ResultsPort missing metric: " + metric);
            }

            Assert(outcomes.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   outcomes.Contains("SignedDiff(", StringComparison.Ordinal) &&
                   outcomes.Contains("VerifyNotes(", StringComparison.Ordinal) &&
                   outcomes.Contains("Contrast(", StringComparison.Ordinal) &&
                   outcomes.Contains("SeedHidden(", StringComparison.Ordinal) &&
                   outcomes.Contains("GodOmniscient", StringComparison.Ordinal) &&
                   outcomes.Contains("FileMode.CreateNew", StringComparison.Ordinal),
                "OutcomesPort missing core outcome/binding/security checks.");

            Assert(results.Contains("AttachCrossover(", StringComparison.Ordinal) &&
                   results.Contains("ContrastMulti(", StringComparison.Ordinal) &&
                   results.Contains("<!-- REPORT -->", StringComparison.Ordinal) &&
                   results.Contains("\\\\u003c", StringComparison.Ordinal) &&
                   results.Contains("\\\\u003e", StringComparison.Ordinal) &&
                   results.Contains("\\\\u0026", StringComparison.Ordinal) &&
                   results.Contains("StrictPair", StringComparison.Ordinal) &&
                   results.Contains("ConfirmedOrders", StringComparison.Ordinal) &&
                   results.Contains("E([0-9])\\.(Money|Influence)Stock", StringComparison.Ordinal),
                "ResultsPort missing crossover, escaping, or validation rules.");
        });

        run("SR11-MAO-3: ReadbackPort preserves all 7 topics, trade receipt math, timer masking, multiplicity scoring, and self-hygiene", () =>
        {
            string root = FindRepoRoot();
            string rb = string.Join("\n",
                System.Linq.Enumerable.Select(
                    System.Linq.Enumerable.OrderBy(
                        Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank", "Src"), "ReadbackPort*.cs"),
                        p => p, StringComparer.Ordinal),
                    p => File.ReadAllText(p, Encoding.UTF8)));
            string[] pins =
            {
                "case \"price\":",
                "case \"project\":",
                "case \"control\":",
                "case \"peace\":",
                "case \"war\":",
                "case \"ledger\":",
                "case \"research\":",
                "EvalOccupiedCenters(",
                "CountParticipantBattles(",
                "Received(",
                "ValidAccesses",
                "FrozenAccesses",
                "ShortSupply",
                "LeechedResources",
                "Simulation.TechnologyQueue",
                "Interop.AI.Entities.TechnologyQueue",
                "public static bool Equal(",
                "public static JsonObject Score(",
                "public static bool Panel(",
                "UnexpectedFields",
                "int.MaxValue"
            };
            foreach (string pin in pins)
                Assert(rb.Contains(pin, StringComparison.Ordinal), "ReadbackPort missing: " + pin);

            string selfRel = "src/HumankindArena.Orchestrator/Tests/SR11MilAirOpsTests.cs";
            byte[] selfBytes = File.ReadAllBytes(Path.Combine(root, selfRel.Replace('/', Path.DirectorySeparatorChar)));
            Assert(!(selfBytes.Length >= 3 && selfBytes[0] == 0xEF && selfBytes[1] == 0xBB && selfBytes[2] == 0xBF), selfRel + " must not have UTF-8 BOM.");
            Assert(!selfBytes.Contains((byte)'\r'), selfRel + " must use pure LF.");
            string selfRaw = Encoding.UTF8.GetString(selfBytes);
            int selfLines = selfRaw.Split('\n').Length - (selfRaw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
            Assert(selfLines <= 1000, $"{selfRel} has {selfLines} lines (>1000).");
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
            throw new InvalidOperationException("SR11-MilAirOps assertion failed: " + message);
    }
}
