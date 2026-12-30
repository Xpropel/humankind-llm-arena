using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 same-turn OrderBattleEndUnitRound battle-closure verification tests (SR23r2-A AA[140] symmetry fix):
/// - SR25-EU-1: Accepts end_unit closure when single living unfinished unit + Valid/POR=Valid/PORV=1 + battle absent + NewlyClosed aftermath
/// - SR25-EU-2: Fails closed across missing/stale/mismatched/foreign aftermath, bad POR/PORV/OrderType/timeout, finished unit, null row, stale frame, UnavailableSections
/// - SR25-EU-3: Preserves null-safe ActiveBattles guard, honest wording, pure LF, zero BOM, and file-length caps
/// </summary>
public static class SR25FowPurityPatchTests
{
    private const ulong BattleId = 8002UL;
    private const ulong UnitId = 8010UL;

    public static void Register(Action<string, Action> run)
    {
        run("SR25-EU-1: Same-turn end_unit closes SR23r2-A AA[140] replica cleanly with honest wording", () =>
        {
            var before = BuildBeforeView(isTurnFinished: false);
            var after = BuildAfterView(frame: 939, includeAftermath: true);
            var (cmd, ticket) = BuildEndUnitCall(before);

            var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
            Assert(res.Outcome == OrderOutcomeKind.Applied, $"Expected Applied, got {res.Outcome}: {res.Feedback}");
            Assert(res.Feedback.Contains("accepted your end_unit", StringComparison.Ordinal) &&
                   res.Feedback.Contains("subsequently closed", StringComparison.Ordinal) &&
                   res.Feedback.Contains("Battle 8002 closed", StringComparison.Ordinal) &&
                   !res.Feedback.Contains("caused", StringComparison.OrdinalIgnoreCase) &&
                   !res.Feedback.Contains("triggered", StringComparison.OrdinalIgnoreCase),
                $"Feedback must report closure honestly without attributing defeat to end_unit: {res.Feedback}");

            // Legacy null PostOrderResponseValue remains accepted when PostOrderResponse == "Valid".
            var legacyTicket = BuildEndUnitCall(before).Ticket;
            legacyTicket.PostOrderResponseValue = null;
            var legacyRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, legacyTicket, before, BuildAfterView(939, true));
            Assert(legacyRes.Outcome == OrderOutcomeKind.Applied, $"Expected legacy null PORV to pass: {legacyRes}");
        });

        run("SR25-EU-2: Same-turn end_unit closure fails closed on all negative controls", () =>
        {
            var cases = new (string Name, Action<EmpireCompleteHumanView, EmpireCompleteHumanView, GameActionResultDto> Mutate)[]
            {
                ("MissingAftermath", (_, a, _) => a.EventsAndNotifications.RecentNotifications.Clear()),
                ("StaleAftermathInBefore", (b, _, _) => b.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote("8002", viewer: 0))),
                ("InvalidPostOrderResponse", (_, _, t) => t.PostOrderResponse = "Invalid"),
                ("NullPostOrderResponse", (_, _, t) => t.PostOrderResponse = null),
                ("SpoofedPostOrderResponseValue2", (_, _, t) => t.PostOrderResponseValue = 2),
                ("UnitAlreadyFinished", (b, _, _) => b.Military.ActiveBattles[0].Report!.Units[2].ViewerTurn!.IsTurnFinished = true),
                ("NullActiveBattleRow", (_, a, _) => a.Military.ActiveBattles.Add(null!)),
                ("WrongOrderType", (_, _, t) => t.OrderType = "OrderBattleEndRound"),
                ("TimeoutTicket", (_, _, t) => { t.Succeeded = false; t.IsTimeout = true; t.OrderResponse = "Timeout"; }),
                ("WrongBattleGuidAftermath", (_, a, _) => { a.EventsAndNotifications.RecentNotifications.Clear(); a.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote("9999", viewer: 0)); }),
                ("ForeignViewerAftermath", (_, a, _) => { a.EventsAndNotifications.RecentNotifications.Clear(); a.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote("8002", viewer: 2)); }),
                ("SameSandboxFrame", (_, a, _) => a.Meta.SandboxFrame = 930),
                ("UnavailableSection", (_, a, _) => a.UnavailableSections.Add("Military")),
                ("BattleStillPresent", (_, a, _) => a.Military.ActiveBattles.Add(BuildBattle()))
            };

            foreach (var (name, mutate) in cases)
            {
                var before = BuildBeforeView(isTurnFinished: false);
                var (cmd, ticket) = BuildEndUnitCall(before);
                var after = BuildAfterView(frame: 939, includeAftermath: true);
                mutate(before, after, ticket);
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(res.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Negative case '{name}' must return PendingOrUnverified, got {res.Outcome}: {res.Feedback}");
            }
        });

        run("SR25-EU-3: BattleOrderEvidence.cs preserves null-safety, LF, zero BOM, and line caps", () =>
        {
            string root = FindRepoRoot();
            string evPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "BattleOrderEvidence.cs");
            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR25FowPurityPatchTests.cs");
            foreach (var (path, cap) in new[] { (evPath, 950), (testPath, 250) })
            {
                byte[] bytes = File.ReadAllBytes(path);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{path} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{path} contains CR.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{path} has {lines}L (cap {cap}L).");
            }
            string ev = File.ReadAllText(evPath, Encoding.UTF8);
            Assert(ev.Contains("op==TacticalRules.EndUnit && q!=null", StringComparison.Ordinal) &&
                   ev.Contains("priorEndUnit.ViewerTurn?.IsTurnFinished==false", StringComparison.Ordinal) &&
                   ev.Contains("after.Military?.ActiveBattles?.All(b=>b!=null && b.BattleGuid!=id)==true", StringComparison.Ordinal) &&
                   ev.Contains("HasClosedBattleResult(before,after,old,out string endUnitClosure)", StringComparison.Ordinal),
                "BattleOrderEvidence.cs is missing required EndUnit closure guards.");
        });
    }

    private static (GameActionCommandDto Cmd, GameActionResultDto Ticket) BuildEndUnitCall(EmpireCompleteHumanView before)
    {
        var q = TacticalGuard.Select(before, BattleId, UnitId, -1, TacticalRules.EndUnit);
        Assert(q != null, "TacticalGuard.Select must resolve end_unit request.");
        var cmd = new GameActionCommandDto
        {
            ActionId = "eu-8002",
            ActionType = "battle_tactical",
            Parameters = TacticalGuard.Bind(q!, TacticalRules.EndUnit)
        };
        var ticket = new GameActionResultDto
        {
            ActionId = "eu-8002",
            ActionType = "battle_tactical",
            Succeeded = true,
            OrderType = "OrderBattleEndUnitRound",
            OrderResponse = "Valid",
            PostOrderResponse = "Valid",
            PostOrderResponseValue = 1
        };
        return (cmd, ticket);
    }

    private static EmpireCompleteHumanView BuildBeforeView(bool isTurnFinished)
    {
        var v = BuildBaseView(930);
        var b = BuildBattle();
        b.Report!.Units[2].ViewerTurn!.IsTurnFinished = isTurnFinished;
        v.Military.ActiveBattles.Add(b);
        return v;
    }

    private static EmpireCompleteHumanView BuildAfterView(int frame, bool includeAftermath)
    {
        var v = BuildBaseView(frame);
        if (includeAftermath)
            v.EventsAndNotifications.RecentNotifications.Add(BuildAftermathNote("8002", viewer: 0));
        return v;
    }

    private static EmpireCompleteHumanView BuildBaseView(int frame)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 0, Turn = 148, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "sr25-game", LoadId = "sr25-load",
                BridgeVersion = ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = 80, WorldHeight = 40
            }
        };
        v.Map.HexTilesIncluded = true;
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = 2075, Column = 75, Row = 25, VisibilityState = "LiveVisible"
        });
        return v;
    }

    private static BattleCompleteState BuildBattle()
    {
        var b = new BattleCompleteState
        {
            BattleGuid = BattleId, BattleState = "ContenderRound",
            CurrentRound = 2, MaximumRoundCount = 6,
            AttackerEmpireIndex = 2, DefenderEmpireIndex = 0, EmpirePlayingIndex = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 0, BattleState = "ContenderRound", ViewerRole = "Defender",
                OwnGroupRole = "Defender", OwnContenderVerified = true, RequireManualBattles = true,
                PlayerControlEnabled = true, ForceAIControl = false, CurrentTurn = 0
            },
            Report = new BattleReportDto { Available = true, SimulationBattleState = "ContenderRound", RoundCount = 2 }
        };
        b.Report.Units.Add(new BattleReportUnitDto { BattleUnitGuid = 8008UL, EmpireIndex = 0, IsVisibleToViewer = true, IsDead = true, ViewerTurn = new() });
        b.Report.Units.Add(new BattleReportUnitDto { BattleUnitGuid = 8009UL, EmpireIndex = 0, IsVisibleToViewer = true, IsDead = true, ViewerTurn = new() });
        b.Report.Units.Add(new BattleReportUnitDto
        {
            BattleUnitGuid = UnitId, UnitGuid = 8006UL, ArmyGuid = 8001UL, EmpireIndex = 0,
            DefinitionName = "Unit_Pikeman", BattleUnitState = "Deployed",
            IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
            TileIndex = 2075, Column = 75, Row = 25,
            ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false, EndUnitOrderCount = 0 }
        });
        return b;
    }

    private static TurnNotificationDto BuildAftermathNote(string battleGuid, int viewer) => new()
    {
        NotificationId = 632,
        ViewerEmpireIndex = viewer,
        ObservedAtTurn = 148,
        FirstSeenTurn = 148,
        IsNewThisTurn = true,
        DataType = "BattleAftermathNotificationData",
        Category = "BattleAftermath",
        Channel = "Warfare",
        Fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BattleGUID"] = battleGuid,
            ["VictoryType"] = "Attrition",
            ["WasSiege"] = "True",
            ["NumberOfRounds"] = "3",
            ["AttackerEmpireIndex"] = "2",
            ["DefenderEmpireIndex"] = "0",
            ["OwnGroupRole"] = "Defender",
            ["DefenderResult"] = "Defeat",
            ["DefenderUnits"] = "3",
            ["DefenderDeadUnits"] = "2"
        }
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
