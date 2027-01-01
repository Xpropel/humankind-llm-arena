using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Assume an already-verified immediate echo. The two provider clocks,
    // index writes, order and tool are checked by the production branch.
    static void UnavailableScienceBuyoutControls(Action<bool,string> check)
    {
        var seed=TimedFoodExample(false);
        string At(int ms,int ticks=0)=>DateTimeOffset.UnixEpoch.AddMilliseconds(ms).AddTicks(ticks).ToString("O");
        const string name="Extension_Sample";
        const string lead="- **Updated this turn** ScienceStock=unknown, Research=(unavailable)\n\n";
        const string header="Native completion confirmed for Extension_Sample in settlement 17 using Money. "+
            "Native payment 0 Money. Later cityId=17 F7 | Jobs assigned/slots Food 1/2, Industry 1/2, Money 1/2, Science 1/2 | "+
            "Head [0] Building_A Flags=None Frozen=False MoneyPrice=3 MoneyAffordable=False Treasury=-82.125.";
        const string asset="Own cityId=17 F4 -> F7 | District (2,1) now Extension_Sample | Purchased constructionId=12 "+
            "districtId=72 | Treasury -82.125 -> -82.125 Money. Other changes may be included.";
        const string progress="- **[ERA STAR PROGRESS]**: Builder Stars `40 -> 41` [MAXED L3/3] | "+
            "EraStars=`6 earned (no threshold listed)` (live anytime via `view_panel(tab=\"cultures\")`).";
        const string message=header+"\n"+asset+"\n"+progress;
        J View(bool after)=>FlagEdit(after?seed.W.After:seed.W.Before,v=>{
            var meta=v["Meta"]!;
            meta["WorldWrap"]=true;meta["NumberOfMajorEmpires"]=4;
            var e=v["Economy"]!;
            e["MoneyStockRaw"]=-82125;e["MoneyStockExact"]=-82.125m;e["MoneyStock"]=-82.125f;
            v["Technology"]=JsonSerializer.SerializeToNode(new{QueueObserved=false,QueueSource=(string?)null,
                QueueViewerEmpireIndex=(int?)null,Queue=Array.Empty<object>(),ResearchStockExact=(decimal?)null,
                CurrentResearchStock=(float?)null});
            v["EraAndCulture"]=JsonSerializer.SerializeToNode(new{CurrentEraIndex=6,EraStarsEarned=6,EraStarsRequired=0,
                EraStars=new[]{
                    new{DefinitionName="Fame_EraStar_Builder",Orientation="Builder",LocalizedName="Builder Stars",
                        UnlockedLevel=3,MaxLevel=3,CurrentScoreExact=after?41:40,NextThresholdExact=(int?)null},
                    new{DefinitionName="Fame_EraStar_Farmer",Orientation="Farmer",LocalizedName="Farmer Stars",
                        UnlockedLevel=1,MaxLevel=3,CurrentScoreExact=12,NextThresholdExact=(int?)20}}});
            var city=v["Settlements"]![0]!;
            city["Districts"]=JsonSerializer.SerializeToNode(new[]{new{DistrictGuid=72,TileIndex=12,Column=2,Row=1,
                DefinitionName=after?name:"Exploitation",DistrictType=after?"Extension":"Exploitation",
                ExtractResource=false,InactiveFlags="None"}});
            var q=city["ConstructionQueue"]!;
            q[after?0:1]!["Presentation"]!["MoneyAffordable"]=false;
            if(!after){
                var head=q[0]!;
                head["DefinitionName"]=name;head["Category"]="ExtensionDistrict";
                head["TargetTileIndex"]=12;head["TargetColumn"]=2;head["TargetRow"]=1;
                head["BuyoutMoneyExact"]=0;head["BuyoutMoneyCost"]=0;
            }
            v["Map"]=JsonSerializer.SerializeToNode(new{HexTilesIncluded=true,
                ExploredHexTiles=new[]{new{TileIndex=12,Column=2,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible",
                    VisibleDistrictGuid=after?(int?)72:null,DistrictName=after?name:""}},
                ExploredTerritories=new[]{new{TerritoryIndex=4,OwnerEmpireIndex=0,SettlementGuid=17,SettlementCenterTileIndex=11}}});
        });
        var before=View(false);var after=View(true);
        (ActionWitness W,J Row,J Tool) Example(string prefix=lead,string vm=message,string tail="")
        {
            string main="SUCCESS: "+vm,body=prefix+main+tail;
            J Order(J original,bool audit)=>FlagEdit(original,o=>{
                o["VerificationMessage"]=vm;
                if(audit){o["PhaseKind"]="Interactive";o["TimestampUtc"]=At(8000);}
                var stamp=o["ObservedBuyout"]!;
                stamp["DefinitionName"]=name;stamp["MoneyPaidExact"]=0;stamp["TileIndex"]=12;
            });
            object Part(string text)=>new{Chars=text.Length,Sha256=Digest(text)};
            var tool=FlagEdit(seed.Tool,t=>{
                t["IsEndTurnGate"]=false;t["TargetKey"]="17:queue";t["TimestampUtc"]=At(9000);
                var proof=t["Delivery"]!;
                proof["BodyChars"]=body.Length;proof["BodySha256"]=Digest(body);
                proof["OrderText"]=JsonSerializer.SerializeToNode(new{Schema=1,Action="buyout_construction",
                    Leading=Part(prefix),Reply=Part(main),Trailing=tail.Length==0?null:Part(tail)});
            });
            return (seed.W with{Before=before,After=after,Body=body,Primary=Order(seed.W.Primary,false)},
                Order(seed.Row,true),tool);
        }
        J Call(int seq,int round,int ms)=>FlagJson(new{Turn=12,EmpireIndex=0,CallSequence=seq,
            Round=round,SubPhaseIndex=1,PhaseKind="Interactive",TimestampUtc=At(ms),TotalElapsedMs=1500});
        J Page(J view,bool last)=>FlagJson(new{Turn=12,Seat=0,Seq=last?22:21,
            SandboxFrame=view.At("Meta.SandboxFrame").GetInt32(),Stage=last?"post_settle":"pre_action",
            ActionType="buyout_construction",ToolName="city_buyout",ActionId="food",
            Sha256=Digest(view.GetRawText()),TimestampUtc=At(last?7000:5000)});
        // The first view was read at 3s, before the model replied at 4s.
        var issuing=Call(11,5,4000);
        var receiving=Call(14,6,12000);
        void C(string label,bool ok)=>check(ok,"UnavailableScienceBuyout."+label);
        void Case(string label,ActionWitness w,J row,J tool,bool expected=false,int slot=0,int count=1,
            J[]? providers=null,J[]? index=null)
        {
            var trial=new Trial(new TransitControl([row],[tool]),providers??[issuing,receiving],
                index??[Page(w.Before,false),Page(w.After,true)],"example","A");
            trial.CheckPurchase(w,tool,row,slot,count);
            var results=trial.checks.ToArray();
            bool Exact(string stage,string key)=>results.Where(r=>r.Stage==stage && r.Key==key)
                .ToArray() is [{Status:"Match"}];
            bool unchanged=Exact("GameEffect",w.Kind+".SelectedPaymentAndQueue") && Exact("GameEffect",w.Kind+".Asset") &&
                Exact("PurchasePrice",w.Kind+".PreOrderQuote") && Exact("PurchasePrice",w.Kind+".NetChange");
            C(label,expected?unchanged &&
                Exact("PurchaseEnvelope","OrderText") && Exact("PurchaseIdentity",w.Kind+".RetainedDistrictAndQueue") &&
                Exact("PurchaseDetail",w.Kind+".LocationItemFramesAndTreasury") &&
                Exact("FeedbackFacts",w.Kind+".CityItemPaymentHeadAndBalance"):
                (!label.StartsWith("clock-",StringComparison.Ordinal) || unchanged &&
                    results.Any(r=>r.Stage=="PurchaseEnvelope" && r.Key=="OrderText" && r.Status=="Unbound")) &&
                !results.Any(r=>r.Status=="Match" &&
                    r.Stage is "PurchaseEnvelope" or "PurchaseIdentity" or "PurchaseDetail" or "FeedbackFacts"));
        }
        var good=Example();
        Case("bound",good.W,good.Row,good.Tool,true);
        var first=Page(before,false);var lastPage=Page(after,true);
        J Written(J row,int ms,int ticks=0)=>FlagEdit(row,x=>x["TimestampUtc"]=At(ms,ticks));
        void Clock(string label,bool expected=false,J[]? providers=null,J[]? index=null,J? row=null,J? tool=null)=>
            Case("clock-"+label,good.W,row??good.Row,tool??good.Tool,expected,providers:providers,index:index);
        Clock("same-write-tick",true,row:Written(good.Row,7000),tool:Written(good.Tool,7000));
        Clock("fresh-input",true,providers:[Written(issuing,2000),receiving]);
        Clock("unchanged-foreign-interleave",true,
            providers:[issuing,FlagEdit(Call(12,2,6500),x=>x["EmpireIndex"]=2),receiving],
            index:[first,FlagJson(new{Turn=12,Seat=2,Seq=22}),FlagEdit(lastPage,x=>x["Seq"]=23)]);
        Clock("duration-margin",true,providers:[issuing,Written(receiving,10500,50)]);
        Clock("duration-overlap",providers:[issuing,Written(receiving,10500,49)]);
        Clock("duration-missing",providers:[issuing,FlagEdit(receiving,x=>x.AsObject().Remove("TotalElapsedMs"))]);
        Clock("duration-zero",providers:[issuing,FlagEdit(receiving,x=>x["TotalElapsedMs"]=0)]);
        Clock("source-at-index",providers:[Written(issuing,5000),receiving]);
        Clock("input-at-index",providers:[Written(issuing,2000),receiving],index:[Written(first,3000),lastPage]);
        Clock("index-at-output",index:[Written(first,6000),lastPage]);
        Clock("output-at-index",index:[first,Written(lastPage,6000)]);
        Clock("logged-before-post",row:Written(good.Row,6999));
        Clock("tool-before-order",tool:Written(good.Tool,7999));
        Clock("tool-before-observation",tool:Written(good.Tool,5999));
        Clock("late-tool",tool:Written(good.Tool,12001));
        Clock("missing-tool-time",tool:FlagEdit(good.Tool,x=>x.AsObject().Remove("TimestampUtc")));
        Clock("missing-order-time",row:FlagEdit(good.Row,x=>x["TimestampUtc"]=null));
        Clock("shifted-zone",row:FlagEdit(good.Row,x=>
            x["TimestampUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(8).ToOffset(TimeSpan.FromHours(1)).ToString("O")));
        Clock("duplicate-call",providers:[issuing,receiving,receiving]);
        Clock("other-receiver",providers:[issuing,FlagEdit(receiving,x=>x["EmpireIndex"]=1)]);
        Clock("new-phase",providers:[issuing,FlagEdit(receiving,x=>x["SubPhaseIndex"]=2)]);
        Clock("intervening-call",providers:[issuing,Call(12,6,9000),receiving]);
        Clock("missing-source",providers:[receiving]);
        Clock("missing-index",index:[first]);
        Clock("duplicate-index",index:[first,lastPage,lastPage]);
        Clock("other-action",index:[first,FlagEdit(lastPage,x=>x["ActionId"]="other")]);
        Clock("other-stage",index:[first,FlagEdit(lastPage,x=>x["Stage"]="post_verify")]);
        Clock("other-frame",index:[first,FlagEdit(lastPage,x=>x["SandboxFrame"]=8)]);
        Clock("reused-index",index:[first,FlagEdit(lastPage,x=>x["Seq"]=21)]);
        Clock("same-seat-interleave",index:[first,FlagJson(new{Turn=12,Seat=0,Seq=22,ActionId="other"}),
            FlagEdit(lastPage,x=>x["Seq"]=23)]);
        Clock("partial-capture-echo",index:[first,FlagEdit(lastPage,x=>x["SeatObservationSequence"]=8)]);
        C("other-progress-rules-unchanged",DirectDistrictStars(good.W)==null &&
            ScopedProgress(good.W,false,maxedBuilder:true)==null);
        ActionWitness Both(Action<JsonNode> change)=>good.W with{Before=FlagEdit(before,change),After=FlagEdit(after,change)};
        var ordinary=Both(v=>v["EraAndCulture"]!["EraStarsRequired"]=8);
        C("ordinary-threshold-preserved",ScopedProgress(ordinary,false,maxedBuilder:true)=="\n"+
            progress.Replace("6 earned (no threshold listed)","6/8"));
        void Body(string label,string prefix=lead,string vm=message,string tail="")
        {
            var x=Example(prefix,vm,tail);
            Case(label,x.W,x.Row,x.Tool);
        }
        // Rebuild every digest for textual counterexamples.
        Body("false-zero",lead.Replace("unknown","0"));
        Body("false-empty",lead.Replace("unavailable","empty"));
        Body("other-leading-counter",lead.Replace("ScienceStock","Money"));
        Body("single-line-break",lead[..^1]);
        Body("duplicate-alert",lead[..^1]+lead);
        Body("extra-notice",tail:"\n- **Updated this turn** Money=0");
        Body("wrong-charge",vm:message.Replace("payment 0","payment 3"));
        Body("wrong-head",vm:message.Replace("Price=3","Price=4"));
        Body("wrong-census",vm:message.Replace("Food 1/2","Food 2/2"));
        Body("wrong-position",vm:message.Replace("(2,1)","(1,1)"));
        Body("wrong-asset",vm:message.Replace("districtId=72","districtId=73"));
        Body("wrong-construction",vm:message.Replace("constructionId=12","constructionId=10"));
        Body("wrong-treasury",vm:message.Replace("-> -82.125","-> -82.124"));
        Body("wrong-progress",vm:message.Replace("40 -> 41","40 -> 42"));
        Body("wrong-count",vm:message.Replace("6 earned","7 earned"));
        Body("missing-progress",vm:header+"\n"+asset);
        Body("duplicate-progress",vm:message+"\n"+progress);
        Body("unrelated-line",vm:message+"\n- Extra notice");

        void Witness(string label,ActionWitness w)=>Case(label,w,good.Row,good.Tool);
        Witness("missing-receiver",good.W with{ExactReceiver=0});
        Witness("same-call",good.W with{ExactReceiver=11});
        Witness("delivery-missing",good.W with{Delivery="LastBatch"});
        Witness("wrong-session",good.W with{Phase=2});
        Witness("ordinary-threshold",ordinary);
        Witness("not-final-era",Both(v=>v["EraAndCulture"]!["CurrentEraIndex"]=5));
        Witness("wrong-empire-type",Both(v=>v["Meta"]!["EmpireGuid"]="1"));
        Witness("missing-threshold",Both(v=>v["EraAndCulture"]!["EraStars"]![1]!.AsObject().Remove("NextThresholdExact")));
        Witness("both-wallet-values-changed",Both(v=>{
            v["Economy"]!["MoneyStockRaw"]=-81125;v["Economy"]!["MoneyStockExact"]=-81.125m;v["Economy"]!["MoneyStock"]=-81.125f;
        }));
        Witness("other-ticket",good.W with{Primary=FlagEdit(good.W.Primary,n=>n["ActionId"]="other")});
        Witness("extra-payment",good.W with{Primary=FlagEdit(good.W.Primary,n=>n["ObservedBuyout"]!["MoneyPaidExact"]=1)});
        J MissingInfluence(J order)=>FlagEdit(order,n=>n["ObservedBuyout"]!.AsObject().Remove("InfluencePaidExact"));
        Case("missing-influence",good.W with{Primary=MissingInfluence(good.W.Primary)},MissingInfluence(good.Row),good.Tool);
        Case("multiple-orders",good.W,good.Row,good.Tool,count:2);
        Case("wrong-slot",good.W,good.Row,good.Tool,slot:1);
        Case("end-gate",good.W,good.Row,FlagEdit(good.Tool,n=>n["IsEndTurnGate"]=true));
        Case("other-error",good.W,good.Row,FlagEdit(good.Tool,n=>n["ErrorCode"]=false));
        void Ledger(string label,Action<JsonNode> alter)=>Case(label,good.W,FlagEdit(good.Row,alter),good.Tool);
        Ledger("other-receipt",o=>o["ReceiptId"]="other");
        Ledger("stale-ledger",o=>o["VerificationMessage"]=header);
        Ledger("wrong-payment-stamp",o=>o["ObservedBuyout"]!["MoneyPaidExact"]=2);
        Ledger("wrong-order",o=>o["OrderType"]="OrderBuyoutAvailableConstruction");
        Ledger("wrong-response",o=>o["PostOrderResponseValue"]=2);
        Ledger("wrong-phase",o=>o["PhaseKind"]="WakeUp");
        void Delivery(string label,Action<JsonNode> alter)=>Case(label,good.W,good.Row,
            FlagEdit(good.Tool,t=>alter(t["Delivery"]!)));
        Delivery("unsigned",d=>d.AsObject().Remove("OrderText"));
        Delivery("wrong-body-digest",d=>d["BodySha256"]=Digest(header));
        Delivery("wrong-prefix-digest",d=>d["OrderText"]!["Leading"]!["Sha256"]=Digest(message));
        Delivery("wrong-main-digest",d=>d["OrderText"]!["Reply"]!["Sha256"]=Digest(message));
        Delivery("prefix-offset",d=>d["OrderText"]!["Leading"]!["Chars"]=lead.Length-1);
        Delivery("absent-tail-declaration",d=>d["OrderText"]!.AsObject().Remove("Trailing"));
        Delivery("unrelated-alert",d=>d["ReadAlert"]=new JsonObject());
        Delivery("stale-input-clock",d=>d["InputObservation"]=8);
        Delivery("wrong-output-clock",d=>d["ReturnedCapturedAtUtc"]=d["InputCapturedAtUtc"]!.GetValue<string>());

        void ViewCase(string label,bool last,Action<JsonNode> change)=>Witness(label,last?
            good.W with{After=FlagEdit(after,change)}:good.W with{Before=FlagEdit(before,change)});
        foreach(bool last in new[]{false,true}){
            void Tech(string label,Action<JsonNode> change)=>ViewCase((last?"post-":"pre-")+label,last,v=>change(v["Technology"]!));
            Tech("observed-empty",x=>x["QueueObserved"]=true);
            Tech("missing-flag",x=>x.AsObject().Remove("QueueObserved"));
            Tech("reported-source",x=>x["QueueSource"]="Simulation.TechnologyQueue");
            Tech("other-owner",x=>x["QueueViewerEmpireIndex"]=2);
            Tech("queue-present",x=>x["Queue"]!.AsArray().Add(new JsonObject()));
            Tech("queue-missing",x=>x.AsObject().Remove("Queue"));
            Tech("known-stock",x=>x["ResearchStockExact"]=0);
            Tech("legacy-stock",x=>x["CurrentResearchStock"]=0);
            Tech("stock-omitted",x=>x.AsObject().Remove("CurrentResearchStock"));
        }
        ViewCase("other-empire",false,v=>v["Meta"]!["EmpireGuid"]=2);
        ViewCase("other-load",true,v=>v["Meta"]!["LoadId"]="another");
        ViewCase("other-version",false,v=>v["Meta"]!["BridgeVersion"]="0.6.19");
        ViewCase("not-live",true,v=>v["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
        ViewCase("wrong-balance",true,v=>v["Economy"]!["MoneyStockRaw"]=-82124);
        ViewCase("wrong-scale",false,v=>v["Economy"]!["FixedPointScale"]=100);
        ViewCase("missing-price",false,v=>v["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=null);
        ViewCase("nonzero-quote",false,v=>v["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyCost"]=3);
        ViewCase("later-price-conflict",true,v=>v["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyCost"]=4);
        ViewCase("blocked-purchase",false,v=>v["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["MoneyAllowed"]=false);
        ViewCase("other-threshold",true,v=>v["EraAndCulture"]!["EraStarsRequired"]=7);
        ViewCase("changed-score",false,v=>v["EraAndCulture"]!["EraStars"]![0]!["CurrentScoreExact"]=39);
        ViewCase("changed-other-score",true,v=>v["EraAndCulture"]!["EraStars"]![1]!["CurrentScoreExact"]=13);
        ViewCase("changed-other-target",true,v=>v["EraAndCulture"]!["EraStars"]![1]!["NextThresholdExact"]=21);
        ViewCase("threshold-present",true,v=>v["EraAndCulture"]!["EraStars"]![0]!["NextThresholdExact"]=42);
    }
}
