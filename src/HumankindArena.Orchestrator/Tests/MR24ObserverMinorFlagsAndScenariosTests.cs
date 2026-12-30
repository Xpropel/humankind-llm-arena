using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-24 Gamma verification suite:
/// - MatchTelemetryRecorder.Result witness helper invokes ScoreboardScope.MatchesNativeTieBreakRule
///   inside native_scoreboard.json strictly as a read-only audit warning (never re-sorting native order).
/// - MR22 P2-2 ([ERRATA-6]): MinorActionFailureFlags decodes 8192 (NotInContactWithMinor),
///   32768 (TargetNotMinorEmpire), and 131072 (MinorEmpireNotValidState) strictly on minor_* actions,
///   with zero bleed into DiplomaticActionFailureFlags and excluding non-minor bits (4096, 16384,
///   33554432, 1073741824).
/// - HumankindArena.Observer (--verify-scoreboard / ReconcilePort.VerifyNativeScoreboardOrder) checks
///   truncated integer fame desc, higher seat wins ties, negative truncation toward 0, decimal vs float
///   precision, and fail-closed exit-2 semantics.
/// - docs/mr24_scenarios/*.json are 4 strict unique ScenarioPlan specs (unique SHA-256 &amp; TimeoutSeconds
///   vs mr08..mr23), and manuals/00..06 stay &lt;= 807 chars/line.
/// </summary>
public static class MR24ObserverMinorFlagsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR24-Gamma-1: MatchTelemetryRecorder.Result audits native tie-break order without re-sorting", () =>
        {
            string root = FindRepoRoot();
            string resultSrc = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.Result.cs"),
                Encoding.UTF8);
            Assert(resultSrc.Contains("ScoreboardScope.MatchesNativeTieBreakRule(", StringComparison.Ordinal),
                "MatchTelemetryRecorder.Result.cs must invoke ScoreboardScope.MatchesNativeTieBreakRule.");

            static GameOverviewDto MakeEndFrame(int[] rankedSeats, decimal[] fame) => new()
            {
                GameId = "mr24-tiebreak",
                LoadId = "mr24-load",
                Turn = 420,
                SandboxFrame = 900,
                IsInGame = true,
                EndGameStatus = "EndGame",
                PluginVersion = ArenaRelease.Current,
                NumberOfMajorEmpires = 3,
                MajorEmpires = new List<EmpireSummaryDto>
                {
                    new() { EmpireIndex = 0, Fame = 100f },
                    new() { EmpireIndex = 1, Fame = 1200.9f },
                    new() { EmpireIndex = 2, Fame = 1200.1f }
                },
                FinalScoreboard = new FinalScoreboardDto
                {
                    EndGameStatus = "EndGame",
                    DefinitionName = "EndGameDefinition_Standard",
                    TriggeredConditionType = "TurnLimit",
                    RankedEmpireIndexes = rankedSeats,
                    FinalFamePerEmpireIndex = fame.Select(v => (decimal?)v).ToArray()
                }
            };

            // (a) Matches native FameScoreEmpireSorter: trunc(1200.1)==trunc(1200.9)==1200 -> E2 beats E1.
            var matchingFrame = MakeEndFrame(new[] { 2, 1, 0 }, new[] { 100m, 1200.9m, 1200.1m });
            var matchingOutcome = NativeMatchOutcome.Read(matchingFrame)!;
            var (okMatch, okWarn) = MatchTelemetryRecorder.AuditNativeTieBreakOrder(matchingOutcome);
            Assert(okMatch && okWarn == null,
                $"Expected matching native order [2,1,0] to pass tie-break audit without warning, got ({okMatch}, {okWarn}).");

            // (b) Divergent order [1,2,0]: must emit witness warning AND preserve native order unmodified.
            var divergedFrame = MakeEndFrame(new[] { 1, 2, 0 }, new[] { 100m, 1200.9m, 1200.1m });
            var divergedOutcome = NativeMatchOutcome.Read(divergedFrame)!;
            var (divMatch, divWarn) = MatchTelemetryRecorder.AuditNativeTieBreakOrder(divergedOutcome);
            Assert(!divMatch && !string.IsNullOrWhiteSpace(divWarn) &&
                   divWarn.Contains("FameScoreEmpireSorter", StringComparison.Ordinal) &&
                   divWarn.Contains("preserved unmodified", StringComparison.Ordinal),
                $"Expected divergent native order [1,2,0] to emit audit warning, got ({divMatch}, {divWarn}).");

            var dir = Directory.CreateTempSubdirectory("mr24-scoreboard-witness-");
            try
            {
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = dir.FullName };
                void VerifyRecording(GameOverviewDto finalFrame, bool expectMatch, int[] expectedSeats)
                {
                    var recorder = new MatchTelemetryRecorder(cfg);
                    var initial = MakeEndFrame(expectedSeats, new[] { 100m, 1200.9m, 1200.1m });
                    initial.EndGameStatus = "LastTurn";
                    initial.FinalScoreboard = null;
                    recorder.UpdateGameMetadata(initial);
                    recorder.RecordTurnMetrics(420, 0, initial, 0, 0, 0, played: false);
                    var official = recorder.RecordGameEnd(finalFrame);
                    recorder.FinalizeRun("Completed", "EndGame");

                    Assert(official != null &&
                           official.FirstPlaceEmpireIndex == expectedSeats[0] &&
                           official.Standings.Select(s => s.EmpireIndex).SequenceEqual(expectedSeats),
                        "RecordGameEnd must preserve native RankedEmpireIndexes order without re-sorting.");

                    using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(recorder.RunDirectory, "native_scoreboard.json")));
                    var rootEl = doc.RootElement;
                    Assert(rootEl.GetProperty("NativeTieBreakRuleMatched").GetBoolean() == expectMatch,
                        $"native_scoreboard.json NativeTieBreakRuleMatched expected {expectMatch}.");
                    var warnProp = rootEl.GetProperty("TieBreakAuditWarning");
                    if (expectMatch)
                        Assert(warnProp.ValueKind == JsonValueKind.Null, "Expected null TieBreakAuditWarning when order matches.");
                    else
                        Assert(warnProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(warnProp.GetString()),
                            "Expected non-empty TieBreakAuditWarning when native order differs.");
                    var storedSeats = rootEl.GetProperty("FinalScoreboard").GetProperty("RankedEmpireIndexes")
                        .EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    Assert(storedSeats.SequenceEqual(expectedSeats),
                        $"native_scoreboard.json must preserve raw RankedEmpireIndexes [{string.Join(",", expectedSeats)}].");
                }

                VerifyRecording(matchingFrame, expectMatch: true, expectedSeats: new[] { 2, 1, 0 });
                VerifyRecording(divergedFrame, expectMatch: false, expectedSeats: new[] { 1, 2, 0 });
            }
            finally
            {
                dir.Delete(true);
            }
        });

        run("MR24-Gamma-2: MinorActionFailureFlags decodes 8192/32768/131072 strictly on minor_* with zero dip bleed", () =>
        {
            string root = FindRepoRoot();
            string echoPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diagnostics", "ActionFailureDiagnostics.FlagEcho.cs");
            string echoSrc = File.ReadAllText(echoPath, Encoding.UTF8);
            Assert(echoSrc.Split('\n').Length < 800, "ActionFailureDiagnostics.FlagEcho.cs must stay < 800 lines.");
            Assert(echoSrc.Contains("4096 = SettlementIsCapital", StringComparison.Ordinal) &&
                   echoSrc.Contains("CanLiberateSettlement", StringComparison.Ordinal),
                "ActionFailureDiagnostics.FlagEcho.cs must document bit 4096 as CanLiberateSettlement only.");

            var minorPairs = new (ulong Bit, string MinorName, string DipName, string DipAction)[]
            {
                (8192UL, "NotInContactWithMinor", "WrongOnGoingSurrenderState", "configure_surrender_terms"),
                (32768UL, "TargetNotMinorEmpire", "WrongSurrenderToOtherState", "configure_surrender_terms"),
                (131072UL, "MinorEmpireNotValidState", "CannotAffordMoralCost", "diplomatic_action")
            };

            var combinedMinor = SimulationOrderToolHandler.DecodeSimulationFailureFlags(8192UL | 32768UL | 131072UL);
            Assert(combinedMinor.Count == 3 &&
                   combinedMinor.SequenceEqual(new[] { "NotInContactWithMinor", "TargetNotMinorEmpire", "MinorEmpireNotValidState" }, StringComparer.Ordinal),
                $"Expected exact 3 minor Simulation.FailureFlags, got [{string.Join(", ", combinedMinor)}].");

            ulong excludedBits = 4096UL | 16384UL | 33554432UL | 1073741824UL |
                                 34359738368UL | 68719476736UL | 1099511627776UL | 562949953421312UL;
            Assert(SimulationOrderToolHandler.DecodeSimulationFailureFlags(excludedBits).Count == 0,
                "Non-minor bits (including 4096, 16384, 33554432, 1073741824) must stay excluded from MinorActionFailureFlags.");

            string[] minorActions = { "patronize_minor", "set_patronage_levels", "minor_treaty", "rent_mercenary_army", "give_camp_to_minor" };
            foreach (var (bit, minorName, dipName, dipAction) in minorPairs)
            {
                var singleSim = SimulationOrderToolHandler.DecodeSimulationFailureFlags(bit);
                Assert(singleSim.Count == 1 && singleSim[0] == minorName,
                    $"Expected Simulation.FailureFlags({bit}) == {minorName}, got [{string.Join(", ", singleSim)}].");
                var singleDip = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(bit);
                Assert(singleDip.Count == 1 && singleDip[0] == dipName,
                    $"Expected DiplomaticActionFailureFlags({bit}) == {dipName}, got [{string.Join(", ", singleDip)}].");

                var view = BuildBaseView(seat: 0, frame: 500, turn: 296);
                foreach (string mAct in minorActions)
                {
                    var mCmd = new GameActionCommandDto
                    {
                        ActionId = $"mr24-{mAct}-{bit}",
                        ActionType = mAct,
                        Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["treaty"] = "TradingCharter" }
                    };
                    var mRes = new GameActionResultDto
                    {
                        ActionId = mCmd.ActionId, ActionType = mAct, Succeeded = false,
                        EngineFailureFlags = new List<string> { bit.ToString() }
                    };
                    string mDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(mCmd, "ERROR [Rejected]", view, null, mRes);
                    Assert(mDiag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal) &&
                           mDiag.Contains($"{minorName}({bit}):", StringComparison.Ordinal) &&
                           !mDiag.Contains(dipName, StringComparison.Ordinal) &&
                           !mDiag.Contains("[DiplomaticFlags:", StringComparison.Ordinal),
                        $"{mAct} bit {bit} must decode {minorName} without {dipName}, got: {mDiag}");
                    Assert(SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(mCmd, view, $"DiplomaticActionFailureFlags:{bit}").Length == 0,
                        $"DiplomaticActionFailureFlags prefix must not fire on {mAct} for bit {bit}.");
                    Assert(SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(mCmd, view, bit.ToString()).Length == 0,
                        $"Bare numeric rawMsg '{bit}' must be ignored on {mAct}.");
                }

                var dCmd = new GameActionCommandDto
                {
                    ActionId = $"mr24-dip-{bit}",
                    ActionType = dipAction,
                    Parameters = dipAction == "diplomatic_action"
                        ? new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "DeclareFormalWar" }
                        : new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "force" }
                };
                var dRes = new GameActionResultDto
                {
                    ActionId = dCmd.ActionId, ActionType = dipAction, Succeeded = false,
                    EngineFailureFlags = new List<string> { bit.ToString() }
                };
                string dDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(dCmd, "ERROR [Rejected]", view, null, dRes);
                Assert(dDiag.Contains("[DiplomaticFlags:", StringComparison.Ordinal) &&
                       dDiag.Contains($"{dipName}({bit}):", StringComparison.Ordinal) &&
                       !dDiag.Contains(minorName, StringComparison.Ordinal) &&
                       !dDiag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal),
                    $"{dipAction} bit {bit} must decode {dipName} without {minorName}, got: {dDiag}");
                Assert(SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(dCmd, view, $"Simulation.FailureFlags:{bit}").Length == 0,
                    $"Simulation.FailureFlags prefix must not fire on {dipAction} for bit {bit}.");
            }
        });

        run("MR24-Gamma-3: Observer --verify-scoreboard enforces ReconcilePort.VerifyNativeScoreboardOrder strict rules", () =>
        {
            string root = FindRepoRoot();
            string observerDll = FindObserverDll(root);
            var dir = Directory.CreateTempSubdirectory("mr24-observer-cs-");
            try
            {
                var orderCases = new (string Json, int ExpectedExit, bool ExpectedMatched)[]
                {
                    ("{\"Standings\":[{\"seat\":3,\"fame\":1200.1},{\"seat\":1,\"fame\":1200.9}]}", 0, true),
                    ("{\"Standings\":[{\"seat\":1,\"fame\":1200.9},{\"seat\":3,\"fame\":1200.1}]}", 1, false),
                    ("{\"Standings\":[{\"seat\":2,\"fame\":500.0},{\"seat\":0,\"fame\":500.0}]}", 0, true),
                    ("{\"Standings\":[{\"seat\":0,\"fame\":500.0},{\"seat\":2,\"fame\":500.0}]}", 1, false),
                    ("{\"Standings\":[{\"seat\":0,\"fame\":501.0},{\"seat\":2,\"fame\":500.9}]}", 0, true),
                    ("{\"Standings\":[{\"seat\":2,\"fame\":-1.1},{\"seat\":0,\"fame\":-1.9}]}", 0, true),
                    ("{\"Standings\":[{\"seat\":0,\"fame\":-1.9},{\"seat\":2,\"fame\":-1.1}]}", 1, false),
                    ("{\"Standings\":[{\"seat\":1,\"fame\":1000.999999999999999999999999},{\"seat\":0,\"fame\":1001.0}]}", 1, false),
                    ("{\"Standings\":[{\"seat\":0,\"fame\":1001.0},{\"seat\":1,\"fame\":1000.999999999999999999999999}]}", 0, true),
                    ("{\"Standings\":[{\"EmpireIndex\":2,\"FinalFame\":\"12.345\"},{\"EmpireIndex\":1,\"FinalFame\":\"12.345\"},{\"EmpireIndex\":0,\"FinalFame\":0}]}", 0, true)
                };
                for (int i = 0; i < orderCases.Length; i++)
                {
                    string inputPath = Path.Combine(dir.FullName, $"order_{i}.json");
                    File.WriteAllText(inputPath, orderCases[i].Json, new UTF8Encoding(false));
                    var (exit, stdout, stderr) = RunObserver(observerDll, "--verify-scoreboard", inputPath);
                    Assert(exit == orderCases[i].ExpectedExit,
                        $"Case {i} expected exit {orderCases[i].ExpectedExit}, got {exit}: {stderr} {stdout}");
                    using var doc = JsonDocument.Parse(stdout);
                    bool matched = doc.RootElement.GetProperty("scoreboardRuleMatched").GetBoolean();
                    Assert(matched == orderCases[i].ExpectedMatched,
                        $"Case {i} expected scoreboardRuleMatched={orderCases[i].ExpectedMatched}, got {matched}.");
                }

                string[] invalidCases =
                {
                    "{\"Standings\":[]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":NaN}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":\"NaN\"}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":Infinity}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":\"inf\"}]}",
                    "{\"Standings\":[{\"seat\":true,\"fame\":1}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":true}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":10},{\"seat\":0,\"fame\":5}]}",
                    "{\"Standings\":[{\"seat\":-1,\"fame\":10}]}",
                    "{\"Standings\":[{\"seat\":0,\"fame\":\"bad\"}]}",
                    "{\"Standings\":[{\"seat\":0,\"FinalFame\":10}]}"
                };
                for (int i = 0; i < invalidCases.Length; i++)
                {
                    string inputPath = Path.Combine(dir.FullName, $"bad_{i}.json");
                    File.WriteAllText(inputPath, invalidCases[i], new UTF8Encoding(false));
                    var (exit, stdout, stderr) = RunObserver(observerDll, "--verify-scoreboard", inputPath);
                    Assert(exit == 2,
                        $"Invalid case {i} expected exit 2, got {exit}: {stderr} {stdout}");
                }
            }
            finally
            {
                dir.Delete(true);
            }
        });

        run("MR24-Gamma-4: 4 strict unique docs/mr24_scenarios/*.json specs & manuals/00..06 <= 807 chars", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] manualFiles = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(manualFiles.Length == 7, $"Expected 7 manuals (00..06), found {manualFiles.Length}.");
            foreach (string path in manualFiles)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string mr24Dir = Path.Combine(root, "docs", "mr24_scenarios");
            string[] expected =
            {
                "mr24_b5_historical_lock_clean_and_minor_flags.json",
                "mr24_endgame_b4_b7_q1_war_state.json",
                "mr24_endgame_spacerace_b3_and_b8.json",
                "mr24_fame_tiebreak_and_b6_audit.json"
            };
            Assert(Directory.Exists(mr24Dir), "docs/mr24_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr24Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr24_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr24Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr24_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-24.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 15900, 16200, 16500, 16800 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-24 TimeoutSeconds must be [15900, 16200, 16500, 16800], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios", "mr20_scenarios", "mr21_scenarios", "mr22_scenarios",
                         "mr23_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-24 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-24 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";

            AssertPin(plans["mr24_endgame_spacerace_b3_and_b8.json"], "auto-save 1819", t420Sha, 420, "mr24_endgame_spacerace_b3_and_b8.json");
            AssertPin(plans["mr24_endgame_b4_b7_q1_war_state.json"], "auto-save 1829", t356Sha, 356, "mr24_endgame_b4_b7_q1_war_state.json");
            AssertPin(plans["mr24_fame_tiebreak_and_b6_audit.json"], "auto-save 1819", t420Sha, 420, "mr24_fame_tiebreak_and_b6_audit.json");
            AssertPin(plans["mr24_b5_historical_lock_clean_and_minor_flags.json"], "auto-save 1655", t296Sha, 296, "mr24_b5_historical_lock_clean_and_minor_flags.json");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr24-gamma", LoadId = "mr24-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = 20, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 200 },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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
        if (!condition) throw new InvalidOperationException("MR24-Gamma assertion failed: " + message);
    }
}
