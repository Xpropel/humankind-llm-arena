using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void CompareNativeChoices(J v,J source,int t,int seat,int frame,bool primary,bool requirePopulation=false)
    {
        void Fact(string name,string origin,string shown,string? status=null)=>
            CheckValue(primary?"NativeCulture":"NativeCultureRepeat",t,seat,0,frame,name,origin,shown,status);
        var era=v.P("EraAndCulture");
        foreach(string key in new[]{"TotalCitiesPopulation","TotalArmiesPopulation"})
            if(requirePopulation && key=="TotalCitiesPopulation" &&
               ProjectionMeterIssue(source,key,v.P("Economy").P(key)) is {} problem)
                Fact(key,problem.Expected,problem.Seen,problem.State);
            else Fact(key,source.P(key).Value(),v.P("Economy").P(key).Value());
        foreach(var (raw,key) in new[]{
            ("NumberOfEraStars","EraStarsEarned"),("NumberOfEraStarsRequired","EraStarsRequired"),
            ("NumberOfLockedEraStars","LockedEraStarsCount"),("HasChosenNextFaction","HasChosenNextFaction")})
            Fact(key,source.P(raw).Value(),era.P(key).Value());
        var ui=source.P("DelayedUi");
        if(ui.Known())foreach(var (raw,key) in new[]{("NextFaction","NextFactionName"),("Confirmed","IsNextFactionConfirmed")}){
            string Mark(J x)=>x.Known()?(x.Value()==""?"cleared":x.Value()):"unknown";
            string a=Mark(ui.P(raw)),b=Mark(era.P(key));
            CheckValue(primary?"DelayedUI":"DelayedUIRepeat",t,seat,0,frame,key,a,b,
                a=="unknown" || b=="unknown"?"NoReading":a==b?"SameUnclocked":"UnclockedDifference");
        }
        bool known=source.P("Choices").ValueKind==JsonValueKind.Array;
        Fact("Catalog",known.ToString(),era.P("HasNextFactionCatalog").Value());
        var published=era.List("NextEraCultureOptions").ToArray();
        var options=source.List("Choices").ToArray();
        Fact("Options",options.Length.ToString(),published.Length.ToString());
        bool distinct=options.Select(x=>x.S("Name")).Distinct().Count()==options.Length;
        Fact("ChoicesUnique","1",distinct?"1":"0");
        if(!distinct)return;
        foreach(var entry in options){
            string title=entry.S("Name");var match=published.Where(x=>x.S("FactionName")==title).ToArray();
            Fact(title+".Option", "1",match.Length.ToString());
            if(title.Length==0 || match.Length!=1)continue;
            foreach(string field in new[]{"EraIndex","Status","Orientation"})
                Fact(title+"."+field,entry.P(field).Value(),match[0].P(field).Value());
            Fact(title+".Available",(entry.S("Status")=="Unlocked").ToString(),match[0].P("IsAvailable").Value());
        }
    }
}