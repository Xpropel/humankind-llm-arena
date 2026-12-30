using System;
using System.Collections.Generic;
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
/// MR-18 Gamma verification suite:
/// - SettlementDiffVerifier marks OrderCancelEmpireWideConstruction harness-only (blocked for LLM players per
///   NativeOrders17.md:12) and documents/enforces the unclaim_wonder zero-refund invariant.
/// - InspectionAndMetaToolHandler.ViewPanel.cs wires Beta's 7-param EnginePanelInspector.InspectPanel overload
///   and pinned offline match-rules.json / live-rules.json sidecar loading (fail-closed on stale/unpinned/wrong-seat).
/// - manuals/05 documents verified MR-18 enums/tokens (ArtificialWonderTooLateToUnclaim=1024, MissingTechnology=2048,
///   OrderCancelEmpireWideConstruction, OrderCompleteEmpireWideConstruction, Transfert=4, leave_shared_project, B3)
///   and all manuals/00..06 remain &lt;= 807 chars per line.
/// - docs/mr18_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and TimeoutSeconds vs mr08..mr17.
/// </summary>
public static class MR18ProjectsManualsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR18-Gamma-1: SettlementDiffVerifier marks OrderCancelEmpireWideConstruction harness-only and preserves unclaim_wonder zero-refund", () =>
        {
            string root = FindRepoRoot();
            string verifierPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "SettlementDiffVerifier.cs");
            string src = File.ReadAllText(verifierPath, Encoding.UTF8);
            Assert(src.Contains("harness-only", StringComparison.OrdinalIgnoreCase) &&
                   src.Contains("OrderCancelEmpireWideConstruction", StringComparison.Ordinal) &&
                   src.Contains("NativeOrders17.md:12", StringComparison.Ordinal) &&
                   src.Contains("leave_shared_project", StringComparison.Ordinal) &&
                   src.Contains("zero Influence refund", StringComparison.OrdinalIgnoreCase) &&
                   src.Contains("ArtificialWonderTooLateToUnclaim=1024", StringComparison.Ordinal) &&
                   src.Contains("MissingTechnology=2048", StringComparison.Ordinal),
                "SettlementDiffVerifier.cs must mark OrderCancelEmpireWideConstruction harness-only and document unclaim_wonder zero-refund invariant.");

            static EmpireCompleteHumanView BuildWonderView(int frame, string status, int? claimer, bool canUnclaim, decimal influence)
            {
                var v = BuildBaseView(seat: 1, frame: frame, turn: 420);
                v.Economy.InfluenceStock = (float)influence;
                v.Economy.InfluenceStockExact = influence;
                v.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = "ArtificialWonder_Stonehenge",
                    Status = status,
                    ClaimedByEmpireIndex = claimer,
                    ClaimerEmpireIndex = claimer,
                    CurrentEmpireIndex = claimer,
                    IsClaimedByViewer = claimer == 1,
                    CanUnclaimNow = canUnclaim,
                    UnclaimAvailabilityKnown = true,
                    UnclaimFailureFlags = canUnclaim ? "None" : "ArtificialWonderTooLateToUnclaim",
                    BuiltTileIndex = -1
                });
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "mr18-unclaim-1",
                ActionType = "unclaim_wonder",
                Parameters = new Dictionary<string, string> { ["wonderName"] = "ArtificialWonder_Stonehenge" }
            };
            var ticket = OkTicket("mr18-unclaim-1", "unclaim_wonder", "OrderUnclaimArtificialWonder");

            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildWonderView(800, "Claimed", claimer: 1, canUnclaim: true, influence: 1000m),
                BuildWonderView(801, "Unclaimed", claimer: null, canUnclaim: false, influence: 1000m));
            Assert(ok.Outcome == OrderOutcomeKind.Applied &&
                   ok.Feedback.Contains("Net Influence change 0 (1000 to 1000).", StringComparison.Ordinal),
                $"unclaim_wonder zero-refund must verify Applied with 0 net Influence change, got: {ok.Outcome} | {ok.Feedback}");

            var stillPlaced = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket,
                BuildWonderView(800, "Claimed", claimer: 1, canUnclaim: true, influence: 1000m),
                BuildWonderView(801, "InConstruction", claimer: 1, canUnclaim: false, influence: 1000m));
            Assert(stillPlaced.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Placed wonder must never certify unclaim_wonder Applied, got: {stillPlaced.Outcome}");
        });

        run("MR18-Gamma-2: ViewPanel wires 7-param InspectPanel and fail-closed offline match-rules.json / live-rules.json sidecars", () =>
        {
            string root = FindRepoRoot();
            string viewPanelPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.ViewPanel.cs");
            string src = File.ReadAllText(viewPanelPath, Encoding.UTF8);
            Assert(src.Contains("panelMatchRules, panelLiveRules);", StringComparison.Ordinal) &&
                   src.Contains("match-rules.json", StringComparison.Ordinal) &&
                   src.Contains("ReadOfflineMatchRulesPanel(", StringComparison.Ordinal) &&
                   src.Contains("TryLoadOfflineMatchRules(", StringComparison.Ordinal) &&
                   src.Contains("TryLoadOfflineLiveRules(", StringComparison.Ordinal),
                "InspectionAndMetaToolHandler.ViewPanel.cs must call the 7-param InspectPanel overload and load pinned offline rules sidecars.");

            string tempDir = Path.Combine(Path.GetTempPath(), "hm_mr18_gamma_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var view = BuildBaseView(seat: 0, frame: 500, turn: 120);
                view.Economy.MoneyStock = -10f;
                view.Economy.MoneyStockExact = -10m;
                view.Economy.InfluenceStock = -5f;
                view.Economy.InfluenceStockExact = -5m;
                view.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1001UL,
                    Name = "Memphis",
                    Status = "City",
                    MainTerritoryIndex = 1,
                    AbsorbableCities = new List<MergeCityOptionDto>
                    {
                        new()
                        {
                            TargetCityGuid = 1002UL,
                            TargetCityName = "Thebes",
                            CanMergeNow = true,
                            CostExact = 450m,
                            FailureFlags = "None",
                            UsesMoneySpeedMultiplierOnInfluence = null
                        }
                    },
                    SettlementActionSummaries = new List<SettlementActionSummaryDto>
                    {
                        new()
                        {
                            OperationName = "merge_city",
                            ActionName = "MergeCityIntoCity",
                            AvailabilityKnown = true,
                            CanDoNow = true,
                            IsAvailable = true,
                            CurrencyType = "Influence",
                            InfluenceCostExact = 450m
                        }
                    }
                });

                var handler = new InspectionAndMetaToolHandler();
                var spec = TurnToolCatalog.AllSpecs["view_panel"];
                var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new ArenaMatchConfig(), null!, new ManualRepository(), null!)
                {
                    OfflineSidecarDirectory = tempDir
                };

                ToolProcessOutcome CallPanel(string tab, string? targetId = null)
                {
                    var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tab"] = tab };
                    if (targetId != null) args["targetId"] = targetId;
                    return handler.ExecuteAsync(ctx, new LlmToolCall { Id = "t", Name = "view_panel" }, spec, args, view, default)
                        .GetAwaiter().GetResult();
                }

                // Missing sidecars fail closed cleanly.
                Assert(InspectionAndMetaToolHandler.TryLoadOfflineMatchRules(view, tempDir) == null &&
                       InspectionAndMetaToolHandler.TryLoadOfflineLiveRules(view, tempDir) == null &&
                       InspectionAndMetaToolHandler.TryLoadOfflineMatchRules(view, null) == null,
                    "Missing sidecar files/directory must fail closed to null.");

                // Write pinned match-rules.json & live-rules.json.
                string matchPath = Path.Combine(tempDir, "match-rules.json");
                string livePath = Path.Combine(tempDir, EnginePanelInspector.LiveRulesSidecarFileName);
                var pinnedMatch = MakeMatchRules(view.Meta.GameId, view.Meta.LoadId, view.Meta.Turn, view.Meta.SandboxFrame, 0.7m, 1.0m);
                var pinnedLive = MakeLiveRules(view.Meta.GameId, view.Meta.LoadId, view.Meta.Turn, view.Meta.SandboxFrame, seat: 0);
                File.WriteAllText(matchPath, JsonSerializer.Serialize(pinnedMatch), Encoding.UTF8);
                File.WriteAllText(livePath, JsonSerializer.Serialize(pinnedLive), Encoding.UTF8);

                var speedOk = CallPanel("rules", "speed");
                Assert(speedOk.Succeeded &&
                       speedOk.Feedback.Contains("MoneyInstantCostMultiplier: 0.7", StringComparison.Ordinal) &&
                       speedOk.Feedback.Contains("InfluenceInstantCostMultiplier: 1", StringComparison.Ordinal),
                    $"Offline rules:speed with pinned match-rules.json must expose speed multipliers:\n{speedOk.Feedback}");

                var diploOk = CallPanel("rules", "diplomacy");
                Assert(diploOk.Succeeded &&
                       !diploOk.Feedback.Contains("Live match rulebook snapshot is unavailable", StringComparison.Ordinal),
                    $"Offline rules:diplomacy with pinned match-rules.json must render rules:\n{diploOk.Feedback}");

                var citiesOk = CallPanel("cities", "1001:actions");
                Assert(citiesOk.Succeeded &&
                       citiesOk.Feedback.Contains(ExpansionQuote.MergeCityB9Warning, StringComparison.Ordinal),
                    $"Offline cities:actions with pinned match-rules.json must pass matchRules via 7-param InspectPanel:\n{citiesOk.Feedback}");

                var econOk = CallPanel("economy");
                Assert(econOk.Succeeded &&
                       econOk.Feedback.Contains("IllegitimacyDescriptorName", StringComparison.Ordinal) &&
                       econOk.Feedback.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                    $"Offline economy with pinned live-rules.json must pass liveRules via 7-param InspectPanel:\n{econOk.Feedback}");

                // Stale / wrong-load / missing-pin match-rules.json must fail closed across rules:speed, rules:diplomacy, and cities.
                foreach (var badMatch in new[]
                         {
                             MakeMatchRules(view.Meta.GameId, view.Meta.LoadId, view.Meta.Turn, view.Meta.SandboxFrame - 1, 0.7m, 1.0m),
                             MakeMatchRules(view.Meta.GameId, "other-load", view.Meta.Turn, view.Meta.SandboxFrame, 0.7m, 1.0m),
                             MakeMatchRules(view.Meta.GameId, null!, view.Meta.Turn, view.Meta.SandboxFrame, 0.7m, 1.0m),
                             MakeMatchRules("other-game", view.Meta.LoadId, view.Meta.Turn, view.Meta.SandboxFrame, 0.7m, 1.0m),
                             MakeMatchRules(view.Meta.GameId, view.Meta.LoadId, view.Meta.Turn - 1, view.Meta.SandboxFrame, 0.7m, 1.0m)
                         })
                {
                    File.WriteAllText(matchPath, JsonSerializer.Serialize(badMatch), Encoding.UTF8);
                    Assert(InspectionAndMetaToolHandler.TryLoadOfflineMatchRules(view, tempDir) == null,
                        "Unpinned/stale match-rules.json must fail closed to null.");
                }
                var speedStale = CallPanel("rules", "speed");
                var diploStale = CallPanel("rules", "diplomacy");
                var citiesStale = CallPanel("cities", "1001:actions");
                Assert(!speedStale.Feedback.Contains("MoneyInstantCostMultiplier: 0.7", StringComparison.Ordinal) &&
                       diploStale.Feedback.Contains("Live match rulebook snapshot is unavailable", StringComparison.Ordinal) &&
                       !citiesStale.Feedback.Contains("quirk B9", StringComparison.Ordinal),
                    "Unpinned match-rules.json must fail closed on rules:speed, rules:diplomacy, and cities:actions.");

                // Malformed JSON and wrong-seat live-rules.json must fail closed (seat isolation).
                File.WriteAllText(matchPath, "{not-valid-json", Encoding.UTF8);
                Assert(InspectionAndMetaToolHandler.TryLoadOfflineMatchRules(view, tempDir) == null,
                    "Malformed match-rules.json must fail closed to null.");

                var foreignLive = MakeLiveRules(view.Meta.GameId, view.Meta.LoadId, view.Meta.Turn, view.Meta.SandboxFrame, seat: 2);
                File.WriteAllText(livePath, JsonSerializer.Serialize(foreignLive), Encoding.UTF8);
                var econForeign = CallPanel("economy");
                Assert(!econForeign.Feedback.Contains("IllegitimacyDescriptorName", StringComparison.Ordinal),
                    "Foreign-seat live-rules.json must never leak into viewer economy panel.");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });

        run("MR18-Gamma-3: manuals/05 MR-18 verified tokens and <= 807-char cap across manuals/00..06", () =>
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

            string m05 = File.ReadAllText(Path.Combine(manualsDir, "05_technology_civics_religion_and_wonders.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "ArtificialWonderTooLateToUnclaim=1024",
                         "MissingTechnology=2048",
                         "EmpireWideConstructionFrozen=2048",
                         "OrderCancelEmpireWideConstruction",
                         "OrderCompleteEmpireWideConstruction",
                         "ProductionCostType",
                         "None=0",
                         "Production=1",
                         "TurnBased=2",
                         "Infinite=3",
                         "Transfert=4",
                         "leave_shared_project",
                         "Claimed=1",
                         "InConstruction=2",
                         "B3",
                         "SpaceRace"
                     })
                Assert(m05.Contains(tok, StringComparison.Ordinal), $"manuals/05 missing '{tok}'.");
        });

        run("MR18-Gamma-4: docs/mr18_scenarios/*.json are 4 valid strict ScenarioPlan specs with unique SHA-256 and timeouts", () =>
        {
            string root = FindRepoRoot();
            string mr18Dir = Path.Combine(root, "docs", "mr18_scenarios");
            string[] expected =
            {
                "mr18_cancel_and_complete_project_blocked.json",
                "mr18_claim_and_unclaim_wonder_zero_refund.json",
                "mr18_national_project_cost_reduction_preview.json",
                "mr18_shared_project_join_and_leave.json"
            };
            Assert(Directory.Exists(mr18Dir), "docs/mr18_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr18Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr18_scenarios: {string.Join(", ", actual)}");

            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);
            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();

            foreach (string file in expected)
            {
                string path = Path.Combine(mr18Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr18_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-18.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-18 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-18 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr18_claim_and_unclaim_wonder_zero_refund.json"], "auto-save 1819", t420Sha, 420, "mr18_claim_and_unclaim_wonder_zero_refund.json");
            AssertPin(plans["mr18_shared_project_join_and_leave.json"], "auto-save 1819", t420Sha, 420, "mr18_shared_project_join_and_leave.json");
            AssertPin(plans["mr18_cancel_and_complete_project_blocked.json"], "auto-save 1829", t356Sha, 356, "mr18_cancel_and_complete_project_blocked.json");
            AssertPin(plans["mr18_national_project_cost_reduction_preview.json"], "auto-save 1829", t356Sha, 356, "mr18_national_project_cost_reduction_preview.json");
        });
    }

    private static MatchRulesSnapshotDto MakeMatchRules(string gameId, string loadId, int turn, int frame, decimal moneyMult, decimal infMult) => new()
    {
        GameId = gameId,
        LoadId = loadId,
        ExtractedTurn = turn,
        SandboxFrame = frame,
        GameSpeed = new GameSpeedRulesDto
        {
            DefinitionName = "GameSpeed_Normal",
            MoneyInstantCostMultiplier = moneyMult,
            InfluenceInstantCostMultiplier = infMult
        },
        DiplomacyAndWarScore = new DiplomacyAndWarScoreRulesDto()
    };

    private static EmpireLiveRulesDto MakeLiveRules(string gameId, string loadId, int turn, int frame, int seat) => new()
    {
        GameId = gameId,
        LoadId = loadId,
        Turn = turn,
        SandboxFrame = frame,
        EmpireIndex = seat,
        EvaluatedMultipliers = new Dictionary<string, decimal?>
        {
            ["ConsecutiveTurnEndedInMoneyDeficit"] = 0m,
            ["ConsecutiveTurnEndedInInfluenceDeficit"] = 0m
        }
    };

    private static GameActionResultDto OkTicket(string actionId, string actionType, string orderType) => new()
    {
        ActionId = actionId, ActionType = actionType, OrderType = orderType,
        Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr18-gamma", LoadId = "mr18-load",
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
        if (!condition) throw new InvalidOperationException("MR18-Gamma assertion failed: " + message);
    }
}
