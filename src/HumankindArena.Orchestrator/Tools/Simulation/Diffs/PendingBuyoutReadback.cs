using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A later head and a changed balance are observations, never a payment receipt.
    // Only a matching native completion can verify the purchase.
    private static string? PendingBuyoutReadback(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (command.ActionType!="buyout_construction" || ticket.ObservedBuyout!=null ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId))return null;
        var args=command.Parameters;
        var currency=args.GetValueOrDefault("currency");
        string? order=currency switch
        {
            "Population"=>"OrderBuyoutConstructionWithPopulationAt",
            "Money" or "Influence"=>"OrderBuyoutConstructionAt",
            _=>null
        };
        if (order==null || !BoundNativeChange(command,ticket,order,before,after) ||
            args.GetValueOrDefault("constructionIndex")!="0" ||
            !ulong.TryParse(args.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var city) ||
            !ulong.TryParse(args.GetValueOrDefault("constructionId"),NumberStyles.None,CultureInfo.InvariantCulture,out var selected) ||
            city==0 || selected==0)return null;

        SettlementCompleteState? Own(EmpireCompleteHumanView v) =>
            v.Settlements.Where(c=>c.SettlementGuid==city).Take(2).ToArray() is [{Status:"City"} c] &&
            c.ConstructionQueue is {} q && c.ObservedConstructionQueueLength==q.Count &&
            (q.Count==0 || QueueIdentity.For(v,city)!=null && q[0].QueueIndex==0) ? c : null;
        if (Own(before) is not {} initial || Own(after) is not {} current ||
            initial.ConstructionQueue.Count==0 || initial.ConstructionQueue[0].ConstructionId!=selected)return null;
        var prior=initial.ConstructionQueue[0];
        var next=current.ConstructionQueue.FirstOrDefault();
        string present=next==null ? "queue empty" :
            (next.ConstructionId==selected ? "same" : "different")+$" [0] {next.DefinitionName}";
        string people=currency=="Population" && CityReadings.Population(initial) is decimal p && p>=0 &&
            CityReadings.Population(current) is decimal z && z>=0
            ? FormattableString.Invariant($" Population at these frames: {p:G29} to {z:G29}.") : "";
        return $"cityId={city} purchase unconfirmed. F{before.Meta.SandboxFrame} [0] {prior.DefinitionName}. "+
            $"F{after.Meta.SandboxFrame} {present}.{people} "+
            "These observations do not prove payment or completion. Before any new order check "+
            $"view_panel(tab=\"cities\",targetId=\"{city}:queue\").";
    }
}
