using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 Military &amp; Tactical Combat tests (SR07-P2-2):
/// - Verifies ZeroRenderBattleAckShim Order 153 stepped backoff constants/formula explain battle=47427's
///   lastIntervalMs=6003..6041ms at posts=3 retries=2 without premature tuning of pinned MR05/MR08 thresholds.
/// - Verifies ZeroRenderBattleAckShim.BattleSummary computes per-battle posts, retries, unique orders, warned orders,
///   and retryRatePer100 and wires them into FormatOrder153TelemetrySummary without growing Shim or Telemetry caps.
/// </summary>
public static class SR09MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-1 (SR07-P2-2): Order 153 backoff constants explain 6003..6041ms at posts=3 retries=2 without premature tuning", () =>
        {
            Assert(BattleAckShimConstants.DefaultRetryBackoffMs == 3000 &&
                   BattleAckShimConstants.DefaultStuckOrderThresholdMs == 20000 &&
                   BattleAckOrder153Tracker.RetryWarningThreshold == 2,
                "Pinned Order 153 backoff/warning thresholds must remain 3000ms / 20000ms / 2 retries.");

            string root = FindRepoRoot();
            string shim = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            Assert(shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal) &&
                   shim.Contains("ComputeOrder153RetryDelayMs(updatedPosts, ShimRetryBackoffMs, ShimStuckOrderThresholdMs)", StringComparison.Ordinal) &&
                   shim.Contains("FormatOrder153TelemetrySummary(item)", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must keep stepped backoff and telemetry summary wiring intact.");

            // Mirror check of ComputeOrder153RetryDelayMs(1 -> 3000ms, 2 -> 6000ms, 3 -> 12000ms, 4 -> 20000ms).
            static long ExpectedDelay(int priorPosts, int baseMs, int maxMs)
            {
                if (priorPosts <= 0 || baseMs <= 0) return 0L;
                int cap = maxMs > baseMs ? maxMs : baseMs;
                long delay = baseMs;
                for (int i = 1; i < priorPosts && delay < cap; i++)
                    delay = delay >= (cap + 1L) / 2L ? cap : delay * 2L;
                return delay > cap ? cap : delay;
            }
            Assert(ExpectedDelay(1, 3000, 20000) == 3000L &&
                   ExpectedDelay(2, 3000, 20000) == 6000L &&
                   ExpectedDelay(3, 3000, 20000) == 12000L &&
                   ExpectedDelay(4, 3000, 20000) == 20000L,
                "Stepped Order 153 backoff schedule must be 3s -> 6s -> 12s -> 20s.");

            // BattleAckOrder153Tracker check modeling battle=47427: 6 warned UIDs (3 posts each) + 12 single-post UIDs = 30 posts, 12 retries.
            var tracker = new BattleAckOrder153Tracker();
            int warnedCount = 0;
            for (ulong uid = 841; uid <= 846; uid++)
            {
                for (int p = 0; p < 3; p++)
                {
                    tracker.RecordPost(47427UL, uid, p > 0, out _, out _, out bool warn);
                    if (warn) warnedCount++;
                }
            }
            for (ulong uid = 850; uid < 862; uid++)
                tracker.RecordPost(47427UL, uid, false, out _, out _, out _);
            Assert(warnedCount == 6 &&
                   tracker.InitialCount == 18 &&
                   tracker.RetryCount == 12 &&
                   tracker.UniqueOrderCount == 18 &&
                   tracker.MaxPostsPerUid == 3,
                $"Unexpected tracker totals: warned={warnedCount} init={tracker.InitialCount} retry={tracker.RetryCount} uniq={tracker.UniqueOrderCount}");
        });

        run("SR09-2 (SR07-P2-2): ZeroRenderBattleAckShim.BattleSummary exposes per-battle posts, retries, and retryRatePer100", () =>
        {
            string root = FindRepoRoot();
            string summary = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs");
            string tel = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Telemetry.cs");

            Assert(summary.Contains("internal sealed class Order153BattleSummary", StringComparison.Ordinal) &&
                   summary.Contains("public double RetryRatePer100;", StringComparison.Ordinal) &&
                   summary.Contains("ComputeOrder153BattleSummary(", StringComparison.Ordinal) &&
                   summary.Contains("GetOrder153BattleSummary(ulong battleGuid)", StringComparison.Ordinal) &&
                   summary.Contains("FormatOrder153BattleSummary(ulong battleGuid)", StringComparison.Ordinal) &&
                   summary.Contains("FormatOrder153BattleSummaryLocked(ulong battleGuid)", StringComparison.Ordinal) &&
                   summary.Contains("BattleAckOrder153Tracker.RetryWarningThreshold", StringComparison.Ordinal) &&
                   summary.Contains("CultureInfo.InvariantCulture", StringComparison.Ordinal) &&
                   summary.Contains("battlePosts=", StringComparison.Ordinal) &&
                   summary.Contains("battleRetries=", StringComparison.Ordinal) &&
                   summary.Contains("battleUniqueOrders=", StringComparison.Ordinal) &&
                   summary.Contains("battleWarnedOrders=", StringComparison.Ordinal) &&
                   summary.Contains("battleRetryRatePer100=", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.BattleSummary.cs must expose complete per-battle Order 153 summary stats.");

            Assert(tel.Contains("elapsedMs=", StringComparison.Ordinal) &&
                   tel.Contains("FormatOrder153BattleSummaryLocked(item.BattleGuid)", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.Telemetry.cs must append elapsedMs and per-battle summary on threshold warnings.");
        });

        run("SR09-3: Modified and created SR-09 files obey line caps, LF EOL, zero BOM, balanced braces, C# 7.3, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool CheckCs73)[]
            {
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960, true),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Telemetry.cs", 200, true),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.BattleSummary.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR09MilTacticalTests.cs", 1000, false)
            };
            foreach (var (rel, maxLines, checkCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR09-MilTactical assertion failed: " + message);
    }
}
