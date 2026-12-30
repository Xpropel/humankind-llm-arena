using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ResearchQueueTiming
{
    public static bool Observed(EmpireCompleteHumanView view)
    {
        var t=view.Technology;
        return ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)
            ? t.QueueObserved==true && t.QueueViewerEmpireIndex==view.Meta.EmpireIndex &&
                t.QueueSource is ResearchVisibility.Department or ResearchVisibility.Ai && t.Queue!=null
            : t.QueueObserved!=false;
    }

    public static decimal? Rate(EmpireCompleteHumanView view) =>
        view.Technology.QueueSource==null ? TreasuryReading.Science(view.Economy)
        : CityReadings.Value(view.Technology.ResearchNetExact,view.Technology.ResearchNet);

    // A complete AI sequence can answer whether an item was listed. Do not
    // write that derived answer into the native IsInQueue field on a node.
    public static bool? Listed(EmpireCompleteHumanView view,TechnologyNodeDto node)
    {
        var t=view.Technology;
        if(!Observed(view))return null;
        if(t.QueueSource!=ResearchVisibility.Ai)return node.IsInQueue;
        if(t.QueueObserved!=true || t.QueueViewerEmpireIndex!=view.Meta.EmpireIndex ||
            string.IsNullOrEmpty(node.DefinitionName))return null;
        return t.Queue.Any(q=>q.DefinitionName==node.DefinitionName);
    }

    public static string Dependencies(TechnologyCompleteState state,string definition)
    {
        var links=state.QueueConstraints;
        if(links==null || links.Count==0 || string.IsNullOrEmpty(definition))return "";
        var parents=links.Where(x=>x.Child==definition).Select(x=>x.Parent).ToList();
        var children=links.Where(x=>x.Parent==definition).Select(x=>x.Child).ToList();
        var parts=new List<string>(2);
        if(parents.Count>0)parts.Add("queued parent "+string.Join(", ",parents));
        if(children.Count>0)parts.Add("removing also removes linked children "+string.Join(", ",children));
        return parts.Count==0 ? "" : " | "+string.Join(" | ",parts);
    }

    public static string Preview(EmpireCompleteHumanView view, decimal? cost, decimal? invested) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) ? "ETA unavailable" :
            Estimate(cost,invested,null,Rate(view));

    public static string Source(TechnologyCompleteState state) => state.QueueSource switch
    {
        ResearchVisibility.Department => " | Science department",
        ResearchVisibility.Ai => " | AI snapshot. Count, order and investment may lag after edits.",
        _ => ""
    };

    public static string Gauge(EmpireCompleteHumanView view,TechnologyNodeDto? n)
    {
        if(n?.Gauge is not { } g || view.UnavailableSections?.Contains("Domain5.Technology")!=false ||
            !ResearchVisibility.GaugeMatches(view,n,g))return "";
        return FormattableString.Invariant($" | Technology screen ratios (before clipping): invested={g.ResearchInvestedInPercentExact:G29}, gain input={g.ResearchGainInPercentExact:G29}");
    }

    public static decimal? ObservedStock(TechnologyCompleteState state) =>
        ConstructionDuration.ObservedAmount(state.ResearchStockExact, state.CurrentResearchStock);

    public static decimal? Cost(TechnologyNodeDto item) =>
        ConstructionDuration.ObservedAmount(item.ResearchCostExact, item.ResearchCost)
        ?? ConstructionDuration.ObservedAmount(item.CostExact, item.Cost);

    public static decimal? Invested(TechnologyNodeDto item) =>
        ConstructionDuration.ObservedAmount(item.InvestedScienceExact, item.InvestedScience);

    public static decimal? Invested(QueuedTechnologyDto item) =>
        ConstructionDuration.ObservedAmount(item.InvestedScienceExact, item.InvestedScience);

    public static string Stock(TechnologyCompleteState state) =>
        ObservedStock(state)?.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture) ?? "?";

    public static string Value(decimal? n) => n >= 0m ? CityReadings.Text(n) : "?";

    private static CurrentTechnologyInfoDto? MatchingHead(EmpireCompleteHumanView view, QueuedTechnologyDto row)
    {
        if (view.Technology.QueueSource!=null)return null;
        var ui = view.Meta.EmpireInfo?.CurrentTechnologyInfo;
        return row.QueueIndex == 0 && ui?.IndexInQueue == 0 && !string.IsNullOrWhiteSpace(row.DefinitionName) &&
            string.Equals(row.DefinitionName, ui.TechnologyDefinitionName, StringComparison.OrdinalIgnoreCase) ? ui : null;
    }

    public static decimal? Cost(EmpireCompleteHumanView view, QueuedTechnologyDto row)
    {
        var ui = MatchingHead(view, row);
        return ConstructionDuration.ObservedAmount(ui?.ResearchCostExact, ui?.ResearchCost)
            ?? ConstructionDuration.ObservedAmount(row.CostExact, row.Cost);
    }

    public static string Progress(EmpireCompleteHumanView view, QueuedTechnologyDto row) =>
        $"{Value(Invested(row))}/{Value(Cost(view, row))}";

    public static int? Turns(EmpireCompleteHumanView view, QueuedTechnologyDto row) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) ?
            (Observed(view) && view.Technology.QueueSource==ResearchVisibility.Department &&
             row.ExactTurnsRemaining is >=0 and <int.MaxValue &&
             row.QueueIndex>=0 && row.QueueIndex<view.Technology.Queue.Count &&
             ReferenceEquals(view.Technology.Queue[row.QueueIndex],row) ? row.ExactTurnsRemaining : null) :
        view.Technology.QueueSource==ResearchVisibility.Department ? row.ExactTurnsRemaining :
        MatchingHead(view, row) is { NumberOfRemainingResearchTurn: >= 0 and < int.MaxValue } ui
            ? ui.NumberOfRemainingResearchTurn
            : ConstructionDuration.EstimateExact(Cost(view, row), Invested(row), Rate(view));

    public static string Estimate(decimal? cost, decimal? invested, float? rate, decimal? exactRate = null)
    {
        decimal? science = CityReadings.Value(exactRate, rate);
        int? turns = ConstructionDuration.EstimateExact(cost, invested, science);
        return turns.HasValue ? $"~{turns}t at current rate" : science == 0m
            ? "ETA unavailable — N/A (0 Sci/t)" : "ETA unavailable";
    }

    public static string Label(EmpireCompleteHumanView view, QueuedTechnologyDto row)
    {
        long? ignored = null;
        return Label(view, row, ref ignored);
    }

    public static string? NodeEta(EmpireCompleteHumanView view,TechnologyNodeDto? item)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))return ArchiveEta(item);
        if (item==null || item.State=="Completed" || item.ExactTurnsRemaining is not (>=0 and <int.MaxValue))return null;
        return $"Game ETA {item.ExactTurnsRemaining}t for this item";
    }

    private static string? ArchiveEta(TechnologyNodeDto? item)
    {
        if (item == null) return null;
        if (item.ExactTurnsRemaining is int exact && exact >= 0 && exact < int.MaxValue)
            return $"Game ETA {exact}t";
        if (item.TurnsRemainingEstimate is float est && float.IsFinite(est) && est >= 0f && est < int.MaxValue)
            return $"~{Math.Ceiling(est):0}t";
        return null;
    }

    public static string Label(EmpireCompleteHumanView view, QueuedTechnologyDto row, ref long? cumulative)
    {
        int? duration = Turns(view, row);
        if (view.Technology.QueueSource==ResearchVisibility.Department ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
        {
            cumulative = null;
            return duration.HasValue ? $"Game ETA {duration}t for this item" : "ETA unavailable";
        }
        if (MatchingHead(view, row) is { NumberOfRemainingResearchTurn: >= 0 and < int.MaxValue })
        {
            cumulative += duration;
            return $"UI ETA {duration}t";
        }
        if (duration == null)
        {
            cumulative = null;
            return "ETA unavailable";
        }
        cumulative += duration;
        string total = cumulative.HasValue && row.QueueIndex > 0 ? $", Cumul ~{cumulative}t" : "";
        return $"~{duration}t at current rate{total}";
    }
}
