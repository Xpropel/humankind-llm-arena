using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Do not infer the global leader or a catch-up rate from a partial list of contacts.
internal static class EraCatchUp
{
    internal static string Describe(TurnMetaAndVictoryState meta)
    {
        var bar = meta.EmpireInfo?.EraStarCatchupInfos?.FirstOrDefault(r => r != null);
        if (bar == null) return "rate unknown";
        var rate = ConstructionDuration.ObservedAmount(bar.PointsPerTurnExact, bar.PointsPerTurn);
        var score = ConstructionDuration.ObservedAmount(bar.ScoreExact, bar.Score);
        var threshold = ConstructionDuration.ObservedAmount(bar.ThresholdExact, bar.Threshold);
        string status = rate == null ? "rate unknown" : rate > 0 ? "active" : "inactive";
        if (rate.HasValue) status += $", points={rate:0.###}/t";
        if (score.HasValue || threshold.HasValue)
            status += $", score={CityReadings.Text(score)}/{CityReadings.Text(threshold)}";
        return status;
    }
}
