using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Backward compatible with unmarked legacy receipts. A visible identity
    // legend requires complete labels on repeated definitions and none elsewhere.
    static bool PrintedRowIdentities(string text,J[]? queue,bool science,int width,int height)
    {
        const string key="RowId=";
        const string legend="Repeated names carry read-only RowId values.";
        bool tagged=text.Contains(key,StringComparison.Ordinal);
        bool explained=text.Contains(legend,StringComparison.Ordinal);
        // Integrity by slot does not imply display order. Both renderers emit increasing [n].
        var rows=text.Split('\n').Where(s=>s.TrimStart().StartsWith("- `[",StringComparison.Ordinal)).ToArray();
        if(queue==null || rows.Length!=queue.Length)return false;
        for(int i=0;i<rows.Length;i++)
            if(queue[i].I("QueueIndex")!=i ||
                !rows[i].TrimStart().StartsWith("- `["+i+"]` ",StringComparison.Ordinal))return false;
        if(!tagged && !explained)return true;
        if(science || !tagged || !explained || queue.Length<2 ||
            text.Split(legend).Length!=2 || !text.Contains("0-based [n] positions for index or from/to"))return false;
        var ids=queue.Select(x=>x.P("ConstructionId").Value()).ToArray();
        if(!UniquePositive(ids))return false;
        var duplicate=queue.GroupBy(x=>x.S("DefinitionName"),StringComparer.Ordinal)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        if(duplicate.Count==0 || duplicate.Contains(""))return false;
        int n=0;
        foreach(var row in queue){
            var line=rows[row.I("QueueIndex")];
            if(!duplicate.Contains(row.S("DefinitionName"))){
                if(line.Contains(key))return false;
                continue;
            }
            if(!PrintedFinalRow(text,row,false,width,height) || line.Split(key).Length!=2 ||
                !line.TrimEnd().EndsWith(" | "+key+ids[row.I("QueueIndex")],StringComparison.Ordinal))return false;
            n++;
        }
        return text.Split(key).Length==n+1;
    }

    // Confirmation lines precede the final list. An item can be confirmed
    // and nevertheless disappear, move to another slot, or be misprinted.
    // Attribute each accepted edit to its row in the final delivered list.
    static bool PrintedFinalRow(string text,J item,bool research,int width,int height)
    {
        int slot=item.I("QueueIndex");
        if(slot<0 || item.S("DefinitionName")=="" || width<=0 || height<=0)return false;
        var rows=text.Split('\n').Where(l=>l.TrimStart().StartsWith("- `["+slot+"]` ",StringComparison.Ordinal)).Take(2).ToArray();
        if(rows is not [var line])return false;
        MatchCollection Hits(string rule)=>Regex.Matches(line,rule,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        var names=Hits(@"\(`([^`]+)`\)");
        if(names.Count!=1 || names[0].Groups[1].Value!=item.S("DefinitionName"))return false;
        var coords=Hits(@" @ \((\d+),(\d+)\)");
        if(!research && item.I("TargetTileIndex")>=0){
            int x=item.I("TargetColumn"),y=item.I("TargetRow");
            if(x<0 || y<0 || x>=width || y>=height || (long)y*width+x!=item.I("TargetTileIndex") ||
                coords.Count!=1 || coords[0].Groups[1].Value!=x.ToString() || coords[0].Groups[2].Value!=y.ToString())return false;
        }else if(coords.Count!=0 || !research && item.P("TargetTileIndex").D()!=-1)return false;
        var amounts=Hits(@"`([+\-\d.]+)/([+\-\d.]+)` "+(research?"Sci":"Ind")+@"\b");
        if(amounts.Count!=1)return false;
        var invested=item.P(research?"InvestedScienceExact":"InvestedProductionExact").D();
        var cost=item.P(research?"CostExact":"ProductionCostExact").D();
        return (research || SharedUiIsBound(line,item)) && invested.HasValue && cost.HasValue && DecimalOf(amounts[0].Groups[1].Value)==invested &&
            DecimalOf(amounts[0].Groups[2].Value)==cost;
    }

    J ConfirmedTail(J post,int count,string batch)
    {
        int turn=post.I("Turn"),seat=post.I("Seat"),index=post.I("ItemIndex");
        if(turn<=0 || seat<0 || batch=="" || index<=0 || index>count || count>post.I("BatchTotal"))return default;
        var accepted=views.Where(x=>x.I("Turn")==turn && x.I("Seat")==seat &&
            x.S("Stage")=="post_accept" && x.S("BatchId")==batch).OrderBy(x=>x.I("Seq")).ToArray();
        if(accepted.Length!=count || accepted[index-1].I("Seq")!=post.I("Seq") ||
            accepted.Select(x=>x.S("ActionId")).Distinct().Count()!=count || accepted[0].S("ActionId")!=batch)return default;
        for(int n=0;n<count;n++){
            var row=accepted[n];
            if(row.S("ToolName")!=post.S("ToolName") || row.S("NativeOrder")!=post.S("NativeOrder") ||
                row.S("ActionType")!=post.S("ActionType") || row.I("BatchTotal")!=post.I("BatchTotal") ||
                row.I("ItemIndex")!=n+1 || row.S("Disposition")!="confirmed" || row.S("ActionId")=="" ||
                row.I("Seq")<=0 || n>0 && (row.I("Seq")<=accepted[n-1].I("Seq") ||
                    row.I("SandboxFrame")<=accepted[n-1].I("SandboxFrame")))return default;
        }
        return accepted[^1];
    }
    static bool SameQueueItem(J initial,J final,bool science)=>initial.S("DefinitionName")!="" &&
        initial.S("DefinitionName")==final.S("DefinitionName") && (science ||
        PositiveId(initial.P("ConstructionId").Value()) && initial.P("ConstructionId").Value()==final.P("ConstructionId").Value() &&
        initial.P("TargetTileIndex").D()!=null && initial.P("TargetTileIndex").D()==final.P("TargetTileIndex").D());
}
