using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Transport permits an idle menu. An active command or archive needs a real
// frame, including the legitimate frame/turn zero at the start of a match.
internal static class OverviewReadings
{
    internal static int ReadTurn(this GameOverviewDto? g) => g?.Turn is int t && t>=0
        ? t : throw new InvalidDataException("No current game turn in this observation.");
    internal static int ReadFrame(this GameOverviewDto? g) => g?.SandboxFrame is int frame && frame>=0
        ? frame : throw new InvalidDataException("No current sandbox frame in this observation.");
    internal static int ReadSeatCount(this GameOverviewDto? g) => g?.NumberOfMajorEmpires is int n && n>0
        ? n : throw new InvalidDataException("No major empire count in this observation.");
}
