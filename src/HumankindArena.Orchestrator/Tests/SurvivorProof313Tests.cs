using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class SurvivorProofFixture313
    {
        internal readonly TrialBoundaryPause Pause;
        internal readonly TurnMetricLine Metric;
        internal readonly MatchManifestRecord Saved;
        internal readonly SurvivorPauseProof.Readings Reads;

        internal SurvivorProofFixture313()
        {
            var f = new SurvivorCase312();
            f.Next.MajorEmpires[1].IsAlive = true;
            f.Full.MajorEmpires[0].IsReady = null;
            f.Barrier.Empires[3].IsEngineReady = null;
            Assert(f.Reason() != null, "The fixture is not a valid sole-survivor hold.");
            Pause = new("test-run", f.Prep.Id, f.Next.GameId, f.Next.LoadId, 3, 9,
                f.Controllers.Select(i => new PlayerMemory(i, ["synthetic private note"], [])).ToArray(), new());
            Metric = new()
            {
                Played = true, Turn = 2, Empires = f.Played.MajorEmpires,
                Following = TurnObservation.Capture(f.Played, f.Next, true)
            };
            Saved = new()
            {
                Status = "Paused", LastRecordedTurn = 2, RunId = Pause.RunId,
                GameId = Pause.GameId, LastLoadId = Pause.LoadId, RedactedConfig = f.Policy,
                PluginVersion = f.Full.PluginVersion, NumberOfMajorEmpires = 4, LatestStandings = f.Next.MajorEmpires,
                StandingsObservedTurn = 3, StandingsObservedFrame = 9,
                BoundaryPauseSha256 = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Pause)))
            };
            Reads = SurvivorPauseProof.Capture(f.Next, f.Probe, f.Opening, f.Barrier);
            Saved.SoleSurvivorPause = SurvivorPauseProof.Seal(Reads, Saved.BoundaryPauseSha256);
            Assert(Seat() == 2, "The original hold could not be verified.");
        }

        internal int? Seat() => SurvivorPauseProof.Review(Saved, Pause, Metric);
    }

    private static void SurvivorProof313Tests(Action<string, Action> run)
    {
        const string tag = "R313SurvivorProof ";
        static void Reject(params Func<SurvivorPauseProof.Readings, SurvivorPauseProof.Readings>[] changes)
        {
            foreach (var change in changes)
            {
                var f = new SurvivorProofFixture313();
                // Recompute the digest so structural checks must catch the contradiction.
                f.Saved.SoleSurvivorPause = SurvivorPauseProof.Seal(change(f.Reads), f.Saved.BoundaryPauseSha256!);
                Assert(f.Seat() == null, "A contradictory observation survived review in " + change.Method.Name);
            }
        }

        run(tag + "loss after Following preserves the earlier two-seat clock and the unused boundary", () =>
            SurvivorOpening312(true, delayed: true));
        run(tag + "operator evidence has a closed projection and no native result or invented barrier time", () =>
        {
            var f = new SurvivorProofFixture313();
            var envelope = f.Saved.SoleSurvivorPause!.Value;
            var body = envelope.GetProperty("Data");
            var readings = body.GetProperty("Observations");
            var barrier = readings.GetProperty("Barrier");
            Assert(envelope.GetProperty("Sha256").GetString() ==
                Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body))) &&
                body.GetProperty("ConfirmsNativeVictory").ValueKind == JsonValueKind.False &&
                !barrier.TryGetProperty("CapturedAtUtc", out _) && barrier.GetProperty("Seats").GetArrayLength() == 4 &&
                barrier.GetProperty("Seats")[3].GetProperty("IsEngineReady").ValueKind == JsonValueKind.Null &&
                readings.GetProperty("Full").GetProperty("Seats")[0].GetProperty("IsReady").ValueKind == JsonValueKind.Null,
                "The barrier acquired a synthetic timestamp, readiness, or a victory flag.");
            string wire = envelope.GetRawText();
            Assert(!new[] { "synthetic private note", f.Pause.RunId, f.Pause.PreparationId,
                    "\"GameId\"", "\"LoadId\"", "\"EmpireName\"", "\"WorldSeed\"", "\"Military\"", "\"Map\"" }
                .Any(x => wire.Contains(x, StringComparison.Ordinal)), "A private field escaped the projection.");
        });
        run(tag + "only an active paused manifest can present a bound observation", () =>
        {
            var f = new SurvivorProofFixture313();
            Assert(SurvivorPauseProof.Review(f.Saved, f.Pause with { PreparationId = "changed" }, f.Metric) == null,
                "Another boundary inherited the observation.");
            f.Saved.Status = "Running";
            Assert(f.Seat() == null && !JsonSerializer.SerializeToElement(f.Saved).TryGetProperty("SoleSurvivorPause", out _),
                "Continuation still published the old pause.");
            f.Saved.Status = "Paused";
            f.Saved.ConfirmedGameEnd = true;
            Assert(f.Seat() == null, "A native end inherited an operator-only result.");
            f.Saved.ConfirmedGameEnd = false;
            f.Saved.SoleSurvivorPause = null;
            Assert(f.Seat() == null && !JsonSerializer.SerializeToElement(f.Saved).TryGetProperty("SoleSurvivorPause", out _),
                "A legacy or manual pause gained a field.");
        });
        run(tag + "digest checks and absent fields do not default to a negative life observation", () =>
        {
            foreach (var mode in new[] { "digest", "missing", "extra", "clock", "null" })
            {
                var f = new SurvivorProofFixture313();
                var envelope = JsonNode.Parse(f.Saved.SoleSurvivorPause!.Value.GetRawText())!.AsObject();
                var body = envelope["Data"]!;
                if (mode == "digest") envelope["Sha256"] = new string('0', 64);
                if (mode == "missing") body["Observations"]!["Full"]!["Seats"]![0]!.AsObject().Remove("IsAlive");
                if (mode == "extra") body["Other"] = true;
                if (mode == "clock") body["Observations"]!["Full"]!["CapturedAtUtc"] = "invalid";
                if (mode == "null") body["Observations"]!["Barrier"] = null;
                f.Saved.SoleSurvivorPause = JsonSerializer.SerializeToElement(envelope);
                Assert(f.Seat() == null, "Invalid envelope passed: " + mode);
            }
        });
        run(tag + "independent scope and clock checks survive recomputed digests", () => Reject(
            x => x with { Survivor = 1 },
            x => x with { PluginVersion = "old" },
            x => x with { NumberOfMajorEmpires = 3 },
            x => x with { Following = x.Following with { Frame = 11 } },
            x => x with { Following = x.Compact },
            x => x with { Compact = x.Compact with { ScopeSha256 = new string('B', 64) } },
            x => x with { Full = x.Full with { Turn = 4 } },
            x => x with { Full = x.Full with { EndGameStatus = "EndGame" } },
            x => x with { Full = x.Full with { CapturedAtUtc = x.Compact.CapturedAtUtc } },
            x => x with { Full = x.Full with { Frame = 10 } },
            x => x with { Barrier = x.Barrier with { ScopeSha256 = "" } },
            x => x with { Barrier = x.Barrier with { Frame = 11 } }));
        run(tag + "missing, repeated, unheld, changed or already ready seats cannot confirm a sole survivor", () => Reject(
            x => x with { Compact = x.Compact with { Seats = x.Compact.Seats[..3] } },
            x => { x.Compact.Seats[1] = x.Compact.Seats[0]; return x; },
            x => { x.Compact.Seats[1] = x.Compact.Seats[1] with { IsAlive = true }; return x; },
            x => { x.Full.Seats[2] = x.Full.Seats[2] with { IsReady = null }; return x; },
            x => { x.Full.Seats[0] = x.Full.Seats[0] with { IsAlive = true }; return x; },
            x => x with { Barrier = x.Barrier with { SnapshotReadable = null } },
            x => { x.Barrier.Seats[1] = x.Barrier.Seats[1] with { IsLlmControlled = false }; return x; },
            x => { x.Barrier.Seats[2] = x.Barrier.Seats[2] with { IsEngineReady = true }; return x; },
            x => { x.Barrier.Seats[2] = x.Barrier.Seats[2] with { HasSubmittedEndTurnForCurrentTurn = true }; return x; },
            x => { x.Barrier.Seats[3] = x.Barrier.Seats[3] with { IsAlive = true }; return x; }));
    }
}
