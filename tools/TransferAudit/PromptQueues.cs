using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Optional additional assertion. Legacy queue lines do not acquire a new delivery claim.
    static bool? ParticipationContextShown(J row,string line,int scale,int? frame=null)
    {
        const string start=" [Empire-wide progress. Count once per project. ";
        if(!line.Contains("Empire-wide progress.",StringComparison.Ordinal) &&
            !line.Contains("City UI invested/cost ",StringComparison.Ordinal) &&
            !line.Contains("City UI unavailable.",StringComparison.Ordinal))return null;
        // No paired claim. The queue amounts are still audited independently below.
        const string unverified=" [Shared project link unverified. City UI unavailable.]";
        if(row.S("Category")=="EmpireWideConstructionParticipation" && UniqueKeys(row) &&
            line.EndsWith(unverified,StringComparison.Ordinal) &&
            line.Split("City UI ",StringSplitOptions.None).Length==2 &&
            !line.Contains("Empire-wide progress.",StringComparison.Ordinal))return null;
        if(row.S("Category")!="EmpireWideConstructionParticipation" || !UniqueKeys(row) ||
            line.Split(start,StringSplitOptions.None).Length!=2 ||
            line.Split("City UI ",StringSplitOptions.None).Length!=2)return false;
        string Parent(string key)=>row.P(key).D() is decimal d && d>=0?Number(d):"?";
        string name=row.S("DefinitionName");
        string value="| `"+Parent("InvestedProductionExact")+"/"+Parent("ProductionCostExact")+"` Ind |";
        if(row.I("QueueIndex")<0 || !line.StartsWith($"  - `[{row.I("QueueIndex")}]` ",StringComparison.Ordinal) ||
            name=="" || line.Split("(`"+name+"`)",StringSplitOptions.None).Length!=2 ||
            line.Split(value,StringSplitOptions.None).Length!=2 ||
            Regex.Matches(line,@"\| `[0-9.?]+/[0-9.?]+` Ind \|",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)).Count!=1)return false;
        var ui=row.P("Presentation");
        if(frame.HasValue && ui.I("ConstructionQueueFrame")<int.MaxValue &&
            ui.I("ConstructionQueueFrame")>(long)frame.Value+1)
            return line.EndsWith(start+"City UI unavailable.]",StringComparison.Ordinal) ? null : false;
        string Local(string key){
            if(scale<=0 || ui.I("ConstructionQueueFrame") is <0 or int.MaxValue || ui.P(key).D() is not decimal x ||
                x<0 || x>(int.MaxValue-1m)/scale || x*scale!=decimal.Truncate(x*scale))return "?";
            return Number(x);
        }
        string invested=Local("ProductionInvestedExact"),cost=Local("ProductionCostExact");
        string local=invested=="?" && cost=="?"?"City UI unavailable.":$"City UI invested/cost {invested}/{cost} Ind.";
        return line.EndsWith(start+local+"]",StringComparison.Ordinal);
    }

    void ComparePromptQueues(J v,string[] lines,int t,int e,int frame)
    {
        // Bound to the state block of the first actual request, before the
        // free-form memory notebook. An omitted line never counts as a match.
        var gameLines=lines.TakeWhile(x=>!x.StartsWith("<!-- LAYER 4",StringComparison.Ordinal) &&
            !x.StartsWith("## [L4]",StringComparison.Ordinal)).ToArray();
        void Report(string key,string x,string y,string? other=null)=>CheckValue("QueueToPrompt",t,e,1,frame,key,x,y,other);
        void Row(J q,string line,bool tech,string label)
        {
            string suffix=tech?"Sci":"Ind";
            Report(label+"Index",q.P("QueueIndex").Value(),Match(line,@"^  - `\[(\d+)\]` "));
            Report(label+"Definition",q.S("DefinitionName"),Match(line,@"\(`([A-Za-z0-9_\-]+)`\)"));
            if(tech){
                Report(label+"Era",q.P("EraIndex").Value(),Match(line,@"\(Era (\d+)\) \|"));
                if(q.P("ExactTurnsRemaining").D() is >=0)
                    Report(label+"Duration",q.P("ExactTurnsRemaining").Value(),Match(line,@"Game ETA (\d+)t for this item"));
            }else{
                string xy=Match(line,@"\(`[A-Za-z0-9_\-]+`\) @ \((\d+,\d+)\)");
                if(q.I("TargetTileIndex")>=0)Report(label+"Target",q.I("TargetColumn")+","+q.I("TargetRow"),xy);
                else Report(label+"NoCoordinates","1",xy==""?"1":"0");
            }
            if(!tech && ParticipationContextShown(q,line,v.P("Economy").I("FixedPointScale"),frame) is bool ok)
                CheckValue("ProjectScopeToPrompt",t,e,1,frame,label+"LocalAndEmpire","bound",ok?"bound":"different");
            for(int i=0;i<2;i++){
                string key=tech?(i==0?"InvestedScienceExact":"CostExact"):(i==0?"InvestedProductionExact":"ProductionCostExact");
                var amount=q.P(key).D();
                string raw=Match(line,@"\| `([+\-.\d]+)/([+\-.\d]+)` "+suffix+@" \|",i+1);
                var reported=DecimalOf(raw);
                Report(label+key,amount.HasValue?Number(amount.Value):"",reported.HasValue?Number(reported.Value):"",
                    amount==null && !reported.HasValue?"Unknown":null);
            }
        }
        string[] Display(int index)=>gameLines.Skip(index+1).TakeWhile(l=>l.StartsWith("  - `[",StringComparison.Ordinal)).ToArray();
        int[] Where(Func<string,bool> test)=>gameLines.Select((line,i)=>(line,i)).Where(x=>test(x.line)).Select(x=>x.i).ToArray();
        var headers=Where(l=>l.StartsWith("- **Active Research Queue",StringComparison.Ordinal));
        var science=v.P("Technology");
        var queue=science.List("Queue").ToArray();
        if(v.At("EraAndCulture.CurrentEraIndex").D()==0){
            var header=FirstLine(gameLines,"- **Neolithic Era**:");
            Report("Research.Era0","1",header.Contains("Technology tree unlocks upon advancing to Era 1") && headers.Length==0?"1":"0");
            var amount=science.P("ResearchStockExact").D()??science.P("CurrentResearchStock").D();
            string shown=Match(header,@"Accumulated Science Stock=`([+\-\d.?]+)`");
            Report("Research.Stock",amount.HasValue?Number(amount.Value):"",DecimalOf(shown) is decimal d?Number(d):"",
                amount==null&&shown=="?"?"Unknown":null);
        }
        else if(headers.Length!=1)Report("Research.Block","1",headers.Length.ToString(),headers.Length==0?"NotDisplayed":null);
        else if(science.B("QueueObserved") && science.I("QueueViewerEmpireIndex")==e){
            string line=gameLines[headers[0]];
            var shown=Display(headers[0]);
            Report("Research.Count",queue.Length.ToString(),shown.Length.ToString());
            if(science.S("QueueSource")=="Simulation.TechnologyQueue")
                Report("Research.Source","1",line.Contains("| Science department",StringComparison.Ordinal)?"1":"0");
            string amount=Match(line,@"Queue \(`([+\-\d.]+)` Sci/t");
            var rate=science.P("ResearchNetExact").D();
            if(rate!=null)Report("Research.Rate",Number(rate.Value),DecimalOf(amount) is decimal parsed?Number(parsed):"");
            for(int i=0;i<queue.Length && i<shown.Length;i++)Row(queue[i],shown[i],true,"Research."+i+".");
        }else Report("Research.Queue","known","","Unknown");
        foreach(var site in v.List("Settlements")){
            var cityRows=site.List("ConstructionQueue").ToArray();
            if(cityRows.Length==0)continue;
            string id=site.P("SettlementGuid").Value();string prefix="Build"+id+".";
            var start=Where(l=>l.StartsWith("### ",StringComparison.Ordinal)&&l.Contains("(`cityId=\""+id+"\"` @ `(",StringComparison.Ordinal));
            if(start.Length!=1){Report(prefix+"Header","1",start.Length.ToString(),start.Length==0?"NotDisplayed":null);continue;}
            int stop=Array.FindIndex(gameLines,start[0]+1,l=>l.StartsWith("## ",StringComparison.Ordinal) ||
                l.StartsWith("### ",StringComparison.Ordinal) && l.Contains("(`cityId=\"",StringComparison.Ordinal));
            var titles=Where(l=>l.StartsWith("- **Active Construction Queue (",StringComparison.Ordinal))
                .Where(n=>n>start[0] && (stop<0 || n<stop)).ToArray();
            if(titles.Length!=1){Report(prefix+"Queue","1",titles.Length.ToString(),titles.Length==0?"NotDisplayed":null);continue;}
            var visible=Display(titles[0]);
            Report(prefix+"Count",cityRows.Length.ToString(),Match(gameLines[titles[0]],@"Queue \((\d+) item"));
            int next=titles[0]+visible.Length+1;
            bool partial=next<gameLines.Length && gameLines[next].StartsWith("  - *…+",StringComparison.Ordinal);
            int skipped=partial&&int.TryParse(Match(gameLines[next],@"…\+(\d+) more queued row"),out int n)?n:0;
            Report(prefix+"Accounting",cityRows.Length.ToString(),(visible.Length+skipped).ToString());
            if(partial)Report(prefix+"HiddenRows","0",skipped.ToString(),"Omitted");
            for(int i=0;i<cityRows.Length&&i<visible.Length;i++)Row(cityRows[i],visible[i],false,prefix+i+".");
        }
    }
}