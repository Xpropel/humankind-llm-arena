using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    internal static void DirectMoneyControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        var (basis,row,tool,pre,post)=DirectDistrictExample();
        const string key="Extension_Base_Industry",order="OrderBuyoutAvailableConstruction";
        var args=edit(basis.Args,x=>x["mode"]="money");
        var command=edit(basis.Parameters,x=>x["currency"]="Money");
        var primary=edit(basis.Primary,x=>{
            x["OrderType"]=order;
            var b=x["ObservedBuyout"]!;
            b["OrderType"]=order;b["OrderCurrencyType"]="Money";b["HasBeenBuyWith"]="Money";
            b["MoneyPaidExact"]=9;b["InfluencePaidExact"]=0;b["PopulationInvested"]=null;});
        var eventRow=edit(row,x=>{x["OrderType"]=order;x["Parameters"]=JsonNode.Parse(command.GetRawText());});
        var call=edit(tool,x=>{
            x["TargetKey"]="736:catalog";x["PendingVerification"]=false;x["ArgumentsJson"]=args.GetRawText();
            x["Observation"]=JsonSerializer.SerializeToNode(new{Turn=19,EmpireIndex=2,GameId="test-game",LoadId="test-load",
                InputFrame=242,ReturnedFrame=245,ActionIds=new[]{"test"}});});
        J City(J v,bool earlier,bool retained)=>edit(v,j=>{
            j["Meta"]!["NumberOfMajorEmpires"]=4;
            var home=j["Settlements"]![0]!;
            home["Name"]="West";home["IsAbleToProduce"]=true;
            home["Population"]=11;home["LiveMeasures"]!["ExactYields"]!["Population"]=11;
            home["ConstructionQueue"]=new JsonArray();home["ObservedConstructionQueueLength"]=0;
            if(!retained && earlier)home["Districts"]=new JsonArray();
            var option=home["AvailableConstructions"]![0]!;
            option["CanAffordMoneyBuyout"]=true;option["CanBeBoughtOutWithMoney"]=null;
            option["MoneyInstantExact"]=0;option["BuyoutMoneyExact"]=9;option["OrderMoneyBuyoutExact"]=9;
            var e=j["Economy"]!;e["MoneyStockRaw"]=earlier?19232:10232;e["MoneyStockExact"]=earlier?19.232m:10.232m;
            e["MoneyNetExact"]=4;e["ResearchNetExact"]=5;
            j["EraAndCulture"]!["EraStars"]![0]!["CurrentScoreExact"]=21;
        });
        SimulationWitness Sample(SimulationWitness original,bool earlier){
            var mask=new byte[76*48/8];
            foreach(int tile in new[]{1949,2023})mask[tile>>3]|=(byte)(1<<(tile&7));
            var raw=edit(original.Actual,j=>{
                var city=j["Settlements"]![0]!;
                city["Land"]=JsonSerializer.SerializeToNode(new{ReverseLinks=true,Territories=new[]{41}});
                city["Construction"]=JsonSerializer.SerializeToNode(new{Count=0,Items=Array.Empty<int>()});
                city["Output"]!["Population"]=11000;city["PopulationLedger"]!["Population"]=11000;
                j["Balances"]!["Money"]=earlier?19232:10232;
            });
            var snap=edit(original.Snapshot,j=>{
                j["EconomicReadback"]=1;var own=j["Seats"]![0]!;
                own["Simulation"]=JsonNode.Parse(raw.GetRawText());
                own["VisibleMask"]=Convert.ToBase64String(mask);own["ExploredMask"]=Convert.ToBase64String(mask);
            });
            J actual=snap.List("Seats").Single().P("Simulation");
            return original with {Actual=actual,NativeSha256=Digest(actual.GetRawText()),Snapshot=snap};
        }
        var a=Sample(pre,true);var b=Sample(post,false);
        void Verify(string name,bool valid)=>check(valid,"DirectCash."+name);
        foreach(bool retained in new[]{true,false}){
            string label=retained?"retained.":"entry.";
            void Test(string name,bool valid)=>Verify(label+name,valid);
            string lead="Native completion confirmed for Extension_Base_Industry in settlement 736 using Money. "+
                "Native payment 9 Money, 0 Influence. Later cityId=736 F245 | Jobs assigned/slots Food 3/8, Industry 4/8, Money 3/8, Science 1/8 | Queue empty.";
            string town="\nOwn cityId=736 F242 -> F245 | ";
            string desc="District (49,25) now "+key;
            string ids=" | Direct constructionId=187 districtId=1344 | "+(retained?"Former Exploitation on the same tile":"New entry in the city district roster");
            const string balance="Treasury 19.232 -> 10.232 Money. Other changes may be included.";
            var w=basis with{Before=City(basis.Before,true,retained),After=City(basis.After,false,retained),Order=order,
                Primary=primary,Parameters=command,Args=args,Body=""};
            var parsed=ReadDirectMoney(w);
            Test("parsed",parsed is {District:"1344",Quote:9,Influence:84.45m} && parsed.Retained==retained &&
                parsed.Order is {Paid:9,Construction:"187",Tile:1949,Queued:false});
            if(parsed==null)continue;
            string? stars=DirectDistrictStars(w);
            const string final="\n- **Updated this turn** Money=10.232";
            Test("stars",stars?.Length>0);
            Test("updates",DirectMoneyUpdates(w,"736",10.232m)==final);
            Test("identity",DistrictActionBound(w,eventRow,call,0,1) && CashSiteClock(w,call));
            string verified=lead+town+desc+ids+" | "+balance+stars;
            if(retained)EmptyQueueDirectControls(check,edit,w,eventRow,call,verified);
            if(retained)SharedLuxuryReceiptControls(check,edit,w,eventRow,call);
            string full="SUCCESS: "+verified+final;
            string older=lead+town+(retained?desc+" | ":"")+balance+stars;
            string Signed(string note,string updates){
                string body="SUCCESS: "+note+updates;
                var observed=w with{Primary=edit(primary,x=>x["VerificationMessage"]=note),Body=body};
                var issued=edit(call,x=>{x["Delivery"]!["BodyChars"]=body.Length;x["Delivery"]!["BodySha256"]=Digest(body);});
                return CashSiteText(observed,parsed,issued);
            }
            Test("receipt",Signed(verified,final)=="Identified");
            Test("old",Signed(older,final)==(retained?"SiteAndPayment":"PaymentOnly"));
            Test("wrongScope",Signed(lead+town+(!retained?desc+" | ":"")+balance+stars,final)=="UnboundCashSiteReceipt");
            Test("truncated",Signed(verified[..^1],final)=="UnboundCashSiteReceipt");
            Test("suffix",Signed(verified,final+"\nextra")=="UnboundCashSiteReceipt");
            Test("wrongCash",Signed(verified,final.Replace("10.232","19.232"))=="UnboundCashSiteReceipt");
            foreach(string token in new[]{"9 Money","0 Influence","F245","F242","736","1344","187","49,25","Queue empty","10.232","19.232",key}){
                Test("mutate."+token,verified.Contains(token) && Signed(verified.Replace(token,token+"X"),final)=="UnboundCashSiteReceipt");
            }
            var signed=w with{Body=full,Primary=edit(primary,x=>x["VerificationMessage"]=verified)};
            Test("digest",CashSiteText(signed,parsed,call)=="UnboundCashSiteReceipt");
            var fx=new Check("GameEffect",19,2,17,245,w.Kind+".DirectMoneySite","Match","bound","bound");
            TargetAssessment Target(SimulationWitness first,SimulationWitness last)=>PurchaseResult(signed,first,last,[fx]);
            Test("verifiedTarget",Target(a,b) is {State:"Match",Evidence:"NativeCityPaymentAndQueueWithDirectDistrictReceipt"});
            Test("missingEffect",PurchaseResult(signed,a,b,[]).State!="Match");
            Test("extraEffect",PurchaseResult(signed,a,b,[fx,fx]).State!="Match");
            Test("wrongSeat",Target(a,b with{Viewer=3}).State!="Match");
            Test("wrongClock",Target(a with{Frame=245},b).State!="Match");
            Test("noMask",Target(a,b with{Snapshot=edit(b.Snapshot,j=>j["Seats"]![0]!["VisibleMask"]="AA==")}).State!="Match");
            Test("overlap",Target(a,b with{Snapshot=edit(b.Snapshot,j=>j["BeganUtc"]="2026-12-01T00:00:02Z")}).State!="Match");
            void ChangeSample(string name,Action<JsonNode> alter){
                var snap=edit(b.Snapshot,j=>alter(j["Seats"]![0]!["Simulation"]!));
                var sim=snap.List("Seats").Single().P("Simulation");
                var changed=b with{Actual=sim,Snapshot=snap,NativeSha256=Digest(sim.GetRawText())};
                Test("native."+name,Target(a,changed).State!="Match");
            }
            ChangeSample("cash",j=>j["Balances"]!["Money"]=10233);
            ChangeSample("influence",j=>j["Balances"]!["Influence"]=84449);
            ChangeSample("queue",j=>j["Settlements"]![0]!["Construction"]!["Count"]=1);
            ChangeSample("site",j=>j["Settlements"]![0]!["Column"]=48);
            ChangeSample("owner",j=>j["Settlements"]![0]!["Land"]!["Territories"]![0]=42);
            ChangeSample("status",j=>j["Settlements"]![0]!["Status"]="Camp");
            ChangeSample("copy",j=>j["Settlements"]!.AsArray().Add(j["Settlements"]![0]!.DeepClone()));
            ChangeSample("channel",j=>j["EconomicReadback"]=0);
            void Deny(string name,ActionWitness other)=>Test("deny."+name,ReadDirectMoney(other)==null);
            Deny("queue",w with{Kind="buyout_construction"});
            Deny("type",w with{Order="OrderBuyoutAvailableConstructionWithPopulation"});
            Deny("id",w with{Args=edit(args,x=>x["cityId"]="14")});
            Deny("selector",w with{Args=edit(args,x=>x["available"]=false)});
            Deny("x",w with{Args=edit(args,x=>x["x"]=50)});
            Deny("y",w with{Args=edit(args,x=>x["y"]="25")});
            Deny("name",w with{Args=edit(args,x=>x["item"]="Extension_Other")});
            Deny("allowReview",w with{Parameters=edit(command,x=>x["review"]="unbound")});
            Deny("payment",w with{Parameters=edit(command,x=>x["currency"]="Influence")});
            foreach(var (field,value) in new (string,object?)[]{("ConstructionId",0),("ActionId","different"),("Turn",20),
                ("GameId","elsewhere"),("LoadId","elsewhere"),("ViewerEmpireIndex",0),("SettlementGuid",737),("TileIndex",1948),
                ("InfluencePaidExact",1),("MoneyPaidExact",8),("Project",true),("PopulationInvested",1),("CompletionMoneyPaidExact",1),
                ("Completed",false),("HasBeenBoughtOut",false),("FailureFlags","Unknown")}){
                Deny(field,w with{Primary=edit(primary,j=>j["ObservedBuyout"]![field]=JsonSerializer.SerializeToNode(value))});
            }
            foreach(bool start in new[]{true,false}){
                void Mutate(string name,Action<JsonNode> change){
                    var altered=edit(start?w.Before:w.After,change);
                    Deny((start?"pre.":"post.")+name,start?w with{Before=altered}:w with{After=altered});
                }
                Mutate("seed",j=>j["Meta"]!["WorldSeed"]=77);
                Mutate("slot",j=>j["Meta"]!["EmpireIndex"]=0);
                Mutate("wrap",j=>j["Meta"]!["WorldWrap"]=false);
                Mutate("unknown",j=>j["UnavailableSections"]!.AsArray().Add("Domain1.Meta"));
                Mutate("raw",j=>j["Economy"]!["MoneyStockRaw"]=10231);
                Mutate("price",j=>j["Economy"]!["MoneyStockExact"]=19.233m);
                Mutate("fog",j=>j["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
                Mutate("land",j=>j["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=0);
                Mutate("doubled",j=>j["Map"]!["ExploredHexTiles"]!.AsArray().Add(j["Map"]!["ExploredHexTiles"]![0]!.DeepClone()));
                Mutate("city",j=>j["Settlements"]![0]!["CityFlags"]="Captured");
                if(!start || retained){
                    Mutate("id",j=>j["Settlements"]![0]!["Districts"]![0]!["DistrictGuid"]=1345);
                    Mutate("active",j=>j["Settlements"]![0]!["Districts"]![0]!["InactiveFlags"]="Inactive");
                    Mutate("deposit",j=>j["Settlements"]![0]!["Districts"]![0]!["ExtractResource"]=true);
                }
            }
            foreach(var (field,value) in new (string,object)[]{("OrderMoneyBuyoutExact",10),("MoneyInstantExact",1),("ProviderEmpireIndex",1),
                ("IsSharedParticipation",true),("IsAvailable",false),("CanAffordMoneyBuyout",false),
                ("ValidPlacementTilesTruncated",true),("ValidPlacementTilesTotalCount",2)}){
                Deny("catalog."+field,w with{Before=edit(w.Before,x=>x["Settlements"]![0]!["AvailableConstructions"]![0]![field]=JsonSerializer.SerializeToNode(value))});
            }
            Test("clock",!CashSiteClock(w,edit(call,j=>j["Delivery"]!["ReturnedObservation"]=52)));
            Test("other",!CashSiteClock(w,edit(call,j=>j["Observation"]!["ActionIds"]![0]="other")));
            Test("key",!CashSiteClock(w,edit(call,j=>j["TargetKey"]="736:queue")));
        }
    }
}
