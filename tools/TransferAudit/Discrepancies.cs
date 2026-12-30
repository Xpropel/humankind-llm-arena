using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    // Preserve every mismatch. Independent evidence only identifies which
    // reading the same-viewer simulation agrees with, at the selected revision.
    private sealed record Discrepancy(int Turn,int Seat,int Frame,string Stage,string Field,string PlayerViewSha256,
        string Clock,int Revision,string Result,string Projection,string Shown,string Simulation)
    {
        public QueueReading? QueueReading {get;init;}
        public TechnologyComparison? SameTechnology {get;init;}
        public QueueCountProof? SameScienceQueue {get;init;}
        public LaterProjection? SubsequentFaith {get;init;}
        public ScienceTrail? SubsequentScience {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public RosterClock? RosterVersions {get;init;}
    }
    readonly List<Discrepancy> discrepancies=[];
    static (string Status,string Projection,string View,string Simulation) ResolveFact(J raw,J v,int seat,int frame,
        int scale,string key,string basis)
    {
        var sim=raw.P("Simulation");var meta=v.P("Meta");
        (string,string,string,string) Unknown(string reason)=>(reason,"","","");
        if(basis!="AsOf" || scale<=0 || seat<0 || raw.I("Seat")!=seat || meta.I("EmpireIndex")!=seat ||
            meta.I("SandboxFrame")!=frame || sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame))return Unknown("NoAsOfSimulation");
        (string,string,string,string) Compare(string projected,string displayed,string actual)=>
            projected=="" || displayed=="" || actual==""?Unknown("NoComparableValues"):
            projected==displayed?Unknown("UnreproducedDifference"):
            (actual==displayed?"SimulationAgreesWithPlayer":actual==projected?"SimulationAgreesWithProjection":"ThreeDifferent",
                projected,displayed,actual);
        if(key is "ArmyCount" or "ArmyIDs"){
            if(!HasRows(raw,"OwnArmies") || !HasRows(sim,"Armies") || !HasRows(v.P("Military"),"OwnArmies"))
                return Unknown("MissingRoster");
            var a=raw.List("OwnArmies").Select(x=>x.P("Id").Value()).Order().ToArray();
            var b=v.P("Military").List("OwnArmies").Select(x=>x.P("ArmyGuid").Value()).Order().ToArray();
            var c=sim.List("Armies").Select(x=>x.P("Id").Value()).Order().ToArray();
            if(!UniquePositive(a) || !UniquePositive(b) || !UniquePositive(c) ||
                v.P("Military").List("OwnArmies").Any(x=>x.I("OwnerEmpireIndex")!=seat))return Unknown("AmbiguousRoster");
            string Fingerprint(string[] ids)=>key=="ArmyCount"?ids.Length.ToString():Digest(string.Join(",",ids));
            return Compare(Fingerprint(a),Fingerprint(b),Fingerprint(c));
        }
        if(key.StartsWith("Site",StringComparison.Ordinal)){
            var parts=Regex.Match(key,@"^Site(\d+)Q(\d+)\.(Cost|Invested)$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
            if(parts.Success && int.TryParse(parts.Groups[2].Value,out int position)){
                var p=PooledAmount(raw,v,seat,frame,scale,parts.Groups[1].Value,position,parts.Groups[3].Value,basis);
                return (p.Status,p.Projection,p.Shown,p.Simulation);
            }
        }
        if(!key.StartsWith("Tech",StringComparison.Ordinal))return Unknown("NoDirectRule");
        var science=sim.P("Science");var display=v.P("Technology");
        if(!HasRows(science,"Rows") || !HasRows(raw,"Research") || !HasRows(display,"Queue") ||
            !display.B("QueueObserved") || display.I("QueueViewerEmpireIndex")!=seat)return Unknown("MissingScience");
        var origin=raw.List("Research").ToArray();var shown=display.List("Queue").ToArray();var exact=science.List("Rows").ToArray();
        bool Unique(J[] x,string name)=>x.All(y=>y.S(name) is {Length:>0 and <=128} value &&
                value.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')) &&
            x.Select(y=>y.S(name)).Distinct(StringComparer.OrdinalIgnoreCase).Count()==x.Length;
        if(!Unique(origin,"Definition") || !Unique(shown,"DefinitionName") || !Unique(exact,"Definition") ||
            !shown.Select(r=>r.I("QueueIndex")).SequenceEqual(Enumerable.Range(0,shown.Length)))return Unknown("AmbiguousScience");
        if(key=="Tech.Count")return Compare(origin.Length.ToString(),shown.Length.ToString(),exact.Length.ToString());
        var slot=Regex.Match(key,@"^TechQ(0|[1-9]\d*)\.(Definition|Era|Cost|Invested)$",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!slot.Success)return Unknown("NoDirectRule");
        if(!int.TryParse(slot.Groups[1].Value,out int n) || n<0 || n>=origin.Length || n>=shown.Length || n>=exact.Length)
            return Unknown("NoCommonSlot");
        string first=origin[n].S("Definition"),second=shown[n].S("DefinitionName"),last=exact[n].S("Definition");
        string field=slot.Groups[2].Value;
        if(field=="Definition")return Compare(first,second,last);
        // Two different technologies can have the same price or progress. Preserve
        // each reading's identity and do not interpret the numbers as an agreement.
        if(first!=second || last!=second)return ("DifferentTechnology",first,second,last);
        if(field=="Era"){
            if(origin[n].I("EraIndex")<0 || shown[n].I("EraIndex")<0 || exact[n].I("EraIndex")<0)
                return Unknown("UncertainEra");
            return Compare(origin[n].P("EraIndex").Value(),shown[n].P("EraIndex").Value(),exact[n].P("EraIndex").Value());
        }
        var input=NativeDecimal(origin[n].P(field),scale);
        var real=NativeDecimal(exact[n].P(field),scale);
        string property=field=="Cost"?"CostExact":"InvestedScienceExact";
        if(input is not >=0 || real is not >=0 || shown[n].P(property).D() is not decimal amount || amount<0)
            return Unknown(field=="Cost"?"UncertainCost":"UncertainInvestment");
        return Compare(Number(input.Value),Number(amount),Number(real.Value));
    }

    void RecordDiscrepancies(J sample,J raw,J v,string basis,string hash,int start)
    {
        int begin=discrepancies.Count;
        foreach(var c in checks.Skip(start).Where(c=>c.Status=="Mismatch" && c.Stage.StartsWith("Native",StringComparison.Ordinal))){
            var result=ResolveFact(raw,v,c.Seat,c.Frame,sample.I("One"),c.Key,basis);
            var item=new Discrepancy(c.Turn,c.Seat,c.Frame,c.Stage,c.Key,hash,basis,sample.I("Revision"),result.Status,
                result.Projection,result.View,result.Simulation){
                    SubsequentFaith=basis=="AsOf" && c.Stage=="NativeProduction" &&
                        revisions.TryGetValue((c.Turn,c.Frame),out var timeline)?
                        CompareLaterFaith(timeline,sample,v,c.Seat,c.Key):null,
                    SameScienceQueue=c.Key=="Tech.Count" && result.Status=="SimulationAgreesWithPlayer"
                        ? ReviewScienceCount(raw,v,c.Seat,c.Turn,c.Frame,sample.I("One"),basis):null,
                    SubsequentScience=c.Stage is ("NativeQueue" or "NativeQueueRepeat") &&
                        result.Status is ("DifferentTechnology" or "SimulationAgreesWithPlayer")
                        ? ScienceProjectionTrail(sample,raw,v,c.Seat,c.Key,basis):null,
                    SameTechnology=result.Status=="DifferentTechnology" ?
                        CompareShiftedTechnology(raw,v,c.Seat,c.Frame,sample.I("One"),c.Key,basis) : null};
            discrepancies.Add(item with {QueueReading=ExplainQueue(sample,raw,v,item)});
        }
        RecordRosterVersions(sample,raw,v,basis,hash,begin);
        NoteQueueCrosscheck(sample,raw,v,hash,begin);
    }
    object Differences()=>new{
        Scope="Mismatched AI projection vs player view at the chosen revision. Roster identities are compared by sorted hash. The comparison never forgives an incorrect reading or counts independent observations twice.",
        ReferenceSha256=referenceDigest,
        Findings=discrepancies.Count,
        Observations=discrepancies.Select(x=>x.PlayerViewSha256).Distinct().Count(),
        IndependentComparison=discrepancies.GroupBy(x=>x.Result).ToDictionary(g=>g.Key,g=>g.Count()),
        Fields=discrepancies.GroupBy(x=>x.Field).ToDictionary(g=>g.Key,g=>g.Count()),
        ShiftedEras=discrepancies.Where(x=>x.Result=="DifferentTechnology" && x.Field.EndsWith(".Era",StringComparison.Ordinal))
            .GroupBy(x=>x.SameTechnology?.Status??"Unbound").ToDictionary(g=>g.Key,g=>g.Count()),
        ShiftedAmounts=discrepancies.Where(x=>x.Result=="DifferentTechnology" && !x.Field.EndsWith(".Era",StringComparison.Ordinal))
            .GroupBy(x=>x.SameTechnology?.Status??"Unbound").ToDictionary(g=>g.Key,g=>g.Count()),
        QueueLengthCases=discrepancies.Where(x=>x.Field=="Tech.Count")
            .GroupBy(x=>x.SameScienceQueue?.State??"Unbound").ToDictionary(g=>g.Key,g=>g.Count()),
        CompleteQueueRows=discrepancies.Where(x=>x.SameScienceQueue?.State=="QueueAndCatalogMatch")
            .Sum(x=>x.SameScienceQueue!.MatchedRows),
        Rows=discrepancies};
}
