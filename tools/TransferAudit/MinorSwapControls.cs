using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MinorSwapControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string kind="minor_treaty",order="OrderEnactTreatyMinorEmpire",chosen="MercenaryCharter",prior="ScienceCollaboration";
        int[] amounts=[144,287,287,287,574,574,574,1149,1149];
        J View(bool after){
            decimal influence=after?11512.758m:11799.758m,rate=after?1304.803m:1378.303m;
            var peer=new{MinorEmpireIndex=4,LiveTreatyQuotes=true,EnactedTreatiesKnown=true,EnactedTreatiesCount=3,
                EnactedTreaties=new[]{"OpenContact",after?chosen:prior,"ProfitSharing"},
                CurrentPermission=after?"TradeResources, RentArmy, NonAggression, AllowInvestment":"TradeResources, NonAggression, AllowInvestment",
                EnactTreatyFailures=MinorNames.Select(n=>n+"=None"),EnactTreatyCosts=amounts,EnactTreatyCostsExact=amounts,
                PatronageGroups=new[]{new{Level=0,Treaties=MinorNames[..1]},new{Level=1,Treaties=MinorNames[1..4]},
                    new{Level=2,Treaties=MinorNames[4..7]},new{Level=3,Treaties=MinorNames[7..]}}};
            return Data(new{Meta=new{EmpireIndex=1,Turn=147,NumberOfMajorEmpires=4,GameId="abc",LoadId="A",BridgeVersion="0.6.20",IsAlive=true,
                SeatObservationSequence=after?141:139,CapturedAtUtc=after?"2026-12-27T03:03:00Z":"2026-12-27T03:02:00Z",
                SandboxFrame=after?546:543,WorldWidth=76,WorldHeight=43},UnavailableSections=Array.Empty<string>(),
                Economy=new{InfluenceStock=influence,InfluenceStockExact=influence,InfluenceStockRaw=(int)(influence*1000),
                    MoneyStock=703.994m,MoneyStockExact=703.994m,MoneyStockRaw=703994,FixedPointScale=1000,ResearchNet=rate,ResearchNetExact=rate},
                Technology=new{ResearchNet=rate,ResearchNetExact=rate},Diplomacy=new{MinorTreatyNames=MinorNames,KnownMinorFactions=new[]{peer}}});
        }
        var primary=Data(new{ActionId="abc",OrderType=order,ActionType=kind,Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(147,1,1,51,546,kind,order,
            Data(new{minorEmpireIndex="4",treaty=chosen,treatyInfluence="287",replaces=prior}),
            Data(new{minorId=4,op="treaty",treaty=chosen}),View(false),View(true),"",null){Primary=primary};
        var c=ReadMinorChange(w);
        check(c is {Start.Active:25,End.Active:21,Start.Permission:41,End.Permission:43,Cost:287},"104.permission-and-membership");
        if(c==null)return;
        var core=MinorMessage(c);var full=core+MinorSummary(c);
        check(MinorReport(c,core)=="TreatyOnly" && MinorReport(c,full)=="Match" && MinorReport(c,full.Replace("\n","\r\n"))=="Match" &&
            full.Contains("Quoted=`287` Inf, Influence=11799.758 -> 11512.758.") && full.EndsWith("+1378.303->+1304.803/t`"),"104.complete");
        foreach(var text in new[]{full+core,full+"\nextra",full.Replace(chosen,prior),full.Replace(prior,"OpenContact"),
            full.Replace("minorId=4","minorId=5"),full.Replace("`287`","`288`"),full.Replace("Influence=11512.758","Influence=11225.758"),
            full.Replace("1304.803","1304.804"),full.Replace("11799.758","11799.75"),full.Replace("-> 11512.758","-> 11512.759")})
            check(MinorReport(c,text)=="Mismatch","104.text-"+Digest(text)[..8]);
        foreach(var test in new ActionWitness[]{
            w with{Primary=edit(primary,n=>n["PostOrderResponse"]="Rejected")},w with{Primary=edit(primary,n=>n["OrderType"]="PreFlightValidation")},
            w with{Args=edit(w.Args,n=>n["minorId"]=5)},w with{Args=edit(w.Args,n=>n["op"]="rent_army")},
            w with{Args=edit(w.Args,n=>n["treaty"]=prior)},w with{Args=edit(w.Args,n=>n["armyId"]=6036)},
            w with{Parameters=edit(w.Parameters,n=>n["replaces"]="ProfitSharing")},w with{Parameters=edit(w.Parameters,n=>n["treatyInfluence"]="288")}})
            check(ReadMinorChange(test)==null,"104.ticket-"+Digest(test.Primary.GetRawText()+test.Args.GetRawText()+test.Parameters.GetRawText())[..8]);
        foreach(var (k,act) in new (string,Action<JsonNode>)[]{
            ("name",n=>n["MinorEmpireIndex"]=5),("unconfirmed",n=>n["EnactedTreatiesKnown"]=false),
            ("count",n=>n["EnactedTreatiesCount"]=2),("duplicate",n=>n["EnactedTreaties"]![1]="OpenContact"),
            ("already",n=>n["EnactedTreaties"]![1]=chosen),("changed",n=>n["EnactedTreaties"]![2]="PrivilegedContract"),
            ("permission",n=>n["CurrentPermission"]="RentArmy"),("unknown",n=>n["CurrentPermission"]="Unknown"),
            ("ambiguous",n=>n["CurrentPermission"]="TradeResources, TradeResources"),("stale",n=>n["LiveTreatyQuotes"]=false),
            ("blocked",n=>n["EnactTreatyFailures"]![2]=chosen+"=Forbidden"),("extra",n=>n["EnactTreatyFailures"]!.AsArray().Add(chosen+"=None")),
            ("exact",n=>n["EnactTreatyCostsExact"]![2]=286),("legacy",n=>n["EnactTreatyCosts"]![2]=288),
            ("group",n=>n["PatronageGroups"]![1]!["Treaties"]![1]=prior),("level",n=>n["PatronageGroups"]![1]!["Level"]=0)})
            check(ReadMinorChange(w with{Before=edit(w.Before,n=>act(n["Diplomacy"]!["KnownMinorFactions"]![0]!))})==null,"104.offer-"+k);
        foreach(var (k,act) in new (string,Action<JsonNode>)[]{
            ("game",n=>n["Meta"]!["GameId"]="other"),("load",n=>n["Meta"]!["LoadId"]="other"),("actor",n=>n["Meta"]!["EmpireIndex"]=2),
            ("obs",n=>n["Meta"]!["SeatObservationSequence"]=139),("clock",n=>n["Meta"]!["SandboxFrame"]=543),
            ("time",n=>n["Meta"]!["CapturedAtUtc"]="2026-12-27T02:59:00Z"),("seed",n=>n["Meta"]!["WorldSeed"]=42),
            ("missing",n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy")),("money",n=>n["Economy"]!["MoneyStockRaw"]=0),
            ("counter",n=>n["Economy"]!["InfluenceStockRaw"]=11799758),("science",n=>n["Technology"]!["ResearchNetExact"]=1305),
            ("retained",n=>n["Diplomacy"]!["KnownMinorFactions"]![0]!["EnactedTreaties"]![1]=prior),
            ("ambiguous",n=>n["Diplomacy"]!["KnownMinorFactions"]!.AsArray().Add(n["Diplomacy"]!["KnownMinorFactions"]![0]!.DeepClone()))})
            check(ReadMinorChange(w with{After=edit(w.After,act)})==null,"104.frames-"+k);
        SimulationWitness Native(bool end){
            int f=end?546:543;int science=end?1304803:1378303;
            var link=new{Viewer=1,Minor=4,ActiveMask=end?21:25,PermissionMask=end?43:41};
            var s=new{Seat=1,Frame=f+1,EconomicReadback=1,ScienceOfferReadback=1,LawReadback=1,CivicOfferReadback=1,MinorTreatyReadback=1,
                MinorTreaties=new{Viewer=1,Relations=new[]{link}},Science=new{Rate=science},
                Balances=new{Money=703994,Influence=end?11512758:11799758,ResearchRate=science}};
            return new(147,1,f,76,43,1000,Data(s),"digest",Data(new{DetailSchema=3,EconomicReadback=1,
                ScienceOfferReadback=1,CivicOfferReadback=1,MinorTreatyReadback=1,Seats=new[]{new{Seat=1,Simulation=s}}}));
        }
        var a=Native(false);var b=Native(true);
        string Grade(SimulationWitness x,SimulationWitness y)=>DirectMinorExchange(w,x,y).State;
        check(Grade(a,b)=="Match" && MinorSchema(a.Snapshot)==1 && MinorSchema(Data(new{}))==0,"104.actual");
        check(MinorSchema(edit(a.Snapshot,n=>n["MinorTreatyReadback"]=2))<0 &&
            MinorSchema(edit(a.Snapshot,n=>n.AsObject().Remove("MinorTreatyReadback")))<0 &&
            MinorSchema(edit(a.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["MinorTreatyReadback"]=3))<0,"104.version");
        SimulationWitness Legacy(SimulationWitness q)=>q with{Actual=edit(q.Actual,n=>{
            n.AsObject().Remove("MinorTreatyReadback");n.AsObject().Remove("MinorTreaties");
        })};
        check(Grade(Legacy(a),Legacy(b))=="ContextOnly" && Grade(Legacy(a),b)=="Unavailable","104.legacy-wallet");
        check(Grade(a,b with{Viewer=2})=="Unavailable" && Grade(a,b with{Frame=549})=="Unavailable" &&
            Grade(a,b with{Scale=100})=="Unavailable","104.scoping");
        foreach(var (k,act,state) in new (string,Action<JsonNode>,string)[]{
            ("missing",n=>n["MinorTreaties"]=null,"Unavailable"),("actor",n=>n["MinorTreaties"]!["Viewer"]=2,"Unavailable"),
            ("target",n=>n["MinorTreaties"]!["Relations"]![0]!["Minor"]=5,"Unavailable"),
            ("patron",n=>n["MinorTreaties"]!["Relations"]![0]!["Viewer"]=2,"Unavailable"),
            ("mask",n=>n["MinorTreaties"]!["Relations"]![0]!["ActiveMask"]=1024,"Unavailable"),
            ("repeated",n=>n["MinorTreaties"]!["Relations"]!.AsArray().Add(n["MinorTreaties"]!["Relations"]![0]!.DeepClone()),"Unavailable"),
            ("treaty",n=>n["MinorTreaties"]!["Relations"]![0]!["ActiveMask"]=25,"Mismatch"),
            ("permission",n=>n["MinorTreaties"]!["Relations"]![0]!["PermissionMask"]=41,"Mismatch"),
            ("cash",n=>n["Balances"]!["Money"]=0,"Mismatch"),("science",n=>n["Science"]!["Rate"]=1378303,"Mismatch"),
            ("rate",n=>n["Balances"]!["ResearchRate"]=1378303,"Mismatch"),("influence",n=>n["Balances"]!["Influence"]=11799758,"Mismatch")})
            check(Grade(a,b with{Actual=edit(b.Actual,act)})==state,"104.native-"+k);
    }
}