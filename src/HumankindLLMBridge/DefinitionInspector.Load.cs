using System;
using System.Diagnostics;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        // An order can invalidate the shared overview while this player's live
        // native snapshot is still valid. Use the overview only as a lower bound.
        internal static bool TryBegin(int viewer, string game, string load, int turn, out DefinitionReadScope scope)
        {
            scope = default;
            var live = AISnapshots.Game;
            if (live == null || live.Turn != turn) return false;
            var sample = new DefinitionReadScope(viewer, game, load, turn, live.SandboxFrame);
            if (sample.Frame < SnapshotSyncHook.LastFrame || !Current(sample)) return false;
            scope = sample;
            return true;
        }

        private static bool Current(DefinitionReadScope scope)
        {
            var game = AISnapshots.Game;
            return game != null && scope.Current(SandboxAccess.GameId, SnapshotSyncHook.CurrentRulesLoadId,
                game.Turn, game.SandboxFrame) && SnapshotSyncHook.MatchesLoad(scope.LoadId);
        }

        private static DefinitionInspectionDto Envelope(DefinitionReadScope scope) =>
            new DefinitionInspectionDto
            {
                ViewerEmpireIndex = scope.Viewer, GameId = scope.GameId, LoadId = scope.LoadId,
                Turn = scope.Turn, SandboxFrame = scope.Frame
            };

        // Discard the entire old response, including resolved names and instance IDs.
        private static DefinitionInspectionDto Expired(DefinitionReadScope scope)
        {
            var empty = Envelope(scope);
            Fail(empty, DefinitionInspectionCodes.FailureReasonSandboxUnavailable,
                "Session changed during inspection. Refresh the player view.");
            return empty;
        }

        internal static DefinitionInspectionDto Inspect(DefinitionReadScope scope, DefinitionInspectionRequestDto request)
        {
            var dto = Envelope(scope);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                if (!Current(scope)) return Expired(scope);
                InspectCore(scope.Viewer, request, dto, stopwatch);
                if (!scope.Accepts(dto) || !Current(new DefinitionReadScope(scope.Viewer, scope.GameId,
                    scope.LoadId, scope.Turn, dto.SandboxFrame))) return Expired(scope);
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                dto = Envelope(scope);
                Fail(dto, DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed,
                    "The definition inspection could not be completed.");
            }
            finally
            {
                dto.ElapsedMs = (int)stopwatch.ElapsedMilliseconds;
            }
            return dto;
        }
    }
}
