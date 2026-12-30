namespace HumankindArena.Orchestrator.Tools;

// Non-positional properties keep older handler signatures unchanged.
public sealed partial record ToolProcessOutcome
{
    internal MarchReading? March {get;init;}
    internal SeaRouteForecast? SeaForecast {get;init;}
    internal RouteReading? Route {get;init;}
    internal RangeReading? Range {get;init;}
}
