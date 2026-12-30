using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-15 P0-01 (B01), P0-02 (B02), B03 (P1), N03 (P1) — Startup Handoff Empty-Barrier Recovery
/// and 29-case RequireBarrier hardening:
/// - SR15-1: Replays all 29 BarrierReplay cases verbatim against ScenarioRunner.RequireBarrier
///   (zero ArgumentNullException/NullReferenceException, structured [BarrierPredicate=...] tags,
///   26 invalid/conflicting cases rejected; control/next_frame and verified manual_request_only pass).
/// - SR15-2: Verifies IsTransientUnreadableBarrier matches status-sample-181528 and explicit
///   SnapshotReadable=false while immediately rejecting real identity/ready/submitted conflicts.
/// - SR15-3: Pins LlmTurnBarrierController mutex retries + SnapshotReadable wire propagation in
///   BridgeHttpServer.Workers.cs + bounded 16x250ms retries in ScenarioRunner.cs.
/// - SR15-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity.
/// </summary>
public static class SR15EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR15-1: RequireBarrier handles all 29 BarrierReplay cases with structured BarrierPredicate tags", () =>
        {
            var expected = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["control"] = null,
                ["next_frame"] = null,
                // Verified live contract: ScenarioPreparation.cs:321 sets _manualBattles=false and
                // OperatorSiegeWitness.cs:47 requires !_manualBattles during preparation.
                ["manual_request_only"] = null,
                ["wrong_game"] = "GameIdMismatch",
                ["wrong_load"] = "LoadIdMismatch",
                ["missing_load"] = "LoadIdMissing",
                ["no_barrier"] = "BarrierDisabled",
                ["unknown_turn"] = "TurnMissing",
                ["wrong_turn"] = "TurnMismatch",
                ["no_turn_data"] = "GameIdMissing",
                ["no_frame"] = "SandboxFrameMissing",
                ["superseded_frame"] = "SandboxFrameStale",
                ["no_suppression"] = "NativeAiSuppressionDisabled",
                ["missing_seat"] = "MissingBarrierSeat",
                ["assigned_set_differs"] = "AssignedSeatSetMismatch",
                ["conflicting_duplicate"] = "DuplicateBarrierSeat",
                ["invalid_seat"] = "UnexpectedBarrierSeat",
                ["dead_in_status"] = "SeatAliveMismatch",
                ["ready_in_state"] = "SeatEngineReady",
                ["ready_in_overview"] = "SeatOverviewReady",
                ["already_submitted"] = "SeatAlreadySubmitted",
                ["noncontrolled"] = "SeatNotLlmControlled",
                ["all_ready_flag"] = "AllEmpiresReady",
                ["no_tactical"] = "TacticalBattlesDisabled",
                ["config_disabled"] = "ConfigDisabled",
                ["sparse_empire_list"] = "BarrierEmpiresNull",
                ["null_row"] = "NullBarrierSeatRow",
                ["omitted_ready_flag"] = "SeatEngineReadyUnknown",
                ["omitted_alive_both"] = "MissingBarrierSeat"
            };

            Assert(expected.Count == 29, "Expected exact 29 BarrierReplay cases.");
            foreach (var kv in expected)
            {
                var (frame, status, seats) = BuildBarrierCase(kv.Key);
                Exception? caught = null;
                try
                {
                    ScenarioRunner.RequireBarrier(status, frame, seats);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                if (kv.Value == null)
                {
                    Assert(caught == null, $"Case '{kv.Key}' should pass but threw {caught?.GetType().Name}: {caught?.Message}");
                }
                else
                {
                    Assert(caught is InvalidOperationException,
                        $"Case '{kv.Key}' must throw InvalidOperationException (no ANE/NRE), got {caught?.GetType().Name}: {caught?.Message}");
                    string msg = caught!.Message;
                    string tag = "[BarrierPredicate=" + kv.Value + " ";
                    Assert(msg.Contains(tag, StringComparison.Ordinal) &&
                           msg.Contains("GameId=", StringComparison.Ordinal) &&
                           msg.Contains("LoadId=", StringComparison.Ordinal) &&
                           msg.Contains("Turn=", StringComparison.Ordinal) &&
                           msg.Contains("Frame=", StringComparison.Ordinal) &&
                           msg.Contains("Seat=", StringComparison.Ordinal),
                        $"Case '{kv.Key}' missing structured tag '{tag}' in: {msg}");
                }
            }

            var (okFrame, unreadable, okSeats) = BuildBarrierCase("control");
            unreadable.SnapshotReadable = false;
            unreadable.SnapshotUnavailableReason = "AiApiMutexBusy";
            bool threwUnreadable = false;
            try { ScenarioRunner.RequireBarrier(unreadable, okFrame, okSeats); }
            catch (InvalidOperationException ex)
            {
                threwUnreadable = ex.Message.Contains("[BarrierPredicate=SnapshotUnavailable ", StringComparison.Ordinal) &&
                                  ex.Message.Contains("Seat=AiApiMutexBusy", StringComparison.Ordinal);
            }
            Assert(threwUnreadable, "SnapshotReadable=false must reject with SnapshotUnavailable and exact reason.");
        });

        run("SR15-2: IsTransientUnreadableBarrier retries only transient unreadable states and never masks conflicts", () =>
        {
            var (frame, sample181528, _) = BuildBarrierCase("no_turn_data");
            Assert(ScenarioRunner.IsTransientUnreadableBarrier(sample181528, frame),
                "status-sample-181528 empty Turn/Frame/Empires state while InGame must be treated as transient.");

            var (_, explicitBusy, _) = BuildBarrierCase("control");
            explicitBusy.SnapshotReadable = false;
            explicitBusy.SnapshotUnavailableReason = "AiApiMutexBusy";
            Assert(ScenarioRunner.IsTransientUnreadableBarrier(explicitBusy, frame),
                "Explicit SnapshotReadable=false with matching game/load must be treated as transient.");

            var (_, sparse, _) = BuildBarrierCase("sparse_empire_list");
            Assert(ScenarioRunner.IsTransientUnreadableBarrier(sparse, frame),
                "Null Empires list during live InGame barrier must be treated as transient (and never throw).");

            var (_, wrongGame, _) = BuildBarrierCase("wrong_game");
            wrongGame.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(wrongGame, frame),
                "GameId mismatch must abort immediately, never retry.");

            var (_, wrongLoad, _) = BuildBarrierCase("wrong_load");
            wrongLoad.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(wrongLoad, frame),
                "LoadId mismatch must abort immediately, never retry.");

            var (_, disabled, _) = BuildBarrierCase("no_barrier");
            disabled.Turn = null;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(disabled, frame),
                "Disabled barrier must abort immediately.");

            var (_, submitted, _) = BuildBarrierCase("already_submitted");
            submitted.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(submitted, frame),
                "Submitted end-turn seat must abort immediately.");

            var (_, ready, _) = BuildBarrierCase("ready_in_state");
            ready.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(ready, frame),
                "Engine-ready seat must abort immediately.");

            var (_, allReady, _) = BuildBarrierCase("all_ready_flag");
            allReady.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(allReady, frame),
                "AllLlmEmpiresReady=true must abort immediately.");

            var (_, cfgOff, _) = BuildBarrierCase("config_disabled");
            cfgOff.SnapshotReadable = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(cfgOff, frame),
                "Config.Enabled=false must abort immediately.");

            frame.IsInGame = false;
            Assert(!ScenarioRunner.IsTransientUnreadableBarrier(sample181528, frame),
                "Non-InGame frame must never retry transient barrier.");
        });

        run("SR15-3: Bridge status retry, wire propagation, and ScenarioRunner transient retry pins stay wired", () =>
        {
            string ctrl = ReadRepo("src/HumankindLLMBridge/LlmTurnBarrierController.cs");
            foreach (string token in new[]
            {
                "const int MaxMutexAttempts = 4;",
                "const int MutexWaitMs = 45;",
                "const int MutexRetryDelayMs = 10;",
                "SnapshotReadable = snapshotReadable",
                "SnapshotUnavailableReason = snapshotUnavailableReason",
                "\"NoTrackedGame\"",
                "\"AiApiMutexBusy\"",
                "\"AiApiMutexUnavailable\"",
                "\"AiGameSnapshotNull\"",
                "\"BattleScopeClosed\"",
                "\"MajorEmpiresNull\""
            })
            {
                Assert(ctrl.Contains(token, StringComparison.Ordinal),
                    $"LlmTurnBarrierController.cs missing token '{token}'.");
            }

            string workers = ReadRepo("src/HumankindLLMBridge/BridgeHttpServer.Workers.cs");
            Assert(workers.Contains("SnapshotReadable = status.SnapshotReadable", StringComparison.Ordinal) &&
                   workers.Contains("SnapshotUnavailableReason = status.SnapshotUnavailableReason", StringComparison.Ordinal),
                "BuildTurnBarrierStatusWithBattleAck must propagate SnapshotReadable and SnapshotUnavailableReason.");

            string runner = ReadRepo("src/HumankindArena.Orchestrator/Scenarios/ScenarioRunner.cs");
            Assert(runner.Contains("internal const int MaxTransientBarrierRetries = 16;", StringComparison.Ordinal) &&
                   runner.Contains("internal const int TransientBarrierRetryDelayMs = 250;", StringComparison.Ordinal) &&
                   Regex.Matches(runner, @"GetVerifiedBarrierWithTransientRetryAsync\(").Count >= 5,
                "ScenarioRunner.cs must wire 16x250ms transient barrier retry at all 4 Capture/OpeningOrders/Stabilization/SaveCheckpoint sites.");
            Assert(runner.Contains("IsTransientUnreadableBarrier(status,frame)", StringComparison.Ordinal),
                "AwaitReadySnapshotAsync must also handle transient Turn=null unreadable barriers.");
        });

        run("SR15-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.Contracts/ActionAndTurnBarrierModels.cs", 450, true),
                ("src/HumankindArena.Contracts/BattleAckShimModels.cs", 300, true),
                ("src/HumankindLLMBridge/LlmTurnBarrierController.cs", 550, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.Workers.cs", 300, true),
                ("src/HumankindArena.Orchestrator/Scenarios/ScenarioRunner.cs", 700, true),
                ("src/HumankindArena.Orchestrator/Tests/ScenarioAndProtocolTests.cs", 350, true),
                ("src/HumankindArena.Orchestrator/Tests/SR15EarlyProgressTests.cs", 1000, true)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines, requireLf) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                if (requireLf)
                    Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                if (rel.EndsWith("SR15EarlyProgressTests.cs", StringComparison.Ordinal))
                {
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                    Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                    Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                }
            }
        });
    }

    private static (GameOverviewDto Frame, TurnBarrierStatusDto Status, int[] Seats) BuildBarrierCase(string what)
    {
        int[] seats = { 0, 1, 2, 3 };
        var a = new GameOverviewDto
        {
            GameId = "g",
            LoadId = "loadA",
            SandboxFrame = 44,
            Turn = 147,
            IsInGame = true,
            NumberOfMajorEmpires = 4,
            Spectator = new SpectatorConfigDto { AllAiAutoPlay = true }
        };
        var b = new TurnBarrierStatusDto
        {
            GameId = "g",
            LoadId = "loadA",
            SandboxFrame = 44,
            Turn = 147,
            BarrierEnabled = true,
            Config = new TurnBarrierConfigDto
            {
                Enabled = true,
                LlmControlledEmpireIndices = seats.ToList(),
                HoldTurnUntilLlmReady = true,
                SuppressNativeAiBrainOnLlmEmpires = true,
                EnableTacticalBattles = true,
                RequireManualBattles = true,
                AutoDelegateActiveBattlesOnEndTurn = false
            }
        };
        foreach (int seat in seats)
        {
            a.MajorEmpires.Add(new EmpireSummaryDto { EmpireIndex = seat, IsReady = false, IsAlive = true });
            b.Empires.Add(new TurnBarrierEmpireStateDto { EmpireIndex = seat, IsAlive = true, IsEngineReady = false, IsLlmControlled = true });
        }
        switch (what)
        {
            case "wrong_game": b.GameId = "g2"; break;
            case "wrong_load": b.LoadId = "loadB"; break;
            case "missing_load": b.LoadId = null; break;
            case "no_barrier": b.BarrierEnabled = false; break;
            case "wrong_turn": b.Turn = 146; break;
            case "unknown_turn": b.Turn = null; break;
            case "no_turn_data": b.Turn = null; b.Empires.Clear(); b.GameId = null; b.LoadId = null; b.SandboxFrame = null; break;
            case "next_frame": b.SandboxFrame++; break;
            case "superseded_frame": b.SandboxFrame = 33; break;
            case "no_frame": b.SandboxFrame = null; break;
            case "no_suppression": b.Config.SuppressNativeAiBrainOnLlmEmpires = false; break;
            case "missing_seat": b.Empires.RemoveAt(3); break;
            case "assigned_set_differs": b.Config.LlmControlledEmpireIndices.RemoveAt(1); break;
            case "conflicting_duplicate": b.Empires.Add(new TurnBarrierEmpireStateDto { EmpireIndex = 2, IsAlive = true, IsLlmControlled = true, IsEngineReady = true, HasSubmittedEndTurnForCurrentTurn = true }); break;
            case "invalid_seat": b.Empires.Add(new TurnBarrierEmpireStateDto { EmpireIndex = 9, IsAlive = true }); break;
            case "dead_in_status": b.Empires[1].IsAlive = false; break;
            case "ready_in_state": b.Empires[2].IsEngineReady = true; break;
            case "ready_in_overview": a.MajorEmpires[0].IsReady = true; break;
            case "already_submitted": b.Empires[3].HasSubmittedEndTurnForCurrentTurn = true; break;
            case "noncontrolled": b.Empires[2].IsLlmControlled = false; break;
            case "all_ready_flag": b.AllLlmEmpiresReady = true; break;
            case "manual_request_only": b.Config.RequireManualBattles = false; break;
            case "no_tactical": b.Config.EnableTacticalBattles = false; break;
            case "config_disabled": b.Config.Enabled = false; break;
            case "sparse_empire_list": b.Empires = null!; break;
            case "null_row": b.Empires[0] = null!; break;
            case "omitted_ready_flag": b.Empires[1].IsEngineReady = null; break;
            case "omitted_alive_both": a.MajorEmpires[2].IsAlive = false; b.Empires.RemoveAt(2); break;
        }
        return (a, b, seats);
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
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
            throw new InvalidOperationException("SR15EarlyProgress assertion failed: " + message);
    }
}
