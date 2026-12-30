using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int AssignmentVersion(J sample)
    {
        bool absent=sample.P("AssignmentReadback").ValueKind==JsonValueKind.Undefined;
        if(!absent && (sample.I("AssignmentReadback")!=1 || sample.I("DetailSchema")!=3 ||
            sample.I("CommandReadback")!=1 || sample.I("EconomicReadback")!=1 || sample.I("ModeReadback")!=1))return -1;
        foreach(var own in sample.List("Seats")){
            var direct=own.P("Simulation");if(!direct.Known())continue;
            if(absent?direct.P("AssignmentReadback").ValueKind!=JsonValueKind.Undefined:direct.I("AssignmentReadback")!=1)return -1;
            foreach(var site in direct.List("Settlements")){
                var value=site.P("Assignment").ValueKind;
                if(absent?value!=JsonValueKind.Undefined:value!=JsonValueKind.Null &&
                    (value!=JsonValueKind.Object || site.S("Status")!="City"))return -1;
            }
        }
        return absent?0:1;
    }

    sealed record AllocationState(string Definition,Dictionary<string,int> Weights,string[] Order)
    {
        internal bool SameAs(AllocationState? other)=>other!=null && other.Definition==Definition &&
            Order.SequenceEqual(other.Order) && Weights.Count==4 && other.Weights.Count==4 &&
            Weights.All(p=>other.Weights.TryGetValue(p.Key,out int n) && p.Value==n);
        internal bool Expert=>Definition.Length==0;
        internal string Short()=>Expert?"Expert":Definition;
        internal string Line()=>Expert?"Policy Expert | Priority "+string.Join(" > ",Order):
            "Policy "+Definition+" | Preset weights "+string.Join(", ",Weights.OrderByDescending(x=>x.Value)
                .Select(x=>x.Key+"="+x.Value))+". The saved expert list is inactive.";
    }

    static AllocationState? AssignmentAt(J city,bool native)
    {
        if(city.S("Status")!="City")return null;
        var row=native?city.P("Assignment"):city;
        string defKey=native?"Definition":"PopulationAssignmentPolicyName";
        if(row.P(defKey).ValueKind!=JsonValueKind.String)return null;
        string definition=row.S(defKey);
        if(definition.Length>0 && string.IsNullOrWhiteSpace(definition) ||
            !native && row.S("AssignmentPolicyName").Length>0 && row.S("AssignmentPolicyName")!=definition)return null;
        string group=native?"ByJob":"Workplaces",key=native?"Job":"WorkplaceType",amount=native?"Weight":"AssignmentPriority";
        var priorities=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var item in row.List(group)){
            string job=item.S(key);int n=item.I(amount);
            if(job is not ("Food" or "Industry" or "Money" or "Science") || n<0 || n>3 || !priorities.TryAdd(job,n))return null;
        }
        var ordered=JobOrder(row,native?"Stored":"WorkplacePriorityOrder");
        if(priorities.Count!=4 || ordered.Length!=4 || native && !ordered.SequenceEqual(JobOrder(city,"Priority")))return null;
        if(definition.Length==0){
            if(!ordered.Select(job=>priorities[job]).SequenceEqual(new[]{3,2,1,0}))return null;
        }else if(priorities.Values.Any(n=>n>1))return null;
        return new(definition,priorities,ordered);
    }

    static bool HasWorkplaceWeight(J town)=>town.List("Workplaces").Any(x=>x.P("AssignmentPriority").Known());

    void CompareAssignment(J view,J direct,int t,int e,int f,bool first)
    {
        string stage=first?"SimulationWeights":"SimulationWeightsRepeat";
        void Fact(string field,string raw,string shown,string? status=null)=>CheckValue(stage,t,e,0,f,field,raw,shown,status);
        if(direct.I("AssignmentReadback")!=1 || direct.I("Seat")!=e || !PublishedAt(direct.I("Frame"),f) ||
            !HasRows(direct,"Settlements") || !HasRows(view,"Settlements") || view.At("Meta.Turn").D()!=t ||
            view.At("Meta.EmpireIndex").D()!=e || view.At("Meta.SandboxFrame").D()!=f || t<=0 || e<0){
            Fact("Scope","bound","","Unavailable");return;
        }
        int width=view.P("Meta").I("WorldWidth"),height=view.P("Meta").I("WorldHeight");
        foreach(var src in direct.List("Settlements").Where(x=>x.S("Status")=="City")){
            string id=src.P("Id").Value();
            var current=view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).Take(2).ToArray();
            if(!Identified(direct,"Settlements",id).Known() || current is not [var town] || !ExactSite(src,town,width,height)){
                Fact(id+".City","bound","other");continue;
            }
            var raw=AssignmentAt(src,true);var shown=AssignmentAt(town,false);
            if(raw==null){Fact(id+".Policy","native","","Unavailable");continue;}
            if(shown==null){Fact(id+".Policy","observed",HasWorkplaceWeight(town)?"conflict":"");continue;}
            Fact(id+".Definition",raw.Expert?"(empty)":raw.Definition,shown.Expert?"(empty)":shown.Definition);
            foreach(var p in raw.Weights)Fact(id+"."+p.Key,p.Value.ToString(),shown.Weights[p.Key].ToString());
        }
    }
    static TargetAssessment VerifiedPriorityTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,J initial,J current)
    {
        string city=w.Parameters.S("settlementGuid");
        if(!WitnessPair(a,b,w.T,w.Seat,a.Frame,w.Frame) || a.Frame!=w.Before.At("Meta.SandboxFrame").D() ||
            b.Frame!=w.After.At("Meta.SandboxFrame").D() || !PositiveId(city) ||
            a.Actual.I("AssignmentReadback")!=1 || b.Actual.I("AssignmentReadback")!=1)return Unread("NoPriorityChannel");
        var old=AssignmentAt(initial,true);var now=AssignmentAt(current,true);
        if(old==null || now==null)return Unread("IncompleteWeightReading");
        bool Aligned(J site,J view,AllocationState expected){
            var matches=view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==city).Take(2).ToArray();
            return matches is [var town] && site.P("Id").Value()==city && ExactSite(site,town,a.Width,a.Height) &&
                expected.SameAs(AssignmentAt(town,false));
        }
        const string label="ObservedActiveWorkplacePolicy";
        if(!Aligned(initial,w.Before,old) || !Aligned(current,w.After,now) || !AssignmentSelected(w,now))return Observed(false,label);
        if(old.SameAs(now))return new("ContextOnly","SamePolicyMayReassignWorkers");
        return Observed(true,label);
    }

    static bool AssignmentSelected(ActionWitness w,AllocationState current)
    {
        var p=w.Parameters;var arg=w.Args;
        if(w.Kind!="set_assignment_policy" || arg.S("op")!="policy" || p.S("settlementGuid")!=arg.S("cityId") ||
            !PositiveId(p.S("settlementGuid")) || !UniqueKeys(arg) || !UniqueKeys(p) ||
            p.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=3)return false;
        if(!current.Expert)return w.Order=="OrderSetAssignmentPolicyDefinition" &&
            arg.S("item")==current.Definition && p.S("policyName")==current.Definition;
        string canonical=string.Join(",",current.Order);
        return w.Order=="OrderSetAssignmentPolicyExpert" && p.S("priorityOrder")==canonical &&
            string.Join(",",arg.S("priorityOrder").Split([',','>','|'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
                .Equals(canonical,StringComparison.OrdinalIgnoreCase);
    }

    static string? ConditionalJob(J city,AllocationState state)
    {
        var live=city.At("LiveMeasures.ExactYields");
        if(!state.Expert || live.P("Population").D() is not decimal pop || pop<0 || pop>=int.MaxValue ||
            live.P("PopulationLimit").D() is not decimal limit || limit<pop+1 || limit>=int.MaxValue ||
            city.At("UiInputs.AssignedPopulation").D()!=pop)return null;
        decimal total=0;string? next=null;
        foreach(var job in state.Order){
            var rows=city.List("Workplaces").Where(x=>x.S("WorkplaceType")==job).Take(2).ToArray();
            if(rows is not [var row] || row.P("AssignedPopulation").D() is not decimal people ||
                row.P("MaxSlots").D() is not decimal cap || people<0 || people>cap || cap>=int.MaxValue ||
                people!=decimal.Truncate(people) || cap!=decimal.Truncate(cap))return null;
            total+=people;if(next==null && people<cap)next=job;
        }
        return total==pop?next:null;
    }

    static bool AssignmentCue(string body,J city,AllocationState state)
    {
        string? next=ConditionalJob(city,state);
        string cue=" Assignment after order | "+state.Line().TrimEnd('.')+"."+
            (next==null?"":" If nothing else changes, one new resident would take "+next+".");
        int at=body.IndexOf(cue,StringComparison.Ordinal);
        return at>=0 && (at+cue.Length==body.Length || body[at+cue.Length] is '\r' or '\n') &&
            body.Split("Assignment after order | ").Length==2 &&
            body.Split("one new resident would take ").Length==(next==null?1:2);
    }
}
