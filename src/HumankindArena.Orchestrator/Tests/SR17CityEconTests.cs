using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-17 upgrade_outpost refusal-text accuracy (#431/#436) and R01 deposit-development path hardening:
/// - SR17-CE-1: evolve_outpost_to_city refusal reports exact Status/Available/FailureFlags/Cost/CurrencyType/EngineFailureFlags
///   instead of assuming "still BeingSettled or insufficient Influence".
/// - SR17-CE-2: DepositEvidence handles null UnavailableSections/EraAndCulture/Economy safely without throwing.
/// - SR17-CE-3: OutpostPurchase.Review/Match binds seat/turn/tile/deposit/currency/exact costs with zero silent defaults.
/// - SR17-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity on touched/created files.
/// </summary>
public static class SR17CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR17-CE-1: evolve_outpost_to_city refusal prints exact native currency/flags/status without guessing Influence or BeingSettled", () =>
        {
            static EmpireCompleteHumanView BuildView(int frame, SettlementCompleteState sett) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr17-g", LoadId = "sr17-l", BridgeVersion = "0.6.20",
                    EmpireIndex = 0, Turn = 50, SandboxFrame = frame, WorldWidth = 40, WorldHeight = 40
                },
                UnavailableSections = new List<string>(),
                Economy = new EconomyAndResourcesState { MoneyStock = 100f, InfluenceStock = 500f },
                Settlements = new List<SettlementCompleteState> { sett }
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "upg-1", ActionType = "evolve_outpost_to_city",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "800" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "upg-1", ActionType = "evolve_outpost_to_city",
                OrderType = "OrderSettlementEvolveToCity", Succeeded = false,
                OrderResponse = "Invalid", PostOrderResponse = "Invalid",
                EngineFailureFlags = new List<string> { "CityCapReached" }
            };
            var before = BuildView(10, new SettlementCompleteState
            {
                SettlementGuid = 800UL, Name = "CampAlpha", Status = "Camp",
                EvolveCityAction = new SettlementActionDto
                {
                    IsAvailable = false, FailureFlags = "InsufficientMoney",
                    CostExact = 350m, CurrencyType = "Money"
                }
            });
            var after = BuildView(11, new SettlementCompleteState
            {
                SettlementGuid = 800UL, Name = "CampAlpha", Status = "Camp"
            });

            var res = InvokeTryVerifySettlementDiff(0, cmd, ticket, before, after);
            Assert(res.HasValue && !res.Value.VerifiedOk &&
                   res.Value.Feedback.Contains("Status=Camp", StringComparison.Ordinal) &&
                   res.Value.Feedback.Contains("Available=False", StringComparison.Ordinal) &&
                   res.Value.Feedback.Contains("FailureFlags=InsufficientMoney", StringComparison.Ordinal) &&
                   res.Value.Feedback.Contains("Cost=350 Money", StringComparison.Ordinal) &&
                   res.Value.Feedback.Contains("EngineFailureFlags=CityCapReached", StringComparison.Ordinal) &&
                   !res.Value.Feedback.Contains("BeingSettled", StringComparison.Ordinal) &&
                   !res.Value.Feedback.Contains("insufficient Influence", StringComparison.Ordinal),
                $"evolve_outpost_to_city refusal must echo exact native fields: {res?.Feedback}");

            var missingAfter = BuildView(11, new SettlementCompleteState { SettlementGuid = 999UL, Status = "City" });
            var missingBefore = BuildView(10, new SettlementCompleteState { SettlementGuid = 999UL, Status = "Camp" });
            var missing = InvokeTryVerifySettlementDiff(0, cmd, ticket, missingBefore, missingAfter);
            Assert(missing.HasValue && !missing.Value.VerifiedOk &&
                   missing.Value.Feedback.Contains("settlement not found", StringComparison.Ordinal),
                $"Missing settlement must report not found: {missing?.Feedback}");
        });

        run("SR17-CE-2 (R01): DepositEvidence fails closed on null UnavailableSections without throwing", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "dep-1", ActionType = "invest_resource_deposit",
                Parameters = new Dictionary<string, string>()
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "dep-1", ActionType = "invest_resource_deposit",
                OrderType = "OrderResourceDepositInvestmentBuyout", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var before = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 147, SandboxFrame = 10, BridgeVersion = "0.6.20" },
                UnavailableSections = null!
            };
            var after = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 147, SandboxFrame = 11, BridgeVersion = "0.6.20" },
                UnavailableSections = new List<string>()
            };
            var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
            Assert(outcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"DepositEvidence must return PendingOrUnverified on null UnavailableSections, got {outcome.Outcome}");

            string root = FindRepoRoot();
            string de = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DepositEvidence.cs"));
            Assert(de.Contains("before.UnavailableSections?.Count!=0", StringComparison.Ordinal) &&
                   de.Contains("after.UnavailableSections?.Count!=0", StringComparison.Ordinal) &&
                   de.Contains("before.EraAndCulture?.PowerInvestor?.CompletedInvestments", StringComparison.Ordinal) &&
                   de.Contains("before.Economy?.MoneyStockExact", StringComparison.Ordinal) &&
                   de.Contains("after.Economy?.MoneyStockExact", StringComparison.Ordinal),
                "DepositEvidence.cs must null-guard UnavailableSections, PowerInvestor, and Economy.");
        });

        run("SR17-CE-3 (R01): OutpostPurchase binds exact tile/deposit/currency/price review and rejects mismatches", () =>
        {
            var opt = new DepositDevelopmentOptionDto
            {
                TileIndex = 200, DepositIndex = 7, TerritoryIndex = 14,
                ResourceName = "Strategic01", ExtractorDefinitionName = "Extension_Base_Strategic01",
                AlreadyExtracted = false, CanBuyWithMoney = true, MoneyTotalExact = 240m,
                CanAffordMoney = true, IsPlacementValid = true, CatalogMatchCount = 1, SimulationCatalogMatchCount = 1
            };
            string review = OutpostPurchase.Review(0, 147, 500UL, opt, "Money");
            Assert(review.Length == 64, $"Expected 64-hex SHA-256 review token, got length {review.Length}.");
            Assert(OutpostPurchase.Review(0, 147, 500UL, opt, "InvalidCurrency") == "",
                "Unsupported currency must produce empty review token.");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 147 },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 500UL, Status = "Camp", DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto> { opt } }
                }
            };
            var okParams = new Dictionary<string, string>
            {
                ["settlementGuid"] = "500", ["tileIndex"] = "200",
                ["constructibleName"] = "Extension_Base_Strategic01", ["currency"] = "Money", ["review"] = review
            };
            Assert(OutpostPurchase.Match(view, okParams, out ulong matchedId) != null && matchedId == 500UL,
                "Exact OutpostPurchase quote must match.");

            var badCurrency = new Dictionary<string, string>(okParams) { ["currency"] = "Influence" };
            Assert(OutpostPurchase.Match(view, badCurrency, out _) == null,
                "Mismatched currency must fail OutpostPurchase.Match.");

            opt.MoneyTotalExact = 241m;
            Assert(OutpostPurchase.Match(view, okParams, out _) == null,
                "Changed price must invalidate OutpostPurchase review token.");
        });

        run("SR17-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, int MaxGvod)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs", 1000, 24),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DepositEvidence.cs", 1000, 0),
                ("src/PlayerScope/BridgeGuard/OutpostPurchase.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tests/SR17CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(Regex.Matches(code, @"\.GetValueOrDefault\(").Count <= maxGvod, $"{rel} exceeded maxGvod={maxGvod}.");
                if (!rel.EndsWith("SR17CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static (bool VerifiedOk, string Feedback)? InvokeTryVerifySettlementDiff(
        int seat, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var method = typeof(SimulationOrderToolHandler).GetMethod(
            "TryVerifySettlementDiff", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(method != null, "TryVerifySettlementDiff must exist on SimulationOrderToolHandler.");
        return ((bool, string)?)method!.Invoke(
            null, new object[] { seat, cmd, ticket, before, after, cmd.Parameters, cmd.ActionType, before.Meta.WorldWidth });
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
        if (!condition)
            throw new InvalidOperationException("SR17-CityEcon assertion failed: " + message);
    }
}
