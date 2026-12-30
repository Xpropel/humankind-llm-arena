using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-29r2 G02/G03/G06/G07/G14/G16 verification tests (seat-liveness gating, strict action-view
/// restore matrix, deferred-settlement origin/observation bindings, RequestTimeout retries +
/// CallSequence guard, G16 comment clarification, and hygiene/line-cap invariants).
/// </summary>
public static class SR29r2FowPurityPatchTests
{
    private const BindingFlags PrivInst = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Register(Action<string, Action> run)
    {
        run("SR29r2-G02-G03: ScenarioPlan gates all Players.Seats Alive and 3 specs declare explicit Alive=true", () =>
        {
            string root = FindRepoRoot();
            string sr29Path = Path.Combine(root, "docs", "sr29_scenarios", "sr29_newgame_timelimit_manual.json");
            foreach (var (rel, expectedSeats) in new[]
            {
                ("docs/sr03_scenarios/sr03_t31_era2_huns_2turns.json", new[] { 0, 1, 2, 3 }),
                ("docs/sr03_scenarios/sr03_t6_era1_phoenicia_2turns.json", new[] { 0, 1, 2, 3 }),
                ("docs/sr29_scenarios/sr29_newgame_timelimit_manual.json", new[] { 0, 1, 2, 3 })
            })
            {
                using var doc = ScenarioPlan.Read(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
                plan.Validate();
                foreach (int s in expectedSeats)
                    Assert(plan.Require.Any(r => r.Seat == s && r.Alive == true), $"{rel} missing Alive=true for E{s}.");
            }

            using var sr29Doc = ScenarioPlan.Read(sr29Path);
            var sr29 = sr29Doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options)!;
            Assert(sr29.NewGame?.ExtraGameOptions.GetValueOrDefault("GameOption_PeacefulMode") == "True" && sr29.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_NumberOfContinents") == "4" && sr29.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_NewWorld") == "No",
                "sr29_newgame_timelimit_manual.json must include PeacefulMode=True, NumberOfContinents=4, NewWorld=No.");

            // Implicit Alive gate even when Require is empty.
            sr29.Require.Clear();
            for (int mask = 0; mask < 16; mask++)
            {
                var views = new Dictionary<int, EmpireCompleteHumanView>();
                for (int s = 0; s < 4; s++)
                {
                    var v = new EmpireCompleteHumanView();
                    v.Meta.EmpireIndex = s; v.Meta.Turn = sr29.TargetTurn; v.Meta.IsAlive = (mask & (1 << s)) != 0;
                    v.Meta.GameId = "g"; v.Meta.LoadId = "l"; v.Meta.SandboxFrame = 100;
                    views[s] = v;
                }
                var fails = sr29.Check(views, beforeOrders: false).ToArray();
                Assert((fails.Length == 0) == (mask == 15), $"Mask {mask} diverged: [{string.Join(",", fails)}]");
            }

            sr29.Require.Add(new SeatConditions { Seat = 1, Alive = false });
            bool rejectedDead = false;
            try { sr29.Validate(); } catch (InvalidDataException) { rejectedDead = true; }
            Assert(rejectedDead, "Validate() must reject Alive=false for a seat in Players.Seats.");
        });

        run("SR29r2-G06: RestoreActionViewIndex enforces keys, contiguous seq, meta, canon/dedup, and zero orphans", () =>
        {
            string[] modes = { "normal", "valid_same", "missing_seq", "zero_seq", "duplicate_seq", "gap", "reverse",
                "seat", "turn", "frame", "stage", "missing_index", "last_missing", "blank_stage", "dedup_only", "blank_bytes", "missing_length" };
            foreach (string key in modes)
            {
                string tmp = Path.Combine(Path.GetTempPath(), "sr29r2_g06_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    var cfg = new ArenaMatchConfig { RunName = "chk", RunsOutputDirectory = tmp, RequireModelDecisions = true };
                    var rec = new MatchTelemetryRecorder(cfg);
                    string dir = rec.RunDirectory;
                    void Put(int frame, string id)
                    {
                        var v = new EmpireCompleteHumanView();
                        v.Meta.GameId = "g"; v.Meta.LoadId = "l"; v.Meta.Turn = 20; v.Meta.SandboxFrame = frame; v.Meta.EmpireIndex = 2;
                        rec.RecordActionView(20, 2, "view_panel", "sample", "pre_action", v, id);
                    }
                    Put(501, "a"); Put(502, "b"); rec.FinalizeRun("PausedForPlayerInput", "fixture");
                    string idxPath = Path.Combine(dir, "action_view_index.jsonl");
                    var lines = File.ReadAllLines(idxPath).ToList();
                    var item = JsonNode.Parse(lines[1])!.AsObject();
                    switch (key)
                    {
                        case "missing_seq": item.Remove("Seq"); break;
                        case "zero_seq": item["Seq"] = 0; break;
                        case "duplicate_seq": item["Seq"] = 1; break;
                        case "gap": item["Seq"] = 34; break;
                        case "seat": item["Seat"] = 3; break;
                        case "turn": item["Turn"] = 21; break;
                        case "frame": item["SandboxFrame"] = 999; break;
                        case "stage": item["Stage"] = "post_accept"; break;
                        case "blank_stage": item.Remove("Stage"); break;
                        case "blank_bytes": item["Bytes"] = 0; break;
                        case "missing_length": item.Remove("Bytes"); break;
                        case "dedup_only": item["Deduplicated"] = true; break;
                    }
                    lines[1] = item.ToJsonString();
                    if (key == "reverse") lines.Reverse();
                    if (key == "last_missing") lines.RemoveAt(1);
                    if (key == "missing_index") File.Delete(idxPath); else File.WriteAllLines(idxPath, lines);

                    bool ok = key is "normal" or "valid_same";
                    bool threw = false;
                    try
                    {
                        rec = new MatchTelemetryRecorder(cfg, "", dir);
                        Put(key == "valid_same" ? 502 : 503, "c");
                        Assert(JsonNode.Parse(File.ReadAllLines(idxPath).Last())!["Seq"]!.GetValue<long>() == 3, $"{key}: expected Seq=3.");
                    }
                    catch (InvalidDataException) { threw = true; }
                    Assert(ok ? !threw : threw, $"G06 mode '{key}' expected {(ok ? "accept" : "InvalidDataException")}, threw={threw}.");
                }
                finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
            }
        });

        run("SR29r2-G07: Deferred settlement binds OriginPre/Post refs, rejects unrelated turn/same view, records ObsSeq", () =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), "sr29r2_g07_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var cfg = new ArenaMatchConfig { RunName = "ds", RunsOutputDirectory = tmp, RequireModelDecisions = true };
                var rec = new MatchTelemetryRecorder(cfg);
                var metaObj = typeof(MatchTelemetryRecorder).GetField("_manifest", PrivInst)!.GetValue(rec)!;
                metaObj.GetType().GetProperty("GameId")!.SetValue(metaObj, "g7");
                metaObj.GetType().GetProperty("LastLoadId")!.SetValue(metaObj, "l7");
                EmpireCompleteHumanView Make(int t, int frame, long obsSeq, bool withSettlement)
                {
                    var v = new EmpireCompleteHumanView();
                    v.Meta.GameId = "g7"; v.Meta.LoadId = "l7"; v.Meta.Turn = t; v.Meta.EmpireIndex = 0;
                    v.Meta.SandboxFrame = frame; v.Meta.ObservationSequence = obsSeq;
                    if (withSettlement) v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 901UL, TileIndex = 44, MainTerritoryIndex = 7, Status = "BeingSettled" });
                    return v;
                }
                var pre = Make(147, 170, 10, false); var post = Make(147, 172, 11, false); var later = Make(147, 175, 12, true);
                rec.RecordActionView(147, 0, "city_admin", "found_outpost", "pre_action", pre, "act-1");
                rec.RecordActionView(147, 0, "city_admin", "found_outpost", "post_verify", post, "act-1");
                var row = new ActionAuditLine { ActionId = "act-1", Hash = new string('a', 64), OrderType = "OrderArmySettle", Turn = 147, EmpireIndex = 0, Outcome = OrderAudit.Pending, VerificationMessage = "[SettleTurnPending]", ValidationFrame = 172, Parameters = new() { ["armyGuid"] = "55", ["tileIndex"] = "44", ["territoryIndex"] = "7" } };
                typeof(MatchTelemetryRecorder).GetMethod("OpenDeferredSettlementLocked", PrivInst)!.Invoke(rec, new object?[] { row, null });
                rec.RecordEmpireHumanView(148, 0, later); // unrelated_turn: must NOT resolve!
                string path = Path.Combine(rec.RunDirectory, "deferred_settlement_receipts.jsonl");
                Assert(File.ReadAllLines(path).Length == 1, "Unrelated turn arg must not resolve a T147 view.");
                rec.RecordEmpireHumanView(147, 0, post); // same view: must NOT resolve!
                Assert(File.ReadAllLines(path).Length == 1, "Post view must not resolve itself.");
                rec.RecordEmpireHumanView(147, 0, later);
                var lines = File.ReadAllLines(path).Select(l => JsonSerializer.Deserialize<DeferredSettlementReceiptLine>(l)!).ToList();
                Assert(lines.Count == 2 && lines[0].OriginPreFrame == 170 && lines[0].OriginPreObsSeq == 10 && lines[0].OriginPreSha256?.Length == 64 && lines[0].OriginPostFrame == 172 && lines[0].OriginPostObsSeq == 11 && lines[0].OriginPostSha256?.Length == 64 && lines[1].Status == "SettledObserved" && lines[1].ObservedObsSeq == 12 && lines[1].ObservedSha256?.Length == 64, "Deferred settlement receipt missing origin or observed bindings.");
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
        });

        run("SR29r2-G14: OpenAiStreamingClient retries RequestTimeout and TrialReplies checks ProviderCallSequence", () =>
        {
            var prof = new LlmEndpointProfile { BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "deepseek-v4.1-flash-1214", ApiKey = "test-only", MaxOutputTokens = 8192, Stream = false, MaxRetries = 3, RequestTimeoutSeconds = 60 };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            const string okJson = """{"id":"t1","model":"deepseek-v4.1-flash-1214","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":5,"completion_tokens":1}}""";
            using var h1 = new TimeoutOnceHandler(failCount: 1, okJson);
            using var c1 = new OpenAiStreamingClient(h1, (_, _) => Task.CompletedTask,h1.Timer.Start);
            var r1 = c1.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
            Assert(r1.Succeeded && r1.Attempts == 2, $"Expected RequestTimeout to recover on attempt 2, got {r1.Succeeded}/{r1.Attempts}.");

            using var h2 = new TimeoutOnceHandler(failCount: 10, okJson);
            using var c2 = new OpenAiStreamingClient(h2, (_, _) => Task.CompletedTask,h2.Timer.Start);
            var r2 = c2.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!r2.Succeeded && r2.Attempts == 3 && r2.FinalTransportStage == "RequestTimeout" && r2.HttpStatusCode == 0,
                $"Expected exhausted RequestTimeout (3 attempts), got {r2.Attempts}/{r2.FinalTransportStage}.");

            string timeoutDetail = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult { ProviderFailed = true, ProviderFailureHttpStatus = 0, ProviderFailureAttempts = 3, ProviderFailureStage = "RequestTimeout" });
            string ambigDetail = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult { ProviderFailed = true, ProviderFailureHttpStatus = 0, ProviderFailureAttempts = 1, ProviderFailureStage = "AmbiguousPostSend" });
            Assert(timeoutDetail.Contains("before any response headers arrived", StringComparison.Ordinal) && ambigDetail.Contains("ambiguous post-send HTTP=0", StringComparison.Ordinal),
                "Provider pause wording mismatch between RequestTimeout and AmbiguousPostSend.");

            string trialSrc = ReadRepo("src/HumankindArena.Orchestrator/Scenarios/TrialReplies.cs");
            Assert(trialSrc.Contains("noReplySeqs.Contains(failedSeq)", StringComparison.Ordinal) && trialSrc.Contains("paused.Count>0 || noReplySeqs.Count>0", StringComparison.Ordinal),
                "TrialReplies.LoadPaused must verify zero tool calls/orders by ProviderCallSequence.");
        });

        run("SR29r2-Hygiene: Touched/new files satisfy pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot(), secret = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/Scenarios/ScenarioPlan.cs", 500),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.ActionViews.cs", 1000),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.DeferredSettlements.cs", 500),
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 960),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.Helpers.cs", 500),
                ("src/HumankindArena.Orchestrator/Scenarios/TrialReplies.cs", 720),
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs", 970),
                ("docs/sr03_scenarios/sr03_t31_era2_huns_2turns.json", 200),
                ("docs/sr03_scenarios/sr03_t6_era1_phoenicia_2turns.json", 200),
                ("docs/sr29_scenarios/sr29_newgame_timelimit_manual.json", 200),
                ("src/HumankindArena.Orchestrator/Tests/SR29r2FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secret, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private sealed class TimeoutOnceHandler(int failCount, string okBody) : HttpMessageHandler
    {
        private int _calls;
        internal readonly TestProviderDeadline Timer=new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) <= failCount)
                throw Timer.Expire("simulated request timeout");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(okBody, Encoding.UTF8, "application/json") });
        }
    }

    private static string ReadRepo(string rel) => File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
