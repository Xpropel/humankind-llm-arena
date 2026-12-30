using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Start from the retained direct-district fixture, not from any real receipt.
    static void SharedLuxuryReceiptControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness seed,J eventRow,J seedTool)
    {
        void C(bool test,string key)=>check(test,"SharedLuxury."+key);
        const string item="Extension_Wondrous_Resource14",token="Participation_Site",old="Extension_Base_Luxury";
        const string receipt="cb480eabf77f497ab1519d989296e565";
        const string line="District (49,25) | Direct constructionId=187 districtId=1344 | "+
            "Upgraded Extension_Base_Luxury -> Extension_Wondrous_Resource14 | Resource14 produced access 2 -> 2, total access 2 -> 2";
        const string lead="Native completion confirmed for Extension_Wondrous_Resource14 in settlement 736 using Money. "+
            "Native payment 175 Money, 0 Influence. Later cityId=736 F245 | Jobs assigned/slots Food 3/8, Industry 4/8, Money 3/8, Science 1/8 | "+
            "Head [0] Participation_Site Flags=None Frozen=False.";
        const string town="\nOwn cityId=736 F242 -> F245 | ";
        const string balance="Treasury 195.232 -> 20.232 Money. Other changes may be included.";
        const string stars="\n- **[ERA STAR PROGRESS]**: Works (Builder) `19 -> 20` [MAXED L3/3] | EraStars=`3/7` (live anytime via `view_panel(tab=\"cultures\")`).";
        const string update="\n- **Updated this turn** Money=20.232, Fame=410";
        const string cityShift="\n  - *Affected City Shifts vs previous observation `[L2.4]`*: West: StabTarget `60%->65%`";
        const string macro="\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+4.0->+5.0/t`, SciNet `+5.0->+6.0/t`";
        string message=lead+town+line+" | "+balance+stars;
        const string forecast="\n- Buyout estimates F245, each from 20.232 Money | cityId=802 constructionId=211 cost 30, short 9.768";
        string tail=update+forecast+cityShift+macro;
        var args=edit(seed.Args,n=>n["item"]=item);
        var p=edit(seed.Parameters,n=>n["constructibleName"]=item);
        JsonNode Home(JsonNode n)=>n["Settlements"]![0]!;
        JsonNode Head(JsonNode n,int city=0)=>n["Settlements"]![city]!["ConstructionQueue"]![0]!;
        JsonNode Parent(JsonNode n)=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!;
        J View(bool before)=>edit(before?seed.Before:seed.After,n=>{
            n["Meta"]!["OwnFame"]=before?350:410;n["Meta"]!["OwnFameExact"]=before?350:410;
            var t=n["Economy"]!;
            decimal money=before?195.232m:20.232m;
            t["MoneyStockRaw"]=(int)(money*1000);t["MoneyStockExact"]=money;t["MoneyStock"]=(float)money;
            t["InfluenceStock"]=84.45f;t["MoneyNetExact"]=before?4:5;t["ResearchNetExact"]=before?5:6;
            t["Resources"]=JsonSerializer.SerializeToNode(new[]{new{Name="Luxury14",MapResourceName="Resource14",
                WondrousDefinitionName=item,HasAppeared=true,IsDiscovered=true,IsStrategic=false,HaveGodAccess=false,
                ProducedAccessCount=2,TotalAccessCount=2,TotalAccessCountExact=2}});
            var star=n["EraAndCulture"]!["EraStars"]![1]!;
            star["UnlockedLevel"]=3;star["NextThresholdExact"]=null;
            var h=n["Map"]!["ExploredHexTiles"]![0]!;
            h["DistrictName"]=before?old:item;h["VisibleDistrictGuid"]=1344;
            h["ResourceDepositIndex"]=9;h["ResourceDepositName"]="Resource14";
            var west=Home(n);west["AttachedTerritoryIndices"]=new JsonArray(41);
            var district=west["Districts"]![0]!;
            district["DefinitionName"]=before?old:item;district["DistrictType"]="Extension";
            district["ConstructibleType"]="ExtensionDistrict";district["ExtractResource"]=true;
            district["ExtractorResourceName"]=before?null:"Luxury14";district["IsWondrous"]=!before;
            district["ExtractorPoiConstraint"]=before?"AnyLuxuryDeposit":"Authorized";
            west["DepositDevelopmentOptions"]=JsonSerializer.SerializeToNode(new[]{new{AlreadyExtracted=true,IsStrategic=false,
                DepositIndex=9,TerritoryIndex=41,TileIndex=1949,Column=49,Row=25,ExtractorDefinitionName=old,
                ResourceName="Resource14",NormalizedResourceId="Luxury14"}});
            if(before){
                var offer=west["AvailableConstructions"]![0]!;
                offer["DefinitionName"]=item;offer["BuyoutMoneyExact"]=175;offer["OrderMoneyBuyoutExact"]=175;
                offer["ExtractResource"]=true;offer["IsWondrous"]=true;
                offer["ExtractorResourceName"]="Luxury14";offer["ExtractorPoiConstraint"]="Authorized";
                offer["RequiredResources"]=JsonSerializer.SerializeToNode(new[]{new{IsStrategic=false,MinimalLevelAccess=2,
                    OptimalLevelAccess=2,ResourceName="Resource14",ResourceDefinitionName="Luxury14"}});
            }else west["AvailableConstructions"]=new JsonArray();
            int[] ids=[736,802,805];
            n["WondersAndProjects"]=JsonSerializer.SerializeToNode(new{EmpireWideConstructions=new[]{new{
                ProjectReference=new string('B',64),DefinitionName="EmpireWide_Site",ParticipationDefinitionName=token,
                EmpireIndex=2,TileIndex=1986,IsAllocated=true,VisibleSiteOnly=false,Status="InConstruction",IsFrozen=false,
                ParticipantsObserved=true,ParticipatingSettlementGuids=new[]{805,736},CostExact=2800,InvestedExact=2454.5m}}});
            for(int i=0;i<ids.Length;i++){
                JsonNode city;
                if(i==0)city=west;
                else{
                    city=JsonSerializer.SerializeToNode(new{SettlementGuid=ids[i],Name=i==1?"East":"South",Status="City",
                        TileIndex=152+i,Column=i,Row=2,IsAbleToProduce=true,Districts=Array.Empty<int>()})!;
                    n["Settlements"]!.AsArray().Add(city);
                }
                city["OwnerEmpireIndex"]=2;
                city["LiveMeasures"]=JsonSerializer.SerializeToNode(new{Growth=new{Net=5},ExactYields=new{
                    Industry=9,Population=11,StabilityTarget=!before && i==0?65:60}});
                city["ObservedConstructionQueueLength"]=1;
                if(i==1){
                    city["ConstructionQueue"]=JsonSerializer.SerializeToNode(new[]{new{
                        QueueIndex=0,ConstructionId=211,DefinitionName="Extension_Base_Food",Category="ExtensionDistrict",
                        TargetColumn=3,TargetRow=1,TargetTileIndex=79,FailureFlags="None",BuyoutMoneyExact=30,BuyoutMoneyCost=30,
                        Presentation=new{MoneyAllowed=true,MoneyAffordable=money>=30,Frozen=false,FailureFlags="None",
                            ConstructionQueueFrame=236}}});
                    continue;
                }
                city["ConstructionQueue"]=JsonSerializer.SerializeToNode(new[]{new{
                    QueueIndex=0,ConstructionId=210+i,DefinitionName=token,Category="EmpireWideConstructionParticipation",
                    TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,FailureFlags="None",
                    ProductionCostExact=2800,ProductionCost=2800,InvestedProductionExact=2454.5m,InvestedProduction=2454.5f,
                    BuyoutMoneyExact=(decimal?)null,BuyoutMoneyCost=(float?)null,
                    Presentation=new{MoneyAllowed=false,MoneyAffordable=false,Frozen=false,FailureFlags="None",PopulationAllowed=false,
                        InfluenceAllowed=false,ProductionInvestedExact=0,ConstructionQueueFrame=236}}});
            }
        });
        var row=edit(eventRow,n=>{n["Parameters"]=JsonNode.Parse(p.GetRawText());n["ReceiptId"]=receipt;n["SubPhaseIndex"]=1;});
        var tool=edit(seedTool,n=>{
            n["ArgumentsJson"]=args.GetRawText();n["ReceiptId"]=receipt;n["IsEndTurnGate"]=false;
            foreach(string part in new[]{"Input","Returned"})
                n["Observation"]![part]=new JsonObject{["UnavailableSections"]=new JsonArray()};
        });
        var primary=edit(seed.Primary,n=>{
            var b=n["ObservedBuyout"]!;b["DefinitionName"]=item;b["MoneyPaidExact"]=175;
        });
        (ActionWitness W,J Tool) Signed(string vm,string extra){
            string body="SUCCESS: "+vm+extra;
            var t=edit(tool,n=>{n["Delivery"]!["BodyChars"]=body.Length;n["Delivery"]!["BodySha256"]=Digest(body);});
            var w=seed with{Args=args,Parameters=p,Phase=1,Before=View(true),After=View(false),Body=body,ExactReceiver=38,
                Primary=edit(primary,n=>n["VerificationMessage"]=vm)};
            return (w,t);
        }
        bool Accepted(ActionWitness w,J t){
            var trial=new Trial(new TransitControl([row],[t]));
            trial.CheckDirectMoney(w,row,t,0,1);
            return new[]{"GameEffect","PurchaseIdentity","FeedbackFacts"}.All(stage=>
                trial.checks.Where(z=>z.Stage==stage).ToArray() is [{Status:"Match"}]);
        }
        var (good,issued)=Signed(message,tail);
        C(ReadDirectMoney(good) is {Luxury:{Key:"Resource14"},District:"1344",Quote:175},"site");
        C(OwnSingleActionBound(good,row,issued,0,1,"city_buyout") && CashSiteClock(good,issued) &&
            DraftCancellationClock(issued,good.Before,good.After),"source");
        C(DirectDistrictStars(good)==null && ScopedProgress(good,false,maxedBuilder:true)==stars,"capped");
        C(OwnQueueForecast(good.After,good.T,good.Seat,good.Frame,20.232m)==forecast[1..] &&
            DetailedTradeForecast(good,20.232m,forecast[1..],true)==null,"one-nonshared-estimate");
        C(ReadDirectMoney(good) is {} site && LuxuryUpdates(good,site.Order,issued)==null,"legacy");
        C(Accepted(good,issued),"delivered");
        // Unlike !Accepted, verify the player-side result and both receipt rows separately.
        void CheckLayer(string key,ActionWitness sample,J packet,bool playerEffect,bool signedBody){
            var proof=new Trial(new TransitControl([row],[packet]));
            proof.CheckDirectMoney(sample,row,packet,0,1);
            bool Once(string stage)=>proof.checks.Where(q=>q.Stage==stage).ToArray() is [{Status:"Match"}];
            bool effect=Once("GameEffect");
            bool Vacant(string stage)=>!proof.checks.Any(q=>q.Stage==stage && q.Status=="Match") &&
                proof.checks.Count(q=>q.Stage==stage)==(playerEffect?1:0);
            C((!signedBody || VerifiedBody(packet.P("Delivery"),sample.Body)==sample.Body) &&
                proof.checks.Count(q=>q.Stage=="GameEffect")==1 && effect==playerEffect &&
                Vacant("PurchaseIdentity") && Vacant("FeedbackFacts") &&
                (ReadDirectMoney(sample)!=null)==playerEffect,"assignment."+key);
        }
        void NoGrant(string key,Action<JsonNode> change){
            var sample=good with{After=edit(good.After,change)};
            // Preserve the originally confirmed payment and the 175 balance change.
            C(ReadCashOrder(sample,sample.Primary,false,true) is {City:"736",Item:item,Tile:1949,
                Paid:175m,Before:195.232m,After:20.232m},"payment-alone."+key);
            CheckLayer(key,sample,issued,false,true);
        }
        JsonNode Plant(JsonNode n)=>Home(n)["Districts"]![0]!;
        JsonNode Field(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
        void OtherCity(JsonNode n)=>n["Settlements"]![2]!["Districts"]!.AsArray().Add(Plant(n).DeepClone());
        NoGrant("no-district",n=>Home(n)["Districts"]=new JsonArray());
        NoGrant("only-other-member",n=>{
            OtherCity(n);Home(n)["Districts"]=new JsonArray();
        });
        NoGrant("same-district-in-two-cities",OtherCity);
        NoGrant("territory-points-to-other-member",n=>{
            foreach(var land in n["Map"]!["ExploredTerritories"]!.AsArray())
                if(land is JsonObject target && target["TerritoryIndex"]?.ToJsonString()=="41"){
                    target["SettlementGuid"]=805;target["SettlementCenterTileIndex"]=154;
                }
        });
        NoGrant("unchanged-extractor",n=>{
            Plant(n)["DefinitionName"]=old;Field(n)["DistrictName"]=old;
            Plant(n)["IsWondrous"]=false;Plant(n)["ExtractorResourceName"]=null;
            Plant(n)["ExtractorPoiConstraint"]="AnyLuxuryDeposit";
        });
        NoGrant("same-near-name-on-map-and-card",n=>{
            Plant(n)["DefinitionName"]=item+"0";Field(n)["DistrictName"]=item+"0";
        });
        NoGrant("new-id-instead-of-retained",n=>{
            Plant(n)["DistrictGuid"]=1345;Field(n)["VisibleDistrictGuid"]=1345;
        });
        NoGrant("wrong-resource-ledger",n=>Plant(n)["ExtractorResourceName"]="Luxury41");
        NoGrant("incomplete-upgrade",n=>Plant(n)["IsWondrous"]=false);
        NoGrant("split-stock",n=>{
            var rows=n["Economy"]!["Resources"]!.AsArray();
            var other=rows[0]!.DeepClone();other["Name"]="Luxury41";
            rows[0]!["MapResourceName"]="Resource41";rows.Add(other);
        });
        foreach(var (key,mutate) in new (string,Action<JsonNode>)[]{
            ("paid-to-other-member",r=>r["SettlementGuid"]=805),
            ("wrong-payment-action",r=>r["ActionId"]="another"),
            ("near-paid-item",r=>r["DefinitionName"]=item+"0"),
            ("neighbor-tile",r=>r["TileIndex"]=1950),
            ("charged-not-completed",r=>r["Completed"]=false),
            ("charged-not-bought-out",r=>r["HasBeenBoughtOut"]=false)}){
            var changed=good with{Primary=edit(good.Primary,n=>mutate(n["ObservedBuyout"]!))};
            CheckLayer(key,changed,issued,false,true);
        }
        // Re-create the issued hash for altered text, leaving the actual views and payment untouched.
        foreach(var (tag,text) in new[]{
            ("other-buyer",message.Replace("settlement 736","settlement 805")),
            ("other-city-stamp",message.Replace("Own cityId=736","Own cityId=805")),
            ("same-prefix-name",message.Replace(item,item+"0")),
            ("swapped-ids",message.Replace("constructionId=187 districtId=1344","constructionId=1344 districtId=187")),
            ("false-access-gain",message.Replace("total access 2 -> 2","total access 2 -> 4")),
            ("payment-only",lead+town+balance+stars)}){
            var (altered,packet)=Signed(text,tail);
            CheckLayer(tag,altered,packet,true,true);
        }
        CheckLayer("no-following-request",good with{Delivery="LastBatch",Body="",ExactReceiver=0},issued,true,false);

        // This ordinary head remains payable at both observations. The negative
        // balance difference from the first case must not leak into this quote.
        string payable=tail.Replace("cost 30, short 9.768","cost 10, 10.232 left");
        var (rich,rtool)=Signed(message,payable);
        J Lower(J view)=>edit(view,n=>{
            var other=Head(n,1);other["BuyoutMoneyExact"]=10;other["BuyoutMoneyCost"]=10;
            other["Presentation"]!["MoneyAffordable"]=true;
        });
        var available=rich with{Before=Lower(rich.Before),After=Lower(rich.After)};
        C(Accepted(available,rtool) && !Accepted(available,issued),"funds-left");
        var (still,stool)=Signed(message,update+forecast);
        still=still with{After=edit(still.After,n=>{
            Home(n)["LiveMeasures"]!["ExactYields"]!["StabilityTarget"]=60;
            n["Economy"]!["MoneyNetExact"]=4;n["Economy"]!["ResearchNetExact"]=5;
        })};
        C(Accepted(still,stool),"no-city-or-macro");
        C(Accepted(good with{After=edit(good.After,n=>Parent(n)["ParticipatingSettlementGuids"]=new JsonArray(736,805))},issued),
            "same-members-unordered");
        // Re-sign all modified bodies. A matching hash alone does not establish the observations.
        void Forged(string id,string vm,string suffix){
            var (sample,t)=Signed(vm,suffix);
            C(VerifiedBody(t.P("Delivery"),sample.Body)==sample.Body && !Accepted(sample,t),id);
        }
        Forged("legacy-payment-only",lead+town+balance+stars,tail);
        Forged("no-upgrade",message.Replace("Upgraded ",""),tail);
        Forged("wrong-construction",message.Replace("constructionId=187","constructionId=211"),tail);
        Forged("wrong-site",message.Replace("districtId=1344","districtId=1345"),tail);
        Forged("other-resource",message.Replace("Resource14 produced","Resource15 produced"),tail);
        Forged("paid-is-not-quote",message.Replace("175 Money","30 Money"),tail);
        Forged("relabelled-project-total",message.Replace("Frozen=False","Frozen=False MoneyPrice=2454.5"),tail);
        Forged("partial-progress",message[..^1],tail);
        Forged("no-estimate",message,tail.Replace(forecast,""));
        Forged("duplicate-estimate",message,tail.Replace(forecast,forecast+forecast));
        Forged("estimate-front",message,forecast+update+cityShift+macro);
        Forged("shared-estimate",message,tail.Replace("cityId=802 constructionId=211","cityId=736 constructionId=210"));
        Forged("wrong-shortfall",message,tail.Replace("short 9.768","9.768 left"));
        Forged("omitted-count",message,tail.Replace(forecast,forecast+" | 1/3 estimates shown."));
        Forged("wrong-fame",message,tail.Replace("Fame=410","Fame=350"));
        Forged("wrong-city",message,tail.Replace("West:","South:"));
        Forged("wrong-macro",message,tail.Replace("+6.0/t","+66.0/t"));
        Forged("extra",message,tail+"\nnew");
        Forged("second-signature",message,tail+"\nSUCCESS: done");
        C(!Accepted(good with{Primary=edit(good.Primary,n=>n["VerificationMessage"]=message[..^1])},issued),"ticket-message");
        C(!Accepted(good with{Delivery="LastBatch",Body=""},issued),"no-successor");
        C(!Accepted(good with{ExactReceiver=35},issued) && !Accepted(good with{ExactReceiver=0},issued),"not-received");
        C(!Accepted(good,edit(issued,n=>n["Delivery"]!["BodySha256"]=Digest("other"))),"different-signature");
        C(!Accepted(good,edit(issued,n=>n["Delivery"]!["ReturnedObservation"]=54)),"observation");
        C(!Accepted(good,edit(issued,n=>n["Observation"]!["GameId"]="other")),"game");
        C(!Accepted(good,edit(issued,n=>n["Delivery"]!["OrderText"]=new JsonObject())),"unsupported-envelope");
        C(!Accepted(good,edit(issued,n=>n["PendingVerification"]=true)),"pending");
        C(!Accepted(good,edit(issued,n=>n["OrderRows"]=2)),"multiple-ticket");
        C(!Accepted(good,edit(issued,n=>n["TargetKey"]="802:catalog")),"other-city");
        C(!Accepted(good with{Primary=edit(good.Primary,n=>n["ObservedBuyout"]!["MoneyPaidExact"]=30)},issued),"payment");
        void NumberCard(JsonNode n)=>Parent(n)["ProjectReference"]=JsonNode.Parse(new string('1',64));
        C(!Accepted(good with{Before=edit(good.Before,NumberCard),After=edit(good.After,NumberCard)},issued),
            "reference-number-both");
        foreach(bool prior in new[]{true,false}){
            void Reject(string key,Action<JsonNode> change){
                var w=prior?good with{Before=edit(good.Before,change)}:good with{After=edit(good.After,change)};
                C(!Accepted(w,issued),(prior?"before.":"after.")+key);
            }
            Reject("seat",n=>n["Meta"]!["EmpireIndex"]=0);
            Reject("empire",n=>n["Meta"]!["EmpireGuid"]=33);
            Reject("load",n=>n["Meta"]!["LoadId"]="other");
            Reject("stamp",n=>n["Meta"]!["CapturedAtUtc"]="2027-01-01T00:00:01Z");
            Reject("wallet",n=>n["Economy"]!["MoneyStock"]=1);
            Reject("incomplete",n=>n["UnavailableSections"]=new JsonArray("Map"));
            Reject("visibility",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
            Reject("missing-link",n=>Parent(n)["ParticipantsObserved"]=false);
            Reject("party",n=>Parent(n)["EmpireIndex"]=1);
            Reject("reference",n=>Parent(n)["ProjectReference"]=new string('A',64));
            Reject("project-frozen",n=>Parent(n)["IsFrozen"]=true);
            Reject("freeze-not-boolean",n=>Parent(n)["IsFrozen"]="false");
            Reject("freeze-unknown",n=>Parent(n).AsObject().Remove("IsFrozen"));
            Reject("partner-head-frozen",n=>Head(n,2)["Presentation"]!["Frozen"]=true);
            Reject("members",n=>Parent(n)["ParticipatingSettlementGuids"]=new JsonArray(736,736));
            Reject("wrong-member",n=>Parent(n)["ParticipatingSettlementGuids"]=new JsonArray(736,802));
            Reject("ambiguous",n=>n["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray().Add(Parent(n).DeepClone()));
            Reject("project-level",n=>Parent(n)["InvestedExact"]=0);
            Reject("local-level",n=>Head(n,2)["InvestedProductionExact"]=0);
            Reject("mixed-flag",n=>Head(n,2)["Presentation"]!["MoneyAllowed"]=true);
            Reject("hidden-price",n=>Head(n)["BuyoutMoneyExact"]=1);
            Reject("duplicate-id",n=>Head(n,2)["ConstructionId"]=211);
            Reject("price-float",n=>Head(n,1)["BuyoutMoneyCost"]=31);
            Reject("afford",n=>Head(n,1)["Presentation"]!["MoneyAffordable"]=!prior);
            Reject("unverified-queue",n=>n["Settlements"]![1]!["ObservedConstructionQueueLength"]=0);
            Reject("head-mirror",n=>Head(n,2)["InvestedProduction"]=0);
            Reject("wrong-slot",n=>Head(n,2)["QueueIndex"]=1);
            Reject("moved-quote",n=>{Head(n,1)["TargetColumn"]=4;Head(n,1)["TargetTileIndex"]=80;});
            Reject("changed-item",n=>Head(n,1)["DefinitionName"]="Extension_Another");
            Reject("missing-rate",n=>Home(n)["LiveMeasures"]!["Growth"]!["Net"]=null);
        }
    }
}
