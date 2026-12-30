using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Compare the eventual, delivered queue only at the last confirmed edit.
    // Intermediate snapshots remain action evidence and never stand in for
    // what was sent in the following model request.
    sealed record SentResearch(int Turn,int Seat,int Round,int Frame,int Accepted,int Rows,string Source,string Status,
        string PlayerViewSha256,string BodySha256,string? SimulationSha256,int? AiCount,decimal? AiInvestment,
        int? DirectCount,decimal? DirectInvestment,decimal? Income,int? DisplayedCount,decimal? DisplayedInvestment);
    readonly List<SentResearch> scienceReceipts=[];

    static bool PrintedResearch(J source,J[] rows,string body,out int? count,out decimal? investment)
    {
        count=null;investment=null;
        if(rows.Length==0 || !source.B("QueueObserved") || source.S("QueueSource")!="Simulation.TechnologyQueue" ||
            source.P("ResearchNetExact").D() is not decimal rate || source.P("Queue").ValueKind!=JsonValueKind.Array ||
            rows.Length!=source.List("Queue").Count())return false;
        var lines=body.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        var titles=lines.Where(s=>s.StartsWith("- **Live Research Queue",StringComparison.Ordinal)).ToArray();
        if(titles.Length!=1)return false;
        var m=Regex.Match(titles[0],@"^- \*\*Live Research Queue \((\d+) tech\(s\), `([+\-\d.]+)` Sci/turn \| Science department\)\*\*:$",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!m.Success || !int.TryParse(m.Groups[1].Value,out var observed))return false;
        count=observed;
        if(observed!=rows.Length || DecimalOf(m.Groups[2].Value)!=rate)return false;
        var entries=lines.Where(l=>l.TrimStart().StartsWith("- `[",StringComparison.Ordinal)).ToArray();
        if(entries.Length!=rows.Length)return false;
        for(int i=0;i<rows.Length;i++){
            string prefix=$"- `[{i}]` ";
            if(rows[i].I("QueueIndex")!=i || !entries[i].TrimStart().StartsWith(prefix,StringComparison.Ordinal) ||
                !PrintedFinalRow(entries[i],rows[i],true,1,1))return false;
        }
        investment=DecimalOf(Match(entries[0],@"`([+\-\d.]+)/[+\-\d.]+` Sci"));
        return investment.HasValue;
    }

    static bool SameScience(J history,J[] shown,J source,int seat,int scale)
    {
        if(!HasRows(history,"Rows") || !source.B("QueueObserved") || source.I("QueueViewerEmpireIndex")!=seat ||
            source.S("QueueSource")!="Simulation.TechnologyQueue" ||
            NativeDecimal(history.P("Rate"),scale) is not decimal rate || rate!=source.P("ResearchNetExact").D() ||
            NativeDecimal(history.P("Stock"),scale) is not decimal stock || stock<0 || stock!=source.P("ResearchStockExact").D())return false;
        var truth=history.List("Rows").ToArray();
        if(shown.Length==0 || shown.Length!=truth.Length || truth.Any(e=>e.I("Index")<0) ||
            truth.Select(r=>r.I("Index")).Distinct().Count()!=truth.Length ||
            truth.Select(r=>r.S("Definition")).Distinct().Count()!=truth.Length)return false;
        for(int i=0;i<truth.Length;i++){
            if(shown[i].I("QueueIndex")!=i || truth[i].S("Definition")=="" ||
                truth[i].S("Definition")!=shown[i].S("DefinitionName") ||
                NativeDecimal(truth[i].P("Cost"),scale) is not decimal cost || cost<0 || cost!=shown[i].P("CostExact").D() ||
                NativeDecimal(truth[i].P("Invested"),scale) is not decimal paid || paid<0 ||
                paid!=shown[i].P("InvestedScienceExact").D())return false;
        }
        return true;
    }

    void ResearchToPlayer(ActionWitness w,J post,J[] rows,int accepted)
    {
        var seen=w.After.P("Technology");
        string hash=post.S("Sha256");
        int? printedCount=null;decimal? printedInvestment=null;
        bool printed=w.Delivery==null && PrintedResearch(seen,rows,w.Body,out printedCount,out printedInvestment);
        var source=directByView.GetValueOrDefault(hash);
        bool scoped=source!=null && source.Turn==w.T && source.Viewer==w.Seat && source.Frame==w.Frame &&
            source.Actual.I("Seat")==w.Seat && PublishedAt(source.Actual.I("Frame"),w.Frame);
        J simulation=scoped?source!.Actual.P("Science"):default;
        string status=w.Delivery??(!scoped || !HasRows(simulation,"Rows")?"NoDirectSample":
            seen.S("QueueSource")!="Simulation.TechnologyQueue"?"OtherSource":
            !printed || !SameScience(simulation,rows,seen,w.Seat,source!.Scale)?"Mismatch":"Match");
        int? count=null,actual=null;
        decimal? projected=null,invested=null,rate=null;
        if(scoped){
            var snapshot=projectionByView.GetValueOrDefault(hash);
            if(HasRows(snapshot,"Research")){
                var list=snapshot.List("Research").ToArray();count=list.Length;
                if(list.Length>0 && list[0].S("Definition")==rows[0].S("DefinitionName"))
                    projected=NativeDecimal(list[0].P("Invested"),source!.Scale);
            }
            if(HasRows(simulation,"Rows")){
                var list=simulation.List("Rows").ToArray();actual=list.Length;
                rate=NativeDecimal(simulation.P("Rate"),source!.Scale);
                if(list.Length>0 && list[0].S("Definition")==rows[0].S("DefinitionName"))
                    invested=NativeDecimal(list[0].P("Invested"),source!.Scale);
            }
        }
        scienceReceipts.Add(new(w.T,w.Seat,w.Round,w.Frame,accepted,rows.Length,Safe(seen.S("QueueSource")),status,
            hash,w.Delivery==null?Digest(w.Body):"",source?.NativeSha256,count,projected,actual,invested,rate,printedCount,printedInvestment));
        CheckValue("ResearchToPlayer",w.T,w.Seat,w.Round,w.Frame,"FinalQueue","bound",status=="Match"?"bound":"",status);
    }
    readonly Dictionary<string,J> projectionByView=new(StringComparer.OrdinalIgnoreCase);
}
