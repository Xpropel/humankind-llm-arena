using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 Observer CLI routing and MR26/MR27/R28/SR23 self-test hardening checks.
/// </summary>
public static class SR24AirLateWarTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-OBS-1: Observer Program.cs wires export-watch, record-watch, case-recording, and chronicle while keeping existing verbs", () =>
        {
            string root = FindRepoRoot();
            string prog = ReadRepo(root, "tools/Observer/Src/Program.cs");
            Assert(prog.Contains("\"--self-test\"", StringComparison.Ordinal) &&
                   prog.Contains("\"--verify-scoreboard\"", StringComparison.Ordinal) &&
                   prog.Contains("\"--audit-b1\"", StringComparison.Ordinal) &&
                   prog.Contains("\"--reconcile-diff\"", StringComparison.Ordinal) &&
                   prog.Contains("if (verb == \"export-watch\") return RunExportWatch(rest);", StringComparison.Ordinal) &&
                   prog.Contains("if (verb == \"record-watch\") return RunRecordWatch(rest);", StringComparison.Ordinal) &&
                   prog.Contains("if (verb == \"case-recording\") return RunCaseRecording(rest);", StringComparison.Ordinal) &&
                   prog.Contains("if (verb == \"chronicle\") return RunChronicle(rest);", StringComparison.Ordinal) &&
                   prog.Contains("http://127.0.0.1:{port}/", StringComparison.Ordinal) &&
                   prog.Contains("RecordWatchLibrary.Convert(", StringComparison.Ordinal) &&
                   prog.Contains("CaseRecordingPort.RunForCase(", StringComparison.Ordinal) &&
                   prog.Contains("CaseRecordingPort.RunCli(rest)", StringComparison.Ordinal) &&
                   prog.Contains("ChroniclePort.Identity(", StringComparison.Ordinal) &&
                   prog.Contains("ChroniclePort.RunCli(rest)", StringComparison.Ordinal) &&
                   prog.Contains("Refusing to overwrite existing output file.", StringComparison.Ordinal),
                "Observer Program.cs must route all 4 new CLI verbs alongside the 4 existing verbs and fail closed on overwrite/live stubs.");
        });

        run("SR24-OBS-2: ObserverSelfTest partials cover MR26, MR27, R28, and SR23 negative assertions", () =>
        {
            string root = FindRepoRoot();
            string exp = ReadRepo(root, "tools/Observer/Src/ObserverSelfTest.ExportWatch.cs");
            string rec = ReadRepo(root, "tools/Observer/Src/ObserverSelfTest.RecordWatch.cs");
            string cas = ReadRepo(root, "tools/Observer/Src/ObserverSelfTest.CaseAndLive.cs");
            string prj = ReadRepo(root, "tools/Observer/Src/ObserverSelfTest.Projection.cs");

            Assert(exp.Contains("tieBreakAuditBadge\\\":[]", StringComparison.Ordinal) &&
                   exp.Contains("tieBreakAuditBadge\\\":{}", StringComparison.Ordinal) &&
                   exp.Contains("visibleMissileSilos\\\":true", StringComparison.Ordinal) &&
                   exp.Contains("export_watch R28 escapes U+2028, U+2029, and </script>", StringComparison.Ordinal) &&
                   exp.Contains("StringComparison.OrdinalIgnoreCase", StringComparison.Ordinal) &&
                   exp.Contains("badBlockers[\"seats\"]![1]![\"blockers\"] = \"leak\";", StringComparison.Ordinal),
                "ObserverSelfTest.ExportWatch.cs must cover MR26/MR27/R28/SR23 negative checks.");

            Assert(rec.Contains("ok\\u202Ebad", StringComparison.Ordinal) &&
                   rec.Contains("\"0.6.16\\n\"", StringComparison.Ordinal) &&
                   rec.Contains("[\"UnavailableSections\"] = \"Military\"", StringComparison.Ordinal) &&
                   rec.Contains("0xEF, 0xBB, 0xBF", StringComparison.Ordinal),
                "ObserverSelfTest.RecordWatch.cs must cover SR23 bidi, newline-version, non-array UnavailableSections, and BOM JSONL.");

            Assert(cas.Contains("test_case_recording R28 Matches rejects missing LoadingScreenVisible", StringComparison.Ordinal) &&
                   cas.Contains("send_message", StringComparison.Ordinal) &&
                   cas.Contains("new JsonArray(false)", StringComparison.Ordinal) &&
                   cas.Contains("new JsonArray(1.5)", StringComparison.Ordinal),
                "ObserverSelfTest.CaseAndLive.cs must assert missing LoadingScreenVisible, send_message exclusion, and non-int Players rejection.");

            Assert(prj.Contains("reconcile SR23 float64/int64 diff, mixed-key/1e30 rejection", StringComparison.Ordinal) &&
                   prj.Contains("1.0000000000000001", StringComparison.Ordinal) &&
                   prj.Contains("9007199254740993", StringComparison.Ordinal) &&
                   prj.Contains("1_000", StringComparison.Ordinal) &&
                   prj.Contains("chronicle SR24 Identity rejects missing and non-array Failures", StringComparison.Ordinal),
                "ObserverSelfTest.Projection.cs must cover SR23 float64/int64/1e30/mixed-key/exponent and SR24 ChroniclePort.Identity Failures checks.");
        });

        run("SR24-OBS-3: Owned Observer CLI/self-test files obey LF, zero BOM, line caps, delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, int MaxLines)[]
            {
                ("tools/Observer/Src/Program.cs", 500),
                ("tools/Observer/Src/ObserverSelfTest.ExportWatch.cs", 500),
                ("tools/Observer/Src/ObserverSelfTest.RecordWatch.cs", 500),
                ("tools/Observer/Src/ObserverSelfTest.CaseAndLive.cs", 500),
                ("tools/Observer/Src/ObserverSelfTest.Projection.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR24AirLateWarTests.cs", 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountChars(stripped, '{', '}') == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(stripped, @"(?<!Try)GetValue<\s*(?:long|double|decimal|bool|JsonElement)\s*>") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !raw.Contains(forbiddenPrefix, StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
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

    private static int CountChars(string code, char open, char close)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == open) depth++;
            else if (c == close) depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR24-AirLateWar assertion failed: " + message);
    }
}
