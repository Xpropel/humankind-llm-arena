using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void OpeningPaymentControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var town=JsonSerializer.SerializeToElement(new{SettlementGuid=1014,Status="Camp"});
        var d=JsonSerializer.SerializeToElement(new{AlreadyExtracted=false,DepositIndex=11,TileIndex=653,Column=45,Row=8,
            ResourceName="Resource01",ExtractorDefinitionName="Extension_Base_Strategic01",CatalogMatchCount=1,
            SimulationCatalogMatchCount=1,MoneyTotalExact=32m,InfluenceTotalExact=8m,PopulationCost=1,
            IsPlacementValid=true,ExtractionUnlocked=true,CanBuyWithMoney=false,CanAffordMoney=true,
            CanBuyWithInfluence=true,CanAffordInfluence=true,CanBuyWithPopulation=false,CanAffordPopulation=false,
            PurchaseChecks=new{SettlementStatus="Camp",Captured=false,MoneyOrder=true,InfluenceOrder=true,PopulationOrder=false,
                MoneyChannel=false,InfluenceChannel=true,PopulationChannel=false}});
        const string label="- **Deposit Development** cityId=1014 (Camp) | develop_deposit op=buyout only for a READY site with a permitted currency | ";
        const string key="(45,8) Resource01 Extension_Base_Strategic01 ";
        const string body="READY | buyout Money=no total=32 Influence=yes total=8 Population=no buyout=1";
        const string text=label+key+body;
        DepositLineProof? Line(J site,string content)=>ProveDepositLine(town,site,[content]);
        check(Line(d,text) is {Status:"Match",Roster:true,Currencies:["Influence"]},"42.prompt.proof");
        check(Line(d,text.Replace(label,"- **Deposit Development** (develop_deposit op=buyout or invest) ")) is
            {Status:"Match",Roster:false,Currencies:["Influence"]},"42.prompt.old-header");
        foreach(string removed in new[]{"1014","(Camp)","(45,8)","Resource01","Extension_Base_Strategic01","Money=no","total=32",
            "Influence=yes","total=8","Population=no","buyout=1","READY | "})
            check(Line(d,text.Replace(removed,"unverified"))==null,"42.prompt.removed."+removed);
        foreach(string k in new[]{"MoneyOrder","InfluenceOrder","MoneyChannel","InfluenceChannel","PopulationChannel","SettlementStatus"}){
            var bad=edit(d,n=>n["PurchaseChecks"]!.AsObject().Remove(k));
            check(Line(bad,text)==null,"42.prompt.missing."+k);
        }
        check(Line(edit(d,n=>n["CanBuyWithMoney"]=true),text)==null,"42.prompt.permission");
        check(Line(edit(d,n=>n["CanAffordInfluence"]=false),text)==null,"42.prompt.wallet");
        check(ProveDepositLine(town,d,[text,text])==null && Line(d,text+" | "+key+body)==null,"42.prompt.duplicate");
        var closed=edit(d,n=>{
            n["ExtractionUnlocked"]=false;n["CanBuyWithInfluence"]=false;n["PurchaseChecks"]!["InfluenceOrder"]=false;
            n["CatalogMatchCount"]=0;n["SimulationCatalogMatchCount"]=0;
            foreach(string k in new[]{"InfluenceTotalExact","MoneyTotalExact","MoneyTotalCost","InfluenceTotalCost","PopulationCost"})n[k]=null;
        });
        string unavailable=label+key+"LOCKED | buyout Money=no total=n/a Influence=no total=n/a Population=no buyout=n/a";
        check(Line(closed,unavailable) is {Status:"Match",Currencies:[]} &&
            Line(closed,unavailable.Replace("n/a","0"))==null,"42.prompt.unpriced-no-zero");
        var off=edit(closed,n=>n["PurchaseChecks"]!["MoneyOrder"]=false);
        string camp=unavailable.Replace("LOCKED","LOCKED[Status=Camp]")+
            " | Camp has no city production queue. Money and Population buyouts are unavailable.";
        check(Line(off,camp) is {Status:"Match",Roster:true,Currencies:[]} &&
            Line(off,camp.Replace(label,"- **Deposit Development** (develop_deposit op=buyout or invest) ")) is
                {Status:"Match",Roster:false,Currencies:[]},"56.camp.closed");
        foreach(string s in new[]{"Status=Camp","n/a","LOCKED","has no city production queue","unavailable.",
            "Population=no","cityId=1014","(45,8)","Resource01","Money=no","Influence=no"})
            check(Line(off,camp.Replace(s,"?"))==null,"56.camp.text-"+s);
        foreach(string k in new[]{"Captured","PopulationOrder","MoneyOrder","InfluenceOrder","PopulationChannel","MoneyChannel"})
            check(Line(edit(off,n=>n["PurchaseChecks"]![k]=true),camp)==null,"56.camp.bound-"+k);
        check(Line(off,camp+" | buyout Money=yes")==null && Line(off,camp+" | READY")==null,"56.camp.append");
    }
}
