using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class BattlePreviewOrders
    {
        private static BattlePreviewDto FailSplit(
            BattlePreviewDto response, BattlePreviewRequestDto request, string reason, string message)
        {
            string direct = reason == "Stale" ? "Stale"
                : (reason == ReasonNotVisible || reason == ReasonUnderFog) ? "NotVisible"
                : reason == "Incomplete" ? "Incomplete" : "Unavailable";
            response.DirectPreviewStatus = direct;
            response.ApproachPreviewStatus = request != null && request.Approach != null
                ? (direct == "Incomplete" ? response.ApproachPreviewStatus : direct)
                : "Omitted";
            return Fail(response, reason, message);
        }

        private static string MapApproachPreviewStatus(string approachReason)
        {
            switch (approachReason)
            {
                case "ApproachFail": return "Fail";
                case "UnderFog": return "UnderFog";
                case "NotVisible": return "NotVisible";
                case "Stale": return "Stale";
                case "TimedOut": return "TimedOut";
                case "AiSnapshotBusy":
                case "DispatchUnavailable": return "Busy";
                case "ApproachPenultimateMismatch": return "PenultimateMismatch";
                default: return "Unavailable";
            }
        }

        private static string MapDirectPreviewStatus(bool isFinished, bool isValid)
        {
            if (isFinished) return "Finished";
            return isValid ? "Confirmed" : "EngineInvalid";
        }

        private static void PopulateDirectPreviewAfterApproachFailure(
            int empireIndex,
            BattlePreviewRequestDto request,
            BattlePreviewDto response,
            EmpireCompleteHumanView before,
            int attackerTile,
            ResolvedTarget target,
            string approachReason,
            string approachMessage)
        {
            response.ApproachPreviewStatus = MapApproachPreviewStatus(approachReason);
            response.ApproachFailureReason = approachReason;
            response.ApproachFailureMessage = approachMessage;
            response.DirectEngineValid = null;
            response.DirectIsFinished = null;

            // Keep target visibility and turn scope strict before any direct preview read.
            if (approachReason == "Stale" || approachReason == "AiSnapshotBusy" || approachReason == "TimedOut")
            {
                response.DirectPreviewStatus = approachReason == "Stale" ? "Stale" : "Unavailable";
                response.DirectPreviewMessage = "Direct preview was skipped because the approach read returned " + approachReason + ". No order sent.";
                return;
            }
            if (response.AttackerIsAdjacent == false)
            {
                response.DirectPreviewStatus = "NotAdjacent";
                response.DirectPreviewMessage = "Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.";
                return;
            }
            if (FieldIdentity.Visible(before, target.TileIndex) == null ||
                (target.Kind == "Army" && !PreviewVisibility.MatchesArmy(before, target.Guid, target.EmpireIndex, target.TileIndex)))
            {
                response.DirectPreviewStatus = "NotVisible";
                response.ApproachPreviewStatus = "NotVisible";
                response.DirectPreviewMessage = ReasonNotVisible;
                return;
            }

            bool CurrentDirect() => CityRead.Locked(() =>
            {
                var now = AISnapshots.Game;
                var world = AISnapshots.World;
                return IsSamePreviewTurn(response, now) &&
                    IsTileInWorld(world, attackerTile) &&
                    IsExploredForViewer(now, attackerTile, empireIndex) &&
                    IsVisibleForViewer(now, attackerTile, empireIndex) &&
                    TryRefreshParticipants(empireIndex, request.ArmyGuid, attackerTile, target, now, world, BuildPresentationLookup(), out _);
            });

            var directNative = new RequestBattlePreview();
            directNative.Clear();
            directNative.AttackerGUID = new SimulationEntityGUID(request.ArmyGuid);
            directNative.DefenderGUID = new SimulationEntityGUID(target.Guid);
            directNative.AttackerPosition = new WorldPosition(attackerTile);
            directNative.DefenderPosition = new WorldPosition(target.TileIndex);

            bool directCompleted = PreviewLockRetry.TryReadPlayerRequestWithRetry(
                response.LoadId,
                (out string s, out bool b) => PlayerRequest.Read(directNative, response.Turn, response.LoadId, CurrentDirect, out s, out b),
                out var directStatus, out _);

            bool ProjectDirect()
            {
                if (!CurrentDirect())
                {
                    response.DirectPreviewStatus = "Stale";
                    response.DirectPreviewMessage = "The selected entities or their visibility changed before direct preview projection.";
                    return false;
                }
                if (!directCompleted)
                {
                    response.DirectPreviewStatus = "Unavailable";
                    response.DirectPreviewMessage = "Direct RequestBattlePreview did not complete (" + directStatus + "). No order sent.";
                    return false;
                }
                var worldSnap = AISnapshots.World;
                if (directNative.AttackerGUID != request.ArmyGuid || directNative.DefenderGUID != target.Guid ||
                    !TryPreviewCell(worldSnap, directNative.AttackerPosition, out var src) || src != attackerTile ||
                    !TryPreviewCell(worldSnap, directNative.DefenderPosition, out var dst) || dst != target.TileIndex)
                {
                    response.DirectPreviewStatus = "Stale";
                    response.DirectPreviewMessage = "Direct RequestBattlePreview coordinates no longer matched the visible target.";
                    return false;
                }
                response.DirectEngineValid = directNative.IsValid;
                response.DirectIsFinished = directNative.IsFinished;
                if (directNative.IsFinished)
                {
                    response.DirectPreviewStatus = "Finished";
                    response.DirectPreviewMessage = "Direct RequestBattlePreview marked this battle finished. No order sent.";
                }
                else if (!directNative.IsValid)
                {
                    response.DirectPreviewStatus = "EngineInvalid";
                    response.DirectPreviewMessage = "Direct RequestBattlePreview returned IsValid=false at the current position. No rejection code was supplied. No order sent.";
                }
                else
                {
                    response.DirectPreviewStatus = "Confirmed";
                    response.DirectPreviewMessage = "Direct RequestBattlePreview succeeded at the current position (read-only; omit route fields to view full matchup). No order sent.";
                }
                return CurrentDirect();
            }

            bool projectedOk;
            bool entered = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(ProjectDirect, out projectedOk);
            if (!entered)
            {
                response.DirectPreviewStatus = SnapshotSyncHook.MatchesLoad(response.LoadId) ? "Unavailable" : "Stale";
                response.DirectPreviewMessage = "Direct preview projection unavailable; retry shortly. No order sent.";
            }
            else if (!projectedOk && response.DirectPreviewStatus == null)
            {
                response.DirectPreviewStatus = "Stale";
                response.DirectPreviewMessage = "The selected entities or their visibility changed during direct preview projection.";
            }
        }
    }
}
