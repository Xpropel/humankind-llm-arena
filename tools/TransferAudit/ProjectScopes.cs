using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    sealed record ProjectObservation(int Turn,int Seat,int Frame,string Digest,string City,int Slot,string Definition,
        string Clock,string Field,ProjectAmount Value);
    readonly List<ProjectObservation> projectObservations=[];
    static string AmountScope(ProjectAmount item)
    {
        if(!item.Compared)return item.Status;
        if(item.Status!="ProjectTotalMatches" || item.Simulation.Length==0 ||
            item.Simulation!=item.Shown || item.Simulation!=item.PlayerProject)return "ProjectTotalMismatch";
        if(item.Local.Length==0)return "ProjectOnlyNoLocalReading";
        if(item.Projection!="" && item.Projection!=item.Local)return "LocalProjectionMismatch";
        if(item.Ui!="" && item.Ui!=item.Local)return "LocalUiMismatch";
        if(item.Ui=="" || item.Projection=="")return "ProjectOnlyPartialLocalReading";
        return item.Ui==item.Shown?"BothLevelsSameAmount":"DistinctLevelsVerified";
    }
    static string ScopePrompt(string[] lines,string project,int seat,string field,string amount,J view=default)
    {
        if(!Regex.IsMatch(project,@"\A[A-Za-z0-9_-]{1,200}\z",RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)) || field is not ("Invested" or "Cost") || seat<0 || amount=="")return "Unbound";
        string key="(`"+project+"`)";
        var candidates=lines.TakeWhile(x=>!x.StartsWith("<!-- LAYER 4",StringComparison.Ordinal) &&
            !x.StartsWith("## [L4]",StringComparison.Ordinal))
            .Where(l=>l.Contains(key,StringComparison.Ordinal) && l.Contains($"(Owner=E{seat}, `",StringComparison.Ordinal) &&
                l.Contains("Progress=`",StringComparison.Ordinal)).ToArray();
        if(candidates.Length!=1)return candidates.Length>1?"Ambiguous":"NotDisplayed";
        if(candidates[0].StartsWith(SharedLine,StringComparison.Ordinal) &&
            view.P("WondersAndProjects").List("EmpireWideConstructions").Count(x=>x.S("Status")!="Finished")>1)
            return PublicSiteBesideOwn(view,lines,candidates[0],project,seat,field,amount);
        var parts=Regex.Matches(candidates[0],@"`([0-9]+(?:\.[0-9]+)?)/([0-9]+(?:\.[0-9]+)?)` Ind(?:,|\b)",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(parts.Count!=1 || candidates[0].Split(key,StringSplitOptions.None).Length!=2 ||
            candidates[0].Split("(Owner=E",StringSplitOptions.None).Length!=2)return "Ambiguous";
        return DecimalOf(parts[0].Groups[field=="Invested"?1:2].Value) is decimal d && Number(d)==amount?"Match":"Mismatch";
    }
    void CompareProjectOpening(string[] lines,int turn,int seat,int frame,string viewDigest,J call,J view)
    {
        var liveRows=projectObservations.Where(r=>r.Turn==turn && r.Seat==seat && r.Frame==frame &&
            r.Digest.Same(viewDigest) && r.Clock=="AsOf" && r.Value.Compared).ToArray();
        foreach(var entry in liveRows)
        {
            var fact=entry.Value;
            bool Queue(string field,string value)=>checks.Count(c=>c.Stage=="QueueToPrompt" && c.Turn==turn &&
                c.Seat==seat && c.Round==1 && c.Frame==frame && c.Key==$"Build{entry.City}.{entry.Slot}."+field &&
                c.Expected==value && c.Seen==value && c.Status=="Match")==1;
            bool scoped=Queue("Index",entry.Slot.ToString()) && Queue("Definition",entry.Definition);
            bool queue=scoped && Queue(entry.Field=="Cost"?"ProductionCostExact":"InvestedProductionExact",fact.Simulation);
            string panel=ScopePrompt(lines,fact.Parent,seat,entry.Field,fact.Simulation,view);
            bool valid=queue && panel=="Match" && fact.Status=="ProjectTotalMatches";
            string tag=entry.City+"."+entry.Slot+"."+entry.Field;
            string status=!scoped?"NoBoundCityLine":!queue?"Mismatch":panel=="Match"&&!valid?"Mismatch":panel;
            CheckValue("ProjectToModel",turn,seat,1,frame,tag,"confirmed",valid?"confirmed":"",status);
            scopeDelivery.Add(new{Turn=turn,Seat=seat,Frame=frame,Call=call.I("CallSequence"),RequestSha256=call.S("RequestSha256"),
                ViewSha256=entry.Digest,entry.City,entry.Slot,entry.Definition,entry.Field,Project=fact.Parent,
                Ledger=AmountScope(fact),NativeTotal=fact.Simulation,NativeLocal=fact.Local,CityProjection=fact.Projection,
                Presentation=fact.Ui,OpeningQueue=queue,OpeningProject=panel,Confirmed=valid,Status=status});
        }
        NoteInvestmentInput(view,call,turn,seat,frame,viewDigest);
    }
    readonly List<object> scopeDelivery=[];
    object ScopeSummary()
    {
        var groups=projectObservations.Select(x=>new{x.Turn,x.Seat,x.Frame,x.City,x.Slot,x.Field,x.Digest,
            Assessment=AmountScope(x.Value),x.Value.Sources,x.Clock,CityProjection=x.Value.Projection,CityUi=x.Value.Ui,
            CitySimulation=x.Value.Local,ProjectSimulation=x.Value.Simulation,ProjectView=x.Value.PlayerProject,
            DisplayedQueue=x.Value.Shown}).ToArray();
        return new{Scope="Same seat, clock, construction ID, contributor set and project. Local and empire readings remain separate. The raw comparison ledger is unchanged. Opening delivery requires both lines before private notes.",
            Counts=groups.GroupBy(x=>x.Assessment).ToDictionary(x=>x.Key,x=>x.Count()),Observations=groups,Delivered=scopeDelivery};
    }
}
