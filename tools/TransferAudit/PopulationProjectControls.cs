using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void PopulationProjectControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int sequence=0;
        void Test(bool ok)=>check(ok,"118.population.project."+(++sequence));
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        const string name="Extension_Trial",part="EmpireWideConstructionParticipation_"+name;
        const string native="OrderBuyoutConstructionWithPopulationAt",kind="buyout_construction";
        var project=new{DefinitionName=name,Status="Finished",BuyOutType="Population",FailureFlags="None",
            PopulationBoughtOutPaidExact=2.0m};
        object? nil=null;
        var tag=new{ActionId="A",GameId="G",LoadId="L",ViewerEmpireIndex=1,Turn=9,SettlementGuid=45,
            ConstructionId=67,DefinitionName=part,TileIndex=nil,OrderType=native,OrderCurrencyType=nil,Project=project,
            HasBeenBuyWith=nil,MoneyPaidExact=nil,InfluencePaidExact=nil,PopulationInvested=2,
            CompletionMoneyPaidExact=nil,CompletionPopulationInvestedExact=nil,HasBeenBoughtOut=nil,Completed=nil,FailureFlags=nil};
        J ticket=Data(new{ActionId="A",ActionType=kind,Succeeded=true,IsTimeout=false,OrderType=native,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=nil,EngineFailureFlags=nil,OutcomeKind=1,ObservedBuyout=tag});
        J cmd=Data(new{settlementGuid="45",currency="Population",constructionId="67",constructionIndex="0"});
        J args=Data(new{cityId="45",index=0,mode="pop"});
        J View(bool pre){
            var m=new{IsAlive=true,WorldSeed=nil,Turn=9,EmpireIndex=1,GameId="G",LoadId="L",WorldWidth=10,WorldHeight=5,
                SandboxFrame=pre?40:43,SeatObservationSequence=pre?17:18,
                CapturedAtUtc=pre?"2026-12-01T12:00:03Z":"2026-12-01T12:00:05Z"};
            var button=new{FailureFlags="None",Frozen=false,PopulationAllowed=true,PopulationAffordable=true,
                PopulationButtonVisible=true,MoneyAllowed=false,InfluenceAllowed=false};
            var q0=new{DefinitionName=part,ConstructionId=67,QueueIndex=0,Category="EmpireWideConstructionParticipation",
                TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",BuyoutPopulationExact=2m,
                ProductionCostExact=123.75m,InvestedProductionExact=31m,Presentation=button};
            var q1=new{DefinitionName="Extension_B",ConstructionId=70,QueueIndex=pre?1:0,TargetTileIndex=34,
                TargetColumn=4,TargetRow=3,BuyoutPopulationExact=1m,Presentation=button};
            var parent=new{DefinitionName=name,ParticipationDefinitionName=part,Status="InConstruction",IsFrozen=false,
                EmpireIndex=1,ParticipantsObserved=true,ParticipatingSettlementGuids=new[]{45},IsAllocated=true,
                VisibleSiteOnly=false,TileIndex=12,CostExact=123.75m,InvestedExact=31m};
            var district=new{DistrictGuid=30,TileIndex=12,Column=2,Row=1,InactiveFlags="None",ExtractResource=false,
                DistrictType=pre?"Exploitation":"Extension",DefinitionName=pre?"Exploitation":name};
            var hex=new{VisibilityState="LiveVisible",VisibleDistrictGuid=pre?nil:30,DistrictName=pre?"":name,
                TileIndex=12,Column=2,Row=1,TerritoryIndex=0};
            var territory=new{SettlementGuid=45,SettlementCenterTileIndex=11,TerritoryIndex=0,OwnerEmpireIndex=1};
            var map=new{HexTilesIncluded=true,ExploredTerritories=new[]{territory},ExploredHexTiles=new[]{hex}};
            int n=pre?7:5;
            var pop=new{ExactYields=new{Population=n},Growth=new{Net=pre?1m:2m},QueuedPopulation=0,InvestedPopulation=0};
            var jobs=new[]{"Food","Industry","Money","Science"}.Select((key,i)=>new{WorkplaceType=key,MaxSlots=10,
                AssignedPopulation=i==0?n:0}).ToArray();
            var city=new{SettlementGuid=45,Status="City",Name="Riverton",Column=1,Row=1,TileIndex=11,
                ObservedConstructionQueueLength=pre?2:1,ConstructionQueue=pre?new object[]{q0,q1}:new object[]{q1},
                Population=n*1.0m,QueuedPopulation=0,LiveMeasures=pop,Districts=new[]{district},Workplaces=jobs,
                UiInputs=new{AssignedPopulation=n}};
            var balance=new{FixedPointScale=1000,MoneyStockRaw=14000,MoneyStockExact=14,InfluenceStockRaw=9000,InfluenceStockExact=9};
            return Data(new{Meta=m,Settlements=new[]{city},Map=map,Economy=balance,UnavailableSections=Array.Empty<string>(),
                WondersAndProjects=new{EmpireWideConstructions=pre?new object[]{parent}:Array.Empty<object>()}});
        }
        SimulationWitness Native(bool pre){
            var totals=new{Project=name,Participation=part,Status="InConstruction",Tile=12,Seat=1,VerifiedSlot=true,
                Cost=123750,Invested=31000};
            var root=new{Observed=totals,Contributors=new[]{45}};
            var head=new{Id=67,Definition=part,Shared=true,Placed=false,Row=-1,Column=-1,Cost=int.MaxValue,Invested=0};
            var tail=new{Id=70,Definition="Extension_B",Shared=false,Placed=true,Row=3,Column=4};
            var construction=new{Count=pre?2:1,Items=pre?new object[]{head,tail}:new object[]{tail}};
            int n=pre?7000:5000;
            var census=new{Viewer=1,City=45,Population=n,Queued=0,Invested=0};
            var city=new{Status="City",Id=45,Column=1,Row=1,Output=new{Population=n},PopulationLedger=census,Construction=construction};
            var sim=Data(new{Seat=1,Frame=pre?41:44,PopulationReadback=1,EconomicReadback=1,ProjectReadback=1,
                Settlements=new[]{city},Projects=pre?new object[]{root}:Array.Empty<object>(),Balances=new{Money=14000,Influence=9000}});
            return new(9,1,pre?40:43,10,5,1000,sim,Digest(sim.GetRawText()));
        }
        string text="SUCCESS: Native project completion confirmed for Extension_Trial via "+part+
            " in settlement 45. Native payment 2 Population. Later cityId=45 F43 | "+
            "Jobs assigned/slots Food 5/10, Industry 0/10, Money 0/10, Science 0/10 | "+
            "Head [0] Extension_B Flags=None Frozen=False PopulationPrice=1 PopulationAffordable=True.\n"+
            "  - *Affected City Shifts vs previous observation `[L2.4]`*: Riverton: Pop `7->5`, FoodNet `+1.0->+2.0/t`";
        var w=new ActionWitness(9,1,1,4,43,kind,native,cmd,args,View(true),View(false),text,null){Primary=ticket};
        var a=Native(true);var b=Native(false);
        PeopleExtensionControls(check,edit,w,a,b);
        var p=ReadPopulationProject(w);
        Test(p!=null);
        if(p==null)return;
        Test(p.Paid==2 && p.Before==7 && p.After==5 && p.Tile==12 && p.District=="30");
        Test(ProjectLocation(w,p));Test(NativePopulationProject(w,a,b,p));Test(ProjectBody(w,p));
        Test(ProjectBody(w with{Body=text.Replace("\n","\r\n")},p));
        JsonNode C(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode Q(JsonNode x)=>C(x)["ConstructionQueue"]![0]!;
        JsonNode Parent(JsonNode x)=>x["WondersAndProjects"]!["EmpireWideConstructions"]![0]!;
        JsonNode Cell(JsonNode x)=>x["Map"]!["ExploredHexTiles"]![0]!;
        JsonNode Asset(JsonNode x)=>C(x)["Districts"]![0]!;
        JsonNode Tag(JsonNode x)=>x["ObservedBuyout"]!;
        JsonNode Project(JsonNode x)=>Tag(x)["Project"]!;
        foreach(var altered in new ActionWitness[]{
            w with{Seat=3},w with{Frame=42},w with{T=11},w with{Order="other"},w with{Kind="buyout_available_construction"},
            w with{Args=edit(args,x=>x["cityId"]=44)},w with{Args=edit(args,x=>x["index"]=2)},
            w with{Args=edit(args,x=>x["mode"]="money")},w with{Args=edit(args,x=>x["available"]=true)},
            w with{Parameters=edit(cmd,x=>x["constructionId"]="66")},w with{Parameters=edit(cmd,x=>x["currency"]="Money")}})
            Test(ReadPopulationProject(altered)==null);
        foreach(Action<JsonNode> editTicket in new Action<JsonNode>[]{
            x=>x["IsTimeout"]=true,x=>x["PostOrderResponseValue"]=0,x=>x["OutcomeKind"]=0,
            x=>Tag(x)["ActionId"]="B",x=>Tag(x)["LoadId"]="other",x=>Tag(x)["SettlementGuid"]=54,
            x=>Tag(x)["OrderType"]="OrderBuyoutConstructionAt",x=>Tag(x)["ViewerEmpireIndex"]=3,x=>Tag(x)["TileIndex"]=12,
            x=>Tag(x)["InfluencePaidExact"]=1,x=>Tag(x)["MoneyPaidExact"]=0,x=>Tag(x)["PopulationInvested"]=1,
            x=>Tag(x)["CompletionPopulationInvestedExact"]=2,x=>Project(x)["PopulationBoughtOutPaidExact"]=2.1m,
            x=>Project(x)["Status"]="InConstruction",x=>Project(x)["DefinitionName"]="Extension_G",
            x=>Project(x)["BuyOutType"]="Money",x=>Project(x)["FailureFlags"]="Failure",x=>Project(x)["NewCharge"]=1})
            Test(ReadPopulationProject(w with{Primary=edit(ticket,editTicket)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["WorldSeed"]=9,x=>x["Meta"]!["SandboxFrame"]=44,
            x=>x["Meta"]!["SeatObservationSequence"]=18,x=>x["Meta"]!["CapturedAtUtc"]="2026-12-01T13:00:00Z",
            x=>x["UnavailableSections"]!.AsArray().Add("Map"),x=>Q(x)["Presentation"]!["PopulationAllowed"]=false,
            x=>Q(x)["Presentation"]!["PopulationAffordable"]=false,x=>Q(x)["TargetTileIndex"]=12,
            x=>Q(x)["InvestedProductionExact"]=0,x=>Parent(x)["IsAllocated"]=false,x=>Parent(x)["CostExact"]=100,
            x=>Parent(x)["VisibleSiteOnly"]=true,x=>Parent(x)["ParticipatingSettlementGuids"]!.AsArray().Add(48),
            x=>x["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray().Add(Parent(x).DeepClone()),
            x=>C(x)["Population"]=7.5m,x=>C(x)["LiveMeasures"]!["ExactYields"]!["Population"]=5})
            Test(ReadPopulationProject(w with{Before=edit(w.Before,change)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["GameId"]="unknown",x=>x["Economy"]!["InfluenceStockRaw"]=9001,x=>x["Economy"]!["MoneyStockExact"]=10,
            x=>C(x)["QueuedPopulation"]=1,x=>C(x)["LiveMeasures"]!["InvestedPopulation"]=1,x=>Q(x)["ConstructionId"]=71,
            x=>C(x)["ObservedConstructionQueueLength"]=0,x=>C(x)["Population"]=6,x=>Asset(x)["DefinitionName"]="Exploitation",
            x=>x["WondersAndProjects"]!["EmpireWideConstructions"]=null})
            Test(ReadPopulationProject(w with{After=edit(w.After,change)})==null);
        bool ValidSite(ActionWitness v)=>ReadPopulationProject(v) is {} selected && ProjectLocation(v,selected);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Cell(x)["VisibilityState"]="ExploredFogged",x=>Cell(x)["Column"]=1,x=>Cell(x)["TerritoryIndex"]=2,
            x=>x["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=2,x=>Asset(x)["DistrictGuid"]=31,
            x=>Asset(x)["DistrictType"]="Unknown",x=>Asset(x)["InactiveFlags"]="Blocked",x=>Asset(x)["ExtractResource"]=true,
            x=>x["Map"]!["ExploredHexTiles"]!.AsArray().Add(Cell(x).DeepClone()),x=>C(x)["Districts"]!.AsArray().Add(Asset(x).DeepClone())}){
            Test(!ValidSite(w with{Before=edit(w.Before,change)}));Test(!ValidSite(w with{After=edit(w.After,change)}));
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Seat"]=0,x=>x["PopulationReadback"]=0,x=>x["ProjectReadback"]=0,x=>x["Frame"]=60,
            x=>C(x)["Output"]!["Population"]=1000,x=>C(x)["PopulationLedger"]!["Queued"]=1000,
            x=>C(x)["PopulationLedger"]!["Invested"]=1000,x=>C(x)["Construction"]!["Items"]![0]!["Id"]=11,
            x=>x["Balances"]!["Money"]=13000,x=>x["Balances"]!["Influence"]=1000}){
            Test(!NativePopulationProject(w,a with{Actual=edit(a.Actual,change)},b,p));
            Test(!NativePopulationProject(w,a,b with{Actual=edit(b.Actual,change)},p));
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Projects"]![0]!["Observed"]!["Cost"]=int.MaxValue,x=>x["Projects"]![0]!["Observed"]!["Invested"]=0,
            x=>x["Projects"]![0]!["Observed"]!["VerifiedSlot"]=false,x=>x["Projects"]![0]!["Observed"]!["Seat"]=2,
            x=>x["Projects"]![0]!["Observed"]!["Tile"]=15,x=>x["Projects"]![0]!["Contributors"]!.AsArray().Add(50),
            x=>x["Projects"]!.AsArray().Add(x["Projects"]![0]!.DeepClone()),x=>C(x)["Construction"]!["Items"]![0]!["Shared"]=false})
            Test(!NativePopulationProject(w,a with{Actual=edit(a.Actual,change)},b,p));
        foreach(string field in new[]{"Extension_Trial","settlement 45","payment 2","F43","Food 5/10","Extension_B","Flags=None",
            "PopulationAffordable=True","Riverton","7->5","[L2.4]"})
            Test(!ProjectBody(w with{Body=text.Replace(field,"other")},p));
        Test(!ProjectBody(w with{Body=text+"\nNative payment 1 Population."},p));
        Test(!ProjectBody(w with{Body=text+"\nPop `7->3`"},p));
        const string receipt="Own cityId=45 F40 -> F43 | Project district (2,1) Extension_Trial districtId=30 | "+
            "Completed participation constructionId=67 | Queue 2 -> 1 next=70 | Observed population 7 -> 5.";
        ActionWitness Full(string extra)=>w with{Body=text.Replace("\n","\n"+extra+"\n")};
        Test(ProjectDetails(w,p)==null);
        Test(ProjectDetails(Full(receipt),p)==true && ProjectBody(Full(receipt),p));
        var noAlert=Full(receipt) with{Body=text.Split('\n')[0]+"\n"+receipt};
        Test(ProjectHeadline(noAlert,p));Test(ProjectDetails(noAlert,p)==true);
        Test(ProjectAlert(noAlert,p)==null && ProjectRates(noAlert,p)==null && !ProjectBody(noAlert,p));
        var measured=noAlert with{
            Before=edit(noAlert.Before,x=>{
                var y=C(x)["LiveMeasures"]!["ExactYields"]!;y["Industry"]=105;y["StabilityTarget"]=77;
            }),
            After=edit(noAlert.After,x=>{
                var y=C(x)["LiveMeasures"]!["ExactYields"]!;y["Industry"]=95;y["StabilityTarget"]=99;
            })};
        const string rates="City rates cityId=45 F40 -> F43 | Food net/t 1 -> 2 | Industry/t 105 -> 95 | Stability target (%) 77 -> 99.";
        var withRates=measured with{Body=measured.Body+"\n"+rates};
        var measuredProject=ReadPopulationProject(withRates);
        Test(measuredProject!=null);
        if(measuredProject!=null){
            Test(ProjectRates(withRates,measuredProject)==true && ProjectBody(withRates,measuredProject));
            Test(ProjectBody(withRates with{Body=withRates.Body.Replace("\n","\r\n")},measuredProject));
            Test(!ProjectBody(withRates,p));
            foreach(string key in new[]{"cityId=45","F40","F43","Food net/t","1 -> 2","Industry/t","105","95","Stability target (%)","77","99"})
                Test(!ProjectBody(withRates with{Body=measured.Body+"\n"+rates.Replace(key,"wrong")},measuredProject));
            foreach(string suffix in new[]{rates,"Food net/t","City rates","Affected City Shifts","Native payment 4 Population."})
                Test(!ProjectBody(withRates with{Body=withRates.Body+"\n"+suffix},measuredProject));
            Test(!ProjectBody(withRates with{Body=withRates.Body.Replace(receipt+"\n","")},measuredProject));
            Test(!ProjectBody(withRates with{Body=withRates.Body.Replace("Native payment 2","Native payment 4")},measuredProject));
            Test(!ProjectBody(withRates with{Body=withRates.Body.Replace("Industry/t","\rIndustry/t")},measuredProject));
        }
        foreach(string partKey in new[]{"cityId=45","F40","F43","(2,1)","Extension_Trial","districtId=30","constructionId=67",
            "2 -> 1","next=70","7 -> 5","Own cityId","Completed participation","Project district","Observed population","Queue"}){
            var changed=Full(receipt.Replace(partKey,"other"));
            Test(ProjectDetails(changed,p)==false);Test(!ProjectBody(changed,p));
        }
        Test(ProjectDetails(Full(receipt+"\n"+receipt),p)==false);
        Test(ProjectDetails(Full(receipt+"\n next=88"),p)==false);
        Test(ProjectDetails(Full("\n"+receipt),p)==false);
        Test(ProjectDetails(Full(receipt+"?"),p)==false);
        Test(ProjectDetails(Full(receipt) with{Body=Full(receipt).Body.Replace("\n","\r\n")},p)==true);
        foreach(string fragment in new[]{"Own cityId=","Project district ","districtId=","Completed participation ",
            "constructionId="," | Queue "," next=","Observed population "})
            Test(ProjectDetails(Full(fragment),p)==false);
        // Bind on the matched parent and child fields. Artificial wonders do not
        // follow the same naming convention as a religious site.
        J Wonder(J value)=>JsonSerializer.Deserialize<J>(value.GetRawText().Replace(part,"Extension_TrialParticipation"));
        var variant=w with{Primary=Wonder(w.Primary),Before=Wonder(w.Before),Body=w.Body.Replace(part,"Extension_TrialParticipation")};
        var alternate=ReadPopulationProject(variant);
        Test(alternate!=null && ProjectBody(variant,alternate) &&
            NativePopulationProject(variant,a with{Actual=Wonder(a.Actual)},b,alternate));
        Test(ReadPopulationProject(variant with{Before=w.Before})==null);
        // Quotation is a separate claim. It must never stand in for an observed payment.
        Test(ReadPopulationProject(w with{Before=edit(w.Before,x=>Q(x)["BuyoutPopulationExact"]=3)})?.Paid==2);
    }
}