using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 tests covering ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command")
/// ScopeReview fallback guards: finished, mismatched_viewer, different_phases, and
/// contender_not_verified must fail closed to (false, "NoActiveBattle"), while live participant
/// battles (including already-confirmed waiting on opponent, ResultAcknowledge with outstanding
/// ack, and legacy ViewerTurn==null snapshots) stay mounted.
/// </summary>
public static class SR19PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-1: battle_command fallback unmounts finished, mismatched_viewer, different_phases, and contender_not_verified", () =>
        {
            var (finishedView, finishedBattle, _) = BuildConfirmationBattleView();
            finishedBattle.IsFinished = true;
            var finishedRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", finishedView);
            Assert(!finishedRes.IsAvailable && finishedRes.Reason == "NoActiveBattle",
                $"finished battle must unmount battle_command, got ({finishedRes.IsAvailable}, {finishedRes.Reason}).");

            var (mismatchView, _, mismatchMe) = BuildConfirmationBattleView();
            mismatchMe.EmpireIndex = 1;
            var mismatchRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", mismatchView);
            Assert(!mismatchRes.IsAvailable && mismatchRes.Reason == "NoActiveBattle",
                $"mismatched_viewer must unmount battle_command, got ({mismatchRes.IsAvailable}, {mismatchRes.Reason}).");

            var (diffPhaseView, _, diffMe) = BuildConfirmationBattleView();
            diffMe.BattleState = "Siege";
            var diffRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", diffPhaseView);
            Assert(!diffRes.IsAvailable && diffRes.Reason == "NoActiveBattle",
                $"different_phases must unmount battle_command, got ({diffRes.IsAvailable}, {diffRes.Reason}).");

            var (unverifiedView, _, unverifiedMe) = BuildConfirmationBattleView();
            unverifiedMe.OwnContenderVerified = false;
            var unverifiedRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", unverifiedView);
            Assert(!unverifiedRes.IsAvailable && unverifiedRes.Reason == "NoActiveBattle",
                $"contender_not_verified must unmount battle_command, got ({unverifiedRes.IsAvailable}, {unverifiedRes.Reason}).");
        });

        run("SR19-2: battle_command stays mounted for live confirmed-wait, active hard-lock, pending ResultAcknowledge, and legacy ViewerTurn==null", () =>
        {
            var (confirmedView, _, confirmedMe) = BuildConfirmationBattleView();
            confirmedMe.OwnConfirmationReady = true;
            confirmedView.Military.ActiveBattles[0].DefenderConfirmationReady = true;
            var confirmedRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", confirmedView);
            Assert(confirmedRes.IsAvailable && confirmedRes.Reason == "ActiveBattle",
                $"Already-confirmed live participant battle must keep battle_command available for ai/auto_deploy, got ({confirmedRes.IsAvailable}, {confirmedRes.Reason}).");

            var (lockView, _, _) = BuildConfirmationBattleView();
            var lockRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", lockView);
            Assert(lockRes.IsAvailable && lockRes.Reason == "HardLockBattle",
                $"Active confirmation hard lock must return HardLockBattle, got ({lockRes.IsAvailable}, {lockRes.Reason}).");

            var (ackView, ackBattle, ackMe) = BuildConfirmationBattleView();
            ackBattle.BattleState = "ResultAcknowledge";
            ackBattle.IsFinished = true;
            ackMe.BattleState = "ResultAcknowledge";
            ackMe.CanAcknowledgeResultNow = true;
            ackMe.HasAcknowledgedPhase = false;
            var ackRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", ackView);
            Assert(ackRes.IsAvailable && ackRes.Reason == "HardLockBattle",
                $"Finished battle with pending ResultAcknowledge must remain mounted via HardLockBattle, got ({ackRes.IsAvailable}, {ackRes.Reason}).");

            var (legacyView, legacyBattle, _) = BuildConfirmationBattleView();
            legacyView.Meta.BridgeVersion = "0.6.16";
            legacyBattle.ViewerTurn = null;
            legacyBattle.DefenderConfirmationReady = true;
            var legacyRes = ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command", legacyView);
            Assert(legacyRes.IsAvailable && legacyRes.Reason == "ActiveBattle",
                $"Legacy active battle with ViewerTurn==null must remain mounted, got ({legacyRes.IsAvailable}, {legacyRes.Reason}).");
        });

        run("SR19-3: SR-19 files satisfy EOL, no-BOM, line-cap, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR19PromptSchemaTests.cs", 1000, false)
            };
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault("
            };
            foreach (var (rel, maxLines, expectCrlf) in targets)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                bool hasCr = text.Contains('\r');
                Assert(hasCr == expectCrlf,
                    $"{rel} EOL mismatch (expected CRLF={expectCrlf}, hasCr={hasCr}).");
                int lineCount = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} exceeds line cap ({lineCount} > {maxLines}).");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains forbidden pattern '{bad}'.");
            }
        });
    }

    private static (EmpireCompleteHumanView View, BattleCompleteState Battle, BattleViewerTurnDto Viewer) BuildConfirmationBattleView()
    {
        var viewer = new BattleViewerTurnDto
        {
            EmpireIndex = 2, CurrentTurn = 94, BattleState = "Confirmation", ViewerRole = "Defender",
            PlayerControlEnabled = true, OwnContenderVerified = true, OwnConfirmationReady = false,
            CanConfirmNow = true, CanRequestInstantResolveNow = false,
            CanSetAiControlNow = true, CanSetAutoDeployNow = true, ForceAIControl = true
        };
        var battle = new BattleCompleteState
        {
            BattleGuid = 5580UL, BattleState = "Confirmation", AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
            IsFinished = false, IsAmbush = false, CanHumanInstantResolve = false, ViewerTurn = viewer
        };
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", IsAlive = true, EmpireIndex = 2, Turn = 94,
                SandboxFrame = 679, IsReady = true, IsLockedByMandatories = false
            },
            Military = new MilitaryCompleteState { ActiveBattles = new List<BattleCompleteState> { battle } }
        };
        return (view, battle, viewer);
    }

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
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
