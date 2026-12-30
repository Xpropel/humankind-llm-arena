using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void TradePageControls(Action<bool,string> check)
    {
        var at=DateTimeOffset.UnixEpoch.AddDays(2);
        string raw="[Panel input T11 E2 F166]\n[Panel page 1/1]\n## Trade | T11 | E2\r\n"+
            "### External trade | licenses held in both directions\r\n#### E3 | Road=Active | Flags=None\r\n"+
            "- Link upkeep | Current=15.933/t | Base=20.8/t | AddType=25.771/t\r\n"+
            "- Resource14 Tea (luxury) | Bought=0 Sold=0 Shared=0 Avail=1 Affordable=0 Price=30 Buy=None Cancel=InvalidAmountSelected\r\n"+
            "- Resource16 Dye (luxury) | Bought=1 Sold=0 Shared=0 Avail=3 Affordable=0 Price=15 Buy=None Cancel=None | delivering `1/1` copies (native) active=[]\r\n";
        J Record(string text,int target=3,int returned=166)=>JsonSerializer.SerializeToElement(new{
            ToolName="view_panel",EmpireIndex=2,Turn=11,Round=6,OrderRows=0,Succeeded=true,
            ArgumentsJson=JsonSerializer.Serialize(new{tab="trade",targetId=target.ToString()}),
            Delivery=new{Schema=1,InputFrame=166,ReturnedFrame=returned,InputObservation=33,ReturnedObservation=33,
                InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,BodyChars=text.Length,BodySha256=Digest(text)}});
        var tool=Record(raw);
        const string market="### External trade | licenses held in both directions\r\n";
        const string outbound="#### Exports -> E3 (2 route(s))\r\n",incoming="#### Imports <- E3 (1 route(s))\r\n";
        string pair=raw.Replace(market,outbound+incoming+market).Replace("Bought=0 Sold=0","Bought=0 Sold=2");
        check(BuyerPage(Record(pair),pair,2,11,166,3) is {Items:[{Bought:0,Sold:2},{Bought:1,Sold:0}]},"171.trade-headings");
        string sales=pair.Replace("Bought=1 Sold=0","Bought=0 Sold=0").Replace(" | delivering `1/1` copies (native) active=[]","");
        check(BuyerPage(Record(sales),sales,2,11,166,3)==null && TradeTerms(Record(sales),sales,2,11,166,3) is
            {Status:"Active",Items:[{Bought:0,Sold:2},{Bought:0}]},"171.sales-only");
        foreach(string status in new[]{"None","Suspended"}){
            var inactive=pair.Replace("Road=Active","Road="+status);
            check(BuyerPage(Record(inactive),inactive,2,11,166,3)==null &&
                TradeTerms(Record(inactive),inactive,2,11,166,3)?.Status==status,"171.not-active-"+status);
        }
        int serial=0;
        foreach(var (from,to) in new[]{("Exports -> E3","Exports -> E2"),("Imports <- E3","Imports <- E1"),
           ("Exports -> E3","E3"),("E3 (2 route(s))","E3 (x route(s))"),(outbound,outbound+outbound),
           (outbound,"#### E3 | Road=Active | Flags=None\r\n"),(outbound,"#### E4 | Road=Active | Flags=None\r\n"),
           ("Sold=2","Sold=2 Sold=0"),("Sold=2","Sold=-2"),("Sold=2","Sold=99999999999999"),("Active","Activex"),
           ("Road=Active","Road=Active | Road=None"),("1/1`","2/1`"),("- Resource14","  - Resource14"),
           ("Exports","E999"),("#### E3 |"," #### E3 |"),("Trade | T11","Trade | T13"),("#### E3 |","#### E4 |")}){
            var malformed=pair.Replace(from,to);
            check(malformed!=pair && TradeTerms(Record(malformed),malformed,2,11,166,3)==null,"171.market-alter-"+(++serial));
        }
        check(BuyerPage(tool,raw,2,11,166,3) is {Current:15.933m,Base:20.8m,Items:[{Bought:0,Delivered:null},{Bought:1,Delivered:1}]},
            "63.panel.observed");
        check(BuyerPage(tool,raw+" ",2,11,166,3)==null && BuyerPage(Record(raw,2),raw,2,11,166,3)==null &&
            BuyerPage(Record(raw,3,165),raw,2,11,166,3)==null,"63.panel.identity");
        foreach(var (s,bad) in new[]{("T11 E2 F166","T11 E3 F166"),("1/1]","1/2]"),("#### E3 ","#### E31 "),
            ("Road=Active","Road=Suspended"),("15.933/t","15.9331/t"),("Base=20.8","Base=-20.8"),
            ("Resource14","Resource16"),("1/1`","1/2`"),("Shared=0","Shared=1"),("delivering","guessing")}){
            string text=raw.Replace(s,bad);
            check(BuyerPage(Record(text),text,2,11,166,3)==null,"63.panel.excludes-"+s);
        }
        var link=new{Buyer=2,Seller=3,Maintenance=20800,BaseMaintenance=20800,DiversifiedMaintenance=15933,
            Items=new[]{new{Code="Resource14",Name="Luxury14",Licensed=0,Delivered=0},new{Code="Resource16",Name="Luxury16",Licensed=1000,Delivered=1000}}};
        var sim=new{BuyerReadback=1,MaintenanceReadback=1,Seat=2,Frame=167,BuyerLedger=new[]{link}};
        var snap=new{One=1000,Utc=at.AddSeconds(-1),BeganUtc=at.AddSeconds(-2),Revision=0,Seats=new[]{new{Seat=2,Simulation=sim}}};
        Check[] Read(string text,object value){
            checks.Clear();samples[(11,166)]=JsonSerializer.SerializeToElement(value);
            CheckBuyerPage(Record(text),text,null);
            return checks.Where(c=>c.Stage=="BuyerToModel").ToArray();
        }
        check(Read(raw,snap).Count(c=>c.Status=="Match")==5,"63.panel.five");
        foreach(var (s,value) in new[]{("15.933/t","15.93/t"),("20.8/t","15.933/t"),
            ("1/1`","0/1`")}){
            check(Read(raw.Replace(s,value),snap).Count(c=>c.Status=="Mismatch")==1,"63.panel.changed-"+s);
        }
        check(Read(raw.Replace("Bought=1","Bought=2").Replace("1/1`","1/2`"),snap).Count(c=>c.Status=="Mismatch")==1,"63.panel.changed-order");
        check(Read(raw,snap with{Utc=at.AddSeconds(1),BeganUtc=at.AddMilliseconds(1)}).All(c=>c.Status!="Match"),"63.panel.early");
        checks.Clear();samples.Remove((11,166));
    }
}