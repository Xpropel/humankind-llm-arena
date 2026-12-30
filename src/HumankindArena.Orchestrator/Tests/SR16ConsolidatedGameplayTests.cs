using System;
using System.IO;
using System.Linq;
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
/// SR-16 consolidated gameplay regression suite covering all 4 audited SR-15 live fixes:
/// 1. BF#2: Captured-city deposit Money/Population buyout suppression, Influence preservation,
///    city_queue lock annotation, EnqueueDiag ProductionLocked/SettlementCaptured, and null-Units guards.
/// 2. ExtraHealthRatio = -1.0 IL-proven sentinel normalization across Bridge and CliHost panels.
/// 3. OrderBattleEndRound / OrderBattleEndDeployment 5500ms timeout, fail-closed timeout observer
///    diagnostic, and BattleCellUnavailable / BattlePreviewUnavailable anti-loop steering.
/// 4. SR15-P1-3 sync-thread contention tuning (SyncCaptureWaitMs=5000, drain 64/50ms,
///    caller-tag warnings, OrderExecutorCore backoff 8->16->32ms).
/// </summary>
public static class SR16ConsolidatedGameplayTests
{
    private const int Seat = 2;
    private const int Foe = 1;
    private const int Turn = 150;

    public static void Register(Action<string, Action> run)
    {
        run("SR16-CG-1 (BF#2): Captured city suppresses Money/Population deposit READY and handles null army Units safely", () =>
        {
            var view = BuildCapturedCityView(isAbleToProduce: false, canBuyMoney: true, canBuyPop: true, canBuyInf: false);
            var city = view.Settlements[0];
            var opt = city.DepositDevelopmentOptions[0];

            string status = ActionAvailabilityEvaluator.FormatDepositDevelopmentStatus(opt, city);
            Assert(status.Contains("LOCKED[CapturedCity", StringComparison.Ordinal) &&
                   !status.Contains("READY", StringComparison.Ordinal),
                $"Captured city Money/Pop buyout must format LOCKED[CapturedCity], got: {status}");

            var eval = ActionAvailabilityEvaluator.EvaluateDepositDevelopmentDiagnostics(view, forMerchant: false);
            Assert(eval.AnyDiagnostics && !eval.AnyReady,
                $"Captured city Money/Pop-only option must not report AnyReady=true: {eval}");

            var choices = ActionAvailabilityEvaluator.DepositChoices(view, city, opt).ToList();
            Assert(choices.Count == 0,
                $"Captured city with IsAbleToProduce=false must emit 0 Money/Pop/city_queue choices, got: {string.Join(" | ", choices)}");

            var depositLineMi = typeof(ActionAvailabilityEvaluator).GetMethod("DepositLine", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(depositLineMi != null, "Missing internal static ActionAvailabilityEvaluator.DepositLine.");
            string line = (string)depositLineMi!.Invoke(null, new object?[] { city, opt, false, view })!;
            Assert(line.Contains("captured=yes", StringComparison.Ordinal) &&
                   line.Contains("IsAbleToProduce=no", StringComparison.Ordinal) &&
                   line.Contains("LOCKED[CapturedCity", StringComparison.Ordinal),
                $"DepositLine must disclose captured-city rule and IsAbleToProduce=no: {line}");

            // Influence buyout remains eligible when allowed by native UI rules.
            var infView = BuildCapturedCityView(isAbleToProduce: true, canBuyMoney: true, canBuyPop: true, canBuyInf: true);
            var infCity = infView.Settlements[0];
            var infOpt = infCity.DepositDevelopmentOptions[0];
            var infChoices = ActionAvailabilityEvaluator.DepositChoices(infView, infCity, infOpt).ToList();
            Assert(infChoices.Any(c => c.Contains("currency=\"Influence\"", StringComparison.Ordinal)) &&
                   !infChoices.Any(c => c.Contains("currency=\"Money\"", StringComparison.Ordinal)) &&
                   !infChoices.Any(c => c.Contains("currency=\"Population\"", StringComparison.Ordinal)) &&
                   infChoices.Any(c => c.StartsWith("city_queue(", StringComparison.Ordinal)),
                $"Captured city with Influence enabled + IsAbleToProduce=true must allow Influence & city_queue only: {string.Join(" | ", infChoices)}");

            // Uncaptured city retains normal Money buyout readiness.
            var freeView = BuildCapturedCityView(isAbleToProduce: true, canBuyMoney: true, canBuyPop: false, canBuyInf: false);
            freeView.Settlements[0].CityFlags = "None";
            Assert(ActionAvailabilityEvaluator.FormatDepositDevelopmentStatus(freeView.Settlements[0].DepositDevelopmentOptions[0], freeView.Settlements[0]) == "READY",
                "Uncaptured city must remain READY for allowed Money buyout.");

            // Null Units on own army never throws NRE in ActionAvailabilityEvaluator.
            var nullUnitsView = BuildCapturedCityView(isAbleToProduce: true, canBuyMoney: false, canBuyPop: false, canBuyInf: false);
            nullUnitsView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 77UL, OwnerEmpireIndex = Seat, IsLocked = false, Units = null!
            });
            _ = ActionAvailabilityEvaluator.EvaluateToolAvailability("attack", nullUnitsView);
            _ = ActionAvailabilityEvaluator.EvaluateToolAvailability("army_transfer", nullUnitsView);
            _ = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_territory", nullUnitsView);
        });

        run("SR16-CG-2 (ExtraHealthRatio): -1.0 sentinel masked in previews, 0m displayed in active ransack, and Bridge normalizes < 0 to null", () =>
        {
            string root = FindRepoRoot();
            var view = BuildCapturedCityView(isAbleToProduce: true, canBuyMoney: false, canBuyPop: false, canBuyInf: false);
            var preview = new NativeCombatQueryResponse
            {
                Succeeded = true,
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.RansackTargetsKind },
                RansackTargets = new RansackTargetsPreviewDto
                {
                    Targets = new()
                    {
                        new RansackTargetPreviewDto
                        {
                            TileIndex = 1, Column = 1, Row = 0, TargetEmpireIndex = Foe,
                            TargetType = "District", HealthRatioExact = 1m, ExtraHealthRatioExact = 0m - 1m
                        }
                    }
                }
            };
            string rendered = NativeCombatPreviewPanels.Format(view, preview);
            Assert(rendered.Contains("ExtraHealthRatio=`n/a`", StringComparison.Ordinal) &&
                   !rendered.Contains("ExtraHealthRatio=`-1`", StringComparison.Ordinal),
                $"NativeCombatPreviewPanels must mask negative ExtraHealthRatio:\n{rendered}");

            view.Military.ActiveRansacks.Add(new ActiveRansackDto
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 1, Column = 1, Row = 0,
                TargetType = "District", RemainingTurns = 2, InitialDuration = 3,
                HealthRatioExact = 1m, ExtraHealthRatioExact = 0m
            });
            string ops = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(ops.Contains("HP=100% (+0%)", StringComparison.Ordinal),
                $"ActiveRansack 0m fortification bar must display (+0%):\n{ops}");

            string extractor = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs"), Encoding.UTF8);
            string previews = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs"), Encoding.UTF8);
            Assert(extractor.Contains("rk.ExtraHealthRatio >= FixedPoint.Zero ? NativeValue.Exact(rk.ExtraHealthRatio) : null", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.CombatProps.cs must normalize negative ExtraHealthRatio to null.");
            Assert(previews.Contains("raw.ExtraHealthRatio >= FixedPoint.Zero ? NativeValue.Exact(raw.ExtraHealthRatio) : null", StringComparison.Ordinal),
                "CombatAndAirPreviews.cs must normalize negative ExtraHealthRatio to null.");
        });

        run("SR16-CG-3 (BattleEndRound + Anti-Loop): 5500ms timeout, fail-closed observer note, and non-repeating battle hints", () =>
        {
            string root = FindRepoRoot();
            string tac = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "TacticalOrders.cs"), Encoding.UTF8);
            string obs = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OwnEndRoundObserver.cs"), Encoding.UTF8);
            Assert(tac.Contains("order is OrderBattleEndRound || order is OrderBattleEndDeployment) ? 5500 : DefaultOrderTimeoutMs", StringComparison.Ordinal) &&
                   tac.Contains("timeoutMs: orderTimeoutMs", StringComparison.Ordinal),
                "TacticalOrders must grant 5500ms timeout for OrderBattleEndRound/OrderBattleEndDeployment.");
            Assert(obs.Contains("ticket.IsTimeout", StringComparison.Ordinal) &&
                   obs.Contains("ProcessOrderBattleEndRound recorded EndEmpireRound+UpdateBattleUnits after wait expired", StringComparison.Ordinal) &&
                   obs.Contains("ticket.ObservedEndRound=Cell;", StringComparison.Ordinal),
                "OwnEndRoundObserver must stay fail-closed on timeout while surfacing read-only recorded note.");

            var badPreview = new BattlePreviewDto { Succeeded = true, IsValid = false, EngineValid = false, IsFinished = false };
            var (code, text) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(badPreview);
            Assert(code == "BattlePreviewUnavailable" && text.Contains("Do not repeat this same preview", StringComparison.Ordinal),
                $"FormatBattlePreviewFailure must include anti-loop steer: {text}");

            var bView = BuildBattleView();
            bView.Military.ActiveBattles[0].Report.Units[0].ViewerTurn.IsTurnFinished = true;
            var finishedAround = LiveBattleCellPanel.ReadAsync(
                bView, Seat, Turn, "battle:99:unit:88:around", null,
                (_, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None,
                (_, _) => Task.FromResult<BattleTargetHighlights?>(null)).GetAwaiter().GetResult();
            Assert(!finishedAround.Succeeded && finishedAround.Feedback.Contains("Do not repeat :around", StringComparison.Ordinal),
                $"CanQuery==false :around must steer away from repeat: {finishedAround.Feedback}");

            var emptyChoices = LiveBattleChoices.ReadAsync(
                BuildBattleView(), Seat, Turn, new[] { "battle", "99", "unit", "88", "targets" }, "1",
                (_, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!emptyChoices.Succeeded && emptyChoices.Feedback.Contains("Do not repeat this same query on this same frame", StringComparison.Ordinal),
                $"LiveBattleChoices known==0 must include anti-loop steer: {emptyChoices.Feedback}");

            string bp = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "InspectionAndMetaToolHandler.BattlePreview.cs"), Encoding.UTF8);
            Assert(bp.Contains("OwnArmyOnlyRefusalNote(", StringComparison.Ordinal),
                "PreviewRefusalContext must preserve own-army note on stale/partial refusal replies.");
        });

        run("SR16-CG-4 (SR15-P1-3 + EnqueueDiag + Hygiene): Sync tuning, backoff, EnqueueDiag captured/lock checks, and EOL/BOM/purity", () =>
        {
            string root = FindRepoRoot();
            string sync = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs"), Encoding.UTF8);
            string late = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs"), Encoding.UTF8);
            string core = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs"), Encoding.UTF8);
            string diag = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.EnqueueDiag.cs"), Encoding.UTF8);

            Assert(sync.Contains("private const int SyncCaptureWaitMs = 5000;", StringComparison.Ordinal) &&
                   sync.Contains("if (Volatile.Read(ref _capturesInProgress) != 0)", StringComparison.Ordinal),
                "SnapshotSyncHook.cs must set SyncCaptureWaitMs=5000 and skip fallback while _capturesInProgress != 0.");
            Assert(late.Contains("private const int MaxSyncWorkItemsPerTick = 64;", StringComparison.Ordinal) &&
                   late.Contains("private const int MaxSyncWorkDrainBudgetMs = 50;", StringComparison.Ordinal) &&
                   late.Contains("caller=\" + callerTag + \", queueDepth=\" + qDepth", StringComparison.Ordinal),
                "SnapshotSyncHook.LateUpdate.cs must raise drain caps to 64/50ms and log caller/queueDepth.");
            Assert(core.Contains("int sleepMs = 8;", StringComparison.Ordinal) &&
                   core.Contains("if (sleepMs < 32) sleepMs *= 2;", StringComparison.Ordinal),
                "OrderExecutorCore.cs must use capped 8->16->32ms polling backoff.");
            Assert(diag.Contains("ProductionLocked", StringComparison.Ordinal) &&
                   diag.Contains("SettlementCaptured", StringComparison.Ordinal),
                "EnqueueDiag.cs must emit ProductionLocked / SettlementCaptured diagnostics.");

            string[] lfFiles =
            {
                "src/HumankindArena.CliHost/ActionAvailabilityDepositHelpers.cs",
                "src/HumankindArena.CliHost/DepositAvailability.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.ArmyActions.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs",
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.EnqueueDiag.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindLLMBridge/Orders/OwnEndRoundObserver.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveBattleCellPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveBattleChoices.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs",
                "src/HumankindArena.Orchestrator/Tests/SR16ConsolidatedGameplayTests.cs"
            };
            foreach (string rel in lfFiles) CheckFile(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), 1000, expectCrlf: false, checkPurity: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "ActionAvailabilityEvaluator.cs"), 1000, expectCrlf: true, checkPurity: true);
            // CombatAndAirPreviews.cs carries pre-existing bounds-check `(list.Data?.Length ?? 0)` at L126 (untouched).
            CheckFile(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs"), 1000, expectCrlf: true, checkPurity: false);
            CheckFile(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs"), 1000, expectCrlf: true, checkPurity: true);
        });
    }

    private static EmpireCompleteHumanView BuildCapturedCityView(bool isAbleToProduce, bool canBuyMoney, bool canBuyPop, bool canBuyInf)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, GameId = "sr16-g", LoadId = "sr16-l", BridgeVersion = ArenaRelease.Current,
                Turn = Turn, SandboxFrame = 500, IsAlive = true, WorldWidth = 10, WorldHeight = 10, NumberOfMajorEmpires = 4
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 100, ExploredTileCount = 2, VisibleTileCount = 2,
                ExploredTerritories = new() { new() { TerritoryIndex = 3, OwnerEmpireIndex = Seat, SettlementGuid = 1820UL } },
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 3, TerrainType = "Plain", VisibilityState = "LiveVisible" },
                    new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, TerrainType = "Plain", VisibilityState = "LiveVisible" }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 500f, InfluenceStock = 500f },
            Military = new MilitaryCompleteState()
        };
        v.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1820UL, Name = "Sidon", Status = "City", CityFlags = "Captured",
            IsAbleToProduce = isAbleToProduce, MainTerritoryIndex = 3, TileIndex = 0, Column = 0, Row = 0,
            AvailableConstructions = new()
            {
                new() { DefinitionName = "Extension_Base_Strategic02", IsAvailable = true, IsPositionable = true, ProductionCost = 23f }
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
                    CanBuyWithMoney = canBuyMoney, MoneyTotalExact = 81m, CanAffordMoney = canBuyMoney,
                    CanBuyWithPopulation = canBuyPop, PopulationCost = 1f, CanAffordPopulation = canBuyPop,
                    CanBuyWithInfluence = canBuyInf, InfluenceTotalExact = canBuyInf ? 40m : null, CanAffordInfluence = canBuyInf
                }
            }
        });
        return v;
    }

    private static EmpireCompleteHumanView BuildBattleView()
    {
        var v = BuildCapturedCityView(true, false, false, false);
        v.Military.ActiveBattles.Add(new()
        {
            BattleGuid = 99UL, BattleState = "ContenderRound", IsFinished = false,
            CurrentRound = 1, MaximumRoundCount = 3, AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe, EmpirePlayingIndex = Seat,
            ViewerTurn = new()
            {
                EmpireIndex = Seat, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                OwnContenderVerified = true, PlayerControlEnabled = true, BattleState = "ContenderRound",
                ForceAIControl = false, CurrentTurn = 0, VisibleArenaTiles = new() { 0, 1 }
            },
            BattleUnits = new()
            {
                new() { EmpireIndex = Seat, OwnBattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0, IsVisibleToViewer = true },
                new() { EmpireIndex = Foe, TileIndex = 1, Column = 1, Row = 0, IsVisibleToViewer = true }
            },
            Report = new()
            {
                Available = true, RoundCount = 1, AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe,
                Units = new()
                {
                    new()
                    {
                        EmpireIndex = Seat, UnitGuid = 44UL, BattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0,
                        HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true,
                        ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false }
                    },
                    new()
                    {
                        EmpireIndex = Foe, UnitGuid = 0UL, BattleUnitGuid = 0UL, TileIndex = 1, Column = 1, Row = 0,
                        HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true
                    }
                }
            }
        });
        return v;
    }

    private static void CheckFile(string path, int maxLines, bool expectCrlf, bool checkPurity)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = text.Split("\r\n").Length - 1;
        int loneLf = text.Count(c => c == '\n') - crlf;
        if (expectCrlf) Assert(loneLf == 0, $"{Path.GetFileName(path)} must stay pure CRLF (found {loneLf} lone LF).");
        else Assert(crlf == 0, $"{Path.GetFileName(path)} must stay pure LF (found {crlf} CRLF).");
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int lines = normalized.Split('\n').Length - (normalized.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lines <= maxLines, $"{Path.GetFileName(path)} has {lines} lines (cap {maxLines}).");
        string code = Regex.Replace(text, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/", m => m.Groups[1].Success ? "\"\"" : string.Empty);
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        Assert(depth == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        if (checkPurity)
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
        if (!condition) throw new InvalidOperationException("SR16-ConsolidatedGameplay assertion failed: " + message);
    }
}
