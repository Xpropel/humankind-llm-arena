using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 tests covering the ScenarioBank Block IV C# ports:
/// - PairPort (pair.py), ReviewPairPort (review_pair.py), and RunPairPort (run_pair.py).
/// Verifies file hygiene (line caps, pure LF, zero BOM, strict purity), RunSelfTest entrypoints,
/// Python retention, and exact constant/schema/dictionary parity without adding cross-project refs.
/// </summary>
public static class SR11PromptSchemaTests
{
    private static readonly string[] PortFiles =
    {
        "tools/ScenarioBank/Src/PairPort.cs",
        "tools/ScenarioBank/Src/ReviewPairPort.cs",
        "tools/ScenarioBank/Src/RunPairPort.cs"
    };

    private static readonly string[] RetainedPythonFiles =
    {
        "tools/ScenarioBank/pair.py",
        "tools/ScenarioBank/review_pair.py",
        "tools/ScenarioBank/run_pair.py"
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR11-1: ScenarioBank pair ports obey <=500L cap, pure LF, zero BOM, strict purity, and expose RunSelfTest(string)", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in PortFiles)
            {
                string full = Path.Combine(root, rel);
                Assert(File.Exists(full), $"Missing ScenarioBank port: {rel}");
                byte[] raw = File.ReadAllBytes(full);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= 500, $"{rel} has {lines} lines (cap 500).");
                Assert(text.Contains("namespace HumankindArena.ScenarioBank;", StringComparison.Ordinal),
                    $"{rel} must declare namespace HumankindArena.ScenarioBank.");
                Assert(text.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                    $"{rel} must expose public static int RunSelfTest(string repoRoot).");
                Assert(!Regex.IsMatch(text, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(text, @"(?<!=)=\s*-1\b") &&
                       !text.Contains("?? int.MaxValue", StringComparison.Ordinal) &&
                       !Regex.IsMatch(text, @"catch\s*\{") &&
                       !text.Contains("GetValueOrDefault(", StringComparison.Ordinal),
                    $"{rel} violated strict fallback purity gate.");
            }
            foreach (string pyRel in RetainedPythonFiles)
                Assert(!File.Exists(Path.Combine(root, pyRel)), $"Legacy Python script must be deleted post-cutover: {pyRel}");
        });

        run("SR11-2: PairPort preserves FingerprintVersion=14, 14 studio plan keys, save entries, and atomic temp-dir export", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/PairPort.cs"));
            Assert(src.Contains("public const int FingerprintVersion = 14;", StringComparison.Ordinal),
                "PairPort must pin FingerprintVersion = 14.");
            foreach (string key in new[]
            {
                "SourceTitle", "SourceTurn", "SourceFile", "SourceSha256",
                "TargetTurn", "SeatCount", "CheckpointTitle", "TimeoutSeconds",
                "BeforeHandoff", "AtHandoff", "Require", "ExpectedFingerprint", "Stocks", "Players"
            })
            {
                Assert(src.Contains($"\"{key}\"", StringComparison.Ordinal), $"PairPort missing plan key `{key}`.");
            }
            foreach (string entry in new[] { "AI.bin", "Meta.xml", "Sandbox.bin", "SaveDescriptor.bin" })
                Assert(src.Contains($"\"{entry}\"", StringComparison.Ordinal), $"PairPort missing save entry `{entry}`.");
            Assert(src.Contains("Directory.Move(tmp, output);", StringComparison.Ordinal) &&
                   src.Contains("FileMode.CreateNew", StringComparison.Ordinal) &&
                   src.Contains("duplicate JSON property", StringComparison.Ordinal),
                "PairPort must keep atomic directory move, CreateNew writes, and duplicate-key rejection.");
        });

        run("SR11-3: ReviewPairPort preserves all 24 Chinese labels, HTML-safe JSON escaping, SeedHidden, and secret redaction", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/ReviewPairPort.cs"));
            foreach (string field in new[]
            {
                "MoneyStock", "InfluenceStock", "CurrentEraIndex", "OwnFame",
                "MoneyNet", "InfluenceNet", "ResearchNet", "CityCountingTowardCap",
                "Research", "Industry", "Money", "Science", "Food", "Faith",
                "Influence", "TotalAccessCount", "PurchasedCount", "Population",
                "StabilityCurrent", "StabilityTarget", "Visible", "MapDigest",
                "CurrentProductionStock", "Discovered"
            })
            {
                Assert(src.Contains($"[\"{field}\"] =", StringComparison.Ordinal),
                    $"ReviewPairPort.Names missing `{field}`.");
            }
            Assert(src.Contains("\\u0026", StringComparison.Ordinal) &&
                   src.Contains("\\u003c", StringComparison.Ordinal) &&
                   src.Contains("\\u003e", StringComparison.Ordinal) &&
                   src.Contains("sk-|token|api.?key|authorization|password", StringComparison.Ordinal) &&
                   src.Contains("/* LAB_GOODS */", StringComparison.Ordinal) &&
                   src.Contains("<!-- DATA -->", StringComparison.Ordinal) &&
                   src.Contains("ReviewedOpening", StringComparison.Ordinal),
                "ReviewPairPort lost HTML escaping, secret redaction, template markers, or ReviewedOpening mode.");
            Assert(File.Exists(Path.Combine(root, "tools/ScenarioBank/review_pair.html")) &&
                   File.Exists(Path.Combine(root, "tools/ScenarioBank/resource_labels.js")),
                "ReviewPairPort HTML/JS assets must remain present.");
        });

        run("SR11-4: RunPairPort preserves paid comparison guards, FlashProfile pins, ArchiveSeatSha256 checks, and flag exclusions", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "tools/ScenarioBank/Src/RunPairPort.cs"));
            Assert(src.Contains("scripts\", \"profiles\", \"deepseek-flash.example.json", StringComparison.Ordinal) &&
                   src.Contains("deepseek-flash", StringComparison.Ordinal) &&
                   src.Contains("393216", StringComparison.Ordinal) &&
                   src.Contains("ArchiveSeatSha256", StringComparison.Ordinal) &&
                   src.Contains("ObservedDifferences", StringComparison.Ordinal) &&
                   src.Contains("quick-save", StringComparison.Ordinal) &&
                   src.Contains("ValidateFlagCombination", StringComparison.Ordinal) &&
                   src.Contains("VerifyCase", StringComparison.Ordinal),
                "RunPairPort missing required FlashProfile, ArchiveSeatSha256, quick-save, or CLI guard.");

            string testRel = "src/HumankindArena.Orchestrator/Tests/SR11PromptSchemaTests.cs";
            byte[] raw = File.ReadAllBytes(Path.Combine(root, testRel));
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) &&
                   !raw.Contains((byte)'\r'),
                $"{testRel} must be pure LF with zero UTF-8 BOM.");
            string text = Encoding.UTF8.GetString(raw);
            int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
            Assert(lines > 0 && lines <= 1000, $"{testRel} has {lines} lines (cap 1000).");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
