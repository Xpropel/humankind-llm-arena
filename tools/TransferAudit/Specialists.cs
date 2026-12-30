using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string? DisplayPrecision(decimal? source,decimal? shown)
    {
        if(!source.HasValue || !shown.HasValue || source.Value==shown.Value)return null;
        return Math.Round(source.Value,1,MidpointRounding.AwayFromZero)==shown.Value?"RoundedToTenth":null;
    }
    static bool TransferCount(J a,J b,string from,string to,int amount)
    {
        if(a.S("Status")!="City" || b.S("Status")!="City" || a.P("SettlementGuid").D()<=0 ||
            a.P("SettlementGuid").D()==null || a.P("SettlementGuid").D()!=b.P("SettlementGuid").D() ||
            amount<1 || from==to || a.At("LiveMeasures.ExactYields.Population").D() is not decimal pop || pop<0 ||
            b.At("LiveMeasures.ExactYields.Population").D()!=pop)return false;
        var prior=a.List("Workplaces").ToArray();var now=b.List("Workplaces").ToArray();
        bool Good(J[] slots,J town){
            var labels=slots.Select(x=>x.S("WorkplaceType")).ToArray();
            if(labels.Distinct().Count()!=labels.Length || !labels.Contains(from) || !labels.Contains(to))return false;
            decimal sum=0;
            foreach(var row in slots){
                if(row.S("WorkplaceType") is not ("Food" or "Industry" or "Science" or "Money") ||
                    row.P("AssignedPopulation").D() is not decimal n || n is <0 or >int.MaxValue || n!=decimal.Truncate(n) ||
                    row.P("MaxSlots").D() is not decimal max || max<n || max>int.MaxValue)return false;
                sum+=n;
            }
            return sum<=pop && town.At("UiInputs.AssignedPopulation").D()==sum &&
                town.At("LiveMeasures.UnemployedPopulation").D()==pop-sum;
        }
        if(!Good(prior,a) || !Good(now,b) || prior.Length!=now.Length)return false;
        foreach(var before in prior){
            string job=before.S("WorkplaceType");
            var next=now.SingleOrDefault(x=>x.S("WorkplaceType")==job);
            decimal change=job==from?-amount:job==to?amount:0;
            if(next.P("AssignedPopulation").D()-before.P("AssignedPopulation").D()!=change ||
                next.P("MaxSlots").D()!=before.P("MaxSlots").D())return false;
        }
        return true;
    }

    void CheckWorkers(ActionWitness w,J ticket,J tool)
    {
        var(t,e,phase,r,frame,kind,order,p,a,b,f,body,delivery)=w;
        void Fact(string key,bool ok)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,"yes",ok?"yes":"no");
        void Reply(string key,bool ok)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,"yes",ok?"yes":"no",delivery);
        string id=p.S("settlementGuid"),from=p.S("workplace"),to=p.S("toWorkplace");
        int requested=a.I("delta");
        bool intent=PositiveId(id) && a.P("cityId").Value()==id && requested>0 && p.S("delta")==requested.ToString() &&
            a.S("job").Equals(from,StringComparison.OrdinalIgnoreCase) && a.S("toJob").Equals(to,StringComparison.OrdinalIgnoreCase) &&
            p.EnumerateObject().Count()==4 && a.EnumerateObject().Count()==4;
        Fact("Intent",intent);
        J City(J v){
            var rows=v.List("Settlements").Where(city=>city.P("SettlementGuid").Value()==id).Take(2).ToArray();
            return rows.Length==1?rows[0]:default;
        }
        var before=City(b);var after=City(f);
        bool ok=TransferCount(before,after,from,to,requested);
        Fact("Conservation",ok);
        if(!ok || !intent)return;
        if(HasWorkplaceWeight(before) || HasWorkplaceWeight(after)){
            var status=AssignmentAt(after,false);
            Fact("PolicyWeights",status!=null && status.SameAs(AssignmentAt(before,false)));
            Reply("AssignmentCue",status!=null && AssignmentCue(body,after,status));
        }
        if(tool.At("Delivery.OrderText").ValueKind!=System.Text.Json.JsonValueKind.Undefined){
            string? exact=BoundOrderBody(w,tool);
            Reply("FramedOrder",exact!=null);
            body=exact??"";
        }
        Reply("OrderMessage",ticket.S("VerificationMessage").Length>0 && body.StartsWith("SUCCESS: "+ticket.S("VerificationMessage"),StringComparison.Ordinal));
        Reply("Totals",body.Contains("(`cityId="+id+"`, Assigned=`"+after.At("UiInputs.AssignedPopulation").Value()+"/"+
            after.At("LiveMeasures.ExactYields.Population").Value()+"`, Idle=`"+after.At("LiveMeasures.UnemployedPopulation").Value()+"`)"));
        string changes=Match(body,@"Changes=\[([^\]]+)\]");
        string rowsText=Match(body,@"Workplaces=\[([^\]]+)\]");
        foreach(var row in after.List("Workplaces")){
            string label=row.S("WorkplaceType");
            string old=before.List("Workplaces").Single(x=>x.S("WorkplaceType")==label).P("AssignedPopulation").Value();
            string value=row.P("AssignedPopulation").Value();
            Reply("Job."+label,rowsText.Split(", ").Count(x=>x==label+" `"+value+"/"+row.P("MaxSlots").Value()+"`")==1);
            if(value!=old)Reply("Change."+label,changes.Split(", ").Count(x=>x==label+": `"+old+"->"+value+"`")==1);
        }
        string cityPart=Match(body,@"City Yields: ([^|]+)\| Empire Totals:");
        foreach(var label in new[]{"EngineNetFoodGrowth","Industry","Money","Science"}){
            string path=label=="EngineNetFoodGrowth"?"GrowthNet":"LiveMeasures.ExactYields."+label;
            var match=Regex.Matches(cityPart,Regex.Escape(label)+@"=`([+\-\d.]+)->([+\-\d.]+)/t`",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
            Reply("Yield."+label,match.Count==1 && before.At(path).D().HasValue && after.At(path).D().HasValue &&
                DecimalOf(match[0].Groups[1].Value)==before.At(path).D() && DecimalOf(match[0].Groups[2].Value)==after.At(path).D());
        }
        string empire=Match(body,@"Empire Totals: ([^\r\n]+)");
        foreach(var (label,path) in new[]{("Science","ResearchNetExact"),("MoneyNet","MoneyNetExact")}){
            var source=f.P("Economy").P(path).D();
            var shown=DecimalOf(Match(empire,Regex.Escape(label)+@"=`([+\-\d.]+)/t`"));
            CheckValue("FeedbackFacts",t,e,r,frame,kind+".Empire."+label,source.HasValue?Number(source.Value):"",
                shown.HasValue?Number(shown.Value):"",delivery??DisplayPrecision(source,shown));
        }
    }
}
