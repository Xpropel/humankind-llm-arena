using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Information a participant can read before or between inputs, with no cursor request.</summary>
internal static class BattleObservation
{
    internal static string? Describe(EmpireCompleteHumanView view,ulong battle,ulong unit,int tile)
    {
        var b=TacticalRules.Find(view,battle);
        int seat=view.Meta.EmpireIndex,width=view.Meta.WorldWidth;
        if (b?.ViewerTurn is not { PlayerControlEnabled:true } t || t.EmpireIndex!=seat ||
            seat<0 || width<=0 || unit==0 || b.IsFinished || b.BattleState!=t.BattleState ||
            !TacticalGuard.Participant(b,seat) ||
            b.Report?.Available!=true || b.Report.Units==null || b.Report.RoundCount!=b.CurrentRound)return null;
        if (tile<0)
        {
            var reserves=b.Report.Units.Where(u=>u.EmpireIndex==seat && u.BattleUnitGuid==unit &&
                u.IsVisibleToViewer && !u.IsDead && u.BattleUnitState is "Reserve" or "Deploying").Take(2).ToArray();
            if (reserves.Length==1)
            {
                var actor=reserves[0];
                var q=ReserveQueueChecks.Find(b,seat,unit);
                string note=$"Battle {battle} | own battleUnitId={unit} {actor.BattleUnitState}. ";
                if (q==null)return note+"Queue unavailable at this frame. Refresh the roster before choosing an action.";
                note+=$"Reserve position {q.Units.IndexOf(unit)+1}/{q.Units.Count}. ";
                bool grouped=view.Meta.BridgeVersion=="0.6.20" && q.Units.Count>1;
                if (TacticalRules.CanSelect(b,actor,seat,TacticalRules.Reorder))
                    note+=grouped
                        ? $"For reorder_reserve choose a different position in 1..{q.Units.Count}. Then recheck. "
                        : $"Use reorder_reserve with position 1 through {q.Units.Count} to change the order. ";
                if (TacticalRules.CanSelect(b,actor,seat,TacticalRules.Deploy))
                {
                    if (grouped) note+="Entry is checked for the queue. The game checks this unit. ";
                    note+="For deploy_reserve, use this battleUnitId and omit x/y. ";
                }
                else note+="No reserve entry verified now. ";
                return note+"A reserve has no active movement cursor.";
            }
        }
        var own=b.Report.Units.Where(u=>u.EmpireIndex==seat && u.BattleUnitGuid==unit && u.IsVisibleToViewer &&
            !u.IsUndeployed && !u.IsDead && u.TileIndex>=0 && u.Row==u.TileIndex/width && u.Column==u.TileIndex%width).Take(2).ToArray();
        if (own.Length!=1 || tile>=0 && !TacticalRules.LiveCell(view,b,tile))return null;
        var current=own[0];
        bool here=tile==current.TileIndex;
        bool finished=b.BattleState=="ContenderRound" && current.ViewerTurn?.IsTurnFinished==true;
        bool ours=TacticalRules.IsOurPhase(b,seat);
        if (ours && !here && !finished)return null;
        string occupancy="";
        if (tile>=0)
        {
            var other=TacticalRules.UnitAt(b,tile);
            if (here)occupancy=" This is the selected unit's current cell. A move requires a different cell.";
            else if (other!=null && other.EmpireIndex==seat)occupancy=" Your unit occupies this cell.";
            else if (TacticalRules.VisibleOpponents(view,b).Any(x=>x.TileIndex==tile))
                occupancy=" Opposing unit visible in this battle.";
            var hex=view.Map.ExploredHexTiles.FirstOrDefault(x=>x.TileIndex==tile && x.VisibilityState=="LiveVisible" &&
                x.Column==tile%width && x.Row==tile/width && t.VisibleArenaTiles.Contains(x.TileIndex));
            if (hex!=null)occupancy+=$" At ({hex.Column},{hex.Row}) terrain={hex.TerrainType} elevation={hex.Elevation}.";
        }
        string next;
        if (b.BattleState=="Confirmation")
        {
            var options=EnginePanelInspector.EvaluateLiveBattleDecision(b,seat,true);
            next=EnginePanelInspector.IsViewerBattleConfirmationReady(b,seat)
                ?"Your side has already confirmed. Continue other empire decisions while awaiting the next phase."
                :"No unit control during Confirmation. Review battle:"+battle+". Available responses "+
                    (options.AllowedBattleCommands.Count==0?"none":string.Join(", ",options.AllowedBattleCommands))+".";
        }
        else if (finished && ours)next=$"Unit finished this round. Check battle:{battle}:roster for another unit or end the round.";
        else if (ours)next=DeploymentMenu.Missing(view,b,current.TileIndex) ?? $"Inspect battle:{battle}:unit:{unit} for destinations.";
        else next=(finished ? "Unit finished this round. " : "")+$"No current unit input for your side. See battle:{battle}:roster.";
        string health=current.HealthRatio is >=0 and <=1?FormattableString.Invariant($" HP={current.HealthRatio*100:0.#}%."):"";
        return $"Read only. Battle {battle} · {b.BattleState} · own battleUnitId={unit} at ({current.Column},{current.Row})."+
            health+occupancy+" "+next+" No action or damage preview was requested from the engine.";
    }
}
