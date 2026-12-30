using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 fixes for <c>#525</c> <c>CS8604</c> + Observer <c>CaseRecordingPort</c> / <c>ChroniclePort</c> P1 parity:
/// - <c>ITurnToolHandler.cs</c>: null-guards <c>after.Economy</c> before <c>TreasuryReading.Upkeep</c>.
/// - <c>CaseRecordingPort.cs</c>: <c>ReadSortedSeatList</c> rejects non-int / negative entries (<c>[1,true]</c>, <c>["x"]</c>),
///   <c>FilterPublicToolEvents</c> excludes <c>send_message</c>, exposes <c>RunCli(string[])</c>.
/// - <c>ChroniclePort.cs</c>: <c>Identity</c> rejects missing/non-array <c>Failures</c>, anchors <c>SafeCultureRegex</c>
///   with <c>\z</c>, uses <c>double</c> in <c>IsTruthy</c>, exposes <c>RunCli(string[])</c>.
/// </summary>
public static class SR24MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-MN-1: ITurnToolHandler handles null after.Economy cleanly on mid-turn army loss alert (CS8604)", () =>
        {
            var before = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", GameId = "sr24-mn", LoadId = "sr24-l",
                    EmpireIndex = 1, NumberOfMajorEmpires = 4, Turn = 148, SandboxFrame = 100, IsAlive = true
                },
                Economy = new EconomyAndResourcesState { UnitCollectionUpkeep = 8f },
                Military = new()
                {
                    OwnArmies =
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 3625UL, OwnerEmpireIndex = 1, Column = 68, Row = 18, CombatStrengthExact = 248m,
                            Units = { new UnitCompleteState { UnitGuid = 1UL } }
                        }
                    }
                }
            };
            var ctx = new ToolSessionContext(148, 1, new ArenaMatchConfig(), null!, null!, null!);
            ctx.SeedMidTurnAlertBaseline(before);

            var afterNullEco = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", GameId = "sr24-mn", LoadId = "sr24-l",
                    EmpireIndex = 1, NumberOfMajorEmpires = 4, Turn = 148, SandboxFrame = 101, IsAlive = true
                },
                Economy = null!,
                Military = new()
            };
            string alert = ctx.BuildSimultaneousMidTurnAlertIfChanged(afterNullEco);
            Assert(alert.Contains("OWN ARMY LOST ALERT", StringComparison.Ordinal) &&
                   alert.Contains("UnitUpkeep=unknown/t", StringComparison.Ordinal),
                $"Expected UnitUpkeep=unknown/t when after.Economy is null:\n{alert}");
        });

        run("SR24-MN-2: CaseRecordingPort rejects non-int seats, excludes send_message, and exposes RunCli", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/CaseRecordingPort.cs");
            Assert(src.Contains("\"send_message\"", StringComparison.Ordinal) &&
                   src.Contains("ExcludedPublicTools.Contains(toolName)", StringComparison.Ordinal),
                "FilterPublicToolEvents must exclude send_message.");
            Assert(src.Contains("private static List<long>? ReadSortedSeatList(JsonArray arr)", StringComparison.Ordinal) &&
                   src.Contains("if (!ObserverJson.IsExactInt(item, out long seat) || seat < 0)", StringComparison.Ordinal) &&
                   src.Contains("return null;", StringComparison.Ordinal) &&
                   src.Contains("if (expectedSeats == null || expectedSeats.Count == 0) return null;", StringComparison.Ordinal) &&
                   src.Contains("if (actualSeats == null || !expectedSeats.SequenceEqual(actualSeats))", StringComparison.Ordinal),
                "ReadSortedSeatList must fail closed on non-int/bool/string/negative seat entries.");
            Assert(src.Contains("internal static int RunCli(string[] args)", StringComparison.Ordinal),
                "CaseRecordingPort must expose RunCli(string[] args).");
        });

        run("SR24-MN-3: ChroniclePort rejects missing/non-array Failures, anchors culture regex with \\z, and exposes RunCli", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/ChroniclePort.cs");
            Assert(src.Contains(@"^[a-zA-Z0-9_. -]{1,96}\z", StringComparison.Ordinal) &&
                   !src.Contains(@"^[a-zA-Z0-9_. -]{1,96}$", StringComparison.Ordinal),
                "SafeCultureRegex must use \\z.");
            Assert(src.Contains("rec.TryGetPropertyValue(\"Failures\", out JsonNode? failuresNode) &&", StringComparison.Ordinal) &&
                   src.Contains("failuresNode is JsonArray failures &&", StringComparison.Ordinal) &&
                   src.Contains("failures.Count == 0,", StringComparison.Ordinal) &&
                   !src.Contains("failures == null || failures.Count == 0", StringComparison.Ordinal),
                "ChroniclePort.Identity must reject missing and non-array Failures.");
            Assert(src.Contains("if (ObserverJson.IsNumber(node, out _, out double dbl)) return dbl != 0d;", StringComparison.Ordinal) &&
                   src.Contains("internal static int RunCli(string[] args)", StringComparison.Ordinal),
                "ChroniclePort must avoid decimal overflow in IsTruthy and expose RunCli(string[] args).");
        });

        run("SR24-MN-4: Touched SR-24 files obey line caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/ITurnToolHandler.cs", 1000),
                ("tools/Observer/Src/CaseRecordingPort.cs", 500),
                ("tools/Observer/Src/ChroniclePort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR24MinorNavalTests.cs", 1000)
            };
            foreach (var f in files)
            {
                string full = Path.Combine(root, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), f.Rel + " has UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), f.Rel + " contains CR.");
                string text = Encoding.UTF8.GetString(bytes);
                int lines = CountLines(text);
                Assert(lines > 0 && lines <= f.MaxLines, $"{f.Rel} has {lines} lines (cap {f.MaxLines}).");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, f.Rel + " has unbalanced braces.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal) || f.Rel.EndsWith("ITurnToolHandler.cs", StringComparison.Ordinal),
                    f.Rel + " uses .GetValueOrDefault().");
                Assert(!Regex.IsMatch(code, @"(?<!Try)GetValue<(?:int|long|double|decimal|bool|JsonElement)>\("),
                    f.Rel + " uses unsafe GetValue<T>().");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), f.Rel + " contains secret prefix.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR24-MinorNaval assertion failed: " + message);
    }
}
