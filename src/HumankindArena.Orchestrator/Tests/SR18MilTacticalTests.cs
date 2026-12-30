using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 Military &amp; Tactical tests closing DistrictNew (RightSiteAmbush / RightSiteWrongOther),
/// ReceiptProbes (DifferentDestination GoTo mismatch note), R18 wrap-around penultimate adjacency,
/// and R02 multi-battle isolation + hygiene/purity checks.
/// </summary>
public static class SR18MilTacticalTests
{
    private const int Seat = 1;
    private const int Defender = 3;
    private const int Turn = 421;
    private const int Width = 80;
    private const int Height = 40;
    private const int Col = 74;
    private const int Row = 8;
    private const int Tile = Row * Width + Col;
    private const ulong ActorGuid = 37901UL;
    private const ulong TargetGuid = 4411UL;
    private const ulong BattleGuid = 58101UL;

    public static void Register(Action<string, Action> run)
    {
        run("SR18-1 (DistrictNew): ClosedDistrictResult rejects same-site IsAmbush=True and wrong OtherEmpireIndex banners while keeping valid/unrelated notices Applied", () =>
        {
            string token = new('D', 32);
            var cmd = MakeCreateDistrictCmd();
            var ticket = MakeDistrictTicket(token);
            var before = MakeDistrictView(frame: 800, withAftermath: false, token: null);

            var ambushAfter = MakeDistrictView(frame: 802, withAftermath: true, token: token);
            AddBanner(ambushAfter, 902, Defender, Col, Row, Tile, isSiege: false, isAmbush: true);
            var ambushRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, ambushAfter);
            Assert(ambushRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"RightSiteAmbush must stay PendingOrUnverified, got {ambushRes.Outcome}: {ambushRes.Feedback}");

            var wrongOtherAfter = MakeDistrictView(frame: 802, withAftermath: true, token: token);
            AddBanner(wrongOtherAfter, 902, 2, Col, Row, Tile, isSiege: false, isAmbush: false);
            var wrongOtherRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, wrongOtherAfter);
            Assert(wrongOtherRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"RightSiteWrongOther must stay PendingOrUnverified, got {wrongOtherRes.Outcome}: {wrongOtherRes.Feedback}");

            var rightAfter = MakeDistrictView(frame: 802, withAftermath: true, token: token);
            AddBanner(rightAfter, 902, Defender, Col, Row, Tile, isSiege: false, isAmbush: false);
            var rightRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, rightAfter);
            Assert(rightRes.Outcome == OrderOutcomeKind.Applied,
                $"RightSite must verify Applied, got {rightRes.Outcome}: {rightRes.Feedback}");

            var unrelatedAfter = MakeDistrictView(frame: 802, withAftermath: true, token: token);
            AddBanner(unrelatedAfter, 903, 2, 10, 2, 2 * Width + 10, isSiege: false, isAmbush: true);
            var unrelatedRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, unrelatedAfter);
            Assert(unrelatedRes.Outcome == OrderOutcomeKind.Applied,
                $"Unrelated banner at another tile/empire must not block exact receipt: {unrelatedRes.Outcome}: {unrelatedRes.Feedback}");
        });

        run("SR18-2 (ReceiptProbes): Partial move with MP spent discloses differing active GoTo destination without hiding real movement", () =>
        {
            var before = MakeMoveView(101, 0, 1m, null);
            var after = MakeMoveView(102, 1, 0.5m, 5);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr18-mv",
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "33", ["tileIndex"] = "3" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr18-mv", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var (outcome, feedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, after);
            Assert(outcome == OrderOutcomeKind.Applied &&
                   feedback.Contains("active GoTo=(5,0) differs from requested (3,0)", StringComparison.Ordinal),
                $"Expected Applied with active GoTo mismatch note, got {outcome}: {feedback}");
        });

        run("R270-ReceiptPartial preserve physical movement without inferring another active route", () =>
        {
            var before = MakeMoveView(101, 0, 1m, null);
            var after = MakeMoveView(102, 1, 0.5m, 5);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr18-mv",
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "33", ["tileIndex"] = "3" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr18-mv", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            foreach (bool? flag in new bool?[] { false, null })
            {
                after.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = flag;
                var (outcome, text) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.Applied && text.Contains("stopped short", StringComparison.Ordinal) &&
                    text.Contains("listed destination (5,0) differs from requested (3,0)", StringComparison.Ordinal) &&
                    text.Contains(flag == false ? "GoTo off" : "GoTo status unknown", StringComparison.Ordinal) &&
                    !text.Contains("active GoTo=", StringComparison.Ordinal), "Unexpected alternate route or lost movement.");
            }
        });

        run("SR18-3 (R18 wrap-around + R02 multi-battle isolation): ArmyCursorScope wraps east-west seam and BattleOrderEvidence stays bound per battleGuid", () =>
        {
            var wrapView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr18-wrap", LoadId = "sr18-wrap-load", EmpireIndex = Seat, Turn = 10,
                    SandboxFrame = 20, BridgeVersion = ArenaRelease.Current, IsAlive = true,
                    WorldWidth = 10, WorldHeight = 4, WorldWrap = true, NumberOfMajorEmpires = 4
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true, TotalWorldTiles = 40,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible" },
                        new() { TileIndex = 9, Column = 9, Row = 0, VisibilityState = "LiveVisible" },
                        new() { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" }
                    }
                }
            };
            Assert(ArmyCursorScope.ValidPenultimate(wrapView, targetTile: 0, penultimate: 9),
                "Wrapped east-west seam hex (9,0) must be accepted as adjacent penultimate to (0,0).");
            Assert(!ArmyCursorScope.ValidPenultimate(wrapView, targetTile: 0, penultimate: 5),
                "Non-adjacent hex (5,0) must be rejected as penultimate to (0,0).");

            wrapView.Meta.WorldWrap = false;
            Assert(!ArmyCursorScope.ValidPenultimate(wrapView, targetTile: 0, penultimate: 9),
                "Non-wrapped map must reject seam tile (9,0) as penultimate to (0,0).");

            string root = FindRepoRoot();
            string battleEv = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "BattleOrderEvidence.cs"), Encoding.UTF8);
            Assert(battleEv.Contains("TacticalRules.Find(before,id)", StringComparison.Ordinal) &&
                   battleEv.Contains("TacticalRules.Find(after,id)", StringComparison.Ordinal) &&
                   battleEv.Contains("next.AttackerEmpireIndex != old.AttackerEmpireIndex || next.DefenderEmpireIndex != old.DefenderEmpireIndex", StringComparison.Ordinal),
                "BattleOrderEvidence.cs must stay strictly isolated per battleGuid and participant pair.");
        });

        run("SR18-4: Touched files obey line caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "EngagementEvidence.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "StateDiffVerifier.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18MilTacticalTests.cs"), 1000);
        });
    }

    private static GameActionCommandDto MakeCreateDistrictCmd() => new()
    {
        ActionId = "sr18-dist",
        ActionType = "create_battle",
        Parameters = new()
        {
            ["attackerArmyGuid"] = ActorGuid.ToString(),
            ["targetGuid"] = TargetGuid.ToString(),
            ["tileIndex"] = Tile.ToString(),
            ["useInstantResolve"] = "true"
        }
    };

    private static GameActionResultDto MakeDistrictTicket(string receipt) => new()
    {
        ActionId = "sr18-dist", ActionType = "create_battle", Succeeded = true, IsTimeout = false,
        OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
        SubmittedTargetKind = "District", SubmittedTargetTile = Tile, SubmittedVisibleSettlement = null,
        EngagementReceipt = receipt
    };

    private static EmpireCompleteHumanView MakeDistrictView(int frame, bool withAftermath, string? token)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = frame,
                GameId = "sr18-mil-game", LoadId = "sr18-mil-load", BridgeVersion = ArenaRelease.Current,
                WorldWidth = Width, WorldHeight = Height, WorldWrap = true, NumberOfMajorEmpires = 4, IsAlive = true
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = Width * Height,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new()
                    {
                        TileIndex = Tile, Column = Col, Row = Row, TerritoryIndex = 12,
                        VisibilityState = "LiveVisible", DistrictName = "Extension_Base_Food",
                        VisibleDistrictGuid = TargetGuid
                    }
                },
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 12, OwnerEmpireIndex = Defender, SettlementGuid = 0 }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = ActorGuid, OwnerEmpireIndex = Seat,
                        TileIndex = withAftermath ? Tile : Tile - 1, Column = withAftermath ? Col : Col - 1, Row = Row,
                        Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 0f, MovementRatioExact = 0m } }
                    }
                }
            }
        };
        if (withAftermath)
        {
            v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 901, Turn = Turn, ObservedAtTurn = Turn, FirstSeenTurn = Turn,
                IsNewThisTurn = true, ViewerEmpireIndex = Seat, EngagementReceipt = token,
                Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                Fields = new Dictionary<string, string>
                {
                    ["BattleGUID"] = BattleGuid.ToString(),
                    ["VictoryType"] = "Extermination",
                    ["WasSiege"] = "False",
                    ["WasAmbush"] = "False",
                    ["NumberOfRounds"] = "3",
                    ["AttackerEmpireIndex"] = Seat.ToString(),
                    ["DefenderEmpireIndex"] = Defender.ToString(),
                    ["OwnGroupRole"] = "Attacker",
                    ["AttackerResult"] = "Victory",
                    ["AttackerUnits"] = "4",
                    ["AttackerDeadUnits"] = "1"
                }
            });
            v.EventsAndNotifications.NotificationCount = 1;
        }
        return v;
    }

    private static void AddBanner(EmpireCompleteHumanView v, int id, int other, int col, int row, int tile, bool isSiege, bool isAmbush)
    {
        v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
        {
            NotificationId = id, Turn = Turn, ObservedAtTurn = Turn, FirstSeenTurn = Turn,
            IsNewThisTurn = true, ViewerEmpireIndex = Seat,
            Category = "BattleWon", DataType = "BattleWonNotificationData",
            Fields = new Dictionary<string, string>
            {
                ["OtherEmpireIndex"] = other.ToString(),
                ["BattlePosition"] = $"({col},{row}#{tile})",
                ["IsSiege"] = isSiege ? "True" : "False",
                ["IsAmbush"] = isAmbush ? "True" : "False"
            }
        });
        v.EventsAndNotifications.NotificationCount = v.EventsAndNotifications.RecentNotifications.Count;
    }

    private static EmpireCompleteHumanView MakeMoveView(int frame, int tile, decimal mp, int? goTo) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = Seat, Turn = 87, SandboxFrame = frame,
            GameId = "sr18-mv-game", LoadId = "sr18-mv-load", BridgeVersion = ArenaRelease.Current,
            WorldWidth = 12, WorldHeight = 10, WorldWrap = true, NumberOfMajorEmpires = 4, IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 120 },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 33UL, OwnerEmpireIndex = Seat, Column = tile, Row = 0, TileIndex = tile,
                    IsLocked = false, MovementSpeed = 4f, GoToDestinationTileIndex = goTo,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false, HasGoToAction = goTo.HasValue },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 24UL, MovementRatio = (float)mp, MovementRatioExact = mp }
                    }
                }
            }
        }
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
            throw new InvalidOperationException("SR18-MilTactical assertion failed: " + message);
    }
}
