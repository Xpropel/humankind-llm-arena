using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-15 IndependentReview-SR10 closure (B04, B05, B09):
/// - SR15-CE-1 (B04/B05): Full 64-case BuyoutReplay matrix (Money, Influence, Population, Project x 16 modes)
///   produces ZERO exceptions, keeps all 4 positive cases Applied, keeps all 60 negative/incomplete cases
///   PendingOrUnverified, and separates PaymentReceipt / CompletionProof / QueueIntegrity explicitly.
/// - SR15-CE-2 (B04/B05): Direct buyout (ActualBuy modes: listed_extra_row, null_queued, null_other_city,
///   null_unavailable, present_in_queue) fails closed to PendingOrUnverified while original valid buyout Applies.
/// - SR15-CE-3 (B04): ObservedCityState tolerates null Settlements/null rows/null queue rows/null Economy.
/// - SR15-CE-4 (B09): MapDynamicInputs.FormatPlacementBreakdown (NativeNetDelta==null) never tells callers to
///   search for OverallFims/SettlementGain/EngineNetDelta elsewhere, forbids re-querying and manual summing.
/// - SR15-CE-5: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity on owned files.
/// </summary>
public static class SR15CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR15-CE-1 (B04/B05): Full 64-case BuyoutReplay matrix has 0 exceptions, 4 Applied, and 60 PendingOrUnverified", () =>
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var helperType = typeof(SR10CityEconTests);
            T Get<T>(string name, params object?[] vars) => (T)helperType.GetMethod(name, flags)!.Invoke(null, vars)!;

            string[] kinds = { "Money", "Influence", "Population", "Project" };
            string[] modes =
            {
                "positive", "wrong_queued_id", "null_sections_before", "null_sections_after",
                "null_queue", "null_row_after", "unknown_length", "listed_one_empty",
                "wrong_before_length", "wrong_frame", "empty_after_cities", "unavailable",
                "mismatched_action", "late_queue_return", "unrelated_null_city", "missing_proof"
            };

            int appliedCount = 0;
            int pendingCount = 0;
            foreach (string kind in kinds)
            {
                foreach (string mode in modes)
                {
                    bool project = kind == "Project";
                    string currency = project ? "Population" : kind;
                    var cmd = Get<GameActionCommandDto>("BuildQueuedCmd", currency);
                    var ticket = project
                        ? Get<GameActionResultDto>("BuildProjectTicket")
                        : Get<GameActionResultDto>("BuildQueuedTicket", currency, null);
                    var item = new QueuedConstructionDto
                    {
                        QueueIndex = 0,
                        ConstructionId = ticket.ObservedBuyout!.ConstructionId,
                        DefinitionName = "District_Test",
                        TargetTileIndex = -1
                    };
                    var before = project
                        ? Get<EmpireCompleteHumanView>("BuildProjectView", 300, true, true, "InConstruction")
                        : Get<EmpireCompleteHumanView>("BuildView", 300, new List<QueuedConstructionDto> { item });
                    var after = project
                        ? Get<EmpireCompleteHumanView>("BuildProjectView", 301, false, true, "Finished")
                        : Get<EmpireCompleteHumanView>("BuildView", 301, new List<QueuedConstructionDto>());
                    var city = after.Settlements[0];
                    switch (mode)
                    {
                        case "wrong_queued_id": cmd.Parameters["constructionId"] = "999"; break;
                        case "null_sections_before": before.UnavailableSections = null!; break;
                        case "null_sections_after": after.UnavailableSections = null!; break;
                        case "null_queue": city.ConstructionQueue = null!; break;
                        case "null_row_after": city.ConstructionQueue.Add(null!); city.ObservedConstructionQueueLength = 1; break;
                        case "unknown_length": city.ObservedConstructionQueueLength = -1; break;
                        case "listed_one_empty": city.ObservedConstructionQueueLength = 1; break;
                        case "wrong_before_length": before.Settlements[0].ObservedConstructionQueueLength = 2; break;
                        case "wrong_frame": after.Meta.SandboxFrame = before.Meta.SandboxFrame; break;
                        case "empty_after_cities": after.Settlements.Clear(); break;
                        case "unavailable": after.UnavailableSections.Add("Domain5.Settlements"); break;
                        case "mismatched_action": cmd.ActionId += "z"; break;
                        case "late_queue_return": city.ConstructionQueue.Add(before.Settlements[0].ConstructionQueue[0]); city.ObservedConstructionQueueLength = 1; break;
                        case "unrelated_null_city": after.Settlements.Add(null!); break;
                        case "missing_proof": ticket.ObservedBuyout = null; break;
                    }

                    var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                        before.Meta.EmpireIndex, cmd, ticket, before, after);
                    if (mode == "positive")
                    {
                        Assert(result.Outcome == OrderOutcomeKind.Applied,
                            $"{kind}/{mode} must be Applied, got {result.Outcome}: {result.Feedback}");
                        appliedCount++;
                    }
                    else
                    {
                        Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified,
                            $"{kind}/{mode} must be PendingOrUnverified, got {result.Outcome}: {result.Feedback}");
                        if (mode != "missing_proof")
                        {
                            Assert(result.Feedback.Contains("PaymentReceipt=", StringComparison.Ordinal) &&
                                   result.Feedback.Contains("CompletionProof=", StringComparison.Ordinal) &&
                                   result.Feedback.Contains("QueueIntegrity=", StringComparison.Ordinal),
                                $"{kind}/{mode} must separate PaymentReceipt/CompletionProof/QueueIntegrity: {result.Feedback}");
                        }
                        pendingCount++;
                    }
                }
            }
            Assert(appliedCount == 4 && pendingCount == 60,
                $"Expected 4 Applied and 60 PendingOrUnverified across 64 cases, got {appliedCount}/{pendingCount}.");
        });

        run("SR15-CE-2 (B04/B05): Direct buyout ActualBuy corruption modes fail closed while original Applies", () =>
        {
            static EmpireCompleteHumanView BuildDirectView(int frame, bool withAvailable)
            {
                return new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr15-game", LoadId = "sr15-load", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 297, SandboxFrame = frame
                    },
                    UnavailableSections = new List<string>(),
                    Settlements = new List<SettlementCompleteState>
                    {
                        new()
                        {
                            SettlementGuid = 19186UL, Status = "City",
                            ConstructionQueue = new List<QueuedConstructionDto>(),
                            ObservedConstructionQueueLength = 0,
                            AvailableConstructions = withAvailable
                                ? new List<AvailableConstructionDto>
                                {
                                    new() { DefinitionName = "Extension_Base_Luxury", IsPositionable = false }
                                }
                                : new List<AvailableConstructionDto>()
                        }
                    }
                };
            }
            static GameActionCommandDto BuildCmd() => new()
            {
                ActionId = "act-19", ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "19186", ["constructibleName"] = "Extension_Base_Luxury",
                    ["currency"] = "Money"
                }
            };
            static GameActionResultDto BuildTicket() => new()
            {
                ActionId = "act-19", ActionType = "buyout_available_construction",
                OrderType = "OrderBuyoutAvailableConstruction", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid",
                ObservedBuyout = new OwnBuyoutCompletionDto
                {
                    ActionId = "act-19", GameId = "sr15-game", LoadId = "sr15-load",
                    ViewerEmpireIndex = 0, Turn = 297, SettlementGuid = 19186UL,
                    ConstructionId = 555UL, DefinitionName = "Extension_Base_Luxury",
                    TileIndex = null, OrderType = "OrderBuyoutAvailableConstruction",
                    HasBeenBuyWith = "Money", OrderCurrencyType = "Money",
                    MoneyPaidExact = 100m, InfluencePaidExact = 0m,
                    HasBeenBoughtOut = true, Completed = true, FailureFlags = "None"
                }
            };

            var before = BuildDirectView(79, withAvailable: true);
            var orig = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0, BuildCmd(), BuildTicket(), before, BuildDirectView(82, withAvailable: false));
            Assert(orig.Outcome == OrderOutcomeKind.Applied &&
                   orig.Feedback.Contains("Native payment 100 Money, 0 Influence.", StringComparison.Ordinal),
                $"Original direct buyout must Apply: {orig.Outcome} / {orig.Feedback}");

            var listedExtra = BuildDirectView(82, withAvailable: false);
            listedExtra.Settlements[0].ObservedConstructionQueueLength = 1;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, BuildCmd(), BuildTicket(), before, listedExtra).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "listed_extra_row must return PendingOrUnverified.");

            var nullQueued = BuildDirectView(82, withAvailable: false);
            nullQueued.Settlements[0].ConstructionQueue.Add(null!);
            nullQueued.Settlements[0].ObservedConstructionQueueLength = 1;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, BuildCmd(), BuildTicket(), before, nullQueued).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "null_queued must return PendingOrUnverified.");

            var nullOtherCity = BuildDirectView(82, withAvailable: false);
            nullOtherCity.Settlements.Add(null!);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, BuildCmd(), BuildTicket(), before, nullOtherCity).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "null_other_city must return PendingOrUnverified without throwing.");

            var nullUnavail = BuildDirectView(82, withAvailable: false);
            nullUnavail.UnavailableSections = null!;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, BuildCmd(), BuildTicket(), before, nullUnavail).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "null_unavailable must return PendingOrUnverified without throwing.");
        });

        run("SR15-CE-3 (B04): ObservedCityState tolerates null Settlements, null settlement rows, null queue rows, and null Economy", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "710" }
            };
            var before = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { GameId = "g", LoadId = "l", BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 10, SandboxFrame = 1 },
                UnavailableSections = new List<string>(),
                Settlements = new List<SettlementCompleteState> { new() { SettlementGuid = 710UL, Status = "City" } }
            };
            var afterNullList = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { GameId = "g", LoadId = "l", BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 10, SandboxFrame = 2 },
                UnavailableSections = new List<string>(),
                Settlements = null!
            };
            Assert(SimulationOrderToolHandler.ObservedCityState(cmd, before, afterNullList) == "",
                "ObservedCityState must return empty string on null Settlements.");

            var afterNullRow = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { GameId = "g", LoadId = "l", BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 10, SandboxFrame = 2 },
                UnavailableSections = new List<string>(),
                Settlements = new List<SettlementCompleteState> { null!, new() { SettlementGuid = 710UL, Status = "City", ConstructionQueue = new List<QueuedConstructionDto> { null! }, ObservedConstructionQueueLength = 1 } },
                Economy = null!
            };
            string obs = SimulationOrderToolHandler.ObservedCityState(cmd, before, afterNullRow);
            Assert(obs != null, "ObservedCityState must never throw on null settlement/queue rows or null Economy.");
        });

        run("SR15-CE-4 (B09): FormatPlacementBreakdown never sends callers hunting elsewhere for summed net delta", () =>
        {
            var tile = new DistrictPlacementOptionDto
            {
                Column = 70, Row = 26, TileIndex = 26 * 80 + 70,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Influence = 2f, Stability = -10f },
                SynergyOnDistrictGain = new FimsDto { Influence = 3f, Stability = 15f },
                SynergyOnNeighbourGain = new FimsDto { Food = 1f }
            };
            string text = LiveMapDatabase.FormatPlacementBreakdown(tile, 70, 26);
            Assert(text.Contains("Net placement delta unavailable", StringComparison.Ordinal) &&
                   text.Contains("no summed net delta is available in any other tool", StringComparison.Ordinal) &&
                   text.Contains("do NOT re-query hunting for one", StringComparison.Ordinal) &&
                   text.Contains("do NOT sum overlapping components", StringComparison.Ordinal) &&
                   !text.Contains("OverallFims", StringComparison.Ordinal) &&
                   !text.Contains("SettlementGain", StringComparison.Ordinal) &&
                   !text.Contains("EngineNetDelta", StringComparison.Ordinal),
                $"B09 wording must close the tool-hunting loop cleanly:\n{text}");
        });

        run("SR15-CE-5: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, int MaxGvod)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs", 1000, 5),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/CityReceipts.cs", 1000, 5),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/CityOrderObservations.cs", 1000, 2),
                ("src/HumankindArena.CliHost/Map/MapDynamicInputs.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tests/SR15CityEconTests.cs", 1000, 0)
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
                if (!rel.EndsWith("SR15CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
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
            throw new InvalidOperationException("SR15-CityEcon assertion failed: " + message);
    }
}
