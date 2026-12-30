using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int PopulationSchema(J sample)
    {
        bool enabled=sample.P("PopulationReadback").ValueKind!=JsonValueKind.Undefined;
        if(enabled && (sample.I("PopulationReadback")!=1 || BattleActionSchema(sample)!=1))return -1;
        foreach(var seat in sample.List("Seats")){
            var sim=seat.P("Simulation");if(!sim.Known())continue;
            if(enabled?sim.I("PopulationReadback")!=1:sim.P("PopulationReadback").ValueKind!=JsonValueKind.Undefined)return -1;
            foreach(var town in sim.List("Settlements")){
                var source=town.P("PopulationLedger");
                if(!enabled){if(source.ValueKind!=JsonValueKind.Undefined)return -1;continue;}
                if(source.ValueKind==JsonValueKind.Null)continue;
                if(source.ValueKind!=JsonValueKind.Object || town.S("Status")!="City" ||
                    source.I("Viewer")<0 || source.I("Viewer")!=seat.I("Seat") || source.I("Viewer")!=sim.I("Seat") ||
                    !PositiveId(source.P("City").Value()) || source.P("City").Value()!=town.P("Id").Value() ||
                    source.P("City").ValueKind!=JsonValueKind.Number ||
                    new[]{"Population","Queued","Invested"}.Any(key=>
                        source.P(key).ValueKind!=JsonValueKind.Number || !source.P(key).TryGetInt32(out _)))return -1;
            }
        }
        return enabled?1:0;
    }
    private readonly List<object> populationReads=[];
    sealed record PopulationPair(string Id,decimal Count,decimal Held,decimal Invested,
        decimal? Exact,decimal? Shown,decimal? Reservation,decimal? HeldMirror,decimal? Spent)
    {
        public decimal? Unreserved=>Count>=Held && decimal.Truncate(Count)==Count && decimal.Truncate(Held)==Held?Count-Held:null;
        public decimal? PlayerUnreserved=>Exact is {} n && Reservation is {} r && n==Shown && r==HeldMirror &&
            n>=r && r>=0 && n<int.MaxValue && decimal.Truncate(n)==n && decimal.Truncate(r)==r?n-r:null;
    }

    static PopulationPair? PopulationReading(J v,J direct,J city,int t,int e,int f,int scale)
    {
        var m=v.P("Meta");string id=city.P("Id").Value();var ledger=city.P("PopulationLedger");
        if(t<=0 || e<0 || f<0 || scale<=0 || direct.I("PopulationReadback")!=1 ||
            direct.I("Seat")!=e || !PublishedAt(direct.I("Frame"),f) || direct.I("EconomicReadback")!=1 ||
            m.I("EmpireIndex")!=e || m.I("Turn")!=t || m.I("SandboxFrame")!=f || m.S("GameId")=="" || m.S("LoadId")=="" ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || m.I("SeatObservationSequence")<=0 ||
            !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !PositiveId(id) ||
            city.P("Id").ValueKind!=JsonValueKind.Number || city.S("Status")!="City" ||
            ledger.I("Viewer")!=e || ledger.P("City").ValueKind!=JsonValueKind.Number || ledger.P("City").Value()!=id ||
            direct.List("Settlements").Where(x=>x.P("Id").Value()==id).Take(2).ToArray() is not [var site] ||
            site.GetRawText()!=city.GetRawText() ||
            v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var town] ||
            town.P("SettlementGuid").ValueKind!=JsonValueKind.Number || town.S("Status")!="City" ||
            !ExactSite(city,town,m.I("WorldWidth"),m.I("WorldHeight")) ||
            NativeDecimal(ledger.P("Population"),scale) is not decimal n || n<0 ||
            NativeDecimal(ledger.P("Queued"),scale) is not decimal r || r<0 ||
            NativeDecimal(ledger.P("Invested"),scale) is not decimal spent || spent<0 ||
            NativeDecimal(city.At("Output.Population"),scale)!=n)return null;
        var display=town.P("LiveMeasures");
        return new(id,n,r,spent,display.At("ExactYields.Population").D(),town.P("Population").D(),
            town.P("QueuedPopulation").D(),display.P("QueuedPopulation").D(),display.P("InvestedPopulation").D());
    }
    void ComparePopulation(J v,J sim,int t,int e,int frame,int scale,bool first,string source)
    {
        if(sim.I("PopulationReadback")!=1)return;
        string stage=first?"SimulationPopulation":"SimulationPopulationRepeat";
        var cities=sim.List("Settlements").Where(x=>x.S("Status")=="City").ToArray();
        var ids=cities.Select(x=>x.P("Id").Value()).Order().ToArray();
        if(!HasRows(sim,"Settlements") || !HasRows(v,"Settlements") || !ids.All(PositiveId) || ids.Distinct().Count()!=ids.Length ||
            !ids.SequenceEqual(v.List("Settlements").Where(x=>x.S("Status")=="City").Select(x=>x.P("SettlementGuid").Value()).Order())){
            CheckValue(stage,t,e,0,frame,"Roster","bound","","Ambiguous");
            return;
        }
        foreach(var city in cities){
            var pair=PopulationReading(v,sim,city,t,e,frame,scale);
            string id=city.P("Id").Value();
            if(pair==null){
                CheckValue(stage,t,e,0,frame,id+".Counts","bound","",city.P("PopulationLedger").Known()?"Ambiguous":"Unavailable");
                continue;
            }
            void Compare(string key,decimal? actual,decimal? player)=>
                CheckValue(stage,t,e,0,frame,id+"."+key,actual.HasValue?Number(actual.Value):"",
                    player.HasValue?Number(player.Value):"",actual.HasValue?null:"Unavailable");
            Compare("TotalExact",pair.Count,pair.Exact);Compare("Total",pair.Count,pair.Shown);
            Compare("Queued",pair.Held,pair.Reservation);Compare("QueuedMirror",pair.Held,pair.HeldMirror);
            Compare("Invested",pair.Invested,pair.Spent);Compare("Unreserved",pair.Unreserved,pair.PlayerUnreserved);
            populationReads.Add(new{Turn=t,Seat=e,Frame=frame,First=first,Source=source,Native=Digest(city.P("PopulationLedger").GetRawText()),Values=pair});
        }
    }
}