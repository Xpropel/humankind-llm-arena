using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 Military &amp; Tactical Combat behavioral tests:
/// - R00: Confirmation + ForceAIControl wake-up / hard-lock / AI-note behavior for delegated unconfirmed defenders
///   (preparing main_T093_choice.json and main_T254_choice.json).
/// - N01: Strict separation of Order 137 (State 17 ResultAcknowledge presentation ack) from player BattlePin.Action
///   (ack_battle_aftermath / OrderChangeNotificationStatus(Dismissed)) report claims (preparing main_T147_war_recovery_4turns.json).
/// </summary>
public static class SR10MilTacticalTests
{
    private const string ValidReportId64 = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    public static void Register(Action<string, Action> run)
    {
        run("SR10-1 (R00): Delegated unconfirmed defender in Confirmation still triggers hard lock, wake-up, and AI note", () =>
        {
            var view = MakeBattleView(seat: 1, attacker: 0, defender: 1, state: "Confirmation",
                forceAi: true, ownConfirm: false, canConfirm: true, requireManual: true);
            var battle = view.Military.ActiveBattles.Single();

            Assert(MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1) &&
                   MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle) &&
                   MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Any(x => x.Category == "ActiveBattle" && x.ReferenceId == "7001") &&
                   MandatoryDecisionService.HasUnresolvedHardEngineLocks(view) &&
                   !MandatoryDecisionService.IsViewerWaitingForOpponentConfirmation(battle, 1),
                "Unconfirmed defender with ForceAIControl=true and CanConfirmNow=true must remain hard-locked in Confirmation.");

            string manualNote = MandatoryDecisionService.FormatConfirmationAiNote(
                battle, 1, new[] { "confirm", "instant", "retreat", "ai" }, enforceManual: true);
            Assert(manualNote.Contains("does NOT auto-confirm Confirmation", StringComparison.Ordinal) &&
                   manualNote.Contains("confirm", StringComparison.Ordinal) &&
                   manualNote.Contains("retreat", StringComparison.Ordinal) &&
                   !manualNote.Contains("instant", StringComparison.Ordinal),
                $"Manual Confirmation AI note must omit instant and warn ForceAIControl does not auto-confirm: {manualNote}");

            string choiceNote = MandatoryDecisionService.FormatConfirmationAiNote(
                battle, 1, new[] { "confirm", "instant", "retreat", "ai" }, enforceManual: false);
            Assert(choiceNote.Contains("confirm, instant, or retreat", StringComparison.Ordinal),
                $"Choice-mode Confirmation AI note should list all three options: {choiceNote}");

            // Already confirmed -> releases hard lock and marks waiting for opponent.
            battle.DefenderConfirmationReady = true;
            battle.ViewerTurn!.OwnConfirmationReady = true;
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle) &&
                   MandatoryDecisionService.IsViewerWaitingForOpponentConfirmation(battle, 1),
                "Confirmed delegated defender must release Confirmation lock and enter waiting state.");
            string waitingNote = MandatoryDecisionService.FormatConfirmationAiNote(battle, 1, new[] { "ai" }, enforceManual: false);
            Assert(waitingNote.Contains("already recorded", StringComparison.Ordinal),
                $"Expected already-recorded note: {waitingNote}");

            // Unknown confirmation status -> must not fabricate a confirm instruction or hard lock.
            battle.DefenderConfirmationReady = null;
            battle.ViewerTurn.OwnConfirmationReady = null;
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle) &&
                   !MandatoryDecisionService.IsViewerWaitingForOpponentConfirmation(battle, 1),
                "Unknown confirmation status must fail closed without instructing confirm.");

            // Disabled CanConfirmNow -> must not hard-lock.
            battle.DefenderConfirmationReady = false;
            battle.ViewerTurn.OwnConfirmationReady = false;
            battle.ViewerTurn.CanConfirmNow = false;
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle),
                "Disabled CanConfirmNow must release Confirmation hard lock.");

            // Unverified contender or third-party observer -> never hard-locks.
            battle.ViewerTurn.CanConfirmNow = true;
            battle.ViewerTurn.OwnContenderVerified = false;
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle),
                "Unverified contender must not hard-lock.");

            var observerView = MakeBattleView(seat: 2, attacker: 0, defender: 1, state: "Confirmation",
                forceAi: false, ownConfirm: false, canConfirm: true, requireManual: false);
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(observerView, observerView.Military.ActiveBattles.Single()),
                "Third-party observer must never hard-lock on Confirmation.");
        });

        run("SR10-2 (R00): ForceAIControl delegates ContenderRound/Deployment cleanly and garrison militia prevents premature release", () =>
        {
            var delegated = MakeBattleView(seat: 1, attacker: 0, defender: 1, state: "ContenderRound",
                forceAi: true, ownConfirm: true, canConfirm: false, requireManual: false,
                playerControl: true, currentRound: 1, empirePlaying: 1);
            var delBattle = delegated.Military.ActiveBattles.Single();
            Assert(!TacticalGuard.InputBound(delBattle, 1) &&
                   !MandatoryDecisionService.BattleStateRequiresViewerCommand(delBattle, 1) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(delegated, delBattle),
                "ForceAIControl=true in ContenderRound must delegate tactical inputs (InputBound=false).");

            // Manual control (ForceAIControl=false) locks and emits wake-up signature.
            delBattle.ViewerTurn!.ForceAIControl = false;
            Assert(TacticalGuard.InputBound(delBattle, 1) &&
                   MandatoryDecisionService.BattleRequiresViewerCommandNow(delegated, delBattle) &&
                   MandatoryDecisionService.BuildSameTurnWakeUpSignature(delegated).Contains("ActiveBattle:7001", StringComparison.Ordinal),
                "Manual ContenderRound with ForceAIControl=false must hard-lock and enter wake-up signature.");

            // All visible own units dead + no OwnArmies + no Reinforcements -> releases unless own besieged city militia exists.
            var deadView = MakeBattleView(seat: 1, attacker: 0, defender: 1, state: "Confirmation",
                forceAi: false, ownConfirm: false, canConfirm: true, requireManual: true);
            deadView.Military.OwnArmies.Clear();
            var db = deadView.Military.ActiveBattles.Single();
            db.DefenderMainArmyGuid = 0UL;
            db.BattleUnits.Add(new BattleUnitDto { EmpireIndex = 1, OwnBattleUnitGuid = 9001UL, IsDead = true, IsVisibleToViewer = true });
            Assert(!MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(deadView, db) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(deadView, db) &&
                   MandatoryDecisionService.IsUnsatisfiableParticipantBattle(deadView, db),
                "Provably dead participant with no army, reinforcement, or besieged city must release hard lock.");

            deadView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 5001UL,
                ActiveSiege = new SiegeSummaryDto { BattleGuid = 7001UL, TileIndex = 10 }
            });
            Assert(MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(deadView, db) &&
                   MandatoryDecisionService.BattleRequiresViewerCommandNow(deadView, db),
                "Own besieged city garrison militia must keep participant battle lock alive.");
        });

        run("SR10-3 (N01): Order 137 ResultAcknowledge hard lock is strictly separate from BattlePin report claims", () =>
        {
            var resultView = MakeBattleView(seat: 1, attacker: 0, defender: 1, state: BattleActionPolicy.StateResultAcknowledge,
                forceAi: false, ownConfirm: true, canConfirm: false, requireManual: true);
            var rb = resultView.Military.ActiveBattles.Single();
            rb.IsFinished = true;
            rb.ViewerTurn!.CanAcknowledgeResultNow = true;
            rb.ViewerTurn.HasAcknowledgedPhase = false;
            rb.ViewerTurn.NativeResultPresentationActive = false;

            Assert(BattlePhase.OutstandingResult(rb.BattleState, rb.ViewerTurn) &&
                   MandatoryDecisionService.BattleRequiresViewerCommandNow(resultView, rb) &&
                   !PlayerMissionReports.Pending(resultView).Any() &&
                   PlayerMissionReports.Summary(resultView).Length == 0,
                "State 17 ResultAcknowledge must hard-lock for Order 137 without creating any BattlePin report claim.");

            // Native presentation active -> defers Order 137 hard lock.
            rb.ViewerTurn.NativeResultPresentationActive = true;
            Assert(!BattlePhase.OutstandingResult(rb.BattleState, rb.ViewerTurn) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(resultView, rb),
                "NativeResultPresentationActive=true must suppress Order 137 hard lock.");

            // Already acknowledged -> releases Order 137 hard lock.
            rb.ViewerTurn.NativeResultPresentationActive = false;
            rb.ViewerTurn.HasAcknowledgedPhase = true;
            Assert(!BattlePhase.OutstandingResult(rb.BattleState, rb.ViewerTurn) &&
                   !MandatoryDecisionService.BattleRequiresViewerCommandNow(resultView, rb),
                "HasAcknowledgedPhase=true must release Order 137 hard lock.");
        });

        run("SR10-4 (N01): BattlePin acknowledge_report lifecycle enforces strict identity, cross-mode isolation, and Dismissed transition", () =>
        {
            var before = MakeAftermathView(seat: 1, frame: 800, status: "None", flags: "None", includeAck: true);
            Assert(BattlePin.Current(before, before.Military.ReportAcknowledgements.Single()) &&
                   FieldIdentity.CurrentAck(before, before.Military.ReportAcknowledgements.Single()) &&
                   PlayerMissionReports.Pending(before).Count() == 1 &&
                   PlayerMissionReports.Panel(before).Contains($"acknowledge_report(reportId=\"{ValidReportId64}\")", StringComparison.Ordinal) &&
                   !MandatoryDecisionService.HasUnresolvedHardEngineLocks(before),
                "Valid own BattleAftermath pin must appear in PlayerMissionReports without hard-locking end_turn.");

            // Cross-mode rejections: BattlePin.Action with TileIndex, or strike action with ResultBattleGuid.
            var badPinWithTile = new PendingReportAck
            {
                Viewer = 1, Turn = 147, Action = BattlePin.Action, Phase = "None",
                ResultBattleGuid = 7001UL, TileIndex = 10, OwnParticipationVerified = true, ReportId = ValidReportId64
            };
            var badStrikeWithBattle = new PendingReportAck
            {
                Viewer = 1, Turn = 147, Action = "ack_air_strike_result", Phase = "ResultAcknowledge",
                ResultBattleGuid = 7001UL, OwnParticipationVerified = true, ReportId = ValidReportId64
            };
            Assert(!BattlePin.Current(before, badPinWithTile) &&
                   !FieldIdentity.CurrentAck(before, badPinWithTile) &&
                   !FieldIdentity.CurrentAck(before, badStrikeWithBattle),
                "BattlePin and strike acknowledgements must reject cross-mode identifiers.");

            // Pre-0.6.20 bridge, Obsolete flag, and truncated notifications fail closed.
            var legacy = MakeAftermathView(seat: 1, frame: 800, status: "None", flags: "None", includeAck: true);
            legacy.Meta.BridgeVersion = "0.6.19";
            Assert(BattlePin.Find(legacy, 7001UL) == null, "Pre-0.6.20 view must fail closed on BattlePin.Find.");

            var obsolete = MakeAftermathView(seat: 1, frame: 800, status: "None", flags: "Obsolete", includeAck: true);
            Assert(BattlePin.Find(obsolete, 7001UL) == null, "Obsolete aftermath notification must fail closed.");

            var truncated = MakeAftermathView(seat: 1, frame: 800, status: "None", flags: "None", includeAck: true);
            truncated.EventsAndNotifications.NotificationsTruncated = true;
            Assert(!BattlePin.Ready(truncated.EventsAndNotifications) && BattlePin.Find(truncated, 7001UL) == null,
                "Truncated notification list must fail closed.");

            // Valid Dismissed transition succeeds; same frame or DeletionLock fails closed.
            var after = MakeAftermathView(seat: 1, frame: 801, status: "Dismissed", flags: "None", includeAck: false);
            Assert(BattlePin.Dismissed(before, after, ValidReportId64),
                "Advancing frame with removed ReportId and Dismissed notice must verify BattlePin.Dismissed.");

            var sameFrame = MakeAftermathView(seat: 1, frame: 800, status: "Dismissed", flags: "None", includeAck: false);
            Assert(!BattlePin.Dismissed(before, sameFrame, ValidReportId64),
                "Same-frame dismissal must fail closed.");

            var locked = MakeAftermathView(seat: 1, frame: 801, status: "Dismissed", flags: "DeletionLock", includeAck: false);
            Assert(!BattlePin.Dismissed(before, locked, ValidReportId64),
                "DeletionLock dismissal must fail closed.");
        });

        run("SR10-5: Source separation between Order 137 and OrderChangeNotificationStatus plus LF/BOM/cap/strict purity", () =>
        {
            string root = FindRepoRoot();
            string pinOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/BattlePinOrders.cs");
            string ackShim = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            Assert(pinOrders.Contains("OrderChangeNotificationStatus", StringComparison.Ordinal) &&
                   pinOrders.Contains("NotificationStatus.Dismissed", StringComparison.Ordinal) &&
                   !pinOrders.Contains("OrderBattleResultAcknowledge", StringComparison.Ordinal) &&
                   !ackShim.Contains("OrderChangeNotificationStatus", StringComparison.Ordinal),
                "BattlePinOrders and ZeroRenderBattleAckShim must stay strictly isolated (Dismissed vs Order 137).");

            var files = new (string Rel, int MaxLines, bool CheckCs73)[]
            {
                ("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs", 1000, false),
                ("src/HumankindLLMBridge/Orders/BattlePinOrders.cs", 1000, true),
                ("src/HumankindArena.Orchestrator/Tests/SR10MilTacticalTests.cs", 1000, false)
            };
            foreach (var (rel, maxLines, checkCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView MakeBattleView(
        int seat, int attacker, int defender, string state,
        bool forceAi, bool ownConfirm, bool canConfirm, bool requireManual,
        bool playerControl = false, int currentRound = 0, int empirePlaying = -1)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = 147, SandboxFrame = 400,
                GameId = "sr10-g", LoadId = "sr10-l",
                BridgeVersion = ArenaRelease.Current,
                WorldWidth = 10, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
            },
            UnavailableSections = new List<string>()
        };
        v.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 401UL, OwnerEmpireIndex = seat, TileIndex = 10, Column = 0, Row = 1, ViewerBattleSlot = 0
        });
        v.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 7001UL, ViewerBattleSlot = 0, BattleTileIndex = 10, BattleColumn = 0, BattleRow = 1,
            BattleState = state, AttackerEmpireIndex = attacker, DefenderEmpireIndex = defender,
            AttackerMainArmyGuid = 301UL, DefenderMainArmyGuid = 401UL,
            AttackerConfirmationReady = false, DefenderConfirmationReady = ownConfirm,
            CurrentRound = currentRound, EmpirePlayingIndex = empirePlaying, IsFinished = false,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat, BattleState = state,
                OwnContenderVerified = seat == attacker || seat == defender,
                ForceAIControl = forceAi, OwnConfirmationReady = ownConfirm,
                CanConfirmNow = canConfirm, RequireManualBattles = requireManual,
                PlayerControlEnabled = playerControl, CurrentTurn = 147
            }
        });
        return v;
    }

    private static EmpireCompleteHumanView MakeAftermathView(
        int seat, int frame, string status, string flags, bool includeAck)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, Turn = 147, SandboxFrame = frame,
                GameId = "sr10-g", LoadId = "sr10-l",
                BridgeVersion = "0.6.20",
                WorldWidth = 10, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
            },
            UnavailableSections = new List<string>()
        };
        v.EventsAndNotifications.NotificationCount = 1;
        v.EventsAndNotifications.UnreadableNotificationCount = 0;
        v.EventsAndNotifications.NotificationsTruncated = false;
        v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
        {
            NotificationId = 42,
            ViewerEmpireIndex = seat,
            ObservedAtTurn = 147,
            FirstSeenTurn = 147,
            IsNewThisTurn = true,
            Category = "BattleAftermath",
            DataType = "BattleAftermathNotificationData",
            Status = status,
            Flags = flags,
            Fields = new Dictionary<string, string>
            {
                ["BattleGUID"] = "7001",
                ["AttackerEmpireIndex"] = "0",
                ["DefenderEmpireIndex"] = "1",
                ["OwnGroupRole"] = "Defender",
                ["DefenderResult"] = "Defeat"
            }
        });
        if (includeAck)
        {
            v.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = seat, Turn = 147, ResultBattleGuid = 7001UL,
                Phase = status, ReportId = ValidReportId64,
                OwnParticipationVerified = true, Action = BattlePin.Action
            });
        }
        return v;
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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
            throw new InvalidOperationException("SR10-MilTactical assertion failed: " + message);
    }
}
