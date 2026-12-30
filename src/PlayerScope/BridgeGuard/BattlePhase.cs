using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Wire names shared by the snapshot/visibility code and the player's battle panel.
    public static class BattlePhase
    {
        public const string StateNone = "None";
        public const string StateInitialized = "Initialized";
        public const string StateStart = "Start";
        public const string StateSiege = "Siege";
        public const string StateConfirmation = "Confirmation";
        public const string StateUnstack = "Unstack";
        public const string StateUnstackAcknowledge = "UnstackAcknowledge";
        public const string StateDeployment = "Deployment";
        public const string StateDeploymentAcknowledge = "DeploymentAcknowledge";
        public const string StateContenderRound = "ContenderRound";
        public const string StateContenderRoundAcknowledge = "ContenderRoundAcknowledge";
        public const string StateWaitingSandboxTurnBegin = "WaitingSandboxTurnBegin";
        public const string StateWaitingStrike = "WaitingStrike";
        public const string StateInstantResolve = "InstantResolve";
        public const string StateDefenderEmpty = "DefenderEmpty";
        public const string StateDefenderRetreat = "DefenderRetreat";
        public const string StateAttackerRetreat = "AttackerRetreat";
        public const string StateResult = "Result";
        public const string StateResultAcknowledge = "ResultAcknowledge";
        public const string StateCancelled = "Cancelled";
        public const string StateFinished = "Finished";
        public const string StateSiegeContinued = "SiegeContinued";
        public const string ViewerRoleBesieger = "Besieger";
        public const string ViewerRoleDefender = "Defender";
        public const string ViewerRoleThirdPartyVisible = "ThirdPartyVisible";

        // Battle initializes the counter to -1 and resets it before continuing
        // a siege. A real round zero and a missing native read are distinct.
        public static int? ProjectRound(string state, int? raw) =>
            raw == -1 && (state == StateSiege || state == StateSiegeContinued) ? (int?)null : raw;

        public static bool MatchesRound(string state, int? raw, int? projected) =>
            !string.IsNullOrEmpty(state) && raw.HasValue && raw.Value >= -1 &&
            (raw.Value >= 0 || !IsRoundObservation(state)) && ProjectRound(state, raw) == projected;

        // A saved report can still carry the native -1 sentinel. This equality is
        // for displaying already projected observations only. Dispatch must require
        // a fresh native read through MatchesRound, even in siege preparation.
        public static bool ReportRoundMatches(string state, string reportState, int? reportRound, int? currentRound)
        {
            if (string.IsNullOrEmpty(state) || (!string.IsNullOrEmpty(reportState) && reportState != state))
                return false;
            if (state == StateSiege || state == StateSiegeContinued)
                return !(reportRound < -1 || currentRound < -1) &&
                    ProjectRound(state, reportRound) == ProjectRound(state, currentRound);
            return MatchesRound(state, reportRound, currentRound);
        }

        // The native validator can remain enabled until the controller consumes
        // event 47. Preserve the readings but never race that callback.
        public static bool NativeResultTransition(string state, BattleViewerTurnDto turn) =>
            (state==StateResult || state==StateResultAcknowledge) && turn!=null &&
            turn.BattleState==state && turn.NativeResultPresentationActive==true;

        // Older archives have no controller observation. Keep their original
        // interpretation without inferring presentation state from a version.
        public static bool OutstandingResult(string state, BattleViewerTurnDto turn) =>
            (state==StateResult || state==StateResultAcknowledge) && turn!=null &&
            turn.BattleState==state && turn.CanAcknowledgeResultNow==true && turn.HasAcknowledgedPhase==false &&
            turn.NativeResultPresentationActive!=true;

        public static bool IsRoundObservation(string state) =>
            state==StateContenderRound || state==StateContenderRoundAcknowledge;
    }
}
