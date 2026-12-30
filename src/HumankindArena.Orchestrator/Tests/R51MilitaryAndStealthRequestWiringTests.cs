using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    /// <summary>
    /// R51: Verifies every player-safe military, combat, air, siege, fortification, stealth, and
    /// war-score native Request route is wired, discoverable, seat-isolated, and FoW-safe, and that
    /// raw <c>RequestTerritoryStealthDetection</c> stays intentionally unwired (FoW-unsafe).
    /// </summary>
    internal static void RunR51MilitaryAndStealthRequestWiringTests(Action<string, Action> run)
    {
        static EmpireCompleteHumanView BuildR51View(int frame = 101)
        {
            var v = Batch2BaseView(0);
            var m = v.Meta;
            m.BridgeVersion = ArenaRelease.Current;
            m.WorldWidth = 20;
            m.WorldHeight = 10;
            m.WorldSeed = null;
            m.IsAlive = true;
            m.GameId = "r51-game";
            m.LoadId = "r51-load";
            m.Turn = 61;
            m.SandboxFrame = frame;
            m.EmpireGuid = 205UL;
            m.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
            };
            v.EraAndCulture.CurrentEraIndex = 2;
            v.EraAndCulture.CurrentEraName = "Era";
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 3, Claimed = false, OwnerEmpireIndex = -1, AdminCenterTileIndex = -1 },
                new() { TerritoryIndex = 4, Claimed = true, OwnerEmpireIndex = 1, AdminCenterTileIndex = 44, SettlementGuid = 9UL },
                new() { TerritoryIndex = 5, Claimed = true, OwnerEmpireIndex = 0, AdminCenterTileIndex = 45, SettlementGuid = 101UL },
                new() { TerritoryIndex = 6, Claimed = true, OwnerEmpireIndex = 1, AdminCenterTileIndex = 46, SettlementGuid = 12UL }
            };
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TerritoryIndex = 3, TileIndex = 31, Column = 11, Row = 1, VisibilityState = "ExploredFogged" },
                new() { TerritoryIndex = 4, TileIndex = 44, Column = 4, Row = 2, VisibilityState = "LiveVisible", VisibleDistrictGuid = 202UL },
                new() { TerritoryIndex = 5, TileIndex = 45, Column = 5, Row = 2, VisibilityState = "ExploredFogged" },
                new() { TerritoryIndex = 6, TileIndex = 46, Column = 6, Row = 2, VisibilityState = "ExploredFogged" }
            };
            v.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 101UL,
                    Name = "HomeCity",
                    Status = "City",
                    MainTerritoryIndex = 5,
                    AttachedTerritoryIndices = new List<int> { 5 },
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = 201UL, DefinitionName = "Extension_Wall", IsFortified = true, TileIndex = 45, Column = 5, Row = 2 }
                    }
                }
            };
            v.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 501UL,
                    OwnerEmpireIndex = 0,
                    TileIndex = 45,
                    Column = 5,
                    Row = 2,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 601UL, DefinitionName = "Unit_Spearman", HealthRatio = 1f }
                    }
                }
            };
            v.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 999UL,
                    OwnerEmpireIndex = 1,
                    TileIndex = 44,
                    Column = 4,
                    Row = 2
                }
            };
            v.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new()
                {
                    SquadronGuid = 701UL,
                    OwnerEmpireIndex = 0,
                    TileIndex = 45,
                    Column = 5,
                    Row = 2,
                    UnitCount = 1,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 711UL, DefinitionName = "Unit_Biplane", HealthRatio = 1f }
                    }
                }
            };
            v.Military.ActiveInfiltrations = new List<ActiveInfiltrationDto>
            {
                new()
                {
                    ArmyGuid = 501UL,
                    ArmyEmpireIndex = 0,
                    TileIndex = 44,
                    Column = 4,
                    Row = 2,
                    InfiltrationType = "WatchCity"
                }
            };
            v.Military.ActiveTradeThefts = new List<ActiveTradeTheftDto>
            {
                new()
                {
                    AllocationVerified = true,
                    StealerEmpireIndex = 0,
                    TileIndex = 45,
                    Column = 5,
                    Row = 2,
                    IsStealing = true
                }
            };
            return v;
        }

        run("R51-1: Every player-safe military/stealth/war/fortification selector parses cleanly with zero orphan CombatPreviewChecks kinds", () =>
        {
            var v = BuildR51View();

            var combatCases = new (string Tab, string Selector, string ExpectedKind)[]
            {
                ("military", "battle:901:retreat", CombatPreviewChecks.RetreatKind),
                ("military", "battle:901:instant", CombatPreviewChecks.InstantBattleKind),
                ("military", "battle:901:join:501:44", CombatPreviewChecks.JoinBattleKind),
                ("military", "patrol:701", CombatPreviewChecks.SquadronPatrolKind),
                ("military", "airport:501:45:44", CombatPreviewChecks.UseAirportKind),
                ("military", "ransack:501:4", CombatPreviewChecks.RansackTargetsKind),
                ("military", "infiltrate:501:4", CombatPreviewChecks.InfiltrationCandidatesKind),
                ("military", "infiltrate_fx:active:501", CombatPreviewChecks.InfiltrationEffectsKind),
                ("military", "stealth:501", CombatPreviewChecks.StealthRegenKind),
                ("military", "stealth:squadron:701", CombatPreviewChecks.StealthRegenKind),
                ("military", "stealth_detection:4", CombatPreviewChecks.TerritoryStealthKind),
                ("territories", "stealth:4", CombatPreviewChecks.TerritoryStealthKind),
                ("military", "cut_forest:501", CombatPreviewChecks.CutForestKind),
                ("military", "anti_air:5", CombatPreviewChecks.AntiAirKind),
                ("military", "anti_air:4:1", CombatPreviewChecks.AntiAirKind),
                ("military", "ransack_trade:44", CombatPreviewChecks.RansackTradeNodeKind),
                ("military", "steal_target:501:4", CombatPreviewChecks.StealTargetKind),
                ("military", "leech:501:4", CombatPreviewChecks.LeechTargetsKind),
                ("military", "stealing_trade:army:501", CombatPreviewChecks.StealingTradeKind),
                ("military", "manipulated:101", CombatPreviewChecks.ManipulatedStatusKind),
                ("military", "nuclear:701", CombatPreviewChecks.NuclearReadinessKind)
            };

            var coveredKinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (tab, selector, expectedKind) in combatCases)
            {
                Assert(LiveCombatPreviewPanel.TryParseSelector(tab, selector, v, out var req) &&
                       req != null && req.Kind == expectedKind,
                    $"Selector ({tab}, {selector}) failed to parse as {expectedKind}.");
                coveredKinds.Add(expectedKind);
            }

            // Every CombatPreviewChecks kind except intentionally blocked TerritoryStealthBreakdownKind must be reachable.
            string[] allCombatKinds =
            {
                CombatPreviewChecks.RetreatKind,
                CombatPreviewChecks.InstantBattleKind,
                CombatPreviewChecks.JoinBattleKind,
                CombatPreviewChecks.SquadronPatrolKind,
                CombatPreviewChecks.UseAirportKind,
                CombatPreviewChecks.RansackTargetsKind,
                CombatPreviewChecks.InfiltrationCandidatesKind,
                CombatPreviewChecks.InfiltrationEffectsKind,
                CombatPreviewChecks.StealthRegenKind,
                CombatPreviewChecks.TerritoryStealthKind,
                CombatPreviewChecks.CutForestKind,
                CombatPreviewChecks.AntiAirKind,
                CombatPreviewChecks.RansackTradeNodeKind,
                CombatPreviewChecks.StealTargetKind,
                CombatPreviewChecks.LeechTargetsKind,
                CombatPreviewChecks.StealingTradeKind,
                CombatPreviewChecks.ManipulatedStatusKind,
                CombatPreviewChecks.NuclearReadinessKind
            };
            foreach (string kind in allCombatKinds)
                Assert(coveredKinds.Contains(kind), $"Orphan CombatPreviewChecks kind not reachable: {kind}");

            // Empire-backed military routes (including newly exposed military fortification breakdown).
            Assert(LiveEmpirePreviewPanel.TryParseSelector("military", "101:fortification:201", out var fortMil) &&
                   fortMil?.Kind == EmpirePreviewChecks.FortificationBreakdownKind &&
                   fortMil.SettlementGuid == 101UL && fortMil.DistrictGuid == 201UL,
                "military <cityId>:fortification:<districtGuid> must parse as FortificationBreakdownKind.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:fortification:201", out var fortCity) &&
                   fortCity?.Kind == EmpirePreviewChecks.FortificationBreakdownKind,
                "cities <cityId>:fortification:<districtGuid> must remain supported.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("military", "unit_props:601", out var up) &&
                   up?.Kind == EmpirePreviewChecks.UnitPropertiesKind,
                "military unit_props:<unitId> must parse.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("military", "unit_def:Unit_Spearman:101", out var ud) &&
                   ud?.Kind == EmpirePreviewChecks.UnitPropertiesKind,
                "military unit_def:<defName>[:<cityId>] must parse.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("military", "veterancy:601", out var uv) &&
                   uv?.Kind == EmpirePreviewChecks.UnitVeterancyKind,
                "military veterancy:<unitId> must parse.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("military", "status_fx:501", out var sf) &&
                   sf?.Kind == EmpirePreviewChecks.StatusEffectsKind,
                "military status_fx:<guid> must parse.");

            // Diplomacy-tab military/war routes & static military selectors.
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("1:warscore", out int wsPeer, out string wsKind) &&
                   wsPeer == 1 && wsKind == WarDiplomacyDetailChecks.WarScoreKind,
                "diplomacy <peer>:warscore must parse.");
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("1:shared_units", out int suPeer, out string suKind) &&
                   suPeer == 1 && suKind == LiveDiplomacyDetailsPanel.SharedUnitsKind,
                "diplomacy <peer>:shared_units must parse.");
            Assert(EnginePanelInspector.TryParseArmyActionsSelector("army_actions:501", v, out ulong aaGuid, out _) && aaGuid == 501UL,
                "military army_actions:<armyId> must parse.");
            Assert(EnginePanelInspector.IsRecognizedStaticMilitarySelector("previews") &&
                   EnginePanelInspector.IsMilitaryNativePreviewsSelector("PREVIEWS"),
                "military targetId='previews' must be recognized.");
        });

        run("R51-2: military stealth_detection and fortification routes preserve strict FoW, own-only, and Stealth52 guards", () =>
        {
            var v = BuildR51View();
            int combatCalls = 0;
            Task<NativeCombatQueryResponse?> CombatCall(NativeCombatQueryRequest q, EmpireCompleteHumanView _, CancellationToken ct)
            {
                combatCalls++;
                return Task.FromResult<NativeCombatQueryResponse?>(new NativeCombatQueryResponse
                {
                    Selection = q,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    SandboxFrame = 102,
                    TerritoryStealth = new TerritoryStealthPreviewDto
                    {
                        TerritoryIndex = q.TerritoryIndex!.Value,
                        EmpireDetectionDisplay = "0",
                        HostileDetectionDisplay = "13",
                        DetectionDisplaySource = "FormatUtils.FormatMilitaryStat",
                        HostileDetectionKnownEmpireIndex = 1,
                        KnownEmpireDetections = new List<EmpireStealthDetectionDto>
                        {
                            new() { EmpireIndex = 1, DetectionDisplay = "12", DetectionDisplaySource = "FormatUtils.FormatAmount" }
                        }
                    }
                });
            }

            // Invalid syntax rejected before dispatch.
            Assert(!LiveCombatPreviewPanel.TryParseSelector("military", "stealth_detection:-1", out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "stealth_detection:4:extra", out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "stealth_detection:abc", out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "stealth_breakdown:4", out _),
                "Malformed stealth_detection and raw stealth_breakdown must never parse on military.");

            // Unexplored territory (9) and fogged foreign claimed territory (6) must reject with 0 Bridge calls.
            var unexp = LiveCombatPreviewPanel.ReadAsync(v, 0, 61, "military", "stealth_detection:9", null, CombatCall, CancellationToken.None).GetAwaiter().GetResult();
            var foggedForeign = LiveCombatPreviewPanel.ReadAsync(v, 0, 61, "military", "stealth_detection:6", null, CombatCall, CancellationToken.None).GetAwaiter().GetResult();
            Assert(combatCalls == 0 && !unexp.Succeeded && !foggedForeign.Succeeded,
                "stealth_detection on unexplored or fogged foreign territory must fail closed before calling Bridge.");

            // Visible foreign pin (4) succeeds with UI-rounded labels only.
            var okPin = LiveCombatPreviewPanel.ReadAsync(v, 0, 61, "military", "stealth_detection:4", null, CombatCall, CancellationToken.None).GetAwaiter().GetResult();
            Assert(combatCalls == 1 && okPin.Succeeded && okPin.TargetKey == "military" &&
                   okPin.Feedback.Contains("Your detection (UI): 0", StringComparison.Ordinal) &&
                   okPin.Feedback.Contains("Hostile detection (UI): 13", StringComparison.Ordinal) &&
                   !okPin.Feedback.Contains("Exact", StringComparison.Ordinal),
                $"military stealth_detection:4 failed:\n{okPin.Feedback}");

            // Fortification route on military rejects malformed & foreign IDs without invoking Bridge.
            Assert(!LiveEmpirePreviewPanel.TryParseSelector("military", "0:fortification:201", out _) &&
                   !LiveEmpirePreviewPanel.TryParseSelector("military", "101:fortification:0", out _),
                "Zero settlement/district IDs must not parse for military fortification.");
            int empCalls = 0;
            Task<NativeEmpireQueryResponse?> EmpCall(NativeEmpireQueryRequest q, EmpireCompleteHumanView _, CancellationToken ct)
            {
                empCalls++;
                return Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    SandboxFrame = 102,
                    FortificationBreakdown = new FortificationBreakdownPreviewDto
                    {
                        SettlementGuid = q.SettlementGuid!.Value,
                        DistrictGuid = q.DistrictGuid!.Value
                    }
                });
            }
            var foreignFort = LiveEmpirePreviewPanel.ReadAsync(v, 0, 61, "military", "9:fortification:202", null, EmpCall, CancellationToken.None).GetAwaiter().GetResult();
            Assert(empCalls == 0 && !foreignFort.Succeeded && foreignFort.ErrorCode == "EmpirePreviewOutOfScope",
                "Foreign settlement fortification breakdown on military must fail closed with 0 Bridge calls.");
            var ownFort = LiveEmpirePreviewPanel.ReadAsync(v, 0, 61, "military", "101:fortification:201", null, EmpCall, CancellationToken.None).GetAwaiter().GetResult();
            Assert(empCalls == 1 && ownFort.Succeeded && ownFort.TargetKey == "military",
                $"Own city fortification breakdown on military failed:\n{ownFort.Feedback}");
        });

        run("R51-3: Discovery panels, tool schema (<1450 chars), and unwired RequestTerritoryStealthDetection isolation", () =>
        {
            var v = BuildR51View();

            string overview = EnginePanelInspector.InspectPanel(v, "military", null);
            string[] overviewTokens =
            {
                "\"previews\"",
                "\"actions:army:<armyId>|squadron:<sqId>\"",
                "\"range:<armyId>:<maxTurns>\"",
                "\"ransack_trade:<tile>\"",
                "\"infiltrate_fx:active:<armyId>|<armyId>[:<unitId>]:<type>:<tile>\"",
                "\"steal_target:<armyId>:<terr>\"",
                "\"leech:<armyId>:<terr>\"",
                "\"stealing_trade:army:<armyId>|<infoIdx>\"",
                "\"manipulated:<cityId>\"",
                "\"stealth_detection:<terr>\"",
                "\"<cityId>:fortification:<districtGuid>\"",
                "\"unit_def:<defName>[:<cityId>]\"",
                "\"nuclear:<sqId>[:x,y]\"",
                "\"unit_props:<strategicUnitId>\" (live bridge) | \"veterancy:<strategicUnitId>\" (live bridge; strategic OwnArmies ID, not tactical [bu=<id>])"
            };
            foreach (string token in overviewTokens)
                Assert(overview.Contains(token, StringComparison.Ordinal),
                    $"Military overview Native Previews missing '{token}':\n{overview}");

            string catalog = EnginePanelInspector.InspectPanel(v, "military", "previews");
            string[] requiredRequests =
            {
                "RequestAntiAirStrengthBreakdown", "RequestArmyAction", "RequestArmyUnitsAction",
                "RequestAvailableCutForest", "RequestBattleArea", "RequestDistrictFortificationBreakdownEvaluation",
                "RequestInfiltrationActionsCandidates", "RequestInfiltrationEffects", "RequestJoinBattleAvailability",
                "RequestLeechTargetsOnTerritory", "RequestManipulatedStatusEffects", "RequestPathfindAsync",
                "RequestRansackTargetsOnTerritory", "RequestRansackTradeNodePreview", "RequestSharedUnitsInfo",
                "RequestSquadronPatrolFailures", "RequestStealTargetOnTerritory", "RequestStealingTradeBreakdown",
                "RequestUnitPropertiesEvaluation", "RequestUseAirportFailures", "RequestVeterancyEvaluation",
                "RequestWarScoreBreakdown", "StealthTerritoryDetectionDetailsRequest", "RequestTerritoryStealthDetection"
            };
            foreach (string reqName in requiredRequests)
                Assert(catalog.Contains(reqName, StringComparison.Ordinal),
                    $"military/previews catalog missing '{reqName}'.");
            Assert(catalog.Contains("army_actions:501", StringComparison.Ordinal) &&
                   catalog.Contains("101:fortification:201", StringComparison.Ordinal) &&
                   catalog.Contains("patrol:701", StringComparison.Ordinal) &&
                   catalog.Contains("infiltrate_fx:active:501", StringComparison.Ordinal) &&
                   catalog.Contains("stealing_trade:army:501", StringComparison.Ordinal) &&
                   !catalog.Contains("999", StringComparison.Ordinal),
                $"military/previews must emit strictly own ready-to-call examples without foreign army IDs:\n{catalog}");

            string err = EnginePanelInspector.FormatUnknownMilitarySelectorError("bogus");
            foreach (string tok in new[] { "previews", "cut_forest:", "infiltrate:", "infiltrate_fx:", "steal_target:", "leech:", "stealing_trade:", "manipulated:", "ransack_trade:", "patrol:", "airport:", "stealth_detection:", "fortification:", "unit_props:", "unit_def:", "veterancy:" })
                Assert(err.Contains(tok, StringComparison.Ordinal),
                    $"FormatUnknownMilitarySelectorError missing '{tok}':\n{err}");

            // Schema length guard preserved from R30 (< 1450 chars).
            var pal = TurnToolCatalog.EvaluateDynamicPalette(v, new HashSet<string>());
            int vpIdx = pal.ActiveToolNames.IndexOf("view_panel");
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(pal.OpenAiTools[vpIdx]));
            string desc = doc.RootElement.GetProperty("function").GetProperty("parameters")
                .GetProperty("properties").GetProperty("targetId").GetProperty("description").GetString() ?? string.Empty;
            Assert(desc.Contains("operations|previews", StringComparison.Ordinal) &&
                   desc.Contains("veterancy:<strategicUnitId> (live bridge; XP/Veterancy snapshot on unit:<id>)", StringComparison.Ordinal) &&
                   desc.Length < 1450,
                $"view_panel targetId description violated R30/R51 constraints (len={desc.Length}): {desc}");

            // Confirm Bridge keeps TerritoryStealthBreakdownKind blocked and never constructs RequestTerritoryStealthDetection.
            string root = TestProjectRoot;
            string combatPreviewsSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs"));
            Assert(combatPreviewsSrc.Contains("case CombatPreviewChecks.TerritoryStealthBreakdownKind:", StringComparison.Ordinal) &&
                   combatPreviewsSrc.Contains("return CombatPreviewFail(q,\"OutOfScope\");", StringComparison.Ordinal),
                "CombatAndAirPreviews.cs must keep TerritoryStealthBreakdownKind blocked OutOfScope.");
            foreach (string cs in Directory.GetFiles(Path.Combine(root, "src", "HumankindLLMBridge"), "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(cs);
                Assert(!src.Contains("new RequestTerritoryStealthDetection", StringComparison.Ordinal),
                    $"Bridge must not construct FoW-unsafe RequestTerritoryStealthDetection in {cs}.");
            }
        });
    }
}
