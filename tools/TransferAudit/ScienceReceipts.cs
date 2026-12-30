using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Separate from scoring. The panel covers the ordered list. Continuing
    // routes can only report a head change. Neither proves its cause.
    sealed record ScienceObservation(int Turn,int Seat,int Round,int Frame,string Channel,string Status,
        int Items,string? BodySha256,string? SimulationSha256,string? PriorSimulationSha256=null,
        string? Head=null,decimal? Invested=null,decimal? Cost=null,decimal? Previous=null);
    readonly List<ScienceObservation> scienceObservations=[];
    static string SciText(decimal value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    static bool SciName(J row)=>MemoryName(row.S("Definition")) && row.I("Index") is >=0 and <int.MaxValue &&
        row.I("EraIndex") is >=0 and <int.MaxValue;
    static bool ResearchList(J science,int scale,out J[] list,bool allowEmpty=false)
    {
        list=science.List("Rows").ToArray();
        return HasRows(science,"Rows") && (list.Length>0 || allowEmpty) && list.Length<=256 && UniqueKeys(science) &&
            NativeDecimal(science.P("Stock"),scale) is decimal stock && stock>=0 && decimal.Round(stock,3)==stock &&
            NativeDecimal(science.P("Rate"),scale) is decimal rate && decimal.Round(rate,3)==rate &&
            list.Select(x=>x.I("Index")).Distinct().Count()==list.Length &&
            list.Select(x=>x.S("Definition")).Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Length &&
            list.All(row=>SciName(row) && NativeDecimal(row.P("Cost"),scale) is decimal cost && cost>0 &&
                NativeDecimal(row.P("Invested"),scale) is decimal paid && paid>=0 && paid<cost &&
                decimal.Round(cost,3)==cost && decimal.Round(paid,3)==paid);
    }
    static bool ScienceOverview(J args)
    {
        if(args.ValueKind!=JsonValueKind.Object || !UniqueKeys(args) || args.S("tab")!="research")return false;
        return args.EnumerateObject().All(p=>p.Name=="tab" || p.Name=="page" && args.I("page")==1 ||
            p.Name=="targetId" && args.S("targetId") is "overview" or "all");
    }
    // Invoked only after the original provider, assistant echo, tool response,
    // exact body and ReferenceFor(...,"AsOf") gates in CompareDynamicInput.
    void ReadResearchPanel(J tool,J args,string body,J sample)
    {

        var d=tool.P("Delivery");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),f=d.I("InputFrame");
        void Skip(string status)=>scienceObservations.Add(new(t,e,r,f,"research",status,0,null,null));
        if(!ScienceOverview(args)){Skip("OutsideOverview");return;}
        if(tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.I("ProviderCallSequence")<=0 ||
            tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || tool.I("OrderRows")!=0 ||
            tool.I("VerifiedActions")!=0 || !UniqueKeys(tool) || string.IsNullOrWhiteSpace(tool.S("ToolCallId")) ||
            tool.S("ArgumentsJson").Trim()!=args.GetRawText() ||
            t<1 || e<0 || f<0 || r<1 || d.I("ReturnedFrame")!=f || d.I("InputObservation")<=0 ||
            d.I("ReturnedObservation")!=d.I("InputObservation") || Stamp(d,"InputCapturedAtUtc") is not {} at ||
            Stamp(d,"ReturnedCapturedAtUtc")!=at || VerifiedBody(d,body)!=body ||
            PanelAnswer(tool,body,out var core) is not ("AsRecorded" or "Separated")){
            Skip("UnboundRead");return;
        }
        int scale=sample.I("One");
        if(sample.I("DetailSchema")!=3 || sample.S("Game")!=game || sample.S("Load")!=load ||
            sample.I("Turn")!=t || sample.I("Frame")!=f || Stamp(sample,"Utc") is not {} read || read>at ||
            sample.List("Seats").Where(s=>s.I("Seat")==e).ToArray() is not [var own] ||
            own.P("Simulation") is not {ValueKind:JsonValueKind.Object} sim ||
            sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),f) ||
            !ResearchList(sim.P("Science"),scale,out var list,allowEmpty:true)){Skip("NoDirectList");return;}
        var science=sim.P("Science");
        var text=core.Replace("\r\n","\n");
        var lines=text.Split('\n');
        const string mark="- **Active Research Queue**: ";
        int k=Array.FindIndex(lines,x=>x.StartsWith(mark,StringComparison.Ordinal));
        if(lines.Length<7 || text.Contains('\r') || lines[0]!=$"[Panel input T{t} E{e} F{f}]" ||
            text.Split("[Panel ").Length!=3 || text.Contains("[Rechecked.") || text.Contains("[Superseded ") ||
            lines[1]!="[Panel page 1/1]" && !Regex.IsMatch(lines[1],@"\A\[Panel page 1/(?:[2-9]|[1-9][0-9]{1,5}) \| next page=2\]\z") ||
            text.ToUpperInvariant().Split("**ACTIVE RESEARCH QUEUE**").Length!=2 ||
            k<4 || k+2>=lines.Length || lines[k+1]!="" ||
            !lines[k+2].StartsWith("#### Available Technologies (",StringComparison.Ordinal)){
            Skip("PartialOrUnsupported");return;
        }
        string rate=NativeDecimal(science.P("Rate"),scale)!.Value.ToString("+0.0##;-0.0##;+0.0",CultureInfo.InvariantCulture);
        string stock=SciText(NativeDecimal(science.P("Stock"),scale)!.Value);
        string intro="## Technology & Research Tree Panel (`"+rate+"` Sci/turn, Completed=`";
        string end=", Stock=`"+stock+"` | Science department)";
        if(text.Split("## Technology & Research Tree Panel (").Length!=2 ||
            text.Split("#### Available Technologies (").Length!=2 || !lines[2].StartsWith(intro,StringComparison.Ordinal) || !lines[2].EndsWith(end,StringComparison.Ordinal) ||
            lines[2].Length<=intro.Length+end.Length ||
            !Regex.IsMatch(lines[2][intro.Length..^end.Length],@"\A[0-9]+`(?:, Available=`[0-9]+`)?\z",RegexOptions.NonBacktracking)){
            Skip("HeaderUnverified");return;
        }
        string available=lines[2][intro.Length..^end.Length].Split(", Available=").ElementAtOrDefault(1)??"";
        string info=available.Length==0?"":", EngineAvailable="+available;
        if(lines[k+2]!=$"#### Available Technologies (`{rate}` Sci/turn, Stock=`{stock}`{info} | Science department)"){
            Skip("ConflictingHeader");return;
        }
        // Empty is a positive observation about length only. Keep it separate
        // from item-level matches and never synthesize zero investment.
        if(list.Length==0){
            if(lines[k]!=mark+"EMPTY" || text.Contains("[#") || text.Contains("- `[") ||
                text.Contains("Live Research Queue",StringComparison.OrdinalIgnoreCase)){
                Skip("EmptyUnverified");return;
            }
            scienceObservations.Add(new(t,e,r,f,"research","EmptyQueue",0,Digest(body),Digest(sim.GetRawText())));
            return;
        }
        var entries=lines[k][mark.Length..].Split(" -> ");
        if(entries.Length!=list.Length || text.Split("[#").Length!=list.Length+1){Skip("AmbiguousRows");return;}
        for(int i=0;i<list.Length;i++){
            string def=list[i].S("Definition");
            string paid=SciText(NativeDecimal(list[i].P("Invested"),scale)!.Value);
            string cost=SciText(NativeDecimal(list[i].P("Cost"),scale)!.Value);
            // Both title variants are emitted by FormatDefinitionLabel.
            string prefix="[#"+i+"] ";
            var row=entries[i];
            string amount=" (`"+paid+"/"+cost+"` Sci, ";
            int p=row.IndexOf(amount,StringComparison.Ordinal);
            if(!row.StartsWith(prefix,StringComparison.Ordinal) || p<=prefix.Length || row.Split("` Sci").Length!=2 ||
                row.Split("`"+def+"`").Length!=2 ||
                Regex.Count(row,@"[0-9.]+/[0-9.]+",RegexOptions.NonBacktracking)!=1 ||
                !Regex.IsMatch(row[(p+amount.Length)..],@"\A(?:Game ETA [0-9]+t for this item|ETA unavailable)(?:, Unlocks: .+)?\)(?: \| queued parent [a-zA-Z0-9_, ]+)?(?: \| removing also removes linked children [a-zA-Z0-9_, ]+)?(?: \| Technology screen ratios \(before clipping\): invested=[0-9.]+, gain input=[-0-9.]+)?\z",RegexOptions.NonBacktracking)){
                Skip("RowUnverified");return;
            }
            string label=row[prefix.Length..p];
            string suffix=" (`"+def+"`)";
            if(label!="`"+def+"`" && (!label.EndsWith(suffix,StringComparison.Ordinal) || label.Length<=suffix.Length ||
               label[..^suffix.Length].IndexOfAny(['`','[',']','/'])>=0)){Skip("DefinitionUnverified");return;}
        }
        var head=list[0];
        scienceObservations.Add(new(t,e,r,f,"research","Match",list.Length,Digest(body),Digest(sim.GetRawText()),
            null,head.S("Definition"),NativeDecimal(head.P("Invested"),scale),NativeDecimal(head.P("Cost"),scale)));
    }

    // Called only for one successful order after the existing DirectResult checks.
    void ObserveResearchAction(ActionWitness w,J tool,TargetAssessment result,Check[] facts)
    {
        bool route=w.Kind=="further_actions";
        if(!route && w.Kind is not ("move_technology" or "remove_technology_at"))return;
        var q=w.Before.P("Technology");var n=w.After.P("Technology");
        bool sameHead=q.List("Queue").FirstOrDefault().S("DefinitionName")==n.List("Queue").FirstOrDefault().S("DefinitionName");
        if(route && !w.Body.Contains("Own research F") && (!sameHead ||
            !(n.List("Queue").FirstOrDefault().P("InvestedScienceExact").D()>q.List("Queue").FirstOrDefault().P("InvestedScienceExact").D())))return;
        void Skip(string status)=>scienceObservations.Add(new(w.T,w.Seat,w.Round,w.Frame,w.Kind,status,0,null,null));
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int first=a.I("SandboxFrame"),e=w.Seat;
        if(w.Delivery!=null || !UniqueKeys(tool) || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.I("ProviderCallSequence")<=0 || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || tool.S("ToolName")!=(route?"army_upkeep":"research_queue") ||
            string.IsNullOrWhiteSpace(tool.S("ToolCallId")) || tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=e ||
            tool.I("Round")!=w.Round || !tool.B("Succeeded") || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
            !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            a.S("GameId")!=game || a.S("LoadId")!=load || b.S("GameId")!=game || b.S("LoadId")!=load ||
            b.I("SandboxFrame")!=w.Frame || !a.B("IsAlive") || !b.B("IsAlive") ||
            a.P("WorldSeed").Known() || b.P("WorldSeed").Known()){Skip("UnboundReceipt");return;}
        bool Match(string key)=>facts.Count(c=>c.Stage=="FeedbackFacts" && c.Turn==w.T && c.Seat==e &&
            c.Round==w.Round && c.Frame==w.Frame && c.Key==key && c.Status=="Match")==1;
        if(w.Kind=="move_technology" && result.State=="Constrained")
            NoteResearchConstraint(w,tool,result,facts);
        if(result.State!="Match" || result.Evidence!=(route?"OwnRouteContinuationAndMovement":
            w.Kind=="move_technology"?"ExactResearchPosition":"ExactResearchRemoval") ||
            result.Pre==null || result.Post==null || !directByView.TryGetValue(result.Pre,out var l) ||
            !directByView.TryGetValue(result.Post,out var h) || !WitnessPair(l,h,w.T,e,first,w.Frame) ||
            l.NativeSha256!=result.NativeBefore || h.NativeSha256!=result.NativeAfter ||
            !ResearchList(l.Actual.P("Science"),l.Scale,out var prior) ||
            !ResearchList(h.Actual.P("Science"),h.Scale,out var final) ||
            !SameScience(l.Actual.P("Science"),q.List("Queue").ToArray(),q,e,l.Scale) ||
            !SameScience(h.Actual.P("Science"),n.List("Queue").ToArray(),n,e,h.Scale)){
            Skip("NoDirectPair");return;
        }
        var head=final[0];string name=head.S("Definition");
        decimal cost=NativeDecimal(head.P("Cost"),h.Scale)!.Value,now=NativeDecimal(head.P("Invested"),h.Scale)!.Value;
        decimal? was=null;
        if(route){
            decimal old=NativeDecimal(prior[0].P("Invested"),l.Scale)!.Value;
            if(!Match("RoutePositionsDestinationAndStatus") || !sameHead || now<=old || prior.Length!=final.Length ||
                q.P("ResearchStockExact").D()!=n.P("ResearchStockExact").D() || q.I("CompletedCount")!=n.I("CompletedCount") ||
                prior.Where((row,i)=>row.I("Index")!=final[i].I("Index") || row.S("Definition")!=final[i].S("Definition") ||
                   row.I("EraIndex")!=final[i].I("EraIndex") || row.I("Cost")!=final[i].I("Cost") ||
                   i>0 && row.I("Invested")!=final[i].I("Invested")).Any()){Skip("ChangedContext");return;}
            var lines=w.Body.Replace("\r\n","\n").Split('\n');
            var expected=FormattableString.Invariant($"Own research F{first} -> F{w.Frame} | [0] {name} {old:G29}/{cost:G29} -> {now:G29}/{cost:G29} Science (+{now-old:G29}). Cause unknown.");
            if(!w.Body.Contains("Own research F")){Skip("NotItemized");return;}
            bool basic=lines.Length==3 && lines[2]==expected;
            bool annotated=lines.Length==4 && SuccessfulOrder(w.Primary) && w.Primary.S("ActionType")==w.Kind &&
                w.Primary.S("OrderType")==w.Order && !string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) &&
                !tool.At("Delivery.OrderText").Known() && !tool.At("Delivery.PanelAlert").Known() &&
                !tool.At("Delivery.MovementAlert").Known() &&
                BoundInfluenceNotice(lines,expected,w.Primary.S("VerificationMessage"),w.Before,w.After,l,h);
            if((!basic && !annotated) || w.Body.Split("Own research F").Length!=2){
                Skip("UnverifiedProgress");return;
            }
            was=old;
        }else{
            var lines=w.Body.Replace("\r\n","\n").Split('\n');
            int k=lines.Length-final.Length-1;
            // A single changed head can emit exactly one redundant counter.
            // Never take a fact from the counter. Verify the full body and
            // require the original order, all rows and both independent lists.
            const string alert="- **Updated this turn** Research=";
            if(w.Body.Contains("**Updated this turn**",StringComparison.OrdinalIgnoreCase)){
                if(k!=3 || !lines[2].StartsWith("- **Live Research Queue (",StringComparison.Ordinal)){
                    Skip("UnverifiedQueue");return;
                }
                const string success="SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.";
                string intro=$"Confirmed move_technology in frame {w.Frame}. Observations=";
                int stop=lines[1].StartsWith(intro,StringComparison.Ordinal)
                    ?lines[1].IndexOf(". ",intro.Length,StringComparison.Ordinal):-1;
                if(w.Kind!="move_technology" || w.Order!="OrderMoveTechnologyInQueue" ||
                    prior.Length!=final.Length || sameHead || !MemoryName(prior[0].S("Definition")) ||
                    lines[0]!=success || !SuccessfulOrder(w.Primary) || w.Primary.S("ActionType")!=w.Kind ||
                    w.Primary.S("OrderType")!=w.Order || string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) ||
                    w.Primary.S("VerificationMessage")!=lines[1] ||
                    stop<=intro.Length || stop-intro.Length>9 || lines[1][intro.Length]=='0' ||
                    !lines[1][intro.Length..stop].All(char.IsAsciiDigit) ||
                    CheckSelection(w) is not {Label.Length:>0} edit || lines[1][(stop+2)..]!=edit.Label ||
                    lines[^1]!=alert+name || w.Body.Split("**Updated this turn**").Length!=2 ||
                    w.Body.Contains('\0') || lines.Any(s=>s.Contains('\r')) ||
                    tool.At("Delivery.OrderText").Known() || tool.At("Delivery.PanelAlert").Known() ||
                    tool.At("Delivery.MovementAlert").Known()){Skip("UnverifiedQueue");return;}
                k=2;
            }
            if(k<2 || !lines[0].StartsWith("SUCCESS ",StringComparison.Ordinal) ||
                !lines[k].StartsWith("- **Live Research Queue (",StringComparison.Ordinal) ||
                lines.Skip(k+1).Take(final.Length).Any(x=>!x.StartsWith("  - `[",StringComparison.Ordinal) ||
                    Regex.Count(x,@"[0-9.]+/[0-9.]+",RegexOptions.NonBacktracking)!=1) ||
                !Match(w.Kind+".OrderConfirmation") || !Match(w.Kind+".SelectedChange") || !Match(w.Kind+".RemainingSlots") ||
                !PrintedResearch(n,n.List("Queue").ToArray(),w.Body,out _,out _)){Skip("UnverifiedQueue");return;}
        }
        scienceObservations.Add(new(w.T,e,w.Round,w.Frame,w.Kind,"Match",route?1:final.Length,Digest(w.Body),
            h.NativeSha256,l.NativeSha256,name,now,cost,was));
    }
}
