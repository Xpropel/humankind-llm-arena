using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void EmptyQueueDirectControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness seed,J seedRow,J seedTool,string verified)
    {
        void Test(bool ok,string name)=>check(ok,"DirectCash.EmptyForecast."+name);
        const string item="Extension_Base_PublicOrder";
        string Rename(string text)=>text.Replace("Extension_Base_Industry",item,StringComparison.Ordinal);
        J Site(J raw)=>Parse(Rename(raw.GetRawText()));
        int[] quotes=[867,169,155,424,653];
        int[] lengths=[3,12,2,2,6];
        string[] cities=["North","South","East","Bay","Hill"];
        JsonNode Home(JsonNode n)=>n["Settlements"]![0]!;
        JsonNode Town(JsonNode n)=>n["Settlements"]![1]!;
        JsonNode Price(JsonNode n)=>Town(n)["ConstructionQueue"]![0]!;
        JsonNode Button(JsonNode n)=>Price(n)["Presentation"]!;
        int Frame(int paid)=>paid switch{95=>39,109=>42,119=>45,_=>48};
        bool Shift(int paid)=>paid is 95 or 133;
        J View(bool before,int paid,decimal end)=>edit(Site(before?seed.Before:seed.After),n=>{
            int frame=Frame(paid)-(before?3:0);
            n["Meta"]!["SandboxFrame"]=frame;
            var cash=before?end+paid:end;
            var treasury=n["Economy"]!;
            treasury["MoneyStockRaw"]=(int)(cash*1000);treasury["MoneyStockExact"]=cash;
            treasury["MoneyStock"]=(float)cash;treasury["InfluenceStock"]=84.45f;
            var home=Home(n);
            home["OwnerEmpireIndex"]=2;
            home["LiveMeasures"]!["Growth"]=new JsonObject{["Net"]=5};
            var yields=home["LiveMeasures"]!["ExactYields"]!;
            yields["Industry"]=9;yields["StabilityTarget"]=!before && Shift(paid)?65:60;
            home["AvailableConstructions"]![0]!["OrderMoneyBuyoutExact"]=paid;
            home["AvailableConstructions"]![0]!["BuyoutMoneyExact"]=paid;
            for(int i=0;i<quotes.Length;i++){
                bool district=i<4;
                int price=quotes[i];
                var shown=new{MoneyAllowed=true,Frozen=false,FailureFlags="None",MoneyAffordable=price<=cash,ConstructionQueueFrame=frame==36?28:frame-2};
                var q=new{QueueIndex=0,ConstructionId=900+i,DefinitionName=district?"Extension_Base_Food":"Infrastructure_One",
                    Category=district?"ExtensionDistrict":"SettlementImprovement",FailureFlags="None",Presentation=shown,
                    TargetColumn=district?i:-1,TargetRow=district?1:-1,TargetTileIndex=district?76+i:-1,
                    BuyoutMoneyExact=price,BuyoutMoneyCost=price};
                var queue=new JsonArray{JsonSerializer.SerializeToNode(q)};
                for(int j=1;j<lengths[i];j++)
                    queue.Add(JsonSerializer.SerializeToNode(new{QueueIndex=j,ConstructionId=1000+i*20+j,
                        Category="SettlementImprovement",DefinitionName="Infrastructure_Test"+j,
                        TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1}));
                n["Settlements"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                    SettlementGuid=800+i,Name=cities[i],Status="City",OwnerEmpireIndex=2,
                    Column=i,Row=2,TileIndex=152+i,IsAbleToProduce=true,ObservedConstructionQueueLength=queue.Count,
                    ConstructionQueue=queue,Districts=Array.Empty<int>(),
                    LiveMeasures=new{Growth=new{Net=1},ExactYields=new{Population=3,Industry=10,StabilityTarget=80}}
                }));
            }
        });
        (ActionWitness W,J Row,J Tool,string Tail) Case(int paid,decimal end){
            var command=Site(seed.Parameters);var args=Site(seed.Args);
            int frame=Frame(paid);
            string message=Rename(verified).Replace("F242","F"+(frame-3)).Replace("F245","F"+frame)
                .Replace("payment 9 Money","payment "+paid+" Money")
                .Replace("19.232 -> 10.232",Number(end+paid)+" -> "+Number(end));
            var ticket=edit(Site(seed.Primary),n=>{
                n["VerificationMessage"]=message;n["ObservedBuyout"]!["MoneyPaidExact"]=paid;
            });
            var sent=edit(Site(seedRow),n=>{n["SubPhaseIndex"]=1;n["VerificationMessage"]=message;});
            var prices=quotes.Select((price,i)=>"cityId="+(800+i)+" constructionId="+(900+i)+" cost "+price+
                (end>=price?", "+Number(end-price)+" left":", short "+Number(price-end)));
            string suffix="\n- **Updated this turn** Money="+Number(end)+"\n- Buyout estimates F"+frame+", each from "+
                Number(end)+" Money | "+string.Join(" | ",prices)+" | 5/5 estimates shown."+
                (Shift(paid)?"\n  - *Affected City Shifts vs previous observation `[L2.4]`*: West: StabTarget `60%->65%`":"");
            string body="SUCCESS: "+message+suffix;
            var w=seed with{Before=View(true,paid,end),After=View(false,paid,end),Args=args,Parameters=command,
                Frame=frame,Phase=1,Primary=ticket,Body=body,ExactReceiver=38};
            var tool=edit(seedTool,n=>{
                n["ArgumentsJson"]=args.GetRawText();n["Delivery"]!["BodyChars"]=body.Length;
                n["Delivery"]!["BodySha256"]=Digest(body);
                foreach(string part in new[]{"Delivery","Observation"}){
                    n[part]!["InputFrame"]=frame-3;n[part]!["ReturnedFrame"]=frame;
                }
                foreach(string key in new[]{"Input","Returned"})
                    n["Observation"]![key]=new JsonObject{["UnavailableSections"]=new JsonArray()};
            });
            return (w,sent,tool,suffix);
        }
        bool Accepted(ActionWitness w,J row,J tool){
            var trial=new Trial(new TransitControl([row],[tool]));
            trial.CheckDirectMoney(w,row,tool,0,1);
            return trial.checks.Where(v=>v.Stage=="FeedbackFacts").ToArray() is [{Status:"Match"}] &&
                trial.checks.Where(v=>v.Stage=="PurchaseIdentity").ToArray() is [{Status:"Match"}];
        }
        foreach(var (paid,end) in new[]{(95,872.49m),(109,763.49m),(119,644.49m),(133,511.49m)}){
            var (sample,row,tool,tail)=Case(paid,end);
            Test(StableTradeCities(sample) && OwnSingleActionBound(sample,row,tool,0,1,"city_buyout") &&
                CashSiteClock(sample,tool) && ReadDirectMoney(sample) is {Retained:true},"bound-"+paid);
            Test(FoodForecast(sample,end)==null && EnumeratedQueueForecast(sample,end,true,out _)==null &&
                DirectMoneyUpdates(sample,"736",end)==null,"legacy-"+paid);
            Test(ReadDirectMoney(sample) is {} s && EmptyQueueDirectUpdates(sample,s,tool)==tail &&
                Accepted(sample,row,tool),"receipt-"+paid);
        }
        var (good,bound,call,acceptedTail)=Case(109,763.49m);
        var proof=good.Primary.S("VerificationMessage");
        var site=ReadDirectMoney(good);
        Test(site!=null && CashNotices(good,site.Order,acceptedTail)=="Unverified","old-verdict-unchanged");
        Test(acceptedTail.Contains("cost 867, short 103.51") && acceptedTail.Contains("cost 653, 110.49 left"),"threshold");
        Test(!Accepted(good with{ExactReceiver=0},bound,call),"unsigned");
        Test(!Accepted(good with{ExactReceiver=35},bound,call),"earlier");
        Test(!Accepted(good with{Delivery="Pending"},bound,call),"pending");
        Test(!Accepted(good,bound,edit(call,n=>n["Delivery"]!["BodySha256"]=Digest("other"))),"bad-digest");
        Test(!Accepted(good,bound,edit(call,n=>n["Delivery"]!["ReturnedObservation"]=52)),"bad-sequence");
        Test(!Accepted(good,bound,edit(call,n=>n["Observation"]!["GameId"]="Other")),"bad-scope");
        Test(!Accepted(good,bound,edit(call,n=>n["Observation"]!["Input"]!["UnavailableSections"]=null)),"absent-input");
        Test(!Accepted(good,bound,edit(call,n=>n["Observation"]!["Returned"]!["UnavailableSections"]=new JsonArray("City"))),"partial-after");
        Test(!Accepted(good,bound,edit(call,n=>n["Delivery"]!["ReadAlert"]=new JsonObject())),"unsupported-prefix");
        Test(!Accepted(good,bound,edit(call,n=>n["TargetKey"]="737:catalog")),"other-target");
        Test(!Accepted(good,bound,edit(call,n=>n["Observation"]!["ActionIds"]![0]="other")),"other-order");
        void Text(string label,string note,string tail){
            string body="SUCCESS: "+note+tail;
            var ticket=edit(good.Primary,n=>n["VerificationMessage"]=note);
            var issued=edit(call,n=>{n["Delivery"]!["BodySha256"]=Digest(body);n["Delivery"]!["BodyChars"]=body.Length;});
            var record=edit(bound,n=>n["VerificationMessage"]=note);
            Test(body!=good.Body && !Accepted(good with{Body=body,Primary=ticket},record,issued),label);
        }
        const string detail=" | Direct constructionId=187 districtId=1344 | Former Exploitation on the same tile";
        Text("no-id",proof.Replace(detail,""),acceptedTail);
        Text("district",proof.Replace("districtId=1344","districtId=1350"),acceptedTail);
        Text("head",proof.Replace("Queue empty","Queue unknown"),acceptedTail);
        Text("extra",proof,acceptedTail+"\n- unrelated");
        Text("wrong-wallet",proof,acceptedTail.Replace("Money=763.49","Money=872.49"));
        Text("wrong-count",proof,acceptedTail.Replace("5/5","5/6"));
        Text("truncated",proof,acceptedTail.Replace("5/5 estimates shown.","More cities omitted."));
        Text("stale-frame",proof,acceptedTail.Replace("F42","F39"));
        Text("reused-wallet",proof,acceptedTail.Replace("763.49","872.49"));
        Text("reuse-cost",proof,acceptedTail.Replace("cost 867","cost 169"));
        Text("swapped-id",proof,acceptedTail.Replace("constructionId=900","constructionId=901"));
        Text("quote-for-empty",proof,acceptedTail.Replace("cityId=800","cityId=736"));
        Text("wrong-left",proof,acceptedTail.Replace("110.49 left","110.5 left"));
        Text("wrong-shift",proof,acceptedTail+"\n  - *Affected City Shifts vs previous observation `[L2.4]`*: West: StabTarget `60%->65%`");
        Text("lost-break",proof,acceptedTail[1..]);
        var entries=acceptedTail.Split(" | ");
        Text("missing-head",proof,string.Join(" | ",entries.Where((_,i)=>i!=1)));
        (entries[1],entries[2])=(entries[2],entries[1]);
        Text("swapped-heads",proof,string.Join(" | ",entries));
        foreach(bool first in new[]{true,false}){
            void Deny(string name,Action<JsonNode> change){
                var changed=edit(first?good.Before:good.After,change);
                Test(!Accepted(first?good with{Before=changed}:good with{After=changed},bound,call),
                    (first?"pre-":"post-")+name);
            }
            Deny("empty-length",n=>Home(n).AsObject().Remove("ObservedConstructionQueueLength"));
            Deny("empty-fake",n=>Home(n)["ObservedConstructionQueueLength"]=1);
            Deny("empty-null",n=>Home(n)["ConstructionQueue"]=null);
            Deny("missing",n=>n["Settlements"]!.AsArray().RemoveAt(2));
            Deny("duplicated",n=>n["Settlements"]!.AsArray().Add(Home(n).DeepClone()));
            Deny("owner",n=>Town(n)["OwnerEmpireIndex"]=3);
            Deny("id",n=>Town(n)["SettlementGuid"]=826);
            Deny("name",n=>Town(n)["Name"]="West");
            Deny("noncity",n=>Town(n)["Status"]="Camp");
            Deny("production",n=>Town(n)["IsAbleToProduce"]=false);
            Deny("short-queue",n=>Town(n)["ObservedConstructionQueueLength"]=1);
            Deny("missing-head",n=>Town(n)["ConstructionQueue"]=null);
            Deny("shared",n=>Price(n)["Category"]="EmpireWideConstructionParticipation");
            Deny("other-price",n=>Price(n)["BuyoutMoneyExact"]=866);
            Deny("legacy-price",n=>Price(n)["BuyoutMoneyCost"]=866);
            Deny("moved",n=>Price(n)["DefinitionName"]="Extension_Another");
            Deny("clock",n=>Button(n)["ConstructionQueueFrame"]=300);
            Deny("frozen",n=>Button(n)["Frozen"]=true);
            Deny("allowed",n=>Button(n)["MoneyAllowed"]=false);
            Deny("contradiction",n=>Button(n)["MoneyAffordable"]=!first);
            Deny("unknown",n=>Button(n)["MoneyAffordable"]=null);
            Deny("failure",n=>Price(n)["FailureFlags"]="ConstructionInsideBattle");
            Deny("ui-failure",n=>Button(n)["FailureFlags"]="ConstructionInsideBattle");
            Deny("ambiguous-row",n=>Town(n)["ConstructionQueue"]![1]!["ConstructionId"]=900);
            Deny("tail-index",n=>Town(n)["ConstructionQueue"]![2]!["QueueIndex"]=1);
            Deny("nation",n=>n["Meta"]!["EmpireIndex"]=1);
            Deny("load",n=>n["Meta"]!["LoadId"]="Other");
            Deny("displayed-funds",n=>n["Economy"]!["MoneyStock"]=17);
        }
        void Both(string name,Action<JsonNode> change){
            Test(!Accepted(good with{Before=edit(good.Before,change),After=edit(good.After,change)},bound,call),name);
        }
        Both("second-empty",n=>{Town(n)["ConstructionQueue"]=new JsonArray();Town(n)["ObservedConstructionQueueLength"]=0;});
        Both("cross-city-id",n=>Town(n)["ConstructionQueue"]![2]!["ConstructionId"]=901);
        Both("purchase-id",n=>Town(n)["ConstructionQueue"]![2]!["ConstructionId"]=187);
        Both("order",n=>{
            var list=n["Settlements"]!.AsArray();
            var town=list[1]!.DeepClone();list.RemoveAt(1);list.Add(town);
        });
    }
}
