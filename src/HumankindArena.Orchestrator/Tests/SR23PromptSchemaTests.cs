using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 tests covering ScenarioBank Block IV port parity hardening in:
/// - ReceiptCheckPort.cs (receipt_check.py): \A...\z regex, lone-\r &amp; dup-key JSONL, ActionId null/"" distinction.
/// - ResultsPort.cs (results.py): \A...\z regexes, safe string getters for non-string Scope/fields, zero raw GetValue&lt;num/bool&gt;.
/// - RepeatsPort.cs (repeats.py): \A...\z regexes, safe TryExactInt/Bool/Str replacing raw GetValue&lt;int/bool&gt;,
///   strict duplicate-key ReadJson, Turn="bad" skip in Analyze, and RFC-4180 CSV escaping.
/// </summary>
public static class SR23PromptSchemaTests
{
    private static readonly string[] PortFiles =
    {
        "tools/ScenarioBank/Src/ReceiptCheckPort.cs",
        "tools/ScenarioBank/Src/ResultsPort.cs",
        "tools/ScenarioBank/Src/RepeatsPort.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("SR23-1: ReceiptCheckPort hardens ReceiptHex32 \\z anchor, ActionId null/empty separation, and lone-CR/dup-key JSONL", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, PortFiles[0]), Encoding.UTF8);
            Assert(src.Contains(@"new(@""\A[0-9a-f]{32}\z""", StringComparison.Ordinal) &&
                   src.Contains("Replace('\\r', '\\n')", StringComparison.Ordinal) &&
                   src.Contains("ScenarioJson.ReadStrictObjectFromBytes(lineBytes, rejectDuplicateKeys: true)", StringComparison.Ordinal) &&
                   src.Contains("ActionKey(", StringComparison.Ordinal) &&
                   src.Contains("(\"N\", string.Empty)", StringComparison.Ordinal) &&
                   src.Contains("(\"S\", p.GetString() ?? string.Empty)", StringComparison.Ordinal) &&
                   src.Contains("ControlAuditPort.ReadManifestShared(", StringComparison.Ordinal),
                "ReceiptCheckPort.cs missing required SR-23 parity guards.");
        });

        run("SR23-2: ResultsPort hardens all 4 regexes to \\A...\\z and replaces raw GetValue with safe typed helpers", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, PortFiles[1]), Encoding.UTF8);
            foreach (string anchor in new[]
            {
                @"new(@""\A[\w ·\uFF08\uFF09()\u3001\u4E0E\uFF0B\uFF5E-]{1,48}\z""",
                @"new(@""\A[\w .()-]+\.html\z""",
                @"new(@""\A[a-z][a-z0-9_]{1,63}\z""",
                @"new(@""\AE([0-9])\.(Money|Influence)Stock\z"""
            })
                Assert(src.Contains(anchor, StringComparison.Ordinal), $"ResultsPort.cs missing \\A...\\z regex {anchor}.");

            Assert(src.Contains("OptStr(doc, \"Scope\") == \"operator\"", StringComparison.Ordinal) &&
                   src.Contains("OptStr(report, \"Scope\") == \"operator\"", StringComparison.Ordinal) &&
                   src.Contains("ReqStrVal(", StringComparison.Ordinal) &&
                   src.Contains("jv.GetValueKind() == JsonValueKind.True", StringComparison.Ordinal) &&
                   !src.Contains("doc[\"Scope\"]?.GetValue<string>()", StringComparison.Ordinal),
                "ResultsPort.cs must guard non-string Scope/fields with OptStr/ReqStr.");
        });

        run("SR23-3: RepeatsPort hardens Hex64/Nonce32, removes raw GetValue<int/bool>, validates dup keys, and quotes CSV cells", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, PortFiles[2]), Encoding.UTF8);
            Assert(src.Contains(@"new(@""\A[a-fA-F0-9]{64}\z""", StringComparison.Ordinal) &&
                   src.Contains(@"new(@""\A[a-fA-F0-9]{32}\z""", StringComparison.Ordinal) &&
                   src.Contains("ScenarioJson.ReadStrictObject(path, rejectDuplicateKeys: true)", StringComparison.Ordinal) &&
                   src.Contains("TryExactInt(r[\"Turn\"], out int t)", StringComparison.Ordinal) &&
                   src.Contains("TryExactBool(", StringComparison.Ordinal) &&
                   src.Contains("TryExactStr(", StringComparison.Ordinal) &&
                   src.Contains("CsvCell(", StringComparison.Ordinal),
                "RepeatsPort.cs missing required SR-23 parity guards.");
        });

        run("SR23-4: SR-23 ports and test file satisfy 500L/1000L caps, LF, no-BOM, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault(",
                "GetValue<" + "int>()",
                "GetValue<" + "bool>()",
                "GetValue<" + "long>()",
                "GetValue<" + "double>()",
                "GetValue<" + "decimal>()",
                "GetValue<" + "JsonElement>()"
            };
            var rawRx = new Regex(@"new\(@""\^[^""]+\$""", RegexOptions.CultureInvariant);

            foreach (string rel in PortFiles)
            {
                string full = Path.Combine(root, rel);
                byte[] raw = File.ReadAllBytes(full);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF.");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= 500, $"{rel} exceeds 500L cap ({lines}).");
                Assert(!rawRx.IsMatch(text), $"{rel} must use \\A...\\z instead of ^...$.");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains '{bad}'.");
            }

            string selfPath = Path.Combine(root, "src/HumankindArena.Orchestrator/Tests/SR23PromptSchemaTests.cs");
            byte[] selfRaw = File.ReadAllBytes(selfPath);
            Assert(!(selfRaw.Length >= 3 && selfRaw[0] == 0xEF && selfRaw[1] == 0xBB && selfRaw[2] == 0xBF), "SR23PromptSchemaTests.cs has BOM.");
            string selfText = Encoding.UTF8.GetString(selfRaw);
            Assert(!selfText.Contains('\r'), "SR23PromptSchemaTests.cs must use pure LF.");
            int selfLines = selfText.Split('\n').Length - (selfText.EndsWith('\n') ? 1 : 0);
            Assert(selfLines <= 1000, $"SR23PromptSchemaTests.cs exceeds 1000L ({selfLines}).");
            foreach (string bad in forbidden)
                Assert(!selfText.Contains(bad, StringComparison.Ordinal), $"SR23PromptSchemaTests.cs contains '{bad}'.");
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
