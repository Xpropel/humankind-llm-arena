#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ReserveQueueChecks
    {

        private static bool Verified(BattleCompleteState b,int me,ReserveQueue q)
        {
            return q?.Units!=null && q.Reorderable!=null && q.Units.Count>0 && b.Report?.Available==true &&
                b.Report.Units!=null && b.ViewerTurn.BattleState==b.BattleState &&
                q.Reorderable.Distinct().Count()==q.Reorderable.Count && q.Reorderable.All(q.Units.Contains) &&
                q.Units.All(id=>id!=0 && b.Report.Units.Count(u=>u!=null && u.BattleUnitGuid==id && u.EmpireIndex==me &&
                    u.ViewerTurn!=null && u.IsVisibleToViewer && !u.IsDead &&
                    (u.BattleUnitState=="Reserve" || u.BattleUnitState=="Deploying"))==1);
        }

        public static bool Valid(BattleCompleteState b,int me)
        {
            if (me<0 || b?.ViewerTurn?.EmpireIndex!=me || b.ViewerTurn.OwnReserves==null)return false;
            var ids=new HashSet<ulong>();
            if (!b.ViewerTurn.OwnReserves.All(q=>Verified(b,me,q) && q.Units.All(ids.Add)))return false;
            return b.ViewerTurn.OwnReserveQueuesComplete!=true || b.Report?.Available==true &&
                b.Report.Units!=null && b.Report.Units.Where(u=>u!=null && u.EmpireIndex==me && !u.IsDead &&
                    (u.BattleUnitState=="Reserve" || u.BattleUnitState=="Deploying")).All(u=>ids.Contains(u.BattleUnitGuid));
        }

        public static void RetainVerified(BattleCompleteState b,int me)
        {
            if (b?.ViewerTurn==null || Valid(b,me))return;
            var t=b.ViewerTurn;
            t.OwnReserveQueuesComplete=false;
            if (t.OwnReserves==null || me<0 || t.EmpireIndex!=me)
            {
                t.OwnReserves=new List<ReserveQueue>();
                return;
            }
            var duplicates=new HashSet<ulong>(t.OwnReserves.Where(q=>q?.Units!=null).SelectMany(q=>q.Units)
                .GroupBy(id=>id).Where(group=>group.Count()>1).Select(group=>group.Key));
            t.OwnReserves.RemoveAll(q=>!Verified(b,me,q) || q.Units.Any(duplicates.Contains));
        }

        public static ReserveQueue Find(BattleCompleteState b,int me,ulong id)
        {
            if (id==0 || !Valid(b,me))return null;
            return b.ViewerTurn.OwnReserves.FirstOrDefault(q=>q.Units.Contains(id));
        }

        public static bool CanMove(this ReserveQueue source, ulong id,int position)
        {
            return position>0 && position<=source.Units.Count && source.Units[position-1]!=id && source.Reorderable.Contains(id);
        }

        public static string ReceiptKey(this ReserveQueue source)=>"reserve:"+string.Join(",",source.Units);

        // Only the ordered units are part of the wire key. Re-read the selected
        // participant's permission when binding and again immediately before posting.
        // Position zero denotes entry. Reordering always uses a 1-based position.
        public static bool Current(BattleViewerTurnDto viewer,BattleCellRequest q)
        {
            if (viewer?.OwnReserves==null || q==null || q.Viewer<0 || q.Unit==0 || q.To!=-1 ||
                q.PenultimateTileIndex.HasValue || q.Viewer!=viewer.EmpireIndex ||
                q.Phase!=viewer.BattleState || q.BattleTurn!=viewer.CurrentTurn || q.BattleTurn<0 ||
                (q.Phase!=BattlePhase.StateContenderRound && q.Phase!=BattlePhase.StateDeployment))return false;
            var matches=viewer.OwnReserves.Where(x=>x?.Units?.Contains(q.Unit)==true).Take(2).ToArray();
            if (matches.Length!=1)return false;
            var current=matches[0];
            if (current.Units.Contains(0) || current.Units.Distinct().Count()!=current.Units.Count ||
                current.ReceiptKey()!=q.Target)return false;
            if (q.ReservePosition==0)
                return q.Phase==BattlePhase.StateContenderRound && current.EntryAvailable==true;
            return current.Reorderable!=null && current.Reorderable.Count(id=>id==q.Unit)==1 &&
                current.CanMove(q.Unit,q.ReservePosition);
        }

        public static bool MovedTo(this ReserveQueue source, ReserveQueue after,ulong id,int position)
        {
            if (after==null || !source.CanMove(id,position))return false;
            var expected=new List<ulong>(source.Units);
            if(!expected.Remove(id))return false;
            expected.Insert(position-1,id);
            return expected.SequenceEqual(after.Units);
        }
    }
}
