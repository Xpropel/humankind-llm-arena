using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// A quiet observation still advances the comparison point. Show a delta only
// when the surrounding turn alert is warranted, even during a busy turn.
internal sealed class TurnEconomicChanges
{
    internal readonly record struct Completed(LlmToolCall Call,ToolProcessOutcome Result,EmpireCompleteHumanView Input);
    private sealed record City(string Name,int Tile,decimal? FoodNet,decimal? Industry,
        decimal? StabilityTarget,decimal? Pop);
    private sealed record Scope(string Game,string Load,string Bridge,int Turn,int Seat,int Width,int Height,bool Wrap);
    private sealed record Reading(Scope Scope,ulong Empire,int Frame,long Observation,DateTimeOffset Captured,
        Dictionary<ulong,City> Cities,decimal? MoneyNet,decimal? ResearchNet);
    private Reading? _last;
    private Scope? _scope;
    private bool _continuous;

    private static Reading? Capture(EmpireCompleteHumanView? view,int seat,int turn)
    {
        if (seat<0 || turn<1 || view?.Meta is not {} m || !m.IsAlive || m.Turn!=turn || m.EmpireIndex!=seat ||
            m.SandboxFrame<0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
            m.WorldSeed.HasValue || m.WorldWidth<=0 || m.WorldHeight<=0 || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.BridgeVersion) ||
            view.UnavailableSections is not {Count:0} || view.Settlements==null)return null;
        var scope=new Scope(m.GameId,m.LoadId,m.BridgeVersion,m.Turn,m.EmpireIndex,m.WorldWidth,m.WorldHeight,m.WorldWrap);
        var cities=new Dictionary<ulong,City>();
        var ids=new HashSet<ulong>();
        foreach(var s in view.Settlements){
            if(s==null || s.SettlementGuid==0 || !ids.Add(s.SettlementGuid))return null;
            if(!string.Equals(s.Status,"City",StringComparison.OrdinalIgnoreCase))continue;
            if(s.TileIndex<0 || s.TileIndex>=(long)m.WorldWidth*m.WorldHeight)return null;
            cities.Add(s.SettlementGuid,new City(MapIdentity.Name(s.Name,$"City_{s.SettlementGuid}"),s.TileIndex,
                CityReadings.Value(s.LiveMeasures?.Growth?.Net,s.GrowthNet),CityReadings.Industry(s),
                CityReadings.Target(s),CityReadings.Population(s)));
        }
        return new(scope,m.EmpireGuid,m.SandboxFrame,m.SeatObservationSequence.Value,m.CapturedAtUtc,cities,
            TreasuryReading.MoneyNet(view.Economy),TreasuryReading.Science(view.Economy));
    }

    internal void Seed(EmpireCompleteHumanView? view,int seat,int turn)
    {
        _last=Capture(view,seat,turn);
        _scope=_last?.Scope;
        _continuous=_last!=null;
    }

    internal void Observe(EmpireCompleteHumanView? view,int seat,int turn,List<string> alerts,Completed? order=null)
    {
        var next=Capture(view,seat,turn);
        if(next==null || _scope==null || _scope!=next.Scope){_continuous=false;return;}
        var prior=_last;
        if(prior!=null && (next.Frame<prior.Frame || next.Captured<prior.Captured || next.Observation<=prior.Observation))return;
        bool continuous=_continuous;
        _last=next;
        _continuous=true;
        if(!continuous || prior==null || next.Captured==prior.Captured)return;
        if(alerts.Count==0)
        {
            if(order?.Call?.Name=="city_workers")TryFaith(order,view!,prior,[],alerts);
            else if(order is { Call.Name:"city_queue",Input:{} start } batch &&
                    start.Meta is {} m && prior.Empire==m.EmpireGuid && prior.Frame==m.SandboxFrame &&
                    prior.Observation==m.SeatObservationSequence && prior.Captured==m.CapturedAtUtc &&
                    QueueFaithReadback.AfterAppend(batch,view!,seat,turn) is {} line)alerts.Add(line);
            return;
        }
        var shiftedIds=new List<ulong>();
        var shiftedCities=new List<string>();
        foreach(var (id,now) in next.Cities)
        {
            if(!prior.Cities.TryGetValue(id,out var previous) || previous.Tile!=now.Tile || previous.Name!=now.Name)continue;
            var fields=new List<string>();
            void Change(string label,decimal? before,decimal? current,string format,string unit)
            {
                if (before.HasValue && current.HasValue && current!=before)
                    fields.Add($"{label} `{CityReadings.Text(before,format)}{(unit=="%"?unit:"")}->{CityReadings.Text(current,format)}{unit}`");
            }
            Change("Pop",previous.Pop,now.Pop,"0.###","");
            Change("FoodNet",previous.FoodNet,now.FoodNet,"+0.0##;-0.0##;0.0","/t");
            Change("Ind",previous.Industry,now.Industry,"0.0##","/t");
            Change("StabTarget",previous.StabilityTarget,now.StabilityTarget,"0.###","%");
            if (fields.Count>0)
            {
                shiftedIds.Add(id);
                shiftedCities.Add($"{now.Name}: {string.Join(", ",fields)}");
            }
        }
        if (shiftedCities.Count > 0)
            alerts.Add($"  - *Affected City Shifts vs previous observation `[L2.4]`*: {string.Join("; ", shiftedCities)}");
        var changes=new List<string>();
        void Net(string label,decimal? prior,decimal? current)
        {
            if (prior.HasValue && current.HasValue && prior!=current)
                changes.Add($"{label} `{TreasuryReading.Rate(prior)}->{TreasuryReading.Rate(current)}/t`");
        }
        Net("MoneyNet",prior.MoneyNet,next.MoneyNet);
        Net("SciNet",prior.ResearchNet,next.ResearchNet);
        if (changes.Count>0)
            alerts.Add($"  - *Empire Macro Shift vs previous observation `[L2.3]`*: {string.Join(", ",changes)}");
        TryFaith(order,view!,prior,shiftedIds,alerts);
    }

    // Only a confirmed civic with this city's existing shift or an explicit
    // specialist transfer can carry this annotation. Keep the signed order intact.
    private static void TryFaith(Completed? order,EmpireCompleteHumanView view,Reading prior,
        List<ulong> shiftedIds,List<string> alerts)
    {
        if(order is not {Call:{Name:"enact_civic" or "city_workers"} call,Result:{Succeeded:true} result,Input:{} input} ||
           string.IsNullOrWhiteSpace(call.Id) || call.Name=="enact_civic" && shiftedIds.Count==0 ||
           !ReferenceEquals(result.UpdatedView,view) || result.TurnAlert!=null || !string.IsNullOrEmpty(result.ErrorCode) ||
           result.AuditedActions is not [{Cmd:{} cmd,Res:{PostOrderResponseValue:1} ticket}] ||
           !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
           Capture(input,prior.Scope.Seat,prior.Scope.Turn) is not {} basis ||
           basis.Scope!=prior.Scope || basis.Empire!=prior.Empire || basis.Frame!=prior.Frame ||
           basis.Observation!=prior.Observation || basis.Captured!=prior.Captured)return;
        if(call.Name=="city_workers")
        {
            if(cmd.Parameters is not {Count:4} || !ulong.TryParse(cmd.Parameters.GetValueOrDefault("settlementGuid"),
                System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong requested) ||
                requested==0 || string.IsNullOrEmpty(call.ArgumentsJson))return;
            try
            {
                using var doc=System.Text.Json.JsonDocument.Parse(call.ArgumentsJson);
                var root=doc.RootElement;
                if(root.ValueKind!=System.Text.Json.JsonValueKind.Object ||
                   root.EnumerateObject().Where(x=>x.NameEquals("cityId")).Take(2).ToArray() is not [var id] ||
                   id.Value.ValueKind is not (System.Text.Json.JsonValueKind.String or System.Text.Json.JsonValueKind.Number) ||
                   id.Value.ToString()!=requested.ToString(System.Globalization.CultureInfo.InvariantCulture))return;
            }
            catch(System.Text.Json.JsonException)
            {
                // Never log the argument text or change the receipt of an accepted order.
                System.Diagnostics.Trace.TraceWarning("City worker arguments could not be parsed. Skipped the optional faith comparison.");
                return;
            }
            shiftedIds=[requested];
        }
        string? notice=null;
        foreach(var id in shiftedIds)
        {
            if(!basis.Cities.TryGetValue(id,out var was) || !prior.Cities.TryGetValue(id,out var matched) || was!=matched ||
               EnginePanelInspector.CurrentFaithChange(input,view,id) is not {} line)continue;
            if(notice!=null)return;
            notice=line;
        }
        if(notice==null || string.IsNullOrEmpty(result.Feedback))return;
        string suffix=string.Join("\n",alerts.Append(notice));
        if((long)result.Feedback.Length+1+suffix.Length>8192)return;
        var trial=result.AppendTurnAlert(suffix);
        int seat=prior.Scope.Seat,turn=prior.Scope.Turn;
        if(ToolDeliveryProof.Capture(trial.Feedback,seat,turn,input,view,call.Name,call.ArgumentsJson,action:call.Id)
            ?.WithFramedOrder(call,trial,input,seat,turn,trial.Feedback).OrderText?.Trailing==trial.TurnAlert)alerts.Add(notice);
    }
}
