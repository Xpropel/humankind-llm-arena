using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using WaveKind = HumankindArena.Orchestrator.ArenaMatchRunner.WakeUpWaveKind;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private static void RegisterWake311(Action<string, Action> run)
        {
            RegisterReplay311(run);
            foreach (string mode in new[] { "mixed admission", "empty tail", "no last action", "failed wake",
                         "changed call", "duplicate key", "unstarted peer", "unmarked history", "scan limit" })
                run("R311 held wake " + mode, () => HeldWake311(mode));
            foreach (string mode in new[] { "parallel", "no rounds", "first scan empty", "two pauses", "next turn",
                         "no new scan", "missing proof",
                         "plain", "legacy packed", "legacy re-pause", "no first call", "no admission", "wrong wave",
                         "wrong seat", "wrong turn", "wrong index", "wrong subphase", "bad round", "reused sequence",
                         "prior phase", "inverted waves", "round limit", "regular limit", "tactical limit",
                         "separate seats", "no tactical quota", "provider retry" })
                run("R311 wake accounting " + mode, () => WakeLedger311(mode));
            foreach (string fault in new[] { "deleted", "null", "alias", "extra field", "same seat", "wrong kind",
                         "swapped class", "through", "no digest", "call digest", "zero wave", "duplicate stamp" })
                run("R311 wake checkpoint rejects " + fault, () => DamagedWake311(fault));
        }

        private static LlmCallAuditRecord WakeRow311(MatchTelemetryRecorder owner, ArenaMatchConfig cfg,
            int wave, int seat = 0, int round = 1, int turn = 1, bool failed = false)
        {
            int phase = wave + 1;
            int index = EmpireTurnToolSession.ComputeCallIndexWithinTurn(
                phase, round, 4, cfg.PlayerRoundsPerTurn, cfg.TacticalWakeUpRounds);
            return owner.RecordLlmCall(turn, phase, index, seat, "Synthetic", "Synthetic", 1, "", "",
                new LlmStreamCallResult
                {
                    Attempts = 1, StreamRequested = false, Succeeded = !failed, HttpStatusCode = failed ? 503 : 200,
                    FinalTransportStage = failed ? "HttpStatus" : "", PromptTokens = failed ? 0 : 10,
                    CompletionTokens = failed ? 0 : 2, FinishReason = failed ? "" : "stop"
                },
                new ParsedTurnDecision { ParseSucceeded = !failed }, round: round, subPhaseIndex: phase,
                phaseKind: wave == 0 ? "Interactive" : "WakeUp");
        }

        // Exercise the actual held-turn reader including the original decision,
        // tactical audit row, current barrier, index binding and no-switch path.
        private static void HeldWake311(string mode)
        {
            using var s = new Sample(start: false);
            const int turn = 3, stop = 7;
            var cfg = s.Config;
            cfg.PlayerSeats = [0];
            cfg.EmpireCount = 2;
            cfg.RequireManualBattles = true;
            cfg.MaxTurns = stop - 1;
            string prep = Guid.NewGuid().ToString("N");
            var game = s.First;
            if (mode.StartsWith("replay/", StringComparison.Ordinal))
            {
                cfg.DefaultModelProfile=new() { Model="model-a", ReasoningEffort="max", MaxOutputTokens=4096 };
                cfg.PlayerRoundsPerTurn=4;
                game.PluginVersion=ArenaRelease.Current;
                game.WorldWidth=10;
                game.WorldHeight=8;
                game.WorldWrap=true;
                game.CapturedAtUtc=DateTimeOffset.UtcNow.AddMinutes(-2);
            }
            game.Turn = turn;
            game.CurrentSandboxState = "SandboxState_TurnMain";
            game.Spectator = new() { AllAiAutoPlay = true };
            game.Session = new()
            {
                PreparationId = prep, PreparationState = "Held", PreparationTurn = turn, PreparationStopTurn = stop
            };
            game.NumberOfMajorEmpires = 2;
            var barrier = new TurnBarrierStatusDto
            {
                GameId = game.GameId, LoadId = game.LoadId, Turn = turn, SandboxFrame = 12, BarrierEnabled = true,
                ManualBattleWait = new() { HookBound = true, Enabled = true },
                Config = new() { Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                    AutoDelegateActiveBattlesOnEndTurn = false, EnableTacticalBattles = true, RequireManualBattles = true,
                    LlmControlledEmpireIndices = [0] }
            };
            for (int seat = 0; seat < 2; seat++)
            {
                game.MajorEmpires.Add(new() { EmpireIndex = seat, IsAlive = true, IsReady = false });
                barrier.Empires.Add(new() { EmpireIndex = seat, IsAlive = true, IsLlmControlled = seat == 0, IsEngineReady = false });
            }
            var owner = s.Recorder;
            owner._manifest.RedactedConfig = cfg.CreateRedactedClone();
            owner.UpdateGameMetadata(game);
            var page = Page();
            page.Meta.Turn = turn;
            page.Meta.NumberOfMajorEmpires = 2;
            page.Meta.IsAlive = true;
            owner.RecordPlayerOpening(game, new Dictionary<int, EmpireCompleteHumanView> { [0] = page }, barrier, cfg, prep);
            owner.RecordEmpireHumanView(turn, 0, page);
            const string label = "opening";
            string observation = Directory.CreateDirectory(s.At("scenario/turns/turn_0003")).FullName;
            File.WriteAllText(Path.Combine(observation, "observation.json"), JsonSerializer.Serialize(new
            {
                Mode = "PlayerOpening", PreparationId = prep, game.LoadId, game.GameId, ObservedDigest = label,
                OpeningDigest = label, game.SandboxFrame, AllSeatsHeld = true
            }));
            var reference = new
            {
                Id = prep, Turn = turn, StopTurn = stop, Fingerprint = label, FingerprintVersion = OpeningDecisions.Version,
                Verified = true, game.GameId, game.LoadId, game.SandboxFrame, Players = new[] { 0 }, RequireManualBattles = true
            };
            File.WriteAllText(s.At(Reference311), mode == "unmarked history"
                ? JsonSerializer.Serialize(reference) : owner.ScenarioReferenceJson(reference));
            File.WriteAllText(s.At("claim"), JsonSerializer.Serialize(new ExperimentStop
            {
                Id = prep, GameId = game.GameId!, LoadId = game.LoadId!, StartTurn = turn, StopTurn = stop, SeatCount = 2
            }));
            var branch = new PreparedBranch(new ScenarioPlan(), prep, game.GameId!, game.LoadId!, turn, label);
            if(mode.StartsWith("replay/",StringComparison.Ordinal))
            {
                Replay311(s,branch,game,barrier,mode[7..]);
                return;
            }
            var strategic = WakeRow311(owner, cfg, 0, turn: turn);
            owner.RecordToolCall(new()
            {
                Turn = turn, EmpireIndex = 0, Round = 1, ToolName = "end_turn", ToolCallId = "done",
                ProviderCallSequence = strategic.CallSequence, TimestampUtc = strategic.TimestampUtc,
                IsEndTurnGate = true, Succeeded = true
            });
            ArenaMatchRunner.EndTurnDecision.Save(s.Dir, page.Meta,
                new EmpireTurnSessionResult { EmpireIndex = 0, CalledEndTurnCleanly = true, EndTurnCallId = "done" });

            // A simultaneous mandatory choice makes this a regular admission.
            // The tactical action by itself cannot recover that classification.
            var reply = WakeRow311(owner, cfg, 1, turn: turn, failed: mode == "failed wake");
            owner.RecordActionView(turn, 0, "battle_command", "battle_tactical", "pre_action", page, "sample");
            var request = new GameActionCommandDto { ActionId = "sample", ActionType = "battle_tactical" };
            var ticket = new GameActionResultDto
            {
                ActionId = request.ActionId, ActionType = request.ActionType, Succeeded = true, OrderType = "OrderBattleMove",
                OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                OutcomeKind = mode == "no last action" ? OrderOutcomeKind.PendingOrUnverified : OrderOutcomeKind.Applied
            };
            owner.RecordActionExecution(turn, 21, 0, new GameActionBatchRequest { ExpectedTurn = turn, Commands = [request] },
                new GameActionBatchResponse { Turn = turn, EmpireIndex = 0, TotalCommands = 1, SucceededCount = 1, Results = [ticket] },
                1, 2, "WakeUp");
            if (mode == "unstarted peer")
                owner.KeepWakeScan(turn, 1, [(0, WaveKind.Regular, 1), (1, WaveKind.Tactical, 1)]);
            else
                owner.KeepWakeScan(turn, 1, [(0, WaveKind.Regular, 1)]);
            int end = mode == "scan limit" ? ArenaMatchRunner.ReplyAllowance(cfg) : mode == "empty tail" ? 2 : 1;
            for (int wave = 2; wave <= end; wave++) owner.KeepWakeScan(turn, wave, []);
            owner.FinalizeRun("PausedForPlayerInput", "synthetic");

            if (mode is "changed call" or "duplicate key" || reply.TimestampUtc <= strategic.TimestampUtc)
            {
                // Separate the synthetic reply from its earlier gate on coarse clocks.
                string file = s.At("llm_calls.jsonl");
                var lines = File.ReadAllLines(file);
                var row = JsonNode.Parse(lines[1])!.AsObject();
                if (reply.TimestampUtc <= strategic.TimestampUtc) row["TimestampUtc"] = strategic.TimestampUtc.AddTicks(1);
                if (mode == "changed call") row["CallSequence"] = 1;
                lines[1] = row.ToJsonString();
                if (mode == "duplicate key") lines[1] = "{\"eMpireIndex\":0," + lines[1][1..];
                File.WriteAllLines(file, lines);
            }
            TrialReplies Read() => TrialReplies.LoadPaused(s.Dir, branch, game, barrier, cfg, _ => s.At("claim"));
            byte[] before = File.ReadAllBytes(s.At(Manifest));
            if (mode is "mixed admission" or "empty tail" or "unmarked history")
            {
                var held = Read();
                bool old = mode == "unmarked history";
                Check(held.Waves == 1 && held.SchedulerWave == end && held.RegularWaves == (old ? 0 : 1) &&
                    held.TacticalWaves == (old ? 1 : 0) && held.SeatRegularWaves.GetValueOrDefault(0) == (old ? 0 : 1) &&
                    !held.OfficialContinuation && held.Interrupted.Count == 0 && held.Pending.Length == 0 &&
                    held.EarlierCalls.Count == 2 && held.Input == 20, "The held turn restored the wrong budget.");
            }
            else Refuse<InvalidDataException>(() => Read());
            if (mode is "changed call" or "duplicate key" or "unstarted peer") s.RejectRestore();
            Check(before.SequenceEqual(File.ReadAllBytes(s.At(Manifest))) && !File.Exists(s.At(ChangesName)),
                "A wake check changed the recording or switched the provider.");
        }

        private static void WakeLedger311(string mode)
        {
            using var s = new Sample(mode != "plain");
            var owner = s.Recorder;
            var cfg = s.Config;
            bool legacy = mode is "plain" or "legacy packed" or "legacy re-pause";
            if (!legacy) WriteReference311(s);
            var rows = new List<LlmCallAuditRecord>();
            (int Regular, int Tactical, Dictionary<int, int> Seats, int Through) Read(int last) =>
                TrialReplies.RecoverWakeUsage(cfg, ReadRecorderManifest(s.At(Manifest)), legacy ? null : 1,
                    1, last, rows, new HashSet<(int Seat, int SubPhase)> { (0, 2) });
            const string pause = "PausedForPlayerInput";
            if (mode is "no rounds" or "provider retry")
            {
                rows.Add(WakeRow311(owner, cfg, 0, failed: mode == "provider retry"));
                if (mode == "no rounds") owner.KeepWakeScan(1, 1, []);
                owner.FinalizeRun(mode == "no rounds" ? pause : "PausedProviderOutage", "synthetic");
                var early = Read(0);
                Check(early.Regular == 0 && early.Tactical == 0 && early.Seats.Count == 0 &&
                    early.Through == (mode == "no rounds" ? 1 : 0), "A scan or strategic failure acquired wake charges.");
                if (mode == "no rounds") return;
                owner = s.Restore();
                owner.RestoreOpeningCounts(1, rows);
                rows.Add(WakeRow311(owner, cfg, 0, round: 2));
            }
            if (mode == "first scan empty") owner.KeepWakeScan(1, 1, []);
            int first = mode == "first scan empty" ? 2 : 1;
            if (mode != "no first call") rows.Add(WakeRow311(owner, cfg, first));
            if (mode == "parallel")
            {
                rows.Add(WakeRow311(owner, cfg, first, 1));
                rows.Add(WakeRow311(owner, cfg, first, 2));
                rows.Add(WakeRow311(owner, cfg, first, 3));
                (rows[1], rows[3]) = (rows[3], rows[1]);
                for (int round = 2; round <= 5; round++) rows.Add(WakeRow311(owner, cfg, first, 0, round));
                owner.KeepWakeScan(1, first, [(3, WaveKind.Tactical, 1), (0, WaveKind.Regular, 1),
                    (2, WaveKind.Tactical, 1), (1, WaveKind.Regular, 1)]);
            }
            else if (mode == "no admission") owner.KeepWakeScan(1, first, []);
            else owner.KeepWakeScan(1, first, [(mode == "wrong seat" ? 1 : 0, WaveKind.Regular, 1)]);

            int latest = first;
            if (mode is "regular limit" or "separate seats" or "prior phase" or "inverted waves")
            {
                if (mode is "regular limit" or "separate seats")
                {
                    cfg.MaxSameTurnWakeUpWaves = 1;
                    cfg.MaxSubPhasesPerTurn = 2;
                }
                int seat = mode == "separate seats" ? 1 : 0;
                rows.Add(WakeRow311(owner, cfg, ++latest, seat));
                owner.KeepWakeScan(1, latest, [(seat, WaveKind.Regular, seat == 0 ? 2 : 1)]);
                if (mode == "prior phase") rows.Reverse();
                if (mode == "inverted waves") (rows[0].CallSequence, rows[1].CallSequence) = (2, 1);
            }
            if (mode is "tactical limit" or "no tactical quota")
            {
                cfg.MaxTacticalWakeUpWaves = mode == "tactical limit" ? 1 : 0;
                for (int i = 0; i < 2; i++)
                {
                    rows.Add(WakeRow311(owner, cfg, ++latest));
                    owner.KeepWakeScan(1, latest, [(0, WaveKind.Tactical, 2)]);
                }
            }
            if (mode == "wrong wave") { owner.KeepWakeScan(1, ++latest, []); }
            owner.FinalizeRun(pause, "synthetic");
            var stamp = ReadRecorderManifest(s.At(Manifest)).SameTurnWake;
            if (legacy)
            {
                Check(stamp == null && Read(first).Tactical == 1, "Legacy admission evidence was invented.");
                if (mode == "legacy re-pause")
                {
                    owner = s.Restore();
                    owner.RestoreOpeningCounts(1, rows);
                    rows.Add(WakeRow311(owner, cfg, 2));
                    owner.KeepWakeScan(1, 2, [(0, WaveKind.Regular, 1)]);
                    owner.FinalizeRun(pause, "synthetic");
                    Check(ReadRecorderManifest(s.At(Manifest)).SameTurnWake == null && Read(2).Through == 2,
                        "An index seal changed the legacy classification path.");
                }
                return;
            }
            if (mode is "parallel" or "first scan empty" or "separate seats" or "provider retry")
            {
                var result = Read(latest);
                Check(result.Regular == (mode == "separate seats" ? 2 : 1) && result.Through == latest &&
                    result.Tactical == (mode == "parallel" ? 1 : 0) && result.Seats[0] == 1 &&
                    result.Seats.Count == (mode is "parallel" or "separate seats" ? 2 : 1) &&
                    result.Seats.Values.All(x => x == 1), "Admissions were inferred from tools or counted twice.");
                return;
            }
            if (mode == "missing proof")
            {
                var missing = ReadRecorderManifest(s.At(Manifest));
                missing.SameTurnWake = null;
                Refuse<InvalidDataException>(() => TrialReplies.RecoverWakeUsage(cfg, missing, 1, 1, first, rows, null));
                return;
            }
            if (mode is "two pauses" or "next turn" or "no new scan")
            {
                owner = s.Restore();
                Check(!s.Header().ContainsKey("SameTurnWake"), "Running status retained a paused checkpoint.");
                owner.RestoreOpeningCounts(1, rows);
                if (mode == "no new scan")
                {
                    owner.FinalizeRun(pause, "synthetic");
                    var same = Read(1);
                    Check(same.Regular == 1 && same.Tactical == 0 && same.Through == 1 && same.Seats[0] == 1,
                        "Reopening an unchanged turn reassigned its admission.");
                    return;
                }
                if (mode == "next turn")
                {
                    owner.UpdateGameMetadata(s.Next);
                    owner.FinalizeRun(pause, "synthetic");
                    Check(!s.Header().ContainsKey("SameTurnWake"), "A new turn inherited earlier admissions.");
                    return;
                }
                rows.Add(WakeRow311(owner, cfg, 2));
                owner.KeepWakeScan(1, 2, [(0, WaveKind.Tactical, 2)]);
                owner.FinalizeRun(pause, "synthetic");
                var again = Read(2);
                Check(again.Through == 2 && again.Regular == 1 && again.Tactical == 1 && again.Seats[0] == 1,
                    "The first pause's charges were lost or restored twice.");
                return;
            }
            switch (mode)
            {
                case "wrong index": rows[0].CallIndexWithinTurn++; break;
                case "wrong turn": rows[0].Turn++; break;
                case "wrong subphase": rows[0].SubPhase++; break;
                case "bad round": rows[0].Round = 2; rows[0].CallIndexWithinTurn++; break;
                case "round limit": rows[0].Round = 41; rows[0].CallIndexWithinTurn += 40; break;
                case "reused sequence": rows.Add(rows[0]); break;
            }
            if (mode is "bad round" or "wrong index" or "wrong turn" or "wrong subphase" or "round limit" or "inverted waves")
            {
                // Rebuild the call digest for internally contradictory inputs:
                // the individual ledger constraints must still reject them.
                var saved = ReadRecorderManifest(s.At(Manifest));
                saved.SameTurnWake = stamp! with { CallsSha256 = WakeCallDigest(rows) };
                Refuse<InvalidDataException>(() => TrialReplies.RecoverWakeUsage(cfg, saved, 1, 1, latest, rows, null));
            }
            else Refuse<InvalidDataException>(() => Read(mode == "no first call" ? 0 : latest));
        }

        private static void DamagedWake311(string fault)
        {
            using var s = new Sample();
            WriteReference311(s);
            WakeRow311(s.Recorder, s.Config, 1);
            s.Recorder.KeepWakeScan(1, 1, [(0, WaveKind.Regular, 1)]);
            s.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic");
            var header = s.Header();
            var wake = header["SameTurnWake"]!.AsObject();
            var list = wake["Charges"]!.AsArray();
            var entry = list[0]!.AsObject();
            switch (fault)
            {
                case "deleted": header.Remove("SameTurnWake"); break;
                case "null": header["SameTurnWake"] = null; break;
                case "alias": header["sameturnwake"] = wake.DeepClone(); break;
                case "extra field": entry["Other"] = true; break;
                case "same seat": list.Add(entry.DeepClone()); break;
                case "wrong kind": entry["Kind"] = "regular"; break;
                case "swapped class": entry["Kind"] = "Tactical"; break;
                case "through": wake["Through"] = 2; break;
                case "no digest": wake.Remove("CallsSha256"); break;
                case "call digest": wake["CallsSha256"] = new string('B', 64); break;
                case "zero wave": entry["Wave"] = 0; break;
            }
            string body = header.ToJsonString();
            if (fault == "duplicate stamp") body = "{\"SameTurnWake\":" + wake.ToJsonString() + "," + body[1..];
            File.WriteAllText(s.At(Manifest), body);
            Refused311(s);
        }
    }
}
