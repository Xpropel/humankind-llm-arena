using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-26 Alpha verification suite:
/// - BridgeHttpServer.cs (&lt;= 850L) split to BridgeHttpServer.Transport.cs (&lt;= 300L) with framing
///   helpers moved verbatim and Dispose/ParseBoolQuery/IsObserverCacheOnly/routes retained in primary.
/// - ManualRepository.EstimateTokenWeight matches EstimateTokens ceil across null/empty/ASCII/CJK/mixed
///   and preserves additive linearity for newline-joined segments.
/// - MilitaryPreviewContext.MilitaryRosterReading clarifies unconfirmed LockedByBattle inline on the
///   header when Active battles involving you=0 (MR25-P2-3) without breaking existing substrings.
/// - net472 C# 7.3 hygiene, LF endings, and zero silent catches across all touched Alpha files.
/// </summary>
public static class MR26BridgeSplitAndMilitaryContextTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR26-Alpha-1: BridgeHttpServer split keeps primary <= 850L, Transport <= 300L, proper member placement, and zero PlayerScope/LocalEmpire leaks", () =>
        {
            string root = FindRepoRoot();
            string primaryPath = Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs");
            string transportPath = Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Transport.cs");
            Assert(File.Exists(primaryPath), "Missing BridgeHttpServer.cs.");
            Assert(File.Exists(transportPath), "Missing BridgeHttpServer.Transport.cs.");

            string primaryRaw = File.ReadAllText(primaryPath);
            string transportRaw = File.ReadAllText(transportPath);
            int primaryLines = CountLines(primaryRaw);
            int transportLines = CountLines(transportRaw);

            Assert(primaryLines <= 850, $"BridgeHttpServer.cs must be <= 850 lines (got {primaryLines}).");
            Assert(transportLines <= 300, $"BridgeHttpServer.Transport.cs must be <= 300 lines (got {transportLines}).");

            string primaryCode = StripCommentsAndStrings(primaryRaw);
            string transportCode = StripCommentsAndStrings(transportRaw);

            Assert(primaryCode.Contains("internal sealed partial class BridgeHttpServer", StringComparison.Ordinal),
                "BridgeHttpServer.cs must declare internal sealed partial class BridgeHttpServer.");
            Assert(transportCode.Contains("internal sealed partial class BridgeHttpServer", StringComparison.Ordinal),
                "BridgeHttpServer.Transport.cs must declare internal sealed partial class BridgeHttpServer.");

            foreach (string helper in new[]
                     {
                         "ReadWithTimeoutAsync(",
                         "RunWithTimeoutAsync(",
                         "WriteWithTimeoutAsync(",
                         "TryWriteJsonResponseAsync(",
                         "ReadHttpRequestAsync(",
                         "FindHeaderTerminator("
                     })
            {
                Assert(transportCode.Contains(helper, StringComparison.Ordinal),
                    $"BridgeHttpServer.Transport.cs must define framing helper '{helper}'.");
            }

            foreach (string defSig in new[]
                     {
                         "private static async Task<int> ReadWithTimeoutAsync(",
                         "private static async Task RunWithTimeoutAsync(",
                         "private static Task WriteWithTimeoutAsync(",
                         "private static async Task TryWriteJsonResponseAsync(",
                         "private static async Task<HttpRequestData> ReadHttpRequestAsync(",
                         "private static int FindHeaderTerminator("
                     })
            {
                Assert(!primaryCode.Contains(defSig, StringComparison.Ordinal),
                    $"BridgeHttpServer.cs must no longer define moved framing helper '{defSig}'.");
            }

            foreach (string retained in new[]
                     {
                         "public void Dispose()",
                         "private static bool ParseBoolQuery(",
                         "private static bool IsObserverCacheOnly(",
                         "private (int, string, object) RouteRequest(",
                         "private (int, string, object) RouteInScope("
                     })
            {
                Assert(primaryCode.Contains(retained, StringComparison.Ordinal),
                    $"BridgeHttpServer.cs must retain '{retained}'.");
                Assert(!transportCode.Contains(retained, StringComparison.Ordinal),
                    $"BridgeHttpServer.Transport.cs must not duplicate '{retained}'.");
            }

            Assert(!Regex.IsMatch(primaryCode, @"\bLocalEmpire(Info)?\b") &&
                   !Regex.IsMatch(primaryCode, @"\bEffectMapper\b"),
                "BridgeHttpServer.cs must not reference LocalEmpire/LocalEmpireInfo or EffectMapper.");
            Assert(!Regex.IsMatch(transportCode, @"\bLocalEmpire(Info)?\b") &&
                   !Regex.IsMatch(transportCode, @"\bEffectMapper\b") &&
                   !Regex.IsMatch(transportCode, @"\bSandboxAccess\b") &&
                   !transportCode.Contains("god-view", StringComparison.OrdinalIgnoreCase) &&
                   !transportCode.Contains("spectator", StringComparison.OrdinalIgnoreCase) &&
                   !transportCode.Contains("PlayerScope", StringComparison.Ordinal),
                "BridgeHttpServer.Transport.cs must stay pure low-level TCP/HTTP framing with zero seat/PlayerScope leaks.");
        });

        run("MR26-Alpha-2: ManualRepository.EstimateTokenWeight matches EstimateTokens ceiling and preserves additive newline linearity", () =>
        {
            Assert(ManualRepository.EstimateTokenWeight(null) == 0.0, "null weight must be 0.0.");
            Assert(ManualRepository.EstimateTokenWeight(string.Empty) == 0.0, "empty weight must be 0.0.");
            Assert(ManualRepository.EstimateTokens(null) == 0, "null tokens must be 0.");
            Assert(ManualRepository.EstimateTokens(string.Empty) == 0, "empty tokens must be 0.");

            Assert(ManualRepository.EstimateTokenWeight("abc") == 1.0, "3 ASCII chars must weigh 1.0 (3.0 c/t).");
            Assert(Math.Abs(ManualRepository.EstimateTokenWeight("abcd") - (4.0 / 3.0)) < 1e-12, "4 ASCII chars must weigh 4/3.");
            Assert(ManualRepository.EstimateTokenWeight("汉") == 0.7, "1 CJK char must weigh 0.7.");
            Assert(Math.Abs(ManualRepository.EstimateTokenWeight("汉a") - (31.0 / 30.0)) < 1e-12, "Mixed CJK and ASCII input must weigh 31/30.");

            string[] samples =
            {
                "",
                "a",
                "abcd",
                "Turn 420: Move army 42 to hex (10, 5).",
                "汉",
                "你好世界",
                "文明6/Humankind 时代演进与城市规划 v0.6.20",
                "Mixed \u4E00 boundary \u9FFF and \u3000 symbol"
            };
            foreach (string s in samples)
            {
                double weight = ManualRepository.EstimateTokenWeight(s);
                int expected = (int)Math.Ceiling(weight);
                int actual = ManualRepository.EstimateTokens(s);
                Assert(actual == expected,
                    $"EstimateTokens('{s}')={actual} != Ceiling(EstimateTokenWeight)={expected} (w={weight:R}).");
            }

            (string A, string B)[] pairs =
            {
                ("hello", "world"),
                ("你好世界", "测试文本"),
                ("Turn 420: 建筑/科技!", "Move army 42 to hex (10,5) 进攻"),
                ("", "abc"),
                ("a", ""),
                (new string('汉', 37), string.Concat(System.Linq.Enumerable.Repeat("ASCII_12345", 11)))
            };
            foreach (var (a, b) in pairs)
            {
                double combinedWeight = ManualRepository.EstimateTokenWeight(a)
                                        + ManualRepository.EstimateTokenWeight(b)
                                        + ManualRepository.NonCjkTokenWeight;
                int lhs = (int)Math.Ceiling(combinedWeight);
                int rhs = ManualRepository.EstimateTokens(a + "\n" + b);
                Assert(lhs == rhs,
                    $"Additive linearity mismatch for ({a.Length},{b.Length}): Ceiling(w(a)+w(b)+1/3)={lhs} vs EstimateTokens(a+'\\n'+b)={rhs}.");
            }
        });

        run("MR26-Alpha-3: MilitaryPreviewContext clarifies unconfirmed LockedByBattle inline when Active battles involving you=0 (MR25-P2-3)", () =>
        {
            static EmpireCompleteHumanView BuildView(int seat, bool locked, bool participating)
            {
                var view = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState { EmpireIndex = seat },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmiesTotalCount = 1,
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new ArmyCompleteState
                            {
                                ArmyGuid = 9001UL,
                                OwnerEmpireIndex = seat,
                                OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = locked }
                            }
                        },
                        ActiveBattles = new List<BattleCompleteState>()
                    }
                };
                if (participating)
                {
                    view.Military.ActiveBattles.Add(new BattleCompleteState
                    {
                        BattleGuid = 47373UL,
                        AttackerEmpireIndex = seat,
                        DefenderEmpireIndex = 0,
                        IsFinished = false,
                        BattleState = BattleActionPolicy.StateConfirmation
                    });
                }
                return view;
            }

            string lockedRoster = EnginePanelInspector.MilitaryRosterReading(BuildView(seat: 1, locked: true, participating: false));
            int zeroIdx = lockedRoster.IndexOf("Active battles involving you=0", StringComparison.Ordinal);
            int inlineIdx = lockedRoster.IndexOf("confirmed/tracked only; unconfirmed LockedByBattle present", StringComparison.Ordinal);
            int deployIdx = lockedRoster.IndexOf("Deployment or unit input phases for you=0", StringComparison.Ordinal);
            Assert(zeroIdx >= 0 && inlineIdx > zeroIdx && deployIdx > inlineIdx,
                $"Locked roster must clarify unconfirmed LockedByBattle inline immediately after '=0':\n{lockedRoster}");
            Assert(lockedRoster.Contains("IsLockedByBattle=true", StringComparison.Ordinal) &&
                   lockedRoster.Contains("unconfirmed Confirmation battle", StringComparison.Ordinal) &&
                   lockedRoster.Contains("army_upkeep(op=\"reinforce\"/\"move_reinforce\")", StringComparison.Ordinal),
                $"Locked roster must preserve Confirmation and army_upkeep hints:\n{lockedRoster}");

            string unlockedRoster = EnginePanelInspector.MilitaryRosterReading(BuildView(seat: 1, locked: false, participating: false));
            Assert(unlockedRoster.Contains("Active battles involving you=0 |", StringComparison.Ordinal) &&
                   !unlockedRoster.Contains("LockedByBattle", StringComparison.Ordinal) &&
                   !unlockedRoster.Contains("confirmed/tracked only", StringComparison.Ordinal),
                $"Unlocked roster must not emit LockedByBattle disclaimer:\n{unlockedRoster}");

            string participatingRoster = EnginePanelInspector.MilitaryRosterReading(BuildView(seat: 1, locked: true, participating: true));
            Assert(participatingRoster.Contains("Active battles involving you=1 |", StringComparison.Ordinal) &&
                   !participatingRoster.Contains("confirmed/tracked only", StringComparison.Ordinal),
                $"Participating roster must not emit unconfirmed zero-battle disclaimer:\n{participatingRoster}");
        });

        run("MR26-Alpha-4: net472 C# 7.3 hygiene, LF line endings, and zero silent catches across touched Alpha files", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool StrictCs73)[]
            {
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 850, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.Transport.cs", 300, true),
                ("src/HumankindArena.CliHost/ManualRepository.cs", 200, false),
                ("src/HumankindArena.CliHost/Panels/MilitaryPreviewContext.cs", 200, false),
                ("src/HumankindArena.Orchestrator/Tests/MR26BridgeSplitAndMilitaryContextTests.cs", 1000, false)
            };

            foreach (var (rel, maxLines, strictCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing expected file: {rel}");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{rel} must preserve LF line endings (found CR).");
                int lines = CountLines(raw);
                Assert(lines <= maxLines, $"{rel} exceeds line cap {maxLines} (got {lines}).");
                Assert(!HasSilentCatch(raw), $"{rel} contains a silent/empty catch block.");

                if (strictCs73)
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("double.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("MathF", StringComparison.Ordinal),
                        $"{rel} must not use .NET Core-only APIs in net472.");
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                        $"{rel} must not use C# 9 'is not' in net472.");
                    Assert(!Regex.IsMatch(code, @"\bnew\s*\(\s*\)"),
                        $"{rel} must not use C# 9 target-typed 'new()' in net472.");
                    Assert(!Regex.IsMatch(code, @"\busing\s+var\b"),
                        $"{rel} must not use C# 8 'using var' in net472.");
                    Assert(!Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"{rel} must not use C# 8 switch expressions in net472.");
                    Assert(!Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\r\n;]+;\s*$"),
                        $"{rel} must not use C# 10 file-scoped namespace in net472.");
                }
            }
        });
    }

    private static int CountLines(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return 0;
        return raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static bool HasSilentCatch(string rawSource)
    {
        string noComments = Regex.Replace(rawSource, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        var silent = new Regex(
            @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
            RegexOptions.Singleline);
        return silent.IsMatch(noComments);
    }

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
            throw new InvalidOperationException("MR26-Alpha assertion failed: " + message);
    }
}
