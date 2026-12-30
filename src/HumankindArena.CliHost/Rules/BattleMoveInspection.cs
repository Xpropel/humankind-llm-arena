using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Share the read-only page check between the roster hint and the cursor.
// A positive result authorizes neither a destination nor an order.
public static class BattleMoveInspection
{
    public static bool Actor(EmpireCompleteHumanView v,int seat,int turn,ulong battle,ulong who)
    {
        if(seat<0 || turn<1 || battle==0 || who==0 || v?.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,
            WorldHeight:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.EmpireIndex!=seat || m.Turn!=turn || m.CapturedAtUtc==default || m.BridgeVersion!="0.6.20" ||
            v.UnavailableSections is not {Count:0} || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            (long)m.WorldWidth*m.WorldHeight>int.MaxValue ||
            TacticalRules.Find(v,battle) is not {BattleState:"ContenderRound",CurrentRound:>=0,
                ViewerTurn:{OwnContenderVerified:true},Report:{Available:true,SimulationBattleState:"ContenderRound",Units:not null}} b ||
            b.Report.RoundCount!=b.CurrentRound ||
            b.Report.Units.Where(x=>x?.BattleUnitGuid==who).Take(2).ToArray() is not [var actor])return false;
        return TacticalRules.CanSelect(b,actor,seat,TacticalRules.Move) &&
            TacticalRules.Select(v,battle,who,-1,"inspect") is {Phase:"ContenderRound"};
    }
}
