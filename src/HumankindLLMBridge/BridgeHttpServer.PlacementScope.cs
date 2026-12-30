using System;
using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static class PlacementPreviewScopeValidator
    {
        internal static bool Validate(
            int empireIdx,
            DistrictPlacementPreviewRequestDto body,
            string game,
            string load,
            string turn)
        {
            var scope = body?.Scope;
            if (scope == null || !scope.Valid(empireIdx))
                return false;
            if (string.IsNullOrEmpty(game) || string.IsNullOrEmpty(load) || string.IsNullOrEmpty(turn))
                return false;
            return string.Equals(game, scope.Game, StringComparison.Ordinal) &&
                string.Equals(load, scope.Load, StringComparison.Ordinal) &&
                string.Equals(turn, scope.Turn.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
    }

    internal sealed partial class BridgeHttpServer
    {
        internal static bool ValidatePlacementPreviewScope(
            int empireIdx,
            DistrictPlacementPreviewRequestDto body,
            string game,
            string load,
            string turn) =>
            PlacementPreviewScopeValidator.Validate(empireIdx, body, game, load, turn);
    }
}
