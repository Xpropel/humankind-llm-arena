using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A stale stored list can coincide with the requested permutation even
    // when the city is still using the preset. Preserve old unranked archives.
    private static bool VerifiedWorkplaceWeights(int viewer,GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,
        SettlementCompleteState last,bool expert)
    {
        if(first.Workplaces==null || last.Workplaces==null || first.Workplaces.Any(x=>x==null) ||
            last.Workplaces.Any(x=>x==null))return false;
        if(!first.Workplaces.Concat(last.Workplaces).Any(x=>x.AssignmentPriority.HasValue))return true;
        if(viewer!=before.Meta.EmpireIndex || !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            !WorkplaceRanks.Complete(first) || !WorkplaceRanks.Complete(last) ||
            !SameAssignmentCity(first,last,before.Meta.WorldWidth,before.Meta.WorldHeight) ||
            !command.Parameters.TryGetValue("settlementGuid",out string? id) || id!=last.SettlementGuid.ToString() ||
            command.Parameters.Count!=2 || WorkplaceRanks.Expert(last)!=expert)return false;
        if(expert)return command.Parameters.GetValueOrDefault("priorityOrder")==string.Join(",",last.WorkplacePriorityOrder);
        return command.Parameters.GetValueOrDefault("policyName")==last.PopulationAssignmentPolicyName;
    }

    // A stored priority list alone can still belong to an inactive preset.
    internal static HumankindArena.CliHost.FinalToolObservation ClosingExpert(
        HumankindArena.CliHost.FinalToolObservation row,GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(row.Tool!="city_admin" || row.Verified!=1 || row.Seat<0 || row.Turn<=0 ||
            before.Meta.EmpireIndex!=row.Seat || after.Meta.EmpireIndex!=row.Seat ||
            before.Meta.Turn!=row.Turn || after.Meta.Turn!=row.Turn || after.Meta.SandboxFrame!=row.Frame ||
            command.ActionType!="set_assignment_policy" || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
            !BoundNativeChange(command,ticket,"OrderSetAssignmentPolicyExpert",before,after) ||
            command.Parameters is not {Count:2} p || !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),out var id) || id==0 ||
            before.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var first] ||
            after.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var last] ||
            !WorkplaceRanks.Complete(first) || !WorkplaceRanks.Expert(last) ||
            !VerifiedWorkplaceWeights(row.Seat,command,ticket,before,after,first,last,true) ||
            WorkplaceRanks.Expert(first) && first.WorkplacePriorityOrder.SequenceEqual(last.WorkplacePriorityOrder))return row;
        return row with{CityId=id,ExpertPriority=string.Join(",",last.WorkplacePriorityOrder)};
    }

    private static bool SameAssignmentCity(SettlementCompleteState a,SettlementCompleteState b,int width,int height)=>
        width>0 && height>0 && a.TileIndex>=0 && a.TileIndex<(long)width*height && a.Column==a.TileIndex%width &&
        a.Row==a.TileIndex/width && a.TileIndex==b.TileIndex && a.Column==b.Column && a.Row==b.Row &&
        a.MainTerritoryIndex>=0 && a.MainTerritoryIndex==b.MainTerritoryIndex && a.SettlementGuid==b.SettlementGuid;
}
