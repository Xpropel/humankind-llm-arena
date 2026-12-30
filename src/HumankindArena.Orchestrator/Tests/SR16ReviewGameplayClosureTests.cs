using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-16 Step 16.1b closure suite covering IndependentReview-SR15-20261221 findings:
/// - C01 [P0]: OpenAiStreamingClient records final-attempt pre-connect failure + FinalTransportStage;
///   TrialReplies.Recoverable / InspectPauseRecoverability reject ambiguous HTTP=0, wrong stream mode,
///   non-empty tool digests, and reported reply text while allowing dns_all / retryable HTTP / timeout.
/// - C05 [P1]: EngagementEvidence enforces ActionId/GameId/LoadId/Turn bindings and confirms
///   FoW-protected candidate ally 3rd-party reinforcement via unique MercenaryInfos + VisibleForeignArmies + slot.
/// - C06 [P1]: FormatRichDepositRow / DepositLine never present captured-city Money/Population buyouts as
///   allowed, and SettlementAndEconomyValidator rejects blocked channels even when p contains "review".
/// - C12: LiveBattleCellPanel / LiveBattleChoices tag structured BattleCellUnavailable sub-reasons.
/// - C15: SR18-1 split into SR18-1a (disk) and SR18-1b (runtime).
/// </summary>
public static class SR16ReviewGameplayClosureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-RGC-1 (C01 P0): Final-attempt pre-connect recording, FinalTransportStage, and strict TrialReplies.Recoverable", () =>
        {
            var profile = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "offline", Model = "qwen4-max",
                MaxOutputTokens = 8192, ReasoningEffort = "max", Stream = false, MaxRetries = 3, RequestTimeoutSeconds = 60
            };
            var messages = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };

            LlmStreamCallResult RunMode(string mode)
            {
                var clock=new TestProviderDeadline();
                using var handler = new FakeTransportHandler(mode,clock);
                using var client = new OpenAiStreamingClient(handler,(_,_)=>Task.CompletedTask,clock.Start);
                return client.CompleteAsync(profile, messages, CancellationToken.None).GetAwaiter().GetResult();
            }

            LlmCallAuditRecord ToRow(LlmStreamCallResult r) => new()
            {
                Succeeded = r.Succeeded, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 10,
                HttpStatusCode = r.HttpStatusCode, ErrorMessage = r.ErrorMessage, Attempts = r.Attempts,
                PriorHttpStatuses = r.PriorHttpStatuses, PriorConnectionFailures = r.PriorConnectionFailures,
                PriorRetries=r.PriorRetries.Select(x=>x with {AttemptMs=x.Reason==RetryReason.TimeoutBeforeHeaders?60000:1}).ToArray(),TransportTraceVersion=1,
                // The fake clock fires the 60-second timer once for each attempt.
                TotalElapsedMs=(r.FinalTransportStage=="RequestTimeout"?60000d*r.Attempts:10)+r.PriorRetries.Sum(x=>x.PlannedDelayMs),
                FinalTransportStage = r.FinalTransportStage, StreamRequested = r.StreamRequested,
                SseChunkCount = r.SseChunkCount, PromptTokens = r.PromptTokens, CompletionTokens = r.CompletionTokens,
                ReasoningTokens = r.ReasoningTokens, CommandCount = r.ToolCalls.Count, ResponseChars = r.Content.Length,
                RequestedModel = r.RequestedModel, ReasoningEffort = r.ReasoningEffort, MaxOutputTokens = r.MaxOutputTokens,
                FinishReason = r.FinishReason
            };

            var dnsAll = RunMode("dns_all");
            Assert(!dnsAll.Succeeded && dnsAll.Attempts == 3 && dnsAll.FinalTransportStage == "PreConnect" &&
                   Enumerable.Range(1, 3).All(k => dnsAll.PriorConnectionFailures.ContainsKey(k)) &&
                   TrialReplies.Recoverable(ToRow(dnsAll), 55, profile),
                "dns_all must record all attempt keys 1..3, FinalTransportStage=PreConnect, and stay recoverable.");

            var dnsThenReset = RunMode("dns_then_reset");
            Assert(!dnsThenReset.Succeeded && dnsThenReset.Attempts == 3 && dnsThenReset.FinalTransportStage == "AmbiguousPostSend" &&
                   dnsThenReset.PriorConnectionFailures.GetValueOrDefault(1) == "NameResolutionError" &&
                   dnsThenReset.PriorConnectionFailures.GetValueOrDefault(2)?.StartsWith("PostSendTransportReset", StringComparison.Ordinal) == true &&
                   dnsThenReset.PriorConnectionFailures.GetValueOrDefault(3)?.StartsWith("PostSendTransportReset", StringComparison.Ordinal) == true &&
                   !TrialReplies.Recoverable(ToRow(dnsThenReset), 55, profile),
                "dns_then_reset must retry safely, record PostSendTransportReset, and stay unrecoverable with FinalTransportStage=AmbiguousPostSend.");

            var plainUnknown = RunMode("plain_unknown");
            Assert(!plainUnknown.Succeeded && plainUnknown.FinalTransportStage == "AmbiguousPostSend" &&
                   !TrialReplies.Recoverable(ToRow(plainUnknown), 55, profile),
                "plain_unknown HTTP=0 must stay unrecoverable.");

            var timeout = RunMode("timeout");
            Assert(!timeout.Succeeded && timeout.FinalTransportStage == "RequestTimeout" &&
                   TrialReplies.Recoverable(ToRow(timeout), 55, profile),
                "timeout must report FinalTransportStage=RequestTimeout and stay recoverable.");

            var http503 = RunMode("http503_all");
            Assert(!http503.Succeeded && http503.FinalTransportStage == "HttpStatus" &&
                   TrialReplies.Recoverable(ToRow(http503), 55, profile),
                "http503_all must stay recoverable.");

            var badStream = ToRow(http503); badStream.StreamRequested = true;
            var badDigest = ToRow(http503); badDigest.ReturnedToolDigests = new[] { new string('A', 64) };
            var badChars = ToRow(http503); badChars.ResponseChars = 23;
            Assert(!TrialReplies.InspectPauseRecoverability(badStream, 55, profile).Recoverable &&
                   !TrialReplies.InspectPauseRecoverability(badDigest, 55, profile).Recoverable &&
                   !TrialReplies.InspectPauseRecoverability(badChars, 55, profile).Recoverable,
                "wrong_stream_mode, nonempty_tool_digest, and reported_reply_text must be rejected.");
        });

        run("SR16-RGC-2 (C05 P1): EngagementEvidence enforces bindings and verifies FoW-protected ally 3rd-party loan", () =>
        {
            var verify = typeof(SimulationOrderToolHandler).GetMethod(
                "VerifySimulationStateDiffOutcome", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            Assert(verify != null, "Missing VerifySimulationStateDiffOutcome.");

            var (before, after, cmd, ticket) = BuildFowLoanPair(actionId: "join-1", sameLoad: true, isMerc: true, lender: 1, slotMatch: true);
            var ok = ((OrderOutcomeKind Status, string Feedback))verify!.Invoke(null, new object[] { 1, cmd, ticket, before, after })!;
            Assert(ok.Status == OrderOutcomeKind.Applied && ok.Feedback.Contains("3rd-party battle reinforcement", StringComparison.Ordinal),
                $"FoW-protected candidate ally loan must confirm Applied: {ok}");

            var (_, badMercAfter, badMercCmd, badMercTicket) = BuildFowLoanPair("join-1", true, false, 1, true);
            var noMerc = ((OrderOutcomeKind Status, string Feedback))verify.Invoke(null, new object[] { 1, badMercCmd, badMercTicket, before, badMercAfter })!;
            Assert(noMerc.Status == OrderOutcomeKind.PendingOrUnverified, $"IsMercenary=false must stay unverified: {noMerc}");

            var (_, badLoadAfter, badLoadCmd, badLoadTicket) = BuildFowLoanPair("join-1", false, true, 1, true);
            var badLoad = ((OrderOutcomeKind Status, string Feedback))verify.Invoke(null, new object[] { 1, badLoadCmd, badLoadTicket, before, badLoadAfter })!;
            Assert(badLoad.Status == OrderOutcomeKind.PendingOrUnverified, $"Mismatched LoadId must stay unverified: {badLoad}");

            var (_, badActAfter, badActCmd, badActTicket) = BuildFowLoanPair("join-other", true, true, 1, true);
            badActTicket.ActionId = "join-1";
            var badAct = ((OrderOutcomeKind Status, string Feedback))verify.Invoke(null, new object[] { 1, badActCmd, badActTicket, before, badActAfter })!;
            Assert(badAct.Status == OrderOutcomeKind.PendingOrUnverified, $"Mismatched ActionId must stay unverified: {badAct}");

            var (_, badSlotAfter, badSlotCmd, badSlotTicket) = BuildFowLoanPair("join-1", true, true, 1, false);
            var badSlot = ((OrderOutcomeKind Status, string Feedback))verify.Invoke(null, new object[] { 1, badSlotCmd, badSlotTicket, before, badSlotAfter })!;
            Assert(badSlot.Status == OrderOutcomeKind.PendingOrUnverified, $"Mismatched ViewerBattleSlot must stay unverified: {badSlot}");
        });

        run("SR16-RGC-3 (C06 P1): FormatRichDepositRow/DepositLine mask captured buyouts and validator blocks review bypass", () =>
        {
            var view = BuildCapturedDepositView();
            var city = view.Settlements[0];
            var opt = city.DepositDevelopmentOptions[0];

            var richMi = typeof(EnginePanelInspector).GetMethod("FormatRichDepositRow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            string rich = (string)richMi.Invoke(null, new object[] { city, opt, view })!;
            Assert(rich.Contains("LOCKED[CapturedCity", StringComparison.Ordinal) &&
                   rich.Contains("cityChannel=blocked[CapturedCity]", StringComparison.Ordinal) &&
                   !rich.Contains("Money(allowed=yes", StringComparison.Ordinal) &&
                   !rich.Contains("Population(allowed=yes", StringComparison.Ordinal),
                $"FormatRichDepositRow leaked executable captured Money/Pop buyout:\n{rich}");

            var depMi = typeof(ActionAvailabilityEvaluator).GetMethod("DepositLine", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            string brief = (string)depMi.Invoke(null, new object[] { city, opt, true, view })!;
            Assert(brief.Contains("Money=no(blocked[CapturedCity]", StringComparison.Ordinal) &&
                   brief.Contains("Population=no(blocked[CapturedCity]", StringComparison.Ordinal),
                $"DepositLine leaked executable captured Money/Pop buyout:\n{brief}");

            var valMi = typeof(SimulationOrderToolHandler).GetMethod("ValidateSettlementAndEconomy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            var cmd = new GameActionCommandDto
            {
                ActionId = "dep-rev", ActionType = "buyout_available_construction",
                Parameters = new()
                {
                    ["settlementGuid"] = "1820", ["constructibleName"] = "Extension_Base_Strategic02",
                    ["tileIndex"] = "1", ["currency"] = "Money",
                    ["review"] = OutpostPurchase.Review(2, 150, 1820UL, opt, "Money")
                }
            };
            string? err = (string?)valMi.Invoke(null, new object[] { cmd, view, cmd.Parameters, cmd.ActionType, view.Meta.WorldWidth });
            Assert(err != null && err.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal),
                $"Validator with review key must still return DirectBuyoutChannelBlocked, got: {err}");
        });

        run("SR16-RGC-4 (C12 + C15 + Hygiene): BattleCellUnavailable sub-reasons, SR18-1a/1b split, and LF/BOM/purity", () =>
        {
            string root = FindRepoRoot();
            string sr18 = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18PromptSchemaTests.cs"), Encoding.UTF8);
            Assert(sr18.Contains("SR18-1a:", StringComparison.Ordinal) && sr18.Contains("SR18-1b:", StringComparison.Ordinal),
                "SR18PromptSchemaTests must split disk credential-free vs runtime checks.");

            string lbc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "LiveBattleCellPanel.cs"), Encoding.UTF8);
            string choices = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "LiveBattleChoices.cs"), Encoding.UTF8);
            Assert(lbc.Contains("reason=wrong_phase", StringComparison.Ordinal) &&
                   lbc.Contains("reason=highlight_unconfirmed", StringComparison.Ordinal) &&
                   lbc.Contains("reason=no_usable_cursor", StringComparison.Ordinal) &&
                   choices.Contains("reason=wrong_phase", StringComparison.Ordinal) &&
                   choices.Contains("reason=no_usable_cursor", StringComparison.Ordinal),
                "BattleCellUnavailable must emit structured sub-reasons.");

            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR16ReviewGameplayClosureTests.cs"), 1000, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "EngagementEvidence.cs"), 980, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Validators", "SettlementAndEconomyValidator.cs"), 1000, expectCrlf: true);
        });
    }

    private sealed class FakeTransportHandler(string mode,TestProviderDeadline clock) : HttpMessageHandler
    {
        private int _n;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            _n++;
            if (mode == "dns_all" || (_n == 1 && mode.StartsWith("dns_then_", StringComparison.Ordinal)))
                throw new HttpRequestException(HttpRequestError.NameResolutionError);
            if (mode == "plain_unknown")
                throw new HttpRequestException("offline");
            if (mode == "dns_then_reset")
                throw new HttpRequestException(HttpRequestError.ConnectionError, "offline", new SocketException((int)SocketError.ConnectionReset));
            if (mode == "timeout")
                throw clock.Expire("offline");
            if (mode == "http503_all")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") });
            throw new InvalidOperationException("Unexpected mode: " + mode);
        }
    }

    private static (EmpireCompleteHumanView Before, EmpireCompleteHumanView After, GameActionCommandDto Cmd, GameActionResultDto Ticket)
        BuildFowLoanPair(string actionId, bool sameLoad, bool isMerc, int lender, bool slotMatch)
    {
        EmpireCompleteHumanView Make(int frame, string load) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1, GameId = "g148", LoadId = load, BridgeVersion = ArenaRelease.Current,
                Turn = 148, SandboxFrame = frame, IsAlive = true, WorldWidth = 20, WorldHeight = 20, NumberOfMajorEmpires = 4
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 400 },
            Military = new MilitaryCompleteState(),
            Economy = new EconomyAndResourcesState()
        };
        var before = Make(219, "l148");
        before.Military.OwnArmies.Add(new() { ArmyGuid = 3625UL, OwnerEmpireIndex = 1, TileIndex = 5, Column = 5, Row = 0, ViewerBattleSlot = -1 });
        before.Military.ActiveBattles.Add(new()
        {
            BattleGuid = 8085UL, BattleState = "Siege", IsFinished = false, ViewerBattleSlot = 7,
            AttackerEmpireIndex = 3, DefenderEmpireIndex = 2,
            ViewerTurn = new() { EmpireIndex = 1, ViewerRole = "ThirdParty", OwnContenderVerified = false }
        });

        var after = Make(224, sameLoad ? "l148" : "other");
        after.Economy.MercenaryInfos.Add(new()
        {
            ArmyGuid = 3625UL, BattleThirdPartyReinforcement = true, LenderEmpireIndex = lender, RenterEmpireIndex = 3, TurnWhenRentingStarted = 148
        });
        after.Military.VisibleForeignArmies.Add(new()
        {
            ArmyGuid = 3625UL, OwnerEmpireIndex = 3, IsMercenary = isMerc, ViewerBattleSlot = slotMatch ? 7 : 9, TileIndex = 5, Column = 5, Row = 0
        });
        after.Military.ActiveBattles.Add(new()
        {
            BattleGuid = 8085UL, BattleState = "Siege", IsFinished = false, ViewerBattleSlot = 7,
            AttackerEmpireIndex = -1, DefenderEmpireIndex = -1,
            ViewerTurn = new() { EmpireIndex = 1, ViewerRole = "Observer" }
        });
        var cmd = new GameActionCommandDto
        {
            ActionId = actionId, ActionType = "join_battle",
            Parameters = new() { ["armyGuid"] = "3625", ["battleGuid"] = "8085" }
        };
        var ticket = new GameActionResultDto { ActionId = "join-1", Succeeded = true, OrderType = "OrderJoinBattle", OrderResponse = "Valid", PostOrderResponse = "Valid" };
        return (before, after, cmd, ticket);
    }

    private static EmpireCompleteHumanView BuildCapturedDepositView()
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, GameId = "g150", LoadId = "l150", BridgeVersion = ArenaRelease.Current,
                Turn = 150, SandboxFrame = 577, IsAlive = true, WorldWidth = 40, WorldHeight = 40, NumberOfMajorEmpires = 4
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 1600,
                ExploredTerritories = new() { new() { TerritoryIndex = 3, OwnerEmpireIndex = 2, SettlementGuid = 1820UL } },
                ExploredHexTiles = new() { new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 500f, InfluenceStock = 500f },
            Military = new MilitaryCompleteState()
        };
        v.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1820UL, Name = "Sidon", Status = "City", CityFlags = "Captured",
            IsAbleToProduce = false, MainTerritoryIndex = 3, TileIndex = 0, Column = 0, Row = 0,
            AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Base_Strategic02", IsAvailable = true, IsPositionable = true,
                    BuyoutInputs = new CatalogBuyoutInputs
                    {
                        SettlementStatus = "City", Captured = true, DefinitionAllowsBuyout = true,
                        BuyoutWithMoney = true, DefinitionAllowsPopulation = true, BuyoutWithPopulation = true
                    }
                }
            },
            DepositDevelopmentOptions = new()
            {
                new()
                {
                    DepositIndex = 5, TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3,
                    ResourceName = "Copper", ExtractorDefinitionName = "Extension_Base_Strategic02",
                    AlreadyExtracted = false, IsAvailable = true, IsPlacementValid = true,
                    IsInSettlementCatalog = true, ExtractionUnlocked = true,
                    CatalogMatchCount = 1, SimulationCatalogMatchCount = 1,
                    CanBuyWithMoney = true, MoneyTotalExact = 81m, CanAffordMoney = true,
                    CanBuyWithPopulation = true, PopulationCost = 1f, CanAffordPopulation = true,
                    CanBuyWithInfluence = false, CanAffordInfluence = false
                }
            }
        });
        return v;
    }

    private static void CheckFile(string path, int maxLines, bool expectCrlf)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = text.Split("\r\n").Length - 1;
        int loneLf = text.Count(c => c == '\n') - crlf;
        if (expectCrlf) Assert(loneLf == 0, $"{Path.GetFileName(path)} must stay pure CRLF.");
        else Assert(crlf == 0, $"{Path.GetFileName(path)} must stay pure LF.");
        int lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lines <= maxLines, $"{Path.GetFileName(path)} has {lines} lines (cap {maxLines}).");
        string code = Regex.Replace(text, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/", m => m.Groups[1].Success ? "\"\"" : string.Empty);
        int d = 0;
        foreach (char c in code) { if (c == '{') d++; else if (c == '}') d--; }
        Assert(d == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") && !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict purity.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR16-ReviewGameplayClosure assertion failed: " + message);
    }
}
