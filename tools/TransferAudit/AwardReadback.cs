using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int AwardSchema(J record)
    {
        bool missing=record.P("StarReadback").ValueKind==JsonValueKind.Undefined;
        if(!missing && (record.I("StarReadback")!=1 || record.I("DetailSchema")!=3 || record.I("PersonalReadback")!=1))return -1;
        bool Blocks(J obj,string name){
            if(missing)return obj.P("StarReadback").ValueKind==JsonValueKind.Undefined &&
                obj.P(name).ValueKind==JsonValueKind.Undefined;
            return obj.I("StarReadback")==1 && obj.P(name).ValueKind is JsonValueKind.Null or JsonValueKind.Object;
        }
        foreach(var owner in record.List("Seats")){
            var sim=owner.P("Simulation");
            if(!Blocks(owner,"StarTargets") || sim.Known() && !Blocks(sim,"StarAwards"))return -1;
        }
        return missing?0:1;
    }

    // Compare against two separate sources. Projection values cannot supply a reward.
    // Timed observations are selected before entering this routine, independently of their values.
    void CompareAwards(J view,J owner,int t,int seat,int frame,int scale,bool initial,bool simulation)
    {
        string stage=(simulation?"SimulationStars":"NativeStars")+(initial?"":"Repeat");
        void Check(string key,string expected,string actual,string? status=null)=>
            CheckValue(stage,t,seat,0,frame,key,expected,actual,status);
        string Pretty(J v)=>v.D() is decimal n?Number(n):"";
        string Fixed(J v,bool price=true)=>scale>0 && v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out int raw) &&
            raw>int.MinValue && raw<int.MaxValue && (!price || raw>=0) ?Number(raw/(decimal)scale):"";
        var data=owner.P(simulation?"StarAwards":"StarTargets");
        if(owner.I("StarReadback")!=1 || !data.Known() || scale<=0){Check("Rows","observed","","Unavailable");return;}
        if(simulation && !PublishedAt(owner.I("Frame"),frame)){Check("Frame",(frame+1L).ToString(),owner.P("Frame").Value(),"OffClock");return;}
        var meta=view.P("Meta");var era=view.P("EraAndCulture");
        if(data.I("Viewer")!=seat || owner.I("Seat")!=seat || meta.I("EmpireIndex")!=seat ||
            meta.I("Turn")!=t || meta.I("SandboxFrame")!=frame || t<=0 || frame<0 || seat<0 ||
            data.I("Era")<0 || era.I("CurrentEraIndex")!=data.I("Era")){
            Check("Scope","same viewer era turn and frame","mismatch","Mismatch");return;
        }
        bool Set(J x,string key,string id){
            var rows=x.List(key).ToArray();
            return x.P(key).ValueKind==JsonValueKind.Array && rows.Length<=128 &&
                rows.All(v=>v.S(id).Length is >0 and <=96 && v.S(id).All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')) &&
                rows.Select(v=>v.S(id)).Distinct(StringComparer.OrdinalIgnoreCase).Count()==rows.Length;
        }
        if(!Set(data,"Rows","Name")){Check("Rows","unambiguous source","","InvalidSource");return;}
        if(!Set(era,"EraStars","DefinitionName")){Check("Rows","unambiguous player list","","Mismatch");return;}
        var a=data.List("Rows").ToArray();var b=era.List("EraStars").ToDictionary(x=>x.S("DefinitionName"));
        Check("Rows",a.Length.ToString(),b.Count.ToString(),a.Length==0 && b.Count==0?"EmptySet":null);
        foreach(var row in a){
            string name=row.S("Name");
            void Item(string field,string native,string player)=>Check(name+"."+field,native,player);
            if(!b.TryGetValue(name,out var shown)){Item("Definition",name,"");continue;}
            int count=row.I("Count"),level=row.I("Unlocked");
            if(count<1 || count>32 || level<0 || level>count){Check(name,"valid source","","InvalidSource");continue;}
            Item("Orientation",row.S("Orientation"),shown.S("Orientation"));
            Item("Levels",count.ToString(),shown.P("MaxLevel").Value());
            Item("Unlocked",level.ToString(),shown.P("UnlockedLevel").Value());
            Item("Score",Fixed(row.P("Score"),false),Pretty(shown.P("CurrentScoreExact")));
            if(level<count)Item("Target",Fixed(row.P("Target")),Pretty(shown.P("NextThresholdExact")));
            else if(shown.P("NextThresholdExact").Known() || shown.P("NextThreshold").Known())Item("Target","complete","unexpected");
            if(!simulation)continue;
            if(level<count){
                string gain=Fixed(row.P("Reward"));
                Item("Payout",gain,Pretty(shown.P("FameRewardExact")));
                Item("BeforeBonus",Fixed(row.P("BaseReward")),Pretty(shown.P("CurrentRewardBeforeFameBonusExact")));
                if(gain!="" && !shown.B("FameRewardKnown"))Item("Known","true","unknown");
                if(gain=="" && (shown.B("FameRewardKnown") || shown.P("FameRewardExact").Known()))Item("Known","unknown","unexpected");
            }else if(shown.B("FameRewardKnown") || new[]{"FameRewardExact","FameReward","CurrentRewardBeforeFameBonusExact",
                "CurrentRewardBeforeFameBonus"}.Any(k=>shown.P(k).Known()))Item("Payout","complete","unexpected");
            var thresholds=row.List("Goals").ToArray();
            var targets=shown.List("AllThresholdsExact").ToArray();
            if(thresholds.Length!=count || row.P("History").ValueKind!=JsonValueKind.Array ||
                !row.List("History").Select(x=>x.I("Level")).SequenceEqual(Enumerable.Range(1,level)) ||
                row.List("History").Any(x=>x.I("Turn")<0 || x.I("Turn")>t)){
                Check(name+".History","valid source","","InvalidSource");continue;
            }
            if(targets.Length!=count)Item("GoalCount",count.ToString(),targets.Length.ToString());
            for(int i=0;i<count;i++)
                Item($"Goal{i+1}",Fixed(thresholds[i]),i<targets.Length?Pretty(targets[i]):"");
            var earned=shown.List("EarnedTiers").ToArray();
            if(earned.Any(x=>x.I("Level")<=0 || x.I("Level")>level) || earned.Select(x=>x.I("Level")).Distinct().Count()!=earned.Length){
                Item("History","unique earned tiers","unexpected");continue;
            }
            foreach(var paid in row.List("History")){
                int k=paid.I("Level");var found=earned.SingleOrDefault(x=>x.I("Level")==k);
                Item($"Earned{k}",Fixed(paid.P("Fame")),Pretty(found.P("UnlockedRewardExact")));
                Item($"EarnedTurn{k}",paid.P("Turn").Value(),found.P("UnlockTurn").Value());
            }
        }
    }
}
