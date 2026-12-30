using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound18ABattleTargetsAndMarkupTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 42, int majorCount = 4)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r18a",
                LoadId = "load-r18a",
                SandboxFrame = 4800,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = majorCount,
                IsAlive = true,
                IsInBattle = true,
                FameLeaderboardEnabled = true,
                OwnFameExact = 1200m,
                OwnFameRank = seat,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, EmpireName = $"Empire{seat}", IsSelf = true, IsAlive = true, EraIndex = 2, Rank = seat },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", IsSelf = false, IsAlive = true, EraIndex = 2, Rank = 1 }
                },
                EmpireInfo = new EmpireInfoExtraDto()
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentEraName = "Classical",
                CurrentFactionName = "Civilization_Era2_Romans",
                CurrentFactionLocalizedName = "Romans",
                EraStarsEarned = 3,
                EraStarsRequired = 7
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>()
            }
        };
    }

    private static void AddLiveHex(EmpireCompleteHumanView view, int col, int row)
    {
        int tile = row * view.Meta.WorldWidth + col;
        view.Map.HexTilesIncluded = true;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile,
            Column = col,
            Row = row,
            VisibilityState = "LiveVisible",
            TerrainType = "Grassland"
        });
    }

    private static BattleCompleteState BuildBattle(
        EmpireCompleteHumanView view,
        ulong battleGuid,
        int attackerIndex,
        int defenderIndex,
        string phase,
        int round,
        bool includeTurn = true,
        bool playerControlEnabled = true,
        bool requireManualBattles = false,
        bool alreadyConfirmed = false)
    {
        int atkCol = 12, atkRow = 0;
        int defCol = 13, defRow = 0;
        int atkTile = atkRow * view.Meta.WorldWidth + atkCol;
        int defTile = defRow * view.Meta.WorldWidth + defCol;
        AddLiveHex(view, atkCol, atkRow);
        AddLiveHex(view, defCol, defRow);

        bool isContenderRound = string.Equals(phase, BattleActionPolicy.StateContenderRound, StringComparison.OrdinalIgnoreCase);
        bool isConfirmation = string.Equals(phase, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase);
        bool isDeployment = string.Equals(phase, BattleActionPolicy.StateDeployment, StringComparison.OrdinalIgnoreCase);

        var battle = new BattleCompleteState
        {
            BattleGuid = battleGuid,
            BattleType = "Normal",
            BattleState = phase,
            IsFinished = string.Equals(phase, BattleActionPolicy.StateFinished, StringComparison.OrdinalIgnoreCase),
            IsAmbush = false,
            CurrentRound = round,
            MaximumRoundCount = 3,
            EmpirePlayingIndex = isContenderRound ? defenderIndex : -1,
            AttackerEmpireIndex = attackerIndex,
            DefenderEmpireIndex = defenderIndex,
            AttackerConfirmationReady = false,
            DefenderConfirmationReady = alreadyConfirmed,
            CanHumanInstantResolve = isConfirmation,
            BattleTileIndex = defTile,
            BattleColumn = defCol,
            BattleRow = defRow,
            BattleUnits = new List<BattleUnitDto>
            {
                new()
                {
                    EmpireIndex = attackerIndex,
                    State = "Deployed",
                    TileIndex = atkTile,
                    Column = atkCol,
                    Row = atkRow,
                    IsVisibleToViewer = true
                },
                new()
                {
                    OwnBattleUnitGuid = 9001UL,
                    EmpireIndex = defenderIndex,
                    State = "Deployed",
                    TileIndex = defTile,
                    Column = defCol,
                    Row = defRow,
                    IsVisibleToViewer = true
                }
            },
            ViewerTurn = !includeTurn ? null! : new BattleViewerTurnDto
            {
                EmpireIndex = defenderIndex,
                CurrentTurn = 1,
                BattleState = phase,
                ViewerRole = "Defender",
                OwnGroupRole = "Defender",
                OwnContenderVerified = true,
                OwnConfirmationReady = alreadyConfirmed,
                DeploymentReady = isDeployment ? false : null,
                UnstackReady = string.Equals(phase, BattleActionPolicy.StateUnstack, StringComparison.OrdinalIgnoreCase) ? false : null,
                ForceAIControl = false,
                AutoDeploy = false,
                PlayerControlEnabled = playerControlEnabled,
                RequireManualBattles = requireManualBattles,
                CanConfirmNow = isConfirmation && !alreadyConfirmed,
                CanRequestInstantResolveNow = isConfirmation && !alreadyConfirmed,
                CanRetreatNow = isConfirmation && !alreadyConfirmed,
                CanSurrenderNow = false,
                CanAcknowledgeResultNow = false,
                CanSetAiControlNow = false,
                CanSetAutoDeployNow = false,
                VisibleArenaTiles = new List<int> { atkTile, defTile },
                ViewerDeploymentTiles = isDeployment ? new List<int> { defTile } : null!
            },
            Report = new BattleReportDto
            {
                Available = true,
                CanHumanInstantResolve = isConfirmation,
                SimulationBattleState = phase,
                RoundCount = round,
                MaximumRoundPerTurn = 3,
                AttackerEmpireIndex = attackerIndex,
                DefenderEmpireIndex = defenderIndex,
                AttackerTileIndex = atkTile,
                DefenderTileIndex = defTile,
                Attacker = new BattleReportGroupDto { Role = "Attacker", LeaderEmpireIndex = attackerIndex },
                Defender = new BattleReportGroupDto { Role = "Defender", LeaderEmpireIndex = defenderIndex },
                Units = new List<BattleReportUnitDto>
                {
                    new()
                    {
                        BattleUnitGuid = 8001UL,
                        UnitGuid = 8101UL,
                        EmpireIndex = attackerIndex,
                        DefinitionName = "LandUnit_Era1_Common_Warrior",
                        LocalizedName = "Warrior",
                        BattleUnitState = "Deployed",
                        TileIndex = atkTile,
                        Column = atkCol,
                        Row = atkRow,
                        HealthRatio = 1f,
                        IsVisibleToViewer = true
                    },
                    new()
                    {
                        BattleUnitGuid = 9001UL,
                        UnitGuid = 9101UL,
                        EmpireIndex = defenderIndex,
                        DefinitionName = "LandUnit_Era1_Common_Scout",
                        LocalizedName = "Scout",
                        BattleUnitState = "Deployed",
                        TileIndex = defTile,
                        Column = defCol,
                        Row = defRow,
                        HealthRatio = 1f,
                        IsVisibleToViewer = true,
                        CanMove = true,
                        CanAttack = isContenderRound,
                        ViewerTurn = new BattleViewerUnitTurnDto
                        {
                            IsTurnFinished = false,
                            IsDeployedAndIdle = true,
                            MovementRatio = 1f,
                            AttackRange = 1f,
                            VisionRange = 4f
                        }
                    }
                }
            }
        };

        // Add an own reinforcement army to verify :targets never falls through to dump reinforcements or full roster.
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 55001UL,
            OwnerEmpireIndex = defenderIndex,
            TileIndex = defTile + 1,
            Column = defCol + 1,
            Row = defRow
        });
        battle.Reinforcements.Add(new BattleReinforcementDto
        {
            ArmyGuid = 55001UL,
            EmpireIndex = defenderIndex,
            TileIndex = defTile + 1,
            OwnCandidate = true,
            IsVisibleToViewer = true,
            CanJoinHere = true
        });
        return battle;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR18A-1: BattleTurnPanel (battle:47366, :roster, :targets, :terrain) renders Minor#4 (never attacking E4) and BattleContacts renders Minor#4 (x,y) while keeping majors as E0/E1", () =>
        {
            var view = BuildBaseView(seat: 0, majorCount: 4);
            var battle = BuildBattle(view, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1);
            view.Military.ActiveBattles.Add(battle);

            string[] selectors = { "battle:47366", "battle:47366:roster", "battle:47366:targets", "battle:47366:terrain" };
            foreach (string sel in selectors)
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains("Current leaders: attacking Minor#4, defending E0.", StringComparison.Ordinal) &&
                       !rendered.Contains("attacking E4", StringComparison.Ordinal) &&
                       !rendered.Contains("defending E4", StringComparison.Ordinal),
                    $"{sel} must render unmet minor attacker as Minor#4 (never attacking E4):\n{rendered}");
                if (sel.EndsWith(":roster", StringComparison.Ordinal) || sel.EndsWith(":targets", StringComparison.Ordinal))
                {
                    Assert(!rendered.Contains("E4", StringComparison.Ordinal),
                        $"{sel} must contain zero E4 labels:\n{rendered}");
                }
            }

            // Named minor faction renders Minor#4("Rebels from the Indians") across all 4 battle views.
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "Rebels from the Indians",
                IsPeaceful = false
            });
            foreach (string sel in selectors)
            {
                string rendered = EnginePanelInspector.InspectPanel(view, "military", sel);
                Assert(rendered.Contains("Current leaders: attacking Minor#4(\"Rebels from the Indians\"), defending E0.", StringComparison.Ordinal) &&
                       !rendered.Contains("attacking E4", StringComparison.Ordinal) &&
                       !rendered.Contains("defending E4", StringComparison.Ordinal),
                    $"{sel} must render named minor attacker as Minor#4(\"Rebels from the Indians\") (never attacking E4):\n{rendered}");
            }

            // BattleContacts in ContenderRound: named minor, unmet minor, and major E1 opponent.
            var roundView = BuildBaseView(seat: 0, majorCount: 4);
            roundView.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "Rebels from the Indians",
                IsPeaceful = false
            });
            var roundBattle = BuildBattle(roundView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "ContenderRound", round: 1);
            roundView.Military.ActiveBattles.Add(roundBattle);

            string namedContacts = EnginePanelInspector.BattleContacts(roundView, roundBattle);
            string roundTargets = EnginePanelInspector.InspectPanel(roundView, "military", "battle:47366:targets");
            Assert(namedContacts.Contains("Minor#4(\"Rebels from the Indians\") (12,0)", StringComparison.Ordinal) &&
                   !namedContacts.Contains("E4 (12,0)", StringComparison.Ordinal) &&
                   roundTargets.Contains("Minor#4(\"Rebels from the Indians\") (12,0)", StringComparison.Ordinal) &&
                   !roundTargets.Contains("E4", StringComparison.Ordinal),
                $"Named minor BattleContacts/targets must render Minor#4(\"Rebels from the Indians\") (12,0):\n{namedContacts}\n---\n{roundTargets}");

            roundView.Diplomacy.KnownMinorFactions.Clear();
            string unmetContacts = EnginePanelInspector.BattleContacts(roundView, roundBattle);
            Assert(unmetContacts.Contains("Minor#4 (12,0)", StringComparison.Ordinal) &&
                   !unmetContacts.Contains("E4", StringComparison.Ordinal),
                $"Unmet minor BattleContacts must render Minor#4 (12,0) (never E4):\n{unmetContacts}");

            // Major empire opponent E1 keeps E1/E0 labels cleanly.
            var majorView = BuildBaseView(seat: 0, majorCount: 4);
            var majorBattle = BuildBattle(majorView, 47367UL, attackerIndex: 1, defenderIndex: 0, phase: "ContenderRound", round: 1);
            majorView.Military.ActiveBattles.Add(majorBattle);
            string majorContacts = EnginePanelInspector.BattleContacts(majorView, majorBattle);
            string majorPanel = EnginePanelInspector.InspectPanel(majorView, "military", "battle:47367:targets");
            Assert(majorContacts.Contains("E1 (12,0)", StringComparison.Ordinal) &&
                   majorPanel.Contains("Current leaders: attacking E1, defending E0.", StringComparison.Ordinal) &&
                   !majorPanel.Contains("Minor#1", StringComparison.Ordinal),
                $"Major empire opponent must remain E1 (and defender E0):\n{majorContacts}\n---\n{majorPanel}");
        });

        runTest("DeepR18A-2: battle:<id>:targets in Confirmation/Deployment/Unstack (including turn==null and !PlayerControlEnabled) explains ContenderRound-only targets + routing hints without full-panel dump, preserving Siege <500 chars and ContenderRound intact", () =>
        {
            // (a) Confirmation with PlayerControlEnabled=true and live validators.
            var confirmView = BuildBaseView(seat: 0, majorCount: 4);
            var confirmBattle = BuildBattle(confirmView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1);
            confirmView.Military.ActiveBattles.Add(confirmBattle);
            string confirmTargets = EnginePanelInspector.InspectPanel(confirmView, "military", "battle:47366:targets");
            Assert(confirmTargets.Contains("battle:47366:attacks:<x>:<y>", StringComparison.Ordinal) &&
                   confirmTargets.Contains("battle:47366:unit:<battleUnitId>:targets", StringComparison.Ordinal) &&
                   confirmTargets.Contains("`ContenderRound`", StringComparison.Ordinal) &&
                   confirmTargets.Contains("(not in `Confirmation`)", StringComparison.Ordinal) &&
                   confirmTargets.Contains("battle_command(battleId=\"47366\", action=<instant|confirm|retreat>)", StringComparison.Ordinal),
                $"Confirmation :targets must explain ContenderRound-only targets and include live battle_command routing hint:\n{confirmTargets}");
            Assert(!confirmTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal) &&
                   !confirmTargets.Contains("Phase eligibility:", StringComparison.Ordinal) &&
                   !confirmTargets.Contains("- Own Scout", StringComparison.Ordinal),
                $"Confirmation :targets must NOT fall through to dump reinforcements or full battle panel:\n{confirmTargets}");

            // (b) Confirmation honoring RequireManualBattles=true (omits instant).
            var manualView = BuildBaseView(seat: 0, majorCount: 4);
            manualView.Military.ActiveBattles.Add(BuildBattle(
                manualView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1, requireManualBattles: true));
            string manualTargets = EnginePanelInspector.InspectPanel(manualView, "military", "battle:47366:targets");
            Assert(manualTargets.Contains("battle_command(battleId=\"47366\", action=<confirm|retreat>)", StringComparison.Ordinal) &&
                   !manualTargets.Contains("action=<instant", StringComparison.Ordinal),
                $"Confirmation :targets must honor RequireManualBattles by excluding instant:\n{manualTargets}");

            // (c) Confirmation honoring AlreadyConfirmed.
            var confirmedView = BuildBaseView(seat: 0, majorCount: 4);
            confirmedView.Military.ActiveBattles.Add(BuildBattle(
                confirmedView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1, alreadyConfirmed: true));
            string alreadyConfirmedTargets = EnginePanelInspector.InspectPanel(confirmedView, "military", "battle:47366:targets");
            Assert(alreadyConfirmedTargets.Contains("Your confirmation has been recorded. No further confirmation needed.", StringComparison.Ordinal) &&
                   !alreadyConfirmedTargets.Contains("action=<confirm", StringComparison.Ordinal) &&
                   !alreadyConfirmedTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal),
                $"Already-confirmed Confirmation :targets must honor AlreadyConfirmed and avoid full panel dump:\n{alreadyConfirmedTargets}");

            // (d) Confirmation with turn == null (must NOT fall through to full battle panel / read-only dump).
            var nullTurnView = BuildBaseView(seat: 0, majorCount: 4);
            nullTurnView.Military.ActiveBattles.Add(BuildBattle(
                nullTurnView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1, includeTurn: false));
            string nullTurnTargets = EnginePanelInspector.InspectPanel(nullTurnView, "military", "battle:47366:targets");
            Assert(nullTurnTargets.Contains("`ContenderRound`", StringComparison.Ordinal) &&
                   nullTurnTargets.Contains("(not in `Confirmation`)", StringComparison.Ordinal) &&
                   nullTurnTargets.Contains("Own battle inputs unavailable. Refresh the military panel.", StringComparison.Ordinal) &&
                   !nullTurnTargets.Contains("Unit status is read-only", StringComparison.Ordinal) &&
                   !nullTurnTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal) &&
                   !nullTurnTargets.Contains("- Own Scout", StringComparison.Ordinal),
                $"turn==null Confirmation :targets must return cleanly with explanation + hint and never fall through:\n{nullTurnTargets}");

            // (e) Confirmation with !PlayerControlEnabled (must NOT fall through to full battle panel).
            var noControlView = BuildBaseView(seat: 0, majorCount: 4);
            noControlView.Military.ActiveBattles.Add(BuildBattle(
                noControlView, 47366UL, attackerIndex: 4, defenderIndex: 0, phase: "Confirmation", round: -1, playerControlEnabled: false));
            string noControlTargets = EnginePanelInspector.InspectPanel(noControlView, "military", "battle:47366:targets");
            Assert(noControlTargets.Contains("(not in `Confirmation`)", StringComparison.Ordinal) &&
                   noControlTargets.Contains("battle_command(battleId=\"47366\", action=<instant|confirm|retreat>)", StringComparison.Ordinal) &&
                   !noControlTargets.Contains("Phase eligibility:", StringComparison.Ordinal) &&
                   !noControlTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal) &&
                   !noControlTargets.Contains("- Own Scout", StringComparison.Ordinal),
                $"!PlayerControlEnabled Confirmation :targets must include routing hint and never fall through:\n{noControlTargets}");

            // (f) Deployment and Unstack (plus DeploymentAcknowledge/UnstackAcknowledge/Initialized/Start/Finished).
            foreach (string prePhase in new[] { "Deployment", "DeploymentAcknowledge", "Unstack", "UnstackAcknowledge", "Initialized", "Start", "Finished" })
            {
                var pView = BuildBaseView(seat: 0, majorCount: 4);
                var pBattle = BuildBattle(pView, 47370UL, attackerIndex: 4, defenderIndex: 0, phase: prePhase, round: -1);
                pView.Military.ActiveBattles.Add(pBattle);
                string rendered = EnginePanelInspector.InspectPanel(pView, "military", "battle:47370:targets");
                Assert(rendered.Contains("`ContenderRound`", StringComparison.Ordinal) &&
                       rendered.Contains($"(not in `{prePhase}`)", StringComparison.Ordinal) &&
                       !rendered.Contains("Reinforcement armyId=", StringComparison.Ordinal) &&
                       !rendered.Contains("Phase eligibility:", StringComparison.Ordinal) &&
                       !rendered.Contains("- Own Scout", StringComparison.Ordinal),
                    $"{prePhase} :targets must explain ContenderRound-only targeting without dumping the full battle panel:\n{rendered}");
                if (prePhase == "Deployment")
                {
                    Assert(rendered.Contains("end_deployment", StringComparison.Ordinal),
                        $"Deployment :targets must include live end_deployment routing hint:\n{rendered}");
                }
            }

            // (g) Siege/WaitTurn :targets preserves DeepR8B-2 (<500 chars, no validators/SiegeWorks/WallHP).
            var siegeView = BuildBaseView(seat: 0, majorCount: 4);
            siegeView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 45641UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = 0,
                MaximumRoundCount = 18,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 12 * 76 + 34,
                BattleColumn = 34,
                BattleRow = 12,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    CurrentTurn = 1,
                    BattleState = "Siege",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    PlayerControlEnabled = true,
                    CanContinueSiegeNow = true,
                    CanAbandonSiegeNow = true
                },
                Report = new BattleReportDto { Available = true, RoundCount = -1 }
            });
            siegeView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 45640UL,
                BattleGuid = 45641UL,
                SettlementGuid = 8801UL,
                SettlementName = "Kyoto",
                SiegeState = "WaitTurn",
                TileIndex = 12 * 76 + 34,
                Column = 34,
                Row = 12,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SettlementFortification = 85f,
                SiegeWorksStock = 20f,
                SiegeWorksMax = 40f,
                SiegeWorksNet = 10f,
                SiegeDataSource = "L1",
                IsVisibleToViewer = true
            });
            string siegeTargets = EnginePanelInspector.InspectPanel(siegeView, "military", "battle:45641:targets");
            Assert(siegeTargets.Length < 500 &&
                   siegeTargets.Contains("Kyoto", StringComparison.Ordinal) &&
                   siegeTargets.Contains("siege_command(battleId=\"45641\"", StringComparison.Ordinal) &&
                   !siegeTargets.Contains("Game validators |", StringComparison.Ordinal) &&
                   !siegeTargets.Contains("SiegeWorks=", StringComparison.Ordinal),
                $"Siege/WaitTurn :targets must preserve compact <500 char DeepR8B-2 parity (len={siegeTargets.Length}):\n{siegeTargets}");

            // (h) ContenderRound :targets remains intact (shows BattleContacts + attack units, never pre-tactical notice).
            var activeView = BuildBaseView(seat: 0, majorCount: 4);
            activeView.Military.ActiveBattles.Add(BuildBattle(
                activeView, 47368UL, attackerIndex: 1, defenderIndex: 0, phase: "ContenderRound", round: 1));
            string activeTargets = EnginePanelInspector.InspectPanel(activeView, "military", "battle:47368:targets");
            Assert(activeTargets.Contains("Currently visible opposing unit cells E1 (12,0).", StringComparison.Ordinal) &&
                   activeTargets.Contains("Can attack (check the target first) 9001@(13,0)", StringComparison.Ordinal) &&
                   !activeTargets.Contains("are only evaluated during", StringComparison.Ordinal) &&
                   !activeTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal),
                $"ContenderRound :targets must stay intact with live contacts and attackable units:\n{activeTargets}");

            // (i) ContenderRound :targets with !PlayerControlEnabled still returns cleanly without dumping full panel.
            var passiveRoundView = BuildBaseView(seat: 0, majorCount: 4);
            passiveRoundView.Military.ActiveBattles.Add(BuildBattle(
                passiveRoundView, 47369UL, attackerIndex: 4, defenderIndex: 0, phase: "ContenderRound", round: 1, playerControlEnabled: false));
            string passiveRoundTargets = EnginePanelInspector.InspectPanel(passiveRoundView, "military", "battle:47369:targets");
            Assert(passiveRoundTargets.Contains("Currently visible opposing unit cells Minor#4 (12,0).", StringComparison.Ordinal) &&
                   !passiveRoundTargets.Contains("Reinforcement armyId=", StringComparison.Ordinal) &&
                   !passiveRoundTargets.Contains("- Own Scout", StringComparison.Ordinal),
                $"!PlayerControlEnabled ContenderRound :targets must return cleanly without dumping full battle panel:\n{passiveRoundTargets}");
        });

        runTest("SR274 visible battle contacts do not grant an input window", () =>
        {
            var v=BuildBaseView(seat:0);
            v.Meta.BridgeVersion="0.6.20";
            var b=BuildBattle(v,47370UL,attackerIndex:1,defenderIndex:0,phase:"ContenderRound",round:1);
            b.ArenaSize=5;
            b.Report.Units[0].BattleUnitGuid=0;
            b.Report.Units[0].UnitGuid=0;
            v.Military.ActiveBattles.Add(b);
            string Contacts()=>EnginePanelInspector.BattleContacts(v,b);
            const string seen="Currently visible opposing unit cells E1 (12,0).";
            const string original=seen+" Read battle:47370:attacks:<x>:<y> for your actors against one contact or battle:"+
                "47370:unit:<own battleUnitId>:targets for legal attack previews. Check additional pages if listed.";
            Assert(Contacts()==original,"Active actor instructions changed.");
            void NoPreview()
            {
                string line=Contacts();
                string panel=EnginePanelInspector.InspectPanel(v,"military","battle:47370:targets");
                Assert(line.StartsWith(seen,StringComparison.Ordinal) &&
                    line.Contains("Check battle:47370:roster for current controls.") &&
                    !line.Contains(":attacks:") && !line.Contains(":unit:") && panel.Contains(line),
                    "Available contacts were hidden or an unavailable cursor was recommended.");
                foreach(string key in new[]{"battle:47370:attacks:12:0","battle:47370:unit:9001:targets"})
                {
                    var r=Tools.LiveBattleCellPanel.ReadAsync(v,0,v.Meta.Turn,key,null,
                        (request,ct)=>throw new InvalidOperationException("Out-of-phase cursor called."),default)
                        .GetAwaiter().GetResult();
                    Assert(!r.Succeeded && r.ErrorCode=="BattleCellUnavailable" && r.AuditedActions.Count==0 &&
                        ReferenceEquals(v,r.UpdatedView),"Selection guard changed.");
                }
            }
            b.EmpirePlayingIndex=1;
            NoPreview();
            b.EmpirePlayingIndex=0;
            b.ViewerTurn.PlayerControlEnabled=false;
            NoPreview();
            b.ViewerTurn.PlayerControlEnabled=true;
            b.ViewerTurn.ForceAIControl=true;
            NoPreview();
            b.ViewerTurn.ForceAIControl=false;
            Assert(Contacts()==original,"Restored own input retained stale advice.");
            b.EmpirePlayingIndex=1;
            v.Military.ActiveBattles.Add(b);
            Assert(Contacts().Contains("Check the military panel") && !Contacts().Contains("47370:roster"),
                "Duplicate battle selector given as unique.");
            v.Military.ActiveBattles.RemoveAt(1);
            b.Report.Units[0].IsVisibleToViewer=false;
            b.BattleUnits[0].IsVisibleToViewer=false;
            Assert(Contacts().Contains("No opposing unit is confirmed visible") && !Contacts().Contains("(12,0)"),
                "An unseen position persisted.");
            b.ViewerTurn.EmpireIndex=1;
            Assert(Contacts()=="","Different seat gained a contact.");
        });

        runTest("DeepR18A-3: military panel BestNavalTransport= has zero nested or double backticks", () =>
        {
            var nestedBacktickRegex = new Regex(@"BestNavalTransport=`[^`\r\n]*\(`[^`\r\n]+`\)`", RegexOptions.CultureInvariant);
            foreach (string defName in new[] { "NavalTransport_Era4_Common_TransportCaravels", "Unit_NavalTransport_Era5_SteamTransport" })
            {
                var view = BuildBaseView(seat: 0, majorCount: 4);
                view.Military.OwnBestNavalTransportDefinitionName = defName;
                string overview = EnginePanelInspector.InspectPanel(view, "military", null);
                string expectedLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, defName);
                Assert(overview.Contains($"BestNavalTransport={expectedLabel}", StringComparison.Ordinal),
                    $"Military overview must render BestNavalTransport directly from FormatDefinitionLabel ({expectedLabel}):\n{overview}");
                Assert(!nestedBacktickRegex.IsMatch(overview) &&
                       !overview.Contains("BestNavalTransport=``", StringComparison.Ordinal),
                    $"Military overview BestNavalTransport= must have zero nested or double backticks:\n{overview}");
            }
        });

        runTest("DeepR18A-4: Strict line caps (MilitaryAndDiplomacyPanels.cs <= 975, all others <= 980) and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/BattleRoster.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound18ABattleTargetsAndMarkupTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 18A owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
