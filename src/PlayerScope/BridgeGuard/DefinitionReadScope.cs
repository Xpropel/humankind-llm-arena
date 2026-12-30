#nullable disable
using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A saved game may be reopened at the same turn and frame. Bind the public load
    // token in addition to the viewer. Never send a private cache key to the host.
    public readonly struct DefinitionReadScope
    {
        public readonly int Viewer;
        public readonly string GameId;
        public readonly string LoadId;
        public readonly int Turn;
        public readonly int Frame;

        public DefinitionReadScope(int viewer, string gameId, string loadId, int turn, int frame)
        {
            Viewer = viewer;
            GameId = gameId;
            LoadId = loadId;
            Turn = turn;
            Frame = frame;
        }

        public bool Bound => Viewer >= 0 && Turn >= 0 && Frame >= 0 &&
            !string.IsNullOrWhiteSpace(GameId) && !string.IsNullOrWhiteSpace(LoadId);

        public bool Current(string gameId, string loadId, int turn, int frame) =>
            Bound && GameId == gameId && LoadId == loadId && Turn == turn && frame >= Frame;

        public bool Accepts(DefinitionInspectionDto result) => result != null &&
            result.ViewerEmpireIndex == Viewer &&
            Current(result.GameId, result.LoadId, result.Turn, result.SandboxFrame);
    }
}
