#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    /// <summary>
    /// Batch 2 (P0-B): pure decision object returned by <see cref="BattleActionPolicy"/>.
    /// Everything is fail-closed: an unknown state / non-participant yields empty allowed lists and
    /// a machine-readable <see cref="ReasonTag"/> instead of a guessed recommendation.
    /// </summary>
    public sealed class BattleActionDecision
    {
        /// <summary>Canonical engine battle state name (empty = unknown).</summary>
        public string BattleState { get; set; } = string.Empty;

        /// <summary>Coarse state group (see <see cref="BattleActionPolicy.ResolveBattleStateGroup"/>).</summary>
        public string BattleStateGroup { get; set; } = string.Empty;

        public bool ViewerIsParticipant { get; set; }
        public bool IsFinished { get; set; }
        public bool CanHumanInstantResolve { get; set; }
        public bool CanRetreat { get; set; }

        /// <summary>Viewer-side engine retreat failure flags when retreat is locked; empty = not locked / unknown.</summary>
        public string RetreatLockFailure { get; set; } = string.Empty;

        /// <summary>
        /// Allowed <c>battle_command.action</c> values, ordered by recommendation. Canonical subset of
        /// instant / confirm / ai / retreat / surrender / ack. Empty means "issue no battle_command".
        /// </summary>
        public List<string> AllowedBattleCommands { get; set; } = new List<string>();

        /// <summary>
        /// Allowed <c>siege_command.action</c> values (continue / assault / sortie / abandon). Empty unless
        /// the state is a siege state and the viewer role is known (siege_command owns siege resolution).
        /// </summary>
        public List<string> AllowedSiegeCommands { get; set; } = new List<string>();

        /// <summary>Per-action rejection reasons for the battle_command actions that are NOT allowed.</summary>
        public Dictionary<string, string> DisallowedBattleCommandReasons { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Machine-readable reason tag: "" (allowed) / "MissingBattle" / "UnknownViewer" / "NotParticipant" /
        /// "UnknownState" / "TransitionState" / "DeploymentAutoDeployViaAi" / "WaitingOtherPlayers" /
        /// "SiegeUsesSiegeCommand" / "Resolving" / "FinishedAwaitingAck" / "BattleClosed".
        /// </summary>
        public string ReasonTag { get; set; } = string.Empty;

        /// <summary>First recommended action ("" when nothing is allowed).</summary>
        public string RecommendedAction { get; set; } = string.Empty;

        /// <summary>True when at least one battle_command or siege_command action is allowed.</summary>
        public bool CanIssueAnyCommand()
        {
            return AllowedBattleCommands.Count > 0 || AllowedSiegeCommands.Count > 0;
        }
    }

    /// <summary>
    /// Batch 2 (P0-B): shared, engine-independent battle-command policy. It maps the 22 engine
    /// <c>BattleState</c> names (plus the viewer's participation / instant flag / retreat flags) to the
    /// subset of <c>battle_command</c> actions (instant / confirm / ai / retreat / surrender / ack) and
    /// the <c>siege_command</c> actions (continue / assault / sortie / abandon). It is used by the
    /// CliHost hard-lock gate, the Orchestrator validator and the bridge-failure echo so all three agree.
    /// No game types are referenced; only <see cref="BattleCompleteState"/> strings/booleans.
    /// Current viewer-bound battles may additionally expose individual cursor actions and explicit phase completion.
    /// </summary>
    public static class BattleActionPolicy
    {
        // Canonical battle_command.action values.
        public const string BattleCommandInstant = "instant";
        public const string BattleCommandConfirm = "confirm";
        public const string BattleCommandAi = "ai";
        public const string BattleCommandAutoDeploy = "auto_deploy";
        public const string BattleCommandRetreat = "retreat";
        public const string BattleCommandSurrender = "surrender";
        public const string BattleCommandAck = "ack";

        // Canonical siege_command.action values.
        public const string SiegeCommandContinue = "continue";
        public const string SiegeCommandAssault = "assault";
        public const string SiegeCommandSortie = "sortie";
        public const string SiegeCommandAbandon = "abandon";

        // Canonical engine BattleState names (22 values).
        public const string StateNone = BattlePhase.StateNone;
        public const string StateInitialized = BattlePhase.StateInitialized;
        public const string StateStart = BattlePhase.StateStart;
        public const string StateSiege = BattlePhase.StateSiege;
        public const string StateConfirmation = BattlePhase.StateConfirmation;
        public const string StateUnstack = BattlePhase.StateUnstack;
        public const string StateUnstackAcknowledge = BattlePhase.StateUnstackAcknowledge;
        public const string StateDeployment = BattlePhase.StateDeployment;
        public const string StateDeploymentAcknowledge = BattlePhase.StateDeploymentAcknowledge;
        public const string StateContenderRound = BattlePhase.StateContenderRound;
        public const string StateContenderRoundAcknowledge = BattlePhase.StateContenderRoundAcknowledge;
        public const string StateWaitingSandboxTurnBegin = BattlePhase.StateWaitingSandboxTurnBegin;
        public const string StateWaitingStrike = BattlePhase.StateWaitingStrike;
        public const string StateInstantResolve = BattlePhase.StateInstantResolve;
        public const string StateDefenderEmpty = BattlePhase.StateDefenderEmpty;
        public const string StateDefenderRetreat = BattlePhase.StateDefenderRetreat;
        public const string StateAttackerRetreat = BattlePhase.StateAttackerRetreat;
        public const string StateResult = BattlePhase.StateResult;
        public const string StateResultAcknowledge = BattlePhase.StateResultAcknowledge;
        public const string StateCancelled = BattlePhase.StateCancelled;
        public const string StateFinished = BattlePhase.StateFinished;
        public const string StateSiegeContinued = BattlePhase.StateSiegeContinued;

        // Current battlefield sight is readable during combat resolution. This predicate
        // never authorizes an order. IsOurPhase continues to require an active input turn.
        public static bool IsRoundObservation(string state)=>BattlePhase.IsRoundObservation(state);

        public static bool IsAutomaticAcknowledgement(string state) => state == StateContenderRoundAcknowledge ||
            state == StateUnstackAcknowledge || state == StateDeploymentAcknowledge;

        public static bool IsPresentationTransition(BattleCompleteState battle) =>
            battle!=null && (battle.BattleState==StateUnstack || IsAutomaticAcknowledgement(battle.BattleState) ||
                BattlePhase.NativeResultTransition(battle.BattleState,battle.ViewerTurn));

        public const string AutomaticPhaseText = "The engine is completing the previous phase. No ack is needed. " +
            "Refresh the battle panel to see the next decision.";
        public const string NativeResultText = "The game acknowledges this battle result automatically. No battle order is needed.";

        // Viewer roles used by siege preview/facts.
        public const string ViewerRoleBesieger = BattlePhase.ViewerRoleBesieger;
        public const string ViewerRoleDefender = BattlePhase.ViewerRoleDefender;
        public const string ViewerRoleThirdPartyVisible = BattlePhase.ViewerRoleThirdPartyVisible;

        public static readonly IReadOnlyList<string> AllBattleCommands = new[]
        {
            BattleCommandInstant, BattleCommandConfirm, BattleCommandAi, BattleCommandAutoDeploy,
            BattleCommandRetreat, BattleCommandSurrender, BattleCommandAck
        };

        public static readonly IReadOnlyList<string> AllSiegeCommands = new[]
        {
            SiegeCommandContinue, SiegeCommandAssault, SiegeCommandSortie, SiegeCommandAbandon, BattleCommandSurrender
        };

        public static readonly IReadOnlyList<string> AllBattleStates = new[]
        {
            StateNone, StateInitialized, StateStart, StateSiege, StateConfirmation, StateUnstack,
            StateUnstackAcknowledge, StateDeployment, StateDeploymentAcknowledge, StateContenderRound,
            StateContenderRoundAcknowledge, StateWaitingSandboxTurnBegin, StateWaitingStrike,
            StateInstantResolve, StateDefenderEmpty, StateDefenderRetreat, StateAttackerRetreat,
            StateResult, StateResultAcknowledge, StateCancelled, StateFinished, StateSiegeContinued
        };

        /// <summary>
        /// Evaluates the policy for a concrete viewer. Non-participants never get a command
        /// (<see cref="BattleActionDecision.ReasonTag"/> = "NotParticipant"); a missing battle yields
        /// "MissingBattle"; an unknown state yields "UnknownState" with empty lists (fail-closed).
        /// </summary>
        public static BattleActionDecision Evaluate(BattleCompleteState battle, int viewerEmpireIndex, bool siegeCommandAvailable)
        {
            var decision = new BattleActionDecision();
            if (battle == null)
            {
                decision.ReasonTag = "MissingBattle";
                return decision;
            }

            decision.BattleState = NormalizeStateName(battle.BattleState);
            decision.BattleStateGroup = ResolveBattleStateGroup(decision.BattleState);
            decision.IsFinished = battle.IsFinished;
            decision.CanHumanInstantResolve = battle.CanHumanInstantResolve==true;

            bool isAttacker = viewerEmpireIndex >= 0 && viewerEmpireIndex == battle.AttackerEmpireIndex;
            bool isDefender = viewerEmpireIndex >= 0 && viewerEmpireIndex == battle.DefenderEmpireIndex;
            decision.ViewerIsParticipant = TacticalGuard.Participant(battle,viewerEmpireIndex);
            if (!decision.ViewerIsParticipant)
            {
                decision.ReasonTag = viewerEmpireIndex < 0 ? "UnknownViewer" : "NotParticipant";
                return decision;
            }

            string retreatFailure = isAttacker ? battle.AttackerRetreatFailures : isDefender ? battle.DefenderRetreatFailures : null;
            decision.RetreatLockFailure = retreatFailure ?? string.Empty;
            decision.CanRetreat = battle.ViewerTurn?.CanRetreatNow==true;
            bool? confirmed=TacticalGuard.Confirmation(battle,viewerEmpireIndex);
            bool alreadyConfirmed=confirmed==true;

            EvaluateParticipant(decision, siegeCommandAvailable, alreadyConfirmed);
            var turn = battle.ViewerTurn;
            if (turn == null) return decision; // archived snapshots lack the phase projection
            if (turn.EmpireIndex != viewerEmpireIndex ||
                (!string.IsNullOrEmpty(turn.BattleState) && turn.BattleState != decision.BattleState))
            {
                decision.AllowedBattleCommands.Clear();
                decision.AllowedSiegeCommands.Clear();
                decision.ReasonTag = "BattlePhaseChanged";
                decision.RecommendedAction = string.Empty;
                decision.CanRetreat = false;
                return decision;
            }
            if (turn.OwnContenderVerified!=true || (confirmed!=false && turn.CanConfirmNow!=true))
            {
                var reason=alreadyConfirmed ? "AlreadyConfirmed" : "ConfirmationUnavailable";
                RemoveLiveAction(decision,BattleCommandInstant,reason);
                RemoveLiveAction(decision,BattleCommandConfirm,reason);
            }
            if (turn.CanConfirmNow!=true || alreadyConfirmed || turn.OwnContenderVerified!=true)RemoveLiveAction(decision,BattleCommandConfirm,"ConfirmationUnavailable");
            if (!BattleViewerProjection.InstantPreferenceVisible(battle,viewerEmpireIndex))
                RemoveLiveAction(decision,BattleCommandInstant,"InstantNotAllowed");
            if (turn.CanRetreatNow != true || !BattleViewerProjection.RetreatVisible(battle,viewerEmpireIndex))
            {
                decision.CanRetreat = false;
                RemoveLiveAction(decision, BattleCommandRetreat,
                    decision.BattleState==StateConfirmation && alreadyConfirmed ? "AlreadyConfirmed":"RetreatNotAvailableNow");
            }
            if (turn.CanSurrenderNow != true)
                RemoveLiveAction(decision, BattleCommandSurrender, "SurrenderRequiresSiege");
            if (!BattlePhase.OutstandingResult(decision.BattleState,turn))
                RemoveLiveAction(decision, BattleCommandAck,
                    BattlePhase.NativeResultTransition(decision.BattleState,turn) ? "NativeResultAcknowledgement" :
                    turn.HasAcknowledgedPhase==true ? "AlreadyAcknowledged" : "ResultAcknowledgementUnavailable");
            if (!isAttacker && !isDefender)
            {
                decision.AllowedSiegeCommands.Clear();
                decision.CanRetreat=false;
                RemoveLiveAction(decision,BattleCommandRetreat,"LeaderOnly");
                RemoveLiveAction(decision,BattleCommandSurrender,"LeaderOnly");
            }
            if (turn.PlayerControlEnabled && !decision.IsFinished)
            {
                if (turn.RequireManualBattles)
                {
                    RemoveLiveAction(decision,BattleCommandAi,"ManualBattleExperiment");
                    RemoveLiveAction(decision,BattleCommandInstant,"ManualBattleExperiment");
                }
                if (decision.BattleState == StateContenderRound && battle.EmpirePlayingIndex != viewerEmpireIndex)
                    RemoveLiveAction(decision, BattleCommandRetreat, "WaitingOtherPlayers");
                var options = TacticalRules.Options(battle, viewerEmpireIndex);
                if (options.Count != 0)
                {
                    decision.ReasonTag = "OwnTacticalPhase";
                    decision.RecommendedAction = string.Empty;
                    decision.AllowedBattleCommands.AddRange(options);
                }
            }
            if (turn.CanSetAiControlNow!=true || turn.OwnContenderVerified!=true || turn.RequireManualBattles && turn.ForceAIControl!=true)
                RemoveLiveAction(decision,BattleCommandAi,"AutomaticControlUnavailable");
            if (!battle.IsFinished && turn.OwnContenderVerified==true)
            {
                // The native order validator accepts a setting even while the
                // result is playing. The combat UI no longer offers delegation.
                if (turn.CanSetAiControlNow==true && (!turn.RequireManualBattles || turn.ForceAIControl==true) &&
                    !BattlePhase.NativeResultTransition(decision.BattleState,turn))
                    Add(decision,BattleCommandAi);
                if (turn.CanSetAutoDeployNow==true && (!turn.RequireManualBattles || turn.AutoDeploy==true))
                    Add(decision,BattleCommandAutoDeploy);
            }
            if (isDefender && decision.BattleState==StateSiege && turn.CanSurrenderNow==true && !battle.IsFinished)
                Add(decision,BattleCommandSurrender);
            // Button availability must not become a choice made for the model.
            decision.RecommendedAction=string.Empty;
            return decision;
        }

        public static BattleActionDecision ForActiveSiege(SiegeSummaryDto siege, BattleCompleteState battle, int viewer) =>
            ForParticipantSiege(siege,battle,viewer,TacticalGuard.CanSubmitContinuation(siege,battle,viewer));

        // Archives prior to 0.6.20 recorded the validator alone as a button.
        // Keep that interpretation isolated from current player dispatch.
        internal static BattleActionDecision ForArchivedSiege(SiegeSummaryDto siege,BattleCompleteState battle,int viewer) =>
            ForParticipantSiege(siege,battle,viewer,
                battle?.ViewerTurn?.CanContinueSiegeNow==true && battle.ViewerTurn.WantsToContinueSiege!=true);

        private static BattleActionDecision ForParticipantSiege(SiegeSummaryDto siege,BattleCompleteState battle,
            int viewer,bool continuation)
        {
            var role = HumankindArena.PlayerScope.TacticalGuard.SiegeRole(siege, battle, viewer);
            if (role == null) return EvaluateSiege("", "", false, false);
            var turn = battle.ViewerTurn;
            var result = new BattleActionDecision
            {
                BattleState = battle.BattleState, BattleStateGroup = ResolveBattleStateGroup(battle.BattleState),
                ViewerIsParticipant = true, RecommendedAction = string.Empty
            };
            // The two sides may both be eligible before the besieger acts.
            var actions = result.AllowedSiegeCommands;
            if (continuation) actions.Add(SiegeCommandContinue);
            if (role == ViewerRoleBesieger)
            {
                if (siege.CanLaunchAssault == true) actions.Add(SiegeCommandAssault);
                if (turn.CanAbandonSiegeNow == true) actions.Add(SiegeCommandAbandon);
            }
            else
            {
                if (siege.CanLaunchSortie == true) actions.Add(SiegeCommandSortie);
                if (turn.CanSurrenderNow == true) actions.Add(BattleCommandSurrender);
            }
            result.ReasonTag = actions.Count != 0 ? "SiegeUsesSiegeCommand" :
                role == ViewerRoleDefender && siege.WaitingForBesiegerFirstAction == true
                ? "WaitingForBesiegerFirstAction" : "NoSiegeCommandAvailable";
            return result;
        }

        private static void RemoveLiveAction(BattleActionDecision decision, string action, string reason)
        {
            if (!decision.AllowedBattleCommands.Remove(action)) return;
            Disallow(decision, action, reason);
            if (decision.RecommendedAction == action)
                decision.RecommendedAction = decision.AllowedBattleCommands.Count == 0 ? string.Empty : decision.AllowedBattleCommands[0];
            if (!decision.CanIssueAnyCommand()) decision.ReasonTag = reason;
        }

        /// <summary>
        /// String-input overload for pure unit tests / callers that already know the participation and
        /// flags. When <paramref name="viewerIsParticipant"/> is false the allowed lists stay empty.
        /// </summary>
        public static BattleActionDecision Evaluate(
            string battleState,
            bool viewerIsParticipant,
            bool isFinished,
            bool canHumanInstantResolve,
            bool canRetreat,
            string retreatLockFailure,
            bool siegeCommandAvailable)
        {
            var decision = new BattleActionDecision
            {
                BattleState = NormalizeStateName(battleState),
                IsFinished = isFinished,
                CanHumanInstantResolve = canHumanInstantResolve,
                CanRetreat = canRetreat,
                RetreatLockFailure = retreatLockFailure ?? string.Empty,
                ViewerIsParticipant = viewerIsParticipant
            };
            decision.BattleStateGroup = ResolveBattleStateGroup(decision.BattleState);
            if (!viewerIsParticipant)
            {
                decision.ReasonTag = "NotParticipant";
                return decision;
            }
            return EvaluateParticipant(decision, siegeCommandAvailable);
        }

        /// <summary>
        /// Allowed <c>siege_command</c> actions for a siege battle state. Siege resolution must go through
        /// <c>siege_command</c>, never through <c>battle_command</c> (engine rejects it).
        /// <paramref name="viewerRole"/> should be Besieger / Defender; third parties and unknown roles get
        /// an empty list (they may not command the siege).
        /// </summary>
        public static List<string> GetAllowedSiegeCommands(
            string battleState,
            string viewerRole,
            bool canLaunchAssault,
            bool canLaunchSortie)
        {
            return GetAllowedSiegeCommands(battleState, viewerRole, canLaunchAssault, canLaunchSortie, waitingForBesiegerFirstAction: false);
        }

        /// <summary>
        /// Siege command matrix with explicit <paramref name="waitingForBesiegerFirstAction"/> gating (v0.6.8 / V67-H9):
        /// while the besieger has not yet taken their first siege action, the defender cannot issue <c>continue</c>.
        /// </summary>
        public static List<string> GetAllowedSiegeCommands(
            string battleState,
            string viewerRole,
            bool canLaunchAssault,
            bool canLaunchSortie,
            bool waitingForBesiegerFirstAction)
        {
            var allowed = new List<string>();
            string state = NormalizeStateName(battleState);
            if (!string.Equals(state, StateSiege, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(state, "WaitTurn", StringComparison.OrdinalIgnoreCase))
            {
                return allowed;
            }

            if (string.Equals(viewerRole, ViewerRoleBesieger, StringComparison.OrdinalIgnoreCase))
            {
                allowed.Add(SiegeCommandContinue);
                if (canLaunchAssault) allowed.Add(SiegeCommandAssault);
                allowed.Add(SiegeCommandAbandon);
            }
            else if (string.Equals(viewerRole, ViewerRoleDefender, StringComparison.OrdinalIgnoreCase))
            {
                if (!waitingForBesiegerFirstAction) allowed.Add(SiegeCommandContinue);
                if (canLaunchSortie) allowed.Add(SiegeCommandSortie);
            }
            return allowed;
        }

        /// <summary>Siege-only evaluation variant (fills <see cref="BattleActionDecision.AllowedSiegeCommands"/>).</summary>
        public static BattleActionDecision EvaluateSiege(
            string battleState,
            string viewerRole,
            bool? canLaunchAssault,
            bool? canLaunchSortie)
        {
            return EvaluateSiege(battleState,viewerRole,canLaunchAssault,canLaunchSortie,waitingForBesiegerFirstAction:null);
        }

        /// <summary>Siege-only evaluation variant with explicit <paramref name="waitingForBesiegerFirstAction"/> gating.</summary>
        public static BattleActionDecision EvaluateSiege(
            string battleState,
            string viewerRole,
            bool? canLaunchAssault,
            bool? canLaunchSortie,
            bool? waitingForBesiegerFirstAction)
        {
            var decision = new BattleActionDecision { BattleState = NormalizeStateName(battleState) };
            decision.BattleStateGroup = ResolveBattleStateGroup(decision.BattleState);
            decision.ViewerIsParticipant = string.Equals(viewerRole, ViewerRoleBesieger, StringComparison.OrdinalIgnoreCase)
                || string.Equals(viewerRole, ViewerRoleDefender, StringComparison.OrdinalIgnoreCase);
            decision.AllowedSiegeCommands = GetAllowedSiegeCommands(
                decision.BattleState, viewerRole, canLaunchAssault==true, canLaunchSortie==true, waitingForBesiegerFirstAction!=false);
            if (decision.AllowedSiegeCommands.Count > 0)
            {
                decision.RecommendedAction = decision.AllowedSiegeCommands[0];
                decision.ReasonTag = (string.Equals(decision.BattleState, StateSiege, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(decision.BattleState, "WaitTurn", StringComparison.OrdinalIgnoreCase))
                    ? "SiegeUsesSiegeCommand"
                    : "SiegeContinuedUsesSiegeCommand";
            }
            else
            {
                decision.ReasonTag = !decision.ViewerIsParticipant
                    ? "NotParticipant"
                    : (waitingForBesiegerFirstAction==true && string.Equals(viewerRole, ViewerRoleDefender, StringComparison.OrdinalIgnoreCase)
                        ? "WaitingForBesiegerFirstAction"
                        : "NoSiegeCommandAvailable");
            }
            return decision;
        }

        /// <summary>True when <paramref name="action"/> appears in the decision's allowed list (case-insensitive).</summary>
        public static bool IsBattleCommandAllowed(BattleActionDecision decision, string action)
        {
            if (decision == null || string.IsNullOrWhiteSpace(action)) return false;
            string trimmed = action.Trim();
            foreach (string allowed in decision.AllowedBattleCommands)
            {
                if (string.Equals(allowed, trimmed, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>True when <paramref name="action"/> appears in the decision's allowed siege list.</summary>
        public static bool IsSiegeCommandAllowed(BattleActionDecision decision, string action)
        {
            if (decision == null || string.IsNullOrWhiteSpace(action)) return false;
            string trimmed = action.Trim();
            foreach (string allowed in decision.AllowedSiegeCommands)
            {
                if (string.Equals(allowed, trimmed, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Machine-readable rejection reason for a battle action; empty when the action is allowed.
        /// Unknown actions return "UnknownAction" (never silently accepted).
        /// </summary>
        public static string GetBattleCommandDisallowReason(BattleActionDecision decision, string action)
        {
            if (decision == null) return "MissingDecision";
            if (string.IsNullOrWhiteSpace(action)) return "MissingAction";
            if (IsBattleCommandAllowed(decision, action)) return string.Empty;
            string key = action.Trim();
            string reason;
            if (decision.DisallowedBattleCommandReasons != null &&
                decision.DisallowedBattleCommandReasons.TryGetValue(key, out reason) &&
                !string.IsNullOrEmpty(reason))
            {
                return reason;
            }
            return IsKnownBattleCommand(key) ? "NotAllowedInState" : "UnknownAction";
        }

        /// <summary>Compact one-line echo for tool errors / prompt hard-lock lines (never fabricates success).</summary>
        public static string FormatEcho(BattleActionDecision decision)
        {
            if (decision == null) return "BattleAction: <unavailable>";
            var sb = new StringBuilder(256);
            sb.Append("BattleAction: State=").Append(string.IsNullOrEmpty(decision.BattleState) ? "Unknown" : decision.BattleState);
            sb.Append(", Finished=").Append(decision.IsFinished ? "True" : "False");
            sb.Append(", InstantPreferenceAvailable=").Append(IsBattleCommandAllowed(decision,BattleCommandInstant) ? "True" : "False");
            if (!decision.CanRetreat && !string.IsNullOrEmpty(decision.RetreatLockFailure))
            {
                sb.Append(", RetreatLocked=").Append(decision.RetreatLockFailure);
            }
            sb.Append(", AllowedBattle=[").Append(string.Join("|", decision.AllowedBattleCommands)).Append(']');
            if (decision.AllowedSiegeCommands.Count > 0)
            {
                sb.Append(", AllowedSiege=[").Append(string.Join("|", decision.AllowedSiegeCommands)).Append(']');
            }
            if (!string.IsNullOrEmpty(decision.ReasonTag)) sb.Append(", Reason=").Append(decision.ReasonTag);
            if (!string.IsNullOrEmpty(decision.RecommendedAction)) sb.Append(", Recommended=").Append(decision.RecommendedAction);
            return sb.ToString();
        }

        /// <summary>Same echo but prefixed with the live battle round/finished telemetry when available.</summary>
        public static string FormatEcho(BattleActionDecision decision, BattleCompleteState battle)
        {
            string baseText = FormatEcho(decision);
            if (battle == null) return baseText;
            return string.Concat(
                "BattleAction: battleId=", battle.BattleGuid.ToString(),
                ", Round=", battle.CurrentRound is not >= 0 ?
                    (battle.CurrentRound == -1 || battle.BattleState is StateSiege or StateSiegeContinued ? "not active" : "unknown") :
                    battle.MaximumRoundCount>0?
                    battle.CurrentRound+"/"+battle.MaximumRoundCount:battle.CurrentRound.ToString(),
                ", ", baseText.Substring("BattleAction: ".Length));
        }

        /// <summary>True when <paramref name="stateName"/> is one of the 22 known engine BattleState names.</summary>
        public static bool IsKnownBattleState(string stateName)
        {
            string normalized = NormalizeStateName(stateName);
            if (normalized.Length == 0) return false;
            foreach (string known in AllBattleStates)
            {
                if (string.Equals(known, normalized, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// Trims and maps case-insensitively onto the canonical engine spelling; unknown non-empty input is
        /// returned trimmed as-is (callers must treat it as an unknown state, never as an allowed state).
        /// </summary>
        public static string NormalizeStateName(string stateName)
        {
            if (string.IsNullOrWhiteSpace(stateName)) return string.Empty;
            string trimmed = stateName.Trim();
            foreach (string known in AllBattleStates)
            {
                if (string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase)) return known;
            }
            return trimmed;
        }

        /// <summary>Coarse grouping used by renderers/tests: Transition / Siege / Confirmation / Deployment / CombatRound / Waiting / Resolving / Finished / Unknown.</summary>
        public static string ResolveBattleStateGroup(string stateName)
        {
            string state = NormalizeStateName(stateName);
            if (state.Length == 0) return "Unknown";
            switch (state)
            {
                case StateNone:
                case StateInitialized:
                case StateStart:
                    return "Transition";
                case StateSiege:
                case StateSiegeContinued:
                    return "Siege";
                case StateConfirmation:
                    return "Confirmation";
                case StateDeployment:
                case StateDeploymentAcknowledge:
                    return "Deployment";
                case StateContenderRound:
                case StateContenderRoundAcknowledge:
                case StateUnstack:
                case StateUnstackAcknowledge:
                    return "CombatRound";
                case StateWaitingSandboxTurnBegin:
                case StateWaitingStrike:
                    return "Waiting";
                case StateInstantResolve:
                case StateDefenderEmpty:
                case StateDefenderRetreat:
                case StateAttackerRetreat:
                    return "Resolving";
                case StateResult:
                case StateResultAcknowledge:
                case StateCancelled:
                case StateFinished:
                    return "Finished";
                default:
                    return "Unknown";
            }
        }

        /// <summary>True when <paramref name="action"/> is one of the canonical battle_command values.</summary>
        public static bool IsKnownBattleCommand(string action)
        {
            if (string.IsNullOrWhiteSpace(action)) return false;
            string trimmed = action.Trim();
            if (TacticalRules.IsTactical(trimmed.ToLowerInvariant())) return true;
            foreach (string known in AllBattleCommands)
            {
                if (string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static BattleActionDecision EvaluateParticipant(BattleActionDecision decision, bool siegeCommandAvailable, bool alreadyConfirmed = false)
        {
            string state = decision.BattleState;
            if (state.Length == 0)
            {
                decision.ReasonTag = "UnknownState";
                return decision;
            }
            if (decision.IsFinished)
            {
                Add(decision, BattleCommandAck);
                decision.ReasonTag = "FinishedAwaitingAck";
                decision.RecommendedAction = BattleCommandAck;
                Disallow(decision, BattleCommandInstant, "BattleFinished");
                Disallow(decision, BattleCommandConfirm, "BattleFinished");
                Disallow(decision, BattleCommandAi, "BattleFinished");
                Disallow(decision, BattleCommandRetreat, "BattleFinished");
                Disallow(decision, BattleCommandSurrender, "BattleFinished");
                return decision;
            }

            switch (state)
            {
                case StateNone:
                case StateInitialized:
                case StateStart:
                    Add(decision, BattleCommandAi);
                    decision.ReasonTag = "TransitionState";
                    decision.RecommendedAction = BattleCommandAi;
                    break;

                case StateSiege:
                case StateSiegeContinued:
                    // Siege resolution is owned by siege_command; battle_command is rejected by the engine.
                    decision.ReasonTag = "SiegeUsesSiegeCommand";
                    Disallow(decision, BattleCommandInstant, "SiegeUsesSiegeCommand");
                    Disallow(decision, BattleCommandConfirm, "SiegeUsesSiegeCommand");
                    Disallow(decision, BattleCommandAi, "SiegeUsesSiegeCommand");
                    Disallow(decision, BattleCommandRetreat, "SiegeUsesSiegeCommand");
                    Disallow(decision, BattleCommandSurrender, "SiegeUsesSiegeCommand");
                    Disallow(decision, BattleCommandAck, "SiegeUsesSiegeCommand");
                    break;

                case StateConfirmation:
                    AddIf(decision, BattleCommandInstant, decision.CanHumanInstantResolve, "InstantNotAllowed");
                    if (alreadyConfirmed)
                        Disallow(decision, BattleCommandConfirm, "AlreadyConfirmed");
                    else
                        Add(decision, BattleCommandConfirm);
                    Add(decision, BattleCommandAi);
                    AddIf(decision, BattleCommandRetreat, decision.CanRetreat, RetreatLockReason(decision, "RetreatLocked"));
                    Disallow(decision,BattleCommandSurrender,"SurrenderRequiresSiege");
                    decision.ReasonTag = alreadyConfirmed ? "AlreadyConfirmed" : "ActiveCombat";
                    decision.RecommendedAction = alreadyConfirmed
                        ? (decision.CanHumanInstantResolve ? BattleCommandInstant : BattleCommandAi)
                        : BattleCommandConfirm;
                    Disallow(decision, BattleCommandAck, "BattleNotFinished");
                    break;

                case StateDeployment:
                case StateDeploymentAcknowledge:
                    Add(decision, BattleCommandAi);
                    AddIf(decision,BattleCommandRetreat,decision.CanRetreat,RetreatLockReason(decision,"RetreatNotAvailableInDeployment"));
                    Disallow(decision,BattleCommandSurrender,"SurrenderRequiresSiege");
                    decision.ReasonTag = "Deployment";
                    decision.RecommendedAction = BattleCommandAi;
                    Disallow(decision, BattleCommandInstant, "InstantNotAvailableInDeployment");
                    Disallow(decision, BattleCommandConfirm, "AlreadyDeployed");
                    Disallow(decision, BattleCommandAck, "BattleNotFinished");
                    break;

                case StateUnstack:
                case StateUnstackAcknowledge:
                    Add(decision, BattleCommandAi);
                    decision.ReasonTag = "ActiveCombat";
                    decision.RecommendedAction = BattleCommandAi;
                    Disallow(decision, BattleCommandInstant, "InstantNotAvailableInUnstack");
                    Disallow(decision, BattleCommandConfirm, "AlreadyDeployed");
                    Disallow(decision, BattleCommandRetreat, "RetreatNotAvailableInUnstack");
                    Disallow(decision, BattleCommandSurrender, "SurrenderNotAvailableInUnstack");
                    Disallow(decision, BattleCommandAck, "BattleNotFinished");
                    break;

                case StateContenderRound:
                case StateContenderRoundAcknowledge:
                    if (decision.BattleState!=StateContenderRound)decision.CanRetreat=false;
                    Add(decision, BattleCommandAi);
                    AddIf(decision, BattleCommandRetreat, decision.CanRetreat, RetreatLockReason(decision, "RetreatLocked"));
                    Disallow(decision,BattleCommandSurrender,"SurrenderRequiresSiege");
                    decision.ReasonTag = "ActiveCombat";
                    decision.RecommendedAction = BattleCommandAi;
                    Disallow(decision, BattleCommandInstant, "InstantOnlyBeforeDeployment");
                    Disallow(decision, BattleCommandConfirm, "AlreadyDeployed");
                    Disallow(decision, BattleCommandAck, "BattleNotFinished");
                    break;

                case StateWaitingSandboxTurnBegin:
                case StateWaitingStrike:
                    Add(decision, BattleCommandAi);
                    decision.ReasonTag = "WaitingOtherPlayers";
                    decision.RecommendedAction = BattleCommandAi;
                    Disallow(decision, BattleCommandInstant, "WaitingForOpponent");
                    Disallow(decision, BattleCommandConfirm, "WaitingForOpponent");
                    Disallow(decision, BattleCommandRetreat, "WaitingForOpponent");
                    Disallow(decision, BattleCommandSurrender, "WaitingForOpponent");
                    Disallow(decision, BattleCommandAck, "BattleNotFinished");
                    break;

                case StateInstantResolve:
                case StateDefenderEmpty:
                case StateDefenderRetreat:
                case StateAttackerRetreat:
                    Add(decision, BattleCommandAck);
                    decision.ReasonTag = "Resolving";
                    decision.RecommendedAction = BattleCommandAck;
                    Disallow(decision, BattleCommandInstant, "AlreadyResolving");
                    Disallow(decision, BattleCommandConfirm, "AlreadyResolving");
                    Disallow(decision, BattleCommandAi, "AlreadyResolving");
                    Disallow(decision, BattleCommandRetreat, "AlreadyResolving");
                    Disallow(decision, BattleCommandSurrender, "AlreadyResolving");
                    break;

                case StateResult:
                case StateResultAcknowledge:
                case StateCancelled:
                case StateFinished:
                    Add(decision, BattleCommandAck);
                    decision.ReasonTag = "FinishedAwaitingAck";
                    decision.RecommendedAction = BattleCommandAck;
                    Disallow(decision, BattleCommandInstant, "BattleFinished");
                    Disallow(decision, BattleCommandConfirm, "BattleFinished");
                    Disallow(decision, BattleCommandAi, "BattleFinished");
                    Disallow(decision, BattleCommandRetreat, "BattleFinished");
                    Disallow(decision, BattleCommandSurrender, "BattleFinished");
                    break;

                default:
                    // Unknown state: fail-closed, never guess.
                    decision.ReasonTag = "UnknownState";
                    break;
            }

            // Any action still missing from both lists gets an explicit "not allowed in this state" reason
            // so failure echoes can always explain every option.
            foreach (string action in AllBattleCommands)
            {
                if (!IsBattleCommandAllowed(decision, action) &&
                    !decision.DisallowedBattleCommandReasons.ContainsKey(action))
                {
                    decision.DisallowedBattleCommandReasons[action] = "NotAllowedInState";
                }
            }
            return decision;
        }

        private static string RetreatLockReason(BattleActionDecision decision, string fallback)
        {
            return string.IsNullOrWhiteSpace(decision.RetreatLockFailure) ? fallback : decision.RetreatLockFailure;
        }

        private static void Add(BattleActionDecision decision, string action)
        {
            decision.DisallowedBattleCommandReasons?.Remove(action);
            if (!IsBattleCommandAllowed(decision, action)) decision.AllowedBattleCommands.Add(action);
        }

        private static void AddIf(BattleActionDecision decision, string action, bool condition, string reasonIfNot)
        {
            if (condition)
            {
                Add(decision, action);
            }
            else
            {
                Disallow(decision, action, reasonIfNot);
            }
        }

        private static void Disallow(BattleActionDecision decision, string action, string reason)
        {
            if (decision.DisallowedBattleCommandReasons == null)
            {
                decision.DisallowedBattleCommandReasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            if (!decision.DisallowedBattleCommandReasons.ContainsKey(action))
            {
                decision.DisallowedBattleCommandReasons[action] = reason;
            }
        }

        /// <summary>Empty / "None" engine failure-flags string means "no failure bits set".</summary>
        public static bool IsNoneOrEmpty(string failureFlags)
        {
            return string.IsNullOrWhiteSpace(failureFlags)
                || string.Equals(failureFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pure arena configuration classifier matching <c>Battle.GetMaximumRoundCount</c> (RVA=0xB9A68).
        /// Returns <c>"Ambush"</c>, <c>"NavalHighRange"</c> (range &gt;= 3), <c>"NavalLowRange"</c> (0 &lt;= range &lt; 3),
        /// <c>"Ground"</c>, or <c>null</c> (fail-closed) when <paramref name="isNaval"/> is true and
        /// <paramref name="maxRange"/> is missing, negative, or non-finite.
        /// </summary>
        public static string ClassifyBattleArenaKind(bool isAmbush, bool isNaval, float? maxRange)
        {
            if (isAmbush) return "Ambush";
            if (!isNaval) return "Ground";
            if (!maxRange.HasValue || float.IsNaN(maxRange.Value) || float.IsInfinity(maxRange.Value) || maxRange.Value < 0f)
                return null;
            return maxRange.Value >= 3f ? "NavalHighRange" : "NavalLowRange";
        }
    }
}
