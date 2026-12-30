using System;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal sealed partial class BridgeHttpServer
    {
        private static (int, string, object) HandleBattleCellOrTargets(int empireIdx, HttpRequestData req, bool targets)
        {
            if (!req.Headers.TryGetValue("X-Arena-Game", out var game) ||
                !req.Headers.TryGetValue("X-Arena-Session", out var load) ||
                !req.Headers.TryGetValue("X-Arena-Turn", out var bound))
                return (409, "Conflict", new { error = "Battle scope required." });

            var cell = BridgeInput.Body<BattleCellRequest>(req.Body);
            if (!ValidateSingleBattleCellScope(empireIdx, cell, game, load, bound,
                out int statusCode, out string statusText, out string error))
                return (statusCode, statusText, new { error = error });

            if (targets)
                return (200, "OK", OrderExecutor.InspectBattleTargets(empireIdx, cell));
            return (200, "OK", OrderExecutor.InspectBattleCell(empireIdx, cell));
        }

        private static (int, string, object) HandleBattleCellsBatch(int empireIdx, HttpRequestData req)
        {
            if (!req.Headers.TryGetValue("X-Arena-Game", out var game) ||
                !req.Headers.TryGetValue("X-Arena-Session", out var load) ||
                !req.Headers.TryGetValue("X-Arena-Turn", out var bound))
                return (409, "Conflict", new { error = "Battle scope required." });

            var batch = BridgeInput.Body<BattleCellBatchRequest>(req.Body);
            if (!ValidateBattleCellsBatch(empireIdx, batch, game, load, bound,
                out int statusCode, out string statusText, out string error))
                return (statusCode, statusText, new { error = error });

            var answer = OrderExecutor.InspectBattleCellsBatch(empireIdx, batch);
            if (answer == null)
                return (409, "Conflict", new { error = "Battle batch scope unavailable." });
            return (200, "OK", answer);
        }

        internal static bool ValidateSingleBattleCellScope(
            int empireIdx,
            BattleCellRequest body,
            string expectedGame,
            string expectedLoad,
            string expectedTurnHeader,
            out int statusCode,
            out string statusText,
            out string error)
        {
            return BattleScopeGuard.ValidateSingleBattleCellScope(
                empireIdx, body, expectedGame, expectedLoad, expectedTurnHeader,
                out statusCode, out statusText, out error);
        }

        internal static bool ValidateBattleCellsBatch(
            int empireIdx,
            BattleCellBatchRequest batch,
            string expectedGame,
            string expectedLoad,
            string expectedTurnHeader,
            out int statusCode,
            out string statusText,
            out string error)
        {
            return BattleScopeGuard.ValidateBattleCellsBatch(
                empireIdx, batch, expectedGame, expectedLoad, expectedTurnHeader,
                out statusCode, out statusText, out error);
        }
    }
}
