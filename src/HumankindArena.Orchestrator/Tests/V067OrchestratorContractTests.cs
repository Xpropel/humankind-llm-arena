using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.7 (deep-audit wave) Orchestrator/continuation regression suite (#263-#269). Covers the four
/// Orchestrator CRITICALs (O-C1 continuation convergence, O-C2 provable-only diplomacy preflight,
/// O-C3 amphibious/ranged battle preflight, O-C4 live wonder zero-site guard) plus the high-frequency
/// HIGHs (O-H1 message-role protocol, O-H2 valid-JSON/latest-reasoning compaction, O-H3 live-army FoW
/// precedence, O-H4 serialized refresh, O-H5 bounded enrichment cache, O-H6 wonder routing order,
/// O-H7 nonexistent tool/argument teaching removed, O-H8 index-K queue ordering). Behaviour assertions
/// drive the REAL internal helpers; source scans are comment-aware so documenting a bug never passes.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV067OrchestratorContractTests(Action<string, Action> Run)
    {
        Run("263. V067 O-C1: continuation compaction converges to <=80K without the 200-round idle spin (already-marked reasoning + oversized historical args), keeping the newest reasoning byte-identical", () =>
        {
            // Reproduce the v0.6.6 dead-loop shape: every historical reasoning block is already the non-empty
            // "[compacted]" marker (so the old fallback could never shorten it again), while every historical
            // tool-call ArgumentsJson is large. Only the O-C1 "largest un-elided ArgumentsJson" fallback can converge.
            var messages = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "SYSTEM RULES" },
                new() { Role = "user", Content = "ROUND-1 PROMPT " + new string('U', 500) }
            };
            string latestReasoning = "LATEST-THINKING-BLOCK-" + new string('R', 400);
            for (int i = 0; i < 120; i++)
            {
                messages.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = null,
                    ReasoningContent = "[compacted]",
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"call_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\",\"note\":\"" + new string('A', 2_900) + "\"}" }
                    }
                });
                messages.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"call_{i}",
                    Name = "view_panel",
                    Content = "ok"
                });
            }
            var newestAssistant = new LlmChatMessage
            {
                Role = "assistant",
                Content = null,
                ReasoningContent = latestReasoning,
                ToolCalls = new List<LlmToolCall> { new() { Id = "call_latest", Name = "end_turn", ArgumentsJson = "{\"summary\":\"wrap up\"}" } }
            };
            messages.Add(newestAssistant);
            messages.Add(new LlmChatMessage { Role = "tool", ToolCallId = "call_latest", Name = "end_turn", Content = "Turn ended." });

            // Byte-identical arguments snapshot (the valid-JSON/no-_elided invariant is checked after compaction).
            var originalArguments = new List<string>();
            foreach (var message in messages)
                if (message.ToolCalls != null)
                    foreach (var call in message.ToolCalls)
                        originalArguments.Add(call.ArgumentsJson);

            var stopwatch = Stopwatch.StartNew();
            var metrics = ContinuationPromptBudget.Apply(messages);
            stopwatch.Stop();

            Assert(metrics.RawChars > 200_000, $"fixture must be far above the continuation budget before compaction (raw={metrics.RawChars}).");
            Assert(metrics.Chars <= ContinuationPromptBudget.BudgetChars,
                $"O-C1: extreme continuation context must converge to <=80,000 chars (got {metrics.Chars}).");
            Assert(stopwatch.ElapsedMilliseconds < 20_000,
                $"O-C1: compaction must terminate promptly instead of spinning (took {stopwatch.ElapsedMilliseconds}ms).");
            Assert(string.Equals(newestAssistant.ReasoningContent, latestReasoning, StringComparison.Ordinal),
                "O-H2: the newest round's reasoning_content must stay byte-identical (never compacted).");
            Assert(messages.All(m => m.Role != "assistant" || m.ReasoningContent != null),
                "every assistant reasoning_content must remain non-null after compaction.");
            Assert(messages.Any(m => m.Role == "assistant" && m.ReasoningContent == "[compacted]"),
                "older reasoning blocks must carry the explicit \"[compacted]\" marker.");

            // O-H2 checks that historical arguments retain valid JSON and their original keys without an extra _elided field.
            int checkedArgs = 0;
            foreach (var message in messages)
            {
                if (message.ToolCalls == null) continue;
                foreach (var call in message.ToolCalls)
                {
                    Assert(!string.IsNullOrEmpty(call.ArgumentsJson), "every tool call must keep a non-empty ArgumentsJson.");
                    using var doc = JsonDocument.Parse(call.ArgumentsJson); // throws when invalid
                    Assert(doc.RootElement.ValueKind == JsonValueKind.Object,
                        "O-H2: compacted tool arguments must stay JSON objects (schema-invalid payloads break the next request).");
                    Assert(doc.RootElement.TryGetProperty("tab", out _) || doc.RootElement.TryGetProperty("summary", out _),
                        "O-H2: required argument keys must be preserved by the compaction.");
                    Assert(!call.ArgumentsJson.Contains("_elided", StringComparison.Ordinal),
                        "O-H2: tool arguments must never be replaced by the old JSON-Schema-invalid {\"_elided\":鈥 payload.");
                    checkedArgs++;
                }
            }
            Assert(checkedArgs == originalArguments.Count,
                $"all {originalArguments.Count} tool calls must survive compaction (got {checkedArgs}).");
            Assert(CountOccurrences(messages, "tool") == 121,
                "O-C1: compaction must not delete tool messages (tool-call pairing stays protocol-valid).");

            // A second pass on the already-converged list is a strict no-op.
            string newestBefore = newestAssistant.ReasoningContent ?? string.Empty;
            var secondMetrics = ContinuationPromptBudget.Apply(messages);
            Assert(secondMetrics.Chars == metrics.Chars && secondMetrics.RawChars == metrics.Chars,
                "a converged continuation context must be left untouched by a second budget pass.");
            Assert(string.Equals(newestAssistant.ReasoningContent, newestBefore, StringComparison.Ordinal),
                "the second budget pass must not touch the newest reasoning.");

            // Source contract: progress-guarded fallback, largest-payload targeting, no forever-marker reassignment.
            string budget = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            Batch2AssertContains(budget, "finalChars = TrimLargestContinuationPayloads(messages, finalChars, newestAssistantIndex, ref compacted);",
                "O-C1: the guaranteed-convergence fallback must exist");
            Batch2AssertContains(budget, "private const int MaxFallbackRounds = 200;", "O-C1: the fallback must keep its hard round cap");
            Batch2AssertContains(budget, "if (chars >= before)", "O-C1: every fallback iteration must strictly reduce the measured size");
            Batch2AssertContains(budget, "allowNewestReasoning = true;",
                "O-C1: the fallback must escalate to the last-resort target exactly once, then stop");
            Batch2AssertContains(budget, "if (!TrimOneLargestContinuationPayload(messages, newestAssistantIndex, allowNewestReasoning, ref compacted))",
                "O-C1: when no payload can shrink any further the loop must stop instead of spinning");
            Batch2AssertContains(budget, "m.ReasoningContent.Length > ReasoningMarker.Length",
                "O-C1: only reasoning longer than the marker may be shrunk again");
            Batch2AssertContains(budget, "!string.Equals(m.ReasoningContent, ReasoningMarker, StringComparison.Ordinal)",
                "O-C1: an already-marked reasoning block must never be re-assigned the same marker");
            Batch2AssertContains(budget, "ContinuationArgumentCompaction.TryCompressArgumentsJson(call.ArgumentsJson, out string compressed)",
                "O-C1: the largest un-elided ArgumentsJson must be the fallback target");
            Batch2AssertContains(budget, "TrimOneLargestContinuationPayload(messages, newestAssistantIndex, allowNewestReasoning, ref compacted)",
                "O-C1: the fallback must shrink exactly ONE largest payload per accepted iteration");
        });

        Run("264. Visible preview selection is independent of guessed diplomatic restrictions",()=>
        {
            foreach (int seat in Enumerable.Range(0,4))
            foreach (string state in new[]{"Alliance","Peace","War","Unknown","NonAggression"})
            {
                var v=FieldView(seat);var target=v.Military.VisibleForeignArmies.Single();
                var relation=V065MakeRelation(target.OwnerEmpireIndex,atWar:state=="War");
                relation.DiplomaticState=state;relation.ActiveAgreements=state=="NonAggression"?state:"";
                v.Diplomacy.MajorRelations=[relation];
                var own=v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
                var q=new BattlePreviewRequestDto{ArmyGuid=own.ArmyGuid,TargetArmyGuid=target.ArmyGuid};
                bool Blocked()=>InspectionAndMetaToolHandler.TryPreflightBattlePreview(v,own,q).IsBlocked;
                Assert(!Blocked(),$"Local relationship filter {state} replaced the game.");
                v.Military.VisibleForeignArmies.Clear();
                Assert(Blocked(),$"Unseen contact remained available during {state}.");
            }
        });

        Run("265. Cursor origin and visibility are independent of terrain, transport and estimated attack range",()=>
        {
            foreach (float range in new[]{0f,1f,2f,4f})
            foreach (bool land in new[]{true,false})
            foreach (bool embarked in new[]{true,false})
            {
                var v=FieldView();var own=v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
                own.AttackRange=range;own.IsOnWater=!land;
                v.Military.VisibleForeignArmies.Single().IsOnWater=embarked;
                var hex=v.Map.ExploredHexTiles[2];hex.IsWater=embarked;
                var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                    new(){{"targetX","2"},{"targetY","0"},{"maxTurns","21"},{"forcedPenultimateTile","1"}},v,own.ArmyGuid).Request!;
                bool Blocked()=>InspectionAndMetaToolHandler.TryPreflightBattlePreview(v,own,q).IsBlocked;
                Assert(!Blocked() && q.Approach?.MaxTurns==21 && q.Approach.ForcedPenultimateTile==1,
                    "A local water, movement-range or transport guess overrode a visible position.");
                hex.VisibilityState="ExploredFogged";Assert(Blocked(),"A terrain guess authorized a hidden target.");
            }
        });

        Run("266. V067 O-C4: zero known placement sites never override a valid claim or hide a native refusal", () =>
        {
            var validator = typeof(SimulationOrderToolHandler).GetMethod(
                "ValidateMilitaryAndSociety", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(validator != null, "O-C4: ValidateMilitaryAndSociety must exist (offline validator entry).");

            // (a) Zero valid sites still permit an independent claim.
            var view = Batch2BaseView(0);
            view.WondersAndProjects.ArtificialWonders.Clear();
            string wonderName = "Extension_ArtificialWonder_Era3_AngkorWat";
            view.WondersAndProjects.ArtificialWonders.Add(V065MakeWonder(wonderName, claimableNow: true, sitesKnown: true, siteCount: 0, cityCount: 0));
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 100f;
            view.Economy.InfluenceStock = 500f;
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["wonderName"] = wonderName };
            Assert(InvokeMilitaryValidator(validator!,view,parameters)==null,
                "A zero-site result was treated as a native claim failure.");
            view.WondersAndProjects.ArtificialWonders.Add(view.WondersAndProjects.ArtificialWonders.Single());
            Assert(InvokeMilitaryValidator(validator!,view,parameters)?.Contains("UnknownWonder")==true,
                "An ambiguous definition was allowed to select the first row.");
            view.WondersAndProjects.ArtificialWonders.RemoveAt(1);

            // (b) A locked wonder with unknown placement keeps the ordinary locked diagnostic.
            var lockedView = Batch2BaseView(0);
            lockedView.WondersAndProjects.ArtificialWonders.Clear();
            lockedView.WondersAndProjects.ArtificialWonders.Add(V065MakeWonder(wonderName, claimableNow: false));
            string? locked = InvokeMilitaryValidator(validator!, lockedView, parameters);
            Assert(locked != null && locked.Contains("WonderLocked", StringComparison.Ordinal),
                $"O-C4: a non-claimable wonder must keep the concrete locked diagnostic (got: {locked ?? "<null>"}).");
            Assert(locked == null || !locked.Contains("WonderNoValidPlacementSite", StringComparison.Ordinal),
                "a non-claimable wonder with UNKNOWN placement must not be mislabelled as 0-site.");

            // (c) A claimable wonder with a positive known site count passes the local gate (fail-open to the engine).
            var readyView = Batch2BaseView(0);
            readyView.WondersAndProjects.ArtificialWonders.Clear();
            readyView.WondersAndProjects.ArtificialWonders.Add(V065MakeWonder(wonderName, claimableNow: true, sitesKnown: true, siteCount: 4, cityCount: 2));
            string? ready = InvokeMilitaryValidator(validator!, readyView, parameters);
            Assert(ready == null, $"O-C4: a wonder with engine-valid placement sites must pass the local validator (got: {ready ?? "<null>"}).");

            // On current versions the claim and construction predicates are independent.
            view.Meta.BridgeVersion="0.6.17";
            Assert(InvokeMilitaryValidator(validator!,view,parameters)==null,
                "A known zero-site count superseded a valid native claim.");
            view.WondersAndProjects.ArtificialWonders[0].CanClaimNow=false;
            Assert(InvokeMilitaryValidator(validator!,view,parameters)?.Contains("WonderLocked")==true,
                "An actual claim failure was lost.");
        });

        Run("267. V067 O-H1/O-H2: the round-cap notice never creates consecutive user messages or breaks the tool_calls chain, and continuation compaction keeps the latest reasoning + schema-valid argument JSON", () =>
        {
            // (a) No-tool history: the notice is appended to the last user message, NOT a second user message.
            var plain = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "S" },
                new() { Role = "user", Content = "ROUND-1 PROMPT" }
            };
            EmpireTurnToolSession.InjectRoundCapNoticeIfNeeded(plain, round: 13, maxRounds: 14, isWakeUpSubPhase: false);
            Assert(plain.Count == 2, "O-H1: the round-cap notice must never add a standalone message.");
            Batch2AssertContains(plain[1].Content, "[RoundCapNotice:13/14]", "the round-cap tag must be appended to the last user message");
            Batch2AssertContains(plain[1].Content, "TURN INPUT NOTICE", "the 2-rounds-left notice text must be appended");
            Assert(!HasConsecutiveUserMessages(plain), "O-H1: [user, user] message sequences are illegal on OpenAI-compatible endpoints.");

            // (b) Idempotent: the same round is injected exactly once.
            EmpireTurnToolSession.InjectRoundCapNoticeIfNeeded(plain, round: 13, maxRounds: 14, isWakeUpSubPhase: false);
            Assert(CountOccurrences(plain[1].Content ?? string.Empty, "[RoundCapNotice:13/14]") == 1,
                "O-H1: the round-cap notice must be injected exactly once per round.");

            // (c) Live tool chain: the notice is appended to the most recent role="tool" result.
            var toolChain = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "S" },
                new() { Role = "user", Content = "ROUND-1 PROMPT" },
                new() { Role = "assistant", Content = null, ReasoningContent = "thinking", ToolCalls = new List<LlmToolCall> { new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" } } },
                new() { Role = "tool", ToolCallId = "c1", Name = "view_panel", Content = "TOOL RESULT BODY" }
            };
            EmpireTurnToolSession.InjectRoundCapNoticeIfNeeded(toolChain, round: 14, maxRounds: 14, isWakeUpSubPhase: false);
            Assert(toolChain.Count == 4, "O-H1: the tool chain must not grow (no inserted user message).");
            Assert(toolChain[3].Role == "tool", "O-H1: the notice must be appended to the last tool result (not inserted mid-chain).");
            Batch2AssertContains(toolChain[3].Content, "FINAL ROUND", "the last-round notice must reach the tool result");
            Batch2AssertContains(toolChain[3].Content, "TOOL RESULT BODY", "the original tool result body must be preserved");
            Assert(!HasConsecutiveUserMessages(toolChain), "O-H1: a tool_calls 鈫?tool chain must never contain two user messages.");

            // (d) Deterministic window: only the last two rounds carry a notice.
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(11, 14, false) == null, "no notice while more than two rounds remain");
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(12, 14, false) == null, "no notice three rounds before the cap");
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(13, 14, false) != null, "the 2-rounds-left notice must start at round 13/14");
            Assert(EmpireTurnToolSession.BuildRoundCapNoticeText(14, 14, false) != null, "the final-round notice must exist");

            // (e) O-H2 compaction: newest reasoning preserved, every argument JSON valid, no _elided key.
            var messages = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "S" },
                new() { Role = "user", Content = "U" }
            };
            for (int i = 0; i < 80; i++)
            {
                messages.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    ReasoningContent = new string('R', 1_500),
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"c{i}", Name = "map_hex", ArgumentsJson = "{\"x\":1,\"y\":2,\"note\":\"" + new string('N', 1_500) + "\"}" } }
                });
                messages.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"c{i}", Name = "map_hex", Content = new string('T', 1_500) });
            }
            var newest = new LlmChatMessage { Role = "assistant", ReasoningContent = "LATEST PASS-BACK", ToolCalls = new List<LlmToolCall> { new() { Id = "cx", Name = "end_turn", ArgumentsJson = "{\"summary\":\"done\"}" } } };
            messages.Add(newest);
            var metrics = ContinuationPromptBudget.Apply(messages);
            Assert(metrics.Chars <= ContinuationPromptBudget.BudgetChars, $"O-H2: oversized continuation must compact to <=80K (got {metrics.Chars}).");
            Assert(newest.ReasoningContent == "LATEST PASS-BACK", "O-H2: the newest reasoning_content must stay verbatim.");
            foreach (var message in messages)
            {
                if (message.ToolCalls == null) continue;
                foreach (var call in message.ToolCalls)
                {
                    using var doc = JsonDocument.Parse(call.ArgumentsJson);
                    Assert(doc.RootElement.TryGetProperty("note", out _) || doc.RootElement.TryGetProperty("summary", out _),
                        "O-H2: compacted argument objects must keep their engine-schema keys");
                    Assert(!call.ArgumentsJson.Contains("_elided", StringComparison.Ordinal),
                        "O-H2: schema-invalid {\"_elided\":鈥 argument payloads must never be produced.");
                }
            }
            Assert(messages.Any(m => m.Role == "assistant" && m.ReasoningContent == "[compacted]"),
                "older reasoning must be replaced by the explicit marker (never null).");
            Assert(messages.All(m => m.Role != "assistant" || m.ReasoningContent != null),
                "O-H2: assistant reasoning_content may never be nulled.");

            // (f) Source contract of the argument compactor (keys never truncated, non-JSON payloads untouched).
            string compactor = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.ArgumentCompaction.cs");
            Batch2AssertContains(compactor, "AppendJsonString(sb, prop.Name, 0);",
                "O-H2: object keys are semantic identities and must never be truncated");
            Batch2AssertContains(compactor, "catch (JsonException", "O-H2: malformed argument JSON must be left untouched (never guessed)");
            Batch2AssertNotContains(compactor, "_elided", "O-H2: the compactor must never emit an _elided key");
            string enricher = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs") +
                              "\n" + V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs");
            Batch2AssertContains(enricher, "ContinuationArgumentCompaction.TryCompressArgumentsJson",
                "O-H2: the continuation fallback must use the schema-safe argument compactor");
            Assert(!enricher.Contains("_elided", StringComparison.Ordinal),
                "O-H2: the old {\"_elided\":鈥 argument rewrite must be gone from the continuation budget");
        });

        Run("268. V067 O-H3/O-H4/O-H5: live VisibleForeignArmies win over a stale explored-hex frame, live refresh is serialized, and the wonder-enrichment cache is bounded/invalidated/failure-safe", () =>
        {
            // (a) O-H3: an army visible in the LIVE list but on an ExploredFogged preserved hex must not be blocked.
            var staleView = V065BattleView(0);
            V065AddForeignArmy(staleView, 7001UL, 1, 22, 15, atWar: true);
            int tile = 15 * 76 + 22;
            staleView.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tile, Column = 22, Row = 15, VisibilityState = "ExploredFogged" }
            };
            staleView.Diplomacy.MajorRelations.Add(V065MakeRelation(1, atWar: true));
            var staleResult = InspectionAndMetaToolHandler.TryPreflightBattlePreview(
                staleView, staleView.Military.OwnArmies[0], new BattlePreviewRequestDto { ArmyGuid = 501UL, TargetTileIndex = tile });
            Assert(!staleResult.IsBlocked,
                $"O-H3: a live visible foreign army must override a stale ExploredFogged hex frame (got blocked reason={staleResult.UnavailableReason}).");

            // (b) O-H3: PreserveExploredHexesIfOmitted keeps the explored frame when includeHexes=false refreshed it empty.
            var before = V065BattleView(0);
            before.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tile, Column = 22, Row = 15, VisibilityState = "Visible" }
            };
            var after = V065BattleView(0);
            after.Map.ExploredHexTiles = new List<HexTileCompleteState>();
            ToolSessionContext.PreserveExploredHexesIfOmitted(before, after);
            Assert(after.Map.ExploredHexTiles.Count == 1 && after.Map.ExploredHexTiles[0].TileIndex == tile,
                "O-H3: PreserveExploredHexesIfOmitted must restore the omitted explored-hex frame.");
            var nullTarget = V065BattleView(0);
            ToolSessionContext.PreserveExploredHexesIfOmitted(null!, nullTarget); // must never throw on background refresh threads
            Assert(nullTarget.Map != null, "O-H3: the preserve helper must tolerate a null source view.");

            // (c) O-H4: the refresh path is serialized by one gate around fetch + shared-state merge.
            string session = V065Code("src/HumankindArena.Orchestrator/Tools/ITurnToolHandler.cs");
            Batch2AssertContains(session, "private readonly SemaphoreSlim _refreshGate = new(1, 1);",
                "O-H4: a single refresh gate must serialize live refreshes");
            Batch2AssertContains(session, "await _refreshGate.WaitAsync(ct).ConfigureAwait(false);",
                "O-H4: RefreshViewAfterMutationAsync must acquire the refresh gate");
            Batch2AssertContains(session, "_refreshGate.Release();", "O-H4: the refresh gate must be released in finally");
            int waitAt = session.IndexOf("await _refreshGate.WaitAsync(ct).ConfigureAwait(false);", StringComparison.Ordinal);
            int preserveAt = session.IndexOf("PreserveExploredHexesIfOmitted(previous, after);", StringComparison.Ordinal);
            int queuedAt = session.IndexOf("SyncQueuedTilesFromView(after);", StringComparison.Ordinal);
            int releaseAt = session.IndexOf("_refreshGate.Release();", StringComparison.Ordinal);
            Assert(waitAt >= 0 && preserveAt > waitAt && queuedAt > preserveAt && releaseAt > queuedAt,
                "O-H4: the entire refresh (settle + fetch + shared-state merge) must be inside the gate.");
            Assert(session.Contains("finally", StringComparison.Ordinal) && releaseAt > session.IndexOf("finally", StringComparison.Ordinal),
                "O-H4: the refresh gate must be released from a finally block even when the refresh throws.");

            // (d) O-H5: bounded latency/concurrency alignment.
            Assert(WonderPlacementEnricher.MaxConcurrentPreviewRequests == 2,
                "O-H5: the fleet-wide in-flight wonder-preview cap must be 2 (4 empires cannot flood the main-thread queue).");
            Assert(WonderPlacementEnricher.PerCallTimeoutMs > 2_500,
                "O-H5: the client per-call timeout must be aligned ABOVE the Bridge 2500ms preview queue budget.");
            Assert(WonderPlacementEnricher.TotalBudgetMs > WonderPlacementEnricher.PerCallTimeoutMs,
                "O-H5: the whole-turn budget must exceed one per-call timeout.");
            string enricher = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs") +
                              "\n" + V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.Execution.cs");
            Batch2AssertContains(enricher, "private static readonly SemaphoreSlim PreviewConcurrencyGate =",
                "O-H5: a fleet-wide concurrency gate must guard the preview fan-out");
            Batch2AssertContains(enricher, "new(MaxConcurrentPreviewRequests, MaxConcurrentPreviewRequests);",
                "O-H5: the gate must be sized from the shared cap constant");

            // (e) O-H5: cache invalidation signature reacts to city foundation / territory change and failures are not cached.
            var signatureMethod = typeof(WonderPlacementEnricher).GetMethod(
                "BuildPlacementSignature", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(signatureMethod != null, "O-H5: BuildPlacementSignature must exist for cache invalidation.");
            var sigView = Batch2BaseView(0);
            string baseSig = (string)signatureMethod!.Invoke(null, new object?[] { sigView, 0 })!;
            Assert(baseSig.Length > 0, "O-H5: the placement signature must be non-empty.");
            string sameSig = (string)signatureMethod.Invoke(null, new object?[] { sigView, 0 })!;
            Assert(baseSig == sameSig, "O-H5: the same view must produce a stable placement signature (no spurious invalidation).");
            var foundedView = Batch2BaseView(0);
            foundedView.Settlements.Add(new SettlementCompleteState { SettlementGuid = 999UL, Name = "NewCity", Status = "City", MainTerritoryIndex = 7 });
            string foundedSig = (string)signatureMethod.Invoke(null, new object?[] { foundedView, 0 })!;
            Assert(baseSig != foundedSig, "O-H5: founding a city mid-turn must change the signature and invalidate the placement cache.");
            var territoryView = Batch2BaseView(0);
            territoryView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 11, OwnerEmpireIndex = 0 });
            string territorySig = (string)signatureMethod.Invoke(null, new object?[] { territoryView, 0 })!;
            Assert(baseSig != territorySig, "O-H5: claiming a territory mid-turn must change the signature and invalidate the placement cache.");

            Batch2AssertContains(enricher, "cache.ByDefinition[definitionName] = sites;",
                "O-H5: only genuine placement evidence may enter the per-turn cache");
            int knownBranchAt = enricher.IndexOf("if (sites.Known)", StringComparison.Ordinal);
            int cacheWriteAt = enricher.IndexOf("cache.ByDefinition[definitionName] = sites;", StringComparison.Ordinal);
            int failBranchAt = enricher.IndexOf("failed++;", StringComparison.Ordinal);
            Assert(knownBranchAt >= 0 && cacheWriteAt > knownBranchAt && failBranchAt > cacheWriteAt,
                "O-H5: the cache write must sit inside the success branch only (failures are retried next pass).");
            Assert(CountOccurrences(enricher, "cache.ByDefinition[definitionName] = sites;") == 1,
                "O-H5: there must be exactly one cache-write site (never cache a failed preview).");
            Batch2AssertContains(enricher, "if (++consecutiveFailures >= FailFastAfterConsecutiveFailures)",
                "O-H5: the fail-fast breaker must count failures without locking the whole turn");
            Batch2AssertContains(enricher, "existing.ByDefinition.Clear();",
                "O-H5: signature invalidation must clear the per-definition cache");
            Batch2AssertContains(enricher, "w.ValidPlacementSitesKnown = null;",
                "O-H5: invalidation must reset stale DTO flags so the new pass re-previews");
        });

        Run("269. V067 O-H6/O-H7/O-H8: claimed-wonder routing precedes stale participation matching, nonexistent tool/arg teaching is gone, and custom-index add never expands to hidden moves", () =>
        {
            // (a) O-H6. Shared funding and placement require different explicit selections.
            string queue = V065Code("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueHandler.cs");
            Batch2AssertContains(queue, "RequireOwnParticipation(view, city, name, item)", "O-H6: no project identity check");
            Batch2AssertContains(queue, "CheckPlacementState(view,city,wonder)", "O-H6: no wonder placement check");
            Batch2AssertNotContains(queue, "ResolveParticipationDefinitionName(", "O-H6: never synthesize participation names");

            // (b) O-H7: no product code or manual teaches a nonexistent `participate_shared_project(...)` TOOL
            //     (the real funding path is city_queue(op="shared")) and manual 06 uses the real argument names.
            var productRoots = new[] { "src/HumankindLLMBridge", "src/HumankindArena.Orchestrator", "src/HumankindArena.CliHost", "src/HumankindArena.Contracts" };
            var teachingViolations = new List<string>();
            foreach (string file in V065SourceFiles(productRoots, excludeTests: true))
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                if (code.Contains("participate_shared_project(", StringComparison.Ordinal))
                    teachingViolations.Add(Path.GetFileName(file));
            }
            Assert(teachingViolations.Count == 0,
                "O-H7: no product code may teach the nonexistent `participate_shared_project(...)` tool call. Violations: " +
                string.Join(", ", teachingViolations));
            string wonderPlacement = V065Code("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs");
            Batch2AssertContains(wonderPlacement, "op=\"shared\"", "O-H7: the claimed-wonder funding hint must use city_queue(op=\"shared\")");
            string failureEcho = V065Code("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.cs");
            Batch2AssertContains(failureEcho, "op=\"shared\"", "O-H7: the failure echo must route funding through city_queue(op=\"shared\")");

            string manual06 = File.ReadAllText(Path.Combine(V065RepoRoot, "manuals", "06_action_tools_and_protocol_reference.md"));
            Batch2AssertContains(manual06, "contextArmyId", "O-H7: manual 06 must teach the real contextArmyId parameter");
            Batch2AssertContains(manual06, "claim_wonder(wonder)", "O-H7: manual 06 must teach the real claim_wonder(wonder) parameter");
            Batch2AssertContains(manual06, "merge_city", "O-H7: manual 06 must teach city_admin(op=\"merge_city\")");
            Batch2AssertContains(manual06, "policy", "O-H7: manual 06 must teach city_admin(op=\"policy\")");
            var properties = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["inspect_definition"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties");
            foreach (var (key, type) in new[] { ("contextUnitId", "string"), ("page", "integer") })
            {
                Assert(properties.TryGetProperty(key, out var property) && property.GetProperty("type").GetString() == type,
                    $"O-H7: the manual must refer to a real {key} parameter with the correct type.");
                Batch2AssertContains(manual06, key + "?", "O-H7: manual 06 must teach optional " + key);
            }
            Batch2AssertNotContains(manual06, "\"unitInstance\"", "O-H7: the nonexistent unitInstance definition type must be gone from manual 06");
            Batch2AssertNotContains(manual06, "wonderName", "O-H7: the nonexistent claim_wonder(wonderName) parameter must be gone from manual 06");
            Batch2AssertNotContains(manual06, "absorb_city", "O-H7: the nonexistent city_admin(op=\"absorb_city\") must be gone from manual 06");
            Batch2AssertNotContains(manual06, "worker_policy", "O-H7: the nonexistent city_admin(op=\"worker_policy\") must be gone from manual 06");
            Batch2AssertNotContains(manual06, "participate_shared_project", "O-H7: manual 06 must never teach the nonexistent participate_shared_project tool");

            // (c) O-H8. The player must review fresh indices before a move.
            var v = ExplicitQueueView();
            var city = v.Settlements[0];
            city.ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=42,DefinitionName="Fund",TargetTileIndex=-1 });
            foreach (string index in new[] { "0", "1", "2" })
                RejectQueueInput(v,false,new() { ["op"]="add", ["cityId"]="791", ["index"]=index, ["item"]="Workshop" }, "InvalidQueueIndex");
            var cmd = EditableQueueToolHandler.MakeQueuePlan(v, "move",new()
                { ["op"]="move", ["cityId"]="791", ["from"]="1", ["to"]="0" },false).Orders.Single();
            Assert(cmd.ActionType=="reorder_construction" && cmd.Parameters["fromIndex"]=="1" && cmd.Parameters["toIndex"]=="0",
                "O-H8: explicit move must use the two requested indices exactly once.");
            var after = ExplicitQueueView(6);
            after.Settlements[0].ConstructionQueue[0].QueueIndex=1;
            after.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=0,ConstructionId=42,DefinitionName="Fund",TargetTileIndex=-1 });
            Assert(EditableQueueToolHandler.MatchesQueueEdit(v,after,[cmd],false),"O-H8: lost a real move.");
            after.Settlements[0].ConstructionQueue[1].ConstructionId=43;
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(v,after,[cmd],false),"O-H8: a different row became proof.");
        });
    }

    /// <summary>Invokes the private claim/military validator with a synthetic command payload (offline DTO only).</summary>
    private static string? InvokeMilitaryValidator(MethodInfo validator, EmpireCompleteHumanView view, Dictionary<string, string> parameters)
    {
        var command = new GameActionCommandDto
        {
            ActionId = "v067-validate",
            ActionType = "claim_wonder",
            Parameters = parameters
        };
        string act = parameters.TryGetValue("op", out string? op) && !string.IsNullOrWhiteSpace(op) ? op : "claim_wonder";
        object? result = validator.Invoke(null, new object?[] { command, view, parameters, act, Math.Max(1, view.Meta.WorldWidth) });
        return result as string;
    }

    private static bool HasConsecutiveUserMessages(List<LlmChatMessage> messages)
    {
        for (int i = 1; i < messages.Count; i++)
        {
            if (string.Equals(messages[i - 1]?.Role, "user", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(messages[i]?.Role, "user", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int CountOccurrences(List<LlmChatMessage> messages, string role) =>
        messages.Count(m => string.Equals(m?.Role, role, StringComparison.OrdinalIgnoreCase));

    private static string DescribeMoves(List<(int FromIndex, int ToIndex)>? moves) =>
        moves == null ? "<null>" : "[" + string.Join(", ", moves.Select(m => $"({m.FromIndex},{m.ToIndex})")) + "]";
}
