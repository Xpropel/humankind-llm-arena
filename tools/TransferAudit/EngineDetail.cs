using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // A matching cost on two different items is not an aligned economic reading.
    // Retain any numeric disagreement, even where position is all we can match.
    static bool[] BoundQueueItems(J[] source,J[] display,bool science)
    {
        static string Key(J row,string field){
            var label=row.S(field);
            return label.Length is >0 and <=128 && label.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')?label:"";
        }
        static string Slot(J row,bool native,bool tech){
            if(tech)return Key(row,native?"Definition":"DefinitionName");
            var id=row.P(native?"Id":"ConstructionId");
            return id.ValueKind==JsonValueKind.Number && id.TryGetUInt64(out var number)?number.ToString():"";
        }
        var a=source.Select(x=>Slot(x,true,science)).ToArray();var b=display.Select(x=>Slot(x,false,science)).ToArray();
        var repeats=a.GroupBy(x=>x,StringComparer.OrdinalIgnoreCase).Concat(b.GroupBy(x=>x,StringComparer.OrdinalIgnoreCase))
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Enumerable.Range(0,Math.Min(a.Length,b.Length)).Select(i=>{
            if(a[i].Length==0 || a[i]!=b[i] || repeats.Contains(a[i]) || display[i].I("QueueIndex")!=i)return false;
            if(science)return true;
            string name=Key(source[i],"Definition");
            return name.Length>0 && name==Key(display[i],"DefinitionName") &&
                new[]{"TileIndex","Row","Column"}.All(f=>source[i].P(f).Known() &&
                    source[i].P(f).Value()==display[i].P("Target"+f).Value());
        }).ToArray();
    }

    // Value() is also defined for strings. Check types before comparing display text.
    // Keep Missing/Mismatch blocking the existing gate. A malformed token is never echoed.
    static (string Expected,string Seen,string State)? ProjectionMeterIssue(J parent,string key,J value,bool single=false)
    {
        bool count=key=="TotalCitiesPopulation";
        if(parent.Known() && parent.ValueKind!=JsonValueKind.Object)return ("NativeInt32","MalformedSource","Mismatch");
        var raw=parent.P(key);
        if(!raw.Known())return ("NativeInt32","MissingSource","Missing");
        if(raw.ValueKind!=JsonValueKind.Number || !raw.TryGetInt32(out int n) || count && n<0)
            return ("NativeInt32","MalformedSource","Mismatch");
        if(!count && n is int.MinValue or int.MaxValue){
            if(value.ValueKind==JsonValueKind.Null)return ("","","NativeSentinel");
            if(!value.Known())return ("ExplicitNull","MissingPlayer","Missing");
            return ("ExplicitNull","UnexpectedPlayer","Mismatch");
        }
        string type=count?"PlayerInt32":single?"PlayerSingle":"PlayerDecimal";
        if(!value.Known())return (type,"MissingPlayer","Missing");
        if(value.ValueKind!=JsonValueKind.Number || !(count ? value.TryGetInt32(out int i) && i>=0 :
            single ? value.TryGetSingle(out float f) && float.IsFinite(f) : value.TryGetDecimal(out _)))
            return (type,"MalformedPlayer","Mismatch");
        return null;
    }

    // Raw observations are always per major empire, never a union of the four seats.
    // Hash identical repeated snapshots separately from unique seat / simulation frames.
    void CompareDetails(J v,J source,int t,int seat,int frame,int scale,bool first,bool requireFaith=false)
    {
        void Fact(string stage,string key,string expected,string shown,string? verdict=null) =>
            CheckValue(first?stage:stage+"Repeat",t,seat,0,frame,key,expected,shown,verdict);
        void Amount(string stage,string key,J raw,J shown,bool single=false,bool price=false,bool identified=true)
        {
            if(raw.D() is not decimal value || value<=int.MinValue || value>=int.MaxValue ||
                decimal.Truncate(value)!=value || (price && value<0)){
                Fact(stage,key,"",shown.Value(),raw.Known()&&!shown.Known()?"NativeSentinel":"NoSource");
                return;
            }
            if(single){
                var x=(float)value/scale;
                bool good=shown.ValueKind==JsonValueKind.Number && shown.TryGetSingle(out float y) && x==y;
                Fact(stage,key,x.ToString("R"),shown.Value(),!shown.Known()?"Missing":good?"Match":"Mismatch");
            }else {
                string x=Number(value/scale),y=shown.Value();
                Fact(stage,key,x,y,!identified && x==y?"DifferentQueueItem":null);
            }
        }
        void Group(string stage,string prefix,J nativeArray,J mapped,string id,Action<J,J,string> details){
            if(nativeArray.ValueKind!=JsonValueKind.Array || mapped.ValueKind!=JsonValueKind.Array){
                Fact(stage,prefix+".Rows","known","",nativeArray.ValueKind==JsonValueKind.Array?"Missing":"NoSource");return;
            }
            var actual=nativeArray.EnumerateArray().ToArray();
            var data=mapped.EnumerateArray().ToArray();
            var keys=actual.Select(x=>x.P("Id").Value()).ToArray();
            bool bound=keys.All(k=>k!="" && k!="0") && keys.Distinct().Count()==keys.Length &&
                keys.Order().SequenceEqual(data.Select(x=>x.P(id).Value()).Order());
            if(stage=="NativeUnits")Fact(stage,prefix+".Roster","one-to-one",bound?"one-to-one":"other");
            if(!bound)return;
            foreach(var row in actual){
                string key=row.P("Id").Value();
                details(row,data.Single(x=>x.P(id).Value()==key),prefix+key);
            }
        }
        void Queue(J nativeArray,J mapped,string prefix,bool science)
        {
            const string stage="NativeQueue";
            if(nativeArray.ValueKind!=JsonValueKind.Array){
                Fact(stage,prefix+".Rows","raw","", "NoQueueSnapshot");return;
            }
            var actual=nativeArray.EnumerateArray().ToArray();
            if(mapped.ValueKind!=JsonValueKind.Array || science &&
                (!v.P("Technology").B("QueueObserved") || v.P("Technology").I("QueueViewerEmpireIndex")!=seat)){
                Fact(stage,prefix+".Rows",actual.Length.ToString(),"","Missing");return;
            }
            var data=mapped.EnumerateArray().ToArray();
            Fact(stage,prefix+".Count",actual.Length.ToString(),data.Length.ToString());
            bool[] identity=BoundQueueItems(actual,data,science);
            for(int i=0;i<Math.Min(actual.Length,data.Length);i++){
                var row=actual[i];var d=data[i];var key=prefix+"Q"+i+".";
                Fact(stage,key+"Index",i.ToString(),d.P("QueueIndex").Value());
                Fact(stage,key+"Definition",row.S("Definition"),d.S("DefinitionName"));
                if(science){
                    var x=row.P("EraIndex").Value();var y=d.P("EraIndex").Value();
                    Fact(stage,key+"Era",x,y,!identity[i] && x==y && x.Length>0?"DifferentQueueItem":null);
                }
                else{
                    Fact(stage,key+"Id",row.P("Id").Value(),d.P("ConstructionId").Value());
                    foreach(string field in new[]{"TileIndex","Column","Row"})
                        Fact(stage,key+field,row.P(field).Value(),d.P("Target"+field).Value());
                }
                Amount(stage,key+"Cost",row.P("Cost"),d.P(science?"CostExact":"ProductionCostExact"),price:true,identified:identity[i]);
                Amount(stage,key+"Invested",row.P("Invested"),d.P(science?"InvestedScienceExact":"InvestedProductionExact"),price:true,identified:identity[i]);
            }
        }
        Group("NativeArmy","Army",source.P("OwnArmies"),v.At("Military.OwnArmies"),"ArmyGuid",(a,view,k)=>{
            foreach(string key in new[]{"State","IsLocked","IsNomadic","IsOnWater"})
                Fact("NativeArmy",k+"."+key,a.P(key).Value(),view.P(key).Value());
            Amount("NativeArmy",k+".Health",a.P("HealthRaw"),view.P("HealthRatio"),true);
            Amount("NativeArmy",k+".Upkeep",a.P("UpkeepRaw"),view.P("UpkeepExact"));
            Group("NativeUnits",k+".U",a.P("Members"),view.P("Units"),"UnitGuid",(unit,shown,name)=>{
                Fact("NativeUnits",name+".Definition",unit.S("Name"),shown.S("DefinitionName"));
                Amount("NativeUnits",name+".Health",unit.P("HealthRaw"),shown.P("HealthRatio"),true);
                Amount("NativeUnits",name+".Movement",unit.P("MovementRaw"),shown.P("MovementRatioExact"));
                Amount("NativeUnits",name+".Strength",unit.P("StrengthRaw"),shown.P("CombatStrengthExact"));
            });
        });
        Group("NativeCity","Site",source.P("OwnSites"),v.P("Settlements"),"SettlementGuid",(city,shown,k)=>{
            Amount("NativeCity",k+".Population",city.P("PopulationRaw"),shown.P("Population"),true);
            var measures=city.P("Measures");
            bool strict=requireFaith && city.S("Status")=="City" && shown.S("Status")=="City";
            void Faith(){
                void Meter(string suffix,J value,bool mirror){
                    if(ProjectionMeterIssue(measures,"Faith",value,mirror) is {} problem)
                        Fact("NativeProduction",k+suffix,problem.Expected,problem.Seen,problem.State);
                    else Amount("NativeProduction",k+suffix,measures.P("Faith"),value,mirror);
                }
                Meter(".Faith",shown.At("LiveMeasures.ExactYields.Faith"),false);
                Meter(".Yields.Faith",shown.At("Yields.Faith"),true);
            }
            if(strict && !measures.Known())Faith();
            if(measures.Known()){
                foreach(string label in new[]{"FoodProduced","Industry","Money","Science","Faith","Population","PopulationLimit",
                    "PopulationConsumption","MaxPopulationGainedPerTurn","ProductionNetBeforeAffinityBonus","ScienceNetBeforeAffinityBonus",
                    "StabilityCurrent","StabilityTarget","Fortification"}){
                    if(strict && label=="Faith"){Faith();continue;}
                    var economic=measures.P(label);
                    bool price=label=="MaxPopulationGainedPerTurn";
                    Amount("NativeProduction",k+"."+label,economic,shown.At("LiveMeasures.ExactYields."+label),price:price);
                    string visible=label switch {
                        "FoodProduced"=>"Yields.Food","Industry" or "Money" or "Science" or "Faith"=>"Yields."+label,
                        "StabilityCurrent"=>"Yields.Stability",_=>""};
                    if(visible!="")Amount("NativeProduction",k+"."+visible,economic,shown.At(visible),true);
                    if(label is "FoodProduced" or "PopulationConsumption" or "PopulationLimit" or "StabilityCurrent" or "StabilityTarget")
                        Amount("NativeProduction",k+".Display."+label,economic,shown.P(label),true);
                }
                foreach(string label in new[]{"Stock","Limit","Net","GainOrLoss"}){
                    bool price=label is "Stock" or "Limit";
                    Amount("NativeProduction",k+".Growth"+label,measures.P(label),shown.At("LiveMeasures.Growth."+label),price:price);
                    if(label!="GainOrLoss")Amount("NativeProduction",k+".Display.Growth"+label,measures.P(label),
                        shown.P("Growth"+label),true,price);
                }
            }
            Queue(city.P("Constructions"),shown.P("ConstructionQueue"),k,false);
        });
        Queue(source.P("Research"),v.At("Technology.Queue"),"Tech",true);
    }
}
