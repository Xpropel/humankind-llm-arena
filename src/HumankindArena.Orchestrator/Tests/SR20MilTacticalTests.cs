using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 regression suite closing SR18 semantic fallback audit findings SF-01..SF-04:
/// - SF-01 (P0): missile_strike rejects MP-drop, mission-state, and concurrent target-HP Applied promotions.
/// - SF-02 (P0): artillery_strike rejects MP-drop, Bombarding-only, and concurrent target-HP Applied promotions.
/// - SF-03 (P1): nuclear_strike rejects bare MP-drop and unconsumed/shadowed null OwnLauncherUnitGuid rows.
/// - SF-04 (P1): move_army partial-move branch requires BoundNativeChange(OrderGoTo) and rejects bare ownGenericLock.
/// </summary>
public static partial class SR20MilTacticalTests
{
    private const int Seat = 1;
    private const int Foe = 2;
    private const int Turn = 127;
    private const int Width = 12;
    private const int Height = 10;

    public static void Register(Action<string, Action> run)
    {
        RegisterArtillery312(run);
        run("SR20-1 (SF-01): missile_strike confirms only unique OwnStrikeReport or consumed missile", () =>
        {
            var before = BuildView(500, includeBattle: true);
            var cmd = StrikeCmd("missile_strike", "sr20-mis", 701UL, new[] { 73UL }, 2);
            var ticket = BoundTicket(cmd, "OrderMissileStrike");

            var consumed = BuildView(501, includeBattle: true);
            consumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701UL);
            var rConsumed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, consumed);
            Assert(rConsumed.Outcome == OrderOutcomeKind.Applied && rConsumed.Feedback.Contains("consumed", StringComparison.Ordinal),
                $"Consumed missile must verify Applied: {rConsumed.Outcome} | {rConsumed.Feedback}");

            var oneRpt = BuildView(501, includeBattle: true);
            AddStrikeReport(oneRpt, '1', "MissileStrike", 701UL, 2, 73UL);
            var rOne = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, oneRpt);
            Assert(rOne.Outcome == OrderOutcomeKind.Applied && rOne.Feedback.Contains("new matching own mission report", StringComparison.Ordinal),
                $"Unique matching missile report must verify Applied: {rOne.Outcome} | {rOne.Feedback}");

            var dupRpt = BuildView(501, includeBattle: true);
            AddStrikeReport(dupRpt, '2', "MissileStrike", 701UL, 2, 73UL);
            AddStrikeReport(dupRpt, '3', "MissileStrike", 701UL, 2, 73UL);
            var rDup = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, dupRpt);
            Assert(rDup.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rDup.Feedback.Contains("multiple new matching own strike reports", StringComparison.Ordinal),
                $"Duplicate missile reports must stay PendingOrUnverified: {rDup.Outcome} | {rDup.Feedback}");

            var onMission = BuildView(501, includeBattle: true);
            onMission.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).Units[0].Operations!.FlightState = "OnMission";
            var rMis = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, onMission);
            Assert(rMis.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rMis.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal),
                $"Unconsumed OnMission missile must stay PendingOrUnverified: {rMis.Outcome} | {rMis.Feedback}");

            var locked = BuildView(501, includeBattle: true);
            locked.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).IsLockedByAirStrike = true;
            var rLock = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, locked);
            Assert(rLock.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rLock.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal),
                $"IsLockedByAirStrike alone must stay PendingOrUnverified for missile_strike: {rLock.Outcome} | {rLock.Feedback}");

            var mpDrop = BuildView(501, includeBattle: true);
            var mpUnit = mpDrop.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).Units[0];
            mpUnit.MovementRatio = 0.5f;
            mpUnit.MovementRatioExact = 0.5m;
            var rMp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, mpDrop);
            Assert(rMp.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rMp.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rMp.Feedback.Contains("ObservedMpSpent=73:1->0.5(spent=0.5)", StringComparison.Ordinal),
                $"Missile MP drop alone must stay PendingOrUnverified with N04 split: {rMp.Outcome} | {rMp.Feedback}");

            var targetHit = BuildView(501, includeBattle: true);
            targetHit.Military.ActiveBattles[0].Report!.Units![1].HealthRatio = 0.4f;
            var rHit = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, targetHit);
            Assert(rHit.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rHit.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rHit.Feedback.Contains("visible target delta", StringComparison.Ordinal),
                $"Concurrent target HP drop alone must stay PendingOrUnverified for missile_strike: {rHit.Outcome} | {rHit.Feedback}");
        });

        run("SR20-2 (SF-02): artillery_strike confirms only unique OwnStrikeReport", () =>
        {
            var before = BuildView(500, includeBattle: true);
            var cmd = StrikeCmd("artillery_strike", "sr20-art", 33UL, new[] { 32UL }, 2);
            var ticket = BoundTicket(cmd, "OrderArtilleryStrike");

            var oneRpt = BuildView(501, includeBattle: true);
            AddStrikeReport(oneRpt, '4', "ArtilleryStrike", 33UL, 2, 32UL);
            var rOne = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, oneRpt);
            Assert(rOne.Outcome == OrderOutcomeKind.Applied && rOne.Feedback.Contains("new matching own mission report", StringComparison.Ordinal),
                $"Unique matching artillery report must verify Applied: {rOne.Outcome} | {rOne.Feedback}");

            var dupRpt = BuildView(501, includeBattle: true);
            AddStrikeReport(dupRpt, '5', "ArtilleryStrike", 33UL, 2, 32UL);
            AddStrikeReport(dupRpt, '6', "ArtilleryStrike", 33UL, 2, 32UL);
            var rDup = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, dupRpt);
            Assert(rDup.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rDup.Feedback.Contains("multiple new matching own strike reports", StringComparison.Ordinal),
                $"Duplicate artillery reports must stay PendingOrUnverified: {rDup.Outcome} | {rDup.Feedback}");

            var mpDrop = BuildView(501, includeBattle: true);
            var artUnit = mpDrop.Military.OwnArmies.Single(a => a.ArmyGuid == 33UL).Units.Single(u => u.UnitGuid == 32UL);
            artUnit.MovementRatio = 0.5f;
            artUnit.MovementRatioExact = 0.5m;
            var rMp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, mpDrop);
            Assert(rMp.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rMp.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rMp.Feedback.Contains("ObservedMpSpent=32:1->0.5(spent=0.5)", StringComparison.Ordinal),
                $"Artillery MP drop alone must stay PendingOrUnverified with N04 split: {rMp.Outcome} | {rMp.Feedback}");

            var bombarding = BuildView(501, includeBattle: true);
            bombarding.Military.OwnArmies.Single(a => a.ArmyGuid == 33UL).State = "Bombarding";
            var rBomb = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, bombarding);
            Assert(rBomb.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rBomb.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rBomb.Feedback.Contains("Bombarding", StringComparison.Ordinal),
                $"Artillery Bombarding state alone must stay PendingOrUnverified: {rBomb.Outcome} | {rBomb.Feedback}");

            var targetHit = BuildView(501, includeBattle: true);
            targetHit.Military.ActiveBattles[0].Report!.Units![1].HealthRatio = 0.4f;
            var rHit = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, targetHit);
            Assert(rHit.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rHit.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rHit.Feedback.Contains("visible target delta", StringComparison.Ordinal),
                $"Concurrent target HP drop alone must stay PendingOrUnverified for artillery_strike: {rHit.Outcome} | {rHit.Feedback}");
        });

        run("SR20-3 (SF-03): nuclear_strike blocks bare MP drop and unconsumed or shadowed null launcher rows", () =>
        {
            var before = BuildView(500);
            var cmd = StrikeCmd("nuclear_strike", "sr20-nuke", 701UL, new[] { 73UL }, 2);
            var ticket = BoundTicket(cmd, "OrderNuclearStrike");

            var boundMission = BuildView(501);
            boundMission.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, 73UL));
            boundMission.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).Units[0].Operations!.FlightState = "OnMission";
            var rBoundMission = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, boundMission);
            Assert(rBoundMission.Outcome == OrderOutcomeKind.Applied,
                $"Launcher-bound nuclear strike with OnMission must verify Applied: {rBoundMission.Outcome} | {rBoundMission.Feedback}");

            var boundConsumed = BuildView(501);
            boundConsumed.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, 73UL));
            boundConsumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701UL);
            var rBoundConsumed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, boundConsumed);
            Assert(rBoundConsumed.Outcome == OrderOutcomeKind.Applied && rBoundConsumed.Feedback.Contains("missile consumed", StringComparison.Ordinal),
                $"Launcher-bound consumed nuclear strike must verify Applied: {rBoundConsumed.Outcome} | {rBoundConsumed.Feedback}");

            var boundMpOnly = BuildView(501);
            boundMpOnly.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, 73UL));
            var nUnit = boundMpOnly.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).Units[0];
            nUnit.MovementRatio = 0.5f;
            nUnit.MovementRatioExact = 0.5m;
            var rMpOnly = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, boundMpOnly);
            Assert(rMpOnly.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rMpOnly.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rMpOnly.Feedback.Contains("launcher spent movement", StringComparison.Ordinal),
                $"Nuclear bare MP drop without mission state or consumption must stay PendingOrUnverified: {rMpOnly.Outcome} | {rMpOnly.Feedback}");

            var nullUnconsumed = BuildView(501);
            nullUnconsumed.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, null));
            nullUnconsumed.Military.OwnSquadrons.Single(s => s.SquadronGuid == 701UL).SquadronState = "OnMission";
            var rNullUnc = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, nullUnconsumed);
            Assert(rNullUnc.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rNullUnc.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal) &&
                   rNullUnc.Feedback.Contains("omitted OwnLauncherUnitGuid without consumption proof", StringComparison.Ordinal),
                $"Unconsumed null-GUID nuclear row must stay PendingOrUnverified: {rNullUnc.Outcome} | {rNullUnc.Feedback}");

            var nullShadowed = BuildView(501);
            nullShadowed.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, 74UL));
            nullShadowed.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, null));
            nullShadowed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701UL);
            var rNullShadowed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, nullShadowed);
            Assert(rNullShadowed.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rNullShadowed.Feedback.Contains("while other own launches carry launcher GUIDs", StringComparison.Ordinal),
                $"Shadowed null-GUID nuclear row must stay PendingOrUnverified even when missile is consumed: {rNullShadowed.Outcome} | {rNullShadowed.Feedback}");

            var nullConsumed = BuildView(501);
            nullConsumed.Military.ActiveNuclearStrikes.Add(NuclearRow(Turn, null));
            nullConsumed.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701UL);
            var rNullConsumed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, nullConsumed);
            Assert(rNullConsumed.Outcome == OrderOutcomeKind.Applied &&
                   rNullConsumed.Feedback.Contains("OwnLauncherUnitGuid omitted", StringComparison.Ordinal),
                $"Unshadowed null-GUID nuclear row with unique delta and consumed missile must verify Applied: {rNullConsumed.Outcome} | {rNullConsumed.Feedback}");
        });

        run("SR20-4 (SF-04): move_army partial move enforces BoundNativeChange(OrderGoTo) and rejects bare ownGenericLock", () =>
        {
            var before = MoveView(600, 0, 1m);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr20-mv",
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "33", ["tileIndex"] = "3" }
            };
            var bound = new GameActionResultDto
            {
                ActionId = "sr20-mv", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };

            var mpAfter = MoveView(601, 1, 0.5m);
            var rMp = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, bound, before, mpAfter);
            Assert(rMp.Outcome == OrderOutcomeKind.Applied && rMp.Feedback.Contains("movement spent", StringComparison.Ordinal),
                $"Bound partial move with MP spent must verify Applied: {rMp.Outcome} | {rMp.Feedback}");

            var battleLockAfter = MoveView(601, 1, 1m, lockBattle: true);
            var rBLock = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, bound, before, battleLockAfter);
            Assert(rBLock.Outcome == OrderOutcomeKind.Applied && rBLock.Feedback.Contains("specific battle unconfirmed", StringComparison.Ordinal),
                $"Bound partial move with IsLockedByBattle must verify Applied: {rBLock.Outcome} | {rBLock.Feedback}");

            var newBattleAfter = MoveView(601, 1, 1m);
            newBattleAfter.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9100UL, AttackerEmpireIndex = Seat, AttackerMainArmyGuid = 33UL,
                DefenderEmpireIndex = Foe, BattleTileIndex = 1
            });
            var rNewBat = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, bound, before, newBattleAfter);
            Assert(rNewBat.Outcome == OrderOutcomeKind.Applied && rNewBat.Feedback.Contains("joined a new active battle", StringComparison.Ordinal),
                $"Bound partial move joining own battle must verify Applied: {rNewBat.Outcome} | {rNewBat.Feedback}");

            var genericLockAfter = MoveView(601, 1, 1m, genericLock: true);
            var rGLock = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, bound, before, genericLockAfter);
            Assert(rGLock.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rGLock.Feedback.Contains("IsLocked=True; interruption cause unconfirmed", StringComparison.Ordinal),
                $"Bare ownGenericLock on partial move must stay PendingOrUnverified: {rGLock.Outcome} | {rGLock.Feedback}");

            var missingActionId = new GameActionResultDto
            {
                ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var rNoId = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, missingActionId, before, mpAfter);
            Assert(rNoId.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rNoId.Feedback.Contains("order binding to OrderGoTo Valid/Valid unconfirmed", StringComparison.Ordinal),
                $"Unbound ticket without ActionId must not promote partial move: {rNoId.Outcome} | {rNoId.Feedback}");

            var wrongOrder = new GameActionResultDto
            {
                ActionId = "sr20-mv", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var rWrongOrder = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, wrongOrder, before, newBattleAfter);
            Assert(rWrongOrder.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rWrongOrder.Feedback.Contains("order binding to OrderGoTo Valid/Valid unconfirmed", StringComparison.Ordinal),
                $"Wrong OrderType ticket must not promote partial move: {rWrongOrder.Outcome} | {rWrongOrder.Feedback}");

            var badPost = new GameActionResultDto
            {
                ActionId = "sr20-mv", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Invalid"
            };
            var rBadPost = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, badPost, before, mpAfter);
            Assert(rBadPost.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rBadPost.Feedback.Contains("order binding to OrderGoTo Valid/Valid unconfirmed", StringComparison.Ordinal),
                $"Invalid PostOrderResponse ticket must not promote partial move: {rBadPost.Outcome} | {rBadPost.Feedback}");
        });

        run("SR20-5: Touched and created SR-20 files obey caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "FieldOperationEvidence.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "StateDiffVerifier.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round12FieldOpsAndPollingTests.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR04MilTacticalTests.cs"), 1000);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR20MilTacticalTests.cs"), 1000);
        });
    }

    private static EmpireCompleteHumanView BuildView(int frame, bool includeBattle = false)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, GameId = "sr20-mil-game", LoadId = "sr20-mil-load",
                BridgeVersion = ArenaRelease.Current, Turn = Turn, SandboxFrame = frame,
                IsAlive = true, WorldWidth = Width, WorldHeight = Height, NumberOfMajorEmpires = 4,
                KnownFameStandings = new() { new() { EmpireIndex = Seat, IsSelf = true }, new() { EmpireIndex = Foe } }
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height, ExploredTileCount = 4, VisibleTileCount = 3 },
            Military = new MilitaryCompleteState()
        };
        for (int i = 0; i < 4; i++)
            v.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = i, Column = i, Row = 0, TerrainType = "Plain",
                VisibilityState = i == 3 ? "ExploredFogged" : "LiveVisible"
            });

        v.Military.OwnSquadrons.Add(new()
        {
            OwnerEmpireIndex = Seat, SquadronGuid = 701UL, TileIndex = 1, Column = 1, Row = 0, SquadronState = "Idle",
            OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false, UnitCount = 1,
            Units = new()
            {
                new()
                {
                    UnitGuid = 73UL, DefinitionName = "ThermonuclearMissile",
                    OwnAbilityTags = new() { "MissileStrike", "NuclearStrike" },
                    HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                    Operations = new() { FlightState = "Idle" }
                }
            }
        });
        v.Military.OwnArmies.Add(new()
        {
            OwnerEmpireIndex = Seat, ArmyGuid = 33UL, TileIndex = 0, Column = 0, Row = 0, State = "Idle", IsLocked = false, UnitsTotalCount = 1,
            Units = new()
            {
                new()
                {
                    UnitGuid = 32UL, DefinitionName = "SiegeArtillery", HealthRatio = 1f, MovementRatio = 1f, MovementRatioExact = 1m,
                    Operations = new() { BombardPerTurn = 2 }, OwnAbilityTags = new() { "Artillery" }
                }
            }
        });
        v.Military.VisibleForeignArmies.Add(new()
        {
            OwnerEmpireIndex = Foe, ArmyGuid = 500UL, TileIndex = 2, Column = 2, Row = 0, HealthRatio = 1f, UnitsTotalCount = 2
        });
        v.Map.ExploredHexTiles[2].VisibleArmyGuid = 500UL;

        if (includeBattle)
        {
            v.Military.ActiveBattles.Add(new()
            {
                BattleGuid = 99UL, BattleState = "ContenderRound", CurrentRound = 1, MaximumRoundCount = 3,
                AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe, EmpirePlayingIndex = Seat,
                ViewerTurn = new()
                {
                    EmpireIndex = Seat, PlayerControlEnabled = true, BattleState = "ContenderRound", ViewerRole = "Attacker",
                    VisibleArenaTiles = new() { 0, 1, 2 },
                    VisibleFortifications = new() { new() { TileIndex = 2, EmpireIndex = Foe, HealthRatio = 1f, VisibleGroupRole = "Defender" } }
                },
                Report = new()
                {
                    Available = true, RoundCount = 1, AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe,
                    Units = new()
                    {
                        new() { EmpireIndex = Seat, UnitGuid = 44UL, BattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0, HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "OwnInfantry" },
                        new() { EmpireIndex = Foe, UnitGuid = 0UL, BattleUnitGuid = 0UL, TileIndex = 2, Column = 2, Row = 0, HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "EnemyLineInfantry" }
                    }
                }
            });
        }
        return v;
    }

    private static EmpireCompleteHumanView MoveView(int frame, int tile, decimal mp, bool lockBattle = false, bool genericLock = false)
    {
        var v = BuildView(frame);
        v.Military.OwnArmies.Clear();
        v.Military.OwnArmies.Add(new()
        {
            ArmyGuid = 33UL, OwnerEmpireIndex = Seat, TileIndex = tile, Column = tile % Width, Row = tile / Width,
            IsLocked = genericLock, MovementSpeed = 4f,
            OwnCondition = new() { IsLockedByBattle = lockBattle },
            Units = new() { new() { UnitGuid = 24UL, MovementRatio = (float)mp, MovementRatioExact = mp } }
        });
        return v;
    }

    private static GameActionCommandDto StrikeCmd(string actionType, string id, ulong parent, ulong[] units, int tile) =>
        new() { ActionId = id, ActionType = actionType, Parameters = StrikePreviewRules.Parameters(actionType, parent, units, tile) };

    private static GameActionResultDto BoundTicket(GameActionCommandDto cmd, string orderType) =>
        new() { ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = orderType, Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid" };

    private static void AddStrikeReport(EmpireCompleteHumanView view, char token, string action, ulong formation, int tile, params ulong[] unitIds)
    {
        string id = new string(token, 64);
        view.Military.ReportAcknowledgements.Add(new()
        {
            Action = "ack_bombardment", Phase = action, TileIndex = tile, OwnParticipationVerified = true,
            Viewer = Seat, Turn = view.Meta.Turn, ReportId = id
        });
        view.Military.OwnStrikeReports.Add(new()
        {
            Viewer = Seat, AsInitiator = true, Action = action, OwnFormation = formation,
            TileIndex = tile, OwnUnitIds = unitIds.ToList(), SourceReportId = id
        });
    }

    private static NuclearStrikeDto NuclearRow(int turn, ulong? launcherGuid, int tile = 2) =>
        new()
        {
            InstigatorEmpireIndex = Seat, TargetEmpireIndex = Foe, TargetTileIndex = tile,
            TargetColumn = tile % Width, TargetRow = tile / Width, Radius = 2,
            TurnLaunched = turn, TurnToTrigger = turn + 1, OwnLauncherUnitGuid = launcherGuid, IsCanceled = false
        };

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        Assert(!text.Contains("\r\n", StringComparison.Ordinal), $"{Path.GetFileName(path)} must be pure LF.");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR20-MilTactical assertion failed: " + message);
    }
}
