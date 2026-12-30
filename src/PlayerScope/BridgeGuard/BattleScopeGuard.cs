#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Pure scope-pinning and neighbour-visibility guards shared between the Bridge
    // HTTP/forecast paths and offline unit tests. Zero engine types or heuristics.
    public static class BattleScopeGuard
    {
        public const int MaxBattleCellBatchSize = 8;

        public static bool ValidateSingleBattleCellScope(
            int empireIdx,
            BattleCellRequest body,
            string expectedGame,
            string expectedLoad,
            string expectedTurnHeader,
            out int statusCode,
            out string statusText,
            out string error)
        {
            statusCode = 200;
            statusText = "OK";
            error = null;

            if (empireIdx < 0 || body == null || body.Viewer != empireIdx ||
                string.IsNullOrWhiteSpace(body.GameId) || string.IsNullOrWhiteSpace(body.LoadId) ||
                body.Turn < 0 || body.BattleGuid == 0UL || string.IsNullOrWhiteSpace(body.Phase))
            {
                statusCode = 409;
                statusText = "Conflict";
                error = "Battle scope required.";
                return false;
            }

            if (!string.Equals(expectedGame, body.GameId, StringComparison.Ordinal) ||
                !string.Equals(expectedLoad, body.LoadId, StringComparison.Ordinal) ||
                !string.Equals(expectedTurnHeader, body.Turn.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                statusCode = 409;
                statusText = "Conflict";
                error = "Battle scope does not match pinned player headers.";
                return false;
            }

            return true;
        }

        public static bool ValidateBattleCellsBatch(
            int empireIdx,
            BattleCellBatchRequest batch,
            string expectedGame,
            string expectedLoad,
            string expectedTurnHeader,
            out int statusCode,
            out string statusText,
            out string error)
        {
            statusCode = 200;
            statusText = "OK";
            error = null;

            if (empireIdx < 0 || batch == null || batch.Items == null ||
                batch.Items.Count < 1 || batch.Items.Count > MaxBattleCellBatchSize)
            {
                statusCode = 400;
                statusText = "Bad Request";
                error = "Supply between 1 and " + MaxBattleCellBatchSize.ToString(CultureInfo.InvariantCulture) + " battle cell requests.";
                return false;
            }

            var first = batch.Items[0];
            if (!ValidateSingleBattleCellScope(empireIdx, first, expectedGame, expectedLoad, expectedTurnHeader,
                out statusCode, out statusText, out error))
                return false;

            for (int i = 1; i < batch.Items.Count; i++)
            {
                var item = batch.Items[i];
                if (item == null ||
                    item.Viewer != empireIdx ||
                    !string.Equals(item.GameId, first.GameId, StringComparison.Ordinal) ||
                    !string.Equals(item.LoadId, first.LoadId, StringComparison.Ordinal) ||
                    item.Turn != first.Turn ||
                    item.BattleGuid != first.BattleGuid ||
                    !string.Equals(item.Phase, first.Phase, StringComparison.Ordinal) ||
                    item.Round != first.Round ||
                    item.BattleTurn != first.BattleTurn)
                {
                    statusCode = 400;
                    statusText = "Bad Request";
                    error = "All items in a battle-cells batch must share viewer, game, load, turn, battle, phase, round, and battle turn.";
                    return false;
                }
            }

            return true;
        }

        // Battle.UpdateNeighbours and BattleAbilityController neighbour checks inspect
        // BattleTile.UnitOnTop on every adjacent arena tile without visibility checks.
        // Require live battle visibility on all adjacent arena tiles around fromTile
        // (and toTile for unit targets) before exposing a combat forecast. Adjacent
        // tiles outside the arena are skipped by BattleArena.GetTileAtPosition.
        public static bool AllAdjacentArenaTilesVisible(
            int fromTile,
            int toTile,
            bool targetIsFortification,
            ISet<int> arenaTiles,
            Func<int, IEnumerable<int>> adjacentOf,
            Func<int, bool> isLiveVisible)
        {
            if (fromTile < 0 || toTile < 0 || arenaTiles == null || adjacentOf == null || isLiveVisible == null)
                return false;

            bool CheckCenter(int center)
            {
                var adjacent = adjacentOf(center);
                if (adjacent == null) return false;
                foreach (int adj in adjacent)
                {
                    if (adj < 0 || !arenaTiles.Contains(adj)) continue;
                    if (!isLiveVisible(adj)) return false;
                }
                return true;
            }

            return CheckCenter(fromTile) && (targetIsFortification || CheckCenter(toTile));
        }
    }
}
