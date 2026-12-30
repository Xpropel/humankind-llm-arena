using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Compare against an immutable per-seat observation. Re-reading the same
// frame does not produce another alert or move the comparison backwards.
internal sealed class BuyoutForecast
{
    private sealed record Reading(string Game,string Load,int Seat,int Turn,int Frame,long Sequence,DateTimeOffset Taken,decimal Funds,int Scale);
    private Reading? _last;

    private static Reading? Read(EmpireCompleteHumanView v,int seat,int turn)
    {
        if(!BuyoutAsOf.Current(v) || v.Meta.EmpireIndex!=seat || v.Meta.Turn!=turn ||
            v.Meta.SeatObservationSequence is not long seq || seq<=0 || v.Meta.CapturedAtUtc==default ||
            v.Economy is not {FixedPointScale:>0,MoneyStockRaw:not null,MoneyStockExact:not null} e ||
            e.MoneyStockExact<0 || !BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale))
            return null;
        return new(v.Meta.GameId,v.Meta.LoadId,seat,turn,v.Meta.SandboxFrame,seq,v.Meta.CapturedAtUtc,
            e.MoneyStockExact.Value,e.FixedPointScale.Value);
    }

    internal void Seed(EmpireCompleteHumanView v,int seat,int turn)=>_last=Read(v,seat,turn);

    internal void Observe(EmpireCompleteHumanView v,int seat,int turn,List<string> alerts)
    {
        if(_last is not {} old || Read(v,seat,turn) is not {} fresh ||
            fresh.Game!=old.Game || fresh.Load!=old.Load || fresh.Seat!=old.Seat || fresh.Turn!=old.Turn || fresh.Scale!=old.Scale ||
            fresh.Frame<=old.Frame || fresh.Sequence<=old.Sequence || fresh.Taken<=old.Taken)return;
        _last=fresh;
        if(fresh.Funds!=old.Funds && BuyoutAsOf.Changed(v,fresh.Funds) is {Length:>0} line)alerts.Add(line);
    }
}
