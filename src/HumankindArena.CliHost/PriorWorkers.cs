using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Bounded own-seat game facts only. No tool text, notes, or identifiers of other players.
public sealed record PriorWorkers(ulong City,string From,int OldFrom,int NewFrom,string To,int OldTo,int NewTo)
{
    private static bool Job(string? x)=>x is "Food" or "Industry" or "Money" or "Science";
    internal string Detail()=>City>0 && Job(From) && Job(To) && From!=To && OldFrom>NewFrom && NewFrom>=0 &&
        NewTo>OldTo && OldTo>=0 && OldFrom-NewFrom==NewTo-OldTo
            ?FormattableString.Invariant($" cityId={City} workers {From}={OldFrom}->{NewFrom} {To}={OldTo}->{NewTo}"):"";

    private static Dictionary<string,(int Count,int Slots)>? Read(SettlementCompleteState city)
    {
        if(city.Workplaces is not {Count:4} jobs || CityReadings.Workforce(jobs) is not {} total ||
            city.UiInputs?.AssignedPopulation!=total.Assigned || CityReadings.Population(city) is not decimal people ||
            people<total.Assigned || people!=decimal.Truncate(people))return null;
        var result=new Dictionary<string,(int,int)>(StringComparer.Ordinal);
        foreach(var job in jobs){
            if(!Job(job.WorkplaceType) || job.AssignedPopulation is not float count || job.MaxSlots is not float limit ||
                count>limit || !result.TryAdd(job.WorkplaceType,((int)count,(int)limit)))return null;
        }
        return result;
    }

    public static FinalToolObservation Observe(FinalToolObservation row,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(row.Tool!="city_workers" || row.Verified!=1 || cmd.ActionType!="adjust_workplace_population" ||
            string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
            ticket.OrderType!="OrderMoveWorkplacePopulation" || !ticket.Succeeded || ticket.IsTimeout ||
            ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
            ticket.PostOrderResponseValue!=1 || ticket.PostOrderResponse!="Valid" || ticket.OrderResponse!="Valid" ||
            ticket.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(ticket.FailureCode) ||
            before?.Meta is not {} b || after?.Meta is not {} a || row.Turn<=0 || row.Seat<0 ||
            b.EmpireIndex!=row.Seat || a.EmpireIndex!=row.Seat || b.Turn!=row.Turn || a.Turn!=row.Turn ||
            b.SandboxFrame<0 || a.SandboxFrame!=row.Frame || b.SandboxFrame>=a.SandboxFrame ||
            string.IsNullOrWhiteSpace(b.GameId) || string.IsNullOrWhiteSpace(b.LoadId) ||
            b.GameId!=a.GameId || b.LoadId!=a.LoadId || b.BridgeVersion!=a.BridgeVersion ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            cmd.Parameters is not {} p ||
            !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
            !int.TryParse(p.GetValueOrDefault("delta"),NumberStyles.None,CultureInfo.InvariantCulture,out var delta) || delta<=0 ||
            before.Settlements?.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} old] ||
            after.Settlements?.Where(s=>s?.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} now] ||
            old.TileIndex<0 || old.TileIndex!=now.TileIndex || CityReadings.Population(old)!=CityReadings.Population(now) ||
            Read(old) is not {} initial || Read(now) is not {} final)return row;
        var from=p.GetValueOrDefault("workplace");var to=p.GetValueOrDefault("toWorkplace");
        if(from==null || to==null || from==to || !Job(from) || !Job(to))return row;
        foreach(var (job,value) in initial)
            if(!final.TryGetValue(job,out var seen) || seen.Slots!=value.Slots ||
                seen.Count-value.Count!=(job==from?-delta:job==to?delta:0))return row;
        return row with{WorkerTransfer=new(id,from,initial[from].Count,final[from].Count,to,initial[to].Count,final[to].Count)};
    }
}
