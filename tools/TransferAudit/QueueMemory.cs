using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void QueueCarryControls(Action<bool,string> check)
    {
        const string count="city_queue verified=2 F209",full="city_queue cityId=903 queued=[0]=Food,[1]=Ore queueSize=2 verified=2 F209";
        (bool,bool,bool) MatchRow(params string[] rows)=>MatchPriorRow(rows,"city_queue",209,count,full);
        check(MatchRow(full)==(true,true,false) && MatchRow(count)==(true,false,false),"27.one-bound-line");
        check(MatchRow(full,count)==(false,false,true) && MatchRow(full,full)==(false,false,true) &&
            MatchRow(full,full.Replace("903","912"))==(false,false,true),"27.counterfeit-companion");
        check(MatchRow(full.Replace("903","912"))==(false,false,false) &&
            MatchRow(full,full.Replace("209","2091"))==(true,true,false) &&
            MatchRow(full,full.Replace("city_queue","research_queue"))==(true,true,false),"27.same-frame-other-tool");
        var prior=string.Join(" | ",Enumerable.Repeat("move_army verified=1 F88",11).Append(full));
        check(MatchRow(PriorSegments(prior+" (+1 more tools)"))==(true,true,false) &&
            MatchRow(PriorSegments(prior+" (+40 more tools)"))==(true,true,false),"27.ellipsis-at-cap");
        check(MatchRow(PriorSegments(full+" (+1 more tools)"))==(false,false,false) &&
            MatchRow(PriorSegments(prior+" (+01 more tools)"))!=(true,true,false) &&
            MatchRow(PriorSegments(prior+" (+0 more tools)"))!=(true,true,false),"27.ellipsis-invalid");
        check(StopReason("PlacementUnverified","not_submitted") && StopReason("QueueChanged","stale_view_unsubmitted") &&
            !StopReason("PlacementUnverified","stale_view_unsubmitted") && !StopReason("QueueChanged","not_submitted") &&
            !StopReason("","not_submitted"),"27.stop-reason-bound");
        check(LaterResponse(47,48) && !LaterResponse(47,46) && !LaterResponse(47,47) &&
            !LaterResponse(0,46),"27.receiving-call-order");
        var a=new MemoryRow("903",209,3,false,"[0]=Science@(9,32)");
        var b=a with{Text="[1]=Industry@(18,26)"};var c=a with{Text="[2]=Market@(16,27)"};
        RequestRow[] rest=[new("Food"," (13,29)"),new("Order"," (17,30)")];
        check(EditSummary([a,b,c],false,209,rest)==" cityId=903 queued=[0]=Science@(9,32),[1]=Industry@(18,26),[2]=Market@(16,27)"+
            " queueSize=3 partial stop=PlacementUnverified notSubmitted=#4=Food@(13,29),#5=Order@(17,30). Recheck placement. Do not repeat confirmed items.",
            "27.partial-build-split");
        check(EditSummary([a,b,c],false,208,rest)=="" && EditSummary([a,b,c with{City="914"}],false,209,rest)=="" &&
            EditSummary([a,b,c with{Size=4}],false,209,rest)=="","27.different-city-or-observation");
        check(EditSummary([a,b,c],true,209,rest)=="" && EditSummary([a,b,a],false,209,rest)=="" &&
            EditSummary([a,b,c],false,209,[new("Ghost\n"," (0,0)")])=="","27.invalid-queue-summary");
        check(EditSummary([a with{City="",Text="[2]=Writing"}],true,209,[])==" queued=[2]=Writing queueSize=3" &&
            EditSummary([a with{Removed=true,Size=0,Text="[0]=Pikemen"}],false,209,[])==" cityId=903 removed=[0]=Pikemen queueSize=0",
            "27.removed-empty-and-observed-position");

        Outcome TestEntry(int index,int end)=>new(93,2,36,87,index,"enqueue_construction","city_queue",end,
            "Match","Match","LastBatch","LastBatch",true,1,1,0,end-1,null,null);
        J Result(string id)=>System.Text.Json.JsonSerializer.SerializeToElement(new{ActionId=id,ActionType="enqueue_construction"});
        J Tool(int seq)=>System.Text.Json.JsonSerializer.SerializeToElement(new{Turn=93,EmpireIndex=2,Round=36,ProviderCallSequence=seq,ToolName="city_queue"});
        var earlier=TestEntry(0,207);var later=TestEntry(1,209);var equalButOther=TestEntry(0,207);
        var t0=(93,2,"test-q-a");var t1=(93,2,"test-q-b");
        J[] row=[Result(t0.Item3),Result(t1.Item3)];byAction.Add(t0,[earlier]);byAction.Add(t1,[later]);
        try{
            check(!RememberBoundPrompt(Tool(85),row,209,true) && !RememberBoundPrompt(Tool(87),row,207,true) &&
                !NextReceipt(earlier) && !NextReceipt(later),"27.frame-or-phase-cannot-alias");
            check(!RememberBoundPrompt(Tool(87),[row[1],row[0]],209,true) &&
                !RememberBoundPrompt(Tool(87),[row[0],row[0]],209,true),"27.reordered-or-duplicated");
            byAction[t0].Add(equalButOther);
            check(!RememberBoundPrompt(Tool(87),row,209,true) && !DetailedNext(earlier),"27.ambiguous-action-id");
            byAction[t0].RemoveAt(1);
            check(RememberBoundPrompt(Tool(87),row,209,true) && DetailedNext(earlier) && DetailedNext(later) &&
                !NextReceipt(equalButOther) && !RememberBoundPrompt(Tool(87),row,209,true),"27.original-orders-not-frame-only");
            boundCount.Remove(earlier);boundCount.Remove(later);boundDetail.Remove(earlier);boundDetail.Remove(later);
            check(RememberBoundPrompt(Tool(87),row,209,false) && NextReceipt(earlier) && NextReceipt(later) &&
                !DetailedNext(earlier) && !DetailedNext(later),"27.count-is-not-detail");
        }finally{
            byAction.Remove(t0);byAction.Remove(t1);
            boundCount.Remove(earlier);boundCount.Remove(later);boundDetail.Remove(earlier);boundDetail.Remove(later);
        }
    }

    private sealed record MemoryRow(string City,int EndFrame,int Size,bool Removed,string Text,string? Move=null);
    private readonly Dictionary<(int Turn,int Seat,string Id),MemoryRow> queueMemory=[];
    private readonly HashSet<(int Turn,int Seat,string Id)> duplicateMemory=[];
    private readonly Dictionary<(int Turn,int Seat,string Id),List<Outcome>> byAction=[];
    private readonly HashSet<Outcome> boundCount=new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Outcome> boundDetail=new(ReferenceEqualityComparer.Instance);
    private readonly List<object> priorEvidence=[];

    void RememberQueueRow(ActionWitness w,J post,J item,int size,int end,bool removed)
    {
        bool tech=w.Kind=="enqueue_technology";
        string city=tech?"":w.Parameters.P("settlementGuid").Value();
        string name=item.S("DefinitionName");int index=item.I("QueueIndex");
        if(size<0 || end<w.Frame || index<0 || (removed?index>size:index>=size) ||
            !tech && (!ulong.TryParse(city,out ulong id) || id==0) || !MemoryName(name))return;
        string location="";
        if(!tech){
            if(item.P("TargetTileIndex").D() is not decimal tile || tile< -1)return;
            int x=item.I("TargetColumn"),y=item.I("TargetRow"),width=w.After.P("Meta").I("WorldWidth");
            if(tile>=0){
                if(x<0 || y<0 || x>=width || y>=w.After.P("Meta").I("WorldHeight") || (long)y*width+x!=tile)return;
                location=$"@({x},{y})";
            }else if(x!= -1 || y!= -1)return;
        }
        var key=(w.T,w.Seat,post.S("ActionId"));
        if(!queueMemory.TryAdd(key,new(city,end,size,removed,$"[{index}]={name}{location}")))duplicateMemory.Add(key);
    }

    static bool MemoryName(string name)=>name.Length is >0 and <=100 && char.IsAsciiLetter(name[0]) &&
        name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');

    static string EditSummary(MemoryRow[] group,bool science,int f,RequestRow[] remainder)
    {
        if(group.Length is <1 or >8 || group.Length+remainder.Length>8 ||
            group.Any(m=>m.City!=group[0].City || m.EndFrame!=f || m.Size!=group[0].Size ||
                m.Removed!=group[0].Removed || m.Text.IndexOf(']')<=1) ||
            group.Select(m=>m.Text.Split(']')[0]).Distinct().Count()!=group.Length)return "";
        var first=group[0];
        if(first.Removed && (group.Length!=1 || remainder.Length>0) ||
            science && (first.City!="" || remainder.Length>0) || !science && first.City=="")return "";
        string site=science?"":$" cityId={first.City}";
        if(group.Any(x=>x.Move!=null) && (first.Removed || group.Length!=1 || remainder.Length>0))return "";
        string detail=$"{site} {first.Move??(first.Removed?"removed":"queued")}={string.Join(",",group.Select(x=>x.Text))} queueSize={first.Size}";
        if(remainder.Length>0){
            if(!remainder.All(x=>MemoryName(x.Name)) || remainder[0].Site=="")return "";
            var tail=remainder.Select((x,i)=>$"#{group.Length+i+1}={x.Name}"+(x.Site==""?"":"@"+x.Site.TrimStart()));
            detail+=" partial stop=PlacementUnverified notSubmitted="+string.Join(",",tail)+
                ". Recheck placement. Do not repeat confirmed items.";
        }
        return detail.Length<=560?detail:"";
    }
    string FinalEdits(J tool,J[] rows,int frame)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex");bool science=tool.S("ToolName")=="research_queue";
        var cells=new List<MemoryRow>();
        foreach(var order in rows){
            var key=(t,e,order.S("ActionId"));
            if(duplicateMemory.Contains(key) || !queueMemory.TryGetValue(key,out var row))return "";
            cells.Add(row);
        }
        RequestRow[] remainder=[];
        if(!tool.B("Succeeded")){
            if(science || tool.S("ErrorCode")!="PlacementUnverified" || !provenSplits.Contains((t,e,rows[0].S("ActionId"))))return "";
            var intents=ReadRequested(Parse(tool.S("ArgumentsJson")),false);
            remainder=intents.Skip(cells.Count).ToArray();
            if(remainder.Length==0)return "";
        }
        return EditSummary(cells.ToArray(),science,frame,remainder);
    }

    // The same tool name, seat and round can occur in two wake-up phases.
    // Bind the closing receipt to every original action, including earlier
    // items whose individual verification frames precede the final frame.
    bool RememberBoundPrompt(J tool,J[] rows,int end,bool detailed)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),seq=tool.I("ProviderCallSequence");
        var found=new List<Outcome>();
        for(int n=0;n<rows.Length;n++){
            if(!byAction.TryGetValue((t,e,rows[n].S("ActionId")),out var keys) || keys is not [var x] ||
                x.Sequence!=seq || x.Ordinal!=n || x.Action!=rows[n].S("ActionType") || x.Round!=tool.I("Round") ||
                x.Tool!=tool.S("ToolName") || x.Acknowledged!="Match" || x.Returned!="LastBatch" ||
                x.Frame<0 || x.Frame>end || n>0 && x.Frame<=found[^1].Frame || boundCount.Contains(x))return false;
            found.Add(x);
        }
        if(found.Count==0 || found[^1].Frame!=end)return false;
        foreach(var item in found){
            boundCount.Add(item);
            if(detailed)boundDetail.Add(item);
        }
        return true;
    }
}
