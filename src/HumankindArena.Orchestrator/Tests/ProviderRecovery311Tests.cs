using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private static void RegisterProvider311(Action<string, Action> run)
        {
            foreach (string mode in new[]
            {
                "first switch", "plain", "legacy packed", "repeat", "historical rows", "relay retry",
                "damaged owner", "mixed pages", "stale pause", "late collision", "cancelled",
                "missing permission", "different model", "seat changed", "no interrupted seat",
                "ambiguous", "partial answer", "tool dispatched", "forbidden", "malformed prior",
                "empty prior", "incomplete prior", "unbound prior", "prior changed", "prior removed",
                "publish failed", "cancel before publish", "preserve foreign receipt", "preserve prior receipt",
                "after first rename"
            })
                run("R311 provider recovery " + mode, () => ProviderCase311(mode));
        }

        // Build the real opening, barrier, claim, zero-response call, and recorder
        // checkpoint. No HTTP handler, client, credentials or live match are used.
        private static void ProviderCase311(string mode)
        {
            bool packed = mode != "plain";
            using var s = new Sample(packed, start: false);
            var prior = s.Config;
            prior.PlayerSeats = [0];
            prior.EmpireCount = 2;
            prior.MaxTurns = 6;
            prior.PlayerRoundsPerTurn = 4;
            prior.DefaultModelProfile = new()
            {
                Model = mode == "different model" ? "model-a" : "deepseek-flash",
                ReasoningEffort = "max", MaxOutputTokens = 393216
            };
            var current = prior.CreateRedactedClone();
            current.ResumeOnOfficialDeepSeek = true;
            current.DefaultModelProfile = new()
            {
                BaseUrl = "https://api.deepseek.com", Model = "deepseek-flash",
                ReasoningEffort = "max", MaxOutputTokens = 393216, ApiKey = "****"
            };
            string prep = Guid.NewGuid().ToString("N");
            const int turn = 3, stop = 7;
            var game = s.First;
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
                Config = new() { Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                    AutoDelegateActiveBattlesOnEndTurn = false, EnableTacticalBattles = true, RequireManualBattles = false,
                    LlmControlledEmpireIndices = [0] }
            };
            for (int seat = 0; seat < 2; seat++)
            {
                game.MajorEmpires.Add(new() { EmpireIndex = seat, IsAlive = true, IsReady = false });
                barrier.Empires.Add(new() { EmpireIndex = seat, IsAlive = true, IsLlmControlled = seat == 0, IsEngineReady = false });
            }

            var owner = s.Recorder;
            owner._manifest.RedactedConfig = prior.CreateRedactedClone();
            owner.UpdateGameMetadata(game);
            var page = Page();
            page.Meta.Turn = turn;
            page.Meta.NumberOfMajorEmpires = 2;
            page.Meta.IsAlive = true;
            owner.RecordPlayerOpening(game, new Dictionary<int, EmpireCompleteHumanView> { [0] = page }, barrier, prior, prep);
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
                Verified = true, game.GameId, game.LoadId, game.SandboxFrame, Players = new[] { 0 }, RequireManualBattles = false
            };
            File.WriteAllText(s.At(Reference311), mode == "legacy packed"
                ? JsonSerializer.Serialize(reference) : owner.ScenarioReferenceJson(reference));
            File.WriteAllText(s.At("claim"), JsonSerializer.Serialize(new ExperimentStop
            {
                Id = prep, GameId = game.GameId!, LoadId = game.LoadId!, StartTurn = turn, StopTurn = stop, SeatCount = 2
            }));
            var branch = new PreparedBranch(new ScenarioPlan(), prep, game.GameId!, game.LoadId!, turn, label);
            var result = new LlmStreamCallResult
            {
                Attempts = 1, StreamRequested = false, Succeeded = false,
                HttpStatusCode = mode switch { "ambiguous" => 0, "forbidden" => 403, _ => 503 },
                FinalTransportStage = mode == "ambiguous" ? "AmbiguousPostSend" : "HttpStatus",
                RequestedModel = prior.DefaultModelProfile.Model, ReasoningEffort = "max", MaxOutputTokens = 393216,
                CompletionTokens = mode == "partial answer" ? 1 : 0
            };
            var parsed = new ParsedTurnDecision { ParseSucceeded = false };
            if (mode == "tool dispatched") parsed.Commands.Add(new() { ActionType = "move_army" });
            owner.RecordLlmCall(turn, 1, 1, 0, "Synthetic", "Synthetic", 1, "", "", result, parsed,
                round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
            // The page is unrelated to the failed call. Recovery must verify
            // physical bytes even though the interruption has no posted order.
            owner.RecordActionView(turn, 0, "move_army", "move_army", "pre_action", page, "sample");
            owner.FinalizeRun("PausedProviderOutage", "synthetic");
            if (mode == "legacy packed")
            {
                var h = s.Header();
                ClearFields311(h);
                File.WriteAllText(s.At(Manifest), h.ToJsonString());
            }
            string marker = s.At(ChangesName);
            byte[] paused = File.ReadAllBytes(s.At(Manifest));
            TrialReplies Read(ArenaMatchConfig cfg) =>
                TrialReplies.LoadPaused(s.Dir, branch, game, barrier, cfg, _ => s.At("claim"));
            void Unchanged() => Check(paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))) &&
                !File.Exists(marker), "A failed continuation changed the paused recording.");

            if (mode is "ambiguous" or "partial answer" or "tool dispatched" or "forbidden")
            {
                Refuse<InvalidDataException>(() => Read(current));
                Unchanged();
                return;
            }
            if (mode == "relay retry")
            {
                var same = Read(prior);
                Check(!same.OfficialContinuation && same.Interrupted.Count == 1, "Relay retry acquired switch authority.");
                Refuse<InvalidDataException>(() => ContinueOfficial(current, s.Dir, same, game, default));
                Unchanged();
                Check(s.Restore()._actionViewSeq == 1 && !File.Exists(marker), "Ordinary recovery emitted a switch.");
                return;
            }
            if (mode is "malformed prior" or "empty prior" or "incomplete prior" or "unbound prior")
            {
                var body = JsonSerializer.Serialize(new
                {
                    Turn = turn, Frame = 11, Time = DateTimeOffset.UtcNow, Reason = "EmptyProviderFailure",
                    Interrupted = new[] { new { Seat = 1, RoundsUsed = 1 } }, Previous = "XS",
                    Next = "DeepSeek", Model = "deepseek-flash", StrictComparison = false
                });
                string old = mode switch
                {
                    "malformed prior" => "{}\n", "empty prior" => "", "incomplete prior" => body, _ => body + "\n"
                };
                File.WriteAllText(marker, old);
                Refuse<InvalidDataException>(() => Read(current));
                Check(paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))) && File.ReadAllText(marker) == old,
                    "An invalid prior transfer was rewritten.");
                return;
            }

            var request = Read(current);
            Check(request.OfficialContinuation && request.Interrupted.Count == 1 && request.Interrupted[0].Spent == 1,
                "The synthetic empty provider failure did not qualify.");
            MatchTelemetryRecorder Continue(CancellationToken token = default) =>
                ContinueOfficial(current, s.Dir, request, game, token);
            if (mode == "cancelled")
            {
                Refuse<OperationCanceledException>(() => Continue(new CancellationToken(true)));
                Unchanged();
                return;
            }
            if (mode == "late collision")
            {
                File.WriteAllText(marker, "other");
                Refuse<InvalidDataException>(() => Continue());
                Check(File.ReadAllText(marker) == "other" && paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))),
                    "A late collision was overwritten.");
                return;
            }
            if (mode is "publish failed" or "cancel before publish" or "preserve foreign receipt" or "after first rename")
            {
                void Publish()
                {
                    Check(File.Exists(marker) && paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))),
                        "The switch must be recorded before Running.");
                    if (mode == "preserve foreign receipt") File.WriteAllText(marker, "other");
                    if (mode == "cancel before publish") throw new OperationCanceledException();
                    if (mode != "after first rename") throw new IOException("Synthetic publication failure.");
                }
                void Commit() => owner.CommitProvider(request.OfficialProof!, request, 11, "deepseek-flash", default, Publish);
                if (mode == "after first rename")
                {
                    Commit();
                    var row = File.ReadAllBytes(marker);
                    request = Read(current);
                    Continue();
                    Check(row.SequenceEqual(File.ReadAllBytes(marker)), "Retry duplicated an already published switch.");
                    return;
                }
                if (mode == "cancel before publish") Refuse<OperationCanceledException>(Commit);
                else Refuse<IOException>(Commit);
                if (mode == "preserve foreign receipt")
                    Check(File.ReadAllText(marker) == "other" && paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))),
                        "A different writer's transfer was removed.");
                else Unchanged();
                return;
            }
            switch (mode)
            {
                case "damaged owner": Mutate(s.At(s.Rows().Single().RelativePath)); break;
                case "mixed pages": File.WriteAllBytes(s.At(FirstPath), [1]); break;
                case "missing permission": current.ResumeOnOfficialDeepSeek = false; break;
                case "seat changed": current.PlayerSeats = [1]; break;
                case "no interrupted seat": request.Interrupted.Clear(); break;
                case "stale pause": File.AppendAllText(s.At(Manifest), " "); paused = File.ReadAllBytes(s.At(Manifest)); break;
            }
            if (mode is "damaged owner" or "mixed pages" or "missing permission" or "seat changed" or
                "no interrupted seat" or "stale pause" or "different model")
            {
                Refuse<InvalidDataException>(() => Continue());
                Unchanged();
                return;
            }

            var resumed = Continue();
            byte[] first = File.ReadAllBytes(marker);
            var lines = File.ReadAllLines(marker);
            var row0 = JsonNode.Parse(lines.Single())!.AsObject();
            Check(resumed.ManifestFlushCount == 1 && s.Header()["Status"]!.GetValue<string>() == "Running" &&
                row0["Turn"]!.GetValue<int>() == turn && row0["Frame"]!.GetValue<int>() == 11 &&
                row0["StrictComparison"]!.GetValue<bool>() == false && row0["Interrupted"]!.AsArray().Count == 1,
                "Expected one committed provider switch and one Running publication.");
            if (mode is "first switch" or "plain" or "legacy packed") return;

            resumed.FinalizeRun("PausedForPlayerInput", "synthetic");
            paused = File.ReadAllBytes(s.At(Manifest));
            if (mode == "historical rows")
            {
                row0["Interrupted"] = new JsonArray();
                File.AppendAllText(marker, row0.ToJsonString() + Environment.NewLine);
                first = File.ReadAllBytes(marker);
            }
            Refuse<InvalidDataException>(() => Read(prior));
            request = Read(current);
            if (mode is "prior changed" or "prior removed")
            {
                if (mode == "prior changed") File.AppendAllText(marker, " ");
                else File.Delete(marker);
                Refuse<InvalidDataException>(() => Continue());
                Check(paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))) &&
                    (mode == "prior removed" ? !File.Exists(marker) : File.ReadAllBytes(marker).Length == first.Length + 1),
                    "A stale provider activation was reused.");
                return;
            }
            if (mode == "preserve prior receipt")
            {
                Refuse<IOException>(() => owner.CommitProvider(request.OfficialProof!, request, 11, "deepseek-flash",
                    default, () => throw new IOException("Synthetic publication failure.")));
                Check(paused.SequenceEqual(File.ReadAllBytes(s.At(Manifest))), "A failed retry replaced the pause.");
            }
            else Continue();
            Check(first.SequenceEqual(File.ReadAllBytes(marker)), "An official retry changed the first switch.");
        }
    }
}
