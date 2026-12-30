using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ExtractorControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string item="Extension_Base_Luxury",kind="buyout_available_construction",op="OrderBuyoutAvailableConstruction";
        const string hash="63F08D714F6AA0D0EADB993B8C144996E1F01EEC776157896114925C60C7DAC9";
        J Jx(object v)=>JsonSerializer.SerializeToElement(v);
        var raw=new{DepositIndex=43,TileIndex=1337,Column=45,Row=17,TerritoryIndex=45,ResourceName="Resource16",
            NormalizedResourceId="Luxury16",IsStrategic=false,ExtractorDefinitionName=item,ExtractionUnlocked=true,
            IsInSettlementCatalog=true,CatalogMatchCount=1,SimulationCatalogMatchCount=1,IsAvailable=true,IsPlacementValid=true,
            FailureFlags="None",FullFailureFlags="None",PlacementFailureFlags="None",AlreadyExtracted=false,
            InfluenceInstantCost=0,InfluenceBuyoutCost=9,InfluenceTotalCost=9,InfluenceTotalExact=9,MoneyInstantCost=0,
            MoneyBuyoutCost=33,MoneyTotalCost=33,MoneyTotalExact=33,PopulationInstantCost=0,PopulationCost=1,
            CanAffordInfluence=true,CanAffordMoney=false,CanAffordPopulation=false,CanBuyWithMoney=false,
            CanBuyWithInfluence=true,CanBuyWithPopulation=false};
        var district=new{DistrictGuid=933,DefinitionName=item,TileIndex=1337,Column=45,Row=17,InactiveFlags="None",ExtractResource=true};
        J View(bool post)=>Jx(new{
            Meta=new{EmpireIndex=3,Turn=6,WorldWidth=76,WorldHeight=48,GameId="g",LoadId="l",SeatObservationSequence=post?298:297,
                SandboxFrame=post?1067:1064},UnavailableSections=Array.Empty<string>(),
            Economy=new{MoneyStockRaw=12000,MoneyStockExact=12,InfluenceStockRaw=post?9000:18000,
                InfluenceStockExact=post?9:18,FixedPointScale=1000,
                Resources=new[]{new{Name="Luxury16",MapResourceName="Resource16",IsDiscovered=true,IsExtractionUnlocked=true,
                    IsStrategic=false,ProducedAccessCount=post?3:0,TotalAccessCount=post?3:0,TotalAccessCountExact=post?3:0}}},
            Settlements=new[]{new{SettlementGuid=926,Status="Camp",TileIndex=1189,Column=49,Row=15,
                DepositDevelopmentOptions=new[]{raw with{AlreadyExtracted=post,IsPlacementValid=!post}},
                Districts=post?new[]{district}:[]}},
            Map=new{HexTilesIncluded=true,ExploredTerritories=new[]{new{TerritoryIndex=45,OwnerEmpireIndex=3,
                SettlementGuid=926,SettlementCenterTileIndex=1189}},
                ExploredHexTiles=new[]{new{TileIndex=1337,Column=45,Row=17,TerritoryIndex=45,
                    VisibilityState=post?"LiveVisible":"ExploredFogged",DistrictName=post?item:"",
                    VisibleDistrictGuid=post?933:(int?)null,ResourceDepositIndex=43,ResourceDepositName="Resource16"}}}});
        var receipt=Jx(new{ActionType=kind,ActionId="site",OrderType=op,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),ObservedBuyout=new{
                ActionId="site",GameId="g",LoadId="l",ViewerEmpireIndex=3,Turn=6,SettlementGuid=926,ConstructionId=34,
                DefinitionName=item,TileIndex=1337,OrderType=op,OrderCurrencyType="Influence",HasBeenBuyWith="Influence",
                MoneyPaidExact=0,InfluencePaidExact=9,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"}});
        var w=new ActionWitness(6,3,1,12,1067,kind,op,
            Jx(new{review=hash,settlementGuid="926",constructibleName=item,tileIndex="1337",currency="Influence"}),
            Jx(new{op="buyout",cityId="926",currency="Influence",item,x=45,y=17}),View(false),View(true),"",null){Primary=receipt};
        check(DepositReview(Jx(raw),3,6,"926","Influence").Same(hash),"31.extractor-review");
        var bound=edit(w.Before,x=>x["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["PurchaseChecks"]=
            JsonSerializer.SerializeToNode(new{SettlementStatus="Camp",Captured=false,MoneyOrder=true,InfluenceOrder=true,
                PopulationOrder=false,MoneyChannel=false,InfluenceChannel=true,PopulationChannel=false}));
        J SiteIn(J v)=>v.List("Settlements").Single().List("DepositDevelopmentOptions").Single();
        string Current(J v)=>DepositReview(SiteIn(v),3,6,"926","Influence");
        string updated=Current(bound);
        var attached=w with{Before=bound,Parameters=edit(w.Parameters,x=>x["review"]=updated)};
        check(updated!=hash && updated.Length==64 && ExtractorOrder(attached)!=null && ExtractorOrder(w with{Before=bound})==null,
            "40.new-purchase-proof");
        foreach(string field in new[]{"SettlementStatus","Captured","MoneyOrder","InfluenceOrder","PopulationOrder",
            "MoneyChannel","InfluenceChannel","PopulationChannel"}){
            var changed=edit(bound,x=>x["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["PurchaseChecks"]![field]=null);
            check(Current(changed)!=updated && ExtractorOrder(attached with{Before=changed})==null,"40.changed."+field);
            if(field is "InfluenceChannel" or "InfluenceOrder" or "SettlementStatus")
                check(ExtractorOrder(attached with{Before=changed,Parameters=edit(w.Parameters,x=>x["review"]=Current(changed))})==null,
                    "40.lost."+field);
        }
        var c=ExtractorOrder(w);
        check(c is {Place:"926",Tile:1337,PaidInfluence:9,PaidCash:0,Resource:"Luxury16",Last:{Facility:"933",Total:3,Own:3}},
            "31.extractor-payment-and-site");
        if(c==null)return;
        var rawDistrict=Jx(new{Id=933,Column=45,Row=17,Territory=45,Definition=item,Inactive="None",Resource="Resource16",
            Ledger="Luxury16",LocalProduced=3000,DepositAmount=3000,Produced=3000,Access=3000});
        var info=new{Id=926,Column=49,Row=15,Status="Camp",Extractors=new[]{rawDistrict}};
        J Player(bool exists,J district=default)=>Jx(new{Seat=3,Frame=exists?1068:1065,ExtractorReadback=1,EconomicReadback=1,
            Settlements=new[]{info with{Extractors=exists?[district.Known()?district:rawDistrict]:[]}}});
        J Header(J actor)=>Jx(new{DetailSchema=3,ExtractorReadback=1,EconomicReadback=1,Seats=new[]{new{Simulation=actor}}});
        SimulationWitness Sample(bool exists,J district=default){
            var actor=Player(exists,district);
            return new(6,3,exists?1067:1064,76,48,1000,actor,Digest(actor.GetRawText()),Header(actor));
        }
        var simA=Sample(false);var simB=Sample(true);
        check(ConfirmExtractor(simA,simB,c,w.Before,w.After).State=="Match","31.new-native-site");
        check(ConfirmExtractor(simA,simB with{Actual=Jx(new{EconomicReadback=1})},c,w.Before,w.After).State=="ContextOnly",
            "31.legacy-no-credit");
        check(ExtractorSchema(Jx(new{}))==0 && ExtractorSchema(simA.Snapshot)==1 &&
            ExtractorSchema(edit(simA.Snapshot,n=>n["ExtractorReadback"]=2))<0 &&
            ExtractorSchema(edit(simA.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["ExtractorReadback"]=2))<0 &&
            ExtractorSchema(edit(simA.Snapshot,n=>n.AsObject().Remove("ExtractorReadback")))<0,"31.schema");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("guid",n=>n["Id"]=932),("position",n=>n["Row"]=18),("area",n=>n["Territory"]=46),
            ("definition",n=>n["Definition"]="Extension_Base_Industry"),("inactive",n=>n["Inactive"]="Blocked"),
            ("resource",n=>n["Resource"]="Resource15"),("ledger",n=>n["Ledger"]="Luxury15"),
            ("district-yield",n=>n["LocalProduced"]=null),("deposit-amount",n=>n["DepositAmount"]=int.MinValue),
            ("total",n=>n["Access"]=2000),("production",n=>n["Produced"]=4000)})
            check(ConfirmExtractor(simA,Sample(true,edit(rawDistrict,change)),c,w.Before,w.After).State!="Match","31.sim-"+key);
        check(!DistinctFacilities(Jx(info with{Extractors=[rawDistrict,rawDistrict]}),76,48) &&
            !DistinctFacilities(Jx(new{Id=926}),76,48) && !DistinctFacilities(Jx(info),44,48),"31.sim-site-ambiguity");
        check(AlignFacility(Jx(info),c.Initial.Home,w.Before.P("Economy"),76,48,1000)=="Mismatch" &&
            AlignFacility(Jx(info),c.Last.Home,w.After.P("Economy"),76,48,500)=="Mismatch","31.sim-old-site-or-scale");

        foreach(var (key,mutate) in new (string,Action<JsonNode>)[]{
            ("seat",n=>n["ViewerEmpireIndex"]=2),("turn",n=>n["Turn"]=7),("load",n=>n["LoadId"]="other"),
            ("id",n=>n["ActionId"]="other"),("location",n=>n["TileIndex"]=1338),("settlement",n=>n["SettlementGuid"]=927),
            ("primary",n=>n["OrderCurrencyType"]="Money"),("method",n=>n["HasBeenBuyWith"]="Money"),
            ("cash",n=>n["MoneyPaidExact"]=null),("influence",n=>n["InfluencePaidExact"]=-1),
            ("population",n=>n["PopulationInvested"]=3),("completed",n=>n["Completed"]=false),
            ("completion",n=>n["CompletionMoneyPaidExact"]=1),("failure",n=>n["FailureFlags"]="Other")})
            check(ExtractorOrder(w with{Primary=edit(receipt,n=>mutate(n["ObservedBuyout"]!))})==null,"31.ticket-"+key);
        foreach(var (key,mutate) in new (string,Action<JsonNode>)[]{
            ("clock",n=>n["Meta"]!["SandboxFrame"]=1064),("sequence",n=>n["Meta"]!["SeatObservationSequence"]=297),
            ("balance",n=>n["Economy"]!["InfluenceStockRaw"]=8999),("money",n=>n["Economy"]!["MoneyStockExact"]=0),
            ("owner",n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=2),
            ("city",n=>n["Map"]!["ExploredTerritories"]![0]!["SettlementGuid"]=757),
            ("guid",n=>n["Settlements"]![0]!["Districts"]![0]!["DistrictGuid"]=934),
            ("district",n=>n["Settlements"]![0]!["Districts"]![0]!["InactiveFlags"]="Ransacked"),
            ("hidden",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),
            ("deposit",n=>n["Map"]!["ExploredHexTiles"]![0]!["ResourceDepositIndex"]=44),
            ("resource",n=>n["Economy"]!["Resources"]![0]!["MapResourceName"]="Resource15"),
            ("total",n=>n["Economy"]!["Resources"]![0]!["TotalAccessCount"]=0),
            ("produced",n=>n["Economy"]!["Resources"]![0]!["ProducedAccessCount"]=null),
            ("extracted",n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["AlreadyExtracted"]=false)})
            check(ExtractorOrder(w with{After=edit(w.After,mutate)})==null,"31.site-"+key);
        check(ExtractorOrder(w with{Args=edit(w.Args,n=>n["x"]=46)})==null,"31.different-coordinate");
        check(ExtractorOrder(w with{Parameters=edit(w.Parameters,n=>n["review"]="stale")})==null,"31.stale");
        check(ExtractorOrder(w with{Before=edit(w.Before,n=>n["Settlements"]![0]!["DepositDevelopmentOptions"]![0]!["MoneyTotalCost"]=34)})==null,"31.other-quote");
        var head=ExtractorPayment(c);var full=head+ExtractorNote(c,1064,1067);
        check(ExtractorReport(c,head,1064,1067)==null,"31.original-payment");
        check(ExtractorReport(c,full,1064,1067)==true && full.Contains("districtId=933") && full.Contains("produced access 0 -> 3"),"31.full");
        foreach(var (from,to) in new[]{("0 Money","1 Money"),("9 Influence","8 Influence"),("45,17","45,16"),
            ("933","934"),("F1067","F1066"),("produced access 0","produced access 1"),("total access 0","total access 2")})
            check(ExtractorReport(c,full.Replace(from,to),1064,1067)==false,"31.delivery-"+from);
        var jobRows=new[]{new{WorkplaceType="Food",AssignedPopulation=1,MaxSlots=5},new{WorkplaceType="Industry",AssignedPopulation=2,MaxSlots=7},
            new{WorkplaceType="Money",AssignedPopulation=0,MaxSlots=5},new{WorkplaceType="Science",AssignedPopulation=2,MaxSlots=5}};
        var jobs=Jx(new{SettlementGuid=746,Status="City",ObservedConstructionQueueLength=1,Workplaces=jobRows,
            UiInputs=new{AssignedPopulation=5},Districts=new[]{district},
            ConstructionQueue=new[]{new{QueueIndex=0,DefinitionName="Extension_Base_Food",ConstructionId=27,BuyoutMoneyExact=497,
                BuyoutPopulationExact=4,Presentation=new{FailureFlags="None",Frozen=false,MoneyAllowed=true,MoneyAffordable=false,
                    InfluenceAllowed=false,PopulationAllowed=true,PopulationButtonVisible=true,PopulationAffordable=true}}}});
        var startCity=edit(jobs,n=>n["Districts"]=new JsonArray());
        var paidCity=c with{Place="746",PaidCash=53,PaidInfluence=0,Currency="Money",
            Initial=c.Initial with{Home=startCity,Money=117,Influence=165.037m},Last=c.Last with{Home=jobs,Money=64,Influence=165.037m}};
        string entry=ExtractorPayment(paidCity)+ExtractorNote(paidCity,315,321);
        string second="\nOwn cityId=746 F315 -> F321 | Treasury 117 -> 64 Money. Other changes may be included.";
        string log=entry+" Later cityId=746 F321 | Jobs assigned/slots Food 1/5, Industry 2/7, Money 0/5, Science 2/5 | "+
            "Head [0] Extension_Base_Food Flags=None Frozen=False MoneyPrice=497 MoneyAffordable=False Treasury=64.0 PopulationPrice=4 PopulationAffordable=True."+
            second+"\n- **Updated this turn** Money=64";
        bool Good(string text)=>CityExtractorReceipt(paidCity,"131",text,315,321);
        check(Good(log) && !Good(entry) && ExtractorReport(paidCity,log,315,321)==false,"89.combined-strict");
        foreach(var s in new[]{"53 Money","0 Influence","45,17","933","produced access 0","total access 0","Money 117",
            "cityId=746 F321","Food 1/5","Industry 2/7","Money 0/5","Science 2/5","Extension_Base_Food","Flags=None","Frozen=False",
            "MoneyPrice=497","MoneyAffordable=False","Treasury=64.0","PopulationPrice=4","PopulationAffordable=True",
            "F315 -> F321","Treasury 117","Updated this turn","Money=64"})
            check(log.Contains(s) && !Good(log.Replace(s,"?")),"89.incorrect-"+s);
        foreach(string extra in new[]{second," districtId=123"," produced access 0"," total access 5"," Later cityId=1",
            " Treasury 11"," Observed Luxury25"," Native payment 200"," Jobs assigned/slots unknown"," MoneyPrice=2"})
            check(!Good(log+"\n"+extra),"89.duplicate-"+extra.Trim());
        check(!Good(log.Replace(second,"")) && !Good(log.Replace(second,"\nUnknown"+second)) &&
            !Good(log.Replace(entry,ExtractorPayment(paidCity))) && !CityExtractorReceipt(paidCity,"0",log,315,321),"89.incomplete");
        check(!CityExtractorReceipt(paidCity with{Last=paidCity.Last with{Home=edit(jobs,n=>n["Workplaces"]![1]!["AssignedPopulation"]=3)}},"131",log,315,321) &&
            !CityExtractorReceipt(paidCity with{Last=paidCity.Last with{Home=edit(jobs,n=>n["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=490)}},"131",log,315,321) &&
            !CityExtractorReceipt(paidCity with{Last=paidCity.Last with{Home=edit(jobs,n=>n["Districts"]![0]!["DistrictGuid"]=934)}},"131",log,315,321),
            "89.no-stale-city");
    }
}
