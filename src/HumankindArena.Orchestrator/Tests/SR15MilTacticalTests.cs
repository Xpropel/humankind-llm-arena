using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-15 Military &amp; Tactical tests closing IndependentReview-SR10 P0-03 (A02), N04 (P1), and R26 (P2):
/// - air_strike confirms Applied ONLY with a target-bound, unit-set-exact, uncontradicted native strike report.
/// - Every LiveAir / AirReplay / AirSaved mismatch or reportless MP/HP drop stays PendingOrUnverified with N04 details.
/// - move_army OrderGoTo Valid/Valid PendingOrUnverified includes actual current tile and anti-resubmit GoTo guidance.
/// </summary>
public static class SR15MilTacticalTests
{
    private const ulong SqGuid = 31543UL;
    private static readonly ulong[] FourPlanes = { 29431UL, 30006UL, 30025UL, 30036UL };
    private static readonly string ReportHexA = new('A', 64);
    private static readonly string ReportHexB = new('B', 64);

    public static void Register(Action<string, Action> run)
    {
        run("SR15-1 (P0-03/A02): air_strike confirms Applied ONLY on exact initiator + squadron + tile + unit-set match (live, without ticket cache, or aged-out uncontradicted ticket)", () =>
        {
            var before = MakeAirView(250, mp: 1m, targetHp: 1f);
            var after = MakeAirView(259, mp: 0m, targetHp: 0.4f);
            AddStrikeReport(after, ReportHexA, 758, SqGuid, FourPlanes.Reverse().ToArray());
            var cmd = MakeAirCmd("sr15-air-ok", SqGuid, FourPlanes, 758);
            var saved = MakeSavedMission("sr15-air-ok", ReportHexA, 256, SqGuid, FourPlanes, 758);

            var withTicket = MakeAirTicket("sr15-air-ok", saved);
            var r1 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, withTicket, before, after);
            Assert(r1.Outcome == OrderOutcomeKind.Applied && r1.Feedback.Contains("new matching mission report", StringComparison.Ordinal),
                $"Exact observed report must verify Applied, got {r1.Outcome}: {r1.Feedback}");

            var noTicketCache = MakeAirTicket("sr15-air-ok", null);
            var r2 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, noTicketCache, before, after);
            Assert(r2.Outcome == OrderOutcomeKind.Applied && r2.Feedback.Contains("new matching mission report", StringComparison.Ordinal),
                $"Exact post-view OwnStrikeReport without cached ticket report must verify Applied, got {r2.Outcome}: {r2.Feedback}");

            var agedOut = MakeAirView(260, mp: 0m, targetHp: 0.4f);
            var r3 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, withTicket, before, agedOut);
            Assert(r3.Outcome == OrderOutcomeKind.Applied && r3.Feedback.Contains("frame 256", StringComparison.Ordinal),
                $"Uncontradicted aged-out ObservedAirReport must stay Applied, got {r3.Outcome}: {r3.Feedback}");
        });

        run("SR15-2 (P0-03/A02 + N04): All LiveAir/AirReplay mismatch and reportless MP/HP drop modes stay PendingOrUnverified with NativeAccepted/TargetProof/ObservedMpSpent", () =>
        {
            var before = MakeAirView(250, mp: 1m, targetHp: 1f);
            var afterWithReport = MakeAirView(259, mp: 0m, targetHp: 0.4f);
            AddStrikeReport(afterWithReport, ReportHexA, 758, SqGuid, FourPlanes);
            var saved = MakeSavedMission("sr15-air-m", ReportHexA, 256, SqGuid, FourPlanes, 758);

            // changed_target_adjacent (757 vs 758)
            var adjCmd = MakeAirCmd("sr15-air-m", SqGuid, FourPlanes, 757);
            var adjRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, adjCmd, MakeAirTicket("sr15-air-m", saved), before, afterWithReport);
            AssertPending(adjRes, "Conflict", "29431:1->0(spent=1)", "changed_target_adjacent");

            // changed_target_other_mission (682 vs 758)
            var othCmd = MakeAirCmd("sr15-air-m", SqGuid, FourPlanes, 682);
            var othRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, othCmd, MakeAirTicket("sr15-air-m", saved), before, afterWithReport);
            AssertPending(othRes, "Conflict", "29431:1->0(spent=1)", "changed_target_other_mission");

            // first_plane_only (1 plane vs 4-plane report)
            var firstCmd = MakeAirCmd("sr15-air-m", SqGuid, new[] { 29431UL }, 758);
            var firstRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, firstCmd, MakeAirTicket("sr15-air-m", saved), before, afterWithReport);
            AssertPending(firstRes, "Conflict", "29431:1->0(spent=1)", "first_plane_only");

            // conflicting_units_in_report (post-view report mutated to 3 planes while ticket claims 4)
            var afterConflict = MakeAirView(259, mp: 0m, targetHp: 0.4f);
            AddStrikeReport(afterConflict, ReportHexA, 758, SqGuid, new[] { 29431UL, 30025UL, 30036UL });
            var okCmd = MakeAirCmd("sr15-air-m", SqGuid, FourPlanes, 758);
            var confRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, okCmd, MakeAirTicket("sr15-air-m", saved), before, afterConflict);
            AssertPending(confRes, "Conflict", "30006:1->0(spent=1)", "conflicting_units_in_report");

            // without_saved_ticket_report w/ no OwnStrikeReport (SR09 #73/#76 MP drop alone)
            var afterNoReport = MakeAirView(259, mp: 0m, targetHp: 0.4f);
            var noRptRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, okCmd, MakeAirTicket("sr15-air-m", null), before, afterNoReport);
            AssertPending(noRptRes, "Unconfirmed", "29431:1->0(spent=1)", "without_report_mp_drop");

            // no_move_no_report with visible target HP drop alone
            var afterHpOnly = MakeAirView(259, mp: 1m, targetHp: 0.25f);
            var hpOnlyRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, okCmd, MakeAirTicket("sr15-air-m", null), before, afterHpOnly);
            AssertPending(hpOnlyRes, "Unconfirmed", "29431:1->1(spent=0)", "no_move_target_hp_only");

            // wrong_receipt (OrderResponse=Invalid)
            var badTicket = MakeAirTicket("sr15-air-m", saved);
            badTicket.OrderResponse = "Invalid";
            var badRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, okCmd, badTicket, before, afterWithReport);
            Assert(badRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   badRes.Feedback.Contains("NativeAccepted=Invalid/Valid", StringComparison.Ordinal) &&
                   badRes.Feedback.Contains("TargetProof=Unconfirmed", StringComparison.Ordinal),
                $"wrong_receipt must stay PendingOrUnverified with TargetProof=Unconfirmed, got {badRes.Outcome}: {badRes.Feedback}");
        });

        run("SR15-3: MatchesAirReceipt rejects competing reports/duplicates and SimulationOrderToolHandler re-verifies post-poll ticket receipts", () =>
        {
            var before = MakeAirView(250, mp: 1m, targetHp: 1f);
            var afterCompeting = MakeAirView(259, mp: 0m, targetHp: 0.4f);
            AddStrikeReport(afterCompeting, ReportHexA, 758, SqGuid, FourPlanes);
            AddStrikeReport(afterCompeting, ReportHexB, 682, SqGuid, new[] { 29431UL });
            var cmd = MakeAirCmd("sr15-air-c", SqGuid, FourPlanes, 758);
            var saved = MakeSavedMission("sr15-air-c", ReportHexA, 256, SqGuid, FourPlanes, 758);
            var ticket = MakeAirTicket("sr15-air-c", saved);

            Assert(!SimulationOrderToolHandler.MatchesAirReceipt(before, afterCompeting, cmd, ticket, saved),
                "MatchesAirReceipt must reject when a competing new initiator report overlaps selected units.");
            var dupSaved = MakeSavedMission("sr15-air-c", ReportHexA, 256, SqGuid, new[] { 29431UL, 29431UL }, 758);
            Assert(!SimulationOrderToolHandler.MatchesAirReceipt(before, MakeAirView(259, 0m, 0.4f), cmd, ticket, dupSaved),
                "MatchesAirReceipt must reject duplicate OwnUnitIds.");

            string root = FindRepoRoot();
            string handler = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"), Encoding.UTF8);
            Assert(handler.Contains("if (!reportConflict && primaryRes.ObservedAirReport is {} receipt && MatchesAirReceipt(view,afterView,cmd,primaryRes,receipt))", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs must re-verify ticket.ObservedAirReport with !reportConflict and MatchesAirReceipt.");
        });

        run("SR15-4 (R26): OrderGoTo Valid/Valid PendingOrUnverified reports actual current tile and warns not to blindly re-send move_army while GoTo is active", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr15-move",
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "19145", ["tileIndex"] = "1921" }
            };
            var ok = new GameActionResultDto
            {
                ActionId = "sr15-move", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };

            var bSame = MakeMoveView(700, 1920, 0f, 1921);
            var aSame = MakeMoveView(701, 1920, 0f, 1921);
            bSame.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            aSame.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            var (o1, m1) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bSame, aSame);
            Assert(o1 == OrderOutcomeKind.PendingOrUnverified &&
                   m1.Contains("[tile 1920]", StringComparison.Ordinal) &&
                   m1.Contains("already queued before this order", StringComparison.Ordinal) &&
                   m1.Contains("Do NOT blindly re-send `move_army` while an active `OrderGoTo` is already queued/in-flight", StringComparison.Ordinal),
                $"R26 already-queued guidance missing: {o1} | {m1}");

            var bOther = MakeMoveView(700, 1920, 0.5f, null);
            var aOther = MakeMoveView(701, 1920, 0.5f, 1925);
            aOther.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = true;
            var (o2, m2) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bOther, aOther);
            Assert(o2 == OrderOutcomeKind.PendingOrUnverified &&
                   m2.Contains("[tile 1920]", StringComparison.Ordinal) &&
                   m2.Contains("OrderGoTo returned Valid/Valid", StringComparison.Ordinal) &&
                   m2.Contains("Do NOT blindly re-send `move_army` while an active `OrderGoTo` is already queued/in-flight", StringComparison.Ordinal),
                $"R26 active GoTo guidance missing: {o2} | {m2}");

            var aNone = MakeMoveView(701, 1920, 0.5f, null);
            var (o3, m3) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, bOther, aNone);
            Assert(o3 == OrderOutcomeKind.PendingOrUnverified &&
                   m3.Contains("[tile 1920]", StringComparison.Ordinal) &&
                   m3.Contains("GoTo=None", StringComparison.Ordinal) &&
                   m3.Contains("Inspect the army before retrying.", StringComparison.Ordinal),
                $"R26 GoTo=None guidance unexpected: {o3} | {m3}");
        });

        run("R270-ReceiptRetry stale field cannot justify a positive queue warning", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr15-move",
                ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "19145", ["tileIndex"] = "1921" }
            };
            var ok = new GameActionResultDto
            {
                ActionId = "sr15-move", ActionType = "move_army", Succeeded = true,
                OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var bSame = MakeMoveView(700, 1920, 0f, 1921);
            var aSame = MakeMoveView(701, 1920, 0f, 1921);
            var bOther = MakeMoveView(700, 1920, 0.5f, null);
            var aOther = MakeMoveView(701, 1920, 0.5f, 1925);
            void Read(EmpireCompleteHumanView left, EmpireCompleteHumanView right, string status)
            {
                var (outcome, text) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ok, left, right);
                Assert(outcome == OrderOutcomeKind.PendingOrUnverified && text.Contains(status, StringComparison.Ordinal) &&
                    !text.Contains("already queued", StringComparison.Ordinal) &&
                    !text.Contains("active GoTo=", StringComparison.Ordinal), "A destination was treated as an active order.");
            }
            Read(bSame, aSame, "GoTo before: unknown. Now: unknown.");
            Read(bOther, aOther, "GoTo status unknown.");
            aSame.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = false;
            aOther.Military.OwnArmies.Single().OwnCondition!.HasGoToAction = false;
            Read(bSame, aSame, "GoTo off.");
            Read(bOther, aOther, "GoTo off.");
        });

        run("SR15-5: Touched files obey line caps, exact EOL, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "AirMissionReceipt.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "FieldOperationEvidence.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"), 945);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "StateDiffVerifier.cs"), 980);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "MR14AirPanelsAndToolHintsTests.cs"), 1000);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round12FieldOpsAndPollingTests.cs"), 1000);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR15MilTacticalTests.cs"), 1000);
        });
    }

    private static void AssertPending((OrderOutcomeKind Outcome, string Feedback) res, string expectedProof, string expectedMp, string label)
    {
        Assert(res.Outcome == OrderOutcomeKind.PendingOrUnverified &&
               res.Feedback.Contains("NativeAccepted=Valid/Valid", StringComparison.Ordinal) &&
               res.Feedback.Contains($"TargetProof={expectedProof}", StringComparison.Ordinal) &&
               res.Feedback.Contains($"ObservedMpSpent=", StringComparison.Ordinal) &&
               res.Feedback.Contains(expectedMp, StringComparison.Ordinal),
            $"{label}: expected PendingOrUnverified + {expectedProof} + {expectedMp}, got {res.Outcome}: {res.Feedback}");
    }

    private static GameActionCommandDto MakeAirCmd(string actionId, ulong sq, ulong[] units, int tile) => new()
    {
        ActionId = actionId,
        ActionType = "air_strike",
        Parameters = new()
        {
            ["squadronGuid"] = sq.ToString(),
            ["unitGuids"] = string.Join(",", units),
            ["tileIndex"] = tile.ToString()
        }
    };

    private static GameActionResultDto MakeAirTicket(string actionId, ObservedAirMission? saved) => new()
    {
        ActionId = actionId, ActionType = "air_strike", Succeeded = true,
        OrderType = "OrderCreateAirStrike", OrderResponse = "Valid", PostOrderResponse = "Valid",
        ObservedAirReport = saved
    };

    private static ObservedAirMission MakeSavedMission(string actionId, string reportId, int frame, ulong sq, ulong[] units, int tile) => new()
    {
        ActionId = actionId, Viewer = 1, GameId = "sr15-game", LoadId = "sr15-load", Turn = 296,
        ObservedAtFrame = frame, SourceReportId = reportId, SquadronGuid = sq, OwnUnitIds = units.ToArray(), TileIndex = tile
    };

    private static void AddStrikeReport(EmpireCompleteHumanView view, string reportId, int tile, ulong sq, ulong[] units)
    {
        view.Military.ReportAcknowledgements.Add(new PendingReportAck
        {
            Action = "ack_bombardment",
            Phase = "AirStrike",
            TileIndex = tile,
            OwnParticipationVerified = true,
            Viewer = 1,
            Turn = view.Meta.Turn,
            ReportId = reportId
        });
        view.Military.OwnStrikeReports.Add(new OwnStrikeReport
        {
            Viewer = 1,
            SourceReportId = reportId,
            AsInitiator = true,
            Action = "AirStrike",
            TileIndex = tile,
            OwnFormation = sq,
            OwnUnitIds = units.ToList()
        });
    }

    private static EmpireCompleteHumanView MakeAirView(int frame, decimal mp, float targetHp)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr15-game", LoadId = "sr15-load", EmpireIndex = 1, Turn = 296,
                SandboxFrame = frame, BridgeVersion = ArenaRelease.Current, IsAlive = true,
                WorldWidth = 120, WorldHeight = 60, NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1, IsSelf = true },
                    new() { EmpireIndex = 2 }
                }
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true, TotalWorldTiles = 7200, ExploredTileCount = 4, VisibleTileCount = 4,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 660, Column = 60, Row = 5, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 682, Column = 82, Row = 5, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 757, Column = 37, Row = 6, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 758, Column = 38, Row = 6, VisibilityState = "LiveVisible", VisibleArmyGuid = 9001UL }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new() { OtherEmpireIndex = 2, OtherIsAlive = true, IsAtWar = true }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnSquadrons = new List<SquadronCompleteState>
                {
                    new()
                    {
                        SquadronGuid = SqGuid, OwnerEmpireIndex = 1, TileIndex = 660, Column = 60, Row = 5,
                        OwnRosterVerified = true, IsLockedByAirStrike = false, IsLockedByBattle = false,
                        SquadronState = "Idle", UnitCount = FourPlanes.Length,
                        Units = FourPlanes.Select(id => new UnitCompleteState
                        {
                            UnitGuid = id, DefinitionName = "AirUnit_Era6_Bomber", HealthRatio = 1f,
                            OwnAbilityTags = new List<string> { "AirStrike" },
                            MovementRatio = (float)mp, MovementRatioExact = mp,
                            Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 60, BombardPerTurn = 1 }
                        }).ToList()
                    }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>
                {
                    new() { ArmyGuid = 9001UL, OwnerEmpireIndex = 2, TileIndex = 758, Column = 38, Row = 6, HealthRatio = targetHp }
                },
                ReportAcknowledgements = new List<PendingReportAck>(),
                OwnStrikeReports = new List<OwnStrikeReport>()
            }
        };
    }

    private static EmpireCompleteHumanView MakeMoveView(int frame, int tile, float mp, int? goTo) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr15-move", LoadId = "sr15-move-load", EmpireIndex = 2, Turn = 147,
            SandboxFrame = frame, BridgeVersion = ArenaRelease.Current, IsAlive = true,
            WorldWidth = 120, WorldHeight = 60, NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 7200 },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 19145UL, OwnerEmpireIndex = 2, TileIndex = tile, Column = tile % 120, Row = tile / 120,
                    MovementSpeed = 4f, GoToDestinationTileIndex = goTo, IsLocked = false,
                    OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false },
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 500UL, MovementRatio = mp, MovementRatioExact = (decimal)mp }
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
            throw new InvalidOperationException("SR15-MilTactical assertion failed: " + message);
    }
}
