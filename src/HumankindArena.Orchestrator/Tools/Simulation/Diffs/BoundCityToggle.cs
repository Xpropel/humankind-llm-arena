using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static bool BoundCityToggle(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,
        SettlementCompleteState last,bool science,bool start,bool end)
    {
        if(start==end || !BoundNativeChange(cmd,ticket,science?"OrderToggleScienceModeAt":"OrderToggleIndustryModeAt",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            cmd.ActionType!="use_affinity_ability" || cmd.Parameters is not {Count:2} ||
            cmd.Parameters.GetValueOrDefault("ability")!=(science?AffinityChoices.Scientist:AffinityChoices.Builder) ||
            cmd.Parameters.GetValueOrDefault("settlementGuid")!=first.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            first.SettlementGuid==0 || first.SettlementGuid!=last.SettlementGuid ||
            first.MainTerritoryIndex!=last.MainTerritoryIndex || first.TileIndex!=last.TileIndex ||
            first.Row!=last.Row || first.Column!=last.Column)return false;
        bool Matches(EmpireCompleteHumanView v,SettlementCompleteState town,bool on)
        {
            if(!AffinityChoices.Scoped(v) || v.Settlements.Where(x=>x?.SettlementGuid==town.SettlementGuid)
                .Take(2).ToArray() is not [var own] || !ReferenceEquals(town,own) || town.Status!="City" ||
                town.ScienceModeActive!=(science && on) || town.IndustryModeActive!=(!science && on))return false;
            var modes=v.EraAndCulture.AffinityTargets;
            return modes.Ability==cmd.Parameters["ability"] && modes.Targets.Count(x=>x.TargetId==town.SettlementGuid &&
                x.ToggledOn==on)==1 && !modes.Targets.Any(x=>x.TargetId!=town.SettlementGuid && x.ToggledOn==true);
        }
        return Matches(before,first,start) && Matches(after,last,end);
    }
}