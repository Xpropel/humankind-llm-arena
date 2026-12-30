using System;
using System.Collections.Generic;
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

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 regression suite covering:
/// - Live T148 P0 (bridge_feedback #1): EngagementEvidence recognizes BattleThirdPartyReinforcement ally loans on OrderJoinBattle.
/// - SF-12 (P1): MilitaryDiffVerifier fails closed on live transfer_units and blank-OrderType live ransack_tile.
/// - SF-17 (P2): Military timer formatters mask negative and int.MaxValue sentinels across ops/military/roster panels.
/// - #490: FormatHumanizedHealFailureReason / FormatArmyHealStatusTag forward highCapacity to FormatArmyDamagedUnitsSummary.
/// - Live T147 friction: LiveBattleCellPanel emits anti-loop guidance on BattleCellUnavailable without repeating :around / same cell.
/// </summary>
public static class SR21MilTacticalTests
{
    private const int Seat = 1;
    private const int Ally = 3;
    private const int Foe = 2;
    private const int Turn = 148;
    private const int Width = 12;
    private const int Height = 10;

    public static void Register(Action<string, Action> run)
    {
        run("SR21-1 (T148 P0): EngagementEvidence confirms unique BattleThirdPartyReinforcement loan and rejects ambiguous or fake loans", () =>
        {
            var before = BuildJoinView(219, includeOwnArmy: true);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr21-join",
                ActionType = "join_battle",
                Parameters = new() { ["armyGuid"] = "3625", ["battleGuid"] = "8085" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr21-join", ActionType = "join_battle", Succeeded = true,
                OrderType = "OrderJoinBattle", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            int unknownOriginal = 0 - 1;
            MercenaryInfoDto MakeLoan(bool thirdParty = true, int lender = Seat, int renter = Ally, int? started = Turn) => new()
            {
                ArmyGuid = 3625UL,
                BattleThirdPartyReinforcement = thirdParty,
                LenderEmpireIndex = lender,
                RenterEmpireIndex = renter,
                OriginalLenderEmpireIndex = unknownOriginal,
                NumberOfTurnRemaining = 1,
                TurnWhenRentingStarted = started
            };

            var goodAfter = BuildJoinView(224, includeOwnArmy: false);
            goodAfter.Economy.MercenaryInfos.Add(MakeLoan());
            var rOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, goodAfter);
            Assert(rOk.Outcome == OrderOutcomeKind.Applied &&
                   rOk.Feedback.Contains("3rd-party battle reinforcement", StringComparison.Ordinal) &&
                   rOk.Feedback.Contains("E1 to E3", StringComparison.Ordinal),
                $"Verified third-party battle loan must confirm Applied: {rOk.Outcome} | {rOk.Feedback}");

            var notThirdParty = BuildJoinView(224, includeOwnArmy: false);
            notThirdParty.Economy.MercenaryInfos.Add(MakeLoan(thirdParty: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, notThirdParty).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Non-third-party mercenary row must not confirm OrderJoinBattle.");

            var dupLoan = BuildJoinView(224, includeOwnArmy: false);
            dupLoan.Economy.MercenaryInfos.Add(MakeLoan());
            dupLoan.Economy.MercenaryInfos.Add(MakeLoan(thirdParty: false));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, dupLoan).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Duplicate MercenaryInfoDto rows for the same army must fail closed.");

            var wrongRenter = BuildJoinView(224, includeOwnArmy: false);
            wrongRenter.Economy.MercenaryInfos.Add(MakeLoan(renter: 4));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, wrongRenter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Loan to an empire outside the battle must fail closed.");

            var wrongTurn = BuildJoinView(224, includeOwnArmy: false);
            wrongTurn.Economy.MercenaryInfos.Add(MakeLoan(started: Turn - 1));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, wrongTurn).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Stale TurnWhenRentingStarted loan must fail closed.");

            var stillOwned = BuildJoinView(224, includeOwnArmy: true);
            stillOwned.Economy.MercenaryInfos.Add(MakeLoan());
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, stillOwned).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Army still inside OwnArmies without Member(next) must fail closed.");

            var preExisting = BuildJoinView(219, includeOwnArmy: true);
            preExisting.Economy.MercenaryInfos.Add(MakeLoan());
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, preExisting, goodAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Pre-existing loan row in before snapshot must fail closed.");

            var nullBefore = BuildJoinView(219, includeOwnArmy: true);
            nullBefore.Economy.MercenaryInfos = null!;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, nullBefore, goodAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Null pre-order MercenaryInfos must fail closed.");
        });

        run("SR21-2 (SF-12): MilitaryDiffVerifier rejects live transfer_units and blank-OrderType live ransack_tile while preserving legacy replay", () =>
        {
            var tryMil = typeof(SimulationOrderToolHandler).GetMethod(
                "TryVerifyMilitaryDiff",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(tryMil != null, "Could not locate TryVerifyMilitaryDiff.");

            (bool VerifiedOk, string Feedback)? Invoke(GameActionCommandDto cmd, GameActionResultDto res,
                EmpireCompleteHumanView before, EmpireCompleteHumanView after, string act) =>
                ((ValueTuple<bool, string>?)tryMil!.Invoke(null, new object[] { Seat, cmd, res, before, after, cmd.Parameters, act, Width }));

            var trBefore = BuildMilitaryView(ArenaRelease.Current, 10);
            trBefore.Military.OwnArmies.Add(new() { ArmyGuid = 20UL, OwnerEmpireIndex = Seat, TileIndex = 1, Units = new() { new() { UnitGuid = 201UL } } });
            var trAfter = BuildMilitaryView(ArenaRelease.Current, 11);
            trAfter.Military.OwnArmies.Clear();
            trAfter.Military.OwnArmies.Add(new() { ArmyGuid = 20UL, OwnerEmpireIndex = Seat, TileIndex = 1, Units = new() { new() { UnitGuid = 201UL }, new() { UnitGuid = 301UL } } });
            var trCmd = new GameActionCommandDto
            {
                ActionId = "sr21-tr", ActionType = "transfer_units",
                Parameters = new() { ["sourceArmyGuid"] = "10", ["targetArmyGuid"] = "20" }
            };
            var trLive = Invoke(trCmd, new() { ActionId = "sr21-tr", Succeeded = true, OrderType = "" }, trBefore, trAfter, "transfer_units");
            Assert(trLive.HasValue && !trLive.Value.VerifiedOk && trLive.Value.Feedback.Contains("OrderTransferUnits", StringComparison.Ordinal),
                $"Live transfer_units must fail closed in MilitaryDiffVerifier: {trLive}");

            var rkBefore = BuildMilitaryView(ArenaRelease.Current, 10);
            var rkAfter = BuildMilitaryView(ArenaRelease.Current, 11);
            rkAfter.Military.ActiveRansacks.Add(new()
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Food", RemainingTurns = 3, InitialDuration = 3
            });
            var rkCmd = new GameActionCommandDto
            {
                ActionId = "sr21-rk", ActionType = "ransack_tile",
                Parameters = new() { ["armyGuid"] = "10", ["tileIndex"] = "2", ["stop"] = "false" }
            };
            var rkBlankLive = Invoke(rkCmd, new() { ActionId = "sr21-rk", Succeeded = true, OrderType = "" }, rkBefore, rkAfter, "ransack_tile");
            Assert(rkBlankLive.HasValue && !rkBlankLive.Value.VerifiedOk && rkBlankLive.Value.Feedback.Contains("OrderRansack", StringComparison.Ordinal),
                $"Live blank-OrderType ransack_tile must fail closed: {rkBlankLive}");

            var legBefore = BuildMilitaryView("0.6.15", 0);
            var legAfter = BuildMilitaryView("0.6.15", 0);
            legAfter.Military.ActiveRansacks.Add(new()
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Food", RemainingTurns = 3, InitialDuration = 3
            });
            var rkLegacy = Invoke(rkCmd, new() { Succeeded = true }, legBefore, legAfter, "ransack_tile");
            Assert(rkLegacy.HasValue && rkLegacy.Value.VerifiedOk && rkLegacy.Value.Feedback.Contains("3/3", StringComparison.Ordinal),
                $"Legacy pre-0.6.17 ransack_tile replay must stay intact: {rkLegacy}");
        });

        run("SR21-3 (SF-17): Military timer formatters mask negative and int.MaxValue sentinels across ops, overview, and roster detail", () =>
        {
            int neg = 0 - 1;
            Assert(CallTimer("FormatTurnTimer", neg, 5) == "unknown" &&
                   CallTimer("FormatTurnTimer", int.MaxValue, int.MaxValue) == "permanent" &&
                   CallTimer("FormatTurnTimer", 3, int.MaxValue) == "3/permanent" &&
                   CallTimer("FormatTurnTimer", 3, 5) == "3/5" &&
                   CallTimer("FormatTurnTimerLeft", neg, neg) == "unknown" &&
                   CallTimer("FormatTurnTimerLeft", int.MaxValue, int.MaxValue) == "permanent" &&
                   CallTimer("FormatTurnTimerLeft", 3, 5) == "3/5t left" &&
                   CallTimer("FormatTurnTimerSuffix", neg) == "`unknown`" &&
                   CallTimer("FormatTurnTimerSuffix", int.MaxValue) == "`permanent`" &&
                   CallTimer("FormatTurnTimerSuffix", 2) == "`2`t",
                "FormatTurnTimer helpers did not handle sentinel/finite cases cleanly.");

            var view = BuildMilitaryView(ArenaRelease.Current, 20);
            view.Military.ActiveRansacks.Add(new()
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Food",
                RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue
            });
            view.Military.ActiveInfiltrations.Add(new()
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0,
                InfiltrationType = "Manipulate",
                InfiltrationTurnsRemaining = neg, InfiltrationTurnsTotal = 4,
                EffectTurnsRemaining = int.MaxValue, EffectTurnsTotal = int.MaxValue
            });
            view.Military.ActiveTradeThefts.Add(new()
            {
                ArmyGuid = 10UL, StealerEmpireIndex = Seat, TileIndex = 2, Column = 2, Row = 0,
                IsStealing = true, SetupRemainingTurns = neg
            });

            string ops = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(ops.Contains("TurnsLeft=`permanent`", StringComparison.Ordinal) &&
                   ops.Contains("SetupLeft=`unknown`t", StringComparison.Ordinal) &&
                   ops.Contains("EffectLeft=`permanent`t", StringComparison.Ordinal) &&
                   ops.Contains("SetupLeft=`unknown`", StringComparison.Ordinal) &&
                   !ops.Contains("2147483647", StringComparison.Ordinal) &&
                   !ops.Contains("-1/", StringComparison.Ordinal),
                $"Ops panel leaked raw timer sentinel:\n{ops}");

            string rosterLine = CallActiveRansackLine(view, view.Military.ActiveRansacks[0]);
            Assert(rosterLine.Contains("`permanent`", StringComparison.Ordinal) &&
                   !rosterLine.Contains("2147483647", StringComparison.Ordinal),
                $"FormatActiveRansackLine leaked int.MaxValue:\n{rosterLine}");

            string negRoster = CallActiveRansackLine(view, new ActiveRansackDto
            {
                ArmyGuid = 10UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0,
                TargetType = "District", RemainingTurns = neg, InitialDuration = 3
            });
            Assert(negRoster.Contains("turns left `unknown`", StringComparison.Ordinal) &&
                   !negRoster.Contains("-1/", StringComparison.Ordinal),
                $"FormatActiveRansackLine leaked negative sentinel:\n{negRoster}");

            string milPanel = EnginePanelInspector.RenderMilitaryPanelForPolicy(view, null, PromptBudgetPolicy.Legacy80K);
            Assert(!milPanel.Contains("2147483647", StringComparison.Ordinal),
                $"Military panel leaked int.MaxValue:\n{milPanel}");
        });

        run("SR21-4 (#490 + BattleCellUnavailable): Heal formatters forward highCapacity and LiveBattleCellPanel emits anti-loop hints", () =>
        {
            var view = BuildMilitaryView("0.6.16", 30);
            view.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 1 };
            var army = new ArmyCompleteState
            {
                ArmyGuid = 900UL, OwnerEmpireIndex = Seat, TerritoryIndex = 1, HealthRatio = 0.5f, IsLocked = false,
                HealFailureReason = "FullLifeUnitCantBeHealed", HealFailureFlags = "FullLifeUnitCantBeHealed",
                Units = Enumerable.Range(1, 8)
                    .Select(i => new UnitCompleteState
                    {
                        UnitGuid = (ulong)(9000 + i), LocalizedName = $"Unit{i}", HealthRatio = 0.5f
                    })
                    .ToList()
            };
            view.Military.OwnArmies.Add(army);

            string legacyReason = EnginePanelInspector.FormatHumanizedHealFailureReason(army, view, "FullLifeUnitCantBeHealed");
            string hiReason = EnginePanelInspector.FormatHumanizedHealFailureReason(army, view, "FullLifeUnitCantBeHealed", highCapacity: true);
            Assert(legacyReason.Contains("+2 more", StringComparison.Ordinal) && !legacyReason.Contains("9007:", StringComparison.Ordinal),
                $"Legacy heal reason must keep compact cap 6:\n{legacyReason}");
            Assert(hiReason.Contains("9007:Unit7(50%)", StringComparison.Ordinal) &&
                   hiReason.Contains("9008:Unit8(50%)", StringComparison.Ordinal) &&
                   !hiReason.Contains("+2 more", StringComparison.Ordinal),
                $"highCapacity heal reason must include all 8 damaged units:\n{hiReason}");

            string legacyTag = EnginePanelInspector.FormatArmyHealStatusTag(army, view);
            string hiTag = EnginePanelInspector.FormatArmyHealStatusTag(army, view, highCapacity: true);
            Assert(legacyTag.Contains("+2 more", StringComparison.Ordinal) && hiTag.Contains("9008:Unit8(50%)", StringComparison.Ordinal),
                $"FormatArmyHealStatusTag must forward highCapacity.\nlegacy={legacyTag}\nhi={hiTag}");

            var bView = BuildBattleCellView();
            var nullCell = LiveBattleCellPanel.ReadAsync(
                bView, Seat, Turn, "battle:99:unit:88:2:0", null,
                (_, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!nullCell.Succeeded && nullCell.ErrorCode == "BattleCellUnavailable" &&
                   nullCell.Feedback.Contains("Do not repeat this same cell", StringComparison.Ordinal) &&
                   nullCell.Feedback.Contains("battle:99:unit:88:around", StringComparison.Ordinal),
                $"No-usable-cursor BattleCellUnavailable must include anti-loop steering:\n{nullCell.Feedback}");

            var ownCell = LiveBattleCellPanel.ReadAsync(
                bView, Seat, Turn, "battle:99:unit:88:1:0", null,
                (_, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!ownCell.Succeeded && ownCell.ErrorCode == "BattleCellUnavailable" &&
                   ownCell.Feedback.Contains("Do not repeat this cell", StringComparison.Ordinal),
                $"Own-occupied BattleCellUnavailable must include anti-loop steering:\n{ownCell.Feedback}");

            var failedAround = LiveBattleCellPanel.ReadAsync(
                bView, Seat, Turn, "battle:99:unit:88:around", null,
                (_, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None,
                (_, _) => Task.FromResult<BattleTargetHighlights?>(null)).GetAwaiter().GetResult();
            Assert(!failedAround.Succeeded && failedAround.ErrorCode == "BattleCellUnavailable" &&
                   failedAround.Feedback.Contains("Do not repeat :around on this same frame", StringComparison.Ordinal),
                $"Failed :around BattleCellUnavailable must steer away from blind :around loop:\n{failedAround.Feedback}");
        });

        run("SR21-5: Modified and created SR-21 files obey caps, exact EOLs, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "EngagementEvidence.cs"), 980, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs"), 550, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.ArmyActions.cs"), 970, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.cs"), 945, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryRosterDetail.cs"), 1000, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "LiveBattleCellPanel.cs"), 1000, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR21MilTacticalTests.cs"), 1000, expectCrlf: false);
        });
    }

    private static EmpireCompleteHumanView BuildMilitaryView(string bridgeVersion, int frame)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, GameId = "sr21-mil-game", LoadId = "sr21-mil-load",
                BridgeVersion = bridgeVersion, Turn = Turn, SandboxFrame = frame,
                IsAlive = true, WorldWidth = Width, WorldHeight = Height, NumberOfMajorEmpires = 4,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = Seat, IsSelf = true },
                    new() { EmpireIndex = Foe },
                    new() { EmpireIndex = Ally }
                }
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height, ExploredTileCount = 3, VisibleTileCount = 3 },
            Military = new MilitaryCompleteState(),
            Economy = new EconomyAndResourcesState()
        };
        for (int i = 0; i < 3; i++)
            v.Map.ExploredHexTiles.Add(new() { TileIndex = i, Column = i, Row = 0, TerrainType = "Plain", VisibilityState = "LiveVisible" });
        v.Military.OwnArmies.Add(new()
        {
            ArmyGuid = 10UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
            State = "Ransacking", IsLocked = true,
            Units = new() { new() { UnitGuid = 101UL, HealthRatio = 1f, MovementRatio = 1f } }
        });
        return v;
    }

    private static EmpireCompleteHumanView BuildJoinView(int frame, bool includeOwnArmy)
    {
        var v = BuildMilitaryView(ArenaRelease.Current, frame);
        v.Military.OwnArmies.Clear();
        if (includeOwnArmy)
        {
            v.Military.OwnArmies.Add(new()
            {
                ArmyGuid = 3625UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
                Units = new() { new() { UnitGuid = 500UL, HealthRatio = 1f, MovementRatio = 1f } }
            });
        }
        v.Military.ActiveBattles.Add(new()
        {
            BattleGuid = 8085UL, BattleState = "Siege", IsFinished = false,
            AttackerEmpireIndex = Ally, DefenderEmpireIndex = Foe, BattleTileIndex = 2,
            ViewerTurn = new()
            {
                EmpireIndex = Seat, ViewerRole = "ThirdParty", BattleState = "Siege", OwnContenderVerified = false
            },
            Report = new()
            {
                Available = true, AttackerEmpireIndex = Ally, DefenderEmpireIndex = Foe,
                Units = new()
                {
                    new() { EmpireIndex = Ally, ArmyGuid = 7000UL, BattleUnitGuid = 7001UL, TileIndex = 1, IsVisibleToViewer = true, BattleUnitState = "Deployed" },
                    new() { EmpireIndex = Foe, ArmyGuid = 8000UL, BattleUnitGuid = 8001UL, TileIndex = 2, IsVisibleToViewer = true, BattleUnitState = "Deployed" }
                }
            }
        });
        return v;
    }

    private static EmpireCompleteHumanView BuildBattleCellView()
    {
        var v = BuildMilitaryView(ArenaRelease.Current, 333);
        v.Military.OwnArmies.Clear();
        v.Military.ActiveBattles.Add(new()
        {
            BattleGuid = 99UL, BattleState = "ContenderRound", IsFinished = false,
            CurrentRound = 1, MaximumRoundCount = 3,
            AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe, EmpirePlayingIndex = Seat,
            ViewerTurn = new()
            {
                EmpireIndex = Seat, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                OwnContenderVerified = true, PlayerControlEnabled = true,
                BattleState = "ContenderRound", ForceAIControl = false, CurrentTurn = 0,
                VisibleArenaTiles = new() { 0, 1, 2 }
            },
            BattleUnits = new()
            {
                new() { EmpireIndex = Seat, OwnBattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0, IsVisibleToViewer = true, IsDead = false },
                new() { EmpireIndex = Seat, OwnBattleUnitGuid = 89UL, TileIndex = 1, Column = 1, Row = 0, IsVisibleToViewer = true, IsDead = false },
                new() { EmpireIndex = Foe, TileIndex = 2, Column = 2, Row = 0, IsVisibleToViewer = true, IsDead = false }
            },
            Report = new()
            {
                Available = true, RoundCount = 1, AttackerEmpireIndex = Seat, DefenderEmpireIndex = Foe,
                Units = new()
                {
                    new()
                    {
                        EmpireIndex = Seat, UnitGuid = 44UL, BattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0,
                        HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "OwnInfantry",
                        ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false }
                    },
                    new()
                    {
                        EmpireIndex = Seat, UnitGuid = 45UL, BattleUnitGuid = 89UL, TileIndex = 1, Column = 1, Row = 0,
                        HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "OwnScout",
                        ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false }
                    },
                    new()
                    {
                        EmpireIndex = Foe, UnitGuid = 0UL, BattleUnitGuid = 0UL, TileIndex = 2, Column = 2, Row = 0,
                        HealthRatio = 1f, BattleUnitState = "Deployed", IsVisibleToViewer = true, DefinitionName = "EnemyInfantry"
                    }
                }
            }
        });
        return v;
    }

    private static void CheckFile(string path, int maxLines, bool expectCrlf)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = text.Split("\r\n").Length - 1;
        int loneLf = text.Count(c => c == '\n') - crlf;
        if (expectCrlf)
            Assert(loneLf == 0, $"{Path.GetFileName(path)} must stay pure CRLF (found {loneLf} lone LF).");
        else
            Assert(crlf == 0, $"{Path.GetFileName(path)} must stay pure LF (found {crlf} CRLF).");
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int lineCount = normalized.Split('\n').Length - (normalized.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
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

    private static string CallTimer(string methodName, params object?[] args)
    {
        var method = typeof(EnginePanelInspector).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static);
        Assert(method != null, $"Missing internal static EnginePanelInspector.{methodName}.");
        return (string)method!.Invoke(null, args)!;
    }

    private static string CallActiveRansackLine(EmpireCompleteHumanView view, ActiveRansackDto rk)
    {
        var method = typeof(EnginePanelInspector).GetMethod("FormatActiveRansackLine", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(method != null, "Missing internal static EnginePanelInspector.FormatActiveRansackLine.");
        return (string)method!.Invoke(null, new object[] { view, rk })!;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR21-MilTactical assertion failed: " + message);
    }
}
