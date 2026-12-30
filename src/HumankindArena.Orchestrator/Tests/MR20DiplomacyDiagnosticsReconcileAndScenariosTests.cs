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
/// MR-20 Gamma verification suite:
/// - ActionFailureDiagnostics decodes all 6 raw-verified high-bit DiplomaticActionFailureFlags.
/// - TradeValidator.FormatB1BuyAllWarning is wired live into TradeValidator, TradeEvidence, and
///   SimulationOrderToolHandler.ExecuteAsync with zero Audit19 regression and vassal checks aligned to TradeSelection.cs.
/// - HumankindArena.Observer --audit-b1 (ReconcilePort) narrows B1 audit to exact OrderType/orderType/order_type field equality
///   and ignores prose/warning strings quoting OrderBuyAllTradeResourceAccesses.
/// - manuals/02 &amp; 04 MR-20 tokens, all manuals/00..06 &lt;= 807 chars, and 4 unique strict docs/mr20_scenarios/*.json specs.
/// </summary>
public static class MR20DiplomacyDiagnosticsReconcileAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR20-Gamma-1: ActionFailureDiagnostics decodes all 6 high-bit DiplomaticActionFailureFlags", () =>
        {
            var expectedFlags = new (ulong Bit, string Name)[]
            {
                (33554432UL, "BelowFormalWarMoralThreshold"),
                (1073741824UL, "BelowSurpriseWarMoralThreshold"),
                (34359738368UL, "UseFormalWarInstead"),
                (68719476736UL, "PendingInternationalCrisis"),
                (1099511627776UL, "WrongMoralForceOtherToSurrender"),
                (562949953421312UL, "InvalidGiftProposition")
            };

            ulong allMask = 0UL;
            foreach (var (bit, name) in expectedFlags)
            {
                Assert((bit & (bit - 1UL)) == 0UL, $"{name} must be a single bit ({bit}).");
                allMask |= bit;

                var single = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(bit);
                Assert(single.Count == 1 && single[0] == name,
                    $"Expected single flag {name} for {bit}, got [{string.Join(", ", single)}].");

                var view = BuildBaseView(seat: 0, frame: 100, turn: 50);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "mr20-dip-" + name,
                    ActionType = name == "InvalidGiftProposition" ? "configure_gift" : "diplomatic_action",
                    Parameters = new Dictionary<string, string>
                    {
                        ["otherEmpireIndex"] = "1",
                        ["action"] = "DeclareFormalWar"
                    }
                };
                var res = new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    EngineFailureFlags = new List<string> { bit.ToString() }
                };
                string diag = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, res);
                Assert(diag.Contains("[DiplomaticFlags:", StringComparison.Ordinal) &&
                       diag.Contains($"{name}({bit}):", StringComparison.Ordinal),
                    $"AppendEngineDiagnostics must decode {name} ({bit}), got: {diag}");
            }

            var combined = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(allMask);
            Assert(combined.Count == 6 &&
                   expectedFlags.All(f => combined.Contains(f.Name, StringComparer.Ordinal)),
                $"Combined bitmask must decode all 6 flags, got [{string.Join(", ", combined)}].");

            Assert(SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(0UL).Count == 0,
                "Zero mask must decode no high-bit flags.");

            // Snapshot AvailableActions numeric bitmask + rawMsg prefixed mask + prose safety check.
            var viewSnap = BuildBaseView(seat: 0, frame: 101, turn: 50);
            viewSnap.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 1,
                    OtherIsAlive = true,
                    DiplomaticState = "Peace",
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new()
                        {
                            Action = "DeclareSurpriseWar",
                            IsAvailable = false,
                            CanAfford = true,
                            FailureFlags = (34359738368UL | 1073741824UL).ToString()
                        }
                    }
                }
            };
            var snapCmd = new GameActionCommandDto
            {
                ActionId = "mr20-dip-snap",
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "1",
                    ["action"] = "DeclareSurpriseWar"
                }
            };
            string snapDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(snapCmd, "ERROR [Rejected]", viewSnap);
            Assert(snapDiag.Contains("UseFormalWarInstead(34359738368):", StringComparison.Ordinal) &&
                   snapDiag.Contains("BelowSurpriseWarMoralThreshold(1073741824):", StringComparison.Ordinal),
                $"Snapshot AvailableActions mask must decode both war flags, got: {snapDiag}");

            string prefixedDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                snapCmd,
                "ERROR [Rejected] DiplomaticActionFailureFlags:562949953421312",
                BuildBaseView(seat: 0, frame: 102, turn: 50));
            Assert(prefixedDiag.Contains("InvalidGiftProposition(562949953421312):", StringComparison.Ordinal),
                $"Prefixed FailureFlags in rawMsg must decode InvalidGiftProposition, got: {prefixedDiag}");

            string proseNoHit = SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                snapCmd,
                BuildBaseView(seat: 0, frame: 103, turn: 50),
                "Reference id 33554432 ignored in unrelated prose");
            Assert(proseNoHit.Length == 0,
                $"Unrelated numeric value in prose must not trigger DiplomaticFlags echo, got: {proseNoHit}");
        });

        run("MR20-Gamma-2: FormatB1BuyAllWarning is wired live (no Audit19 regression) and aligns vassal checks", () =>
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

            // (a) Verify non-test live callers exist across TradeValidator, TradeEvidence, and SimulationOrderToolHandler.
            string root = FindRepoRoot();
            string simRoot = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation");
            var nonTestCallers = Directory.GetFiles(simRoot, "*.cs", SearchOption.AllDirectories)
                .Where(path =>
                {
                    string src = File.ReadAllText(path, Encoding.UTF8);
                    return src.Contains("FormatB1BuyAllWarning(", StringComparison.Ordinal) ||
                           src.Contains("FormatB1BuyAllWarningForCommand(", StringComparison.Ordinal);
                })
                .Select(path => Path.GetFileName(path)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(nonTestCallers.Contains("TradeValidator.cs", StringComparer.Ordinal) &&
                   nonTestCallers.Contains("TradeEvidence.cs", StringComparer.Ordinal) &&
                   nonTestCallers.Contains("SimulationOrderToolHandler.cs", StringComparer.Ordinal),
                $"Expected live FormatB1BuyAllWarning callers in TradeValidator, TradeEvidence, and SimulationOrderToolHandler; found: [{string.Join(", ", nonTestCallers)}]");

            // (b) Live 2-row Audit19 buyAllCategory order stays allowed and TradeEvidence emits B1 warning live.
            var before = BuildMarket(frame: 900, cash: 1300m, p0: 5, a0: 6, p1: 0, a1: 2, tot0: 51);
            var after = BuildMarket(frame: 901, cash: 184m, p0: 6, a0: 6, p1: 2, a1: 2, tot0: 52);
            after.Economy.Resources[1].TotalAccessCount = 148;
            after.Economy.Resources[1].TotalAccessCountExact = 148;
            var groupCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr20-b1-live", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["category"] = "Strategic" },
                before).Cmd;
            Assert(groupCmd != null && SimulationOrderToolHandler.ValidateAgainstLiveState(groupCmd!, before) == null,
                "Valid 2-row Audit19 buyAllCategory order must remain allowed.");

            string? cmdWarn = SimulationOrderToolHandler.FormatB1BuyAllWarningForCommand(groupCmd, before);
            Assert(cmdWarn != null && cmdWarn.Contains("WARNING [TradeB1BuyAllPayoutQuirk]", StringComparison.Ordinal),
                $"FormatB1BuyAllWarningForCommand must fire on 2-row buyAllCategory, got: {cmdWarn}");

            var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, groupCmd!, OkTicket("mr20-b1-live", "trade_resource", "OrderBuyAllTradeResourceAccesses"), before, after);
            Assert(res.Outcome == OrderOutcomeKind.Applied &&
                   res.Feedback.Contains("WARNING [TradeB1BuyAllPayoutQuirk]", StringComparison.Ordinal) &&
                   res.Feedback.Contains("DiplomaticParameter == 65", StringComparison.Ordinal),
                $"Live TradeEvidence receipt for 2-row buyAllCategory must emit B1 warning, got: {res.Outcome} | {res.Feedback}");

            // (c) Blocked 2-row basket appends B1 warning in ValidateAgainstLiveState.
            var blocked = BuildMarket(frame: 910, cash: 500m, p0: 5, a0: 6, p1: 0, a1: 2);
            var blockedCmd = new GameActionCommandDto
            {
                ActionId = "mr20-b1-blocked",
                ActionType = "trade_resource",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2",
                    ["buyAllCategory"] = "Strategic",
                    ["quote"] = TradeBinding.ReviewedOrder(
                        blocked.Diplomacy.MajorRelations.Single().ExternalTrade,
                        new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["buyAllCategory"] = "Strategic" },
                        blocked.Economy.MoneyStockExact)
                }
            };
            string? blockedErr = SimulationOrderToolHandler.ValidateAgainstLiveState(blockedCmd, blocked);
            Assert(blockedErr != null &&
                   blockedErr.Contains("ERROR [TradeOfferBlocked]", StringComparison.Ordinal) &&
                   blockedErr.Contains("WARNING [TradeB1BuyAllPayoutQuirk]", StringComparison.Ordinal),
                $"Blocked 2-row buyAllCategory validation must emit live B1 warning, got: {blockedErr}");

            // (d) Vassal alignment with TradeSelection.cs:79-105.
            var single = BuildMarket(frame: 920, cash: 1300m, p0: 5, a0: 6, p1: 2, a1: 2);
            var sRel = single.Diplomacy.MajorRelations.Single();
            var sLink = sRel.ExternalTrade;
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(single, sLink, "Strategic", 2) == null,
                "Single increased non-vassal offer must not warn.");

            sRel.DiplomaticState = "Vassal";
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(single, sLink, "Strategic", 2) == null,
                "Bare 'Vassal' token (not in TradeSelection.cs VassalToLiege/VassalToExternal) must not diverge.");

            sRel.DiplomaticState = "Peace";
            sRel.Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = 0, // Mismatched viewer seat (viewer is 1)
                PartnerEmpireIndex = 2,
                RelationState = "VassalToExternal",
                KnownPartnerLiege = 0
            };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(single, sLink, "Strategic", 2) == null,
                "Mismatched Conflict viewer seat must fail closed.");

            sRel.Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = 1,
                PartnerEmpireIndex = 2,
                EffectiveState = "VassalToExternal"
            };
            string? exactWarn = SimulationOrderToolHandler.FormatB1BuyAllWarning(single, sLink, "Strategic", null);
            Assert(exactWarn != null && exactWarn.Contains("vassal-linked seller", StringComparison.Ordinal),
                $"Exact Conflict EffectiveState=VassalToExternal with null otherEmpireIndex must warn, got: {exactWarn}");
        });

        run("MR20-Gamma-3: Observer --audit-b1 ignores B1 warning prose while flagging exact order-type equality", () =>
        {
            string root = FindRepoRoot();
            string proseOut = RunObserverAuditB1(root, new[]
            {
                "{\"Turn\":5,\"Seat\":0,\"warning\":\"Avoid OrderBuyAllTradeResourceAccesses due to B1\",\"message\":\"OrderBuyAllTradeResourceAccesses quotes DiplomaticParameter == 65\",\"notes\":[\"OrderBuyAllTradeResourceAccesses\"],\"OrderType\":\"OrderBuyAllTradeResourceAccesses (warning only)\",\"events\":[\"OrderBuyAllTradeResourceAccesses\"]}",
                "{\"Turn\":6,\"Seat\":1,\"orderType\":\"OrderSetTradeResourceAccessCount\"}"
            });
            string exactOut = RunObserverAuditB1(root, new[]
            {
                "{\"Turn\":10,\"Seat\":1,\"OrderType\":\"OrderBuyAllTradeResourceAccesses\",\"order_type\":\"OrderBuyAllTradeResourceAccesses\"}",
                "{\"Turn\":11,\"Seat\":2,\"events\":[{\"orderType\":\"  OrderBuyAllTradeResourceAccesses  \"}]}",
                "{\"Turn\":12,\"Seat\":3,\"nested\":[{\"order_type\":\"OrderBuyAllTradeResourceAccesses\"}],\"warning\":\"ignore OrderBuyAllTradeResourceAccesses\"}"
            });

            using var proseDoc = JsonDocument.Parse(proseOut);
            using var exactDoc = JsonDocument.Parse(exactOut);
            var prose = proseDoc.RootElement;
            var exact = exactDoc.RootElement;

            Assert(prose.GetProperty("b1_buy_all_trade_count").GetInt32() == 0 &&
                   prose.GetProperty("warnings").GetArrayLength() == 0,
                $"Prose/warning strings quoting OrderBuyAllTradeResourceAccesses must yield 0 hits, got: {proseOut}");
            Assert(exact.GetProperty("b1_buy_all_trade_count").GetInt32() == 3 &&
                   exact.GetProperty("warnings").GetArrayLength() == 3,
                $"Expected exactly 3 exact order-type B1 hits (deduped per dict, ignoring warning prose), got: {exactOut}");
        });

        run("MR20-Gamma-4: manuals/02 & 04 tokens, <= 807-char cap across 00..06, and 4 unique docs/mr20_scenarios", () =>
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
                         "CurrentRulesPanel.cs:505-512",
                         "PollutionDefinition_Disabled",
                         "PollutionDefinition_Fast",
                         "IsAtmospherePollutionActive",
                         "Buy=None"
                     })
                Assert(m02.Contains(tok, StringComparison.Ordinal), $"manuals/02 missing '{tok}'.");

            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "BelowFormalWarMoralThreshold=33554432",
                         "BelowSurpriseWarMoralThreshold=1073741824",
                         "UseFormalWarInstead=34359738368",
                         "PendingInternationalCrisis=68719476736",
                         "WrongMoralForceOtherToSurrender=1099511627776",
                         "InvalidGiftProposition=562949953421312",
                         "FirstMeet=35",
                         "Force*=36,39..46",
                         "ProposeConsulatAgreement=49",
                         "consulate_action"
                     })
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing '{tok}'.");

            string mr20Dir = Path.Combine(root, "docs", "mr20_scenarios");
            string[] expected =
            {
                "mr20_gift_draft_and_refuse_wakeup.json",
                "mr20_grievance_demand_and_batch_renounce.json",
                "mr20_introduce_yourself_and_peace.json",
                "mr20_treaty_ladder_strategic_trade.json"
            };
            Assert(Directory.Exists(mr20Dir), "docs/mr20_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr20Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr20_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr20Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr20_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-20.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-20 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-20 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr20_introduce_yourself_and_peace.json"], "auto-save 1829", t356Sha, 356, "mr20_introduce_yourself_and_peace.json");
            AssertPin(plans["mr20_grievance_demand_and_batch_renounce.json"], "auto-save 1829", t356Sha, 356, "mr20_grievance_demand_and_batch_renounce.json");
            AssertPin(plans["mr20_treaty_ladder_strategic_trade.json"], "auto-save 1819", t420Sha, 420, "mr20_treaty_ladder_strategic_trade.json");
            AssertPin(plans["mr20_gift_draft_and_refuse_wakeup.json"], "auto-save 1819", t420Sha, 420, "mr20_gift_draft_and_refuse_wakeup.json");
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
            EmpireIndex = seat, GameId = "mr20-gamma", LoadId = "mr20-load",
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

        string tempFile = Path.Combine(Path.GetTempPath(), $"mr20_b1_{Guid.NewGuid():N}.jsonl");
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
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("MR20-Gamma assertion failed: Process.Start returned null for Observer.");
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(30000))
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                throw new InvalidOperationException("MR20-Gamma assertion failed: Observer --audit-b1 timed out after 30s.");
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
        if (!condition) throw new InvalidOperationException("MR20-Gamma assertion failed: " + message);
    }
}
