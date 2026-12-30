using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string BuilderMode="builder_industry_mode",ScientistMode="scientist_science_mode";

    static int ModeSchema(J record)
    {
        bool legacy=record.P("ModeReadback").ValueKind==JsonValueKind.Undefined;
        if(!legacy && (record.I("ModeReadback")!=1 || record.I("DetailSchema")!=3 ||
            record.I("EconomicReadback")!=1 || record.I("StarReadback")!=1))return -1;
        bool Block(J owner,string sites){
            if(legacy)return owner.P("ModeReadback").ValueKind==JsonValueKind.Undefined &&
                owner.List(sites).All(x=>x.P("Modes").ValueKind==JsonValueKind.Undefined);
            return owner.I("ModeReadback")==1 && owner.P(sites).ValueKind is JsonValueKind.Array or JsonValueKind.Null &&
                owner.List(sites).All(x=>x.P("Modes").ValueKind==JsonValueKind.Null ||
                    x.S("Status")=="City" && x.P("Modes").ValueKind==JsonValueKind.Object);
        }
        foreach(var owner in record.List("Seats")){
            var sim=owner.P("Simulation");
            if(!Block(owner,"OwnSites") || sim.Known() && !Block(sim,"Settlements"))return -1;
        }
        return legacy?0:1;
    }

    static string ModeBool(J value)=>value.ValueKind switch {
        JsonValueKind.True=>"on",JsonValueKind.False=>"off",_=>""
    };
    static bool LinkedCityMenu(J menu,string ability,int seat,int t,int frame)=>
        menu.S("Ability")==ability && menu.I("ViewerEmpireIndex")==seat && menu.I("Turn")==t &&
        menu.I("SandboxFrame")==frame && t>0 && seat>=0 && frame>=0 && HasRows(menu,"Targets") &&
        menu.List("Targets").All(x=>x.P("TargetId").ValueKind==JsonValueKind.Number) &&
        UniquePositive(menu.List("Targets").Select(x=>x.P("TargetId").Value()));

    // Simulation and the AI city feed are separately clocked. Do not use a
    // matching AI value as a replacement for an absent simulation reading.
    void CompareModeReadings(J view,J owner,int t,int seat,int frame,int scale,bool first,bool direct)
    {
        string stage=(direct?"SimulationModes":"NativeModes")+(first?"":"Repeat");
        void Fact(string key,string expected,string actual,string? status=null)=>
            CheckValue(stage,t,seat,0,frame,key,expected,actual,status);
        var meta=view.P("Meta");string sites=direct?"Settlements":"OwnSites";
        if(owner.I("ModeReadback")!=1 || !HasRows(owner,sites) || !HasRows(view,"Settlements") || scale<=0){
            Fact("Source","available","","Unavailable");return;
        }
        if(direct && !PublishedAt(owner.I("Frame"),frame)){Fact("Frame","bound","","OffClock");return;}
        if(owner.I("Seat")!=seat || seat<0 || meta.I("EmpireIndex")!=seat || t<=0 || meta.I("Turn")!=t ||
            frame<0 || meta.I("SandboxFrame")!=frame){Fact("Scope","bound","other");return;}
        var real=owner.List(sites).ToArray();var visible=view.List("Settlements").ToArray();
        if(!UniquePositive(real.Select(z=>z.P("Id").Value())) || !UniquePositive(visible.Select(z=>z.P("SettlementGuid").Value())) ||
            real.Any(z=>z.P("Id").ValueKind!=JsonValueKind.Number) || visible.Any(z=>z.P("SettlementGuid").ValueKind!=JsonValueKind.Number)){
            Fact("Roster","unique","ambiguous");return;
        }
        var ids=real.Where(z=>z.S("Status")=="City").Select(z=>z.P("Id").Value()).Order().ToArray();
        if(!ids.SequenceEqual(visible.Where(z=>z.S("Status")=="City").Select(z=>z.P("SettlementGuid").Value()).Order())){
            Fact("Roster","cities","different");return;
        }
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
        var era=view.P("EraAndCulture");var menu=era.P("AffinityTargets");
        string orientation=era.S("AffinityOrientation");
        string ability=orientation switch {"Builder"=>BuilderMode,"Scientist"=>ScientistMode,_=>""};
        bool hasMenu=!direct && !string.IsNullOrEmpty(ability) && ids.Length>0;
        if(hasMenu && (!LinkedCityMenu(menu,ability,seat,t,frame) ||
            !ids.SequenceEqual(menu.List("Targets").Select(z=>z.P("TargetId").Value()).Order()))){
            Fact("Targets","bound",menu.Known()?"different":"");hasMenu=false;
        }
        foreach(string id in ids){
            var site=real.Single(x=>x.P("Id").Value()==id);
            var city=visible.Single(x=>x.P("SettlementGuid").Value()==id);
            if(!ExactSite(site,city,width,height) || !direct && site.I("TileIndex")!=city.I("TileIndex")){
                Fact(id+".Site","bound","other");continue;
            }
            var modes=site.P("Modes");
            if(!modes.Known()){Fact(id+".Modes","observed","","Unavailable");continue;}
            foreach(string field in new[]{"Industry","Science"}){
                Fact(id+"."+field,ModeBool(modes.P("Flags").P(field)),ModeBool(city.P(field+"ModeActive")));
                if(!direct)continue;
                string code=field=="Industry"?"Production":field;
                var shown=city.At("LiveMeasures."+code+"NetAfterAffinityBonusesExact");
                var raw=modes.P(field);
                var amount=NativeDecimal(raw,scale);
                string label=id+"."+code+"Adjusted";
                if(amount is decimal n)Fact(label,Number(n),shown.D() is decimal value?Number(value):"");
                else Fact(label,"",shown.Value(),raw.D() is int.MinValue or int.MaxValue && !shown.Known()?"NativeSentinel":"Unavailable");
            }
            if(!hasMenu)continue;
            var info=modes.P(orientation);
            var q=menu.List("Targets").Single(x=>x.P("TargetId").Value()==id);
            string toggle=ModeBool(info.P("IsToggledOn"));
            Fact(id+".Switch",toggle,ModeBool(q.P("ToggledOn")));
            Fact(id+".Failures",info.S("Failures"),q.S("FailureFlags"));
            foreach(var (source,target,timed) in new[]{
                ("RemainingCooldownDuration","CooldownTurns",false),("CooldownDuration","CooldownDuration",false),
                ("ActiveDurationMinimum","ActiveDurationMinimum",false),("ActiveDurationMaximum","ActiveDurationMaximum",false),
                ("RemainingActiveDuration","ActiveTurnsRemaining",true),("RemainingMinimumActiveDuration","MinActiveLockTurns",true)}){
                var raw=info.P(source);var reported=q.P(target);
                if(raw.ValueKind!=JsonValueKind.Number || !raw.TryGetInt32(out var timer) || timed && toggle==""){
                    Fact(id+"."+target,"",reported.Value(),"Unavailable");continue;
                }
                if(timed && toggle=="off" || timer is <0 or int.MaxValue){
                    if(reported.Known())Fact(id+"."+target,"withheld","shown");
                    continue;
                }
                Fact(id+"."+target,raw.Value(),reported.ValueKind==JsonValueKind.Number?reported.Value():"");
            }
        }
    }
}
