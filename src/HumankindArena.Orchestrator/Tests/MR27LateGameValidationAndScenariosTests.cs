using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-27 Gamma verification suite:
/// - MR26-P1-1 closure: ExportWatchValidators.LateGame.cs ValidateLateGame parity with WatchLateGame.cs and watch.js coherentLateGame.
/// - Source guard ensuring ValidateLateGame is wired in Validate(), rejects stealth in god scope, enforces FoW tile checks, and keeps zero silent catches.
/// - Exact 4 docs/mr27_scenarios/*.json specs (ScenarioPlan.Read + Validate, unique TimeoutSeconds [19500..20400] and SHA-256 across mr08..mr27).
/// - manuals/00..06 line-width cap (&lt;= 807 chars/line) and MR-27 Gamma test file size cap (&lt;= 970L).
/// </summary>
public static class MR27LateGameValidationAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR27-Gamma-1: Observer --self-test verifies MR26-P1-1 ValidateLateGame positive and negative controls", () =>
        {
            string root = FindRepoRoot();
            string observerDll = FindObserverDll(root);
            var (exit, stdout, stderr) = RunObserver(observerDll, "--self-test");
            Assert(exit == 0, $"Observer --self-test failed (exit {exit}): {stderr} {stdout}");
            Assert(stdout.Contains("[PASS] export_watch MR27 lateGame validation, FoW rejection, and pack", StringComparison.Ordinal),
                $"Expected MR-27 lateGame validation self-test PASS line:\n{stdout}");
            Assert(stdout.Contains("OBSERVER SELF-TEST SUMMARY:", StringComparison.Ordinal) &&
                   stdout.Contains("0 failed", StringComparison.Ordinal),
                $"Expected Observer --self-test summary to report 0 failed:\n{stdout}");
        });

        run("MR27-Gamma-2: ExportWatchValidators calls ValidateLateGame, forbids stealth in god view, and keeps zero silent catches", () =>
        {
            string root = FindRepoRoot();
            string mainSrc = ReadRepo(root, "tools/Observer/Src/ExportWatchValidators.cs");
            string lgSrc = ReadRepo(root, "tools/Observer/Src/ExportWatchValidators.LateGame.cs");

            Assert(lgSrc.Contains("internal static void ValidateLateGame(", StringComparison.Ordinal),
                "ExportWatchValidators.LateGame.cs must define ValidateLateGame.");
            Assert(mainSrc.Contains("if (frame.TryGetPropertyValue(\"lateGame\", out JsonNode? lg))", StringComparison.Ordinal) &&
                   mainSrc.Contains("ValidateLateGame(lg, scope, frame, count, live);", StringComparison.Ordinal),
                "ExportWatchValidators.Validate must invoke ValidateLateGame whenever 'lateGame' is present in frame.");
            Assert(lgSrc.Contains("LateGameKeys", StringComparison.Ordinal) &&
                   lgSrc.Contains("StrikeKeys", StringComparison.Ordinal) &&
                   lgSrc.Contains("CongressKeys", StringComparison.Ordinal) &&
                   lgSrc.Contains("AirKeys", StringComparison.Ordinal) &&
                   lgSrc.Contains("StealthKeys", StringComparison.Ordinal),
                "ExportWatchValidators.LateGame.cs must declare explicit allowlisted key sets for lateGame and all 4 subsections.");
            Assert(lgSrc.Contains("ObserverJson.Require(scope != \"god\", \"lateGame.stealth is forbidden in god view\");", StringComparison.Ordinal),
                "ExportWatchValidators.LateGame.cs must reject non-null stealth summary in god scope.");
            Assert(lgSrc.Contains("Fogged nuclear strike target tile in non-god view", StringComparison.Ordinal),
                "ExportWatchValidators.LateGame.cs must enforce FoW live-tile check on nuclearStrikes[].at in non-god views.");
            Assert(lgSrc.Contains("turnsUntilDetonation", StringComparison.Ordinal) &&
                   lgSrc.Contains("isCanceled", StringComparison.Ordinal),
                "ExportWatchValidators.LateGame.cs must validate turnsUntilDetonation and isCanceled parity with WatchLateGame.cs.");
            Assert(mainSrc.Contains("coreKeys.ExceptWith(OptionalFrameKeys);", StringComparison.Ordinal) &&
                   mainSrc.Contains("coreKeys.SetEquals(FrameFields)", StringComparison.Ordinal),
                "ExportWatchValidators.cs must preserve strict top-level frame key equality check.");

            var emptyCatchRx = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant);
            Assert(!emptyCatchRx.IsMatch(mainSrc) && !emptyCatchRx.IsMatch(lgSrc),
                "ExportWatchValidators files must not contain empty catch blocks.");
            Assert(!mainSrc.Contains("reason=\"none\"", StringComparison.OrdinalIgnoreCase) &&
                   !lgSrc.Contains("reason=\"none\"", StringComparison.OrdinalIgnoreCase) &&
                   !mainSrc.Contains("Reason = \"none\"", StringComparison.OrdinalIgnoreCase) &&
                   !lgSrc.Contains("Reason = \"none\"", StringComparison.OrdinalIgnoreCase),
                "ExportWatchValidators files must not swallow errors with reason=none.");
        });

        run("MR27-Gamma-3: 4 strict unique docs/mr27_scenarios/*.json specs across mr08..mr27", () =>
        {
            string root = FindRepoRoot();
            string mr27Dir = Path.Combine(root, "docs", "mr27_scenarios");
            string[] expected =
            {
                "mr27_411_route_13_system_archive.json",
                "mr27_late_game_fow_export_validation.json",
                "mr27_multi_epoch_route_closure_check.json",
                "mr27_wonders_b3_and_metric_wrap_parity.json"
            };
            Assert(Directory.Exists(mr27Dir), "docs/mr27_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr27Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr27_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr27Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr27_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-27.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 19500, 19800, 20100, 20400 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-27 TimeoutSeconds must be [19500, 19800, 20100, 20400], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");

            for (int mr = 8; mr <= 26; mr++)
            {
                string siblingDir = $"mr{mr:D2}_scenarios";
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-27 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-27 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
            const string t202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";

            AssertPin(plans["mr27_411_route_13_system_archive.json"], "auto-save 1819", t420Sha, 420, "mr27_411_route_13_system_archive.json");
            AssertPin(plans["mr27_late_game_fow_export_validation.json"], "auto-save 1829", t356Sha, 356, "mr27_late_game_fow_export_validation.json");
            AssertPin(plans["mr27_wonders_b3_and_metric_wrap_parity.json"], "auto-save 1655", t296Sha, 296, "mr27_wonders_b3_and_metric_wrap_parity.json");
            AssertPin(plans["mr27_multi_epoch_route_closure_check.json"], "auto-save 1561", t202Sha, 202, "mr27_multi_epoch_route_closure_check.json");
        });

        run("MR27-Gamma-4: manuals/00..06 stay <= 807 chars/line and MR27 Gamma test file stays <= 970L", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] manuals = Enumerable.Range(0, 7)
                .SelectMany(i => Directory.GetFiles(manualsDir, $"0{i}_*.md"))
                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                .ToArray();
            Assert(manuals.Length == 7, $"Expected 7 canonical manuals (00..06), found {manuals.Length}.");
            foreach (string manual in manuals)
            {
                string[] lines = File.ReadAllText(manual, Encoding.UTF8).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int len = lines[i].TrimEnd('\r').Length;
                    Assert(len <= 807,
                        $"{Path.GetFileName(manual)}:{i + 1} has {len} chars, exceeding the 807-char cap.");
                }
            }

            string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "MR27LateGameValidationAndScenariosTests.cs");
            int lineCount = File.ReadAllLines(selfPath, Encoding.UTF8).Length;
            Assert(lineCount <= 970, $"MR27LateGameValidationAndScenariosTests.cs has {lineCount} lines, exceeding the 970-line cap.");
        });
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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

    private static string FindObserverDll(string root)
    {
        string rel = Path.Combine(root, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
        if (File.Exists(rel)) return rel;
        string dbg = Path.Combine(root, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
        if (File.Exists(dbg)) return dbg;
        throw new FileNotFoundException($"HumankindArena.Observer.dll not found at {rel} or {dbg}.");
    }

    private static (int ExitCode, string StdOut, string StdErr) RunObserver(string observerDll, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(observerDll);
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start dotnet for HumankindArena.Observer.dll.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR27-Gamma assertion failed: " + message);
    }
}
