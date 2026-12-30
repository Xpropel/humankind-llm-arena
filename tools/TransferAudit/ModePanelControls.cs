using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void ModePanelControls(Action<bool,string> verify)
    {
        var at=DateTimeOffset.UnixEpoch.AddDays(10);
        string head="[Panel input T7 E3 F500]\n[Panel page 1/1]\n## Era Stars & Culture Evolution Panel (Current Era `1`)\r\n"+
            "- **`use_affinity` Target Legality** (`Builder` — engine own-target/adjacency/sphere/cooldown/budget facts): builder_industry_mode | ready 1/1 | ";
        string line="cityId=757 / ready / minimum 1t / IndustryMode OFF at F500. Switch outcome unpreviewed / "+
            "city raw Ind=9/Sci=3/Money=3 / Same frame F500, current modifiers only | city before->after Ind=9->9/Sci=3->3 / "+
            "empire net Research=3/Money=-0.5 / City output can remain visible during diversion. Use empire net for the budget and the receipt for observed changes.";
        string page=head+line+"\r\n";
        J Report(string text,int returned=89,int from=500,string args="{\"tab\":\"cultures\"}")=>JsonSerializer.SerializeToElement(new{
            ToolName="view_panel",Succeeded=true,Turn=7,EmpireIndex=3,Round=6,ProviderCallSequence=80,ArgumentsJson=args,
            Delivery=new{Schema=1,InputFrame=500,ReturnedFrame=from,InputObservation=89,ReturnedObservation=returned,
                InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,BodyChars=text.Length,BodySha256=Digest(text)}});
        bool Invalid(string text)=>ReadModeMenu(Report(text),text,3,7,500)==null;
        var card=ReadModeMenu(Report(page),page,3,7,500)?.Single();
        verify(card is {State:"off",Stamped:true} && card.Amounts.SequenceEqual(new decimal?[]{9,3,3,9,9,3,3,3,-.5m}),"22.mode-menu.exact");
        verify(ReadModeMenu(Report(page),page.Replace("Money=3","Money=4"),3,7,500)==null &&
            ReadModeMenu(Report(page,returned:90),page,3,7,500)==null && ReadModeMenu(Report(page,from:501),page,3,7,500)==null &&
            ReadModeMenu(Report(page,args:"{\"tab\":\"cities\"}"),page,3,7,500)==null,"22.mode-menu.body-or-origin");
        verify(Invalid(page.Replace("T7 E3","T7 E2")) && Invalid(page.Replace("at F500","at F501")) &&
            Invalid(page.Replace("Same frame F500","Same frame F501")) && Invalid(page.Replace("1/1]","1/2]")) &&
            Invalid(page.Replace("IndustryMode OFF","ScienceMode OFF")) && Invalid(page.Replace("OFF","ON")),"22.mode-menu.ambiguous");
        verify(Invalid(head.Replace("ready 1/1","ready 2/2")+line+" · "+line) &&
            Invalid(page.Replace("9->9","9->NaN")) && Invalid(page+page) && Invalid(page.Replace("current modifiers only","forecast")),
            "22.mode-menu.duplicate-or-malformed");
        var output=new{Industry=9000,Science=3000,Money=3000};
        var actualCity=new{Id=757,Status="City",Column=2,Row=3,Output=output,
            Modes=new{Flags=new{Industry=false,Science=false},Industry=9000,Science=3000}};
        var site=new{Id=757,Status="City",Column=2,Row=3,Modes=new{Builder=new{IsToggledOn=false}},
            Measures=new{Industry=9000,Science=3000,Money=3000,ProductionNetBeforeAffinityBonus=9000,ScienceNetBeforeAffinityBonus=3000}};
        var actual=new{EconomicReadback=1,ModeReadback=1,Seat=3,Frame=501,Settlements=new[]{actualCity},
            Balances=new{ResearchRate=3000,EconomyRate=-500}};
        var seat=new{Seat=3,ModeReadback=1,Simulation=actual,ResearchNet=3000,MoneyNet=-500,OwnSites=new[]{site}};
        var sample=new{One=1000,ModeReadback=1,Seats=new[]{seat},Utc=at.AddSeconds(-1),BeganUtc=at.AddSeconds(-2),Revision=0};
        Check[] Read(string text,object context){
            checks.Clear();samples[(7,500)]=JsonSerializer.SerializeToElement(context);
            CheckModeMenu(Report(text),text,null);
            return checks.Where(c=>c.Stage is "CityModeToModel" or "CityModeProjection").ToArray();
        }
        var ok=Read(page,sample);
        verify(ok.Length==16 && ok.All(c=>c.Status=="Match"),"22.mode-menu.dual");
        verify(Read(page.Replace("9->9","9->12"),sample).Single(c=>c.Key.EndsWith(".AdjustedIndustry")).Status=="Mismatch" &&
            Read(page.Replace("Research=3","Research=0"),sample).Count(c=>c.Status=="Mismatch")==2 &&
            Read(page.Replace("Money=-0.5","Money=0"),sample).Count(c=>c.Status=="Mismatch")==2,"22.mode-menu.actual-amounts");
        verify(Read(page,sample with{Utc=at.AddSeconds(1),BeganUtc=at.AddMilliseconds(1)}).All(c=>c.Status!="Match") &&
            Read(page.Replace("cityId=757","cityId=758"),sample).Single().Status=="Mismatch","22.mode-menu.no-later-or-foreign");
        verify(Read(page,sample with{Seats=new[]{seat with{Simulation=actual with{Settlements=new[]{actualCity with{
            Modes=actualCity.Modes with{Flags=actualCity.Modes.Flags with{Industry=true}}}}}}}}).Single(c=>c.Key.EndsWith(".Mode")).Status=="Mismatch",
            "22.mode-menu.direct-state-conflict");
        string current=page.Replace("city raw Ind=9/Sci=3/Money=3","queue input Ind=9/city Sci=3/city Money=3");
        var baseRow=Read(current,sample);
        verify(baseRow.Length==18 && baseRow.All(c=>c.Status=="Match"),"62.menu-current");
        verify(Invalid(current.Replace(" / queue input Ind=", " / city raw Ind=9/Sci=3/Money=3 / queue input Ind=")) &&
            Invalid(current.Replace("/city Sci=","/Sci=")) && Invalid(current.Replace("input Ind=9","input Ind=-1.2001")),"62.menu-mixed");
        string flipped=current.Replace("Builder","Scientist").Replace("builder_industry_mode","scientist_science_mode")
            .Replace("IndustryMode OFF","ScienceMode ON").Replace("cityId=757 / ready /","cityId=757 / ready to switch off /")
            .Replace("queue input Ind=9/city Sci=3","queue input Ind=0/city Sci=15")
            .Replace("Sci=3->3","Sci=3->15").Replace("Research=3","Research=15");
        var converted=new{One=1000,ModeReadback=1,Utc=at.AddSeconds(-1),BeganUtc=at.AddSeconds(-2),Revision=0,Seats=new[]{new{Seat=3,ModeReadback=1,ResearchNet=15000,MoneyNet=-500,
            Simulation=actual with{Settlements=new[]{actualCity with{Modes=new{Flags=new{Industry=false,Science=true},Industry=9000,Science=15000}}},
                Balances=new{ResearchRate=15000,EconomyRate=-500}},
            OwnSites=new[]{new{Id=757,Status="City",Column=2,Row=3,Modes=new{Scientist=new{IsToggledOn=true}},
                Measures=site.Measures with{Industry=0,Science=15000}}}}}};
        var on=Read(flipped,converted);
        verify(on.Length==18 && on.All(c=>c.Status=="Match"),"62.menu-queue-zero");
        foreach(var (old,alter,expected) in new[]{("input Ind=0","input Ind=9",2),("city Sci=15","city Sci=3",2),
            ("before->after Ind=9","before->after Ind=6",2),("Sci=3->","Sci=5->",2),
            ("->15","->3",1),("->9","->0",1),("Money=3","Money=5",2)})
            verify(Read(flipped.Replace(old,alter),converted).Count(c=>c.Status=="Mismatch")==expected,"62.mutated-"+old);
        var labeled=flipped.Replace("city before->after Ind=9->9/Sci=3->15","city Ind (base=9, with affinity=9)/Sci (base=3, with affinity=15)");
        var updated=Read(labeled,converted);
        verify(updated.Length==18 && updated.All(r=>r.Status=="Match"),"76.mode-labeled");
        foreach(var (before,after,count) in new[]{("base=9","base=2",2),("base=3","base=7",2),
            ("affinity=9","affinity=5",1),("affinity=15","affinity=2",1)})
            verify(Read(labeled.Replace(before,after),converted).Count(c=>c.Status=="Mismatch")==count,"76.mode-"+before);
        verify(Invalid(labeled.Replace("base=9","future=9")) && Invalid(labeled.Replace("with affinity=15","with affinity=15.0001")) &&
            Invalid(labeled.Replace("Same frame F500","Same frame F501")),"76.mode-label-grammar");
        verify(Invalid(labeled.Replace("city Ind (base=","city before->after Ind=9->9/Sci=3->15 / city Ind (base=")) &&
            Invalid(labeled.Replace("queue input Ind=0/city Sci=15/city Money=3","city raw Ind=0/Sci=15/Money=3")),"76.mode-mixed");
        checks.Clear();samples.Remove((7,500));modeReceipts.Clear();
    }
}
