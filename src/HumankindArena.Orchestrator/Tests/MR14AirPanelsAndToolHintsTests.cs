using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-14 Beta verification suite:
/// - MR04 P2-3 parity: MilitaryNativeBreakdownPanel emits AirportSpawnSites / ExtraBuiltCityAirports
///   (never CityAirports= / ExtraCityAirports=) and MilitaryAndDiplomacyPanels notes embarked stacks in Ground.
/// - AirMissionReceipt &amp; FieldOperationEvidence polish: IsLockedByAirStrike alone stays PendingOrUnverified,
///   secondary proof notes ongoing lock and guards duplicate before-roster IDs, and use_airport reports
///   destination tile coordinates and factual MP delta (standalone + auto-merge) while rejecting null unit GUIDs.
/// - MR13 P2-4 &amp; MR13b P2-2 UX hints: view_panel(tab='battle') rejection keeps 19 tabs and points to
///   tab='military' + battle:&lt;battleGuid&gt;; merge_liberate and combat_siege_air offline hints fail closed;
///   Confirmation control lock and read_manual / PlayerTrial pagination distinguish chapter pages from tool rounds.
/// </summary>
public static class MR14AirPanelsAndToolHintsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR14-Beta-1: MilitaryNativeBreakdownPanel AirportSpawnSites / ExtraBuiltCityAirports parity and MilitaryAndDiplomacyPanels embarked Ground note", () =>
        {
            var view = BuildBaseView(seat: 0, width: 50, height: 30, turn: 160, frame: 700);
            int nativeAeroTile = 4 * 50 + 5;
            int nativePortTile = 6 * 50 + 8;
            int extraPortTile = 10 * 50 + 12;
            view.Military.AirportTileIndices.Add(nativeAeroTile);
            view.Military.AirportTileIndices.Add(nativePortTile);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1201UL,
                Name = "AeroHub",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 30001UL, DefinitionName = "Extension_Base_Airfield", TileIndex = nativeAeroTile, Status = "Normal" },
                    new() { DistrictGuid = 30002UL, DefinitionName = "Extension_Base_Airport", TileIndex = nativePortTile, Status = "Normal" },
                    new() { DistrictGuid = 30003UL, DefinitionName = "Extension_Base_Airport", TileIndex = extraPortTile, Status = "Normal" }
                }
            });

            string counts = EnginePanelInspector.FormatAirInfrastructureCounts(view);
            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(counts == "Aerodromes=`1`, AirportSpawnSites=`1`, ExtraBuiltCityAirports=`1`" &&
                   !Regex.IsMatch(counts, @"\bCityAirports=") &&
                   !Regex.IsMatch(counts, @"\bExtraCityAirports=") &&
                   milOverview.Contains(counts, StringComparison.Ordinal) &&
                   !Regex.IsMatch(milOverview, @"\bCityAirports=") &&
                   !Regex.IsMatch(milOverview, @"\bExtraCityAirports=") &&
                   airPanel.Contains("AirportSpawnSites (1)", StringComparison.Ordinal) &&
                   airPanel.Contains("districtGuid=30003", StringComparison.Ordinal) &&
                   !Regex.IsMatch(airPanel, @"\bCityAirports=") &&
                   !Regex.IsMatch(airPanel, @"\bExtraCityAirports="),
                $"Airport wording parity failed.\nCounts: {counts}\nOverview:\n{milOverview}\nAir:\n{airPanel}");

            // Embarked land stack adds factual Ground domain note; inland-only omits it.
            view.Military.GroundCombatStrength = 224f;
            view.Military.NavalCombatStrength = 40f;
            view.Military.AerialCombatStrength = 0f;
            int waterTile = 2 * 50 + 3;
            int inlandTile = 8 * 50 + 8;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = waterTile, Column = 3, Row = 2, IsWater = true, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = inlandTile, Column = 8, Row = 8, IsWater = false, VisibilityState = "LiveVisible" });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4001UL, OwnerEmpireIndex = 0, TileIndex = waterTile, Column = 3, Row = 2, TerritoryIndex = 1,
                State = "Idle", CombatStrength = 24f, MovementSpeed = 3f, HealthRatio = 1f, IsOnWater = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 4002UL, DefinitionName = "LandUnit_Era3_Common_Pikemen", HealthRatio = 1f, MovementRatio = 1f, IsEmbarked = true } }
            });
            string withEmbarked = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(withEmbarked.Contains("Ground=224, Naval=40, Air=0 (native domain totals; embarked land stacks are folded into Ground)", StringComparison.Ordinal),
                $"Embarked Ground note missing:\n{withEmbarked}");

            view.Military.OwnArmies[0].TileIndex = inlandTile;
            view.Military.OwnArmies[0].Column = 8;
            view.Military.OwnArmies[0].Row = 8;
            view.Military.OwnArmies[0].IsOnWater = false;
            view.Military.OwnArmies[0].Units[0].IsEmbarked = false;
            string inlandOnly = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(!inlandOnly.Contains("folded into Ground", StringComparison.Ordinal),
                $"Inland-only overview must omit embarked Ground note:\n{inlandOnly}");

            // Null AirportTileIndices fails closed to unknown.
            view.Military.AirportTileIndices = null!;
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(view) == "Aerodromes=`unknown`, AirportSpawnSites=`unknown`",
                "Null AirportTileIndices must render unknown.");
        });

        run("MR14-Beta-2: AirMissionReceipt secondary lock note & duplicate-roster safety + use_airport destination tile & MP-delta evidence", () =>
        {
            static EmpireCompleteHumanView BuildAirView(int frame, bool locked = false, decimal? mp = 1.0m, bool dupBefore = false)
            {
                var v = BuildBaseView(seat: 1, width: 20, height: 10, turn: 120, frame: frame);
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2, Column = 2, Row = 0, VisibilityState = "LiveVisible" });
                var units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 71UL, DefinitionName = "AirUnit_Era6_Fighter", HealthRatio = 1f,
                        MovementRatioExact = mp, MovementRatio = mp.HasValue ? (float)mp.Value : null,
                        Operations = new UnitOperationsDto { FlightState = locked ? "OnMission" : "Idle" }
                    },
                    new()
                    {
                        UnitGuid = dupBefore ? 71UL : 72UL, DefinitionName = "AirUnit_Era6_Fighter", HealthRatio = 1f,
                        MovementRatioExact = mp, MovementRatio = mp.HasValue ? (float)mp.Value : null,
                        Operations = new UnitOperationsDto { FlightState = locked ? "OnMission" : "Idle" }
                    }
                };
                v.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = 700UL, OwnerEmpireIndex = 1, TileIndex = 5, Column = 5, Row = 0,
                    OwnRosterVerified = true, IsLockedByAirStrike = locked, IsLockedByBattle = false,
                    SquadronState = locked ? "OnMission" : "Idle", UnitCount = units.Count, Units = units
                });
                return v;
            }

            var airCmd = new GameActionCommandDto
            {
                ActionId = "mr14-air-1", ActionType = "air_strike",
                Parameters = new() { ["squadronGuid"] = "700", ["unitGuids"] = "71,72", ["tileIndex"] = "2" }
            };
            var airTicket = new GameActionResultDto
            {
                ActionId = "mr14-air-1", ActionType = "air_strike", Succeeded = true,
                OrderType = "OrderCreateAirStrike", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };

            // IsLockedByAirStrike=true alone without MP/HP/loss/target delta stays PendingOrUnverified.
            var lockOnly = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, airCmd, airTicket, BuildAirView(500), BuildAirView(501, locked: true, mp: 1.0m));
            Assert(lockOnly.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   lockOnly.Feedback.Contains("Do not resubmit automatically", StringComparison.Ordinal),
                $"IsLockedByAirStrike alone must remain PendingOrUnverified, got {lockOnly.Outcome}: {lockOnly.Feedback}");

            // MP drop while IsLockedByAirStrike=true without a matching strike report stays PendingOrUnverified (SR-15 P0-03 / N04) and discloses lock + per-unit MP delta.
            var mpDroppedLocked = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, airCmd, airTicket, BuildAirView(500), BuildAirView(501, locked: true, mp: 0.25m));
            Assert(mpDroppedLocked.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   mpDroppedLocked.Feedback.Contains("NativeAccepted=Valid/Valid", StringComparison.Ordinal) &&
                   mpDroppedLocked.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   mpDroppedLocked.Feedback.Contains("ObservedMpSpent=71:1->0.25(spent=0.75),72:1->0.25(spent=0.75)", StringComparison.Ordinal) &&
                   mpDroppedLocked.Feedback.Contains("squadron still locked by air strike", StringComparison.Ordinal) &&
                   mpDroppedLocked.Feedback.Contains("Do not resubmit automatically", StringComparison.Ordinal),
                $"MP-drop without target-bound report must stay PendingOrUnverified with N04 details, got {mpDroppedLocked.Outcome}: {mpDroppedLocked.Feedback}");

            // Duplicate unit GUID in beforeSq must fail closed without throwing.
            var dupRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, airCmd, airTicket, BuildAirView(500, dupBefore: true), BuildAirView(501, locked: false, mp: 0.25m));
            Assert(dupRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Duplicate beforeSq unit GUID must fail closed, got {dupRes.Outcome}: {dupRes.Feedback}");

            // use_airport: standalone arrival reports destination tile + (x,y) + MP consumed / unchanged / unknown.
            static ArmyCompleteState MakeLiftArmy(ulong armyGuid, int tile, int width, decimal? mp, params ulong?[] unitGuids) => new()
            {
                ArmyGuid = armyGuid, OwnerEmpireIndex = 1, TileIndex = tile, Column = tile % width, Row = tile / width,
                UnitsTotalCount = unitGuids.Length,
                OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true },
                Units = unitGuids.Select(id => new UnitCompleteState
                {
                    UnitGuid = id, HealthRatio = 1f,
                    MovementRatioExact = mp, MovementRatio = mp.HasValue ? (float)mp.Value : null
                }).ToList()
            };

            var liftCmd = new GameActionCommandDto
            {
                ActionId = "mr14-lift-1", ActionType = "use_airport",
                Parameters = new() { ["armyGuid"] = "500", ["tileIndex"] = "25" }
            };
            var liftTicket = new GameActionResultDto
            {
                ActionId = "mr14-lift-1", ActionType = "use_airport", Succeeded = true,
                OrderType = "OrderUseAirport", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };

            (EmpireCompleteHumanView Before, EmpireCompleteHumanView After) LiftPair(
                decimal? beforeMp, decimal? afterMp, bool autoMerge = false, ulong? nullGuid = 5002UL)
            {
                var b = BuildBaseView(seat: 1, width: 20, height: 10, turn: 120, frame: 800);
                var a = BuildBaseView(seat: 1, width: 20, height: 10, turn: 120, frame: 805);
                foreach (var v in new[] { b, a })
                {
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" });
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 25, Column = 5, Row = 1, VisibilityState = "LiveVisible" });
                }
                b.Military.OwnArmies.Add(MakeLiftArmy(500UL, 5, 20, beforeMp, 5001UL, nullGuid));
                if (autoMerge)
                {
                    b.Military.OwnArmies.Add(MakeLiftArmy(600UL, 25, 20, 1.0m, 6001UL));
                    a.Military.OwnArmies.Add(MakeLiftArmy(600UL, 25, 20, afterMp, 6001UL, 5001UL, nullGuid));
                }
                else
                {
                    a.Military.OwnArmies.Add(MakeLiftArmy(500UL, 25, 20, afterMp, 5001UL, nullGuid));
                }
                return (b, a);
            }

            var (lb1, la1) = LiftPair(1.0m, 0.0m);
            var liftConsumed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, liftCmd, liftTicket, lb1, la1);
            Assert(liftConsumed.Outcome == OrderOutcomeKind.Applied &&
                   liftConsumed.Feedback.Contains("destination tile 25 (5,1)", StringComparison.Ordinal) &&
                   liftConsumed.Feedback.Contains("MP consumed", StringComparison.Ordinal),
                $"use_airport consumed MP diagnostic mismatch: {liftConsumed.Feedback}");

            var (lb2, la2) = LiftPair(1.0m, 1.0m);
            var liftUnchanged = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, liftCmd, liftTicket, lb2, la2);
            Assert(liftUnchanged.Outcome == OrderOutcomeKind.Applied &&
                   liftUnchanged.Feedback.Contains("destination tile 25 (5,1)", StringComparison.Ordinal) &&
                   liftUnchanged.Feedback.Contains("MP unchanged", StringComparison.Ordinal),
                $"use_airport unchanged MP diagnostic mismatch: {liftUnchanged.Feedback}");

            var (lb3, la3) = LiftPair(null, null, autoMerge: true);
            var liftMerge = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, liftCmd, liftTicket, lb3, la3);
            Assert(liftMerge.Outcome == OrderOutcomeKind.Applied &&
                   liftMerge.Feedback.Contains("destination tile 25 (5,1)", StringComparison.Ordinal) &&
                   liftMerge.Feedback.Contains("merged into own army 600", StringComparison.Ordinal) &&
                   liftMerge.Feedback.Contains("MP delta unknown", StringComparison.Ordinal),
                $"use_airport auto-merge diagnostic mismatch: {liftMerge.Feedback}");

            var (lb4, la4) = LiftPair(1.0m, 0.0m, nullGuid: null);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, liftCmd, liftTicket, lb4, la4).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "use_airport with null unit GUID must fail closed.");
        });

        run("MR14-Beta-3: view_panel(tab='battle') stays rejected (19 tabs) with actionable military battle:<battleGuid> hint", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 80, frame: 300);
            Assert(EnginePanelInspector.ViewPanelTabs.Length == 19 &&
                   !EnginePanelInspector.ViewPanelTabs.Contains("battle", StringComparer.OrdinalIgnoreCase),
                $"ViewPanelTabs must remain pinned at 19 without 'battle', got {EnginePanelInspector.ViewPanelTabs.Length}.");

            string lower = EnginePanelInspector.InspectPanel(view, "battle", null);
            string upper = EnginePanelInspector.InspectPanel(view, "BATTLE", null);
            string other = EnginePanelInspector.InspectPanel(view, "bogus_tab", null);

            Assert(lower.Contains("Unknown tab `battle`.", StringComparison.Ordinal) &&
                   lower.Contains("tab='military'", StringComparison.Ordinal) &&
                   lower.Contains("battle:<battleGuid>", StringComparison.Ordinal) &&
                   upper.Contains("Unknown tab `BATTLE`.", StringComparison.Ordinal) &&
                   upper.Contains("tab='military'", StringComparison.Ordinal) &&
                   other.Contains("Unknown tab `bogus_tab`.", StringComparison.Ordinal) &&
                   !other.Contains("battle:<battleGuid>", StringComparison.Ordinal),
                $"Unexpected tab='battle' rejection hints:\nlower={lower}\nupper={upper}\nother={other}");
        });

        run("MR14-Beta-4: merge_liberate and combat_siege_air offline hints fail closed with zero fabricated preview data", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 140, frame: 500);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL, Name = "Capitol", Status = "City", Column = 4, Row = 4, TileIndex = 84
            });
            var ctx = new ToolSessionContext(140, 0, new(), null!, new ManualRepository(), null!);
            var handler = new InspectionAndMetaToolHandler();

            var mergeRes = handler.ExecuteAsync(
                ctx,
                new LlmToolCall { Id = "vp-merge", Name = "view_panel" },
                TurnToolCatalog.AllSpecs["view_panel"],
                new Dictionary<string, string> { ["tab"] = "cities", ["targetId"] = "merge_liberate" },
                view,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!mergeRes.Succeeded &&
                   mergeRes.ErrorCode == "EmpirePreviewUnavailable" &&
                   mergeRes.Feedback.Contains("Live bridge connection is required to inspect this preview.", StringComparison.Ordinal) &&
                   mergeRes.Feedback.Contains("active connected game session", StringComparison.Ordinal) &&
                   mergeRes.Feedback.Contains("no offline preview data is fabricated", StringComparison.Ordinal),
                $"merge_liberate offline failure must stay fail-closed with session hint:\n{mergeRes.Feedback}");

            string rulesOffline = CurrentRulesPanel.Format(view, null, null, "combat_siege_air");
            Assert(rulesOffline.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
                   rulesOffline.Contains("read_manual(topic=\"03_military_movement_and_combat_commander\")", StringComparison.Ordinal) &&
                   rulesOffline.Contains("`speed_endgame`", StringComparison.Ordinal) &&
                   rulesOffline.Contains("`eras_stars`", StringComparison.Ordinal) &&
                   rulesOffline.Contains("`pollution`", StringComparison.Ordinal) &&
                   rulesOffline.Contains(EnginePanelInspector.LiveRulesSidecarFileName, StringComparison.Ordinal) &&
                   !rulesOffline.Contains("50", StringComparison.Ordinal),
                $"combat_siege_air offline hint missing manual/rules/sidecar guidance or leaked '50':\n{rulesOffline}");
        });

        run("MR14-Beta-5: Confirmation control-lock wording and read_manual / PlayerTrial pagination distinction", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 100, frame: 400);
            var battle = new BattleCompleteState
            {
                BattleGuid = 88001UL,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                CurrentRound = null,
                MaximumRoundCount = 3,
                IsAmbush = false,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Confirmation",
                    PlayerControlEnabled = false,
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    RequireManualBattles = true
                },
                Report = new BattleReportDto { Available = true, RoundCount = -1, Units = new List<BattleReportUnitDto>() }
            };
            view.Military.ActiveBattles.Add(battle);

            string confirmPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:88001");
            Assert(confirmPanel.Contains("Round=`unknown/3` (unstarted; max from Battle.GetMaximumRoundCount)", StringComparison.Ordinal) &&
                   confirmPanel.Contains("Unit control is not reserved for this seat (pre-tactical Confirmation lock; deployment/control unlocks after start).", StringComparison.Ordinal),
                $"Confirmation lock wording mismatch:\n{confirmPanel}");

            battle.BattleState = "ContenderRound";
            battle.ViewerTurn.BattleState = "ContenderRound";
            battle.CurrentRound = 1;
            battle.Report.RoundCount = 1;
            string roundPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:88001");
            Assert(roundPanel.Contains("Unit control is not reserved for this seat.", StringComparison.Ordinal) &&
                   !roundPanel.Contains("pre-tactical Confirmation lock", StringComparison.Ordinal),
                $"Non-Confirmation phase must not mention Confirmation lock:\n{roundPanel}");

            string body = string.Join("\n", Enumerable.Range(0, 60).Select(i => $"Manual section line {i}: " + new string('m', 40)));
            Assert(PanelPages.TryRead(body, "1", out string m1, 1000, "Manual") &&
                   m1.StartsWith("[Manual page 1/", StringComparison.Ordinal) &&
                   m1.Contains("next page=2", StringComparison.Ordinal) &&
                   m1.Contains("chapter page (not tool round)", StringComparison.Ordinal),
                $"Manual page header must distinguish chapter pages from tool rounds:\n{m1.Split('\n')[0]}");

            var rebuilt = new System.Text.StringBuilder();
            for (int p = 1; p <= 8; p++)
            {
                Assert(PanelPages.TryRead(body, p.ToString(), out string slice, 1000, "Manual"), $"Missing manual page {p}.");
                int nl = slice.IndexOf('\n');
                rebuilt.Append(slice[(nl + 1)..]);
                if (!slice[..nl].Contains("next page=", StringComparison.Ordinal)) break;
            }
            Assert(rebuilt.ToString() == body, "Manual pagination altered chapter content.");

            Assert(PanelPages.TryRead("short panel body", "1", out string p1, 1000, "Panel") &&
                   p1.StartsWith("[Panel page 1/1]\n", StringComparison.Ordinal),
                $"Panel page header must stay unchanged:\n{p1}");

            string trialPath = Path.Combine(FindRepoRoot(), "src", "HumankindArena.Orchestrator", "Scenarios", "PlayerTrial.cs");
            string trialSrc = File.ReadAllText(trialPath);
            Assert(trialSrc.Contains("tool-call round budget; separate from [Manual page X/Y] / [Panel page X/Y] document pages", StringComparison.Ordinal),
                "PlayerTrial.cs must distinguish outer read-only round budget from document pages.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            GameId = "mr14-beta-test",
            LoadId = "mr14-load",
            BridgeVersion = "0.6.20",
            Turn = turn,
            SandboxFrame = frame,
            WorldWidth = width,
            WorldHeight = height,
            NumberOfMajorEmpires = 4,
            IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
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

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.Orchestrator")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repo root from AppContext.BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR14-Beta assertion failed: " + message);
    }
}
