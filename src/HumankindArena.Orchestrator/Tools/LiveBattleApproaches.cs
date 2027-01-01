using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// A read-only menu of the same exact approach previews a participant can
/// request one at a time. The player chooses the origin. No best path,
/// fallback order, inferential adjacency or exploration of fogged tiles.
/// </summary>
internal static class LiveBattleApproaches
{
    // Only a current public open-cell selection can establish absence of a visible target.
    // A failed or stale cursor and a missing or contradictory roster give no such evidence.
    private static bool NoVisibleContact(EmpireCompleteHumanView v,BattleCompleteState b,BattleCellRequest q)
    {
        var m=v.Meta;var t=b.ViewerTurn;
        if(q.Target!="open" || q.Viewer!=m.EmpireIndex || q.BattleGuid!=b.BattleGuid ||
            q.From==q.To || q.To<0 || q.Phase!="ContenderRound" || m.SeatObservationSequence is not >0 ||
            !m.IsAlive || m.WorldSeed.HasValue || m.CapturedAtUtc==default || !BattleCellVisibility.Current(b,m.EmpireIndex) ||
            t.VisibleFortifications==null || t.ForceAIControl!=false || !t.PlayerControlEnabled ||
            t.VisibleArenaTiles==null || t.BattleSightOnly==null || !TacticalRules.LiveCell(v,b,q.To) ||
            t.VisibleArenaTiles.Count(i=>i==q.To)+t.BattleSightOnly.Count(i=>i==q.To)!=1 ||
            t.VisibleArenaTiles.Contains(q.To) && v.Map.ExploredHexTiles.Count(h=>h.TileIndex==q.To)!=1 ||
            t.BattleSightOnly.Contains(q.To) && v.Map.ExploredHexTiles.Any(h=>h.TileIndex==q.To && h.VisibilityState=="LiveVisible") ||
            TacticalRules.UnitAt(b,q.From) is not {BattleUnitState:"Deployed"} own ||
            own.BattleUnitGuid!=q.Unit || own.UnitGuid==0 || own.Column!=q.From%m.WorldWidth || own.Row!=q.From/m.WorldWidth ||
            !TacticalRules.CanSelect(b,own,m.EmpireIndex,"inspect") ||
            b.Report.Units.Count(u=>u!=null && u.IsVisibleToViewer && u.EmpireIndex==q.Viewer && u.UnitGuid==own.UnitGuid)!=1 ||
            b.BattleUnits.Where(u=>u!=null && u.IsVisibleToViewer && !u.IsDead &&
                (u.TileIndex==q.From || u.OwnBattleUnitGuid==q.Unit)).Take(2).ToArray() is not [var marker] ||
            marker.EmpireIndex!=q.Viewer || marker.OwnBattleUnitGuid!=q.Unit || marker.TileIndex!=q.From ||
            marker.Column!=own.Column || marker.Row!=own.Row)return false;
        return !b.Report.Units.Any(u=>u==null || u.TileIndex==q.To && u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed) &&
            !b.BattleUnits.Any(u=>u==null || u.TileIndex==q.To && u.IsVisibleToViewer && !u.IsDead) &&
            !t.VisibleFortifications.Any(w=>w==null || w.TileIndex==q.To);
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view,int seat,int turn,
        ulong battle,ulong unit,int target,string? page,
        Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>> inspect,CancellationToken ct,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? inspectBatch=null)
    {
        const int perPage=LiveBattleChoices.Size;
        ToolProcessOutcome Invalid(string code="BattleCellUnavailable")=>new(false,
            $"ERROR [{code}] Select an acting unit and a visible opposing contact. No order sent.",
            new(),view,code,"military");
        int width=view.Meta.WorldWidth;
        if(width<=0 || view.Meta.EmpireIndex!=seat || view.Meta.Turn!=turn ||
            TacticalRules.Find(view,battle) is not {} b || b.BattleState!="ContenderRound" ||
            !TacticalRules.IsOurPhase(b,seat))return Invalid();
        var direct=TacticalRules.Select(view,battle,unit,target,"inspect");
        if(direct==null || !TacticalRules.VisibleAttackTarget(view,direct))
        {
            if(direct!=null && NoVisibleContact(view,b,direct) &&
                BattleCellGuidance.Denied(view,battle,null,target,null,true) is {} noTarget)return noTarget;
            return BattleCellGuidance.Unconfirmed(view,battle,unit,target,null,true) ?? Invalid();
        }
        if(!int.TryParse(page?.Trim()??"1",NumberStyles.None,CultureInfo.InvariantCulture,out var index) || index<1)
            return Invalid("InvalidPage");

        string Cell(int i)=>$"({i%width},{i/width})";
        // Live battle sight alone does not grant world terrain or topology.
        // Use an observed map edge in either direction, never compute six
        // neighbours from a coordinate or assume a map wraps.
        var origins=new SortedSet<int>();
        foreach(var hex in view.Map.ExploredHexTiles)
        {
            if(hex.VisibilityState!="LiveVisible" || hex.Neighbors==null ||
                !TacticalRules.LiveCell(view,b,hex.TileIndex) ||
                hex.Column!=hex.TileIndex%width || hex.Row!=hex.TileIndex/width)continue;
            foreach(var n in hex.Neighbors)
            {
                if(n==null || n.TileIndex<0 || n.Column!=n.TileIndex%width || n.Row!=n.TileIndex/width)continue;
                int tile=hex.TileIndex==target?n.TileIndex:n.TileIndex==target?hex.TileIndex:-1;
                if(tile>=0 && tile!=target && tile!=direct.From && TacticalRules.LiveCell(view,b,tile))
                    origins.Add(tile);
            }
        }
        int pages=Math.Max(1,(origins.Count+perPage-1)/perPage);
        if(index>pages)return Invalid("InvalidPage");
        var text=new StringBuilder($"Battle {battle} | own battleUnitId={unit} → {Cell(target)} | visible melee approaches {index}/{pages}\n");
        int confirmed=0;
        bool numbered=false;
        var selected=origins.Skip((index-1)*perPage).Take(perPage)
            .Select(origin=>TacticalRules.Select(view,battle,unit,target,"inspect",0,origin))
            .OfType<BattleCellRequest>().Where(q=>q.PenultimateTileIndex.HasValue &&
                TacticalRules.VisibleAttackTarget(view,q)).ToArray();
        var answers=await LiveBattleChoices.TryInspectPageAsync(selected,inspect,ct,inspectBatch);
        foreach(var (q,answer) in selected.Zip(answers ?? Array.Empty<BattleCellResult?>()))
        {
            int origin=q.PenultimateTileIndex!.Value;
            text.Append($"via {Cell(origin)} ");
            if(answer is {Ranged:false} && TacticalRules.MovingAttack(answer.Action) &&
                TacticalRules.SafeAnswer(view,q,answer) && answer.PenultimateTileIndex==origin &&
                TacticalRules.AttackOrigin(q,answer)==origin)
            {
                text.Append($"{answer.Action} | penultimateTileIndex={origin}");
                LiveBattleChoices.AppendPair(text,q,answer,width);
                numbered=true;
                text.AppendLine();
                confirmed++;
            }
            else if(BattleRestrictionDetail.Explain(view,q,answer) is {Length:>0} reason)
            {
                text.AppendLine(reason);
                confirmed++;
            }
            else text.AppendLine("exact approach unconfirmed");
        }
        if(origins.Count==0)text.AppendLine("No other visible neighbour in this player's map edges. An unlisted approach is unknown.");
        if(index<pages)text.AppendLine($"More with page={index+1}.");
        // A verified restriction is a useful reading but supplies no selectable approach.
        if(!numbered)
        {
            text.Append("Read only. This page checks melee approaches only. Direct and ranged previews are separate. ");
            text.Append($"If needed, check battle:{battle}:unit:{unit}:{target%width}:{target/width} once without a suffix. No order sent.");
            if(answers==null)
                return new(false,"ERROR [BattleCellUnavailable] No complete batch reply for this page. "+
                    "(reason=approach_batch_unconfirmed) Ordinary moves were not checked.\n"+text,new(),view,"BattleCellUnavailable","military");
            if(confirmed==0 && origins.Count>0)
                return new(false,"ERROR [BattleCellUnavailable] No exact approach confirmed.\n"+text,new(),view,"BattleCellUnavailable","military");
            return new(true,text.ToString(),new(),view,TargetKey:"military");
        }
        text.Append($"Read only. For strength breakdowns use battle:{battle}:unit:{unit}:{target%width}:{target/width}:via:<x>:<y> ");
        text.Append("only with the via cell from a row showing a numeric penultimateTileIndex. Refresh after any change. Skip :via for direct or ranged previews.");
        return new(true,text.ToString(),new(),view,TargetKey:"military");
    }
}
