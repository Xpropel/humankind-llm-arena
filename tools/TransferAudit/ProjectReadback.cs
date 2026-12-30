using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static int ProjectVersion(J sample)=>sample.P("ProjectReadback").ValueKind==JsonValueKind.Undefined?0:
        sample.I("ProjectReadback")==1 && TravelVersion(sample)==1?1:-1;
    sealed record ProjectAmount(string Status,string Projection,string Shown,string Simulation,
        string Ui,string Local,string Parent,string PlayerProject,bool Compared)
    {
        public QueueSources? Sources {get;init;}
    }
    readonly List<object> projectRows=[];
    static ProjectAmount PooledAmount(J raw,J v,int viewer,int frame,int unit,string city,int slot,string field,string clock)
    {
        var sim=raw.P("Simulation");var meta=v.P("Meta");
        string projected="",shown="",observed="",ui="",local="",parent="",player="";
        ProjectAmount Status(string reason,bool checkedTotal=false)=>
            new(reason,projected,shown,observed,ui,local,parent,player,checkedTotal);
        if(clock!="AsOf" || unit<=0 || viewer<0 || slot<0 || field is not ("Cost" or "Invested") ||
            !PositiveId(city) || raw.I("Seat")!=viewer || meta.I("EmpireIndex")!=viewer || meta.I("SandboxFrame")!=frame ||
            sim.I("Seat")!=viewer || !PublishedAt(sim.I("Frame"),frame))return Status("ScopeMismatch");
        var active=v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==city).ToArray();
        var agents=raw.List("OwnSites").Where(c=>c.P("Id").Value()==city).ToArray();
        if(active is not [var town] || agents is not [var agent])return Status("AmbiguousCity");
        var shownRows=town.List("ConstructionQueue").ToArray();
        var inbound=agent.List("Constructions").ToArray();
        if(slot>=shownRows.Length || slot>=inbound.Length || shownRows.Length!=town.I("ObservedConstructionQueueLength"))
            return Status("UnboundQueue");
        var row=shownRows[slot];var source=inbound[slot];var id=row.P("ConstructionId").Value();
        string part=row.S("DefinitionName");
        if(row.S("Category")!="EmpireWideConstructionParticipation")return Status("NoDirectRule");
        if(!PositiveId(id) || row.I("QueueIndex")!=slot || source.P("Id").Value()!=id ||
            part=="" || source.S("Definition")!=part || shownRows.Count(r=>r.P("ConstructionId").Value()==id)!=1 ||
            inbound.Count(r=>r.P("Id").Value()==id)!=1)return Status("UnboundContribution");
        string AmountOf(decimal? n)=>n is >=0?Number(n.Value):"";
        projected=AmountOf(NativeDecimal(source.P(field),unit));
        shown=AmountOf(row.P(field=="Cost"?"ProductionCostExact":"InvestedProductionExact").D());
        ui=AmountOf(row.P("Presentation").P("Production"+field+"Exact").D());
        var items=v.At("WondersAndProjects.EmpireWideConstructions").ValueKind==JsonValueKind.Array?
            v.P("WondersAndProjects").List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==viewer &&
                x.S("ParticipationDefinitionName")==part && x.S("Status") is "InConstruction" or "Freezed").ToArray():[];
        if(items is not [var p] || !p.B("IsAllocated") || p.B("VisibleSiteOnly") || p.S("DefinitionName")=="" ||
            !p.B("ParticipantsObserved") || !HasRows(p,"ParticipatingSettlementGuids"))return Status("NoUniqueParent");
        var recorded=p.List("ParticipatingSettlementGuids").Select(x=>x.Value()).Order().ToArray();
        if(!recorded.Contains(city) || !UniquePositive(recorded))return Status("UnverifiedParticipation");
        parent=p.S("DefinitionName");player=AmountOf(p.P(field+"Exact").D());
        if(sim.I("ProjectReadback")!=1)return Status("NoDirectRule");
        var peers=sim.List("Settlements").Where(c=>c.P("Id").Value()==city).ToArray();
        if(peers is not [var own])return Status("MissingIndependentCity");
        var queue=own.P("Construction").List("Items").ToArray();
        if(slot>=queue.Length || queue.Length!=shownRows.Length || !queue[slot].B("Shared") ||
            queue[slot].P("Id").Value()!=id || queue[slot].S("Definition")!=part ||
            queue.Count(r=>r.P("Id").Value()==id)!=1)return Status("UnboundLocalRow");
        local=AmountOf(NativeDecimal(queue[slot].P(field),unit));
        var peersOf=sim.List("Projects").Where(r=>r.At("Observed.Participation").Value()==part ||
            r.At("Observed.Project").Value()==parent).ToArray();
        if(peersOf is not [var direct] || !HasRows(direct,"Contributors"))return Status("AmbiguousProject");
        var match=direct.P("Observed");
        if(!match.B("VerifiedSlot") || match.I("Seat")!=viewer || match.S("Participation")!=part ||
            match.S("Project")!=parent || match.S("Status")!=p.S("Status") || match.I("Tile")!=p.I("TileIndex") ||
            match.I("Tile")<0 || match.I("Tile")>=(long)meta.I("WorldWidth")*meta.I("WorldHeight") ||
            !direct.List("Contributors").Select(x=>x.Value()).Order().SequenceEqual(recorded))return Status("WrongProject");
        observed=AmountOf(NativeDecimal(match.P(field),unit));
        if(observed=="" || player=="" || shown=="")return Status("UnavailableAmount");
        return Status(observed==player && observed==shown?"ProjectTotalMatches":"ProjectTotalMismatch",true) with {
            Sources=LocalSources(source,queue[slot],row,field)};
    }

    void ProjectRows(J sample,J raw,J view,int t,int seat,int frame,int scale,string basis,string hash,bool first)
    {
        string stage=first?"SimulationProject":"SimulationProjectRepeat";
        bool enabled=ProjectVersion(sample)==1;
        ProjectViewKey? projectView=null;bool indexed=false;
        if(enabled){
            var s=raw.P("Simulation");
            bool recorded=s.I("ProjectReadback")==1 && HasRows(s,"Projects");
            CheckValue(stage,t,seat,0,frame,"Readback","available",recorded?"available":"",recorded?null:"Unavailable");
        }
        foreach(var town in view.List("Settlements")){
            string city=town.P("SettlementGuid").Value();
            foreach(var row in town.List("ConstructionQueue").Where(r=>r.S("Category")=="EmpireWideConstructionParticipation")){
                int n=row.I("QueueIndex");
                if(!indexed){projectView=ProjectViewSource(sample,raw,view,t,seat,frame,scale,basis,hash,first);indexed=true;}
                foreach(string key in new[]{"Cost","Invested"}){
                    var x=PooledAmount(raw,view,seat,frame,scale,city,n,key,basis);
                    IndexProjectField(projectView,city,n,key,x,ReadStampedHead(projectView,raw,view,scale,city,n,key,x));
                    if(first)projectObservations.Add(new(t,seat,frame,hash,city,n,row.S("DefinitionName"),basis,key,x));
                    if(first)projectRows.Add(new{Turn=t,Seat=seat,Frame=frame,City=city,Slot=n,Field=key,PlayerViewSha256=hash,
                        Key=row.S("DefinitionName"),x.Status,x.Sources,CityProjection=x.Projection,CityUI=x.Ui,CitySimulation=x.Local,
                        DisplayedQueue=x.Shown,Project=x.Parent,DisplayedProject=x.PlayerProject,ProjectSimulation=x.Simulation});
                    if(enabled)CheckValue(stage,t,seat,0,frame,city+"."+n+"."+key,"agree",
                        x.Status=="ProjectTotalMatches"?"agree":"different",x.Compared?null:x.Status);
                }
            }
        }
    }
    static bool SharedUiIsBound(string line,J item)
    {
        if(item.S("Category")!="EmpireWideConstructionParticipation")return true;
        var ui=item.P("Presentation");
        string Pair(J x,string a,string b)=>(x.P(a).D() is decimal done?Number(done):"?")+"/"+
            (x.P(b).D() is decimal total?Number(total):"?");
        string stock=Pair(ui,"ProductionInvestedExact","ProductionCostExact");
        string target=Pair(item,"InvestedProductionExact","ProductionCostExact");
        bool Exactly(string tag,string expected){
            int i=line.IndexOf(tag,StringComparison.Ordinal);
            if(i<0)return false;
            return i==line.LastIndexOf(tag,StringComparison.Ordinal) && line.AsSpan(i).StartsWith(tag+expected+" Ind",StringComparison.Ordinal);
        }
        if(line.Contains("shared project total ") || line.Contains("local participation UI ")){
            return Exactly("shared project total ",target) && (stock=="?/?"
                ?!line.Contains("local participation UI "):Exactly("local participation UI ",stock)) &&
                !line.Contains("UI progress ");
        }
        if(ui.ValueKind!=JsonValueKind.Object || stock=="?/?")return !line.Contains("UI progress ");
        // Old releases used a less precise label. Still require their
        // displayed local amount to be exactly what the UI contained.
        return Exactly("UI progress ",stock);
    }
}
