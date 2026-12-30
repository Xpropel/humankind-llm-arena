using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class R291BattleFeedbackTests
{
    internal static void Register(Action<string, Action> run)
    {
        run("R291 battle 1: All advertised confirmation choices translate and pass preflight", PublicActions);
        run("R291 battle 2: Confirmation advice follows this battle's live controls", LimitedActions);
        run("R291 battle 3: A ready player's acknowledgement requires the same numeric evidence", NumericReceipt);
        run("R291 battle 4: A valid number cannot replace battle, request or turn evidence", CrossedReceipts);
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static EmpireCompleteHumanView View(int frame, string phase, bool after)
    {
        bool result = phase == "ResultAcknowledge";
        var view = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                GameId = "test-game", LoadId = "test-load", BridgeVersion = "0.6.20",
                Turn = 7, SandboxFrame = frame, EmpireIndex = 0, NumberOfMajorEmpires = 2, IsAlive = true,
                WorldWidth = 20, WorldHeight = 20, IsReady = result && !after
            },
            Map = new() { HexTilesIncluded = true, TotalWorldTiles = 400 }
        };
        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 42, BattleState = phase, CurrentRound = result ? 1 : -1,
            AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, AttackerConfirmationReady = result,
            CanHumanInstantResolve = !result,
            Report = new BattleReportDto { Available = true, CanHumanInstantResolve = !result },
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 0, BattleState = phase, OwnContenderVerified = true, OwnGroupRole = "Attacker",
                ViewerRole = "Attacker", PlayerControlEnabled = true, CurrentTurn = 1,
                ForceAIControl = !result && after, OwnConfirmationReady = result,
                CanConfirmNow = !result, CanSetAiControlNow = !result,
                CanRequestInstantResolveNow = !result, CanRetreatNow = !result,
                NativeResultPresentationActive = false, CanAcknowledgeResultNow = result && !after,
                HasAcknowledgedPhase = result && after
            }
        });
        return view;
    }

    private static GameActionCommandDto Command(string action) => new()
    {
        ActionId = "test-action", ActionType = action, Parameters = new() { ["battleGuid"] = "42" }
    };

    private static GameActionResultDto Ticket(GameActionCommandDto cmd, string native, byte? value) => new()
    {
        ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = native,
        Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = value
    };

    private static string Advice(EmpireCompleteHumanView after)
    {
        var cmd = Command("set_battle_ai_control");
        cmd.Parameters["enabled"] = "true";
        var ticket = Ticket(cmd, "OrderBattleSetForcedAIControl", 1);
        var before = View(10, "Confirmation", false);
        if (after.Military.ActiveBattles.Count == 2)
        {
            var second = View(10, "Confirmation", false).Military.ActiveBattles.Single();
            second.BattleGuid = 43;
            before.Military.ActiveBattles.Add(second);
        }
        var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
        Require(outcome.Outcome == OrderOutcomeKind.Applied, "The control toggle was not verified.");
        return outcome.Feedback;
    }

    private const string Options = "For this battle, use `battle_command` with action ";

    private static void PublicActions()
    {
        var view = View(11, "Confirmation", true);
        string advice = Advice(view);
        var parts = advice.Split(Options, StringSplitOptions.None);
        Require(parts.Length == 2 && parts[1].EndsWith(".", StringComparison.Ordinal), "Expected one choice list.");
        var keys = parts[1][..^1].Split(" or ", StringSplitOptions.None);
        var native = new Dictionary<string, string>
        {
            ["confirm"] = "confirm_battle", ["instant"] = "instant_resolve_battle", ["retreat"] = "retreat_battle"
        };
        Require(keys.Length == native.Count && keys.Distinct().Count() == native.Count, "Missing or duplicate action.");
        foreach (string label in keys)
        {
            var action = label.Trim('`');
            Require(label == $"`{action}`" && native.ContainsKey(action), "Expected a public action key.");
            var args = new Dictionary<string, string> { ["action"] = action, ["battleId"] = "42" };
            var (error, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("choose", "battle_command", args, view);
            Require(error == null && cmd != null && cmd.ActionType == native[action] &&
                cmd.Parameters["battleGuid"] == "42" &&
                SimulationOrderToolHandler.ValidateBattleActionPreflight(view, cmd.Parameters, cmd.ActionType) == null,
                "Advertised action must pass translation and preflight for the selected battle.");
            args["action"] = native[action];
            var rejected = SimulationOrderToolHandler.TranslateToBridgeCommand("choose", "battle_command", args, view);
            Require(rejected.Cmd == null && rejected.Error != null && !advice.Contains(native[action], StringComparison.Ordinal),
                "Private order names must stay out of the action list and input vocabulary.");
        }
    }

    private static void LimitedActions()
    {
        var view = View(11, "Confirmation", true);
        var battle = view.Military.ActiveBattles.Single();
        battle.Report!.CanHumanInstantResolve = false;
        battle.ViewerTurn!.CanRetreatNow = false;
        Require(Advice(view).EndsWith(Options + "`confirm`.", StringComparison.Ordinal), "Honor the report and retreat guards.");
        battle.Report.CanHumanInstantResolve = true;
        battle.ViewerTurn.PlayerControlEnabled = false;
        view.Meta.IsControlledByHuman = false;
        Require(!Advice(view).Contains(Options, StringComparison.Ordinal), "No input authority for confirm or instant.");
        battle.ViewerTurn.CanRetreatNow = true;
        Require(Advice(view).EndsWith(Options + "`retreat`.", StringComparison.Ordinal), "Retreat has its own permission.");
        view.Meta.IsControlledByHuman = true;
        Require(Advice(view).Contains("`instant`", StringComparison.Ordinal), "Keep native human choices.");
        battle.ViewerTurn.PlayerControlEnabled = true;
        battle.ViewerTurn.RequireManualBattles = true;
        Require(!Advice(view).Contains("`instant`", StringComparison.Ordinal), "Never recommend instant under manual rules.");
        var other = View(11, "Confirmation", true).Military.ActiveBattles.Single();
        other.BattleGuid = 43;
        view.Military.ActiveBattles.Add(other);
        battle.AttackerConfirmationReady = battle.ViewerTurn.OwnConfirmationReady = true;
        var recorded = Advice(view);
        Require(recorded.Contains("recorded for this battle", StringComparison.Ordinal) &&
            !recorded.Contains(Options, StringComparison.Ordinal) &&
            !recorded.Contains("No more confirmation or unit orders", StringComparison.Ordinal),
            "One confirmation cannot clear another battle's decisions.");
    }

    private static void CheckAck(string version, byte? value, bool nextTurn, bool removed, bool expectApplied,
        Action<EmpireCompleteHumanView, GameActionResultDto>? change = null)
    {
        var before = View(10, "ResultAcknowledge", false);
        var after = View(11, "ResultAcknowledge", true);
        before.Meta.BridgeVersion = after.Meta.BridgeVersion = version;
        if (nextTurn) after.Meta.Turn++;
        if (removed) after.Military.ActiveBattles.Clear();
        var cmd = Command("acknowledge_battle_result");
        var ticket = Ticket(cmd, "OrderBattleResultAcknowledge", value);
        change?.Invoke(after, ticket);
        var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
        var expected = expectApplied ? OrderOutcomeKind.Applied : OrderOutcomeKind.PendingOrUnverified;
        string scope = $"version={version}, value={value}, boundary={nextTurn}, removed={removed}";
        Require(result.Outcome == expected, $"Incorrect acknowledgement outcome for {scope}.");
        if (nextTurn || removed || !expectApplied)
            Require(result.Feedback.Contains("[Stage=BattleResultAcknowledged;", StringComparison.Ordinal) == expectApplied,
                $"Incorrect acknowledgement marker for {scope}.");
        if (nextTurn)
        {
            var boundary = SimulationOrderToolHandler.TryBoundaryEndRound(0, cmd, ticket, before, after);
            Require(expectApplied ? boundary is { Outcome: OrderOutcomeKind.Applied } : boundary == null,
                $"Boundary callback disagrees with the verifier for {scope}.");
        }
    }

    private static void NumericReceipt()
    {
        foreach (bool nextTurn in new[] { false, true })
        foreach (bool removed in new[] { false, true })
        foreach (string version in new[] { "0.6.17", "0.6.19", "0.6.20", "0.6.21" })
        foreach (byte? value in new byte?[] { null, 0, 1, 2, byte.MaxValue })
        {
            bool legacy = version is "0.6.17" or "0.6.19";
            CheckAck(version, value, nextTurn, removed, value == 1 || legacy && !value.HasValue);
        }
    }

    private static void CrossedReceipts()
    {
        void Reject(Action<EmpireCompleteHumanView, GameActionResultDto> change, bool removed = true) =>
            CheckAck("0.6.20", 1, true, removed, false, change);
        Reject((_, t) => t.ActionId = "other");
        Reject((_, t) => t.ActionType = "ack_battle_aftermath");
        Reject((_, t) => t.OrderType = "OrderChangeNotificationStatus");
        Reject((_, t) => t.IsTimeout = true);
        Reject((_, t) => t.Succeeded = false);
        Reject((_, t) => t.PostOrderResponse = "Invalid");
        Reject((_, t) => t.OrderResponse = "Invalid");
        Reject((v, _) => v.Meta.EmpireIndex = 1);
        Reject((v, _) => v.Meta.LoadId = "other");
        Reject((v, _) => v.Meta.Turn++);
        Reject((v, _) => v.Meta.SandboxFrame = 10);
        Reject((v, _) => v.Military.ActiveBattles[0].ViewerTurn!.NativeResultPresentationActive = true, false);
        Reject((v, _) => v.Military.ActiveBattles[0].ViewerTurn!.HasAcknowledgedPhase = false, false);
        Reject((v, _) => v.Military.ActiveBattles[0].ViewerTurn!.CanAcknowledgeResultNow = true, false);
        Reject((v, _) => v.Military.ActiveBattles.Add(v.Military.ActiveBattles[0]), false);
    }
}
