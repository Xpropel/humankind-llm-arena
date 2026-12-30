using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A finished participant is observable on its own. Without a matched
    // event it cannot establish how, or why, the displacement occurred.
    internal static string PendingRoundNotice(int me,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong battle,ulong unit,int wanted)
    {
        if(me<0 || battle==0 || unit==0 || !PlayerViewBoundary.SameFrameScope(before,after) ||
           before.Meta.EmpireIndex!=me || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
           before.Meta.BridgeVersion!="0.6.20" || after.Meta.BridgeVersion!=before.Meta.BridgeVersion ||
           !before.Meta.IsAlive || !after.Meta.IsAlive || before.Meta.Turn<=0 ||
           before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
           before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
           before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Meta.CapturedAtUtc==default ||
           before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc || before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
           before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0})return "";
        int width=after.Meta.WorldWidth, height=after.Meta.WorldHeight;
        if(width<=0 || height<=0 || wanted<0 || wanted>=(long)width*height)return "";
        BattleReportUnitDto? Known(EmpireCompleteHumanView v,out int round,out int turn)
        {
            round=turn=0;
            if(v.Military?.ActiveBattles?.Where(x=>x?.BattleGuid==battle).Take(2).ToArray() is not [var b] ||
               b.IsFinished || b.BattleState!="ContenderRound" || b.CurrentRound is not >=0 ||
               b.Report is not {Available:true,SimulationBattleState:"ContenderRound",Units:not null} ||
               b.Report.RoundCount!=b.CurrentRound || b.ViewerTurn is not {OwnContenderVerified:true,CurrentTurn:>=0} ||
               b.ViewerTurn.EmpireIndex!=me || b.ViewerTurn.BattleState!=b.BattleState ||
               b.Report.Units.Where(x=>x?.BattleUnitGuid==unit).Take(2).ToArray() is not [var u] ||
               u.EmpireIndex!=me || u.IsUndeployed || u.IsDead || !u.IsVisibleToViewer ||
               u.UnitGuid==0 || u.ArmyGuid==0 || string.IsNullOrWhiteSpace(u.DefinitionName) ||
               b.Report.Units.Count(x=>x?.UnitGuid==u.UnitGuid)!=1 || u.TileIndex<0 || u.TileIndex>=(long)width*height ||
               u.Column!=u.TileIndex%width || u.Row!=u.TileIndex/width || u.TileIndex==wanted ||
               u.ViewerTurn?.OwnRoundActions is not {EnumType:"BattleUnitAction",Names:not null})return null;
            round=(int)b.CurrentRound;turn=b.ViewerTurn.CurrentTurn;
            return u;
        }
        var first=Known(before,out int r1,out int t1);
        var current=Known(after,out int r2,out int t2);
        if(first==null || current==null || r1!=r2 || t1!=t2 || first.TileIndex==current.TileIndex ||
           first.UnitGuid!=current.UnitGuid || first.ArmyGuid!=current.ArmyGuid || first.DefinitionName!=current.DefinitionName ||
           first.CanMove!=true || first.ViewerTurn.IsTurnFinished!=false || first.ViewerTurn.MovementRatio is not (>0 and <=1) ||
           first.ViewerTurn.OwnRoundActions.MaskHex!="0x0" || first.ViewerTurn.OwnRoundActions.Names.Length!=0 ||
           current.CanMove!=false || current.ViewerTurn.IsTurnFinished!=true || current.ViewerTurn.MovementRatio!=0f ||
           current.ViewerTurn.OwnRoundActions.MaskHex!="0x10001" ||
           current.ViewerTurn.OwnRoundActions.Names is not {Length:2} flags || !flags.Contains("HasMoved") || !flags.Contains("HasEndedRound"))return "";
        return $" F{after.Meta.SandboxFrame} unit {unit} has finished battle round {r2}. MovementRatio=0, CanMove=False. "+
            $"Do not retry this unit this round. Refresh battle:{battle}:roster before another order.";
    }
}
