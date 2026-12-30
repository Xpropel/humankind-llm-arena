using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-03 exact overbuild decimals, collectible catch logging, buyout Invalid diagnostics (SR02-P2-3),
/// and MergeCityQuoteRules architectural boundary verification:
/// - SR03-CE-1: OverbuiltDistrictLost{F,I,M,S,Inf,Fa}NetExact DTO + extractor + MapCityLens.Yields rendering.
/// - SR03-CE-2: MapAndSettlementLiveDataHelpers eliminates bare catch { detected = false; } with throttled type-name log.
/// - SR03-CE-3: SettlementAndEconomyOrders.EnrichBuyoutInvalidDiagnostics covers SR02-P2-3 (8 checks from IL #89).
/// - SR03-CE-4: MergeCityQuoteRules stays in PlayerRules/ with truth table intact and zero Bridge cross-reference.
/// - SR03-CE-5: Line caps, consistent EOL, zero BOM, balanced braces, and strict-gate purity.
/// - SR03-CE-6 (R12): BuyoutEvidence guards null/empty/unmatched before ConstructionQueue before indexing options[0].
/// </summary>
public static class SR03CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR03-CE-1: OverbuiltDistrictLost{F,I,M,S,Inf,Fa}NetExact round-trips and overrides float in FormatOverbuildLossMetrics", () =>
        {
            var singleExact = new DistrictPlacementOptionDto { OverbuiltDistrictLostScienceNetExact = 7.125m };
            Assert(LiveMapDatabase.HasOverbuildLossData(singleExact),
                "HasOverbuildLossData must return true when only OverbuiltDistrictLostScienceNetExact is set.");
            Assert(LiveMapDatabase.FormatOverbuildLossMetrics(singleExact) == "S:+7.125",
                "FormatOverbuildLossMetrics must render exact Science decimal without FimsDto.");

            var opt = new DistrictPlacementOptionDto
            {
                OverbuiltDistrictDefinitionName = "Extension_Base_Food",
                OverbuiltDistrictLostFims = new FimsDto { Food = 1f, Industry = 2f, Money = 3f, Science = 4f, Influence = 5f, Faith = 6f },
                OverbuiltDistrictLostFoodNetExact = 1.25m,
                OverbuiltDistrictLostIndustryNetExact = 2.5m,
                OverbuiltDistrictLostMoneyNetExact = -3.75m,
                OverbuiltDistrictLostScienceNetExact = 4.125m,
                OverbuiltDistrictLostInfluenceNetExact = 5.5m,
                OverbuiltDistrictLostFaithNetExact = 6.25m
            };
            var roundTripped = JsonSerializer.Deserialize<DistrictPlacementOptionDto>(JsonSerializer.Serialize(opt));
            Assert(roundTripped != null &&
                   roundTripped.OverbuiltDistrictLostFoodNetExact == 1.25m &&
                   roundTripped.OverbuiltDistrictLostIndustryNetExact == 2.5m &&
                   roundTripped.OverbuiltDistrictLostMoneyNetExact == -3.75m &&
                   roundTripped.OverbuiltDistrictLostScienceNetExact == 4.125m &&
                   roundTripped.OverbuiltDistrictLostInfluenceNetExact == 5.5m &&
                   roundTripped.OverbuiltDistrictLostFaithNetExact == 6.25m,
                "All 6 OverbuiltDistrictLost*NetExact decimals must survive JSON round-trip.");

            string formatted = LiveMapDatabase.FormatOverbuildLossMetrics(roundTripped!);
            Assert(formatted.Contains("F:+1.25", StringComparison.Ordinal) &&
                   formatted.Contains("I:+2.5", StringComparison.Ordinal) &&
                   formatted.Contains("M:-3.75", StringComparison.Ordinal) &&
                   formatted.Contains("S:+4.125", StringComparison.Ordinal) &&
                   formatted.Contains("Inf:+5.5", StringComparison.Ordinal) &&
                   formatted.Contains("Fa:+6.25", StringComparison.Ordinal),
                $"Exact decimals must supersede rounded floats in FormatOverbuildLossMetrics, got: {formatted}");

            string root = FindRepoRoot();
            string extractor = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs"));
            foreach (string prop in new[] { "FoodNet", "IndustryNet", "MoneyNet", "ScienceNet", "InfluenceNet", "FaithNet" })
                Assert(extractor.Contains($"ReadDistrictExactProp(be, \"{prop}\")", StringComparison.Ordinal),
                    $"DistrictPlacementDetails.cs must populate exact {prop}.");
        });

        run("SR03-CE-2: MapAndSettlementLiveDataHelpers replaces bare IsDetectedBy catch blocks with diagnostics and throttled warning", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs"));
            string code = StripCommentsAndStrings(src);
            Assert(!code.Contains("catch { detected = false; }", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"catch\s*\{\s*detected\s*=\s*false\s*;\s*\}", RegexOptions.CultureInvariant),
                "MapAndSettlementLiveDataHelpers.cs must not swallow IsDetectedBy exceptions silently.");
            Assert(Regex.Matches(src, @"WarnCollectibleDetectedUnavailable\(ex\)").Count >= 2 &&
                   Regex.Matches(src, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count >= 19,
                "MapAndSettlementLiveDataHelpers.cs must log exception type names on both IsDetectedBy catches and emit >= 19 CaptureDiagnostics.Unavailable() calls.");
        });

        run("SR03-CE-3 (SR02-P2-3): SettlementAndEconomyOrders enriches buyout_available_construction Invalid outcomes with concrete reasons", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));
            Assert(src.Contains("return EnrichBuyoutInvalidDiagnostics(empireIndex, p, BuyAvailableConstruction(", StringComparison.Ordinal) &&
                   src.Contains("MaskHiddenSpawnArmyFailureFlags(entry.FailureFlags", StringComparison.Ordinal) &&
                   src.Contains("MaskHiddenSpawnArmyFailureFlags(entry.FullFailureFlags", StringComparison.Ordinal) &&
                   src.Contains("InsufficientMoney(Available=", StringComparison.Ordinal) &&
                   src.Contains("InsufficientInfluence(Available=", StringComparison.Ordinal) &&
                   src.Contains("InsufficientInfluenceInstant(Available=", StringComparison.Ordinal) &&
                   src.Contains("InsufficientMoneyInstant(Available=", StringComparison.Ordinal) &&
                   src.Contains("CanBeBoughtOut=false", StringComparison.Ordinal) &&
                   src.Contains("CanBeBoughtOutWithPopulation=false", StringComparison.Ordinal) &&
                   src.Contains("result.EngineFailureFlags = engineFlags", StringComparison.Ordinal),
                "SettlementAndEconomyOrders.cs must diagnose bare Invalid buyout_available_construction rejections without bypassing spawn-flag masking.");
        });

        run("SR03-CE-4: MergeCityQuoteRules stays cleanly pinned in PlayerRules/ with zero Bridge cross-reference", () =>
        {
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 2.0m, 0.5m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(true, 2.0m, 0.5m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 1.0m, 1.0m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(false, null, 1.0m),
                "MergeCityQuoteRules.ShouldWarnMergeCityB9 truth table drifted.");
            string root = FindRepoRoot();
            string expCode = StripCommentsAndStrings(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs")));
            Assert(!expCode.Contains("MergeCityQuoteRules", StringComparison.Ordinal),
                "HumankindLLMBridge must not reference PlayerRules.MergeCityQuoteRules (excluded from Bridge csproj; MR17-Alpha-1).");
        });

        run("SR03-CE-5: Line caps, consistent EOL, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindArena.Contracts/DistrictPlacementOverbuildModels.cs", 1000, true),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", 1000, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.Yields.cs", 1000, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 970, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, false),
                ("src/HumankindArena.Orchestrator/Tests/SR03CityEconTests.cs", 1000, true)
            };

            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR03CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });

        run("SR03-CE-6 (R12): BuyoutEvidence returns PendingOrUnverified on null/empty/unmatched before queue and Applied on valid queued match", () =>
        {
            static EmpireCompleteHumanView BuildBuyoutView(int frame, List<QueuedConstructionDto>? queue) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr03-r12-game", LoadId = "sr03-r12-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 1, Turn = 40, SandboxFrame = frame
                },
                UnavailableSections = new List<string>(),
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = 700UL, Status = "City", ConstructionQueue = queue! }
                }
            };
            static GameActionCommandDto BuildBuyoutCmd() => new()
            {
                ActionId = "buy-r12", ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "700", ["constructionId"] = "800",
                    ["constructionIndex"] = "0", ["currency"] = "Money"
                }
            };
            static GameActionResultDto BuildBuyoutTicket(int? proofTile) => new()
            {
                ActionId = "buy-r12", ActionType = "buyout_construction",
                OrderType = "OrderBuyoutConstructionAt", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid",
                ObservedBuyout = new OwnBuyoutCompletionDto
                {
                    ActionId = "buy-r12", GameId = "sr03-r12-game", LoadId = "sr03-r12-load",
                    ViewerEmpireIndex = 1, Turn = 40, SettlementGuid = 700UL,
                    ConstructionId = 800UL, DefinitionName = "District_Test",
                    TileIndex = proofTile, OrderType = "OrderBuyoutConstructionAt",
                    HasBeenBuyWith = "Money", OrderCurrencyType = "Money",
                    MoneyPaidExact = 50m, HasBeenBoughtOut = true, Completed = true,
                    FailureFlags = "None"
                }
            };

            var cmd = BuildBuyoutCmd();
            var after = BuildBuyoutView(61, new List<QueuedConstructionDto>());

            var emptyBefore = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(null), BuildBuyoutView(60, new List<QueuedConstructionDto>()), after);
            Assert(emptyBefore.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Empty before ConstructionQueue must return PendingOrUnverified without throwing, got {emptyBefore.Outcome}");

            var nullBefore = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(null), BuildBuyoutView(60, null), after);
            Assert(nullBefore.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null before ConstructionQueue must return PendingOrUnverified without throwing, got {nullBefore.Outcome}");

            var unmatchedBefore = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(12),
                BuildBuyoutView(60, new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 1, ConstructionId = 999UL, DefinitionName = "Other", TargetTileIndex = 12 }
                }),
                after);
            Assert(unmatchedBefore.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unmatched before ConstructionQueue must return PendingOrUnverified without throwing, got {unmatchedBefore.Outcome}");

            var mismatchedTile = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(12),
                BuildBuyoutView(60, new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 800UL, DefinitionName = "District_Test", TargetTileIndex = 13 }
                }),
                after);
            Assert(mismatchedTile.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Mismatched queued TargetTileIndex must return PendingOrUnverified, got {mismatchedTile.Outcome}");

            var validNonPositioned = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(null),
                BuildBuyoutView(60, new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 800UL, DefinitionName = "District_Test", TargetTileIndex = -1 }
                }),
                after);
            Assert(validNonPositioned.Outcome == OrderOutcomeKind.Applied &&
                   validNonPositioned.Feedback.Contains("Native payment 50 Money.", StringComparison.Ordinal),
                $"Valid non-positioned queued buyout must return Applied, got {validNonPositioned.Outcome}: {validNonPositioned.Feedback}");

            var validPositioned = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, BuildBuyoutTicket(12),
                BuildBuyoutView(60, new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 0, ConstructionId = 800UL, DefinitionName = "District_Test", TargetTileIndex = 12 }
                }),
                after);
            Assert(validPositioned.Outcome == OrderOutcomeKind.Applied &&
                   validPositioned.Feedback.Contains("Native payment 50 Money.", StringComparison.Ordinal),
                $"Valid positioned queued buyout must return Applied, got {validPositioned.Outcome}: {validPositioned.Feedback}");

            byte[] raw = File.ReadAllBytes(Path.Combine(FindRepoRoot(), "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs"));
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BuyoutEvidence.cs must not contain UTF-8 BOM.");
            string text = Encoding.UTF8.GetString(raw);
            Assert(CountLines(text) <= 1000 && !text.Contains('\r') && CountBraces(StripCommentsAndStrings(text)) == 0,
                "BuyoutEvidence.cs must remain <= 1000L, pure LF, and brace-balanced.");
        });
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
            throw new InvalidOperationException("SR03-CityEcon assertion failed: " + message);
    }
}
