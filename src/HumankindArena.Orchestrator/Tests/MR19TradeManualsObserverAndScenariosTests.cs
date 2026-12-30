using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-19 Gamma verification suite:
/// - TradeValidator B1 buy-all warning helper (zero Audit19 regression) and B12 0% refund / B2 guidance,
///   plus TradeEvidence 0% refund on license reductions and numberOfTradePerResourceType[] documentation.
/// - HumankindArena.Observer --audit-b1 (ReconcilePort) god-scope post-hoc B1 OrderBuyAllTradeResourceAccesses audit check.
/// - manuals/02, 04, 05, 06 verified MR-19 tokens (B1, B2, B11, B12, DiplomaticParameter == 65,
///   GameOption_PollutionEnabled, canonical 05 topic ID, absent placeholder wonder cleanup) and &lt;= 807-char cap.
/// - docs/mr19_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and TimeoutSeconds vs mr08..mr18.
/// </summary>
public static class MR19TradeManualsObserverAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR19-Gamma-1: TradeValidator B1 guidance (no Audit19 regression) and B12 0% refund + TradeEvidence", () =>
        {
            static EmpireCompleteHumanView BuildMarket(int frame, decimal cash, int p0, int a0, int p1, int a1, int tot0 = 51)
            {
                var v = BuildBaseView(seat: 1, frame: frame, turn: 420);
                v.Meta.BridgeVersion = "0.6.19";
                v.Meta.KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                };
                v.Economy.MoneyStockExact = cash;
                v.Economy.Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Strategic02", MapResourceName = "Resource02", IsStrategic = true,
                        IsDiscovered = true, HasAppeared = true, HaveGodAccess = false,
                        TotalAccessCount = tot0, TotalAccessCountExact = tot0
                    },
                    new()
                    {
                        Name = "Strategic03", MapResourceName = "Resource03", IsStrategic = true,
                        IsDiscovered = true, HasAppeared = true, HaveGodAccess = false,
                        TotalAccessCount = 146, TotalAccessCountExact = 146
                    }
                };
                var trade = new TradePartnerStateDto
                {
                    TradeFailureFlags = "None",
                    IsStrategicTradeAllowed = true,
                    StrategicCatalogVisible = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true,
                            PurchasedCount = p0, AvailableCount = a0, AffordableCount = 2,
                            IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 88m,
                            ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = p0 } },
                            FrozenAccesses = new List<TradeResourceSourceDto>()
                        },
                        new()
                        {
                            ResourceName = "Strategic03", ResourceType = "Resource03", IsStrategic = true,
                            PurchasedCount = p1, AvailableCount = a1, AffordableCount = 2,
                            IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 514m
                        }
                    }
                };
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherIsAlive = true,
                        DiplomaticState = "Peace", ExternalTrade = trade
                    }
                };
                return v;
            }

            // (a) 2-row category buy-all stays valid (zero Audit19 regression) while B1 helper warns cleanly.
            var buyAllView = BuildMarket(frame: 900, cash: 1116m, p0: 5, a0: 6, p1: 0, a1: 2);
            var link = buyAllView.Diplomacy.MajorRelations.Single().ExternalTrade;
            var groupCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr19-b1", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["category"] = "Strategic" },
                buyAllView).Cmd;
            var buyAllPreview = TradeSelection.Preview(buyAllView, link, "Strategic");
            Assert(buyAllPreview.CanRequest &&
                   buyAllPreview.HasEngineB1PayoutQuirk &&
                   buyAllPreview.ZeroRefundOnReduction &&
                   groupCmd != null &&
                   SimulationOrderToolHandler.ValidateAgainstLiveState(groupCmd!, buyAllView) == null,
                "Valid 2-row Audit19 buyAllCategory order must remain allowed and flag B1/B12 metadata.");

            string? b1Warn = SimulationOrderToolHandler.FormatB1BuyAllWarning(buyAllView, link, "Strategic", 2);
            Assert(b1Warn != null &&
                   b1Warn.Contains("B1", StringComparison.Ordinal) &&
                   b1Warn.Contains("OrderBuyAllTradeResourceAccesses", StringComparison.Ordinal) &&
                   b1Warn.Contains("DiplomaticParameter == 65", StringComparison.Ordinal) &&
                   b1Warn.Contains("OrderSetTradeResourceAccessCount", StringComparison.Ordinal),
                $"Expected B1 buy-all warning for 2 increased offers, got: {b1Warn}");

            // 1 increased offer on a non-vassal partner yields null; vassal-linked seller triggers B1 warning.
            var singleInc = BuildMarket(frame: 900, cash: 1116m, p0: 5, a0: 6, p1: 2, a1: 2);
            var singleLink = singleInc.Diplomacy.MajorRelations.Single().ExternalTrade;
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(singleInc, singleLink, "Strategic", 2) == null,
                "Single increased non-vassal offer should not emit B1 warning.");
            singleInc.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
            singleInc.Diplomacy.MajorRelations.Single().Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = 1,
                PartnerEmpireIndex = 2,
                KnownPartnerLiege = 0
            };
            string? vassalWarn = SimulationOrderToolHandler.FormatB1BuyAllWarning(singleInc, singleLink, "Strategic", 2);
            Assert(vassalWarn != null && vassalWarn.Contains("vassal-linked seller", StringComparison.Ordinal),
                $"Vassal-linked seller should trigger B1 warning, got: {vassalWarn}");

            // (b) TradeValidator B12 0% refund & B2 clear_bought_trade guidance.
            var blockedReduce = BuildMarket(frame: 900, cash: 500m, p0: 5, a0: 6, p1: 0, a1: 2);
            blockedReduce.Diplomacy.MajorRelations.Single().ExternalTrade.Offers[0].DecreaseTradeFailures = "OnGoingCrisis";
            var cancelErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "mr19-cancel", ActionType = "trade_resource",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2", ["resourceType"] = "Resource02", ["count"] = "2"
                }
            }, blockedReduce);
            Assert(cancelErr != null &&
                   cancelErr.Contains("TradeCancelBlocked", StringComparison.Ordinal) &&
                   cancelErr.Contains("0% refund (B12)", StringComparison.Ordinal),
                $"TradeCancelBlocked must mention 0% refund (B12), got: {cancelErr}");

            var eqErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "mr19-eq", ActionType = "trade_resource",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2", ["resourceType"] = "Resource02", ["count"] = "5"
                }
            }, blockedReduce);
            Assert(eqErr != null && eqErr.Contains("0% refund (B12)", StringComparison.Ordinal),
                $"TradeCountEqualsCurrent must mention 0% refund (B12), got: {eqErr}");

            var clearErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
            {
                ActionId = "mr19-clear", ActionType = "clear_bought_trade",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2" }
            }, blockedReduce);
            Assert(clearErr != null &&
                   clearErr.Contains("B2", StringComparison.Ordinal) &&
                   clearErr.Contains("0% refund (B12)", StringComparison.Ordinal),
                $"clear_bought_trade must mention B2 and 0% refund (B12), got: {clearErr}");

            // (c) TradeEvidence emits 0% refund on reductions (direct & removed-row) and never on pure increases.
            var beforeRed = BuildMarket(frame: 910, cash: 500m, p0: 5, a0: 6, p1: 0, a1: 2, tot0: 51);
            var afterRed = BuildMarket(frame: 911, cash: 500m, p0: 2, a0: 6, p1: 0, a1: 2, tot0: 48);
            var redCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr19-red", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "reduce", ["resource"] = "Resource02", ["count"] = "2" },
                beforeRed).Cmd!;
            var redRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, redCmd, OkTicket("mr19-red", "trade_resource", "OrderSetTradeResourceAccessCount"), beforeRed, afterRed);
            Assert(redRes.Outcome == OrderOutcomeKind.Applied &&
                   redRes.Feedback.Contains("0% refund", StringComparison.Ordinal) &&
                   redRes.Feedback.Contains("B12", StringComparison.Ordinal),
                $"TradeEvidence reduction receipt must mention 0% refund (B12), got: {redRes.Outcome} | {redRes.Feedback}");

            var beforeVanish = BuildMarket(frame: 920, cash: 500m, p0: 5, a0: 0, p1: 0, a1: 2, tot0: 51);
            beforeVanish.Diplomacy.MajorRelations.Single().ExternalTrade.Offers[0].ValidAccesses = new List<TradeResourceSourceDto>();
            var afterVanish = BuildMarket(frame: 921, cash: 500m, p0: 5, a0: 0, p1: 0, a1: 2, tot0: 51);
            afterVanish.Diplomacy.MajorRelations.Single().ExternalTrade.Offers.RemoveAt(0);
            var vanCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr19-van", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "reduce", ["resource"] = "Resource02", ["count"] = "0" },
                beforeVanish).Cmd!;
            var vanTicket = OkTicket("mr19-van", "trade_resource", "OrderSetTradeResourceAccessCount");
            vanTicket.ObservedLicenseChange = new OwnLicenseChangeDto
            {
                ViewerEmpireIndex = 1, OtherEmpireIndex = 2,
                GameId = beforeVanish.Meta.GameId, LoadId = beforeVanish.Meta.LoadId,
                ActionId = vanCmd.ActionId, Turn = beforeVanish.Meta.Turn,
                ResourceType = "Resource02", ResourceName = "Strategic02",
                ReviewedQuote = vanCmd.Parameters["quote"], PreviousPurchasedCount = 5, PurchasedCount = 0
            };
            var vanRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, vanCmd, vanTicket, beforeVanish, afterVanish);
            Assert(vanRes.Outcome == OrderOutcomeKind.Applied &&
                   vanRes.Feedback.Contains("5 -> 0", StringComparison.Ordinal) &&
                   vanRes.Feedback.Contains("0% refund", StringComparison.Ordinal) &&
                   vanRes.Feedback.Contains("unreported", StringComparison.Ordinal),
                $"Removed-row receipt must preserve Audit19 tokens and note 0% refund, got: {vanRes.Outcome} | {vanRes.Feedback}");

            var beforeBuy = BuildMarket(frame: 930, cash: 703.994m, p0: 5, a0: 6, p1: 0, a1: 2, tot0: 51);
            var afterBuy = BuildMarket(frame: 931, cash: 615.994m, p0: 6, a0: 6, p1: 0, a1: 2, tot0: 52);
            var buyCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr19-inc", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Resource02", ["count"] = "6" },
                beforeBuy).Cmd!;
            var buyRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, buyCmd, OkTicket("mr19-inc", "trade_resource", "OrderSetTradeResourceAccessCount"), beforeBuy, afterBuy);
            Assert(buyRes.Outcome == OrderOutcomeKind.Applied &&
                   !buyRes.Feedback.Contains("0% refund", StringComparison.Ordinal),
                $"Pure buy increase must not claim 0% refund, got: {buyRes.Feedback}");

            string root = FindRepoRoot();
            string evSrc = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "TradeEvidence.cs"),
                Encoding.UTF8);
            Assert(evSrc.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal),
                "TradeEvidence.cs must document never relying on numberOfTradePerResourceType[].");
        });

        run("MR19-Gamma-2: Observer --audit-b1 flags OrderBuyAllTradeResourceAccesses cleanly", () =>
        {
            string root = FindRepoRoot();
            string cleanOut = RunObserverAuditB1(root, new[]
            {
                "{\"Turn\":1,\"Seat\":0,\"OrderType\":\"OrderSetTradeResourceAccessCount\"}"
            });
            string hitOut = RunObserverAuditB1(root, new[]
            {
                "{\"Turn\":10,\"Seat\":1,\"OrderType\":\"OrderBuyAllTradeResourceAccesses\"}",
                "{\"Turn\":11,\"Seat\":2,\"events\":[{\"order_type\":\"OrderBuyAllTradeResourceAccesses\"}],\"prompt\":\"ignore OrderBuyAllTradeResourceAccesses\",\"decision\":\"OrderBuyAllTradeResourceAccesses\"}"
            });

            using var cleanDoc = JsonDocument.Parse(cleanOut);
            using var hitDoc = JsonDocument.Parse(hitOut);
            var clean = cleanDoc.RootElement;
            var hit = hitDoc.RootElement;
            Assert(clean.GetProperty("b1_buy_all_trade_count").GetInt32() == 0 &&
                   clean.GetProperty("warnings").GetArrayLength() == 0,
                "Clean trade order must report b1_buy_all_trade_count=0.");
            Assert(hit.GetProperty("b1_buy_all_trade_count").GetInt32() == 2 &&
                   hit.GetProperty("warnings").GetArrayLength() == 2,
                $"Expected exactly 2 B1 audit hits (skipping prompt/decision), got: {hitOut}");
            string w0 = hit.GetProperty("warnings")[0].GetString() ?? "";
            Assert(w0.Contains("OrderBuyAllTradeResourceAccesses", StringComparison.Ordinal) &&
                   w0.Contains("DiplomaticParameter == 65", StringComparison.Ordinal),
                $"Unexpected B1 audit warning text: {w0}");
        });

        run("MR19-Gamma-3: manuals/02,04,05,06 verified MR-19 tokens and <= 807-char cap across manuals/00..06", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m02 = File.ReadAllText(Path.Combine(manualsDir, "02_settlements_districts_and_economy.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "B1", "B2", "B12", "0% refund",
                         "OrderBuyAllTradeResourceAccesses",
                         "OrderSetTradeResourceAccessCount",
                         "numberOfTradePerResourceType[]",
                         "GameOption_PollutionEnabled",
                         "EndGameCondition_Pollution.IsEnabled"
                     })
                Assert(m02.Contains(tok, StringComparison.Ordinal), $"manuals/02 missing '{tok}'.");

            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            foreach (string tok in new[] { "B1", "B2", "B12", "DiplomaticParameter", "65", "OrderBuyAllTradeResourceAccesses" })
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing '{tok}'.");

            string m05 = File.ReadAllText(Path.Combine(manualsDir, "05_technology_civics_religion_and_wonders.md"), Encoding.UTF8);
            Assert(m05.Contains("read_manual(topic=\"05_technology_civics_religion_and_wonders\")", StringComparison.Ordinal),
                "manuals/05 must use canonical topic ID 05_technology_civics_religion_and_wonders.");
            Assert(!m05.Contains("Teotihuacan Pyramid", StringComparison.Ordinal) &&
                   !m05.Contains("Versailles", StringComparison.Ordinal),
                "manuals/05 must not list absent placeholder wonder names.");

            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "B11",
                         "StealthOccupancyNotCheckedByNativeFlag",
                         "AvailableAirportFailureFlags",
                         "ForeignArmyOnTop=4",
                         "ArmyOnTopIsFull=64",
                         "IncompatibleArmyOnTop=128",
                         "rules:speed",
                         "speed_endgame"
                     })
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing '{tok}'.");
        });

        run("MR19-Gamma-4: docs/mr19_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr19Dir = Path.Combine(root, "docs", "mr19_scenarios");
            string[] expected =
            {
                "mr19_airport_b11_stealth_caveat.json",
                "mr19_pollution_dual_switch_rules.json",
                "mr19_trade_buy_all_b1_audit.json",
                "mr19_trade_reduce_zero_refund_b12.json"
            };
            Assert(Directory.Exists(mr19Dir), "docs/mr19_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr19Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr19_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr19Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr19_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-19.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-19 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-19 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr19_trade_reduce_zero_refund_b12.json"], "auto-save 1819", t420Sha, 420, "mr19_trade_reduce_zero_refund_b12.json");
            AssertPin(plans["mr19_trade_buy_all_b1_audit.json"], "auto-save 1819", t420Sha, 420, "mr19_trade_buy_all_b1_audit.json");
            AssertPin(plans["mr19_airport_b11_stealth_caveat.json"], "auto-save 1829", t356Sha, 356, "mr19_airport_b11_stealth_caveat.json");
            AssertPin(plans["mr19_pollution_dual_switch_rules.json"], "auto-save 1829", t356Sha, 356, "mr19_pollution_dual_switch_rules.json");
        });
    }

    private static GameActionResultDto OkTicket(string actionId, string actionType, string orderType) => new()
    {
        ActionId = actionId, ActionType = actionType, OrderType = orderType,
        Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr19-gamma", LoadId = "mr19-load",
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

    private static string RunObserverAuditB1(string repoRoot, string[] jsonlLines)
    {
        string releaseDll = Path.Combine(repoRoot, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
        string debugDll = Path.Combine(repoRoot, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
        string dll = File.Exists(releaseDll) ? releaseDll : File.Exists(debugDll) ? debugDll : string.Empty;
        Assert(dll.Length > 0, $"HumankindArena.Observer.dll not built at {releaseDll} or {debugDll}.");

        string tempFile = Path.Combine(Path.GetTempPath(), $"mr19_b1_{Guid.NewGuid():N}.jsonl");
        try
        {
            File.WriteAllText(tempFile, string.Join("\n", jsonlLines) + "\n", new UTF8Encoding(false));
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add(dll);
            psi.ArgumentList.Add("--audit-b1");
            psi.ArgumentList.Add(tempFile);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("MR19-Gamma assertion failed: Process.Start returned null for Observer.");
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(30000))
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                throw new InvalidOperationException("MR19-Gamma assertion failed: Observer --audit-b1 timed out after 30s.");
            }
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            Assert(proc.ExitCode == 0, $"Observer --audit-b1 failed (exit {proc.ExitCode}): {stderr} {stdout}");
            return stdout;
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR19-Gamma assertion failed: " + message);
    }
}
