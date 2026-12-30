using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record InvestorFixture(ActionWitness W,J Order,J Tool,SimulationWitness A,SimulationWitness B);

    // Synthetic projection. One selected quote, two different established sources
    // with equal value in a single city, and a pre-existing camp exploitation.
    static InvestorFixture InvestorExample(bool city=false,bool details=false,bool alternate=false)
    {
        const string definition="Extension_Base_Strategic03",kind="invest_resource_deposit",
            native="OrderResourceDepositInvestmentBuyout";
        DateTimeOffset Clock(bool last,int step)=>DateTimeOffset.UnixEpoch.AddMinutes(last?2:1).AddMilliseconds(step);
        const int camp=2097,town=71,id=2109,idx=46,territory=23,target=1372;
        string status=city?"City":"Camp";
        object Stock(int site,int amount)=>new{SettlementGuid=site,Frozen=false,LeechedResources=0,Value=amount};
        object District(int guid,int tile,bool extract)=>new{TileIndex=tile,Column=tile%76,Row=tile/76,
            DistrictGuid=guid,InactiveFlags="None",ExtractResource=extract?(bool?)true:null,
            DefinitionName=extract?definition:"Exploitation",ExtractorResourceName=extract?"Strategic03":null};
        object Option(int tile,int n,int area,bool extract)=>new{TileIndex=tile,DepositIndex=n,TerritoryIndex=area,
            Column=tile%76,Row=tile/76,ResourceName="Resource03",NormalizedResourceId="Strategic03",IsStrategic=true,
            AlreadyExtracted=extract,ExtractorDefinitionName=definition,ExtractionUnlocked=true};
        object Town(int owner,int pos,int districtArea,string type,object[] rows,object[] menu)=>new{
            SettlementGuid=owner,Status=type,TileIndex=pos,Column=pos%76,Row=pos/76,MainTerritoryIndex=districtArea,
            AttachedTerritoryIndices=new[]{districtArea},Districts=rows,DepositDevelopmentOptions=menu,
            LiveMeasures=new{ExactYields=new{Industry=11.55m,Population=0,StabilityTarget=40}}};
        var quote=new{OwnerEmpireIndex=0,ViewerEmpireIndex=0,DepositIndex=idx,TileIndex=target,Resource="Resource03",
            Outcome="BuildExtractorForMe",InfluenceCostExact=10,InfluenceCost=10,FailureFlags="None",AffinityFlags="None"};
        J Endpoint(bool last){
            int f=last?254:251,p=last?11:8;decimal influence=last?465.854m:475.854m;
            object[] home=!last && city?[]:[District(id,target,last)];
            object[] origins=city && last?[Stock(town,4),Stock(town,4),Stock(camp,3)]:[Stock(town,4),Stock(town,4)];
            object[] posts=!city && last?[Stock(camp,3)]:[];
            var current=Town(camp,1295,territory,status,home,[Option(target,idx,territory,last)]);
            var old=Town(town,16,2,"City",[District(110,11,true),District(111,12,true)],[Option(11,4,2,true),Option(12,5,2,true)]);
            return FlagJson(new{
                Meta=new{GameId="G",LoadId="L",EmpireIndex=0,EmpireGuid=56,IsAlive=true,Turn=29,WorldWidth=76,WorldHeight=43,
                    WorldWrap=true,SandboxFrame=f,SeatObservationSequence=last?43:41,CapturedAtUtc=Clock(last,3),
                    BridgeVersion="0.6.20",NumberOfMajorEmpires=4},
                UnavailableSections=Array.Empty<string>(),
                Settlements=new[]{current,old},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=target,Column=4,Row=18,TerritoryIndex=territory,
                    ResourceDepositIndex=idx,ResourceDepositName="Resource03",VisibilityState="LiveVisible",
                    VisibleDistrictGuid=last?(int?)id:null,DistrictName=last?definition:""}},
                    ExploredTerritories=new[]{new{TerritoryIndex=territory,OwnerEmpireIndex=0,SettlementGuid=camp,
                        SettlementStatus=status,SettlementCenterTileIndex=1295,IsOwnedByCity=city,
                        ExploredResourceDeposits=new[]{new{TileIndex=target,Column=4,Row=18,DepositIndex=idx,TerritoryIndex=territory,
                            OwnerEmpireIndex=0,ResourceName="Resource03",IsStrategic=true,DepositState="None",
                            ProvidedAccessCount=3,ExtractorStateKnown=true,HasExtractor=last,IsRansacked=false}}}}},
                Economy=new{FixedPointScale=1000,MoneyStock=773,MoneyStockExact=773,MoneyStockRaw=773000,
                    MoneyNetExact=238.2m,ResearchNetExact=119.4m,InfluenceStock=influence,InfluenceStockExact=influence,
                    InfluenceStockRaw=last?465854:475854,Resources=new[]{new{Name="Strategic03",MapResourceName="Resource03",
                        HasAppeared=true,IsDiscovered=true,IsStrategic=true,IsExtractionUnlocked=true,HaveGodAccess=false,
                        ProducedAccessCount=p,TotalAccessCountExact=p,TotalAccessCount=p,
                        Receipt=new{Cities=city?p:8,Outposts=!city&&last?3:0,Foreign=0,Spy=0,Leech=0,UnlockedBonusAccess=0,
                            GameDifficultyAccess=0,AccessesFromCities=origins,AccessesFromOutposts=posts}}}},
                EraAndCulture=new{AffinityOrientation="Merchant",CurrentEraIndex=2,EraStarsEarned=2,EraStarsRequired=7,
                    EraStars=new[]{new{DefinitionName="Fame_EraStar_Builder",Orientation="Builder",LocalizedName="Builder",
                        UnlockedLevel=0,MaxLevel=3,CurrentScoreExact=last?4:3,NextThresholdExact=10}},
                    PowerInvestor=new{ViewerEmpireIndex=0,Turn=29,CompletedInvestments=last?4:3,
                        FailureFlags=last?"ActionNotReady":"None",Deposits=last?Array.Empty<object>():new object[]{quote},
                        StockExact=last?0m:2.5m,Stock=last?0m:2.5m,ThresholdExact=2.5m,Threshold=2.5m,
                        InfluenceCostExact=10,InfluenceCost=10}}});
        }
        SimulationWitness Reference(bool last){
            int frame=last?254:251,stock=last?11000:8000;
            object Site(int n,int tile,int area,int produced)=>new{Id=n,Column=tile%76,Row=tile/76,Territory=area,
                Definition=definition,Inactive="None",Resource="Resource03",Ledger="Strategic03",
                LocalProduced=produced,DepositAmount=produced,Produced=stock,Access=stock};
            object Own(int n,int pos,int area,string label,object[] rows)=>new{Id=n,Column=pos%76,Row=pos/76,Status=label,
                Land=new{ReverseLinks=true,Territories=new[]{area}},Extractors=rows,UnlistedExtractors=Array.Empty<object>()};
            var actual=FlagJson(new{Seat=0,Frame=frame+1,EconomicReadback=1,ExtractorReadback=1,UnlistedExtractorReadback=1,
                SuspendedIdentityReadback=1,RegionReadback=1,Balances=new{Money=773000,Influence=last?465854:475854},
                Settlements=new[]{Own(camp,1295,territory,status,last?[Site(id,target,territory,3000)]:[]),
                                  Own(town,16,2,"City",[Site(110,11,2,4000),Site(111,12,2,4000)])}});
            var shot=FlagJson(new{Game="G",Load="L",One=1000,Tiles=3268,DetailSchema=3,Turn=29,Frame=frame,Revision=0,
                EconomicReadback=1,ExtractorReadback=1,UnlistedExtractorReadback=1,SuspendedIdentityReadback=1,
                BeganUtc=Clock(last,1),Utc=Clock(last,2),Seats=new[]{new{Seat=0,IsAlive=true,Simulation=actual}}});
            return new(29,0,frame,76,43,1000,actual,Digest(actual.GetRawText()),shot);
        }
        J start=Endpoint(false),finish=Endpoint(true);
        string review=InvestorReview(start.At("EraAndCulture.PowerInvestor"),FlagJson(quote));
        J request=alternate?FlagJson(new{op="invest",x=4,y=18}):FlagJson(new{ability="merchant_power_investor",x=4,y=18});
        J p0=FlagJson(new{tileIndex="1372",depositIndex="46",buyout="true",review});
        string site=city?" Own city 2097, extractor 2109.":
            " Own camp 2097, district 2109 changed from Exploitation to extractor. Camp source 0->3.";
        string extra=site+" Net readings F251->F254. Influence stock 475.854->465.854. Strategic03 produced access 8->11, total access 8->11.";
        string first="Extractor now visible at (4,18) · BuildExtractorForMe · use #4 · quoted 10 Influence. Observed net Money change 0.";
        string stars="\n- **[ERA STAR PROGRESS]**: Builder "+(char)96+"3 -> 4/10"+(char)96+" (need "+(char)96+"+6"+(char)96+
            " L0/3) | EraStars="+(char)96+"2/7"+(char)96+" (live anytime via "+(char)96+"view_panel(tab=\"cultures\")"+(char)96+").";
        string message=first+(details?extra:"")+stars;
        string body="SUCCESS: "+message+"\n- **Updated this turn** Influence=465.854";
        var ticket=FlagJson(new{ActionId="A",ActionType=kind,OrderType=native,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,IsTimeout=false,EngineFailureFlags=Array.Empty<string>(),FailureCode="",
            Succeeded=true,OutcomeKind=1,VerificationMessage=message});
        var action=new ActionWitness(29,0,1,9,254,kind,native,p0,request,start,finish,body,null){Primary=ticket};
        var order=FlagEdit(ticket,n=>{n["Turn"]=29;n["EmpireIndex"]=0;n["SubPhaseIndex"]=1;n["Round"]=9;
            n["Outcome"]="Applied";n["Parameters"]=JsonNode.Parse(p0.GetRawText());n["ToolCallId"]="A";n["ReceiptId"]="R";});
        var tool=FlagJson(new{Turn=29,EmpireIndex=0,Round=9,SubPhaseIndex=1,ToolName=alternate?"develop_deposit":"use_affinity",
            ProviderCallSequence=33,OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,
            ArgumentsJson=request.GetRawText(),ToolCallId="A",ReceiptId="R",
            Observation=new{Turn=29,EmpireIndex=0,GameId="G",LoadId="L",InputFrame=251,ReturnedFrame=254,
                ActionIds=new[]{"A"},Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
            Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=251,ReturnedFrame=254,InputObservation=41,
                ReturnedObservation=43,InputCapturedAtUtc=Clock(false,3),ReturnedCapturedAtUtc=Clock(true,3)}});
        return new(action,order,tool,Reference(false),Reference(true));
    }
    internal static void InvestorCampControls(Action<bool,string> check)
    {
        InvestorCityShiftControls(check);
        CampListingControls(check);
        var old=InvestorExample();var extended=InvestorExample(details:true);
        void Test(InvestorFixture f,string key,bool player=true,bool target=true,bool receipt=true,bool detail=false,
                  string? required=null,bool revised=false)
        {
            var t=new Trial(new TransitControl([f.Order],[f.Tool]));
            var w=f.W;
            var pre=FlagJson(new{SandboxFrame=251,Sha256=Digest(w.Before.GetRawText())});
            var post=FlagJson(new{SandboxFrame=254,Sha256=Digest(w.After.GetRawText())});
            t.revisions[(29,251)]=[f.A.Snapshot];t.revisions[(29,254)]=[f.B.Snapshot];
            if(revised){
                var selected=FlagEdit(f.B.Snapshot,o=>o["Revision"]=1);
                t.revisions[(29,254)]=[f.B.Snapshot,selected];f=f with{B=f.B with{Snapshot=selected}};
            }
            t.directByView[pre.S("Sha256")]=f.A;t.directByView[post.S("Sha256")]=f.B;
            void Gate(string stage,string field)=>t.checks.Add(new(stage,29,0,9,254,field,"Match","1","1"));
            Gate("ExecutionPair","op");Gate("OrderReceipt","op");Gate("OrderReceipt","execution");Gate("ActionFrames","bound");
            t.CheckInvestor(w,f.Order,f.Tool,0,1);
            var ev=t.DirectResult(w,pre,post,t.checks.ToArray());
            var results=t.checks.ToArray();
            bool Yes(string stage)=>results.Count(r=>r.Stage==stage && r.Status=="Match")==1;
            bool isCamp=w.Before.List("Settlements").First().S("Status")=="Camp";
            check(Yes("GameEffect")==player,"Camp.Player."+key);
            check((ev.State=="Match")==target && (required==null || ev.Evidence==required),"Camp.Native."+key);
            check(Yes("FeedbackFacts")==receipt,"Camp.Feedback."+key);
            check(Yes("InvestorDetail")==detail && (!receipt || !isCamp || detail ||
                results.Any(c=>c.Stage=="InvestorDetail" && c.Status=="CampAccessNotReported")),"Camp.Granularity."+key);
        }
        Test(old,"site",required:"OwnCampListedExtractorAndNativeBalances");
        Test(old,"two-asof",required:"OwnCampListedExtractorAndNativeBalances",revised:true);
        Test(extended,"extended",detail:true);
        Test(InvestorExample(alternate:true),"develop-selector");
        Test(InvestorExample(city:true),"city",required:"OwnNewExtractorAndNativeBalances");
        Test(InvestorExample(city:true,details:true),"city-details",required:"OwnNewExtractorAndNativeBalances");
        static JsonNode Home(JsonNode n)=>n["Settlements"]![0]!;
        static JsonNode Cell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
        static JsonNode Area(JsonNode n)=>n["Map"]!["ExploredTerritories"]![0]!;
        static JsonNode Deposit(JsonNode n)=>Area(n)["ExploredResourceDeposits"]![0]!;
        static JsonNode District(JsonNode n)=>Home(n)["Districts"]![0]!;
        static JsonNode Ledger(JsonNode n)=>n["Economy"]!["Resources"]![0]!;
        static JsonNode Receipt(JsonNode n)=>Ledger(n)["Receipt"]!;
        static JsonNode Meter(JsonNode n)=>n["EraAndCulture"]!["PowerInvestor"]!;
        static JsonNode Slot(JsonNode n)=>Home(n)["Extractors"]![0]!;
        static JsonNode Prev(JsonNode n)=>n["Settlements"]![1]!["Extractors"]!;
        void Reject(InvestorFixture row,string label)=>Test(row,label,false,false,false);
        InvestorFixture Player(InvestorFixture row,bool after,Action<JsonNode> edit)=>row with{W=after?
            row.W with{After=FlagEdit(row.W.After,edit)}:row.W with{Before=FlagEdit(row.W.Before,edit)}};
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("former-missing",n=>Home(n)["Districts"]=new JsonArray()),("former-type",n=>District(n)["DefinitionName"]="Extension_Other"),
            ("former-same-id-moved",n=>District(n)["Column"]=5),("former-site-other-id",n=>District(n)["DistrictGuid"]=2110),
            ("former-extractor",n=>District(n)["ExtractResource"]=true),("former-unknown",n=>District(n).AsObject().Remove("ExtractResource")),
            ("former-resource",n=>District(n)["ExtractorResourceName"]="Strategic03"),("former-inactive",n=>District(n)["InactiveFlags"]="Destroyed"),
            ("former-map-id",n=>Cell(n)["VisibleDistrictGuid"]=2109),("former-map-definition",n=>Cell(n)["DistrictName"]="Exploitation"),
            ("former-foreign",n=>Area(n)["OwnerEmpireIndex"]=1),("former-occupied",n=>Deposit(n)["HasExtractor"]=true),
            ("already-active",n=>Home(n)["DepositDevelopmentOptions"]![0]!["AlreadyExtracted"]=true),
            ("bad-quote",n=>Meter(n)["Deposits"]![0]!["MoneyGainExact"]=0),
            ("foreign-quote",n=>Meter(n)["Deposits"]![0]!["Outcome"]="BuildExtractorForOtherMajor"),
            ("wrong-stock",n=>{Meter(n)["StockExact"]=3;Meter(n)["Stock"]=3;}),
            ("hidden-uses",n=>Meter(n)["CompletedInvestments"]=null),("absent-prior-source",n=>Receipt(n)["AccessesFromOutposts"]=null),
            ("duplicate-before",n=>Home(n)["Districts"]!.AsArray().Add(District(n).DeepClone())),
            ("first-camp-source",n=>Receipt(n)["AccessesFromOutposts"]!.AsArray().Add(FlagNode(new{SettlementGuid=2097,Value=3,Frozen=false,LeechedResources=0})))
        })Reject(Player(old,false,edit),name);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("map-id",n=>Cell(n)["VisibleDistrictGuid"]=7),("fog",n=>Cell(n)["VisibilityState"]="ExploredFogged"),
            ("after-owner",n=>Area(n)["IsOwnedByCity"]=true),("after-not-camp",n=>Home(n)["Status"]="City"),
            ("center",n=>Area(n)["SettlementCenterTileIndex"]=1296),("main",n=>Home(n)["MainTerritoryIndex"]=26),
            ("not-linked",n=>Home(n)["AttachedTerritoryIndices"]=new JsonArray(24)),("mixed-land",n=>n["Settlements"]![1]!["AttachedTerritoryIndices"]=new JsonArray(23)),
            ("inactive",n=>District(n)["InactiveFlags"]="Suspended"),("after-ledger",n=>District(n)["ExtractorResourceName"]="Strategic04"),
            ("wrong-id",n=>District(n)["DistrictGuid"]=2110),("after-type",n=>District(n)["ExtractResource"]=false),
            ("drop-known",n=>Deposit(n)["ExtractorStateKnown"]=false),("absent-flag",n=>Deposit(n)["HasExtractor"]=null),
            ("ransacked",n=>Deposit(n)["IsRansacked"]=true),("unknown-state",n=>Deposit(n)["DepositState"]=""),
            ("different-provided",n=>Deposit(n)["ProvidedAccessCount"]=2),("wrong-deposit",n=>Deposit(n)["DepositIndex"]=45),
            ("no-option",n=>Home(n)["DepositDevelopmentOptions"]=new JsonArray()),("wrong-uses",n=>Meter(n)["CompletedInvestments"]=5),
            ("no-new-access",n=>Ledger(n)["ProducedAccessCount"]=8),("total-only",n=>Ledger(n)["ProducedAccessCount"]=10),
            ("god",n=>Ledger(n)["HaveGodAccess"]=true),("missing-receipt",n=>Ledger(n)["Receipt"]=null),
            ("foreign",n=>Receipt(n)["Foreign"]=1),("spy",n=>Receipt(n)["Spy"]=1),("leech",n=>Receipt(n)["Leech"]=1),
            ("unobserved-bonus",n=>Receipt(n)["UnlockedBonusAccess"]=null),("bonus",n=>Receipt(n)["GameDifficultyAccess"]=1),
            ("missing-camp-source",n=>Receipt(n)["AccessesFromOutposts"]=new JsonArray()),
            ("missing-city",n=>Receipt(n)["AccessesFromCities"]!.AsArray().RemoveAt(1)),
            ("extra-city",n=>Receipt(n)["AccessesFromCities"]!.AsArray().Add(Receipt(n)["AccessesFromCities"]![0]!.DeepClone())),
            ("equal-sum",n=>{var cities=Receipt(n)["AccessesFromCities"]!;cities[0]!["Value"]=3;cities[1]!["Value"]=5;}),
            ("one-vs-two",n=>{var cities=Receipt(n)["AccessesFromCities"]!;cities[0]!["Value"]=8;cities.AsArray().RemoveAt(1);}),
            ("wrong-post-owner",n=>Receipt(n)["AccessesFromOutposts"]![0]!["SettlementGuid"]=71),
            ("camp-frozen",n=>Receipt(n)["AccessesFromOutposts"]![0]!["Frozen"]=true),
            ("camp-leech",n=>Receipt(n)["AccessesFromOutposts"]![0]!["LeechedResources"]=1),
            ("city-frozen",n=>Receipt(n)["AccessesFromCities"]![0]!["Frozen"]=true),
            ("bad-net",n=>n["Economy"]!["InfluenceStockRaw"]=465855),("wrong-load",n=>n["Meta"]!["LoadId"]="X"),
            ("wrong-seat",n=>n["Meta"]!["EmpireIndex"]=1),("wrong-turn",n=>n["Meta"]!["Turn"]=30),
            ("partial",n=>n["UnavailableSections"]=new JsonArray("missing"))
        })Reject(Player(old,true,edit),name);
        Reject(Player(InvestorExample(city:true),false,n=>Home(n)["Districts"]!.AsArray().Add(
            JsonNode.Parse(old.W.Before.List("Settlements").First().List("Districts").First().GetRawText()))),"no-city-fallback");
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("pending",n=>n["PendingVerification"]=true),("many",n=>n["OrderRows"]=2),
            ("viewer",n=>n["EmpireIndex"]=2),("unverified",n=>n["VerifiedActions"]=0),
            ("tool-clock",n=>n["Delivery"]!["InputObservation"]=40),("tool-name",n=>n["ToolName"]="develop_deposit"),
            ("tool-action",n=>n["Observation"]!["ActionIds"]![0]="B")
        })Reject(old with{Tool=FlagEdit(old.Tool,edit)},name);
        Reject(old with{W=old.W with{Primary=FlagEdit(old.W.Primary,n=>n["PostOrderResponse"]="Invalid")}},"invalid");
        Reject(old with{W=old.W with{Primary=FlagEdit(old.W.Primary,n=>n["ObservedBuyout"]=new JsonObject())}},"competing-ticket");
        var bad=FlagEdit(old.W.Parameters,n=>n["review"]=Digest("other"));
        Reject(old with{W=old.W with{Parameters=bad},Order=FlagEdit(old.Order,n=>n["Parameters"]=JsonNode.Parse(bad.GetRawText()))},"review");
        static JsonNode FlagNode(object o)=>JsonSerializer.SerializeToNode(o)!;
        static SimulationWitness Native(SimulationWitness input,Action<JsonNode> edit){
            var changed=FlagEdit(input.Actual,edit);
            return input with{Actual=changed,NativeSha256=Digest(changed.GetRawText()),
                Snapshot=FlagEdit(input.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(changed.GetRawText()))};
        }
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("wrong-empire",n=>n["Seat"]=1),("frame",n=>n["Frame"]=254),("missing-reader",n=>n["ExtractorReadback"]=0),
            ("no-extractors",n=>Home(n)["Extractors"]=new JsonArray()),("before-status",n=>Home(n)["Status"]="City"),
            ("identity",n=>Slot(n)["Id"]=2110),("position",n=>Slot(n)["Column"]=5),("territory",n=>Slot(n)["Territory"]=24),
            ("facility",n=>Slot(n)["Definition"]="Extension_Base_Strategic04"),("resource",n=>Slot(n)["Resource"]="Resource04"),
            ("index",n=>Slot(n)["Ledger"]="Strategic04"),("hidden",n=>Slot(n)["Listed"]=false),("inactive",n=>Slot(n)["Inactive"]="Suspended"),
            ("local-deposit",n=>Slot(n)["DepositAmount"]=4000),("local-access",n=>Slot(n)["LocalProduced"]=2999),
            ("global",n=>Slot(n)["Produced"]=11001),("access",n=>Slot(n)["Access"]=12000),
            ("wrong-money",n=>n["Balances"]!["Money"]=772999),("wrong-influence",n=>n["Balances"]!["Influence"]=465853),
            ("overlap-land",n=>n["Settlements"]![1]!["Land"]!["Territories"]!.AsArray().Add(23)),
            ("no-reverse",n=>Home(n)["Land"]!["ReverseLinks"]=false),
            ("guard",n=>Home(n)["UnlistedExtractorGuard"]="ResourceClock"),("unlisted",n=>Home(n)["UnlistedExtractors"]!.AsArray().Add(Slot(n).DeepClone())),
            ("suspended",n=>Home(n)["SuspendedExtractorIdentity"]=new JsonArray()),
            ("old-id",n=>Prev(n)[1]!["Id"]=333),("old-missing",n=>Prev(n).AsArray().RemoveAt(1)),
            ("old-dup",n=>Prev(n)[1]!["Id"]=110),("old-local",n=>Prev(n)[1]!["LocalProduced"]=5000),
            ("old-split",n=>{Prev(n)[0]!["LocalProduced"]=3000;Prev(n)[1]!["LocalProduced"]=5000;}),
            ("source-switch",n=>Prev(n)[1]!["Territory"]=19),("old-moved",n=>Prev(n)[0]!["Column"]=8)
        })Test(old with{B=Native(old.B,edit)},"native-"+name,target:false);
        Test(old with{A=Native(old.A,n=>Home(n)["Extractors"]!.AsArray().Add(
            JsonNode.Parse(old.B.Actual.List("Settlements").First().List("Extractors").First().GetRawText())))},
            "target-already-listed",target:false);
        Test(old with{B=old.B with{NativeSha256=Digest("wrong")}},"digest",target:false);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("late",n=>n["Utc"]="1970-01-01T00:03:00Z"),("early",n=>n["BeganUtc"]="1970-01-01T00:00:00Z"),
            ("clock-load",n=>n["Load"]="other"),("revision",n=>n["Revision"]=2),("missing-source",n=>n["Seats"]=new JsonArray())
        })Test(old with{B=old.B with{Snapshot=FlagEdit(old.B.Snapshot,edit)}},name,target:false);
        foreach(var (f,find,replace) in new[]{(old,"Influence=465.854","Influence=465.855"),(old,"+6","+7"),
            (extended,"source 0->3","source 0->4"),(extended,"camp 2097","city 2097"),(extended,"8->11","8->12")}){
            string body=f.W.Body.Replace(find,replace);
            var changed=FlagEdit(f.Tool,n=>{n["Delivery"]!["BodyChars"]=body.Length;n["Delivery"]!["BodySha256"]=Digest(body);});
            Test(f with{W=f.W with{Body=body},Tool=changed},"false-detail-"+find.Length,receipt:false);
        }
        Test(old with{W=old.W with{Delivery="LastBatch"}},"no-next",receipt:false);
        Test(old with{Tool=FlagEdit(old.Tool,n=>n["Delivery"]!["BodySha256"]=Digest("miss"))},"unbound",receipt:false);
    }
}
