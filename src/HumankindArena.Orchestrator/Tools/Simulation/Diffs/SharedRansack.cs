using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Call only after native ticket, action selection and scope binding. The ordinary
    // order stays on the same tile. The cursor may first bring the army to the target.
    private static (OrderOutcomeKind Outcome,string Feedback) RansackChange(
        EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong actor, int tile, bool stop, bool cursor)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "The selected ransack has no matching result yet. Refresh your operations. Do not resubmit automatically.");
        if(actor==0 || tile<0 || cursor && stop || before?.Meta is not {} a || after?.Meta is not {} b ||
            a.WorldWidth<=0 || a.WorldHeight<=0 || tile>=(long)a.WorldWidth*a.WorldHeight || a.WorldWrap!=b.WorldWrap ||
            a.EmpireIndex<0 || a.EmpireIndex!=b.EmpireIndex || a.Turn!=b.Turn || a.SandboxFrame>=b.SandboxFrame ||
            a.GameId!=b.GameId || a.LoadId!=b.LoadId || a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
            FieldIdentity.Army(before,actor) is not {} old || FieldIdentity.Army(after,actor) is not {} next ||
            next.TileIndex!=tile || !cursor && old.TileIndex!=tile)return pending;
        foreach(var v in new[]{before,after})
            if(v.Military?.ActiveRansacks==null || v.Military.CompletedRansacks==null ||
                v.Military.ActiveRansacks.Any(r=>r==null) || v.Military.CompletedRansacks.Any(r=>r==null) ||
                v.Map?.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null) ||
                v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)!=1 || FieldIdentity.Visible(v,tile)==null)return pending;
        if(next.Column!=tile%a.WorldWidth || next.Row!=tile/a.WorldWidth)return pending;
        bool Active(EmpireCompleteHumanView v,ArmyCompleteState army)
        {
            var rows=v.Military.ActiveRansacks.Where(r=>r.ArmyGuid==actor).Take(2).ToArray();
            return rows.Length==1 && army.State=="Ransacking" && rows[0].ArmyEmpireIndex==v.Meta.EmpireIndex &&
                rows[0].TileIndex==tile && rows[0].Column==army.Column && rows[0].Row==army.Row &&
                ActionAvailabilityEvaluator.IsAllocatedRansack(rows[0]);
        }
        ActiveRansackDto[] Results(EmpireCompleteHumanView v)=>v.Military.CompletedRansacks.Where(r=>
            r.ArmyGuid==actor && r.TileIndex==tile && r.TurnCompleted==v.Meta.Turn).Take(2).ToArray();
        var history=Results(before);var current=Results(after);
        if(history.Length>0 || current.Length>1 || current.Length==1 && !FieldIdentity.OwnRansackResult(after,current[0]))
            return pending;
        bool completed=current.Length==1;
        if(stop){
            if(!Active(before,old) || next.State!="Idle" || completed ||
                after.Military.ActiveRansacks.Any(r=>r.ArmyGuid==actor))return pending;
            return (OrderOutcomeKind.Applied,$"Army {actor} stopped ransacking at tile {tile}.");
        }
        if(string.IsNullOrWhiteSpace(old.State) || old.State=="Ransacking" ||
            before.Military.ActiveRansacks.Any(r=>r.ArmyGuid==actor))return pending;
        string prefix=cursor?"OrderGoToAndRansack confirmed. ":"";
        if(Active(after,next) && !completed)
            return (OrderOutcomeKind.Applied,prefix+$"Army {actor} started ransacking at tile {tile}. "+
                (cursor?"Completion and rewards are unconfirmed.":"Completion has not been observed."));
        if(completed && next.State=="Idle" && !after.Military.ActiveRansacks.Any(r=>r.ArmyGuid==actor))
            return (OrderOutcomeKind.Applied,prefix+$"Army {actor} completed the ransack at tile {tile}. Check military operations for the reported rewards.");
        return pending;
    }
}
