using System;
using Amplitude;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // EndGameSnapshot.Synchronize copies MajorEmpires[i].FameScore.Value and
        // FameRankingController.FillCurrentEmpireRankings at IL_0242..IL_029f.
        // Read synchronous L1 primary so ZeroRender 1Hz lag never drops the terminal
        // EndGame scoreboard; fall back to UI PresentationData only when L1 fails.
        private static FinalScoreboardDto ReadFinalScoreboard(int? seats, EndGameSnapshot.Data ui,
            SandboxLegalityAccess.EndGameControllerFacts controller)
        {
            if (controller == null || controller.Status != EndGameStatus.EndGame ||
                controller.IsInPostEndGame == true || !(seats > 0))
                return null;

            string uiDefinition = ui != null && !StaticString.IsNullOrEmpty(ui.EndGameConditionDefinitionName)
                ? ui.EndGameConditionDefinitionName.ToString() : null;
            if (uiDefinition != null && !string.IsNullOrEmpty(controller.DefinitionName) &&
                !string.Equals(uiDefinition, controller.DefinitionName, StringComparison.Ordinal))
                return null;

            if (EndGameL1Scoreboard.TryReadFinalScoreboard(seats.Value, controller, out FinalScoreboardDto l1Board))
                return l1Board;

            if (ui == null || ui.EndGameStatus != EndGameStatus.EndGame || ui.IsInPostEndGame ||
                ui.RankedEmpireIndexes?.Length != seats || ui.FinalFamePerEmpireIndex?.Length != seats)
                return null;

            var board = new FinalScoreboardDto
            {
                EndGameStatus = ui.EndGameStatus.ToString(),
                DefinitionName = uiDefinition,
                TriggeredConditionType = ui.EndGameConditionType == EndGameConditionType.None
                    ? null : ui.EndGameConditionType.ToString(),
                RankedEmpireIndexes = (int[])ui.RankedEmpireIndexes.Clone(),
                FinalFamePerEmpireIndex = Array.ConvertAll(ui.FinalFamePerEmpireIndex, NativeValue.Exact)
            };
            return ScoreboardScope.Complete(board.EndGameStatus, board, seats) ? board : null;
        }
    }
}
