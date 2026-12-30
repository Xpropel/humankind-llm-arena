using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 tactical patch verification suite (distinct from Wave-1 SR19MilTacticalTests):
/// - SR19-MTP-1 (TC[70] / #722 #1): MinorArmyOrders.MinorStreamCurrent sets explicit checkIssue
///   tags instead of collapsing PatronageQuote timeouts into generic SelectionUnconfirmed.
/// - SR19-MTP-2 (#725 #3): MilitaryDiffVerifier Era-0 Neolithic GrowthStar/KnowledgeStar labels.
/// - SR19-MTP-3 (SR18-C FB#1/#3): MilitaryAndCombatToolDefs disband pop-destruction warning +
///   DynamicActionSchemaPersonalizer.Military emits reinforce/move_reinforce for eligible own candidates.
/// - SR19-MTP-4 (SR18-B FB#3): NativeCombatPreviewPanels warns when JoinBattle preview CanJoin=true
///   disagrees with own HV BattleReinforcementDto DirectJoinFailure=CannotJoinInnerAreaOfBattle.
/// - SR19-MTP-5 (#738 OrderArmySettle 7793->2420): TerritoryEvidence.IsLikelyCommittedArmySettle
///   and SettleTurnPendingTag while keeping GetValueOrDefault count <= 4 (SR20-CE-4).
/// </summary>
public static class SR19MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-MTP-1 (TC[70]): MinorStreamCurrent reports explicit checkIssue tags without overriding CityRead lock errors", () =>
        {
            string root = FindRepoRoot();
            string path = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "MinorArmyOrders.cs");
            string src = File.ReadAllText(path);
            string code = Regex.Replace(src, @"//[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

            Assert(!src.Contains("\r", StringComparison.Ordinal) &&
                   !code.Contains("is not ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                   code.Contains("\"SnapshotFrameChanged\"", StringComparison.Ordinal) &&
                   code.Contains("\"TurnChanged\"", StringComparison.Ordinal) &&
                   code.Contains("\"MinorContactUnavailable\"", StringComparison.Ordinal) &&
                   code.Contains("\"PatronageQuoteUnavailable\"", StringComparison.Ordinal) &&
                   code.Contains("\"PatronageBlocked:\"+flags", StringComparison.Ordinal) &&
                   code.Contains("if (!entered) return false;", StringComparison.Ordinal),
                "MinorArmyOrders.cs must stay pure LF C# 7.3 and emit explicit checkIssue reasons.");
        });

        run("SR19-MTP-2 (#725 #3): MilitaryDiffVerifier appends Era-0 Neolithic GrowthStar and KnowledgeStar deltas", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs"));
            Assert(src.Contains("\r\n", StringComparison.Ordinal) &&
                   src.Contains("AppendEra0StarDelta(\"GrowthStar\"", StringComparison.Ordinal) &&
                   src.Contains("AppendEra0StarDelta(\"KnowledgeStar\"", StringComparison.Ordinal) &&
                   src.Contains("after.EraAndCulture?.CurrentEraIndex == 0", StringComparison.Ordinal),
                "MilitaryDiffVerifier.cs must keep CRLF and guard Era-0 GrowthStar/KnowledgeStar labels.");
        });

        run("SR19-MTP-3 (SR18-C FB#1/#3): army_upkeep distinguishes permanent unit removal from city and money readings and offers eligible reinforcement", () =>
        {
            string root = FindRepoRoot();
            string defs = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "MilitaryAndCombatToolDefs.cs"));
            Assert(defs.Contains("\r\n", StringComparison.Ordinal) &&
                   defs.Contains("disband permanently removes units", StringComparison.Ordinal) &&
                   defs.Contains("Check city population and Money separately", StringComparison.Ordinal) &&
                   !defs.Contains("no settlement pop refund", StringComparison.OrdinalIgnoreCase) &&
                   defs.Contains("reinforce/move_reinforce need battleId", StringComparison.Ordinal),
                "MilitaryAndCombatToolDefs.cs must keep CRLF, permanent unit removal and reinforcement arguments.");
            string live = TurnToolCatalog.AllSpecs["army_upkeep"].ShortDescription;
            Assert(live.Contains("disband permanently removes units", StringComparison.Ordinal) &&
                   live.Contains("Check city population and Money separately", StringComparison.Ordinal) &&
                   !live.Contains("no settlement pop refund", StringComparison.OrdinalIgnoreCase),
                "The action catalog must separate removal from any settlement or treasury change.");

            string dyn = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "DynamicActionSchemaPersonalizer.Military.cs"));
            Assert(!dyn.Contains("\r", StringComparison.Ordinal) &&
                   dyn.Contains("r.OwnCandidate && r.EmpireIndex == me", StringComparison.Ordinal) &&
                   dyn.Contains("r.CanJoin == true || r.CanJoinHere == true || r.CanJoinAtDestination == true", StringComparison.Ordinal),
                "DynamicActionSchemaPersonalizer.Military.cs must surface reinforce/move_reinforce for eligible own reinforcement candidates.");
        });

        run("SR19-MTP-4 (SR18-B FB#3): NativeCombatPreviewPanels warns on JoinBattle preview vs live HV refusal mismatch", () =>
        {
            const int seat = 0;
            const int width = 20;
            const int targetTile = 5 * width + 6;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, Turn = 148, SandboxFrame = 100, IsAlive = true,
                    WorldWidth = width, WorldHeight = 20, GameId = "sr19-g", LoadId = "sr19-l",
                    BridgeVersion = ArenaRelease.Current
                },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = 7917UL, IsFinished = false,
                            Reinforcements = new List<BattleReinforcementDto>
                            {
                                new BattleReinforcementDto
                                {
                                    ArmyGuid = 1861UL, EmpireIndex = seat, OwnCandidate = true,
                                    CanJoin = false, CanJoinHere = false,
                                    DirectJoinFailure = new EngineFlags
                                    {
                                        EnumType = "BattleReinforcementFailureFlags",
                                        MaskHex = "0x10",
                                        Names = new[] { "CannotJoinInnerAreaOfBattle" }
                                    }
                                }
                            }
                        }
                    }
                }
            };
            var resp = new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.JoinBattleKind, Viewer = seat, Turn = 148,
                    GameId = "sr19-g", LoadId = "sr19-l", BattleGuid = 7917UL, ArmyGuid = 1861UL, TileIndex = targetTile
                },
                Succeeded = true, SandboxFrame = 100, RequestStatus = "Completed",
                JoinBattle = new JoinBattlePreviewDto
                {
                    BattleGuid = 7917UL, ArmyGuid = 1861UL, TargetTileIndex = targetTile,
                    CanJoin = true, FailureFlags = "None"
                }
            };
            string rendered = NativeCombatPreviewPanels.Format(view, resp);
            Assert(rendered.Contains("- CanJoin: `true`", StringComparison.Ordinal) &&
                   rendered.Contains("Live battle snapshot disagrees for armyId=`1861`", StringComparison.Ordinal) &&
                   rendered.Contains("DirectJoinFailure=`CannotJoinInnerAreaOfBattle`", StringComparison.Ordinal),
                $"Expected JoinBattle mismatch warning without altering CanJoin=true:\n{rendered}");
        });

        run("SR19-MTP-5 (#738 OrderArmySettle): TerritoryEvidence detects committed-MP/Influence settle pending next frame", () =>
        {
            const int seat = 0;
            const int width = 20;
            const int tile = 5 * width + 6;
            EmpireCompleteHumanView MakeView(int frame, float mpRatio, decimal influence) => new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, Turn = 147, SandboxFrame = frame, IsAlive = true,
                    WorldWidth = width, WorldHeight = 20, GameId = "sr19-g", LoadId = "sr19-l",
                    BridgeVersion = ArenaRelease.Current
                },
                Economy = new EconomyAndResourcesState
                {
                    InfluenceStock = (float)influence, InfluenceStockExact = influence
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 7793UL, OwnerEmpireIndex = seat, TileIndex = tile, Column = 6, Row = 5,
                            MovementSpeed = 4f,
                            Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = mpRatio } }
                        }
                    }
                }
            };

            var before = MakeView(180, 1f, 429m);
            var after = MakeView(191, 0f, 398m);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr19-settle", ActionType = "found_outpost",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = "7793", ["tileIndex"] = tile.ToString(), ["convertIntoCity"] = "false"
                }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr19-settle", ActionType = "found_outpost",
                OrderType = "OrderArmySettle", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            Assert(SimulationOrderToolHandler.SettleTurnPendingTag == "SettleTurnPending" &&
                   SimulationOrderToolHandler.IsLikelyCommittedArmySettle(cmd, ticket, before, after),
                "Committed OrderArmySettle (MP 1->0, Influence -31, no camp yet) must match IsLikelyCommittedArmySettle.");

            var unchangedInf = MakeView(191, 0f, 429m);
            Assert(!SimulationOrderToolHandler.IsLikelyCommittedArmySettle(cmd, ticket, before, unchangedInf),
                "OrderArmySettle without Influence drop must NOT classify as SettleTurnPending.");

            string root = FindRepoRoot();
            string te = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "TerritoryEvidence.cs"));
            int gvod = Regex.Matches(te, "GetValueOrDefault").Count;
            Assert(gvod <= 4, $"TerritoryEvidence.cs GetValueOrDefault count must stay <= 4 (SR20-CE-4), got {gvod}.");
        });

        run("SR19-MTP-6 (SR19-A AA[31] / SR19-B AA[69]): EngagementEvidence confirms redacted wild-animal battles strictly without loosening major/wrong-site checks", () =>
        {
            const int me = 0, wildlife = 72, majorFoe = 1, w = 20, tile = 5 * w + 6, actorTile = 5 * w + 5;
            const ulong actor = 1458UL, target = 1637UL, battleId = 1660UL;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var method = typeof(SimulationOrderToolHandler).GetMethod("EngagementEvidence", flags)!;

            EmpireCompleteHumanView MakeBattleView(int frame, int foeOwner, bool withBattle, int bDefender, int bTile = tile, ulong bDefGuid = 0UL)
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = me, Turn = 17, SandboxFrame = frame, IsAlive = true,
                        NumberOfMajorEmpires = 4, WorldWidth = w, WorldHeight = 20,
                        GameId = "sr19r2-g", LoadId = "sr19r2-l", BridgeVersion = ArenaRelease.Current
                    },
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredHexTiles = new List<HexTileCompleteState>
                        {
                            new HexTileCompleteState { TileIndex = tile, Column = 6, Row = 5, VisibilityState = "LiveVisible", VisibleArmyGuid = withBattle ? 0UL : target }
                        }
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>
                        {
                            new ArmyCompleteState
                            {
                                ArmyGuid = actor, OwnerEmpireIndex = me, TileIndex = actorTile, Column = 5, Row = 5,
                                Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = 0f } }
                            }
                        },
                        VisibleForeignArmies = withBattle ? new List<ArmyCompleteState>() : new List<ArmyCompleteState>
                        {
                            new ArmyCompleteState { ArmyGuid = target, OwnerEmpireIndex = foeOwner, TileIndex = tile, Column = 6, Row = 5 }
                        }
                    }
                };
                if (withBattle)
                {
                    v.Military.ActiveBattles.Add(new BattleCompleteState
                    {
                        BattleGuid = battleId, BattleState = "Confirmation", IsFinished = false, IsAmbush = false,
                        AttackerEmpireIndex = me, AttackerMainArmyGuid = actor,
                        DefenderEmpireIndex = bDefender, DefenderMainArmyGuid = bDefGuid,
                        BattleTileIndex = bTile,
                        ViewerTurn = new BattleViewerTurnDto { EmpireIndex = me, OwnContenderVerified = true }
                    });
                }
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "sr19r2-wild", ActionType = "create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actor.ToString(), ["targetGuid"] = target.ToString(), ["tileIndex"] = tile.ToString()
                }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr19r2-wild", ActionType = "create_battle",
                OrderType = "OrderCreateBattle", Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetTile = tile, SubmittedTargetKind = "Army"
            };

            var ok = ((OrderOutcomeKind Outcome, string Feedback)?)method.Invoke(
                null, new object[] { me, cmd, ticket, MakeBattleView(10, wildlife, false, -1), MakeBattleView(12, wildlife, true, bDefender: -1, bTile: tile) });
            Assert(ok is { Outcome: OrderOutcomeKind.Applied } && ok.Value.Feedback.Contains("battleId=1660", StringComparison.Ordinal),
                $"Redacted wildlife battle must verify Applied: {ok}");

            var wrongSite = ((OrderOutcomeKind Outcome, string Feedback)?)method.Invoke(
                null, new object[] { me, cmd, ticket, MakeBattleView(10, wildlife, false, -1), MakeBattleView(12, wildlife, true, bDefender: -1, bTile: tile + 4) });
            Assert(wrongSite is { Outcome: OrderOutcomeKind.PendingOrUnverified },
                $"Wrong-site redacted wildlife battle must stay PendingOrUnverified: {wrongSite}");

            var majorRedacted = ((OrderOutcomeKind Outcome, string Feedback)?)method.Invoke(
                null, new object[] { me, cmd, ticket, MakeBattleView(10, majorFoe, false, -1), MakeBattleView(12, majorFoe, true, bDefender: -1, bTile: tile) });
            Assert(majorRedacted is { Outcome: OrderOutcomeKind.PendingOrUnverified },
                $"Redacted defender for a major empire foe must stay PendingOrUnverified: {majorRedacted}");

            var wrongGuid = ((OrderOutcomeKind Outcome, string Feedback)?)method.Invoke(
                null, new object[] { me, cmd, ticket, MakeBattleView(10, wildlife, false, -1), MakeBattleView(12, wildlife, true, bDefender: -1, bTile: tile, bDefGuid: 9999UL) });
            Assert(wrongGuid is { Outcome: OrderOutcomeKind.PendingOrUnverified },
                $"Mismatched DefenderMainArmyGuid must stay PendingOrUnverified: {wrongGuid}");
        });
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(parent) || parent == dir) break;
            dir = parent;
        }
        throw new InvalidOperationException("HumankindLLMArena.sln not found.");
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }
}
