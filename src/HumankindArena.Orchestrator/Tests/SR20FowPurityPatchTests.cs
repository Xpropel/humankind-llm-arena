using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 D02 / D06 / SR19r2-P1-1 regression tests:
/// - SR20-D02-1: Pre-declared AllowTacticalContinuationAtLimit resumes R55 Applied manual battle command cleanly into TacticalPending
/// - SR20-D02-2: Default false and post-pause config toggles (allow_tactical_after_pause / increase_after_pause / allow_closing_after_pause) fail closed
/// - SR20-D02-3: Tampered BattleGuid, MandatoryBlockerSignature, ReceiptId, SandboxFrame, PostOrderResponse, Outcome, or mixed strategic orders fail closed
/// - SR20-D02-4: highcap_700k_default.json and xover_arm{A,B}.json enable AllowTacticalContinuationAtLimit symmetrically within caps
/// - SR20-D06-1: EmpireTurnToolSession passes audit.CallSequence into InterruptedTool and InterruptedTool stores ProviderCallSequence
/// - SR20-P1-1: FormatProviderPauseDetail reports actual HTTP=499/502/0/unknown without mislabeling non-zero HTTP errors as HTTP=0
/// - SR20-WL-1: IsWildlife preserves verified LesserEmpire Mammoth (LiveVisible) &amp; Deer (BSO) while blocking unmet Minor leaks and Major/KnownMinor spoofs
/// - SR20r2-499-1: OpenAiStreamingClient retries HTTP 499 using profile MaxRetries without reading body, preserves non-retryable 4xx, and stays synchronized with TrialReplies and CrossoverPort
/// </summary>
public static class SR20FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR20-D02-1: AllowTacticalContinuationAtLimit resumes verified R55 manual battle command into TacticalPending", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr20_d02_pos_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var fixture = BuildTacticalPauseFixture(tempRoot, "ok", allowTactical: true, mixedStrategic: false);
                var resumed = TrialReplies.LoadPaused(fixture.RunDir, fixture.Branch, fixture.Overview, fixture.Barrier, fixture.Config, fixture.ClaimLookup);

                bool hasReceipt = resumed.TacticalReceipts.TryGetValue(0, out var receipt);
                Assert(resumed.TacticalPending.SequenceEqual(new[] { 0 }) &&
                       resumed.Interrupted.ContainsKey(1) &&
                       hasReceipt && receipt != null &&
                       receipt.BattleGuid == 8025UL &&
                       receipt.MandatoryBlockerSignature == "ActiveBattle:8025" &&
                       receipt.OrderResponse == "Valid" &&
                       receipt.PostOrderResponse == "Valid" &&
                       receipt.Outcome == OrderAudit.Applied,
                    "Expected seat 0 in TacticalPending with bound BattleGuid=8025 receipt.");
                Assert(resumed.Matches(fixture.Overview, fixture.Barrier, fixture.Config),
                    "Resumed TrialReplies must satisfy Matches().");

                var res = new EmpireTurnSessionResult
                {
                    EmpireIndex = 0, TotalRounds = 4, PromptTokens = 400,
                    ManualBattleAtLimit = true, TacticalContinuationAtLimit = true, TacticalReceipt = receipt
                };
                Assert(ArenaMatchRunner.CanFinishInReplyPhase(fixture.Config, res),
                    "CanFinishInReplyPhase must accept TacticalContinuationAtLimit when pre-declared.");
                Assert(ArenaMatchRunner.TryBindActiveBattleAtLimit(fixture.Config, fixture.Seat0View, 0, 40, out ulong bound, out string sig, 8025UL) &&
                       bound == 8025UL && sig == "ActiveBattle:8025",
                    "TryBindActiveBattleAtLimit must bind exact BattleGuid=8025.");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR20-D02-2: Default false and post-pause config toggles fail closed", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr20_d02_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                // Pre-SR20 default (AllowTacticalContinuationAtLimit=false) rejects CommandCount=1 even if marker exists.
                var def = BuildTacticalPauseFixture(tempRoot, "def_false", allowTactical: false, mixedStrategic: false);
                AssertThrowsInvalidData(() =>
                    TrialReplies.LoadPaused(def.RunDir, def.Branch, def.Overview, def.Barrier, def.Config, def.ClaimLookup),
                    "default false must reject command-based continuation");

                var tacRes = new EmpireTurnSessionResult
                {
                    EmpireIndex = 0, TotalRounds = 4, PromptTokens = 400,
                    ManualBattleAtLimit = true, TacticalContinuationAtLimit = true
                };
                Assert(!ArenaMatchRunner.CanFinishInReplyPhase(def.Config, tacRes),
                    "CanFinishInReplyPhase must reject TacticalContinuationAtLimit when disabled.");

                // Post-pause allow_tactical_after_pause, increase_after_pause, allow_closing_after_pause all rejected.
                foreach (string mode in new[] { "allow_tactical_after_pause", "increase_after_pause", "allow_closing_after_pause" })
                {
                    var cfg = def.Config.CreateRedactedClone();
                    if (mode == "allow_tactical_after_pause") cfg.AllowTacticalContinuationAtLimit = true;
                    if (mode == "increase_after_pause") cfg.PlayerRoundsPerTurn++;
                    if (mode == "allow_closing_after_pause") cfg.AllowClosingReplyAtLimit = true;
                    AssertThrowsInvalidData(() =>
                        TrialReplies.LoadPaused(def.RunDir, def.Branch, def.Overview, def.Barrier, cfg, def.ClaimLookup),
                        mode + " must be rejected");
                }
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR20-D02-3: Tampered marker, receipt, frame, verdict, or mixed strategic orders fail closed", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr20_d02_tmp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var mixed = BuildTacticalPauseFixture(tempRoot, "mixed", allowTactical: true, mixedStrategic: true);
                AssertThrowsInvalidData(() =>
                    TrialReplies.LoadPaused(mixed.RunDir, mixed.Branch, mixed.Overview, mixed.Barrier, mixed.Config, mixed.ClaimLookup),
                    "mixed strategic move_army in final batch must fail");

                string[] mutations = { "battleGuid", "blockerSig", "receiptId", "futureFrame", "badPost", "pendingOutcome" };
                foreach (string mut in mutations)
                {
                    var fx = BuildTacticalPauseFixture(tempRoot, "mut_" + mut, allowTactical: true, mixedStrategic: false);
                    string markerPath = Path.Combine(fx.RunDir, "turns", "turn_0040", "empire_0", "tactical_continuation.marker");
                    var obj = JsonNode.Parse(File.ReadAllText(markerPath))!.AsObject();
                    switch (mut)
                    {
                        case "battleGuid": obj["BattleGuid"] = 9999UL; break;
                        case "blockerSig": obj["MandatoryBlockerSignature"] = "ActiveBattle:9999"; break;
                        case "receiptId": obj["ReceiptId"] = "deadbeef"; break;
                        case "futureFrame": obj["SandboxFrame"] = 9999; break;
                        case "badPost": obj["PostOrderResponse"] = "Invalid"; break;
                        case "pendingOutcome": obj["Outcome"] = OrderAudit.Pending; break;
                    }
                    File.WriteAllText(markerPath, obj.ToJsonString());
                    AssertThrowsInvalidData(() =>
                        TrialReplies.LoadPaused(fx.RunDir, fx.Branch, fx.Overview, fx.Barrier, fx.Config, fx.ClaimLookup),
                        "mutation " + mut + " must fail");
                }
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("SR20-D02-4: Dynamic 700k and crossover profiles enable AllowTacticalContinuationAtLimit symmetrically", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (string rel in new[]
            {
                "docs/sr12_scenarios/profiles/highcap_700k_default.json",
                "docs/sr12_scenarios/profiles/xover_armA.json",
                "docs/sr12_scenarios/profiles/xover_armB.json"
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal) && !raw.Contains("1017", StringComparison.Ordinal),
                    rel + " violated LF/secret/1017 gate.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= 200, $"{rel} has {lines}L (cap 200L).");
                var cfg = ArenaMatchConfig.LoadFromFile(full);
                Assert(cfg.AllowTacticalContinuationAtLimit, rel + " must enable AllowTacticalContinuationAtLimit.");
            }
        });

        run("SR20-D06-1: EmpireTurnToolSession passes audit.CallSequence into InterruptedTool", () =>
        {
            string root = FindRepoRoot();
            string session = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs"), Encoding.UTF8);
            string tool = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/InterruptedTool.cs"), Encoding.UTF8);
            Assert(session.Contains("new InterruptedTool(_ctx, tc, round, subPhaseIndex, isWakeUpSubPhase ? \"WakeUp\" : \"Interactive\", audit.CallSequence)", StringComparison.Ordinal),
                "EmpireTurnToolSession must pass audit.CallSequence into InterruptedTool.");
            Assert(tool.Contains("ProviderCallSequence=providerCallSequence", StringComparison.Ordinal) &&
                   tool.Contains("ArgumentOutOfRangeException", StringComparison.Ordinal),
                "InterruptedTool must persist ProviderCallSequence and reject missing/non-positive model sequences.");
        });

        run("SR20-P1-1: FormatProviderPauseDetail emits actual HTTP status instead of hardcoding HTTP=0", () =>
        {
            string d499 = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult
            {
                ProviderFailed = true, ProviderFailureHttpStatus = 499, ProviderFailureAttempts = 1, ProviderFailureStage = "HttpStatus"
            });
            string d502 = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult
            {
                ProviderFailed = true, ProviderFailureHttpStatus = 502, ProviderFailureAttempts = 3, ProviderFailureStage = "HttpStatus"
            });
            string d0 = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult
            {
                ProviderFailed = true, ProviderFailureHttpStatus = 0, ProviderFailureAttempts = 1, ProviderFailureStage = "AmbiguousPostSend"
            });
            string dNull = ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult { ProviderFailed = true });

            Assert(d499.Contains("HTTP=499", StringComparison.Ordinal) && d499.Contains("attempts=1", StringComparison.Ordinal) &&
                   !d499.Contains("HTTP=0", StringComparison.Ordinal), "HTTP 499 mislabeled: " + d499);
            Assert(d502.Contains("HTTP=502", StringComparison.Ordinal) && !d502.Contains("HTTP=0", StringComparison.Ordinal),
                "HTTP 502 mislabeled: " + d502);
            Assert(d0.Contains("HTTP=0", StringComparison.Ordinal) && d0.Contains("ambiguous post-send", StringComparison.Ordinal),
                "HTTP 0 must retain ambiguous post-send guidance: " + d0);
            Assert(dNull.Contains("HTTP=unknown", StringComparison.Ordinal) && !dNull.Contains("HTTP=0", StringComparison.Ordinal),
                "Unknown HTTP status must not be labeled HTTP=0: " + dNull);
        });

        run("SR20r2-499-1: HTTP 499 retries up to profile MaxRetries pre-dispatch and stays synced across TrialReplies and CrossoverPort", () =>
        {
            const string okBody = """{"id":"r499","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2}}""";
            var prof = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "qwen4-max",
                ApiKey = "test-only", ReasoningEffort = "xhigh", MaxOutputTokens = 262144,
                Stream = false, MaxRetries = 5, RequestTimeoutSeconds = 720, RequireServedModelMatch = true
            };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };

            // (a) 499 -> 200 retry with identical payload, zero body read on 499, PriorHttpStatuses=[499]
            bool bodyRead499 = false;
            var waitsOk = new List<TimeSpan>();
            var handlerOk = new StatusQueueHandler(
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyRead499 = true) },
                () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(okBody, Encoding.UTF8, "application/json") });
            using (var client = new OpenAiStreamingClient(handlerOk, (d, _) => { waitsOk.Add(d); return Task.CompletedTask; }))
            {
                var r = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(r.Succeeded && r.HttpStatusCode == 200 && r.Attempts == 2 &&
                       r.PriorHttpStatuses.SequenceEqual(new[] { 499 }) && !bodyRead499 &&
                       handlerOk.Payloads.Count == 2 && handlerOk.Payloads.Distinct(StringComparer.Ordinal).Count() == 1 &&
                       waitsOk.SequenceEqual(new[] { TimeSpan.FromSeconds(2) }),
                    "HTTP 499 -> 200 must retry identically without reading 499 body.");
            }

            // (b) 499 exhaustion uses profile MaxRetries=5 (no hardcoded sub-cap), clears outputs, records HttpStatus
            bool bodyReadExhaust = false;
            var waitsExhaust = new List<TimeSpan>();
            var handlerExhaust = new StatusQueueHandler(
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadExhaust = true) },
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadExhaust = true) },
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadExhaust = true) },
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadExhaust = true) },
                () => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadExhaust = true) });
            LlmStreamCallResult exhausted;
            using (var client = new OpenAiStreamingClient(handlerExhaust, (d, _) => { waitsExhaust.Add(d); return Task.CompletedTask; }))
            {
                exhausted = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!exhausted.Succeeded && exhausted.HttpStatusCode == 499 && exhausted.Attempts == 5 &&
                       exhausted.PriorHttpStatuses.SequenceEqual(new[] { 499, 499, 499, 499 }) &&
                       exhausted.FinalTransportStage == "HttpStatus" && exhausted.ErrorMessage == "HTTP 499" &&
                       exhausted.ToolCalls.Count == 0 && exhausted.RawResponseJson.Length == 0 &&
                       exhausted.Content.Length == 0 && exhausted.ReasoningContent == null &&
                       !bodyReadExhaust && handlerExhaust.Payloads.Count == 5 &&
                       waitsExhaust.SequenceEqual(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(25) }),
                    "Exhausted HTTP 499 must respect MaxRetries=5 with standard backoff and empty outputs.");
            }

            // (c) Non-retryable 400/401/403/404 stay Attempts=1
            foreach (int code in new[] { 400, 401, 403, 404 })
            {
                var h = new StatusQueueHandler(() => new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent("err") });
                using var c = new OpenAiStreamingClient(h, (_, _) => Task.CompletedTask);
                var r = c.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!r.Succeeded && r.HttpStatusCode == code && r.Attempts == 1 && h.Payloads.Count == 1,
                    $"HTTP {code} must remain non-retryable.");
            }

            // (d) TrialReplies.InspectPauseRecoverability accepts clean 499 and rejects any output/token/digest/finish_reason
            LlmCallAuditRecord Clean499() => new()
            {
                Succeeded = false, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 10,
                HttpStatusCode = 499, ErrorMessage = exhausted.ErrorMessage, Attempts = exhausted.Attempts,
                PriorHttpStatuses = exhausted.PriorHttpStatuses, FinalTransportStage = exhausted.FinalTransportStage,
                StreamRequested = false, SseChunkCount = 0, PromptTokens = 0, CompletionTokens = 0,
                ReasoningTokens = 0, CommandCount = 0, ResponseChars = 0, ReturnedToolDigests = Array.Empty<string>(),
                RequestedModel = prof.Model, ReasoningEffort = prof.ReasoningEffort, MaxOutputTokens = prof.MaxOutputTokens,
                FinishReason = string.Empty
            };
            var okInspect = TrialReplies.InspectPauseRecoverability(Clean499(), 55, prof);
            Assert(okInspect.Recoverable && okInspect.Stage == "HttpStatus" && okInspect.Reason == "retryable_http_status",
                $"Clean HTTP 499 pause must be recoverable, got {okInspect}.");

            var dirtyTokens = Clean499(); dirtyTokens.PromptTokens = 1;
            var dirtyChars = Clean499(); dirtyChars.ResponseChars = 5;
            var dirtyDigest = Clean499(); dirtyDigest.ReturnedToolDigests = new[] { new string('A', 64) };
            var dirtyFinish = Clean499(); dirtyFinish.FinishReason = "stop";
            var dirty400 = Clean499(); dirty400.HttpStatusCode = 400;
            Assert(!TrialReplies.Recoverable(dirtyTokens, 55, prof) &&
                   !TrialReplies.Recoverable(dirtyChars, 55, prof) &&
                   !TrialReplies.Recoverable(dirtyDigest, 55, prof) &&
                   !TrialReplies.Recoverable(dirtyFinish, 55, prof) &&
                   !TrialReplies.Recoverable(dirty400, 55, prof),
                "Dirty HTTP 499 or HTTP 400 must remain unrecoverable.");

            // (e) Static 3-way allowlist sync with ScenarioBank CrossoverPort.RetryHttpCodes (runtime tested in SbTestCrossover20Port)
            string xoverSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "tools", "ScenarioBank", "Src", "CrossoverPort.cs"));
            Assert(xoverSrc.Contains("RetryHttpCodes = new() { 408, 429, 499, 500, 502, 503, 504 };", StringComparison.Ordinal),
                "CrossoverPort.RetryHttpCodes must stay synchronized with OpenAiStreamingClient and TrialReplies.");
        });

        run("SR20-WL-1: IsWildlife exposes visible Mammoth and BSO Deer while stripping unmet Minors and rejecting spoofs", () =>
        {
            var visible = new HashSet<int> { 1990, 2066 };

            // 1. Positive Mammoth on LiveVisible tile 2066
            var mam = BuildWildlifeBattleView(foeEmpire: 72, foeTile: 2066, battleSightOnly: false, isWildlife: true, unitDef: "Unit_Mammoth");
            BattlefieldVisibility.Project(mam);
            var mb = mam.Military.ActiveBattles[0];
            Assert(mb.DefenderEmpireIndex == 72 && mb.DefenderIsWildlife == true &&
                   mb.Report!.Defender.LeaderEmpireIndex == 72 &&
                   mb.BattleUnits.Exists(u => u.EmpireIndex == 72 && u.IsWildlife == true && u.TileIndex == 2066) &&
                   mb.Report.Units.Exists(u => u.EmpireIndex == 72 && u.IsWildlife == true && u.TileIndex == 2066) &&
                   BattleScope.IsSafe(mam, visible, out string mReason) && mReason.Length == 0 &&
                   TacticalGuard.VisibleOpponents(mam, mb).Any(u => u.EmpireIndex == 72 && u.TileIndex == 2066),
                "LiveVisible wildlife Mammoth must remain targetable and pass BattleScope.IsSafe.");

            // 2. Positive Deer on BattleSightOnly tile 1989
            var deer = BuildWildlifeBattleView(foeEmpire: 72, foeTile: 1989, battleSightOnly: true, isWildlife: true, unitDef: "Unit_Deer");
            BattlefieldVisibility.Project(deer);
            var db = deer.Military.ActiveBattles[0];
            Assert(db.DefenderEmpireIndex == 72 && db.DefenderIsWildlife == true &&
                   db.Report!.Defender.LeaderEmpireIndex == 72 &&
                   db.BattleUnits.Exists(u => u.EmpireIndex == 72 && u.IsWildlife == true && u.TileIndex == 1989 && u.BattleSightOnly) &&
                   db.Report.Units.Exists(u => u.EmpireIndex == 72 && u.IsWildlife == true && u.TileIndex == 1989) &&
                   BattleScope.IsSafe(deer, visible, out string dReason) && dReason.Length == 0 &&
                   TacticalGuard.VisibleOpponents(deer, db).Any(u => u.EmpireIndex == 72 && u.TileIndex == 1989),
                "BattleSightOnly wildlife Deer must remain targetable and pass BattleScope.IsSafe.");

            // 3. Negative unmet diplomatic Minor (not tagged IsWildlife) on BSO tile 1989 must stay withheld
            var minor = BuildWildlifeBattleView(foeEmpire: 70, foeTile: 1989, battleSightOnly: true, isWildlife: null, unitDef: "Unit_Scout");
            BattlefieldVisibility.Project(minor);
            var minB = minor.Military.ActiveBattles[0];
            Assert(minB.DefenderEmpireIndex == -1 &&
                   minB.Report!.Defender.LeaderEmpireIndex == -1 &&
                   minB.BattleUnits.TrueForAll(u => u.TileIndex != 1989) &&
                   minB.Report.Units.TrueForAll(u => u.TileIndex != 1989) &&
                   BattleScope.IsSafe(minor, visible, out _),
                "Unmet diplomatic minor on BSO tile must remain redacted from both BattleUnits and Report.Units.");

            // 4. Negative spoof: IsWildlife=true on Major empire (1) or KnownMinorFaction (5) rejected by BattleScope & cleared by Project
            var spoofMajor = BuildWildlifeBattleView(foeEmpire: 1, foeTile: 2066, battleSightOnly: false, isWildlife: true, unitDef: "Unit_Warrior");
            Assert(!BattleScope.IsSafe(spoofMajor, visible, out string sr1) && sr1 == "BattleScope.WildlifeSpoof",
                $"Major IsWildlife spoof must fail BattleScope.WildlifeSpoof, got: {sr1}");
            BattlefieldVisibility.Project(spoofMajor);
            Assert(spoofMajor.Military.ActiveBattles[0].DefenderIsWildlife == null &&
                   spoofMajor.Military.ActiveBattles[0].BattleUnits.TrueForAll(u => u.IsWildlife == null) &&
                   spoofMajor.Military.ActiveBattles[0].Report!.Units.TrueForAll(u => u.IsWildlife == null),
                "Project must clear spoofed IsWildlife on Major empire.");

            var spoofMinor = BuildWildlifeBattleView(foeEmpire: 5, foeTile: 2066, battleSightOnly: false, isWildlife: true, unitDef: "Unit_Archer");
            spoofMinor.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto { MinorEmpireIndex = 5 });
            Assert(!BattleScope.IsSafe(spoofMinor, visible, out string sr2) && sr2 == "BattleScope.WildlifeSpoof",
                $"KnownMinor IsWildlife spoof must fail BattleScope.WildlifeSpoof, got: {sr2}");
            BattlefieldVisibility.Project(spoofMinor);
            Assert(spoofMinor.Military.ActiveBattles[0].DefenderIsWildlife == null &&
                   spoofMinor.Military.ActiveBattles[0].Report!.Units.TrueForAll(u => u.IsWildlife == null),
                "Project must clear spoofed IsWildlife on KnownMinorFaction.");

            // 5. PublicBattleMarker pin must reject wildlife flags
            var pinView = BuildWildlifeBattleView(foeEmpire: 72, foeTile: 2066, battleSightOnly: false, isWildlife: null, unitDef: "Unit_Mammoth");
            var pin = new BattleCompleteState
            {
                BattleGuid = 0UL, ViewerBattleSlot = 0, BattleState = "ContenderRound", ArenaSize = -1,
                BattleTileIndex = 1990, BattleColumn = 90, BattleRow = 19, DefenderIsWildlife = true
            };
            pinView.Military.ActiveBattles = new List<BattleCompleteState> { pin };
            Assert(!PublicBattleMarker.IsCurrent(pinView, pin), "PublicBattleMarker must reject DefenderIsWildlife.");

            // 6. Static check: zero global LesserEmpireIndex on TurnMetaAndVictoryState, tagged from Sandbox.LesserEmpire
            string root = FindRepoRoot();
            string contracts = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Contracts/EmpireCompleteHumanView.cs"), Encoding.UTF8);
            string sandbox = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SandboxAccess.LesserEmpire.cs"), Encoding.UTF8);
            Assert(!contracts.Contains("LesserEmpireIndex", StringComparison.Ordinal) &&
                   sandbox.Contains("AccessTools.Field(SandboxType, \"LesserEmpire\")", StringComparison.Ordinal),
                "Must not expose global LesserEmpireIndex; must tag strictly from Sandbox.LesserEmpire.");
        });
    }

    private static EmpireCompleteHumanView BuildWildlifeBattleView(
        int foeEmpire, int foeTile, bool battleSightOnly, bool? isWildlife, string unitDef)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, GameId = "sr20-wl", LoadId = "current", BridgeVersion = ArenaRelease.Current,
                Turn = 4, SandboxFrame = 300, WorldWidth = 100, WorldHeight = 50,
                NumberOfMajorEmpires = 4, FameLeaderboardEnabled = true
            }
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = false });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 5000;
        v.Map.ExploredTileCount = 3;
        v.Map.VisibleTileCount = 2;
        foreach (int tile in new[] { 1989, 1990, 2066 })
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile, Column = tile % 100, Row = tile / 100, TerritoryIndex = 0,
                TerrainType = "Plain", BattleUnitIndex = -1, MovementCost = null,
                BorderDistance = -1, CollectibleIndex = -1,
                VisibilityState = tile == 1989 ? "ExploredFogged" : "LiveVisible"
            });
        }
        var report = new BattleReportDto
        {
            Available = true, SimulationBattleState = "ContenderRound", RoundCount = 0,
            AttackerEmpireIndex = 2, DefenderEmpireIndex = foeEmpire, AttackerTileIndex = -1, DefenderTileIndex = -1,
            Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = 2 },
            Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = foeEmpire, LeaderIsWildlife = isWildlife }
        };
        report.Units.Add(new BattleReportUnitDto
        {
            EmpireIndex = 2, UnitGuid = 44UL, BattleUnitGuid = 88UL, TileIndex = 1990, Column = 90, Row = 19,
            BattleUnitState = "Deployed", IsVisibleToViewer = true, CanMove = true, CanAttack = true,
            DefinitionName = "Unit_Tribe",
            ViewerTurn = new BattleViewerUnitTurnDto { IsDeployedAndIdle = true, IsTurnFinished = false }
        });
        report.Units.Add(new BattleReportUnitDto
        {
            EmpireIndex = foeEmpire, IsWildlife = isWildlife, TileIndex = foeTile,
            Column = foeTile % 100, Row = foeTile / 100, BattleUnitState = "Deployed",
            IsVisibleToViewer = true, IsDead = false, IsUndeployed = false, DefinitionName = unitDef
        });
        var b = new BattleCompleteState
        {
            BattleGuid = 862UL, NativeBattleIndex = null, ViewerBattleSlot = 0, BattleState = "ContenderRound",
            IsAmbush = false, ArenaSize = 18, BattleTileIndex = 1990, BattleColumn = 90, BattleRow = 19,
            CurrentRound = 0, MaximumRoundCount = 3, AttackerEmpireIndex = 2, DefenderEmpireIndex = foeEmpire,
            DefenderIsWildlife = isWildlife, EmpirePlayingIndex = 2,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 2, PlayerControlEnabled = true, BattleState = "ContenderRound",
                ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true,
                ForceAIControl = false, CurrentTurn = 4,
                VisibleArenaTiles = new List<int> { 1990, 2066 },
                BattleSightOnly = battleSightOnly ? new List<int> { 1989 } : new List<int>()
            },
            Report = report
        };
        b.BattleUnits.Add(new BattleUnitDto
        {
            OwnBattleUnitGuid = 88UL, EmpireIndex = 2, State = "Deployed", TileIndex = 1990,
            Column = 90, Row = 19, IsVisibleToViewer = true, BattleSightOnly = false, DefinitionName = "Unit_Tribe"
        });
        b.BattleUnits.Add(new BattleUnitDto
        {
            EmpireIndex = foeEmpire, IsWildlife = isWildlife, State = "Deployed", TileIndex = foeTile,
            Column = foeTile % 100, Row = foeTile / 100, IsVisibleToViewer = true,
            BattleSightOnly = battleSightOnly, IsDead = false, DefinitionName = unitDef
        });
        v.Military.ActiveBattles.Add(b);
        return v;
    }

    private sealed record Fixture(
        string RunDir,
        PreparedBranch Branch,
        GameOverviewDto Overview,
        TurnBarrierStatusDto Barrier,
        ArenaMatchConfig Config,
        EmpireCompleteHumanView Seat0View,
        Func<string, string> ClaimLookup);

    private static Fixture BuildTacticalPauseFixture(string tempRoot, string suffix, bool allowTactical, bool mixedStrategic)
    {
        string prepId = Guid.NewGuid().ToString("N");
        var cfg = new ArenaMatchConfig
        {
            RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, PlayerRoundsPerTurn = 4,
            MaxTurns = 49, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2, MaxTacticalWakeUpWaves = 20,
            TacticalWakeUpRounds = 12, RequireModelDecisions = true, EnableTacticalBattles = true,
            RequireManualBattles = true, AllowTacticalContinuationAtLimit = allowTactical,
            DefaultModelProfile = new LlmEndpointProfile { BaseUrl = "http://unused.invalid", Model = "model-a", MaxOutputTokens = 4096 }
        };
        var ov = new GameOverviewDto
        {
            IsInGame = true, Turn = 40, SandboxFrame = 500, GameId = "sr20-game", LoadId = "sr20-load",
            PluginVersion = ArenaRelease.Current, CurrentSandboxState = "SandboxState_TurnMain",
            EndGameStatus = "NotEnded", NumberOfMajorEmpires = 2,
            Spectator = new() { AllAiAutoPlay = true },
            Session = new() { PreparationId = prepId, PreparationState = "Held", PreparationTurn = 40, PreparationStopTurn = 50 },
            MajorEmpires = new List<EmpireSummaryDto>
            {
                new() { EmpireIndex = 0, EmpireName = "Empire0", CurrentFactionName = "Mycenaeans", IsAlive = true, IsReady = false },
                new() { EmpireIndex = 1, EmpireName = "Empire1", CurrentFactionName = "Mycenaeans", IsAlive = true, IsReady = false }
            }
        };
        var barrier = new TurnBarrierStatusDto
        {
            BarrierEnabled = true, Turn = 40, SandboxFrame = 505, GameId = "sr20-game", LoadId = "sr20-load",
            Config = new TurnBarrierConfigDto
            {
                Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                AutoDelegateActiveBattlesOnEndTurn = false, EnableTacticalBattles = true,
                RequireManualBattles = true, LlmControlledEmpireIndices = new List<int> { 0, 1 }
            },
            ManualBattleWait = new ManualBattleWaitStatusDto { HookBound = true, Enabled = true },
            Empires = new List<TurnBarrierEmpireStateDto>
            {
                new() { EmpireIndex = 0, IsAlive = true, IsLlmControlled = true, IsEngineReady = false },
                new() { EmpireIndex = 1, IsAlive = true, IsLlmControlled = true, IsEngineReady = false }
            }
        };
        var v0 = BuildSeatView(0, 40, 500, includeBattle: true);
        var v1 = BuildSeatView(1, 40, 500, includeBattle: false);
        var rec = new MatchTelemetryRecorder(cfg, suffix);
        rec.UpdateGameMetadata(ov);
        rec.RecordPlayerOpening(ov, new Dictionary<int, EmpireCompleteHumanView> { [0] = v0, [1] = v1 }, barrier, cfg, prepId);
        rec.RecordEmpireHumanView(40, 0, v0);
        rec.RecordEmpireHumanView(40, 1, v1);

        string obsDir = Path.Combine(rec.RunDirectory, "scenario", "turns", "turn_0040");
        Directory.CreateDirectory(obsDir);
        File.WriteAllText(Path.Combine(obsDir, "observation.json"), JsonSerializer.Serialize(new
        {
            Mode = "PlayerOpening", PreparationId = prepId, LoadId = ov.LoadId, GameId = ov.GameId,
            ObservedDigest = "digest-sr20", OpeningDigest = "digest-sr20", SandboxFrame = 500, AllSeatsHeld = true
        }));
        File.WriteAllText(Path.Combine(rec.RunDirectory, "scenario_reference.json"), JsonSerializer.Serialize(new
        {
            Id = prepId, Turn = 40, StopTurn = 50, Fingerprint = "digest-sr20", FingerprintVersion = OpeningDecisions.Version,
            Verified = true, GameId = ov.GameId, LoadId = ov.LoadId, SandboxFrame = 500, Players = new[] { 0, 1 }, RequireManualBattles = true
        }));
        File.WriteAllText(Path.Combine(tempRoot, prepId + ".handoff"), JsonSerializer.Serialize(new ExperimentStop
        {
            Id = prepId, GameId = ov.GameId, LoadId = ov.LoadId, StartTurn = 40, StopTurn = 50, SeatCount = 2
        }));

        TrialReplies.TacticalContinuationReceipt? receipt = null;
        for (int r = 1; r <= 4; r++)
        {
            var batCmd = new GameActionCommandDto
            {
                ActionId = "bat-4", ActionType = "battle_tactical",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "8025", ["operation"] = "end_round" }
            };
            var moveCmd = new GameActionCommandDto
            {
                ActionId = "mv-4", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "100" }
            };
            var cmds = r < 4 ? new List<GameActionCommandDto>()
                : mixedStrategic ? new List<GameActionCommandDto> { moveCmd, batCmd }
                : new List<GameActionCommandDto> { batCmd };
            var auditCall = rec.RecordLlmCall(40, 1, r, 0, "Empire0", "Mycenaeans", 1, "sys", "user",
                new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, PromptTokens = 100, CompletionTokens = 20, FinishReason = "tool_calls", RequestedModel = "model-a", MaxOutputTokens = 4096 },
                new ParsedTurnDecision { ParseSucceeded = true, Commands = cmds },
                round: r, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
            if (r < 4)
            {
                rec.RecordToolCall(new ToolCallAuditLine
                {
                    Turn = 40, EmpireIndex = 0, Round = r, ProviderCallSequence = auditCall.CallSequence,
                    ToolCallId = $"c0-{r}", ToolName = "view_panel", Succeeded = true, IsEndTurnGate = false,
                    TimestampUtc = DateTimeOffset.UtcNow
                });
            }
            else
            {
                if (mixedStrategic)
                {
                    var mvLine = new ToolCallAuditLine
                    {
                        Turn = 40, EmpireIndex = 0, Round = 4, ProviderCallSequence = auditCall.CallSequence,
                        ToolCallId = "mv-4", ToolName = "move_army", Succeeded = true, VerifiedActions = 1,
                        TimestampUtc = DateTimeOffset.UtcNow
                    };
                    rec.CommitTool(mvLine, new[]
                    {
                        (moveCmd, new GameActionResultDto { ActionId = "mv-4", ActionType = "move_army", Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", OutcomeKind = OrderOutcomeKind.Applied })
                    }, 1, ActionAuditPhaseKind.Interactive);
                }
                var batLine = new ToolCallAuditLine
                {
                    Turn = 40, EmpireIndex = 0, Round = 4, ProviderCallSequence = auditCall.CallSequence,
                    ToolCallId = "bat-4", ToolName = "battle_command", Succeeded = true, VerifiedActions = 1,
                    TimestampUtc = DateTimeOffset.UtcNow
                };
                rec.CommitTool(batLine, new[]
                {
                    (batCmd, new GameActionResultDto
                    {
                        ActionId = "bat-4", ActionType = "battle_tactical", Succeeded = true,
                        OrderType = "OrderBattleEndRound", OrderResponse = "Valid",
                        PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                        OutcomeKind = OrderOutcomeKind.Applied
                    })
                }, 1, ActionAuditPhaseKind.Interactive);
                receipt = new TrialReplies.TacticalContinuationReceipt(
                    Schema: 1, GameId: ov.GameId, LoadId: ov.LoadId, Turn: 40, Seat: 0,
                    BattleGuid: 8025UL, SandboxFrame: 500, TotalRounds: 4,
                    CallSequence: auditCall.CallSequence, ToolCallId: "bat-4", ReceiptId: batLine.ReceiptId!,
                    ActionType: "battle_tactical", ActionId: "bat-4",
                    OrderResponse: "Valid", PostOrderResponse: "Valid", Outcome: OrderAudit.Applied,
                    MandatoryBlockerSignature: "ActiveBattle:8025");
            }
        }
        TrialReplies.SaveTacticalContinuation(rec.RunDirectory, v0.Meta, new EmpireTurnSessionResult
        {
            EmpireIndex = 0, TotalRounds = 4, PromptTokens = 400,
            ManualBattleAtLimit = true, TacticalContinuationAtLimit = true, TacticalReceipt = receipt
        });
        rec.RecordLlmCall(40, 1, 1, 1, "Empire1", "Mycenaeans", 1, "sys", "user",
            new LlmStreamCallResult { Attempts = 1, StreamRequested = false, FinalTransportStage = "HttpStatus", Succeeded = false, HttpStatusCode = 503, PromptTokens = 0, CompletionTokens = 0, ReasoningTokens = 0, SseChunkCount = 0, FinishReason = "", RequestedModel = "model-a", ReasoningEffort = cfg.DefaultModelProfile.ReasoningEffort, MaxOutputTokens = 4096 },
            new ParsedTurnDecision { ParseSucceeded = false }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
        rec.FinalizeRun("PausedProviderOutage", "Seat 1 provider 503");

        var branch = new PreparedBranch(new ScenarioPlan(), prepId, ov.GameId, ov.LoadId, 40, "digest-sr20");
        return new Fixture(rec.RunDirectory, branch, ov, barrier, cfg, v0, id => Path.Combine(tempRoot, id + ".handoff"));
    }

    private static EmpireCompleteHumanView BuildSeatView(int seat, int turn, int frame, bool includeBattle)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 2, GameId = "sr20-game", LoadId = "sr20-load",
                BridgeVersion = ArenaRelease.Current, SandboxFrame = frame, WorldWidth = 20, WorldHeight = 20,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = seat == 0, IsAlive = true, EmpireName = "Empire0", Rank = 1 },
                    new() { EmpireIndex = 1, IsSelf = seat == 1, IsAlive = true, EmpireName = "Empire1", Rank = 2 }
                }
            }
        };
        v.Map.HexTilesIncluded = true;
        if (includeBattle)
        {
            v.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto { Category = "ActiveBattle", ReferenceId = "8025" });
            v.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 8025UL, BattleState = "ContenderRound", CurrentRound = 1, MaximumRoundCount = 3,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, EmpirePlayingIndex = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, BattleState = "ContenderRound", ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker", OwnContenderVerified = true, RequireManualBattles = true,
                    PlayerControlEnabled = true, ForceAIControl = false, CurrentTurn = 40
                },
                Report = new BattleReportDto { Available = true, SimulationBattleState = "ContenderRound", RoundCount = 1 }
            });
        }
        return v;
    }

    private static void AssertThrowsInvalidData(Action act, string label)
    {
        try { act(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Expected InvalidDataException: " + label);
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

    private sealed class StatusQueueHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies;
        internal readonly List<string> Payloads = new();

        internal StatusQueueHandler(params Func<HttpResponseMessage>[] replies) =>
            _replies = new Queue<Func<HttpResponseMessage>>(replies);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Payloads.Add(request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(ct));
            return _replies.Dequeue()();
        }
    }

    private sealed class NoReadHttpContent : HttpContent
    {
        private readonly Action _onRead;
        internal NoReadHttpContent(Action onRead) => _onRead = onRead;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            _onRead();
            throw new InvalidOperationException("HTTP 499 body must not be read.");
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            _onRead();
            throw new InvalidOperationException("HTTP 499 body must not be read.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 10;
            return true;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
