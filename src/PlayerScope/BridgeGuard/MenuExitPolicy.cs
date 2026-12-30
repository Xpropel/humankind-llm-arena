#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Command is valid only at the idle main menu, never in a world, loading screen or lobby.
    public static class MenuExitPolicy
    {
        public static bool Responsive(long? lastUpdateMs) =>
            lastUpdateMs.HasValue && lastUpdateMs.Value >= 0 && lastUpdateMs.Value < 10000;

        public static bool LeaveInProgress(SessionStatusDto state) =>
            state != null && state.SandboxStarted && (state.LastSessionAction=="LeaveGameRequested" ||
                state.LastSessionAction=="LeavingToOutGame");

        // An operator can discard an isolated all-AI branch explicitly. This must never
        // match a normal session, a different preparation, or a loading screen.
        public static bool CanDiscard(SessionStatusDto state,string expected,bool allAi,bool barrierEnabled)
        {
            return allAi && barrierEnabled && state != null && state.SandboxStarted && !state.LoadingScreenVisible &&
                state.RuntimeState == "RuntimeState_InGame" && ExperimentFiles.ValidId(expected) &&
                state.PreparationId == expected && state.Turn >= state.PreparationTurn && state.PreparationTurn >= 1 &&
                (state.PreparationState=="Held" || state.PreparationState=="SetupFailed" ||
                 state.PreparationState=="OperatorInput");
        }

        public static bool Allows(SessionStatusDto state, bool barrierEnabled)
        {
            if (barrierEnabled || state == null || state.SandboxStarted || state.LoadingScreenVisible ||
                state.RuntimeState != "RuntimeState_OutGame") return false;
            switch (state.LastSessionAction)
            {
                case "None":
                case "LeavingToOutGame":
                case "LeaveGameFailed":
                case "NewGameFailed":
                case "LoadSaveFailed":
                case "QuitGameFailed":
                    return true;
                default:
                    return false;
            }
        }
    }
}
