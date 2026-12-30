using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool ObservedJobs(SettlementCompleteState city) =>
        CityReadings.Workforce(city.Workplaces) is {} totals &&
        (city.UiInputs==null || city.UiInputs.AssignedPopulation==totals.Assigned);

    private static (OrderOutcomeKind Outcome,string Feedback) WorkerEvidence(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "The requested transfer is not confirmed in this city's workforce. Refresh before another order.");
        var p=cmd.Parameters;
        if (!BoundNativeChange(cmd,ticket,"OrderMoveWorkplacePopulation",before,after) ||
            ticket.PostOrderResponseValue is not (null or 1) || HasEngineFailureFlags(ticket) ||
            !string.IsNullOrEmpty(ticket.FailureCode) ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || before.Settlements.Where(c=>c.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} old] ||
            after.Settlements.Where(c=>c.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} now] ||
            !ObservedJobs(old) || !ObservedJobs(now))return pending;
        // Preserve the existing exact source decrease and destination increase check.
        // A valid ticket alone cannot distinguish a transfer from an automatic reassignment.
        var diff=TryVerifySettlementDiff(before.Meta.EmpireIndex,cmd,ticket,before,after,p,cmd.ActionType,before.Meta.WorldWidth);
        return diff is {VerifiedOk:true} confirmed ? (OrderOutcomeKind.Applied,confirmed.Feedback)
            : diff is {Feedback.Length:>0} failed ? (OrderOutcomeKind.PendingOrUnverified,failed.Feedback) : pending;
    }

    // This is a later player reading, separate from the completion and native payment.
    // Do not label changes as caused by the order. Other actions can occur in the same frame.
    internal static string ObservedCityState(GameActionCommandDto cmd,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (cmd.ActionType is not ("attach_territory_to_city" or "detach_territory_from_city" or
                "buyout_construction" or "buyout_available_construction" or "evolve_outpost_to_city") ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || after.UnavailableSections?.Count!=0)return "";
        string field=cmd.ActionType is "attach_territory_to_city" or "detach_territory_from_city" ?
            "citySettlementGuid" : "settlementGuid";
        if (!ulong.TryParse(cmd.Parameters.GetValueOrDefault(field),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || after.Settlements==null ||
            after.Settlements.Where(c=>c!=null && c.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} city])
            return "";
        var readings=new List<string>();
        if (ObservedJobs(city))
            readings.Add("Jobs assigned/slots "+string.Join(", ",city.Workplaces.Select(w=>
                $"{w.WorkplaceType} {CityReadings.WorkplaceValue(w.AssignedPopulation)}/{CityReadings.WorkplaceValue(w.MaxSlots)}")));
        if (city.ConstructionQueue is {} queue && city.ObservedConstructionQueueLength==queue.Count)
        {
            if (queue.Count==0)readings.Add("Queue empty");
            else if (queue[0] is {QueueIndex:0,ConstructionId:>0,Presentation:{} ui} row &&
                !string.IsNullOrWhiteSpace(row.DefinitionName) &&
                queue.Count(q=>q!=null && (q.QueueIndex==0 || q.ConstructionId==row.ConstructionId))==1)
            {
                string head=$"Head [{row.QueueIndex}] {row.DefinitionName} "+
                    $"Flags={ui.FailureFlags??"unknown"} Frozen={ui.Frozen}";
                if (ui.MoneyAllowed && row.BuyoutMoneyExact is >=0m)
                    head+=$" MoneyPrice={row.BuyoutMoneyExact.Value.ToString("G29",CultureInfo.InvariantCulture)} "+
                        $"MoneyAffordable={ui.MoneyAffordable} Treasury={TreasuryReading.Stock(after.Economy?.MoneyStockExact)}";
                if (ui.InfluenceAllowed && ui.InfluenceCostExact is >=0m)
                    head+=$" InfluencePrice={ui.InfluenceCostExact.Value.ToString("G29",CultureInfo.InvariantCulture)} "+
                        $"InfluenceAffordable={ui.InfluenceAffordable}";
                if (ui.PopulationButtonVisible==true && ui.PopulationAllowed && row.BuyoutPopulationExact is >=0m)
                    head+=$" PopulationPrice={row.BuyoutPopulationExact.Value.ToString("G29",CultureInfo.InvariantCulture)} "+
                        $"PopulationAffordable={ui.PopulationAffordable}";
                readings.Add(head);
            }
        }
        return readings.Count==0 ? "" : $" Later cityId={id} F{after.Meta.SandboxFrame} | "+string.Join(" | ",readings)+".";
    }
}
