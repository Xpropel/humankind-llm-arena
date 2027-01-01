using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using History = HumankindArena.Orchestrator.HeldDecisionHistory;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // No file access, endpoint profile, grant object, provider, or transport.
    private sealed class HeldHistorySample
    {
        private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(100);
        private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        private static string Mark(string tag) => Digest(Encoding.UTF8.GetBytes(tag));
        private static byte[] Wire(string input) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            model = "synthetic", max_tokens = 1024, stream = false,
            messages = new[] { new { role = "system", content = "Test" }, new { role = "user", content = input } },
            tools = new[] { new { type = "function", function = new { name = "sample" } } },
            tool_choice = "auto", parallel_tool_calls = true, reasoning_effort = "max"
        });
        private static JsonObject Object(object value) => JsonSerializer.SerializeToNode(value)!.AsObject();
        private static readonly TrialBuild Source = new(new BridgeModulesDto
        {
            Bridge = new string('a', 32), Contracts = new string('b', 32), Simulation = new string('c', 32)
        }, new string('b', 32), new string('d', 32), new string('e', 32), Mark("manuals"));
        private static readonly TrialBuild Controller = Source with { Host = new string('f', 32) };

        internal byte[] Original = Wire("Before"), Fresh = Wire("After");
        internal readonly JsonObject Previous, Other, Lost, Next, Send, Claim, Continuation;
        internal string Ending = "\r\n";
        internal bool OnlySent;
        internal JsonObject? Later;
        internal bool FlipEarlier;
        private readonly List<JsonObject> tail = [];

        private static LlmCallAuditRecord Row(int seq, int round, int seat, int seconds, long observation, byte[] request) =>
            new()
            {
                CallSequence = seq, Turn = 5, EmpireIndex = seat, Round = round, SubPhase = 1, SubPhaseIndex = 1,
                CallIndexWithinTurn = round, PhaseKind = "Interactive", TimestampUtc = At.AddSeconds(seconds),
                HttpStatusCode = 200, Succeeded = true, WireMatches = true, ParseSucceeded = true,
                StreamRequested = false, ParallelToolCallsWireSent = true, TransportTraceVersion = 1, Attempts = 1,
                PriorRetries = [], ReturnedToolDigests = [Mark("tool")], FinishReason = "tool_calls",
                RequestedModel = "synthetic", ServedModel = "synthetic",
                MaxOutputTokens = 1024, ReasoningEffort = "max", TotalElapsedMs = 300,
                DecisionView = new(1, 5, seat, 17, observation, At.AddSeconds(seconds - 1)),
                BudgetCheck = new("EqualBudgetResearch", 8000, 1024, 12000, request.Length, null, 180, null),
                RequestSha256 = Digest(request)
            };

        internal HeldHistorySample()
        {
            var previous = Row(1, 1, 1, -3, 8, Wire("Earlier"));
            previous.Attempts = 2;
            previous.PriorHttpStatuses = [502];
            previous.PriorRetries = [new(1, RetryReason.HttpStatus, 502, 24, 100)];
            Previous = Object(previous);
            Other = Object(Row(2, 1, 0, -2, 2, Wire("Other")));
            var failed = Row(3, 2, 1, 0, 0, Original);
            failed.HttpStatusCode = 0;
            failed.WireMatches = failed.Succeeded = failed.ParseSucceeded = false;
            failed.ServedModel = "";
            failed.FinishReason = "";
            failed.ReturnedToolDigests = [];
            failed.DecisionView = null;
            failed.ErrorMessage = "No headers";
            failed.FinalTransportStage = "AmbiguousPostSend";
            failed.PriorConnectionFailures.Add(1, "PostSendTransportReset [ResponseEnded]");
            Lost = Object(failed);
            var next = Row(4, 3, 1, 5, 10, Fresh);
            next.DecisionView = new(1, 5, 1, 17, 10, At.AddSeconds(2));
            Next = Object(next);
            Claim = Object(new
            {
                Schema = 1, Time = At.AddSeconds(1), Action = "AbandonUnansweredSend",
                Game = "board", Load = "session", Run = "local", Turn = 5, Seat = 1, Round = 2, CallSequence = 3,
                RequestSha256 = Digest(Original), ManifestSha = Mark("manifest"), CallsSha = "",
                PriorArchiveSha = Mark("archive"), InventorySha = Mark("inventory"), CertificateSha256 = Mark("review"),
                SourceBuild = Source, ControllerBuild = Controller, UsageUnknown = true, MatchedTrial = false,
                ResumeAt = 3, ResearchCredit = 0
            });
            Send = Object(new
            {
                Schema = 1, Time = At.AddSeconds(4), ClaimSha256 = "", Turn = 5, Seat = 1, Round = 3,
                NextSequence = 4, PriorFailedSequence = 3, PriorUsageUnknown = true, NewRequestSha256 = Digest(Fresh),
                NewView = next.DecisionView, State = "AuthorizedBeforeSend", ResearchCredit = 0
            });
            Continuation = Object(new
            {
                Turn = 5, Waves = 0, OriginalOpeningFrame = 7, ResumeFrame = 17, GameId = "board", LoadId = "session",
                Pending = Array.Empty<int>(), TacticalPending = Array.Empty<int>(), DraftPending = Array.Empty<int>(),
                ClosingPending = Array.Empty<int>(), ReviewPending = Array.Empty<int>(),
                TacticalContinuationSeats = Array.Empty<int>(), Build = Controller, Time = At.AddSeconds(3)
            });
        }

        internal void ReplaceFresh(byte[] value)
        {
            Fresh = value;
            Send["NewRequestSha256"] = Digest(value);
            Next["RequestSha256"] = Digest(value);
            Next["BudgetCheck"]!["CandidateUtf8Bytes"] = value.Length;
        }

        internal void InterruptAgain()
        {
            Later = Lost.DeepClone().AsObject();
            Later["CallSequence"] = 5;
            Later["Round"] = 4;
            Later["CallIndexWithinTurn"] = 4;
            Later["TimestampUtc"] = At.AddSeconds(7);
            Later["RequestSha256"] = Mark("different interruption");
        }

        internal JsonObject Append(int sequence, int seat, int round = 1, int turn = 6, int phase = 1)
        {
            var row = Row(sequence, round, seat, sequence + 6, sequence + 10, Wire($"Synthetic decision {sequence}"));
            row.Turn = turn;
            row.SubPhaseIndex = row.SubPhase = phase;
            row.PhaseKind = phase == 1 ? "Interactive" : "WakeUp";
            row.CallIndexWithinTurn = EmpireTurnToolSession.ComputeCallIndexWithinTurn(phase, round, 6, 6);
            row.DecisionView = new(1, turn, seat, sequence + 30, sequence + 10, At.AddSeconds(sequence + 5));
            var result = Object(row);
            tail.Add(result);
            return result;
        }

        internal (History.Pins Pins, History.Evidence Data) Pack()
        {
            // Rebind the internal hashes after mutations to test the semantic checks separately.
            string Line(JsonObject row) => row.ToJsonString() + Ending;
            string prefix = (FlipEarlier ? Line(Other) + Line(Previous) : Line(Previous) + Line(Other)) + Line(Lost);
            string hash = Mark(prefix);
            var pins = new History.Pins("board", "session", "local", 5, 1, 2, 3, 6, 17, 8, At,
                Digest(Original), Mark("manifest"), hash, Mark("archive"), Mark("inventory"), Mark("review"), Source, Controller);
            Claim["CallsSha"] = hash;
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(Claim);
            Send["ClaimSha256"] = Digest(bytes);
            string ledger = prefix + (OnlySent ? "" : Line(Next)) + (Later == null ? "" : Line(Later)) +
                string.Concat(tail.Select(Line));
            return (pins, new History.Evidence(bytes, JsonSerializer.SerializeToUtf8Bytes(Send),
                Encoding.UTF8.GetBytes(Line(Continuation)), Encoding.UTF8.GetBytes(ledger), Original, Fresh));
        }
    }

    private static void HeldDecisionHistoryTests(Action<string, Action> run)
    {
        static void Check(History.Finding f, History.Status state, int? earlier = null)
        {
            Assert(f.State == state, $"Unexpected state {f.State} at {f.Check}.");
            Assert(!f.CanResume && !f.MatchedTrial && f.ExecutionCredit == 0 && f.ResearchCredit == 0,
                "Historical diagnostics must carry no authority or credit.");
            if (earlier.HasValue)
                Assert(f.RecoveredHttp502 == earlier && f.PreviousRoundRecovered502 == (earlier > 0) &&
                    f.FailedUsageUnknown == true, "Usage classifications were conflated.");
        }
        void Case(string name, Action<HeldHistorySample> change, History.Status state = History.Status.Conflict,
            int? earlier = null) => run("HeldHistory " + name, () =>
        {
            var sample = new HeldHistorySample();
            change(sample);
            var (pins, data) = sample.Pack();
            Check(History.Review(pins, data), state, earlier);
        });
        void Bytes(string name, Func<History.Pins, History.Evidence, History.Finding> change,
            History.Status state = History.Status.Conflict) => run("HeldHistory " + name, () =>
        {
            var (pins, data) = new HeldHistorySample().Pack();
            Check(change(pins, data), state);
        });

        const History.Status complete = History.Status.HistoricalDecisionRecorded;
        Case("order reversed preflight rows retain recovered HTTP 502", s => s.FlipEarlier = true, complete, 1);
        Case("order same seat serial and other seats interleaved across later turns", s =>
        {
            s.FlipEarlier = true;
            s.Append(6, 0); s.Append(5, 1);
            s.Append(8, 0, 2); s.Append(9, 2); s.Append(7, 1, 2);
            s.Append(10, 0, 3);
            s.Append(12, 0, turn: 7); s.Append(11, 1, turn: 7);
        }, complete, 1);
        Case("order same turn wake with independent seats and real call indices", s =>
        {
            s.Ending = "\n";
            s.Append(6, 0, turn: 5, phase: 2); s.Append(5, 1, turn: 5, phase: 2);
            s.Append(7, 1, 2, turn: 5, phase: 2);
        }, complete, 1);
        Case("order interleaved seats with optional unrecorded decision point", s =>
        {
            s.Append(6, 1).Remove("DecisionView");
            s.Append(5, 0);
        }, complete, 1);
        Case("order later successful retry does not count towards the old prefix", s =>
        {
            var a = s.Append(6, 0);
            a["Attempts"] = 2;
            a["PriorHttpStatuses"] = s.Previous["PriorHttpStatuses"]!.DeepClone();
            a["PriorRetries"] = s.Previous["PriorRetries"]!.DeepClone();
            s.Append(5, 1);
        }, complete, 1);
        Case("order later waves can skip a seat but must retain the configured stride", s =>
        {
            s.Append(5, 0, phase: 2)["CallIndexWithinTurn"] = 31;
            s.Append(7, 0, phase: 4)["CallIndexWithinTurn"] = 91;
            s.Append(6, 1, phase: 4)["CallIndexWithinTurn"] = 91;
        }, complete, 1);
        Case("order later interruption after a closed window has no new authority", s =>
        {
            s.FlipEarlier = true;
            s.InterruptAgain();
        }, complete, 1);
        Bytes("order identical logical prefix in different physical order is not the pinned digest", (p, d) =>
        {
            var alternative = new HeldHistorySample { FlipEarlier = true }.Pack();
            var finding = History.Review(p, d with { Calls = alternative.Data.Calls });
            Assert(finding.Check == History.Stage.Prefix, "The byte-for-byte prefix check must run on the original order.");
            return finding;
        });
        Case("order preflight lacks a complete prior response", s =>
        {
            s.FlipEarlier = true;
            s.Other["ReturnedToolDigests"] = new JsonArray();
        });
        Case("order preflight duplicate", s => s.Other["CallSequence"] = 1);
        Case("order preflight reaches past loss", s => s.Other["CallSequence"] = 4);
        Case("order failed row cannot be displaced", s => s.Lost["CallSequence"] = 2);
        Case("order new row cannot be displaced by a later successful seat", s =>
        {
            s.Next["CallSequence"] = 5;
            s.Append(4, 0);
        });
        Case("order duplicate in one open window", s => { s.Append(6, 0); s.Append(6, 1); });
        Case("order duplicate across closed windows", s => { s.Append(6, 0); s.Append(5, 1); s.Append(6, 2); });
        Case("order open final gap", s => s.Append(6, 0));
        Case("order oversized gap", s => s.Append(5, 0)["CallSequence"] = long.MaxValue);
        Case("order same seat cannot reverse", s =>
        {
            s.Append(6, 0);
            s.Append(5, 0, 2)["TimestampUtc"] = DateTimeOffset.UnixEpoch.AddDays(100).AddSeconds(15);
        });
        Case("order same seat duplicate round", s => { s.Append(5, 1); s.Append(6, 1); });
        Case("order same seat clock regresses", s =>
        {
            var first = s.Append(5, 1);
            s.Append(6, 1, 2)["TimestampUtc"] = first["DecisionView"]!["CapturedAtUtc"]!.DeepClone();
        });
        Case("order inversion across turn boundary", s => { s.Append(6, 0); s.Append(5, 1, turn: 7); });
        Case("order inversion across wake boundary", s => { s.Append(6, 0); s.Append(5, 1, phase: 2); });
        Case("order impossible wake index", s => s.Append(5, 0, phase: 2)["CallIndexWithinTurn"] = 2);
        Case("order impossible fractional stride", s => s.Append(5, 0, phase: 3)["CallIndexWithinTurn"] = 42);
        Case("order mismatched wake clocks", s =>
        {
            s.Append(6, 0, phase: 2);
            s.Append(5, 1, phase: 2)["CallIndexWithinTurn"] = 31;
        });
        Case("order a new turn cannot return to the original turn", s =>
        {
            s.Append(5, 1);
            s.Append(6, 1, turn: 5, phase: 2);
        });
        Case("order second strategic round after phase change", s =>
        {
            s.Append(5, 1, phase: 2);
            s.Append(6, 1, 2);
        });
        Case("order different ordinary actor after exclusive restart", s => s.Append(5, 0, 2, turn: 5));
        Case("order incomplete tail cannot close a window", s =>
        {
            s.Append(6, 0);
            s.Append(5, 1).Remove("TimestampUtc");
        });
        Case("order mixed decision identity", s =>
        {
            s.Append(6, 0)["DecisionView"]!["Seat"] = 1;
            s.Append(5, 1);
        });
        Case("order unsigned later success", s =>
        {
            s.Append(6, 0).Remove("RequestSha256");
            s.Append(5, 1);
        });
        Case("order incomplete postflight budget", s =>
        {
            s.Append(6, 0)["BudgetCheck"]!.AsObject().Remove("PostflightViolation");
            s.Append(5, 1);
        });
        Case("order corrupted prior HTTP 502 observation", s =>
        {
            s.FlipEarlier = true;
            s.Previous["PriorRetries"]![0]!["Reason"] = 0;
        });
        Case("order unanswered call in an inverted window", s =>
        {
            s.Append(6, 0);
            s.InterruptAgain();
            // Attach the failure to the second physical row of this window.
            var lost = s.Later!;
            s.Later = null;
            var last = s.Append(5, 1);
            last.Clear();
            foreach (var field in lost) last.Add(field.Key, field.Value?.DeepClone());
            last["Turn"] = 6;
        });
        Case("order incomplete retry in a later window", s =>
        {
            s.Append(6, 0)["Attempts"] = 2;
            s.Append(5, 1);
        });
        Case("order later request reuses the fresh bytes", s =>
            s.Append(5, 1)["RequestSha256"] = s.Next["RequestSha256"]!.DeepClone());
        Bytes("order unfinished tail after a closed window", (_, _) =>
        {
            var sample = new HeldHistorySample();
            sample.Append(6, 0); sample.Append(5, 1);
            var (pins, data) = sample.Pack();
            return History.Review(pins, data with { Calls = data.Calls[..^1] });
        });
        Case("same frame after a recovered HTTP 502 and an intervening seat", _ => { }, complete, 1);
        run("HeldHistory other seat retry is not the previous actor round", () =>
        {
            var sample = new HeldHistorySample();
            sample.Other["Attempts"] = 2;
            sample.Other["PriorRetries"] = sample.Previous["PriorRetries"]!.DeepClone();
            sample.Other["PriorHttpStatuses"] = sample.Previous["PriorHttpStatuses"]!.DeepClone();
            sample.Previous["Attempts"] = 1;
            sample.Previous["PriorRetries"] = new JsonArray();
            sample.Previous["PriorHttpStatuses"] = new JsonArray();
            var (pins, data) = sample.Pack();
            var result = History.Review(pins, data);
            Check(result, complete);
            Assert(result is { RecoveredHttp502: 1, PreviousRoundRecovered502: false, FailedUsageUnknown: true },
                "An earlier retry was attributed to the wrong actor.");
        });
        Case("LF with no earlier retry and a later frame", s =>
        {
            s.Ending = "\n";
            s.Previous["Attempts"] = 1;
            s.Previous["PriorRetries"] = new JsonArray();
            s.Previous["PriorHttpStatuses"] = new JsonArray();
            s.Send["NewView"]!["Frame"] = 20;
            s.Next["DecisionView"]!["Frame"] = 20;
            s.Continuation["ResumeFrame"] = 20;
        }, complete, 0);
        Case("another interruption does not grant another recovery", s => s.InterruptAgain(), complete, 1);
        Case("send is only a preflight receipt", s => s.OnlySent = true, History.Status.SendReceiptOnly, 1);
        Case("nonempty stop reply", s =>
        {
            s.Next["FinishReason"] = "stop";
            s.Next["ReturnedToolDigests"] = new JsonArray();
            s.Next["ResponseChars"] = 10;
        }, complete, 1);
        Bytes("no independent pins", (_, d) => History.Review(null, d), History.Status.MissingEvidence);
        Bytes("no fresh request", (p, d) => History.Review(p, d with { NewRequest = default }), History.Status.MissingEvidence);
        Bytes("no failed request", (p, d) => History.Review(p, d with { FailedRequest = default }), History.Status.MissingEvidence);
        Bytes("detached review", (p, d) => History.Review(p with { CertificateSha256 = p.InventorySha }, d));
        Bytes("round cap", (p, d) => History.Review(p with { RoundLimit = p.Round }, d));
        Bytes("raw claim bytes", (p, d) => History.Review(p, d with { Claim = d.Claim.ToArray().Append((byte)' ').ToArray() }));
        Bytes("old request bytes", (p, d) => History.Review(p, d with { FailedRequest = d.NewRequest }));
        Bytes("fresh request bytes", (p, d) => History.Review(p, d with { NewRequest = d.FailedRequest }));
        Bytes("prefix line endings", (p, d) => History.Review(p, d with
            { Calls = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(d.Calls.Span).Replace("\r\n", "\n")) }));
        Bytes("unfinished journal", (p, d) => History.Review(p, d with { Calls = d.Calls[..^1] }));
        Bytes("same continuation twice", (p, d) => History.Review(p, d with
            { Continuations = d.Continuations.ToArray().Concat(d.Continuations.ToArray()).ToArray() }));
        Case("wrong load", s => s.Claim["Load"] = "elsewhere");
        Case("wrong bridge", s => s.Claim["ControllerBuild"]!["Game"]!["Bridge"] = new string('9', 32));
        Case("withheld inventory", s => s.Claim.Remove("InventorySha"));
        Case("old usage marked known", s => s.Claim["UsageUnknown"] = false);
        Case("claim for matched credit", s => s.Claim["MatchedTrial"] = true);
        Case("send asks for credit", s => s.Send["ResearchCredit"] = 1);
        Case("duplicate case alias", s => s.Send["seat"] = 1);
        Case("handoff has stale load", s => s.Continuation["LoadId"] = "other");
        Case("pending seat", s => s.Continuation["Pending"] = new JsonArray(1));
        Case("unrelated handoff frame", s => s.Continuation["ResumeFrame"] = 19);
        Case("send before the handoff", s => s.Send["Time"] = s.Claim["Time"]!.DeepClone());
        Case("unaccounted retry", s => s.Previous["PriorRetries"] = new JsonArray());
        Case("unreported gateway usage called known", s => s.Previous["PriorRetries"]![0]!["UpstreamUsageUnknown"] = false);
        Case("prior observation changed", s => s.Previous["DecisionView"]!["SeatObservation"] = 9);
        Case("earlier failure", s => s.Other["Succeeded"] = false);
        Case("incorrect reset", s => s.Lost["PriorConnectionFailures"]!["1"] = "ConnectionRefused");
        Case("alternate retry key", s => s.Lost["PriorConnectionFailures"]!["01"] = "PostSendTransportReset [ResponseEnded]");
        Case("502 instead of unknown response", s => s.Lost["HttpStatusCode"] = 502);
        Case("zero is not unknown", s => s.Lost["TotalTokens"] = 0);
        Case("missing usage field", s => s.Lost.Remove("TotalTokens"));
        Case("command in failed reply", s => s.Lost["CommandCount"] = 1);
        Case("duplicated usage key", s => s.Lost["usagereported"] = true);
        Case("failure on another seat", s => s.Lost["EmpireIndex"] = 0);
        Case("wrong next actor", s => s.Next["EmpireIndex"] = 0);
        Case("round reused", s => s.Next["Round"] = 2);
        Case("skipped next sequence", s => s.Next["CallSequence"] = 5);
        Case("wake cannot stand in", s => s.Next["PhaseKind"] = "WakeUp");
        Case("no delivery", s => s.Next["WireMatches"] = false);
        Case("no parsing", s => s.Next["ParseSucceeded"] = false);
        Case("no result under a tool finish", s => s.Next["ReturnedToolDigests"] = new JsonArray());
        Case("new send still unknown", s => s.Next["FinalTransportStage"] = "AmbiguousPostSend");
        Case("model changed", s => s.Next["ServedModel"] = "another");
        Case("observation stopped", s =>
        {
            s.Next["DecisionView"]!["SeatObservation"] = 8;
            s.Send["NewView"]!["SeatObservation"] = 8;
        });
        Case("different capture", s => s.Next["DecisionView"]!["CapturedAtUtc"] = s.Send["Time"]!.DeepClone());
        Case("receipt predates send", s => s.Next["TimestampUtc"] = s.Continuation["Time"]!.DeepClone());
        Case("clock with offset", s => s.Next["DecisionView"]!["CapturedAtUtc"] =
            s.Send["NewView"]!["CapturedAtUtc"]!.GetValue<DateTimeOffset>().ToOffset(TimeSpan.FromHours(1)));
        Case("same request despite new hashes", s => s.ReplaceFresh(s.Original));
        Case("assistant history in fresh request", s =>
        {
            var wire = JsonNode.Parse(s.Fresh)!.AsObject();
            wire["messages"]!.AsArray().Add(new JsonObject { ["role"] = "assistant", ["content"] = "Test" });
            s.ReplaceFresh(JsonSerializer.SerializeToUtf8Bytes(wire));
        });
        Case("lowercase digest", s => s.Send["NewRequestSha256"] =
            s.Send["NewRequestSha256"]!.GetValue<string>().ToLowerInvariant());
        Case("reused later sequence", s => { s.InterruptAgain(); s.Later!["CallSequence"] = 4; });
        Case("later actor reuses round", s => { s.InterruptAgain(); s.Later!["Round"] = 3; });
        Case("repeated original request", s =>
        {
            s.InterruptAgain();
            s.Later!["RequestSha256"] = s.Lost["RequestSha256"]!.DeepClone();
        });
    }
}
