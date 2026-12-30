using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-17 Gamma verification suite:
/// - SettlementAndEconomyValidator workplace delta &lt;= 0, job == toJob, and CityFlags.Captured (2) guard.
/// - SettlementDiffVerifier exact integer workplace headcount delta &amp; drift rejection.
/// - manuals/02 &amp; 06 MR-16 P2-2 / MR-17 tokens (verified against raw IL dumps) and &lt;= 807-char cap across manuals/00..06.
/// - docs/mr17_scenarios/*.json strict ScenarioPlan validation with unique SHA-256 and TimeoutSeconds vs mr08..mr16.
/// </summary>
public static class MR17ValidatorsManualsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR17-Gamma-1: SettlementAndEconomyValidator rejects delta<=0, job==toJob, and CityFlags&2 moves into Industry/Science", () =>
        {
            static EmpireCompleteHumanView BuildWorkplaceView(string cityFlags)
            {
                var v = BuildBaseView(seat: 2, frame: 700, turn: 356);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 3001UL,
                    Name = "Carthage",
                    Status = "City",
                    CityFlags = cityFlags,
                    Population = 12f,
                    PopulationLimit = 16f,
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 4f, MaxSlots = 5f },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 4f, MaxSlots = 5f },
                        new() { WorkplaceType = "Money", AssignedPopulation = 2f, MaxSlots = 4f },
                        new() { WorkplaceType = "Science", AssignedPopulation = 2f, MaxSlots = 4f }
                    }
                });
                return v;
            }

            static string? Check(EmpireCompleteHumanView v, string src, string dst, string delta) =>
                SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto
                {
                    ActionId = "mr17-wp-val",
                    ActionType = "adjust_workplace_population",
                    Parameters = new Dictionary<string, string>
                    {
                        ["settlementGuid"] = "3001",
                        ["workplace"] = src,
                        ["toWorkplace"] = dst,
                        ["delta"] = delta
                    }
                }, v);

            var normal = BuildWorkplaceView("None");
            Assert(Check(normal, "Food", "Industry", "0")?.Contains("ERROR [ZeroDelta]", StringComparison.Ordinal) == true,
                "delta=0 must be rejected with ZeroDelta.");
            Assert(Check(normal, "Food", "Industry", "-1")?.Contains("ERROR [InvalidDelta]", StringComparison.Ordinal) == true,
                "delta<0 must be rejected with InvalidDelta.");
            Assert(Check(normal, "Food", "Food", "1")?.Contains("ERROR [SameWorkplace]", StringComparison.Ordinal) == true,
                "job==toJob must be rejected with SameWorkplace.");
            Assert(Check(normal, "Food", "Industry", "1") == null,
                "Normal city move Food->Industry must be allowed.");

            foreach (string capturedFlag in new[] { "Captured", "Besieged, Captured", "2", "3" })
            {
                var captured = BuildWorkplaceView(capturedFlag);
                string? indErr = Check(captured, "Food", "Industry", "1");
                Assert(indErr != null &&
                       indErr.Contains("ERROR [CapturedCityWorkplaceBlocked]", StringComparison.Ordinal) &&
                       indErr.Contains("CityFlags.Captured", StringComparison.Ordinal) &&
                       indErr.Contains("CityFlags & 2", StringComparison.Ordinal),
                    $"CityFlags='{capturedFlag}' must block move into Industry, got: {indErr}");

                string? sciErr = Check(captured, "Food", "Science", "1");
                Assert(sciErr != null &&
                       sciErr.Contains("ERROR [CapturedCityWorkplaceBlocked]", StringComparison.Ordinal) &&
                       sciErr.Contains("Science", StringComparison.Ordinal),
                    $"CityFlags='{capturedFlag}' must block move into Science, got: {sciErr}");

                Assert(Check(captured, "Industry", "Food", "1") == null,
                    $"CityFlags='{capturedFlag}' must allow move into Food.");
                Assert(Check(captured, "Science", "Money", "1") == null,
                    $"CityFlags='{capturedFlag}' must allow move into Money.");
            }

            // Raw IL parity: ValidateOrderMoveWorkplacePopulation checks bit 2 (Captured), not bit 1 (Besieged).
            var besiegedOnly = BuildWorkplaceView("Besieged");
            Assert(Check(besiegedOnly, "Food", "Industry", "1") == null &&
                   Check(besiegedOnly, "Food", "Science", "1") == null,
                "CityFlags='Besieged' (bit 1 only, not bit 2 Captured) must not be falsely blocked.");
        });

        run("MR17-Gamma-2: SettlementDiffVerifier enforces exact workplace headcount delta and rejects drift/incomplete before", () =>
        {
            static EmpireCompleteHumanView BuildDiffView(
                int frame,
                float pop,
                float food, float ind, float money, float sci,
                float? sciMax = 6f,
                bool duplicateFood = false)
            {
                var v = BuildBaseView(seat: 1, frame: frame, turn: 420);
                var slots = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = food, MaxSlots = 5f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = ind, MaxSlots = 9f },
                    new() { WorkplaceType = "Money", AssignedPopulation = money, MaxSlots = 5f },
                    new() { WorkplaceType = "Science", AssignedPopulation = sci, MaxSlots = sciMax }
                };
                if (duplicateFood)
                    slots.Add(new WorkplaceSlotDto { WorkplaceType = "Food", AssignedPopulation = 0f, MaxSlots = 1f });
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 2238UL,
                    Name = "Bibracte",
                    Status = "City",
                    Population = pop,
                    PopulationLimit = 25f,
                    Workplaces = slots
                });
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "mr17-wp-diff",
                ActionType = "adjust_workplace_population",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "2238",
                    ["workplace"] = "Industry",
                    ["toWorkplace"] = "Money",
                    ["delta"] = "1"
                }
            };
            var ticket = OkTicket("mr17-wp-diff", "adjust_workplace_population", "OrderMoveWorkplacePopulation");

            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 15f, 4f, 5f, 4f, 2f));
            Assert(ok.Outcome == OrderOutcomeKind.Applied &&
                   ok.Feedback.Contains("Changes=[Industry: `6->5`, Money: `3->4`]", StringComparison.Ordinal),
                $"Exact headcount delta must certify Applied, got: {ok.Outcome} | {ok.Feedback}");

            var partial = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 15f, 4f, 6f, 4f, 2f));
            Assert(partial.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   partial.Feedback.Contains("expected `Industry` `-1` and `Money` `+1`", StringComparison.Ordinal),
                $"One-sided delta must fail closed, got: {partial.Outcome} | {partial.Feedback}");

            var wrongDest = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 15f, 4f, 5f, 5f, 2f));
            Assert(wrongDest.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   wrongDest.Feedback.Contains("`Money` `+2`", StringComparison.Ordinal),
                $"Over-incremented destination headcount must fail closed, got: {wrongDest.Outcome} | {wrongDest.Feedback}");

            var unexplainedDrift = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 15f, 4f, 5f, 4f, 3f));
            Assert(unexplainedDrift.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   unexplainedDrift.Feedback.Contains("TotalAssigned `15->16`", StringComparison.Ordinal),
                $"Unexplained assigned-headcount drift with unchanged Pop/Slots must fail closed, got: {unexplainedDrift.Outcome} | {unexplainedDrift.Feedback}");

            var missingBeforeMax = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f, sciMax: null),
                BuildDiffView(701, 15f, 4f, 5f, 4f, 2f));
            Assert(missingBeforeMax.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Incomplete before.Workplaces must fail closed, got: {missingBeforeMax.Outcome}");

            var dupAfter = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 15f, 4f, 5f, 4f, 2f, duplicateFood: true));
            Assert(dupAfter.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Duplicate workplace rows must fail closed, got: {dupAfter.Outcome}");

            var concurrentGrowth = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildDiffView(700, 15f, 4f, 6f, 3f, 2f),
                BuildDiffView(701, 16f, 5f, 5f, 4f, 2f));
            Assert(concurrentGrowth.Outcome == OrderOutcomeKind.Applied,
                $"Concurrent pop growth with exact src/dst deltas must still certify Applied, got: {concurrentGrowth.Outcome} | {concurrentGrowth.Feedback}");
        });

        run("MR17-Gamma-3: manuals/02 & 06 MR-16 P2-2 / MR-17 tokens, IL cross-check, and <= 807-char cap across manuals/00..06", () =>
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
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);

            foreach (string tok in new[]
                     {
                         "BoughtMyTerritory(10)",
                         "Ch.04 §2",
                         "OrderBuyNeighbourTerritoryWithMoney",
                         "BuyNeighbourSettlementWithMoney",
                         "BuyConstructionWithInfluence",
                         "536870912",
                         "OrderChangeWorkplacePopulation",
                         "OrderMoveWorkplacePopulation",
                         "CityFlags.Captured = 2",
                         "CityFlags.Besieged = 1",
                         "Stock < 0 && ConsecutiveTurnEnded == 0",
                         "Bankrupt",
                         "Illegitimacy",
                         "Ceiling",
                         "Max(1, Round(rounded))"
                     })
                Assert(m02.Contains(tok, StringComparison.Ordinal), $"manuals/02 missing '{tok}'.");

            foreach (string tok in new[]
                     {
                         "WillDeclareWar",
                         "manuals/03",
                         "QuotedCostMismatch",
                         "merge_city",
                         "buy_neighbour_territory"
                     })
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing '{tok}'.");

            string ilDir = Path.Combine(Directory.GetParent(root)!.FullName, "il_dumps");
            string doi10a = Path.Combine(ilDir, "10a_mr16_doi.il.txt");
            if (File.Exists(doi10a))
            {
                string raw = File.ReadAllText(doi10a, Encoding.UTF8);
                Assert(raw.Contains("OrderBuyNeighbourTerritoryWithMoney", StringComparison.Ordinal) &&
                       !raw.Contains("OrderBuyNeighbourSettlementWithMoney", StringComparison.Ordinal),
                    "Raw IL must confirm OrderBuyNeighbourTerritoryWithMoney (not OrderBuyNeighbourSettlementWithMoney).");
            }
            string enums09f = Path.Combine(ilDir, "09f_enums3.il.txt");
            if (File.Exists(enums09f))
            {
                string raw = File.ReadAllText(enums09f, Encoding.UTF8);
                Assert(raw.Contains("Besieged = 1", StringComparison.Ordinal) &&
                       raw.Contains("Captured = 2", StringComparison.Ordinal),
                    "Raw IL 09f_enums3.il.txt must confirm CityFlags.Besieged=1 and Captured=2.");
            }
        });

        run("MR17-Gamma-4: docs/mr17_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr17Dir = Path.Combine(root, "docs", "mr17_scenarios");
            string[] expected =
            {
                "mr17_buyout_camp_influence_vs_city.json",
                "mr17_deficit_bankrupt_and_illegitimacy.json",
                "mr17_deposit_investment_and_buyout.json",
                "mr17_workplace_move_siege_guard.json"
            };
            Assert(Directory.Exists(mr17Dir), "docs/mr17_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr17Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr17_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr17Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr17_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-17.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios",
                         "mr12_scenarios", "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-17 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-17 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr17_buyout_camp_influence_vs_city.json"], "auto-save 1819", t420Sha, 420, "mr17_buyout_camp_influence_vs_city.json");
            AssertPin(plans["mr17_deposit_investment_and_buyout.json"], "auto-save 1819", t420Sha, 420, "mr17_deposit_investment_and_buyout.json");
            AssertPin(plans["mr17_workplace_move_siege_guard.json"], "auto-save 1829", t356Sha, 356, "mr17_workplace_move_siege_guard.json");
            AssertPin(plans["mr17_deficit_bankrupt_and_illegitimacy.json"], "auto-save 1829", t356Sha, 356, "mr17_deficit_bankrupt_and_illegitimacy.json");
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
            EmpireIndex = seat, GameId = "mr17-gamma", LoadId = "mr17-load",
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

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR17-Gamma assertion failed: " + message);
    }
}
