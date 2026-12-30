using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using PreparedOffers = HumankindArena.Orchestrator.PreparationOrder.PreparedOffers;
using SettlementStep = HumankindArena.Orchestrator.PreparationOrder.SettlementStep;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 28 Track 3 (Orchestrator Three-State Verifiers, Stage 3 Air/Settlement/Battle Prep,
/// Late-Game Polling, LiveUnitPanel Tactical Fallback, OverlayHud Security, WebDashboard Hardening
/// &amp; Scientific Exports, Observer &amp; ScenarioBank Hardening) deterministic offline unit tests.
/// </summary>
public static class Round28OrchestratorAndPlatform20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round28OrchestratorAndPlatform20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static Assembly LoadSiblingAssembly(string projectDir, string tfm, string dllName)
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", projectDir, "bin", "Release", tfm, dllName);
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", projectDir, "bin", "Debug", tfm, dllName);
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException($"{dllName} not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1, int turn = 40, int frame = 500, string? version = null, int width = 10, int height = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "r28-game", LoadId = "r28-load",
                BridgeVersion = version ?? ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height, WorldWrap = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            },
            Economy = new()
            {
                MoneyStock = 1200f, MoneyStockExact = 1200m,
                InfluenceStock = 800f, InfluenceStockExact = 800m,
                MoneyNet = 20f, InfluenceNet = 15f, ResearchNet = 30f, Stability = 85f
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string>? p = null, string id = "r28-1") =>
        new() { ActionId = id, ActionType = actionType, Parameters = p ?? new() };

    private static GameActionResultDto OkTicket(string actionType, string orderType, string actionId = "r28-1", string post = "Valid") =>
        new() { ActionId = actionId, ActionType = actionType, Succeeded = true, OrderType = orderType, OrderResponse = "Valid", PostOrderResponse = post };

    private static GameActionResultDto HardFailTicket(string actionType, string orderType, string actionId = "r28-1") =>
        new() { ActionId = actionId, ActionType = actionType, Succeeded = false, OrderType = orderType, OrderResponse = "Invalid", PostOrderResponse = "Invalid", Message = "Rejected by engine" };

    private static GameActionResultDto TimeoutTicket(string actionType, string orderType, string actionId = "r28-1") =>
        new() { ActionId = actionId, ActionType = actionType, Succeeded = false, IsTimeout = true, OrderType = orderType, Message = "Request timed out while waiting for bridge response" };

    private static void AssertThreeStateContract(string label, GameActionCommandDto cmd, string nativeOrder,
        EmpireCompleteHumanView before, EmpireCompleteHumanView afterSameFrameChanged,
        EmpireCompleteHumanView afterNextFrameChanged, EmpireCompleteHumanView afterNextFrameUnchanged,
        EmpireCompleteHumanView afterNextFrameIncomplete)
    {
        var ok = OkTicket(cmd.ActionType, nativeOrder, cmd.ActionId);
        if (cmd.ActionType == "patronize_minor") ok.PostOrderResponseValue = 1;
        (OrderOutcomeKind Outcome, string Feedback) Eval(GameActionResultDto t, EmpireCompleteHumanView a) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, t, before, a);
        var applied = Eval(ok, afterNextFrameChanged);
        Assert(applied.Outcome == OrderOutcomeKind.Applied, $"{label}: expected Applied, got {applied.Outcome}: {applied.Feedback}");
        var sameFrame = Eval(ok, afterSameFrameChanged);
        Assert(sameFrame.Outcome == OrderOutcomeKind.PendingOrUnverified, $"{label}: same frame must yield PendingOrUnverified, got {sameFrame.Outcome}");
        var incomplete = Eval(ok, afterNextFrameIncomplete);
        Assert(incomplete.Outcome == OrderOutcomeKind.PendingOrUnverified, $"{label}: UnavailableSections > 0 must yield PendingOrUnverified, got {incomplete.Outcome}");
        var unchanged = Eval(ok, afterNextFrameUnchanged);
        Assert(unchanged.Outcome == OrderOutcomeKind.PendingOrUnverified, $"{label}: Valid unchanged must yield PendingOrUnverified, got {unchanged.Outcome}");
        Assert(Eval(OkTicket(cmd.ActionType, "OrderTotallyWrong", cmd.ActionId), afterNextFrameChanged).Outcome == OrderOutcomeKind.PendingOrUnverified,
            $"{label}: mismatched native OrderType must yield PendingOrUnverified");
        Assert(Eval(OkTicket(cmd.ActionType, nativeOrder, "other-id"), afterNextFrameChanged).Outcome == OrderOutcomeKind.PendingOrUnverified,
            $"{label}: mismatched ActionId must yield PendingOrUnverified");
        Assert(Eval(OkTicket(cmd.ActionType, nativeOrder, cmd.ActionId, post: "Pending"), afterNextFrameChanged).Outcome == OrderOutcomeKind.PendingOrUnverified,
            $"{label}: non-Valid PostOrderResponse must yield PendingOrUnverified");
        Assert(Eval(TimeoutTicket(cmd.ActionType, nativeOrder, cmd.ActionId), afterNextFrameUnchanged).Outcome == OrderOutcomeKind.PendingOrUnverified,
            $"{label}: timeout ticket must yield PendingOrUnverified");
        Assert(Eval(HardFailTicket(cmd.ActionType, nativeOrder, cmd.ActionId), afterNextFrameUnchanged).Outcome == OrderOutcomeKind.Failed,
            $"{label}: hard failure ticket must yield Failed");
    }

    public static void Register(Action<string, Action> run)
    {
        // R28-1 (B-P0-1 / B-P0-2 / B-P1-2): Three-state verifiers for spawn, policy, civics, minor actions + legacy guard + surrender timeout
        run("R28-1 (B-P0-1/2 & B-P1-2): Three-state verifiers for 6 orders, widened <0.6.20 fallback guard & SurrenderEvidence timeout", () =>
        {
            // 1) change_unit_spawn_position
            EmpireCompleteHumanView SpawnView(int frame, int tile, int x, int y, bool incomplete = false)
            {
                var v = BuildView(frame: frame);
                if (incomplete) v.UnavailableSections.Add("Settlements");
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 101UL, Name = "Babylon", Status = "City",
                    UnitSpawnSlots = new()
                    {
                        new() { UnitSpawnType = "Land", HasSpawnPoint = true, TileIndex = tile, Column = x, Row = y, HasAvailableUnitToBuild = true }
                    }
                });
                return v;
            }
            AssertThreeStateContract(
                "change_unit_spawn_position",
                Cmd("change_unit_spawn_position", new() { ["settlementGuid"] = "101", ["spawnType"] = "Land", ["tileIndex"] = "64" }),
                "OrderChangeUnitSpawnPosition",
                SpawnView(500, 32, 2, 3), SpawnView(500, 64, 4, 6), SpawnView(501, 64, 4, 6), SpawnView(501, 32, 2, 3), SpawnView(501, 64, 4, 6, true));

            // 2) set_assignment_policy (definition, expert priorityOrder, and canonical OrderSetPopulationAssignmentPolicy)
            EmpireCompleteHumanView PolicyView(int frame, string policy, bool incomplete = false, List<string>? priorityOrder = null)
            {
                var v = BuildView(frame: frame);
                if (incomplete) v.UnavailableSections.Add("Settlements");
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 101UL, Name = "Babylon", Status = "City", Population = 10f, PopulationLimit = 12f,
                    PopulationAssignmentPolicyName = policy, AssignmentPolicyName = policy,
                    WorkplacePriorityOrder = priorityOrder ?? new(),
                    Workplaces = new()
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 4, MaxSlots = 4 },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 6, MaxSlots = 6 }
                    }
                });
                return v;
            }
            var policyCmdDef = Cmd("set_assignment_policy", new() { ["settlementGuid"] = "101", ["policyName"] = "Policy_Science" });
            AssertThreeStateContract(
                "set_assignment_policy(def)",
                policyCmdDef, "OrderSetAssignmentPolicyDefinition",
                PolicyView(500, "Policy_Balanced"), PolicyView(500, "Policy_Science"),
                PolicyView(501, "Policy_Science"), PolicyView(501, "Policy_Balanced"), PolicyView(501, "Policy_Science", true));

            var expertPriority = new List<string> { "Science", "Industry", "Food", "Money" };
            var policyCmdExp = Cmd("set_assignment_policy", new() { ["settlementGuid"] = "101", ["priorityOrder"] = "Science,Industry,Food,Money" });
            AssertThreeStateContract(
                "set_assignment_policy(expert)",
                policyCmdExp, "OrderSetAssignmentPolicyExpert",
                PolicyView(500, "Policy_Balanced"), PolicyView(500, "Expert", priorityOrder: expertPriority),
                PolicyView(501, "Expert", priorityOrder: expertPriority), PolicyView(501, "Policy_Balanced"),
                PolicyView(501, "Expert", true, expertPriority));

            var canonicalPolicyApplied = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, policyCmdDef, OkTicket("set_assignment_policy", "OrderSetPopulationAssignmentPolicy"),
                PolicyView(500, "Policy_Balanced"), PolicyView(501, "Policy_Science"));
            Assert(canonicalPolicyApplied.Outcome == OrderOutcomeKind.Applied,
                "set_assignment_policy must also accept OrderSetPopulationAssignmentPolicy.");

            // 3) activate_civic & 4) cancel_civic
            EmpireCompleteHumanView CivicView(int frame, bool enacted, bool incomplete = false)
            {
                var v = BuildView(frame: frame);
                if (incomplete) v.UnavailableSections.Add("Civics");
                v.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = "Civic_LandRights", Status = enacted ? "Enacted" : "Available",
                    ActiveChoiceName = enacted ? "Civic_LandRights_Choice0" : "",
                    Choices = new() { new() { ChoiceIndex = 0, Name = "Civic_LandRights_Choice0" } }
                });
                return v;
            }
            AssertThreeStateContract(
                "activate_civic",
                Cmd("activate_civic", new() { ["civicName"] = "Civic_LandRights", ["choiceIndex"] = "0" }),
                "OrderActivateCivic",
                CivicView(500, false), CivicView(500, true), CivicView(501, true), CivicView(501, false), CivicView(501, true, true));

            AssertThreeStateContract(
                "cancel_civic",
                Cmd("cancel_civic", new() { ["civicName"] = "Civic_LandRights" }),
                "OrderCancelCivic",
                CivicView(500, true), CivicView(500, false), CivicView(501, false), CivicView(501, true), CivicView(501, false, true));

            // 5) patronize_minor & 6) minor_treaty
            EmpireCompleteHumanView MinorView(int frame, int moneyTier, bool hasTreaty, bool incomplete = false)
            {
                var v = BuildView(frame: frame);
                v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame);
                v.Meta.SeatObservationSequence = frame;
                if (incomplete) v.UnavailableSections.Add("Diplomacy");
                v.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 4, Name = "Assyrians", MoneyInvestmentTurnBegin = moneyTier == 2 ? v.Meta.Turn : v.Meta.Turn - 1,
                    MoneyInvestmentLevel = moneyTier, InfluenceInvestmentLevel = 0,
                    MyPatronageNet = moneyTier * 5f, MyPatronageNetExact = moneyTier * 5m,
                    EnactedTreatiesKnown = true,
                    EnactedTreaties = hasTreaty ? new() { "NonAggression" } : new()
                });
                return v;
            }
            AssertThreeStateContract(
                "patronize_minor",
                Cmd("patronize_minor", new() { ["minorEmpireIndex"] = "4", ["currency"] = "Money", ["investment"] = "Medium" }),
                "OrderPatronizeMinorEmpire",
                MinorView(500, 1, false), MinorView(500, 2, false),
                MinorView(501, 2, false), MinorView(501, 1, false), MinorView(501, 2, false, true));

            AssertThreeStateContract(
                "minor_treaty",
                Cmd("minor_treaty", new() { ["minorEmpireIndex"] = "4", ["treaty"] = "NonAggression" }),
                "OrderEnactTreatyMinorEmpire",
                MinorView(500, 2, false), MinorView(500, 2, true),
                MinorView(501, 2, true), MinorView(501, 2, false), MinorView(501, 2, true, true));

            // Widened legacy fallback guard (0.6.16) for toggle_auto_explore, ransack_tile, change_unit_spawn_position + UnavailableSections
            EmpireCompleteHumanView ArmyView(int frame, string ver, bool autoExp, bool ransacking, bool incomplete = false)
            {
                var v = BuildView(frame: frame, version: ver);
                if (incomplete) v.UnavailableSections.Add("Military");
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 701UL, OwnerEmpireIndex = 1, Column = 2, Row = 2,
                    IsAutoExplore = autoExp
                });
                if (ransacking) v.Military.ActiveRansacks.Add(new ActiveRansackDto { ArmyGuid = 701UL, TileIndex = 22 });
                return v;
            }
            var taeCmd = Cmd("toggle_auto_explore", new() { ["armyGuid"] = "701", ["enable"] = "true" });
            var taeSame = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, taeCmd, OkTicket("toggle_auto_explore", "OrderToggleAutoExplore"),
                ArmyView(500, "0.6.16", false, false), ArmyView(500, "0.6.16", false, false));
            Assert(taeSame.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   taeSame.Feedback.Contains("newer simulation frame has not been observed", StringComparison.OrdinalIgnoreCase),
                $"toggle_auto_explore on 0.6.16 same frame must yield PendingOrUnverified, got {taeSame.Outcome}: {taeSame.Feedback}");
            string sdvSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs");
            Assert(sdvSrc.Contains("state-diff was not yet observed on a fresh complete frame", StringComparison.OrdinalIgnoreCase),
                "StateDiffVerifier FormatUnverifiedPending must clarify state-diff was not yet observed on a fresh complete frame.");

            var taeInc = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, taeCmd, OkTicket("toggle_auto_explore", "OrderToggleAutoExplore"),
                ArmyView(500, "0.6.18", false, false), ArmyView(501, "0.6.18", false, false, incomplete: true));
            Assert(taeInc.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"UnavailableSections > 0 must yield PendingOrUnverified for toggle_auto_explore, got {taeInc.Outcome}");

            var ransackCmd = Cmd("ransack_tile", new() { ["armyGuid"] = "701", ["targetX"] = "2", ["targetY"] = "2" });
            var ransackSame = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, ransackCmd, OkTicket("ransack_tile", "OrderStartRansack"),
                ArmyView(500, "0.6.16", false, false), ArmyView(500, "0.6.16", false, false));
            Assert(ransackSame.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"ransack_tile same-frame Valid ticket must yield PendingOrUnverified, got {ransackSame.Outcome}");

            // SurrenderEvidence timeout fix: when q.Check(before) fails on a timeout ticket -> PendingOrUnverified (never Failed!)
            var svBefore = BuildView(seat: 1, turn: 50, frame: 900);
            var svAfter = BuildView(seat: 1, turn: 50, frame: 901);
            svBefore.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" });
            svAfter.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" });
            var surCmd = Cmd("configure_surrender_terms", new() { ["otherEmpireIndex"] = "2", ["op"] = "propose", ["submit"] = "true" });
            var surTimeout = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, surCmd, TimeoutTicket("configure_surrender_terms", "OrderDiplomaticAction"), svBefore, svAfter);
            Assert(surTimeout.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"SurrenderEvidence timeout when before-check fails must return PendingOrUnverified, got {surTimeout.Outcome}: {surTimeout.Feedback}");
        });

        // R28-2 (B-P0-3): PreparationOrder.Air all 8 ops, patrol=false -> air_strike pairing, HasSecondaryAirStrikeEvidence
        run("R28-2 (B-P0-3): PreparationOrder.Air supports all 8 ops, patrol=false -> air_strike sequence & secondary strike evidence", () =>
        {
            static ScenarioPlan MakeAirPlan(params PreparationOrder[] steps) => new()
            {
                SourceFile = "t247_era5_pollution.ctr",
                SourceSha256 = new string('a', 64),
                SeatCount = 4,
                TargetTurn = 247,
                AtHandoff = steps.ToList()
            };

            PreparationOrder[] allEightOps =
            {
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "patrol", ["squadronId"] = "20235", ["units"] = "3001", ["enabled"] = "false" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "air_strike", ["squadronId"] = "20235", ["units"] = "3001", ["x"] = "2", ["y"] = "0" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "patrol", ["squadronId"] = "20236", ["units"] = "3002", ["enabled"] = "true" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "fly_to", ["squadronId"] = "20237", ["x"] = "5", ["y"] = "4" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "split", ["squadronId"] = "20238", ["units"] = "3004", ["x"] = "6", ["y"] = "4" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "merge", ["squadronId"] = "20239", ["units"] = "3005", ["targetSquadronId"] = "20240", ["x"] = "6", ["y"] = "4" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "missile_strike", ["squadronId"] = "20241", ["units"] = "3006", ["x"] = "2", ["y"] = "1" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "nuclear_strike", ["squadronId"] = "20242", ["units"] = "3007", ["x"] = "3", ["y"] = "1" } },
                new() { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "disband", ["squadronId"] = "20243", ["units"] = "3008" } }
            };
            foreach (var s in allEightOps)
                Assert(s.IsValid(4, heldTurn: 247), $"Expected valid air AtHandoff step: {s.Args["op"]}");
            PreparationOrder.ValidateAirSteps(MakeAirPlan(allEightOps));

            // patrol(enabled=true) followed by air_strike on SAME squadron must be rejected
            bool threwPatrolTrue = false;
            try
            {
                PreparationOrder.ValidateAirSteps(MakeAirPlan(
                    new PreparationOrder { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "patrol", ["squadronId"] = "20235", ["units"] = "3001", ["enabled"] = "true" } },
                    new PreparationOrder { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "air_strike", ["squadronId"] = "20235", ["units"] = "3001", ["x"] = "2", ["y"] = "0" } }));
            }
            catch (InvalidDataException) { threwPatrolTrue = true; }
            Assert(threwPatrolTrue, "patrol(enabled=true) followed by air_strike on same squadron must throw.");

            // missile_strike with 2 units must fail
            var badMissile = new PreparationOrder { Seat = 1, Tool = "air_command", Args = new() { ["op"] = "missile_strike", ["squadronId"] = "20241", ["units"] = "3006,3007", ["x"] = "2", ["y"] = "1" } };
            Assert(!badMissile.IsValid(4, heldTurn: 247), "missile_strike requires exactly 1 unit.");

            // SR-20 (SF-07): SameAirMission rejects HasSecondaryAirStrikeEvidence when ObservedAirReport == null
            EmpireCompleteHumanView AirView(int frame, decimal mp)
            {
                var v = BuildView(seat: 1, turn: 247, frame: frame, width: 10, height: 10);
                v.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 2, OtherIsAlive = true, IsAtWar = true });
                for (int i = 0; i < 4; i++)
                    v.Map.ExploredHexTiles.Add(new() { TileIndex = i, Column = i, Row = 0, VisibilityState = "LiveVisible", VisibleArmyGuid = i == 2 ? 500UL : 0UL });
                v.Military.VisibleForeignArmies.Add(new() { OwnerEmpireIndex = 2, ArmyGuid = 500UL, TileIndex = 2, Column = 2, Row = 0 });
                v.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = 20235UL, OwnerEmpireIndex = 1, TileIndex = 0, Column = 0, Row = 0,
                    UnitCount = 1, SquadronState = "Idle", OwnRosterVerified = true,
                    IsLockedByBattle = false, IsLockedByAirStrike = false,
                    Units = new()
                    {
                        new()
                        {
                            UnitGuid = 3001UL, DefinitionName = "Unit_Fighter",
                            OwnAbilityTags = new() { "AirStrike" }, HealthRatio = 1f,
                            MovementRatio = (float)mp, MovementRatioExact = mp,
                            Operations = new() { FlightState = "Idle", StrikeRadius = 3, BombardPerTurn = 2 }
                        }
                    }
                });
                return v;
            }
            var strikeStep = allEightOps[1];
            var before = AirView(800, 1m);
            var after = AirView(801, 0m);
            var (tErr, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("air-1", strikeStep.Tool, strikeStep.Args, before);
            Assert(tErr == null && cmd != null, $"Translate air_strike failed: {tErr}");
            var secondaryTicket = new GameActionResultDto
            {
                ActionId = "air-1", ActionType = "air_strike", Succeeded = true,
                OrderType = "OrderCreateAirStrike", OrderResponse = "Valid", PostOrderResponse = "Valid",
                OutcomeKind = OrderOutcomeKind.Applied, ObservedAirReport = null
            };
            var outcome = new ToolProcessOutcome(true, "ok", new() { (cmd!, secondaryTicket) }, after);
            Assert(!strikeStep.SameAirMission(before, "air-1", outcome),
                "SR-20 (SF-07): SameAirMission must reject bare MP drop / secondary evidence when ObservedAirReport is null.");
        });

        // R28-3 (B-P0-4): Pre-existing surrender draft & winner-side forced surrender / allow_ally
        run("R28-3 (B-P0-4): PreparationOrder.Settlement supports pre-existing open surrender draft & winner-side force/allow_ally", () =>
        {
            static PreparationOrder SurOrder(int seat, int peer, string op, bool? submit = null,
                decimal? claims = null, decimal? rep = null, bool existing = false, bool winner = false)
            {
                var o = new PreparationOrder
                {
                    Seat = seat, Tool = "surrender_terms",
                    Args = new() { ["op"] = op, ["empireId"] = peer.ToString(CultureInfo.InvariantCulture) },
                    ExpectedClaimMoney = claims, ExpectedReparations = rep,
                    UseExistingDraft = existing, AllowWinnerSurrender = winner
                };
                if (submit.HasValue) o.Args["submit"] = submit.Value ? "true" : "false";
                return o;
            }

            // Default opt-out MUST still reject submitting without prior opening step or forced surrender
            bool threwDefault = false;
            try { PreparationOrder.ValidateSettlementSteps(new[] { SurOrder(3, 1, "propose", true, 150m, 10.25m) }, 4); }
            catch (InvalidDataException) { threwDefault = true; }
            Assert(threwDefault, "Submitting surrender without UseExistingDraft or prior open must still throw.");

            // Explicit UseExistingDraft=true with exact bill is accepted for submit and cancel
            var existingSubmit = SurOrder(3, 1, "propose", true, 150m, 10.25m, existing: true);
            var existingCancel = SurOrder(3, 1, "cancel", existing: true);
            Assert(existingSubmit.IsValid(4, heldTurn: 356) && existingCancel.IsValid(4, heldTurn: 356),
                "UseExistingDraft=true submit and cancel must be valid.");
            PreparationOrder.ValidateSettlementSteps(new[] { existingSubmit }, 4);
            PreparationOrder.ValidateSettlementSteps(new[] { existingCancel }, 4);

            // Winner-side op="force" & op="allow_ally" require AllowWinnerSurrender=true
            var forceOpen = SurOrder(1, 3, "force", false, winner: true);
            var forceSubmit = SurOrder(1, 3, "force", true, 150m, 10.25m, winner: true);
            var allowAlly = SurOrder(1, 3, "allow_ally", winner: true);
            Assert(forceOpen.IsValid(4, 356) && forceSubmit.IsValid(4, 356) && allowAlly.IsValid(4, 356),
                "Winner-side force and allow_ally with AllowWinnerSurrender=true must be valid.");
            PreparationOrder.ValidateSettlementSteps(new[] { forceOpen, forceSubmit }, 4);
            PreparationOrder.ValidateSettlementSteps(new[] { allowAlly }, 4);

            // Live pre-existing draft verification via PreparedOffers.CheckSettlement: exact bill passes, mismatched bill throws!
            EmpireCompleteHumanView WarView(int me, int other)
            {
                var v = BuildView(seat: me, turn: 356, frame: 1000);
                v.Meta.GameId = "g"; v.Meta.LoadId = "a";
                v.Diplomacy.MajorRelations.Add(new()
                {
                    OtherEmpireIndex = other, OtherIsAlive = true, IsAtWar = true, DiplomaticState = "War",
                    WarScoreStatus = "Direct", WarInitiatorEmpireIndex = 1, WarStartingTurn = 350,
                    Conflict = new() { ViewerEmpireIndex = me, PartnerEmpireIndex = other, DemandSourcesRead = true, SurrenderSlotsRead = true },
                    AvailableActions = new[] { "ProposeToSurrender", "CancelSurrenderProposition", "AllowToForceOtherToSurrenderToAlly" }
                        .Select(k => new DiplomaticActionOptionDto { Action = k, IsAvailable = true, CanAfford = true, FailureFlags = "None" }).ToList()
                });
                var claim = new DemandDto
                {
                    InitiatorEmpireIndex = 1, TargetEmpireIndex = 3, GrievanceCount = 2, GrievanceType = "Disagreement",
                    TargetGainType = "Money", Status = "Valid", TurnCreated = 344, MoneyValueExact = 75m
                };
                Assert(DemandIdentity.Bind(v.Meta, claim, 13, "a"), "Bind claim failed.");
                v.Diplomacy.Demands.Add(claim);
                return v;
            }
            var winnerView = WarView(1, 3);
            var loserView = WarView(3, 1);
            var c = loserView.Diplomacy.Demands.Single();
            var dt = new SurrenderDemandTermDto { DemandIndex = c.Index, IncomingReference = c.IncomingReference, DemandGainType = "Money", Included = true, WarCostPerGrievanceExact = 5, NumberOfGrievances = 2 };
            var draftProp = new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 1, LoserEmpireIndex = 3, EmpireToFill = 3,
                Status = "None", EditorSlot = "CurrentSurrenderToOtherProposition", ReceivesEdits = true,
                IncludedTermsComplete = true, WinnerWarScoreExact = 12, IncludedDemandCostExact = 10, IncludedTerritoriesCostExact = 0,
                MoneyRetributionIncluded = true, MoneyRetributionCount = 2, MoneyRetributionGainPerExact = 5.125m, MoneyRetributionWarCostPerExact = 1,
                DemandTerms = new() { dt }, OfferReference = SurrenderBinding.OfferKey("a", 3, 356, 1, 3, 51)
            };
            SurrenderBinding.Bind(loserView.Meta, draftProp, dt, loserView.Diplomacy.Demands);
            loserView.Diplomacy.SurrenderPropositions.Add(draftProp);

            var plan = new ScenarioPlan { SourceTitle = "t356", SourceTurn = 356, TargetTurn = 356, SeatCount = 4, AtHandoff = new() { existingSubmit } };
            var offers = new PreparedOffers(new GameOverviewDto { GameId = "g", LoadId = "a", Turn = 356 }, plan);
            var okCheck = offers.CheckSettlement(new SettlementStep(3, 1, "propose", true, 150m, 10.25m, UseExistingDraft: true), loserView, winnerView, "s-ok");
            Assert(!string.IsNullOrEmpty(okCheck.Review), "UseExistingDraft CheckSettlement must return draft review token.");

            bool threwWrongBill = false;
            try { offers.CheckSettlement(new SettlementStep(3, 1, "propose", true, 999m, 10.25m, UseExistingDraft: true), loserView, winnerView, "s-bad"); }
            catch (InvalidDataException) { threwWrongBill = true; }
            Assert(threwWrongBill, "UseExistingDraft with mismatched bill must throw InvalidDataException.");
        });

        // R28-4 (B-P1-1 & B-P1-3): Late-game bounded polling, evolve/transcend culture & spatial mutation list
        run("R28-4 (B-P1-1 & B-P1-3): PollNextFrameOrderAsync polls through slow frames; evolve/transcend & spatial mutations wired", () =>
        {
            Assert(SimulationOrderToolHandler.IsNextFrameOrder("evolve_culture", OkTicket("evolve_culture", "OrderAdvanceEra")),
                "evolve_culture must be in IsNextFrameOrder.");
            Assert(SimulationOrderToolHandler.IsNextFrameOrder("transcend_culture", OkTicket("transcend_culture", "OrderTranscendEra")),
                "transcend_culture must be in IsNextFrameOrder.");

            EmpireCompleteHumanView SpawnAt(int frame, int tile, int x, int y)
            {
                var v = BuildView(frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 101UL, Status = "City",
                    UnitSpawnSlots = new() { new() { UnitSpawnType = "Land", HasSpawnPoint = true, TileIndex = tile, Column = x, Row = y } }
                });
                return v;
            }
            var before = SpawnAt(500, 11, 1, 1);
            var cmd = Cmd("change_unit_spawn_position", new() { ["settlementGuid"] = "101", ["spawnType"] = "Land", ["tileIndex"] = "54" });
            var ticket = OkTicket("change_unit_spawn_position", "OrderChangeUnitSpawnPosition");
            var sequence = new[]
            {
                SpawnAt(500, 11, 1, 1), SpawnAt(500, 11, 1, 1), SpawnAt(500, 11, 1, 1), SpawnAt(500, 11, 1, 1),
                SpawnAt(501, 11, 1, 1), // frame advanced, diff lands 1 frame later
                SpawnAt(502, 54, 4, 5)  // post-advance extra check observes real diff!
            };
            int idx = 0;
            var polled = SimulationOrderToolHandler.PollNextFrameOrderAsync(
                1, cmd, ticket, before, SpawnAt(500, 11, 1, 1),
                (_, _) => Task.FromResult(sequence[Math.Min(idx++, sequence.Length - 1)]),
                () => false, CancellationToken.None, maxPolls: 8, maxWaitMs: 4000, postAdvanceExtraChecks: 1).GetAwaiter().GetResult();
            var finalOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, polled);
            Assert(finalOutcome.Outcome == OrderOutcomeKind.Applied && polled.Meta.SandboxFrame == 502 && idx == 6,
                $"PollNextFrameOrderAsync should poll across slow frames + 1 post-advance check -> Applied, got {finalOutcome.Outcome} at frame {polled.Meta.SandboxFrame} (polls={idx}).");

            string handlerSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            foreach (string op in new[] { "transfer_units", "retreat_battle", "instant_resolve_battle", "manage_siege", "battle_surrender", "demilitarize_territory" })
            {
                Assert(handlerSrc.Contains($"\"{op}\"", StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.cs spatialChanged must include \"{op}\".");
            }
        });

        // R28-5 (B-P1-4): PreparationOrder.Stage3Actions & LiveUnitPanel tactical BattleUnit fallback (strictly fail-closed for foreign)
        run("R28-5 (B-P1-4): Stage 3 prep validation & LiveUnitPanel read-only own tactical BattleUnit card (fail-closed foreign)", () =>
        {
            PreparationOrder[] validStage3 =
            {
                new() { Seat = 1, Tool = "use_affinity", Args = new() { ["ability"] = "builder_industry_mode", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "use_affinity", Args = new() { ["ability"] = "aesthete_culture_bomb", ["territoryId"] = "7" } },
                new() { Seat = 1, Tool = "use_affinity", Args = new() { ["ability"] = "expansionist_annex", ["armyId"] = "501" } },
                new() { Seat = 1, Tool = "use_affinity", Args = new() { ["ability"] = "merchant_power_investor", ["x"] = "3", ["y"] = "4" } },
                new() { Seat = 1, Tool = "army_transfer", Args = new() { ["op"] = "split", ["armyId"] = "501", ["units"] = "801,802", ["x"] = "3", ["y"] = "4" } },
                new() { Seat = 1, Tool = "army_transfer", Args = new() { ["op"] = "merge", ["armyId"] = "501", ["targetArmyId"] = "502", ["units"] = "801" } },
                new() { Seat = 1, Tool = "pick_tenet", Args = new() { ["tenet"] = "ReligionTenet_Tier1_Food" } },
                new() { Seat = 1, Tool = "adopt_religion", Args = new() { ["religionId"] = "2" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "move_unit", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "6" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "attack_unit", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "7" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "move_attack", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "7", ["penultimateTileIndex"] = "65" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "deploy_reserve", ["battleId"] = "9001", ["battleUnitId"] = "7702" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "end_unit", ["battleId"] = "9001", ["battleUnitId"] = "7701" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "surrender", ["battleId"] = "9001" } },
                new() { Seat = 1, Tool = "battle_command", AllowBattleAck = true, Args = new() { ["action"] = "ack", ["battleId"] = "9001" } }
            };
            foreach (var s in validStage3)
            {
                Assert(s.IsValid(4, heldTurn: 40), $"Valid Stage 3 AtHandoff step rejected: {s.Tool} {JsonSerializer.Serialize(s.Args)}");
                var beforeStep = new PreparationOrder { Turn = 39, Seat = s.Seat, Tool = s.Tool, AllowBattleAck = s.AllowBattleAck, Args = new(s.Args) };
                Assert(!beforeStep.IsValid(4, heldTurn: null), $"Stage 3 step must be rejected in BeforeHandoff: {s.Tool}");
            }

            Assert(!new PreparationOrder { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "ack", ["battleId"] = "9001" } }.IsValid(4, 40),
                "Bare battle_command(ack) without AllowBattleAck must remain rejected.");
            Assert(!new PreparationOrder { Seat = 1, Tool = "army_transfer", Args = new() { ["op"] = "merge", ["armyId"] = "501", ["targetArmyId"] = "501", ["units"] = "801" } }.IsValid(4, 40),
                "army_transfer merge onto self must be rejected.");
            Assert(!new PreparationOrder { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "move_unit", ["battleId"] = "9001", ["battleUnitId"] = "0", ["x"] = "5", ["y"] = "6" } }.IsValid(4, 40),
                "battle_command with battleUnitId=0 must be rejected.");

            // LiveUnitPanel tactical BattleUnit card: own BattleUnits + own Report.Units + fail-closed foreign unit
            var bv = BuildView(seat: 1, turn: 40, frame: 600);
            bv.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "Battle", CurrentRound = 2, MaximumRoundCount = 6,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleUnits = new()
                {
                    new()
                    {
                        OwnBattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman",
                        LocalizedName = "Spearman", Column = 5, Row = 6, TileIndex = 65,
                        CombatHealthRatio = 0.8f, OwnActionDoneInBattleFlags = "HasMoved", State = "Idle"
                    },
                    new()
                    {
                        OwnBattleUnitGuid = 7799UL, EmpireIndex = 2, DefinitionName = "Unit_Enemy",
                        LocalizedName = "Enemy Knight", Column = 6, Row = 6, CombatHealthRatio = 1f
                    }
                },
                Report = new BattleReportDto
                {
                    Units = new()
                    {
                        new()
                        {
                            BattleUnitGuid = 7702UL, EmpireIndex = 1, ArmyGuid = 0UL,
                            DefinitionName = "Unit_Militia", LocalizedName = "City Militia",
                            UnitClassName = "Melee", Column = 4, Row = 5, TileIndex = 54,
                            HealthRatio = 0.5f, CombatStrength = 24f, CanMove = true, CanAttack = true,
                            BattleUnitState = "Idle"
                        },
                        new()
                        {
                            BattleUnitGuid = 7798UL, EmpireIndex = 2, DefinitionName = "Unit_EnemyArcher",
                            LocalizedName = "Enemy Archer", Column = 7, Row = 7, HealthRatio = 1f
                        }
                    }
                }
            });

            var ownBu = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7701", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(ownBu.Succeeded &&
                   ownBu.Feedback.Contains("[bu=7701]", StringComparison.Ordinal) &&
                   ownBu.Feedback.Contains("9001", StringComparison.Ordinal) &&
                   ownBu.Feedback.Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`", StringComparison.Ordinal) &&
                   ownBu.Feedback.Contains("Battle history (cumulative)=HasMoved.", StringComparison.Ordinal) &&
                   !ownBu.Feedback.Contains("HasMoved=`True`", StringComparison.Ordinal) &&
                   ownBu.Feedback.Contains("view_panel(tab=\"military\", targetId=\"battle:9001\")", StringComparison.Ordinal),
                $"Expected own tactical BattleUnit card for 7701: {ownBu.Feedback}");

            var ownReport = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7702", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(ownReport.Succeeded &&
                   ownReport.Feedback.Contains("[bu=7702]", StringComparison.Ordinal) &&
                   ownReport.Feedback.Contains("Militia", StringComparison.Ordinal) &&
                   ownReport.Feedback.Contains("Melee", StringComparison.Ordinal),
                $"Expected own tactical Report.Units card for 7702: {ownReport.Feedback}");

            var foreignBu = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7799", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!foreignBu.Succeeded && foreignBu.ErrorCode == "UnitUnavailable",
                $"Foreign BattleUnit 7799 MUST fail closed with UnitUnavailable, got Succeeded={foreignBu.Succeeded}, Code={foreignBu.ErrorCode}.");

            var foreignReport = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7798", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!foreignReport.Succeeded && foreignReport.ErrorCode == "UnitUnavailable",
                $"Foreign Report.Units 7798 MUST fail closed with UnitUnavailable, got Succeeded={foreignReport.Succeeded}, Code={foreignReport.ErrorCode}.");
        });

        // R28-6 (P3-P0-1): OverlayHud EmpireInspectorService IsSafeRegularFile containment + sibling prefix + CancellationToken
        run("R28-6 (P3-P0-1): OverlayHud IsSafeRegularFile enforces strict containment/separator/ReparsePoint & LoadBundleAsync honors CancellationToken", () =>
        {
            var hudAsm = LoadSiblingAssembly("HumankindArena.OverlayHud", "net8.0-windows", "HumankindArena.OverlayHud.dll");
            var inspType = hudAsm.GetType("HumankindArena.OverlayHud.EmpireInspectorService")!;
            var isSafe = inspType.GetMethod("IsSafeRegularFile", BindingFlags.NonPublic | BindingFlags.Static)!;

            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r28_hud_" + Guid.NewGuid().ToString("N")[..8]);
            string runDir = Path.Combine(tempRoot, "runs");
            string siblingDir = Path.Combine(tempRoot, "runs_evil");
            string outsideDir = Path.Combine(tempRoot, "outside");
            Directory.CreateDirectory(runDir);
            Directory.CreateDirectory(siblingDir);
            Directory.CreateDirectory(outsideDir);
            try
            {
                string insideFile = Path.Combine(runDir, "turn.txt");
                string siblingFile = Path.Combine(siblingDir, "secret.txt");
                string outsideFile = Path.Combine(outsideDir, "other.txt");
                File.WriteAllText(insideFile, "ok");
                File.WriteAllText(siblingFile, "nope");
                File.WriteAllText(outsideFile, "nope");

                Assert((bool)isSafe.Invoke(null, new object?[] { insideFile, runDir })!,
                    "File inside boundaryDir must be accepted.");
                Assert(!(bool)isSafe.Invoke(null, new object?[] { siblingFile, runDir })!,
                    "Sibling-prefix bypass (runs_evil vs runs) MUST be rejected.");
                Assert(!(bool)isSafe.Invoke(null, new object?[] { outsideFile, runDir })!,
                    "External file outside boundaryDir MUST be rejected.");
                Assert(!(bool)isSafe.Invoke(null, new object?[] { Path.Combine(runDir, "..", "runs_evil", "secret.txt"), runDir })!,
                    "Dot-dot traversal outside boundaryDir MUST be rejected.");

                string inspSrc = ReadRepo("src/HumankindArena.OverlayHud/EmpireInspectorService.cs");
                Assert(inspSrc.Contains("IsSafeRegularFile(reasoningPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("ReadAllTextSharedSafe(reasoningPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("IsSafeRegularFile(respPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("ReadAllTextSharedSafe(respPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("IsSafeRegularFile(promptPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("ReadAllTextSharedSafe(promptPath, runDir)", StringComparison.Ordinal) &&
                       inspSrc.Contains("IsSafeRegularFile(path, boundaryDir)", StringComparison.Ordinal),
                    "All callers in EmpireInspectorService must pass runDir/boundaryDir.");

                var loadMethods = inspType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Where(m => m.Name == "LoadBundleAsync").ToArray();
                Assert(loadMethods.Any(m => m.GetParameters().Any(p => p.ParameterType == typeof(CancellationToken))),
                    "LoadBundleAsync must have an overload accepting CancellationToken.");

                string formSrc = ReadRepo("src/HumankindArena.OverlayHud/TopLeftOverlayForm.cs");
                Assert(formSrc.Contains("_bundleLoadCts", StringComparison.Ordinal) &&
                       formSrc.Contains("LoadBundleAsync(", StringComparison.Ordinal),
                    "TopLeftOverlayForm must cancel previous bundle loads via CancellationTokenSource.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R28-7 (P3-P1-1): Observer & ScenarioBank C# port hardening verification
        run("R28-7 (P3-P1-1): Observer CaseRecording/RecordWatch/ExportWatch & ScenarioBank ResultsPort hardening", () =>
        {
            string caseRec = ReadRepo("tools/Observer/Src/CaseRecordingPort.cs");
            Assert(caseRec.Contains("X-Arena-Observer", StringComparison.Ordinal) &&
                   caseRec.Contains("cacheOnly=true", StringComparison.Ordinal) &&
                   caseRec.Contains("409", StringComparison.Ordinal) &&
                   caseRec.Contains("503", StringComparison.Ordinal),
                "CaseRecordingPort.cs must send X-Arena-Observer, use cacheOnly=true, and retry gracefully on 409/503.");

            string recWatch = ReadRepo("tools/Observer/Src/RecordWatchLibrary.cs");
            Assert(recWatch.Contains("_publisher(Path.Combine(Root, \"tool_calls.jsonl\")", StringComparison.Ordinal) &&
                   recWatch.Contains("IsExactInt(row[\"Turn\"]", StringComparison.Ordinal) &&
                   recWatch.Contains("IsReparsePoint(logPath)", StringComparison.Ordinal) &&
                   recWatch.Contains("if (isLink(folder)) continue;", StringComparison.Ordinal),
                "RecordWatchLibrary.cs must guard Library links, atomically publish tool_calls.jsonl, and check reparse points in Convert().");

            string expWatch = ReadRepo("tools/Observer/Src/ExportWatchPacker.cs");
            Assert(expWatch.Contains("\\u2028", StringComparison.Ordinal) && expWatch.Contains("\\u2029", StringComparison.Ordinal),
                "ExportWatchPacker.cs must escape U+2028 and U+2029.");

            string sbResults = ReadRepo("tools/ScenarioBank/Src/ResultsPort.cs");
            Assert(sbResults.Contains("\\u2028", StringComparison.Ordinal) && sbResults.Contains("\\u2029", StringComparison.Ordinal),
                "ScenarioBank/Src/ResultsPort.cs must escape U+2028 and U+2029.");
        });

        // R28-8 (P3-P1-2): WebDashboard loopback validation, bounded SafeReadTailChars, ReparsePoint checks & cancellation handling
        run("R28-8 (P3-P1-2): WebDashboard loopback check, tail-seeking SafeReadTailChars, ReparsePoint checks & cancellation propagation", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r28_web_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempRoot);
            try
            {
                foreach (string badUrl in new[]
                {
                    "http://example.com:18765",
                    "https://127.0.0.1:18765",
                    "http://user:pass@127.0.0.1:18765",
                    "http://127.0.0.1:18765/?q=1",
                    "file:///C:/Windows/win.ini"
                })
                {
                    bool rejected = false;
                    try { Activator.CreateInstance(svcType, new object?[] { tempRoot, badUrl }); }
                    catch (TargetInvocationException tie) when (tie.InnerException is ArgumentException) { rejected = true; }
                    Assert(rejected, $"LiveTelemetryService must reject non-loopback/invalid bridge URL: {badUrl}");
                }

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                var safeTail = svcType.GetMethod("SafeReadTailChars", BindingFlags.NonPublic | BindingFlags.Static)!;
                string bigFile = Path.Combine(tempRoot, "big.log");
                var sb = new StringBuilder(600_000);
                for (int i = 0; i < 40_000; i++) sb.Append("\u4E2D\u6587\u65E5\u5FD7ABC12345\n");
                sb.Append("TAIL_MARKER_R28_END");
                File.WriteAllText(bigFile, sb.ToString(), new UTF8Encoding(false));
                string tail = (string)safeTail.Invoke(null, new object[] { bigFile, 64 })!;
                Assert(tail.StartsWith("[Earlier text omitted]\n", StringComparison.Ordinal) &&
                       tail.EndsWith("TAIL_MARKER_R28_END", StringComparison.Ordinal) &&
                       !tail.Contains('\uFFFD'),
                    $"SafeReadTailChars must seek cleanly without UTF-8 replacement chars: {tail}");

                string tailCore = ReadRepo("src/HumankindArena.WebDashboard/Telemetry/RunTailCache.Core.cs");
                Assert(tailCore.Contains("IsSafeDirectory(_runDir)", StringComparison.Ordinal) &&
                       tailCore.Contains("IsSafeRegularFile(mapPath)", StringComparison.Ordinal),
                    "RunTailCache.Core.cs must enforce IsSafeDirectory / IsSafeRegularFile (ReparsePoint checks).");
                string tailLogs = ReadRepo("src/HumankindArena.WebDashboard/Telemetry/RunTailCache.LogTailers.cs");
                Assert(tailLogs.Contains("IsSafeDirectory(_runDir)", StringComparison.Ordinal) &&
                       tailLogs.Contains("IsSafeRegularFile(path)", StringComparison.Ordinal),
                    "RunTailCache.LogTailers.cs must enforce IsSafeDirectory / IsSafeRegularFile (ReparsePoint checks).");
                foreach (string rel in new[]
                {
                    "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                    "src/HumankindArena.WebDashboard/TimelineArchiveBuilder.cs",
                    "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsIndexer.cs"
                })
                {
                    Assert(ReadRepo(rel).Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal),
                        $"{rel} must enforce FileAttributes.ReparsePoint checks.");
                }

                string watchEp = ReadRepo("src/HumankindArena.WebDashboard/Watch/WatchEndpoints.cs");
                Assert(watchEp.Contains("RequestAborted.IsCancellationRequested", StringComparison.Ordinal),
                    "WatchEndpoints.cs must rethrow OperationCanceledException when RequestAborted is cancelled.");
                string watchLive = ReadRepo("src/HumankindArena.WebDashboard/Watch/WatchLive.cs");
                Assert(watchLive.Contains("ct.IsCancellationRequested", StringComparison.Ordinal),
                    "WatchLive.cs must propagate caller cancellation.");
                string liveSvc = ReadRepo("src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs");
                Assert(liveSvc.Contains("catch (OperationCanceledException) when (ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)", StringComparison.Ordinal) &&
                       liveSvc.Contains("callerCanceled = true;", StringComparison.Ordinal),
                    "LiveTelemetryService.cs must not poison _bridgeReachable/_lastBridgeFetchUtc when caller cancels.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R28-9 (P3-P1-3): Scientific exports (turns.csv, action-audit.csv, /api/compare per-seat, analytics ToolErrorCount, 6-run UI)
        run("R28-9 (P3-P1-3): turns.csv enrichment, action-audit.csv formula escaping, /api/compare seats/winner, analytics errors & 6-run UI", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r28_exp_" + Guid.NewGuid().ToString("N")[..8]);
            string run1 = Path.Combine(tempRoot, "run_alpha");
            string run2 = Path.Combine(tempRoot, "run_beta");
            Directory.CreateDirectory(run1);
            Directory.CreateDirectory(run2);
            try
            {
                void WriteRun(string dir, string gameId, double fame0, double fame1, string errCode)
                {
                    File.WriteAllText(Path.Combine(dir, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        Status = "Completed",
                        GameId = gameId,
                        PluginVersion = "0.6.20",
                        ArenaVersion = "0.6.20",
                        BridgeVersion = "0.6.20",
                        StartedAtUtc = "2026-12-17T00:00:00Z",
                        Build = new { Contracts = "abcd1234", Host = "ef567890" },
                        RedactedConfig = new
                        {
                            MaxTurns = 100,
                            PlayerSeats = new[] { 0 },
                            DefaultModelProfile = new { Model = "gpt-5.4" },
                            EmpireModelOverrides = new Dictionary<string, object> { ["0"] = new { Model = "gpt-5.4" } }
                        }
                    }));
                    File.WriteAllText(Path.Combine(dir, "turn_metrics.jsonl"),
                        JsonSerializer.Serialize(new
                        {
                            Turn = 1, TimestampUtc = "2026-12-17T00:01:00Z",
                            Empires = new object[]
                            {
                                new { EmpireIndex = 0, Fame = fame0, Money = 50.0, ScienceNet = 5.0, InfluenceNet = 4.0, Stability = 90.0, Cities = 1, Territories = 1, Population = 3, Armies = 1, EraIndex = 1, CultureName = "Egyptians" },
                                new { EmpireIndex = 1, Fame = fame1, Money = 40.0, ScienceNet = 4.0, InfluenceNet = 3.0, Stability = 85.0, Cities = 1, Territories = 1, Population = 2, Armies = 1, EraIndex = 1, CultureName = "Hittites" }
                            }
                        }) + "\n");
                    File.WriteAllText(Path.Combine(dir, "tool_calls.jsonl"),
                        JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Round = 1, ToolName = "move_army", Succeeded = true }) + "\n" +
                        JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Round = 2, ToolName = "city_queue", Succeeded = false, ErrorCode = errCode, IsTimeout = true }) + "\n");
                    File.WriteAllText(Path.Combine(dir, "llm_calls.jsonl"),
                        JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Model = "gpt-5.4", PromptTokens = 100, CompletionTokens = 20, TotalTokens = 120, RetryCount = 2 }) + "\n");
                }
                WriteRun(run1, "g-alpha", 520, 310, "=SUM(A1:A2)");
                WriteRun(run2, "g-beta", 240, 610, "BridgeTimeout");

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;

                using var turnsMs = new MemoryStream();
                ((Task)svcType.GetMethod("StreamTurnsCsvAsync")!.Invoke(svc, new object?[]
                {
                    "run_alpha", Path.Combine(run1, "turn_metrics.jsonl"), turnsMs, CancellationToken.None
                })!).GetAwaiter().GetResult();
                string turnsCsv = Encoding.UTF8.GetString(turnsMs.ToArray());
                string turnsHeader = turnsCsv.Split('\n')[0].Trim();
                Assert(turnsHeader.StartsWith("run_id,turn,timestamp_utc,", StringComparison.Ordinal) &&
                       turnsHeader.EndsWith(",model,is_llm_controlled,game_id,build_fingerprint", StringComparison.Ordinal) &&
                       turnsCsv.Contains(",gpt-5.4,true,g-alpha,0.6.20|", StringComparison.Ordinal) &&
                       turnsCsv.Contains(",,false,g-alpha,0.6.20|", StringComparison.Ordinal),
                    $"turns.csv missing expected research columns/values: {turnsCsv}");

                using var auditMs = new MemoryStream();
                ((Task)svcType.GetMethod("StreamActionAuditCsvAsync")!.Invoke(svc, new object?[]
                {
                    "run_alpha", Path.Combine(run1, "tool_calls.jsonl"), auditMs, CancellationToken.None
                })!).GetAwaiter().GetResult();
                string auditCsv = Encoding.UTF8.GetString(auditMs.ToArray());
                Assert(auditCsv.StartsWith("run_id,empire_index,model,tool_calls,succeeded,failed,error_codes,timeouts,retries", StringComparison.Ordinal) &&
                       auditCsv.Contains("run_alpha,0,gpt-5.4,2,1,1,", StringComparison.Ordinal) &&
                       auditCsv.Contains("'=SUM(A1:A2):1", StringComparison.Ordinal) &&
                       auditCsv.Contains(",1,2", StringComparison.Ordinal),
                    $"action-audit.csv aggregation or CSV escaping failed: {auditCsv}");

                object?[] cmpArgs = { "run_alpha,run_beta", null, null, 0 };
                bool cmpOk = (bool)svcType.GetMethod("TryBuildRunsComparison")!.Invoke(svc, cmpArgs)!;
                Assert(cmpOk && cmpArgs[1] != null, "TryBuildRunsComparison must succeed for 2 runs.");
                string cmpJson = JsonSerializer.Serialize(cmpArgs[1]);
                using var cmpDoc = JsonDocument.Parse(cmpJson);
                var firstRun = cmpDoc.RootElement.GetProperty("runs")[0];
                Assert(firstRun.GetProperty("winner").GetProperty("empireIndex").GetInt32() == 0 &&
                       firstRun.GetProperty("seats")[0].GetProperty("rank").GetInt32() == 1 &&
                       firstRun.GetProperty("seats")[0].GetProperty("winner").GetBoolean() &&
                       firstRun.GetProperty("seats")[0].GetProperty("model").GetString() == "gpt-5.4" &&
                       firstRun.GetProperty("models").GetArrayLength() >= 1,
                    $"/api/compare missing enriched per-seat/winner/model fields: {cmpJson}");

                string turnDir = Path.Combine(run1, "turns", "turn_0001");
                Directory.CreateDirectory(turnDir);
                using (var fs = File.Create(Path.Combine(turnDir, "god_view_summary.json.gz")))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                {
                    byte[] gzBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
                    {
                        Overview = new { Turn = 1, MajorEmpires = new[] { new { EmpireIndex = 0, Fame = 520.0, EraIndex = 1, MoneyStock = 50.0, ResearchNet = 5.0 } } }
                    }));
                    gz.Write(gzBytes, 0, gzBytes.Length);
                }
                var idxType = webAsm.GetType("HumankindArena.WebDashboard.RunAnalyticsIndexer")!;
                var indexer = Activator.CreateInstance(idxType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object?[] { "run_alpha", run1 }, null)!;
                string analyticsJson = (string)idxType.GetMethod("GetAnalyticsJson", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                    .Invoke(indexer, Array.Empty<object>())!;
                Assert(analyticsJson.Contains("\"toolErrorCount\":1", StringComparison.Ordinal) &&
                       analyticsJson.Contains("\"timeoutCount\":1", StringComparison.Ordinal) &&
                       analyticsJson.Contains("\"toolErrorSummary\"", StringComparison.Ordinal),
                    $"RunAnalyticsIndexer must expose toolErrorCount/timeoutCount/toolErrorSummary: {analyticsJson}");

                string progSrc = ReadRepo("src/HumankindArena.WebDashboard/Program.cs");
                Assert(progSrc.Contains("/api/export/action-audit.csv", StringComparison.Ordinal),
                    "Program.cs must map /api/export/action-audit.csv.");
                string researchHtml = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/research.html");
                Assert(researchHtml.Contains("data-max-runs=\"6\"", StringComparison.Ordinal) &&
                       researchHtml.Contains("exportActionAuditCsvLink", StringComparison.Ordinal),
                    "research.html must support 6-run multi-compare checklist and action-audit.csv link.");
                string appJs = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/app.js");
                Assert(appJs.Contains("const MAX_UI_COMPARE_RUNS = 6;", StringComparison.Ordinal) &&
                       appJs.Contains("compareRunsChecklist", StringComparison.Ordinal),
                    "app.js must allow selecting up to 6 runs for /api/compare.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R28-10 (Hygiene & Caps): All touched/added C# files <= 980 lines, SimulationOrderToolHandler <= 945, frozen files untouched
        run("R28-10 (Hygiene & Caps): Line caps <= 980 (SimulationOrderToolHandler <= 945), zero LocalEmpire/secrets & high-water files untouched", () =>
        {
            string root = FindRepoRoot();
            string[] touchedOrAdded =
            {
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/PolicyCivicAndSpawnEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/OrderVerificationPolling.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SurrenderEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Air.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Settlement.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.SettlementJournal.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Stage3Actions.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Selection.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveUnitPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/Round28OrchestratorAndPlatform20Tests.cs",
                "src/HumankindArena.OverlayHud/EmpireInspectorService.cs",
                "src/HumankindArena.OverlayHud/TopLeftOverlayForm.cs",
                "src/HumankindArena.WebDashboard/Telemetry/RunTailCache.Core.cs",
                "src/HumankindArena.WebDashboard/Telemetry/RunTailCache.LogTailers.cs",
                "src/HumankindArena.WebDashboard/TimelineArchiveBuilder.cs",
                "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsIndexer.cs",
                "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsSynthesizer.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchEndpoints.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLive.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ActionAuditExport.cs",
                "src/HumankindArena.WebDashboard/Program.cs"
            };
            foreach (string rel in touchedOrAdded)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                int cap = rel.EndsWith("SimulationOrderToolHandler.cs", StringComparison.Ordinal) ? 945 : 980;
                Assert(lines <= cap, $"Line cap exceeded for {rel}: {lines} > {cap}.");
                string raw = File.ReadAllText(full);
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must not reference LocalEmpire.");
            }
            Assert(File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "SocietyAndDiplomacyDiffVerifier.cs")).Length <= 971,
                "SocietyAndDiplomacyDiffVerifier.cs must remain untouched (<= 971 lines).");
        });
    }
}
