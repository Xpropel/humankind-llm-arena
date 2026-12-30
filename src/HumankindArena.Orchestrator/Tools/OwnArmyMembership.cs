using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Formation IDs may disappear while their units remain on our own roster.
// Keep only a validated, seat-scoped copy of the immediately preceding rows.
internal sealed class OwnArmyMembership
{
    private sealed record Scope(string Game,string Load,string Bridge,int Turn,int Seat,int MajorCount,int Width,int Height,bool Wrap);
    private sealed record Member(ulong Army,string Type);
    private readonly Scope _scope;
    private readonly int _frame;
    private readonly DateTimeOffset _at;
    private readonly long _sequence;
    private readonly HashSet<ulong> _armies=[];
    private readonly Dictionary<ulong,Member> _members=new();

    private OwnArmyMembership(TurnMetaAndVictoryState m)
    {
        _scope=new(m.GameId,m.LoadId,m.BridgeVersion,m.Turn,m.EmpireIndex,m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap);
        _frame=m.SandboxFrame;_at=m.CapturedAtUtc;_sequence=m.SeatObservationSequence!.Value;
    }

    internal static OwnArmyMembership? Capture(EmpireCompleteHumanView? view,int seat,int turn)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",WorldWidth:>0,WorldHeight:>0,
                SeatObservationSequence:>0,SandboxFrame:>=0} m || m.CapturedAtUtc==default ||
            seat<0 || seat>=m.NumberOfMajorEmpires || turn<1 || m.Turn!=turn || m.EmpireIndex!=seat || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0} ||
            view.Military?.OwnArmies is not {} armies || armies.Count!=view.Military.OwnArmyCount ||
            armies.Count!=view.Military.OwnArmiesTotalCount)return null;
        var result=new OwnArmyMembership(m);
        foreach(var a in armies){
            if(a is not {ArmyGuid:>0, OwnCondition.OwnRosterVerified:true, Units:{Count:>0}} ||
                a.OwnerEmpireIndex!=seat || a.Units.Count!=a.UnitsTotalCount || !result._armies.Add(a.ArmyGuid))return null;
            foreach(var u in a.Units){
                if(u==null || u.UnitGuid is not >0 || string.IsNullOrWhiteSpace(u.DefinitionName) ||
                    !result._members.TryAdd(u.UnitGuid.Value,new Member(a.ArmyGuid,u.DefinitionName)))return null;
            }
        }
        if(result._armies.Overlaps(result._members.Keys))return null;
        return result;
    }

    internal string? Retained(OwnArmyMembership? now,ulong army)
    {
        if(now==null || now._scope!=_scope || now._frame<_frame || now._sequence<=_sequence || now._at<=_at ||
            !_armies.Contains(army) || now._armies.Contains(army))return null;
        var links=new List<string>();
        foreach(var (id,prior) in _members.Where(p=>p.Value.Army==army).OrderBy(p=>p.Key)){
            if(!now._members.TryGetValue(id,out var member) || member.Type!=prior.Type || member.Army==army)return null;
            links.Add($"unitId={id} now in own armyId={member.Army}");
        }
        return links.Count==0?null:$"Former armyId={army} is no longer listed. Your roster still shows "+
            string.Join(", ",links)+$" (F{_frame} -> F{now._frame}).";
    }
}
