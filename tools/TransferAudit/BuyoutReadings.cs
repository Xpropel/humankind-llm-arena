using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Recreate only facts that can be derived from the destination city. No
    // calls into the production formatter or the recorded order's summary.
    static string? BuyoutJobs(J town)
    {
        var jobs=town.List("Workplaces").ToArray();
        if(town.P("Workplaces").ValueKind==JsonValueKind.Undefined)return "";
        if(jobs.Length!=4 || jobs.Select(j=>j.S("WorkplaceType")).Distinct().Count()!=4 ||
            jobs.Any(j=>j.S("WorkplaceType") is not ("Food" or "Industry" or "Science" or "Money") ||
                j.I("AssignedPopulation")<0 || j.I("AssignedPopulation")>j.I("MaxSlots")) ||
            jobs.Sum(j=>(long)j.I("AssignedPopulation"))!=town.At("UiInputs.AssignedPopulation").D())return null;
        return "Jobs assigned/slots "+string.Join(", ",jobs.Select(j=>
            j.S("WorkplaceType")+" "+j.I("AssignedPopulation")+"/"+j.I("MaxSlots")))+" | ";
    }
    static string? BuyoutHead(CashPurchase payment)=>BuyoutHeadAt(payment.Last,payment.After);
    static string? BuyoutHeadAt(J site,decimal after)
    {
        var line=site.List("ConstructionQueue").ToArray();
        if(!HasRows(site,"ConstructionQueue") || site.I("ObservedConstructionQueueLength")!=line.Length)return null;
        if(line.Length==0)return "Queue empty";
        var q=line[0];string name=q.S("DefinitionName");
        if(q.I("QueueIndex")!=0 || !MemoryName(name) || !PositiveId(q.P("ConstructionId").Value()) ||
            line.Skip(1).Any(r=>r.I("QueueIndex")==0 || q.P("ConstructionId").Value()==r.P("ConstructionId").Value()))return null;
        var ui=q.P("Presentation");
        if(ui.ValueKind!=JsonValueKind.Object || !UniqueKeys(ui) || string.IsNullOrWhiteSpace(ui.S("FailureFlags")) ||
            ui.P("Frozen").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        string head=$"Head [0] {name} Flags={ui.S("FailureFlags")} Frozen={ui.B("Frozen")}";
        foreach(string coin in new[]{"Money","Influence","Population"}){
            if(ui.P(coin+"Allowed").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            if(!ui.B(coin+"Allowed"))continue;
            if(coin=="Population"){
                if(ui.P("PopulationButtonVisible").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                if(!ui.B("PopulationButtonVisible"))continue;
            }
            var quote=coin=="Influence"?ui.P("InfluenceCostExact"):q.P("Buyout"+coin+"Exact");
            if(quote.D() is not decimal price || price<0 ||
                ui.P(coin+"Affordable").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            head+=$" {coin}Price={Number(price)} {coin}Affordable={ui.B(coin+"Affordable")}";
            // The city head always shows a decimal digit. The separate ledger
            // update uses the shortest decimal representation and retains its own check.
            if(coin=="Money")head+=" Treasury="+after.ToString("0.0###########################",System.Globalization.CultureInfo.InvariantCulture);
        }
        return head;
    }

    // The extra asset line first appeared in R15. Older matches had no such
    // line and must not get credit for a delivered asset location.
    static bool? BuyoutDetail(string body,CashPurchase x,int start,int end,string? suffix=null)
    {
        var lines=body.Split('\n');
        var detail=lines.Where(t=>t.Contains("Own cityId=",StringComparison.Ordinal)).ToArray();
        bool asset=body.Contains("District (",StringComparison.Ordinal) || body.Contains("Added infrastructure ",StringComparison.Ordinal);
        bool funds=body.Contains("Treasury ",StringComparison.Ordinal);
        if(detail.Length==0 && !asset && !funds)return null;
        if(detail is not [var row] || lines.Length<2 || lines[1]!=row || end<=start || start<0)return false;
        string text="Added infrastructure "+x.Item;
        if(x.Tile is int tile){
            if(x.Last.List("Districts").Where(r=>r.I("TileIndex")==tile).ToArray() is not [var cell] ||
                cell.I("Column")<0 || cell.I("Row")<0 || cell.S("DefinitionName")!=x.Item)return false;
            text=$"District ({cell.I("Column")},{cell.I("Row")}) now {x.Item}"+suffix;
            if(new[]{"Purchased constructionId=","districtId=","Next constructionId=","produced access ","total access "}
                .Any(key=>body.Split(key).Length!=text.Split(key).Length))return false;
        }
        return row==$"Own cityId={x.City} F{start} -> F{end} | {text} | Treasury {Number(x.Before)} -> {Number(x.After)} Money. Other changes may be included." &&
            body.Split("Treasury ").Length==2 && body.Split("Added infrastructure ").Length+body.Split("District (").Length==3;
    }
}
