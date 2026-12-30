using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-16 Gamma verification suite:
/// - CityAdminPreflights B9 multiplier note and BuyOutpostWithMoney (2097152) currency verification.
/// - CityReceipts exact buyer-only Money/Influence deltas for merge_city and buy_neighbour_territory (zero seller leak).
/// - DynamicActionSchemaPersonalizer.EnrichCongressAction clears stale op enum when ExpansionActive != true.
/// - manuals/02, 03, 04, 06 updated MR-15/MR-16 invariants and <= 807-char cap across manuals/00..06.
/// - docs/mr16_scenarios/*.json strict ScenarioPlan validation with unique SHA-256 and TimeoutSeconds vs mr08..mr15.
/// </summary>
public static class MR16PreflightsReceiptsManualsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR16-Gamma-1: CityAdminPreflights B9/BuyOutpostWithMoney check and CityReceipts buyer-only deltas", () =>
        {
            static EmpireCompleteHumanView BuildMergePreflightView(
                string? summaryCurrency,
                string? attachCurrency,
                bool canMergeNow = false,
                decimal cost = 450m)
            {
                var v = BuildBaseView(seat: 1, frame: 500);
                var src = new SettlementCompleteState
                {
                    SettlementGuid = 1002UL, Name = "Ur", Status = "City", MainTerritoryIndex = 11,
                    AttachedTerritoryIndices = new List<int> { 11 },
                    AbsorbableCities = new List<MergeCityOptionDto>
                    {
                        new()
                        {
                            TargetCityGuid = 1001UL, TargetCityName = "Babylon",
                            CanMergeNow = canMergeNow, FailureFlags = canMergeNow ? "None" : "NotEnoughInfluence",
                            Cost = (float)cost, CostExact = cost
                        }
                    }
                };
                if (summaryCurrency != null)
                {
                    src.SettlementActionSummaries.Add(new SettlementActionSummaryDto
                    {
                        OperationName = "merge_city", CurrencyType = summaryCurrency,
                        AvailabilityKnown = true, CanDoNow = canMergeNow
                    });
                }
                if (attachCurrency != null)
                {
                    src.AttachableTerritories.Add(new AttachableTerritoryDto
                    {
                        TerritoryIndex = 12, CampSettlementGuid = 1003UL, AttachCurrency = attachCurrency
                    });
                }
                var dst = new SettlementCompleteState
                {
                    SettlementGuid = 1001UL, Name = "Babylon", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 10, AttachedTerritoryIndices = new List<int> { 10 }
                };
                v.Settlements.Add(src);
                v.Settlements.Add(dst);
                return v;
            }

            static MatchRulesSnapshotDto BuildSpeedRules(decimal moneyMult, decimal infMult) => new()
            {
                GameSpeed = new GameSpeedRulesDto
                {
                    MoneyInstantCostMultiplier = moneyMult,
                    InfluenceInstantCostMultiplier = infMult
                }
            };

            var mergeParams = new Dictionary<string, string>
            {
                ["cityToMergeGuid"] = "1002",
                ["targetCityGuid"] = "1001"
            };
            var mergeCmd = new GameActionCommandDto { ActionId = "mr16-merge", ActionType = "merge_city", Parameters = mergeParams };

            // Influence + MoneyMult != InfluenceMult -> B9 note appended
            string? b9Err = SimulationOrderToolHandler.ValidateCityAdminOpPreflight(
                mergeCmd,
                BuildMergePreflightView("Influence", "Influence"),
                mergeParams,
                "merge_city",
                BuildSpeedRules(0.5m, 1.0m));
            Assert(b9Err != null &&
                   b9Err.Contains("[B9:", StringComparison.Ordinal) &&
                   b9Err.Contains("MoneyInstantCostMultiplier=0.5", StringComparison.Ordinal) &&
                   b9Err.Contains("InfluenceInstantCostMultiplier=1", StringComparison.Ordinal) &&
                   b9Err.Contains("BuyOutpostWithMoney=2097152", StringComparison.Ordinal) &&
                   b9Err.Contains("Cost=450 Influence", StringComparison.Ordinal),
                $"Expected B9 note on Influence merge_city when multipliers differ, got: {b9Err}");

            // Money currency (BuyOutpostWithMoney set) -> no B9 note
            string? moneyErr = SimulationOrderToolHandler.ValidateCityAdminOpPreflight(
                mergeCmd,
                BuildMergePreflightView("Money", "Money"),
                mergeParams,
                "merge_city",
                BuildSpeedRules(0.5m, 1.0m));
            Assert(moneyErr != null &&
                   moneyErr.Contains("Cost=450 Money", StringComparison.Ordinal) &&
                   !moneyErr.Contains("[B9:", StringComparison.Ordinal),
                $"Money merge_city must not emit Influence B9 note, got: {moneyErr}");

            // Equal multipliers or null rules -> no B9 note
            string? eqErr = SimulationOrderToolHandler.ValidateCityAdminOpPreflight(
                mergeCmd,
                BuildMergePreflightView("Influence", "Influence"),
                mergeParams,
                "merge_city",
                BuildSpeedRules(0.75m, 0.75m));
            Assert(eqErr != null && !eqErr.Contains("[B9:", StringComparison.Ordinal),
                $"Equal multipliers must not emit B9 note, got: {eqErr}");

            string? nullRulesErr = SimulationOrderToolHandler.ValidateCityAdminOpPreflight(
                mergeCmd,
                BuildMergePreflightView("Influence", "Influence"),
                mergeParams,
                "merge_city");
            Assert(nullRulesErr != null && !nullRulesErr.Contains("[B9:", StringComparison.Ordinal),
                $"Missing MatchRules must not fabricate B9 note, got: {nullRulesErr}");

            // Currency mismatch vs BuyOutpostWithMoney (2097152) fails closed even if CanMergeNow=true
            string? mismatchErr = SimulationOrderToolHandler.ValidateCityAdminOpPreflight(
                mergeCmd,
                BuildMergePreflightView("Influence", "Money", canMergeNow: true),
                mergeParams,
                "merge_city",
                BuildSpeedRules(0.5m, 1.0m));
            Assert(mismatchErr != null &&
                   mismatchErr.Contains("[MergeCurrencyMismatch]", StringComparison.Ordinal) &&
                   mismatchErr.Contains("BuyOutpostWithMoney (2097152)", StringComparison.Ordinal),
                $"Conflicting merge_city summary vs attach currency must fail closed, got: {mismatchErr}");

            // CityReceipts: merge_city buyer-only Influence & Money deltas
            static EmpireCompleteHumanView BuildMergeReceiptView(int frame, bool merged, decimal? money, decimal? inf)
            {
                var v = BuildBaseView(seat: 1, frame: frame);
                v.Economy.MoneyStock = money.HasValue ? (float)money.Value : null;
                v.Economy.MoneyStockExact = money;
                v.Economy.InfluenceStock = inf.HasValue ? (float)inf.Value : null;
                v.Economy.InfluenceStockExact = inf;
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1001UL, Name = "Babylon", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 10, AttachedTerritoryIndices = merged ? new List<int> { 10, 11 } : new List<int> { 10 }
                });
                if (!merged)
                {
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = 1002UL, Name = "Ur", Status = "City",
                        MainTerritoryIndex = 11, AttachedTerritoryIndices = new List<int> { 11 }
                    });
                }
                return v;
            }

            var mergeReceipt = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,
                mergeCmd,
                OkTicket("mr16-merge", "merge_city", "OrderMergeCityIntoCity"),
                BuildMergeReceiptView(500, false, 1000m, 800m),
                BuildMergeReceiptView(501, true, 1000m, 350.5m));
            Assert(mergeReceipt.Outcome == OrderOutcomeKind.Applied &&
                   mergeReceipt.Feedback.Contains("Money 1000->1000 (0)", StringComparison.Ordinal) &&
                   mergeReceipt.Feedback.Contains("Influence 800->350.5 (-449.5)", StringComparison.Ordinal),
                $"merge_city receipt must report exact buyer Money/Influence deltas, got: {mergeReceipt.Outcome} | {mergeReceipt.Feedback}");

            // Missing before balances must not fabricate 0
            var mergeUnknownBal = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,
                mergeCmd,
                OkTicket("mr16-merge", "merge_city", "OrderMergeCityIntoCity"),
                BuildMergeReceiptView(500, false, null, null),
                BuildMergeReceiptView(501, true, 500m, 200m));
            Assert(mergeUnknownBal.Outcome == OrderOutcomeKind.Applied &&
                   !mergeUnknownBal.Feedback.Contains("Own balance:", StringComparison.Ordinal),
                $"merge_city receipt must not fabricate missing balance deltas, got: {mergeUnknownBal.Feedback}");

            // CityReceipts: buy_neighbour_territory buyer-only Money debit (zero seller leak)
            static EmpireCompleteHumanView BuildBuyTerrReceiptView(int frame, bool bought, decimal? money)
            {
                var v = BuildBaseView(seat: 1, frame: frame);
                v.Economy.MoneyStock = money.HasValue ? (float)money.Value : null;
                v.Economy.MoneyStockExact = money;
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 2001UL, Name = "Memphis", Status = "City",
                    MainTerritoryIndex = 20, AttachedTerritoryIndices = bought ? new List<int> { 20, 21 } : new List<int> { 20 }
                });
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 21, Name = "Sinai", OwnerEmpireIndex = bought ? 1 : 2,
                    SettlementGuid = bought ? 2001UL : 0UL
                });
                return v;
            }

            var buyCmd = new GameActionCommandDto
            {
                ActionId = "mr16-buy", ActionType = "buy_neighbour_territory",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "2001", ["territoryIndex"] = "21" }
            };
            var buyReceipt = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,
                buyCmd,
                OkTicket("mr16-buy", "buy_neighbour_territory", "OrderBuyNeighbourTerritoryWithMoney"),
                BuildBuyTerrReceiptView(500, false, 1000m),
                BuildBuyTerrReceiptView(501, true, 725.5m));
            Assert(buyReceipt.Outcome == OrderOutcomeKind.Applied &&
                   buyReceipt.Feedback.Contains("Buyer Money 1000->725.5 (debit 274.5).", StringComparison.Ordinal) &&
                   !buyReceipt.Feedback.Contains("Seller", StringComparison.OrdinalIgnoreCase),
                $"buy_neighbour_territory receipt must record buyer Money debit only, got: {buyReceipt.Outcome} | {buyReceipt.Feedback}");

            var buyConcurrent = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1,
                buyCmd,
                OkTicket("mr16-buy", "buy_neighbour_territory", "OrderBuyNeighbourTerritoryWithMoney"),
                BuildBuyTerrReceiptView(500, false, 1000m),
                BuildBuyTerrReceiptView(501, true, 1020m));
            Assert(buyConcurrent.Outcome == OrderOutcomeKind.Applied &&
                   buyConcurrent.Feedback.Contains("Buyer Money 1000->1020 (delta +20, concurrent changes).", StringComparison.Ordinal),
                $"buy_neighbour_territory concurrent inflow must be labeled accurately, got: {buyConcurrent.Feedback}");

            string root = FindRepoRoot();
            string receiptsSource = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "CityReceipts.cs"),
                Encoding.UTF8);
            Assert(!receiptsSource.Contains("Diplomacy", StringComparison.Ordinal) &&
                   !receiptsSource.Contains("Seller", StringComparison.OrdinalIgnoreCase) &&
                   !receiptsSource.Contains("TerritoryBuyoutPayFactor", StringComparison.Ordinal),
                "CityReceipts.cs must never reference seller treasury or diplomatic payloads.");
        });

        run("MR16-Gamma-2: EnrichCongressAction clears stale op enum when ExpansionActive != true", () =>
        {
            static JsonObject CloneCongressParamsWithStaleEnum()
            {
                var node = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["congress_action"].OpenAiDefinition)!;
                var parameters = node["function"]!["parameters"]!.AsObject();
                parameters["properties"]!["op"]!["enum"] = new JsonArray("start_civic_vote", "vote_civic", "bribe_civic");
                return parameters;
            }

            foreach (bool? inactive in new bool?[] { false, null })
            {
                var view = BuildBaseView(seat: 0, frame: 200);
                view.Diplomacy.ExpansionActive = inactive;
                var congParams = CloneCongressParamsWithStaleEnum();
                DynamicActionSchemaPersonalizer.Enrich("congress_action", congParams, view);
                Assert(congParams["properties"]!["op"]!["enum"] == null,
                    $"ExpansionActive={inactive} must clear stale congress_action op enum.");
                string desc = congParams["properties"]!["op"]!["description"]?.GetValue<string>() ?? string.Empty;
                Assert(desc.Contains("DiplomacyExpansionActive != true", StringComparison.Ordinal),
                    $"ExpansionActive={inactive} must describe congress_action as unavailable, got: {desc}");
            }

            // Null Diplomacy object also clears stale op enum
            var nullDipView = BuildBaseView(seat: 0, frame: 201);
            nullDipView.Diplomacy = null!;
            var nullDipParams = CloneCongressParamsWithStaleEnum();
            DynamicActionSchemaPersonalizer.Enrich("congress_action", nullDipParams, nullDipView);
            Assert(nullDipParams["properties"]!["op"]!["enum"] == null,
                "Null Diplomacy must clear stale congress_action op enum.");

            // ExpansionActive == true populates live ops normally
            var activeView = BuildBaseView(seat: 0, frame: 202);
            activeView.Diplomacy.ExpansionActive = true;
            activeView.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true, ViewerEmpireIndex = 0, IsCivicVoteUnlocked = true,
                NextSessionLeaderEmpireIndex = 0, NextSessionTurnBegin = 5,
                Options = new List<CongressOptionDto>
                {
                    new() { ViewerEmpireIndex = 0, Action = "start_civic_vote", Definition = "Civics_Era2_Example", Flags = "None" }
                }
            };
            var activeParams = CloneCongressParamsWithStaleEnum();
            DynamicActionSchemaPersonalizer.Enrich("congress_action", activeParams, activeView);
            var activeEnum = activeParams["properties"]!["op"]!["enum"]!.AsArray()
                .Select(n => n?.GetValue<string>() ?? string.Empty).ToArray();
            Assert(activeEnum.SequenceEqual(new[] { "start_civic_vote" }, StringComparer.Ordinal),
                $"ExpansionActive=true must narrow congress_action op enum to live ops, got [{string.Join(", ", activeEnum)}].");
        });

        run("MR16-Gamma-3: manuals/02,03,04,06 MR-15/MR-16 invariants and <= 807-char cap across manuals/00..06", () =>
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
            string m03 = File.ReadAllText(Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"), Encoding.UTF8);
            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);

            foreach (string tok in new[]
                     {
                         "BuyOutpostWithMoney",
                         "2097152",
                         "B9",
                         "GetMergeCityIntoCityCost",
                         "MoneyInstantCostMultiplier",
                         "InfluenceInstantCostMultiplier",
                         "CannotDetachMainTerritory",
                         "4503599627370496",
                         "1<<52",
                         "CannotDetachConnectorTerritory",
                         "9007199254740992",
                         "1<<53",
                         "TerritoryHoldMainDistrict",
                         "8589934592",
                         "ActionNotReady",
                         "34359738368",
                         "UnknownEmpire",
                         "137438953472",
                         "ProhibitedByDiplomaticRelation",
                         "274877906944",
                         "TargetIsBeingRansacked",
                         "549755813888"
                     })
                Assert(m02.Contains(tok, StringComparison.Ordinal), $"manuals/02 missing '{tok}'.");

            foreach (string tok in new[]
                     {
                         "WillDeclareWar=true",
                         "DiplomaticAbilityCannotNuclearStrike",
                         "SquadronNuclearStrikeCursor.MessageModalWindow_AcceptDeclareWarAndPostOrder",
                         "out-of-range/unmet/`targetExists != true`"
                     })
                Assert(m03.Contains(tok, StringComparison.Ordinal), $"manuals/03 missing '{tok}'.");
            Assert(!m03.Contains("WillDeclareWar=false", StringComparison.Ordinal),
                "manuals/03 must no longer state stale WillDeclareWar=false wording.");

            foreach (string tok in new[]
                     {
                         "DLC6",
                         "Diplomacy.ExpansionActive == true",
                         "BoughtMyTerritory=10",
                         "TerritoryBuyoutPayFactor"
                     })
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing '{tok}'.");

            foreach (string tok in new[]
                     {
                         "MatchRulesSnapshotDto.DiplomacyExpansionActive",
                         "ConsulateFacts.Expansion()",
                         "Diplomacy.ExpansionActive"
                     })
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing '{tok}'.");
            Assert(!m06.Contains("has no separate `DiplomacyExpansionActive`", StringComparison.Ordinal),
                "manuals/06 must remove stale claim that MatchRulesSnapshotDto lacks DiplomacyExpansionActive.");

            string enums10k = Path.Combine(Directory.GetParent(root)!.FullName, "il_dumps", "10k_enums_flags.txt");
            if (File.Exists(enums10k))
            {
                string raw = File.ReadAllText(enums10k, Encoding.UTF8);
                foreach (string entry in new[]
                         {
                             "BuyOutpostWithMoney = 2097152",
                             "BoughtMyTerritory = 10",
                             "TerritoryHoldMainDistrict = 8589934592",
                             "ActionNotReady = 34359738368",
                             "UnknownEmpire = 137438953472",
                             "ProhibitedByDiplomaticRelation = 274877906944",
                             "TargetIsBeingRansacked = 549755813888",
                             "CannotDetachMainTerritory = 4503599627370496",
                             "CannotDetachConnectorTerritory = 9007199254740992"
                         })
                    Assert(raw.Contains(entry, StringComparison.Ordinal), $"10k_enums_flags.txt missing '{entry}'.");
            }
        });

        run("MR16-Gamma-4: docs/mr16_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr16Dir = Path.Combine(root, "docs", "mr16_scenarios");
            string[] expected =
            {
                "mr16_buy_neighbour_territory_cost_lock.json",
                "mr16_detach_territory_failure_flags.json",
                "mr16_merge_city_b9_quote_lock.json",
                "mr16_overbuild_and_change_capital.json"
            };
            Assert(Directory.Exists(mr16Dir), "docs/mr16_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr16Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr16_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr16Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr16_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-16.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios",
                         "mr12_scenarios", "mr13_scenarios", "mr14_scenarios", "mr15_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-16 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-16 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr16_merge_city_b9_quote_lock.json"], "auto-save 1819", t420Sha, 420, "mr16_merge_city_b9_quote_lock.json");
            AssertPin(plans["mr16_buy_neighbour_territory_cost_lock.json"], "auto-save 1819", t420Sha, 420, "mr16_buy_neighbour_territory_cost_lock.json");
            AssertPin(plans["mr16_detach_territory_failure_flags.json"], "auto-save 1829", t356Sha, 356, "mr16_detach_territory_failure_flags.json");
            AssertPin(plans["mr16_overbuild_and_change_capital.json"], "auto-save 1819", t420Sha, 420, "mr16_overbuild_and_change_capital.json");
        });
    }

    private static GameActionResultDto OkTicket(string actionId, string actionType, string orderType) => new()
    {
        ActionId = actionId, ActionType = actionType, OrderType = orderType,
        Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr16-gamma", LoadId = "mr16-load",
            BridgeVersion = "0.6.20", Turn = 356, SandboxFrame = frame,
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

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR16-Gamma assertion failed: " + message);
    }
}
