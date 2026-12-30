using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // The observer's new series is optional in older archives. For new series
    // require one consistent schema all the way through the same run.
    static int EconomyVersion(J row)=>row.P("EconomicReadback").ValueKind==JsonValueKind.Undefined?0:
        row.I("EconomicReadback")==1 && row.I("DetailSchema")==3?1:-1;

    static decimal? NativeDecimal(J raw,int scale)
    {
        if(scale<=0 || raw.ValueKind!=JsonValueKind.Number || !raw.TryGetInt32(out int v) ||
            v is int.MaxValue or int.MinValue)return null;
        return v/(decimal)scale;
    }
    static bool ExactSite(J source,J viewed,int width,int height)
    {
        int x=source.I("Column"),y=source.I("Row");
        return x>=0 && y>=0 && x<width && y<height && viewed.I("Column")==x && viewed.I("Row")==y &&
            viewed.I("TileIndex")==x+(long)y*width;
    }
    static bool ExactQueueSite(J source,J viewed,int width,int height)
    {
        int x=source.I("Column"),y=source.I("Row");
        if(source.P("Placed").ValueKind==JsonValueKind.False)
            return new[]{"TargetTileIndex","TargetColumn","TargetRow"}.All(key=>viewed.P(key).D()==-1) &&
                source.P("Column").D()==-1 && source.P("Row").D()==-1;
        return source.B("Placed") && x>=0 && y>=0 && x<width && y<height && viewed.I("TargetColumn")==x &&
            viewed.I("TargetRow")==y && viewed.I("TargetTileIndex")==x+(long)y*width;
    }

    void EconomicReadback(J v,J direct,int t,int e,int frame,int scale,bool first)
    {
        void Fact(string stage,string key,string raw,string shown,string? status=null)=>
            CheckValue(first?stage:stage+"Repeat",t,e,0,frame,key,raw,shown,status);
        void Bound(string stage,string key,bool ok)=>Fact(stage,key,"1",ok?"1":"0");
        void Raw(string stage,string key,J raw,J shown,bool display=false)
        {
            if(NativeDecimal(raw,scale) is not decimal n){
                Fact(stage,key,"",shown.Value(),raw.Known()&&!shown.Known()?"NativeSentinel":"Unavailable");return;
            }
            if(display){
                bool same=shown.ValueKind==JsonValueKind.Number && shown.TryGetSingle(out float x) &&
                    float.IsFinite(x) && x==(float)n;
                Fact(stage,key,Number(n),shown.Value(),!shown.Known()?"Missing":same?"Match":"Mismatch");return;
            }
            Fact(stage,key,Number(n),shown.ValueKind==JsonValueKind.Number?shown.Value():"");
        }
        const string econ="SimulationEconomy",site="SimulationCity",labor="SimulationJobs",building="SimulationConstruction";
        if(direct.I("EconomicReadback")!=1 || direct.I("Seat")!=e || !PublishedAt(direct.I("Frame"),frame) ||
            v.At("Meta.EmpireIndex").D()!=e || v.At("Meta.Turn").D()!=t || v.At("Meta.SandboxFrame").D()!=frame){
            Fact(econ,"Clock","bound","","Unavailable");return;
        }
        var balances=direct.P("Balances");
        foreach(var (field,visible) in new[]{("Money","Economy.MoneyStockExact"),("Influence","Economy.InfluenceStockExact"),
            ("EconomyRate","Economy.MoneyNetExact"),("InfluenceRate","Economy.InfluenceNetExact"),
            ("ResearchRate","Economy.ResearchNetExact"),("FameScore","Meta.OwnFameExact")})
            Raw(econ,field,balances.P(field),v.At(visible));
        if(direct.P("Settlements").ValueKind!=JsonValueKind.Array || v.P("Settlements").ValueKind!=JsonValueKind.Array){
            Fact(site,"Roster","bound","","Unavailable");return;
        }
        var towns=direct.List("Settlements").ToArray();var target=v.List("Settlements").ToArray();
        var ids=towns.Select(c=>c.P("Id").Value()).Order().ToArray();
        bool pairedTowns=ids.All(PositiveId) && ids.Distinct().Count()==towns.Length &&
            ids.SequenceEqual(target.Select(c=>c.P("SettlementGuid").Value()).Order());
        Bound(site,"Roster",pairedTowns);
        if(!pairedTowns)return;
        int width=v.P("Meta").I("WorldWidth"),height=v.P("Meta").I("WorldHeight");
        foreach(var src in towns){
            string id=src.P("Id").Value(),prefix=id+".";
            var town=target.Single(c=>c.P("SettlementGuid").Value()==id);
            Bound(site,prefix+"Position",ExactSite(src,town,width,height));
            Fact(site,prefix+"Status",src.S("Status"),town.S("Status"));
            if(direct.I("OwnCultureReadback")==1){
                string relation=OwnDominance(direct,src,v,e);
                Fact(site,prefix+"OwnCultureByRegion","self affiliation",relation=="Match"?"self affiliation":"",
                    relation=="Match"?null:relation);
            }
            var output=src.P("Output");
            var derived=direct.I("ModeReadback")==1?PublishedYield(src,scale):null;
            if(derived!=null){
                var scope=town.P("LiveMeasures");var shown=scope.P("ExactYields");
                void Amount(string key,decimal native,J value)=>
                    Fact(site,prefix+key,Number(native),value.ValueKind==JsonValueKind.Number?value.Value():"");
                void Switch(string key,bool native)=>Bound(site,prefix+key,town.P(key).ValueKind==(native?JsonValueKind.True:JsonValueKind.False));
                Switch("IndustryModeActive",derived.IndustryMode);Switch("ScienceModeActive",derived.ScienceMode);
                Amount("BaseIndustry",derived.BaseIndustry,shown.P("ProductionNetBeforeAffinityBonus"));
                Amount("BaseScience",derived.BaseScience,shown.P("ScienceNetBeforeAffinityBonus"));
                Amount("ModifierIndustry",derived.ModifierIndustry,scope.P("ProductionNetAfterAffinityBonusesExact"));
                Amount("ModifierScience",derived.ModifierScience,scope.P("ScienceNetAfterAffinityBonusesExact"));
                Amount("Industry",derived.Queue,shown.P("Industry"));
                Amount("Science",derived.Research,shown.P("Science"));
            }
            foreach(string key in new[]{"Population","PopulationLimit","FoodProduced","Consumption","Industry","Money",
                "Science","StabilityCurrent","StabilityTarget","Growth","Stock"}){
                string pick=key switch {
                    "Consumption"=>"ExactYields.PopulationConsumption","Growth"=>"Growth.Net","Stock"=>"Growth.Stock",
                    _=>"ExactYields."+key};
                if(key is "Industry" or "Science"){
                    if(derived!=null)continue;
                    if(src.S("Status")=="City" && direct.I("ModeReadback")==1){
                        Fact(site,prefix+key,"direct modifiers","","MissingModeEvidence");
                        continue;
                    }
                }
                Raw(site,prefix+key,output.P(key),town.At("LiveMeasures."+pick));
            }
            if(src.S("Status")=="City"){
                var jobs=src.P("Jobs");
                var slots=town.List("Workplaces").ToArray();
                Fact(labor,prefix+"Assigned",jobs.P("Assigned").Value(),town.At("UiInputs.AssignedPopulation").Value());
                Raw(labor,prefix+"Idle",jobs.P("Idle"),town.At("LiveMeasures.UnemployedPopulation"),true);
                var required=new[]{"Food","Industry","Money","Science"};
                bool exact=required.Order().SequenceEqual(slots.Select(x=>x.S("WorkplaceType")).Order());
                Bound(labor,prefix+"Specialties",exact);
                if(exact)foreach(var name in required){
                    var shown=slots.Single(x=>x.S("WorkplaceType")==name);
                    Raw(labor,prefix+name,jobs.P(name),shown.P("AssignedPopulation"),true);
                    Raw(labor,prefix+name+"Slots",jobs.P(name+"Slots"),shown.P("MaxSlots"),true);
                }
            }
            var queue=src.P("Construction");
            if(queue.P("Items").ValueKind!=JsonValueKind.Array || town.P("ConstructionQueue").ValueKind!=JsonValueKind.Array){
                Fact(building,prefix+"Queue","available","","Unavailable");continue;
            }
            var raw=queue.List("Items").ToArray();var shownRows=town.List("ConstructionQueue").ToArray();
            Raw(building,prefix+"Reserve",queue.P("Reserve"),town.P("CurrentProductionStock"),true);
            Bound(building,prefix+"Count",queue.I("Count")==raw.Length && raw.Length==shownRows.Length &&
                town.I("ObservedConstructionQueueLength")==raw.Length);
            var keys=raw.Select(x=>x.P("Id").Value()).ToArray();
            bool match=keys.All(PositiveId) && keys.Distinct().Count()==raw.Length &&
                keys.SequenceEqual(shownRows.Select(x=>x.P("ConstructionId").Value()));
            Bound(building,prefix+"OrderedIds",match);
            if(!match)continue;
            for(int i=0;i<raw.Length;i++){
                var original=raw[i];var row=shownRows[i];string k=prefix+i+".";
                Bound(building,k+"Index",row.I("QueueIndex")==i);
                Fact(building,k+"Definition",original.S("Definition"),row.S("DefinitionName"));
                Bound(building,k+"Site",ExactQueueSite(original,row,width,height));
                bool pooled=row.S("Category")=="EmpireWideConstructionParticipation";
                Bound(building,k+"Shared",original.P("Shared").ValueKind==(pooled?JsonValueKind.True:JsonValueKind.False));
                // A participating row is a city contribution. The player-facing
                // amount belongs to the entire empire project, a different ledger.
                if(pooled){
                    Fact(building,k+"Pool","shared","shared","ProjectCostSeparate");continue;
                }
                Raw(building,k+"Cost",original.P("Cost"),row.P("ProductionCostExact"));
                Raw(building,k+"Invested",original.P("Invested"),row.P("InvestedProductionExact"));
            }
        }
    }
}
