using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    // Optional complete tails only. Existing rows, city menus, other cities and their
    // omitted-city index always take priority over this single section-wide allowance.
    private const int ExtraQueueChars = 4096;
    private sealed record QueueTail(SettlementCompleteState City,int Offset,string Marker,string Lines);

    private static bool CanShowTail(EmpireCompleteHumanView view,SettlementCompleteState city,int limit)
    {
        if (limit<24 || city is not {SettlementGuid:>0,Status:"City",ConstructionQueue:{} queue} ||
            queue.Count-limit is <1 or >8 || city.ObservedConstructionQueueLength!=queue.Count ||
            !BuyoutAsOf.Current(view) || !view.Meta.IsAlive || view.Meta.CapturedAtUtc==default ||
            view.Settlements?.Where(s=>s?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var own] ||
            !ReferenceEquals(own,city)) return false;
        var seen=new HashSet<ulong>();
        for(int i=0;i<queue.Count;i++){
            var q=queue[i];
            if(q==null || q.QueueIndex!=i || q.ConstructionId==0 || !seen.Add(q.ConstructionId) ||
                !PriorQueueRow.Identifier(q.DefinitionName))return false;
            if(q.TargetTileIndex<0){
                if(q.TargetTileIndex!= -1 || q.TargetColumn!= -1 || q.TargetRow!= -1)return false;
            }else if(q.TargetColumn<0 || q.TargetColumn>=view.Meta.WorldWidth || q.TargetRow<0 ||
                q.TargetRow>=view.Meta.WorldHeight || q.TargetTileIndex!=(long)q.TargetRow*view.Meta.WorldWidth+q.TargetColumn)return false;
        }
        return true;
    }

    private static void PlanQueueTails(List<QueueTail>? tails,List<(string Before,string After)>? plan,
        List<(SettlementCompleteState Settlement,string Block,string IndexEntry)> blocks,
        int projectedTotal,int sectionCap,int cityCap)
    {
        if(plan==null || tails is not {Count:>0} || projectedTotal<0 || projectedTotal>=sectionCap)return;
        long reserve=110L+blocks.Sum(x=>(long)x.IndexEntry.Length+2);
        long room=Math.Min(ExtraQueueChars,(long)sectionCap-projectedTotal-reserve);
        foreach(var tail in tails){
            int i=blocks.FindIndex(x=>ReferenceEquals(x.Settlement,tail.City));
            if(i<0 || room<=0)continue;
            var item=blocks[i];
            int added=Math.Max(0,tail.Lines.Length-tail.Marker.Length);
            if(added>room || (long)item.Block.Length+added>cityCap ||
               tail.Offset<0 || tail.Offset>item.Block.Length-tail.Marker.Length ||
               !item.Block.AsSpan(tail.Offset,tail.Marker.Length).SequenceEqual(tail.Marker))continue;
            string updated=item.Block.Remove(tail.Offset,tail.Marker.Length).Insert(tail.Offset,tail.Lines);
            V065RenderFacts.SanitizeRenderedText(tail.Lines,out int replaced);
            if(replaced!=0)continue;
            plan.Add((item.Block,updated));
            room-=added;
        }
    }

    // Run after the unchanged mailbox allowance has been used. Only an unaltered,
    // unique block from the very same render can be expanded. No extra read.
    private static string FillQueueTails(string layer,List<(string Before,string After)>? plan,long spare)
    {
        if(plan is not {Count:>0} || spare<0)return layer;
        long room=Math.Min(ExtraQueueChars,spare);
        foreach(var (before,after) in plan){
            int cost=Math.Max(0,after.Length-before.Length);
            if(before.Length==0 || cost>room)continue;
            int pos=layer.IndexOf(before,StringComparison.Ordinal);
            if(pos<0 || pos!=layer.LastIndexOf(before,StringComparison.Ordinal) ||
                pos!=0 && layer[pos-1]!='\n' || pos+before.Length<layer.Length && layer[pos+before.Length] is not ('\r' or '\n'))continue;
            layer=layer.Remove(pos,before.Length).Insert(pos,after);
            room-=cost;
        }
        return layer;
    }
}
