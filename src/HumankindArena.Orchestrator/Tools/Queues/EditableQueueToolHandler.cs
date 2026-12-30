using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>One explicit operation per submitted item. Queue observations never generate follow-up orders.</summary>
public sealed partial class EditableQueueToolHandler : ITurnToolHandler
{
    private sealed record RequestedBuildItem(string ItemName, int? X, int? Y);

    public IReadOnlyList<string> HandledTools { get; } = new[] { "city_queue", "research_queue" };

    // Freeze the ordered identities before waiting for a provider. Simultaneous
    // preflight and earlier tools in the same response can publish a newer map.
    internal sealed partial record DecisionQueues(string? Research,IReadOnlyDictionary<ulong,string?> Cities)
    {
        internal static DecisionQueues Capture(EmpireCompleteHumanView view)
        {
            var cities=view.Settlements.Where(c=>c.SettlementGuid!=0).Select(c=>c.SettlementGuid).Distinct().ToArray();
            var labels=new Dictionary<ulong,BuyoutLabel[]>();
            return new(QueueIdentity.For(view,null),cities.ToDictionary(id=>id,id=>
                RepeatedQueueRows.CanIndex(view,id)?QueueIdentity.For(view,id):null))
            {
                Frame=view.Meta.SandboxFrame,
                Sequence=view.Meta.SeatObservationSequence,
                Clock=view.Meta.CapturedAtUtc,
                Complete=view.Meta.WorldSeed==null && view.UnavailableSections is {Count:0},
                Heads=cities.ToDictionary(id=>id,id=>Head.Read(view,id,labels)),
                OriginalLabels=labels
            };
        }

        internal bool Matches(QueuePlan plan) =>
            plan.Orders.Count==1 && plan.Orders[0].Parameters.TryGetValue(QueueIdentity.Field,out var expected) &&
            !string.IsNullOrEmpty(expected) && expected==(plan.Research ? Research : Cities.GetValueOrDefault(plan.City));
    }

    public Task<ToolProcessOutcome> ExecuteAsync(ToolSessionContext ctx,LlmToolCall call,ToolSpec spec,
        Dictionary<string,string> args,EmpireCompleteHumanView view,CancellationToken ct) =>
        ExecuteSelectionAsync(ctx,call,spec,args,view,null,ct);

    internal async Task<ToolProcessOutcome> ExecuteSelectionAsync(ToolSessionContext ctx,LlmToolCall call,
        ToolSpec spec,Dictionary<string,string> args,EmpireCompleteHumanView view,DecisionQueues? selected,
        CancellationToken ct)
    {
        var research = spec.Name == "research_queue";
        if (!research && spec.Name != "city_queue")
            return Invalid(view, "InvalidArguments", "Select city_queue or research_queue.");
        if (ctx.EmpireIndex != view.Meta.EmpireIndex)
            return Invalid(view, "SnapshotUnavailable", "Queue belongs to another player.");
        try
        {
            var plan = MakeQueuePlan(view, call.Id, args, research);
            if (ctx.Turn != view.Meta.Turn || ctx.TurnAdvanced)
                return Invalid(view, "TurnAdvanced", ToolSessionContext.OldTurn);
            if (selected!=null && plan.Operation is "move" or "remove" &&
                PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && !selected.Matches(plan))
                return Invalid(view,"QueueChanged",QueueChangedNotice(plan, view, selected),
                    research?"research":args.GetValueOrDefault("cityId")??"");
            return await ExecutePlan(ctx, view, plan, ct);
        }
        catch (QueueInputException ex)
        {
            string head=$"ERROR [{ex.Code}]: ";
            string message=ex.Selection!="" && ex.Message.StartsWith(head,StringComparison.Ordinal)
                ? ex.Message[head.Length..] : ex.Message;
            string hint=ctx.Turn==view.Meta.Turn && !ctx.InputClosed && !ctx.LastRefreshFailed &&
                !ctx.NeedsFreshViewBeforeNextMutation ? ex.MenuRecheck : "";
            return Invalid(view, ex.Code, ex.Selection+message+hint, args.GetValueOrDefault("cityId") ?? "");
        }
    }

    internal static string QueueChangedNotice(QueuePlan plan, EmpireCompleteHumanView? current=null, DecisionQueues? original=null)
    {
        string source=plan.Research ? "view_panel(tab=\"research\")" :
            $"view_panel(tab=\"cities\",targetId=\"{plan.City}:queue\")";
        if(!plan.Research && plan.Operation is "move" or "remove"){
            string now=current!=null && original!=null?original.CurrentSource(current,plan):"";
            return $"The original queue changed or could not be verified. No order sent. This {plan.Operation} did not run in cityId={plan.City}. "+
                "Moves and removals use the same original positions. One move or removal per city per response. After any edit, even add or top, wait for the next response to move or remove a row in that city. This refusal does not undo earlier orders. "+
                now+$"Check {source} for current 0-based positions.";
        }
        return "The original queue changed or could not be verified. No order sent. "+
            "Moves and removals in one response use the same original positions. An earlier edit can change them (do not batch multiple op=\"move\"/\"remove\" calls in one response — submit 1 per response; no reorder/permutation op is exposed). "+
            $"Check {source} before choosing new indices.";
    }

    private static ToolProcessOutcome Invalid(EmpireCompleteHumanView view, string code, string message, string target = "") =>
        new(false, $"ERROR [{code}] {message}", new(), view, code, target);

    public static string FormatLiveCityQueueTimeline(SettlementCompleteState city, EmpireCompleteHumanView? view = null)
    {
        string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
        if (city.ConstructionQueue.Count==0 && !ConstructionQueueTiming.Empty(city,view))
            return $"- **{cName} Live Queue** unavailable";
        if (city.ConstructionQueue.Count == 0)
            return $"- **{cName} Live Queue**: `[EMPTY]` (Industry=`{ConstructionQueueTiming.RateText(city)}/t`)";

        var sb = new StringBuilder();
        var repeated=RepeatedQueueRows.From(view,city);
        sb.AppendLine($"- **{cName} Live Construction Queue ({city.ConstructionQueue.Count} item(s), Industry=`{ConstructionQueueTiming.RateText(city)}/t`, Stability=`{CityReadings.Text(CityReadings.Stability(city))}%->{CityReadings.Text(CityReadings.Target(city))}%`; independent no-overflow estimates unless timed)**. {ConstructionQueueTiming.Legend}{repeated.Hint}");
        RecruitmentPopulation.Append(sb,view,city);
        bool isHeadShared = city.ConstructionQueue.Any(row =>
            row.QueueIndex == 0 && ConstructionQueueTiming.For(row,city,view).IsShared);
        long? cumTurns = 0;
        foreach (var q in city.ConstructionQueue.OrderBy(x=>x.QueueIndex))
        {
            var timing = ConstructionQueueTiming.For(q, city, view);
            int sharedActiveCities = timing.ActiveCities;
            bool isPart = timing.IsShared;
            cumTurns += timing.Turns;
            string coordTag = q.TargetTileIndex >= 0 ? $" @ ({q.TargetColumn},{q.TargetRow})" : "";
            string overbuildTag = EnginePanelInspector.FormatQueuedOverbuildTag(city, q);
            string partTag = isPart
                ? (q.QueueIndex == 0
                    ? $" [**ACTIVE SHARED — funding {ConstructionQueueTiming.RateText(city)} Ind/t**]"
                    : (sharedActiveCities == 0
                        ? " [**PAUSED SHARED — EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!**]"
                        : " [**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]"))
                : (isHeadShared && q.QueueIndex > 0
                    ? " [Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes]"
                    : string.Empty);
            string statusTag = LiveMapDatabase.QueueSiteStatus(view,q) is string reported ? $" [{reported}]" :
                (!string.IsNullOrWhiteSpace(q.FailureFlags) && !q.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                ? $" [**QueuedBlocked:`{q.FailureFlags}`**]"
                : (q.TargetTileIndex >= 0 && q.FailureFlags=="None" ? " [QueuedValid]" : string.Empty);
            bool rowBlockedByBattleOrSiege = !string.IsNullOrWhiteSpace(q.FailureFlags) &&
                (q.FailureFlags.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) ||
                 q.FailureFlags.Contains("SettlementBesieged", StringComparison.OrdinalIgnoreCase));
            string pausedEtaSuffix = rowBlockedByBattleOrSiege ? " [paused while blocked]" : string.Empty;
            string buyoutText = BuyoutLedger.HasMoneyPrice(q, view)
                ? $" | Buyout=`{BuyoutLedger.MoneyAmount(q):0.###}` Money{(rowBlockedByBattleOrSiege ? " [blocked]" : "")}"
                : string.Empty;
            if (BuyoutLedger.HasPopulationPrice(q))
                buyoutText += string.IsNullOrEmpty(buyoutText)
                    ? $" | PopBuyout=`{BuyoutLedger.PopulationAmount(q):0.###}` Pop{(rowBlockedByBattleOrSiege ? " [blocked]" : "")}"
                    : $" / `{BuyoutLedger.PopulationAmount(q):0.###}` Pop{(rowBlockedByBattleOrSiege ? " [blocked]" : "")}";
            if (view!=null)buyoutText+=BuyoutLedger.Influence(q,BalanceReading.Influence(view.Economy));
            if(!string.IsNullOrEmpty(buyoutText))
                buyoutText+=BuyoutAsOf.QueueAvailability(view,city,q);
            if (view!=null && isPart && q.Category=="EmpireWideConstructionParticipation" &&
                ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
            {
                buyoutText+=BuyoutLedger.PanelProgress(view,city,q,timing,out bool linked);
                if(!linked)partTag="";
                else if(q.QueueIndex==0 && !city.IsAbleToProduce)
                    partTag=" [SHARED · city production unavailable]";
            }
            else buyoutText+=BuyoutLedger.NativeProgress(q,timing);
            string queuedEffectTag = EnginePanelInspector.FormatQueuedNonMapEffectTag(q);
            if (q.QueueIndex == 0)
            {
                string battleBanner = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(city, view);
                if (!string.IsNullOrEmpty(battleBanner))
                    sb.AppendLine("  " + battleBanner);
            }
            sb.AppendLine($"  - `[{q.QueueIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)}{coordTag}{overbuildTag}{statusTag}{timing.SharedStatus(partTag)} | `{timing.Progress}` Ind | **`{timing.Duration}`t**{timing.PooledTag()} (Cumul ~`{ConstructionQueueTiming.Label(cumTurns)}`t{pausedEtaSuffix}){buyoutText}{queuedEffectTag}{repeated.Tag(q.QueueIndex)}");
        }
        return sb.ToString().TrimEnd();
    }

    public static string FormatLiveResearchQueueTimeline(EmpireCompleteHumanView view)
    {
        if (!ResearchQueueTiming.Observed(view))return "- **Live Research Queue** unavailable";
        var rate=CityReadings.SignedRate(ResearchQueueTiming.Rate(view));
        if (view.Technology.Queue.Count == 0)
            return $"- **Live Research Queue**: `[EMPTY]` (`{rate}` Sci/turn{ResearchQueueTiming.Source(view.Technology)})";

        var techByDef = view.Technology.AllTechnologies?
            .Where(t => !string.IsNullOrWhiteSpace(t.DefinitionName))
            .GroupBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var queueIndexByDef = view.Technology.Queue
            .GroupBy(q => q.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().QueueIndex, StringComparer.OrdinalIgnoreCase);

        var sb = new StringBuilder();
        sb.AppendLine($"- **Live Research Queue ({view.Technology.Queue.Count} tech(s), `{rate}` Sci/turn{ResearchQueueTiming.Source(view.Technology)})**:");
        long? cumTurns = 0;
        foreach (var q in view.Technology.Queue.OrderBy(x=>x.QueueIndex))
        {
            string timeLabel = ResearchQueueTiming.Label(view, q, ref cumTurns);
            string reqTag = string.Empty;
            if (techByDef != null &&
                techByDef.TryGetValue(q.DefinitionName, out var node) &&
                node.Prerequisites != null &&
                node.Prerequisites.Count > 0 && node.PrerequisiteSatisfied!=true &&
                node.State is not ("Available" or "Completed") &&
                !node.Prerequisites.Any(p=>techByDef.TryGetValue(p,out var parent) && parent.State=="Completed"))
            {
                var unmetPrereqs = node.Prerequisites
                    .Where(pr =>
                    {
                        if (string.IsNullOrWhiteSpace(pr)) return false;
                        if (techByDef.TryGetValue(pr, out var pn) &&
                            (pn.State.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
                             pn.State.Contains("Researched", StringComparison.OrdinalIgnoreCase)))
                            return false;
                        return true;
                    })
                    .Select(pr =>
                    {
                        string prTitle = techByDef.TryGetValue(pr, out var pn)
                            ? (OfficialEnglishLocalization.ResolveOfficialTitle(pn.DefinitionName, pn.LocalizedName) ?? pn.DefinitionName)
                            : (OfficialEnglishLocalization.ResolveOfficialTitle(pr, null) ?? pr);
                        return queueIndexByDef.TryGetValue(pr, out int prIdx)
                            ? $"{prTitle} `[{prIdx}]`"
                            : $"{prTitle} `[Unqueued]`";
                    })
                    .ToList();
                if (unmetPrereqs.Count > 0)
                    reqTag = $" [Req: {string.Join(" OR ", unmetPrereqs)}]";
            }
            string linked=ResearchQueueTiming.Dependencies(view.Technology,q.DefinitionName);
            if(linked.Length>0)reqTag=linked;
            sb.AppendLine($"  - `[{q.QueueIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)} (`{ResearchQueueTiming.Progress(view, q)}` Sci, {timeLabel}){reqTag}");
        }
        return sb.ToString().TrimEnd();
    }
}
