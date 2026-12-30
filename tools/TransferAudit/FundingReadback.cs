using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static int FundingVersion(J sample)=>sample.P("FundingReadback").ValueKind==JsonValueKind.Undefined?0:
        sample.I("FundingReadback")==1 && ProjectVersion(sample)==1?1:-1;

    // Independent fixed-point computation. Only the enrolled rows at position
    // zero can produce. A positive gross industry figure is insufficient.
    static int? CityContribution(J town,string contribution)
    {
        if(town.S("Status")!="City" || !PositiveId(town.P("Id").Value()) || contribution=="")return null;
        var work=town.P("Construction");
        if(!HasRows(work,"Items"))return null;
        var rows=work.List("Items").ToArray();
        if(work.I("Count")!=rows.Length || !UniquePositive(rows.Select(x=>x.P("Id").Value())) ||
            !rows.All(x=>x.S("Definition")!="" && x.P("Shared").ValueKind is JsonValueKind.True or JsonValueKind.False) ||
            rows.Where(r=>r.S("Definition")==contribution).Take(2).ToArray() is not [var match] || !match.B("Shared"))return null;
        if(rows[0].S("Definition")!=contribution)return 0;
        var money=town.P("Funding");var flags=town.P("Modes");
        J science=money.P("ScienceMode"),industry=money.P("NetAfterBonuses"),boost=money.P("ProjectMultiplier");
        if(science.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            flags.At("Flags.Science").ValueKind!=science.ValueKind ||
            industry.ValueKind!=JsonValueKind.Number || !industry.TryGetInt32(out int number) ||
            flags.P("Industry").D()!=number || number<0 || number==int.MaxValue ||
            boost.ValueKind!=JsonValueKind.Number || !boost.TryGetInt32(out int factor) || factor<0 || factor==int.MaxValue)
            return null;
        if(science.ValueKind==JsonValueKind.True)return 0;
        long raw=(long)number*factor/1000;
        return raw<int.MaxValue?(int)raw:null;
    }
    static decimal? ProjectRate(J sim,J project,int seat,int scale)
    {
        if(seat<0 || sim.I("Seat")!=seat || sim.I("FundingReadback")!=1 || sim.I("ProjectReadback")!=1 ||
            scale!=1000 || !HasRows(sim,"Settlements") || !HasRows(sim,"Projects") ||
            project.I("EmpireIndex")!=seat || !project.B("IsAllocated") ||
            project.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False || project.S("Status")!="InConstruction" ||
            project.P("IsFrozen").ValueKind!=JsonValueKind.False || !project.B("ParticipantsObserved") ||
            !HasRows(project,"ParticipatingSettlementGuids"))return null;
        string name=project.S("DefinitionName"),part=project.S("ParticipationDefinitionName");
        int tile=project.I("TileIndex");
        var candidates=sim.List("Projects").Where(x=>x.At("Observed.Project").Value()==name ||
            x.At("Observed.Participation").Value()==part || x.At("Observed.Tile").D()==tile).Take(2).ToArray();
        if(name=="" || part=="" || name==part || tile<0 || candidates is not [var native] || !HasRows(native,"Contributors"))return null;
        var label=native.P("Observed");var ids=project.List("ParticipatingSettlementGuids")
            .Select(x=>x.ValueKind==JsonValueKind.Number?x.Value():"").Order().ToArray();
        if(label.I("Seat")!=seat || !label.B("VerifiedSlot") || label.S("Project")!=name || label.S("Participation")!=part ||
            label.S("Status")!="InConstruction" || label.I("Tile")!=tile || !UniquePositive(ids) ||
            !ids.SequenceEqual(native.List("Contributors").Select(x=>x.ValueKind==JsonValueKind.Number?x.Value():"").Order()) ||
            project.P("CostExact").D() is not >0 || project.P("InvestedExact").D() is not >=0 ||
            NativeDecimal(label.P("Cost"),scale)!=project.P("CostExact").D() ||
            NativeDecimal(label.P("Invested"),scale)!=project.P("InvestedExact").D())return null;
        var all=sim.List("Settlements").ToArray();
        if(!UniquePositive(all.Select(x=>x.P("Id").Value())) || all.Any(x=>x.S("Status")=="City" &&
            (!HasRows(x.P("Construction"),"Items") || x.P("Construction").List("Items").Any(r=>r.S("Definition")==part)
                !=ids.Contains(x.P("Id").Value()))))return null;
        long sum=0;
        foreach(var id in ids){
            var town=Identified(sim,"Settlements",id);
            if(CityContribution(town,part) is not int amount)return null;
            sum+=amount;
            if(sum>=int.MaxValue)return null;
        }
        return (decimal)sum/scale;
    }

    void ObserveFunding(J sample,J seatRow,J view,int turn,int seat,int frame,int scale,string basis,bool first)
    {
        if(FundingVersion(sample)!=1)return;
        var m=view.P("Meta");var sim=seatRow.P("Simulation");
        string stage=first?"SimulationFunding":"SimulationFundingRepeat";
        void Report(string k,string target,string shown,string? issue=null)=>CheckValue(stage,turn,seat,0,frame,k,target,shown,issue);
        if(m.I("Turn")!=turn || turn<=0 || seat<0 || seatRow.I("Seat")!=seat ||
            m.I("EmpireIndex")!=seat || m.I("SandboxFrame")!=frame || m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0 ||
            sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame) || basis!="AsOf" || scale!=1000 ||
            sim.I("ProjectReadback")!=1 || sim.I("FundingReadback")!=1 || !HasRows(sim,"Projects") || !HasRows(sim,"Settlements")){
            Report("Scope","available","","Unavailable");return;
        }
        foreach(var town in sim.List("Settlements").Where(q=>q.S("Status")=="City")){
            var terms=town.P("Funding");var modes=town.P("Modes");
            bool known=terms.P("NetAfterBonuses").D().HasValue && terms.P("ProjectMultiplier").D()>=0 &&
                terms.P("ScienceMode").ValueKind is JsonValueKind.True or JsonValueKind.False;
            string id=town.P("Id").Value();
            if(!known){Report("Inputs."+id,"available","","Unavailable");continue;}
            Report("Income."+id,terms.P("NetAfterBonuses").Value(),modes.P("Industry").Value());
            Report("Mode."+id,terms.P("ScienceMode").Value(),modes.At("Flags.Science").Value());
        }
        var projects=view.P("WondersAndProjects");
        if(!HasRows(projects,"EmpireWideConstructions")){Report("ActiveProjects","available","","Unavailable");return;}
        var active=projects.List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==seat && x.B("IsAllocated") &&
            x.S("Status")=="InConstruction").ToArray();
        int expected=sim.List("Projects").Count(x=>x.At("Observed.Status").Value()=="InConstruction");
        Report("ActiveProjects",expected.ToString(),active.Length.ToString());
        foreach(var project in active){
            int tile=project.I("TileIndex");string part=project.S("ParticipationDefinitionName");
            bool unique=tile>=0 && tile<(long)m.I("WorldWidth")*m.I("WorldHeight") &&
                active.Count(x=>x.I("TileIndex")==tile || x.S("ParticipationDefinitionName")==part)==1;
            var total=unique?ProjectRate(sim,project,seat,scale):null;
            var shown=project.P("ProductionGainPerTurnExact").D();
            Report("Rate."+tile,total.HasValue?Number(total.Value):"",shown.HasValue?Number(shown.Value):"",
                total.HasValue?null:"NoBoundInputs");
        }
    }
    static void FundingControls(Action<bool,string> check)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        J Change(J x,Action<JsonNode> f){var n=JsonNode.Parse(x.GetRawText())!;f(n);return D(n);}
        var project=D(new{EmpireIndex=2,IsAllocated=true,VisibleSiteOnly=false,IsFrozen=false,Status="InConstruction",
            DefinitionName="Site",ParticipationDefinitionName="Join",TileIndex=1947,CostExact=200,InvestedExact=0,
            ParticipantsObserved=true,ParticipatingSettlementGuids=new[]{736}});
        var raw=new{Seat=2,VerifiedSlot=true,Project="Site",Participation="Join",Status="InConstruction",Tile=1947,Cost=200000,Invested=0};
        object City(int id,int net,int boost,bool front,bool science=false){
            var row=new{Id=98,Definition="Join",Shared=true};var other=new{Id=35,Definition="Farm",Shared=false};
            return new{Id=id,Status="City",Modes=new{Flags=new{Science=science},Industry=net},
                Funding=new{ScienceMode=science,NetAfterBonuses=net,ProjectMultiplier=boost},
                Construction=new{Count=2,Items=front?new[]{row,other}:new[]{other,row}}};
        }
        J Source(params object[] towns)=>D(new{Seat=2,FundingReadback=1,ProjectReadback=1,Settlements=towns,
            Projects=new[]{new{Observed=raw,Contributors=towns.Select(x=>D(x).I("Id")).ToArray()}}});
        int i=0;
        void C(bool ok)=>check(ok,"68.funding."+(++i));
        var one=City(736,77040,1000,true);var row=Source(one);var off=Source(City(736,77040,1000,false));
        C(ProjectRate(row,project,2,1000)==77.04m);C(ProjectRate(off,project,2,1000)==0m);
        C(ProjectRate(Source(City(736,77040,1000,true,true)),project,2,1000)==0m);
        C(ProjectRate(Source(City(736,77041,1250,true)),project,2,1000)==96.301m);
        var multi=Change(project,n=>n["ParticipatingSettlementGuids"]=new JsonArray(736,802));
        C(ProjectRate(Source(one,City(802,5601,1250,true)),multi,2,1000)==84.041m);
        C(ProjectRate(Source(one,City(802,5601,1250,false)),multi,2,1000)==77.04m);
        C(ProjectRate(Source(one,City(802,5601,1250,true,true)),multi,2,1000)==77.04m);
        C(ProjectRate(Source(),Change(project,n=>n["ParticipatingSettlementGuids"]=new JsonArray()),2,1000)==0);
        foreach(var f in new Action<JsonNode>[]{
            n=>n["Seat"]=0,n=>n["FundingReadback"]=2,n=>n["ProjectReadback"]=0,
            n=>n["Projects"]![0]!["Observed"]!["VerifiedSlot"]=false,n=>n["Projects"]![0]!["Observed"]!["Tile"]=1948,
            n=>n["Projects"]![0]!["Observed"]!["Status"]="Freezed",n=>n["Projects"]![0]!["Observed"]!["Seat"]=1,
            n=>n["Projects"]![0]!["Observed"]!["Cost"]=201000,n=>n["Projects"]![0]!["Observed"]!["Invested"]=10,
            n=>n["Projects"]![0]!["Observed"]!["Participation"]="Other",n=>n["Projects"]![0]!["Contributors"]=new JsonArray(737),
            n=>n["Settlements"]![0]!["Funding"]!["ScienceMode"]=true,n=>n["Settlements"]![0]!["Funding"]!["NetAfterBonuses"]=4,
            n=>n["Settlements"]![0]!["Funding"]!["ProjectMultiplier"]=-1000,n=>n["Settlements"]![0]!["Funding"]=null,
            n=>n["Settlements"]![0]!["Id"]=0,n=>n["Settlements"]![0]!["Construction"]!["Count"]=1,
            n=>n["Settlements"]![0]!["Construction"]!["Items"]![0]!["Definition"]="Other",
            n=>n["Settlements"]![0]!["Construction"]!["Items"]![0]!["Shared"]=false,
            n=>n["Settlements"]![0]!["Construction"]!["Items"]![1]!["Id"]=98})
            C(ProjectRate(Change(row,f),project,2,1000)==null);
        C(ProjectRate(row,multi,2,1000)==null);C(ProjectRate(row,project,2,100)==null);C(ProjectRate(row,project,1,1000)==null);
        C(ProjectRate(Source(City(736,2000000,2000000,true)),project,2,1000)==null);
    }
}