using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class LastQueueChanges
{
    private static FinalToolObservation Edit(FinalToolObservation receipt,GameActionCommandDto cmd,GameActionResultDto reply,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong? city)
    {
        bool science=city==null;
        bool remove=cmd.ActionType==(science?"remove_technology_at":"remove_construction");
        if(cmd.Parameters==null || (!remove && cmd.ActionType!=(science?"move_technology":"reorder_construction")) ||
            reply.OrderType!=EditableQueueToolHandler.NativeQueueOrder(cmd.ActionType))return receipt;
        bool Index(string key,out int i)=>int.TryParse(cmd.Parameters.GetValueOrDefault(key),NumberStyles.None,
            CultureInfo.InvariantCulture,out i) && i>=0;
        if(!Index(remove?(science?"queueIndex":"constructionIndex"):"fromIndex",out int source))return receipt;
        int end=source;
        if(!remove && (!Index("toIndex",out end) || end==source))return receipt;
        int count;
        PriorQueueRow detail;
        if(science){
            var old=before.Technology.Queue;var now=after.Technology.Queue;
            count=now.Count;
            if(source>=old.Count || !EditableQueueToolHandler.ResearchObservation(before) ||
                !EditableQueueToolHandler.ResearchObservation(after) || before.Technology.QueueSource!=ResearchVisibility.Department ||
                after.Technology.QueueSource!=ResearchVisibility.Department ||
                !EditableQueueToolHandler.MatchesQueueEdit(before,after,[cmd],true))return receipt;
            string name=old[source].DefinitionName;
            if(remove){
                var remaining=now.Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
                var lost=old.Where(x=>!remaining.Contains(x.DefinitionName))
                    .Select(x=>new PriorQueueRow(x.QueueIndex,x.DefinitionName)).ToArray();
                if(lost.Length is <1 or >8 || lost[0].Slot!=source || lost.Length+count!=old.Count)return receipt;
                return receipt with{QueueLength=count,QueueChanges=lost,OriginalSlot=source,RemovedFromQueue=true};
            }
            if(end>=count || count!=old.Count || now.SingleOrDefault(y=>y.DefinitionName==name) is not {} at)return receipt;
            return receipt with{QueueLength=count,QueueChanges=[new(at.QueueIndex,name)],OriginalSlot=source,
                RequestedSlot=end};
        }else{
            var old=before.Settlements.Single(s=>s.SettlementGuid==city).ConstructionQueue;
            var now=after.Settlements.Single(s=>s.SettlementGuid==city).ConstructionQueue;
            count=now.Count;
            if(source>=old.Count || count!=old.Count-(remove?1:0))return receipt;
            var row=old[source];
            if(remove?now.Any(y=>y.ConstructionId==row.ConstructionId):end>=count ||
                now[end].ConstructionId!=row.ConstructionId || now[end].DefinitionName!=row.DefinitionName ||
                now[end].TargetTileIndex!=row.TargetTileIndex)return receipt;
            detail=new(end,row.DefinitionName,row.TargetTileIndex<0?null:row.TargetColumn,row.TargetTileIndex<0?null:row.TargetRow);
        }
        // Require the live order's original selection, along with the precise transition.
        if(!EditableQueueToolHandler.MatchesQueueEdit(before,after,[cmd],science))return receipt;
        return receipt with{CityId=city,QueueLength=count,QueueChanges=[detail],OriginalSlot=source,RemovedFromQueue=remove};
    }

    public static FinalToolObservation From(FinalToolObservation receipt,
        IReadOnlyList<(GameActionCommandDto Cmd,GameActionResultDto Res)> actions,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(actions.Count!=receipt.Verified || actions.Count is <1 or >8 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || after.Meta.EmpireIndex!=receipt.Seat ||
            after.Meta.SandboxFrame!=receipt.Frame || after.Meta.Turn!=receipt.Turn ||
            before.Meta.SandboxFrame>=receipt.Frame || before.Meta.WorldWidth!=after.Meta.WorldWidth ||
            before.Meta.WorldHeight!=after.Meta.WorldHeight)return receipt;
        var changes=new List<PriorQueueRow>();
        if(receipt.Tool=="research_queue"){
            static bool Complete(EmpireCompleteHumanView v){
                var q=v.Technology;
                return q!=null && q.QueueSource=="Simulation.TechnologyQueue" && ResearchQueueTiming.Observed(v) &&
                    q.Queue!=null && q.Queue.Select((x,i)=>x!=null && x.QueueIndex==i &&
                        PriorQueueRow.Identifier(x.DefinitionName)).All(ok=>ok) &&
                    q.Queue.Select(x=>x.DefinitionName).Distinct(StringComparer.Ordinal).Count()==q.Queue.Count;
            }
            if(!Complete(before)||!Complete(after))return receipt;
            if(actions.Count==1 && actions[0].Cmd.ActionType is "remove_technology_at" or "move_technology")
                return Edit(receipt,actions[0].Cmd,actions[0].Res,before,after,null);
            var original=before.Technology.Queue.Select(x=>x.DefinitionName).ToArray();
            var later=after.Technology.Queue;
            if(!original.SequenceEqual(later.Select(x=>x.DefinitionName).Where(original.Contains)))return receipt;
            var requested=new HashSet<string>(StringComparer.Ordinal);
            foreach(var (cmd,answer) in actions){
                string? name=cmd.Parameters?.GetValueOrDefault("technologyName");
                if(cmd.ActionType!="enqueue_technology" || answer.OrderType!="OrderEnqueueTechnology" || name==null ||
                    original.Contains(name) || !requested.Add(name))return receipt;
                var accepted=later.SingleOrDefault(x=>x.DefinitionName==name);
                if(accepted==null)return receipt;
                changes.Add(new(accepted.QueueIndex,accepted.DefinitionName));
            }
            return receipt with{QueueChanges=changes.ToArray(),QueueLength=later.Count};
        }
        if(receipt.Tool!="city_queue" || !ulong.TryParse(actions[0].Cmd.Parameters?.GetValueOrDefault("settlementGuid"),
            NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0)return receipt;
        SettlementCompleteState? Site(EmpireCompleteHumanView v){
            var rows=v.Settlements?.Where(x=>x?.SettlementGuid==id).Take(2).ToArray();
            if(rows is not [var s] || s.ConstructionQueue==null || s.ObservedConstructionQueueLength!=s.ConstructionQueue.Count ||
                s.TileIndex<0 || s.Column<0 || s.Row<0 || s.Column>=v.Meta.WorldWidth || s.Row>=v.Meta.WorldHeight ||
                s.TileIndex!=(long)s.Row*v.Meta.WorldWidth+s.Column)return null;
            var all=new HashSet<ulong>();
            for(int i=0;i<s.ConstructionQueue.Count;i++){
                var row=s.ConstructionQueue[i];
                if(row==null || row.QueueIndex!=i || row.ConstructionId==0 || !all.Add(row.ConstructionId) ||
                    !PriorQueueRow.Identifier(row.DefinitionName))return null;
                if(row.TargetTileIndex<0){
                    if(row.TargetTileIndex!= -1 || row.TargetColumn!= -1 || row.TargetRow!= -1)return null;
                }else if(row.TargetColumn<0 || row.TargetRow<0 || row.TargetColumn>=v.Meta.WorldWidth ||
                    row.TargetRow>=v.Meta.WorldHeight || row.TargetTileIndex!=(long)row.TargetRow*v.Meta.WorldWidth+row.TargetColumn)return null;
            }
            return s;
        }
        var prior=Site(before);var now=Site(after);
        if(prior==null || now==null || prior.TileIndex!=now.TileIndex)return receipt;
        if(actions.Count==1 && actions[0].Cmd.ActionType is "remove_construction" or "reorder_construction")
            return Edit(receipt,actions[0].Cmd,actions[0].Res,before,after,id);
        var known=prior.ConstructionQueue.Select(x=>x.ConstructionId).ToHashSet();
        var final=now.ConstructionQueue;
        static (ulong,string,int) Entry(QueuedConstructionDto item)=>(item.ConstructionId,item.DefinitionName,item.TargetTileIndex);
        if(!prior.ConstructionQueue.Select(Entry).SequenceEqual(final.Where(x=>known.Contains(x.ConstructionId)).Select(Entry)))return receipt;
        var fresh=final.Where(x=>!known.Contains(x.ConstructionId)).ToList();
        if(fresh.Count!=actions.Count)return receipt;
        foreach(var (cmd,answer) in actions){
            var args=cmd.Parameters;
            if(args==null || args.GetValueOrDefault("settlementGuid")!=id.ToString(CultureInfo.InvariantCulture) ||
                !(cmd.ActionType=="enqueue_construction" && answer.OrderType=="OrderEnqueueConstructible" ||
                  cmd.ActionType=="participate_shared_project" && answer.OrderType=="OrderParticipateToEmpireWideConstruction"))return receipt;
            int tile=-1;
            if(args.TryGetValue("tileIndex",out var val) &&
                !int.TryParse(val,NumberStyles.None,CultureInfo.InvariantCulture,out tile))return receipt;
            // "add" is sequential. ConstructionId distinguishes repeated
            // unit types. Each accepted row must occupy its own new slot.
            QueuedConstructionDto accepted;
            if(cmd.ActionType=="enqueue_construction"){
                if(!bool.TryParse(args.GetValueOrDefault("atTop"),out bool top) || top && actions.Count>1)return receipt;
                int slot=top?0:prior.ConstructionQueue.Count+changes.Count;
                if(slot>=final.Count)return receipt;
                accepted=final[slot];
                if(accepted.DefinitionName!=args.GetValueOrDefault("constructibleName") ||
                    accepted.TargetTileIndex!=tile || !fresh.Remove(accepted))return receipt;
            }else{
                if(actions.Count!=1 || fresh.Count!=1 || tile!=-1 || fresh[0].TargetTileIndex!=-1 ||
                    fresh[0].DefinitionName!=args.GetValueOrDefault("constructibleName") ||
                    !EditableQueueToolHandler.MatchesQueueEdit(before,after,[cmd],false))return receipt;
                accepted=fresh[0];
            }
            changes.Add(new(accepted.QueueIndex,accepted.DefinitionName,tile<0?null:accepted.TargetColumn,
                tile<0?null:accepted.TargetRow));
        }
        return receipt with{CityId=id,QueueChanges=changes.ToArray(),QueueLength=final.Count};
    }
}
