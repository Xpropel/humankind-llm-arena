using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private sealed record SelectedRows(J[] Rows,(string Parent,string Child)[] Edges,string Binding);
    private sealed record QueueRevision(MemoryRow Edit,string Label);
    static SelectedRows? OrderedState(J v,int t,int e,string city)
    {
        bool science=city=="";
        var m=v.P("Meta");
        if(m.I("Turn")!=t || t<1 || m.I("EmpireIndex")!=e || e<0 ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0)return null;
        var tech=v.P("Technology");
        J[] rows;
        if(science){
            if(tech.S("QueueSource")!="Simulation.TechnologyQueue" || !tech.B("QueueObserved") ||
                tech.I("QueueViewerEmpireIndex")!=e || tech.P("Queue").ValueKind!=JsonValueKind.Array ||
                tech.P("QueueConstraints").ValueKind!=JsonValueKind.Array)return null;
            rows=tech.List("Queue").ToArray();
        }else{
            if(!PositiveId(city))return null;
            var towns=v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==city).ToArray();
            if(towns is not [var site] || site.P("ConstructionQueue").ValueKind!=JsonValueKind.Array)return null;
            rows=site.List("ConstructionQueue").ToArray();
            if(site.P("ObservedConstructionQueueLength").D()!=rows.Length)return null;
        }
        string Label(string text)=>text.Length+":"+text+"|";
        string binding=(science?"R|":"C|")+Label(m.S("GameId"))+Label(m.S("LoadId"))+
            e+"|"+t+"|"+(science?"":city+"|")+rows.Length+"|";
        var ids=new HashSet<string>();
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(rows.Length>1024)return null;
        for(int i=0;i<rows.Length;i++){
            var row=rows[i];string name=row.S("DefinitionName");
            string id=science?name:row.P("ConstructionId").Value();
            if(row.I("QueueIndex")!=i || !MemoryName(name) || !ids.Add(id))return null;
            binding+=Label(name);
            if(science)continue;
            int tile=row.I("TargetTileIndex"),x=row.I("TargetColumn"),y=row.I("TargetRow");
            if(!PositiveId(id) || row.P("TargetTileIndex").D()!=tile || row.P("TargetColumn").D()!=x || row.P("TargetRow").D()!=y ||
                (tile<0 ? tile!= -1 || x!= -1 || y!= -1 : x<0 || x>=width || y<0 || y>=height || (long)y*width+x!=tile))return null;
            binding+=id+"|"+tile+"|";
        }
        var links=new List<(string,string)>();
        if(science){
            var all=tech.List("AllTechnologies").ToArray();
            if(tech.P("AllTechnologies").ValueKind!=JsonValueKind.Array ||
                all.Any(x=>x.B("IsInQueue") && (!ids.Contains(x.S("DefinitionName")) || x.S("State")=="Completed")) ||
                ids.Any(id=>all.Where(x=>x.S("DefinitionName")==id).ToArray() is not [var node] || !node.B("IsInQueue")))return null;
            var edges=tech.List("QueueConstraints").ToArray();
            if(edges.Length!=0)binding+="Links|"+edges.Length+"|";
            var seen=new HashSet<string>();
            foreach(var edge in edges){
                string parent=edge.S("Parent"),child=edge.S("Child");
                int i=Array.FindIndex(rows,x=>x.S("DefinitionName")==parent),j=Array.FindIndex(rows,x=>x.S("DefinitionName")==child);
                if(i<0 || j<=i || !seen.Add(child))return null;
                binding+=i+"|"+j+"|";links.Add((parent,child));
            }
        }
        return new(rows,links.ToArray(),binding);
    }

    // Start with the visible permutation. For every violated prerequisite
    // use the queue links, in their native priority order, to shift linked
    // rows. The traversal bound prevents malformed ledgers cycling forever.
    static string[]? MovedNames(SelectedRows before,int from,int requested)
    {
        var cells=before.Rows.Select(x=>x.S("DefinitionName")).ToList();
        if(from<0 || requested<0 || from>=cells.Count || requested>=cells.Count || from==requested)return null;
        int steps=0;
        bool Slide(int index,int goal,int depth){
            if(depth>256 || ++steps>4096 || index<0 || index>=cells.Count || goal<0 || goal>=cells.Count)return false;
            if(index==goal)return true;
            string name=cells[index];cells.RemoveAt(index);cells.Insert(goal,name);
            foreach(var link in before.Edges.Reverse()){
                if(name!=link.Parent && name!=link.Child)continue;
                int a=cells.IndexOf(link.Parent),b=cells.IndexOf(link.Child);
                if(a<0 || b<0)return false;
                if(a<b)continue;
                if(!Slide(name==link.Parent?b:a,cells.IndexOf(name),depth+1))return false;
            }
            return true;
        }
        return Slide(from,requested,0)?cells.ToArray():null;
    }

    static QueueRevision? CheckSelection(ActionWitness w)
    {
        bool science=w.Kind is "move_technology" or "remove_technology_at";
        bool remove=w.Kind=="remove_technology_at";
        var p=w.Parameters;var arg=w.Args;
        string city=science?"":p.S("settlementGuid");
        if(!science && (w.Kind!="reorder_construction" || city=="" || city!=arg.P("cityId").Value()) ||
            w.Order!=(remove?"OrderRemoveTechnologyAt":science?"OrderMoveTechnologyInQueue":"OrderMoveConstructionInConstructionQueue") ||
            arg.S("op")!=(remove?"remove":"move"))return null;
        var initial=OrderedState(w.Before,w.T,w.Seat,city);var final=OrderedState(w.After,w.T,w.Seat,city);
        if(initial==null || final==null || initial.Binding!=p.S("expectedQueue"))return null;
        var was=initial.Rows;var now=final.Rows;
        bool Number(string field,string key,out int n){
            n=arg.I(field);
            return n>=0 && n<was.Length && n.ToString()==arg.P(field).Value() && p.S(key)==n.ToString();
        }
        if(!Number(remove?"index":"from",remove?"queueIndex":"fromIndex",out int source))return null;
        string name=was[source].S("DefinitionName");
        if(remove){
            var lost=new HashSet<string>{name};
            foreach(var row in was){
                string key=row.S("DefinitionName");
                if(lost.Contains(key))lost.UnionWith(initial.Edges.Where(x=>x.Parent==key).Select(x=>x.Child));
            }
            if(lost.Count>8 || !was.Select(x=>x.S("DefinitionName")).Where(k=>!lost.Contains(k)).SequenceEqual(now.Select(x=>x.S("DefinitionName"))) ||
               !initial.Edges.Where(q=>!lost.Contains(q.Parent) && !lost.Contains(q.Child)).SequenceEqual(final.Edges))return null;
            var tech=w.After.P("Technology").List("AllTechnologies").ToArray();
            var ordered=was.Where(x=>lost.Contains(x.S("DefinitionName"))).ToArray();
            foreach(string key in lost){
                var cleared=tech.Where(row=>row.S("DefinitionName")==key).ToArray();
                if(cleared is not [var node] || node.P("IsInQueue").ValueKind!=JsonValueKind.False ||
                    node.S("State") is not ("Available" or "LockedByTechnology" or "LockedByEra"))return null;
            }
            string records=string.Join(",",ordered.Select(row=>$"[{row.I("QueueIndex")}]={row.S("DefinitionName")}"));
            return new(new("",w.Frame,now.Length,true,records),
                "Removed from the observed queue: "+string.Join(", ",ordered.Select(x=>x.S("DefinitionName")))+".");
        }
        if(!Number("to","toIndex",out int goal) || source==goal || now.Length!=was.Length)return null;
        int result=goal;
        if(science){
            var predicted=MovedNames(initial,source,goal);
            if(predicted==null || !initial.Edges.SequenceEqual(final.Edges) ||
                !now.Select(x=>x.S("DefinitionName")).SequenceEqual(predicted))return null;
            result=Array.IndexOf(predicted,name);
        }else{
            var permutation=was.ToList();permutation.RemoveAt(source);permutation.Insert(goal,was[source]);
            if(!now.Select((row,i)=>SameQueueItem(permutation[i],row,false)).All(ok=>ok))return null;
        }
        string suffix=!science && now[result].I("TargetTileIndex")>=0?$"@({now[result].I("TargetColumn")},{now[result].I("TargetRow")})":"";
        string verb=result==goal?$"moved from=[{source}] to":$"requested from=[{source}] to=[{goal}] observed";
        string notice=science?$"Requested {name} [{source}] to [{goal}]. Observed at F{w.Before.P("Meta").I("SandboxFrame")} [{source}] and F{w.Frame} [{result}].":"";
        return new(new(city,w.Frame,now.Length,false,$"[{result}]={name}{suffix}",verb),notice);
    }

    void InspectQueueRevision(ActionWitness w,J pre,J post,int position,int length)
    {
        string action=w.Kind;
        bool science=action!="reorder_construction";
        string tool=science?"research_queue":"city_queue";
        bool linked=length==1 && position==0 && pre.S("Stage")=="pre_action" && post.S("Stage")=="post_accept" &&
            pre.S("Disposition")=="pre_action" && post.S("Disposition")=="confirmed" &&
            pre.I("Seq")>0 && pre.I("Seq")<post.I("Seq") && pre.S("ActionId")==post.S("ActionId") &&
            new[]{pre,post}.All(x=>x.S("ToolName")==tool && x.S("ActionType")==action && x.S("NativeOrder")==w.Order &&
                x.S("BatchId")==pre.S("ActionId") && x.I("BatchTotal")==1 && x.I("ItemIndex")==1);
        var found=linked?CheckSelection(w):null;
        void Fact(string key,bool ok)=>CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,action+"."+key,"yes",ok?"yes":"no");
        void Sent(string key,bool ok)=>CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,action+"."+key,"shown",ok?"shown":"",w.Delivery);
        Fact("IndexAndRows",found!=null);
        if(found==null)return;
        if(!science)InspectCityEdit(w);
        var key=(w.T,w.Seat,post.S("ActionId"));
        if(!queueMemory.TryAdd(key,found.Edit))duplicateMemory.Add(key);
        var final=OrderedState(w.After,w.T,w.Seat,found.Edit.City)!;
        var meta=w.After.P("Meta");
        var text=w.Body;
        Sent("OrderConfirmation",text.Split($"Confirmed {action} in frame {w.Frame}.").Length==2 && text.Split("Matched replies 1.").Length==2);
        if(found.Label!="")Sent("SelectedChange",text.Split(found.Label).Length==2);
        if(final.Rows.Length==0)Sent("Empty",text.Contains("Live Research Queue**: `[EMPTY]`"));
        else Sent("RemainingSlots",text.Split('\n').Count(s=>s.TrimStart().StartsWith("- `["))==final.Rows.Length &&
            PrintedRowIdentities(text,final.Rows,science,meta.I("WorldWidth"),meta.I("WorldHeight")) &&
            final.Rows.All(item=>PrintedFinalRow(text,item,science,meta.I("WorldWidth"),meta.I("WorldHeight"))));
    }
}
