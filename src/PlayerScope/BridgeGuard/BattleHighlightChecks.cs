#nullable disable
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleHighlightChecks
    {
        // A unit's own cell is a valid highlight origin but cannot be selected
        // as a move destination. This exception applies to no other failure or tool.
        public static bool CursorPermitsHighlights(BattleCellRequest q,int tile,bool moveOnly,string flags)
        {
            if (q==null || q.Phase!="ContenderRound" || q.Unit==0 || q.From<0 || q.To< -1 ||
                tile!=(q.To<0 ? q.From : q.To))return false;
            return flags=="None" || flags=="CannotTargetYourself" && moveOnly && q.To==-1 &&
                !q.PenultimateTileIndex.HasValue && tile==q.From;
        }

        public static bool CanQuery(EmpireCompleteHumanView view,BattleCellRequest q)
        {
            if (view?.Meta==null || !view.Meta.IsAlive || q==null || q.Phase!="ContenderRound" ||
                !TacticalGuard.Same(q,TacticalGuard.Select(view,q.BattleGuid,q.Unit,q.To,"inspect",0,q.PenultimateTileIndex)))
                return false;
            var b=TacticalGuard.Find(view,q.BattleGuid);
            var own=TacticalGuard.UnitAt(b,q.From);
            return b?.ViewerTurn?.OwnContenderVerified==true && TacticalGuard.LiveCell(view,b,q.From) &&
                own!=null && own.EmpireIndex==q.Viewer && own.BattleUnitGuid==q.Unit &&
                own.BattleUnitState=="Deployed" && own.ViewerTurn?.IsDeployedAndIdle==true &&
                own.ViewerTurn.IsTurnFinished==false;
        }

        // Only rebuild a contact from this seat's visible report. Coordinates
        // by themselves do not identify a target, even inside the arena.
        public static BattleCellRequest Contact(EmpireCompleteHumanView v,BattleCellRequest q,int tile)
        {
            if (q==null || tile<0 || tile==q.From || !TacticalGuard.LiveCell(v,TacticalGuard.Find(v,q.BattleGuid),tile))
                return null;
            var candidate=TacticalGuard.Select(v,q.BattleGuid,q.Unit,tile,"inspect");
            return candidate!=null && TacticalGuard.VisibleAttackTarget(v,candidate) ? candidate : null;
        }

        public static bool Safe(EmpireCompleteHumanView v,BattleCellRequest q,BattleTargetHighlights answer)
        {
            var cursor=answer?.Cursor;
            if (cursor==null || cursor.Forecast!=null || !CanQuery(v,q) ||
                !TacticalGuard.SafeAnswer(v,q,cursor) || answer.Tiles==null ||
                !CursorPermitsHighlights(q,q.To<0?q.From:q.To,q.To<0 && cursor.Action=="" && cursor.Path.Count==0,
                    answer.CursorFailureFlags))return false;
            // BattleUnitCursor.AskForAvailableTargetsAround uses the second
            // last step for Attack. It is not the forecast's attack origin.
            int center=cursor.Action==TacticalGuard.Move ? q.To :
                TacticalGuard.AttackAction(cursor.Action) && cursor.Path.Count>1 ? cursor.Path[cursor.Path.Count-2] : q.From;
            if (answer.OriginTileIndex!=center || !TacticalGuard.LiveCell(v,TacticalGuard.Find(v,q.BattleGuid),center))
                return false;
            int prior=-1;
            foreach (int tile in answer.Tiles)
            {
                if (tile<=prior || Contact(v,q,tile)==null)return false;
                prior=tile;
            }
            return true;
        }
    }
}
