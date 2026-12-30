using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record SharedCashIndex(J[] Rows);
    Trial(SharedCashIndex fixture):this(new StampedFixture()){
        game="test-game";load="test-load";views=fixture.Rows;
    }

    static void SharedCashControls(Action<bool,string> check)
    {
        void Test(bool ok,string label)=>check(ok,"SharedCash."+label);
        const string item="Extension_Wondrous_Resource16",order="OrderBuyoutAvailableConstruction";
        const string part="Participation_Example",pool="Project_Example";
        const string applied="NativePaymentLuxuryUpgradeAndRetainedSharedHead";
        var (source,_,_,before,after)=DirectDistrictExample();
        JsonNode Node(object o)=>JsonSerializer.SerializeToNode(o)!;
        JsonNode City(JsonNode n)=>n["Settlements"]![0]!;
        JsonNode Head(JsonNode n)=>City(n)["ConstructionQueue"]![0]!;
        JsonNode Card(JsonNode n)=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!;
        JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
        JsonNode Sim(JsonNode n)=>Seat(n)["Simulation"]!;
        JsonNode SourceRow(JsonNode n,int i)=>Seat(n)["OwnSites"]![0]!["Constructions"]![i]!;
        JsonNode Item(JsonNode n,int i)=>City(Sim(n))["Construction"]!["Items"]![i]!;
        JsonNode Project(JsonNode n)=>Sim(n)["Projects"]![0]!;
        JsonNode Extractor(JsonNode n)=>City(Sim(n))["Extractors"]![0]!;
        var ticket=QEdit(source.Primary,n=>{
            n["OrderType"]=order;
            var r=n["ObservedBuyout"]!;
            r["OrderType"]=order;r["OrderCurrencyType"]="Money";r["HasBeenBuyWith"]="Money";
            r["DefinitionName"]=item;r["MoneyPaidExact"]=9;r["InfluencePaidExact"]=0;r["PopulationInvested"]=null;
        });
        J View(J old,bool done)=>QEdit(old,n=>{
            n["Meta"]!["NumberOfMajorEmpires"]=4;
            var town=City(n);
            town["IsAbleToProduce"]=true;town["AttachedTerritoryIndices"]=Node(new[]{41});
            town["CurrentProductionInvested"]=19.5m;town["ObservedConstructionQueueLength"]=2;
            int stamp=done?244:241;
            town["ConstructionQueue"]=Node(Enumerable.Range(0,2).Select(i=>new{
                QueueIndex=i,ConstructionId=200+i,DefinitionName=i==0?part:"Infrastructure_B",
                Category=i==0?"EmpireWideConstructionParticipation":"SettlementImprovement",
                TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,
                ProductionCost=i==0?29:14,ProductionCostExact=i==0?29:14,
                InvestedProduction=i==0?19.5m:2,InvestedProductionExact=i==0?19.5m:2,
                Presentation=new{Frozen=false,ConstructionQueueFrame=stamp,ProductionCostExact=i==0?(int?)null:14,
                    ProductionInvestedExact=i==0?0:2}}));
            n["WondersAndProjects"]=Node(new{EmpireWideConstructions=new[]{new{EmpireIndex=2,IsAllocated=true,
                ProjectReference=new string('A',64),IsFrozen=false,
                VisibleSiteOnly=false,ParticipantsObserved=true,Status="InConstruction",DefinitionName=pool,
                ParticipationDefinitionName=part,ParticipatingSettlementGuids=new[]{736},CostExact=29,InvestedExact=19.5m,TileIndex=1810}}});
            string district=done?item:PriorLuxury;
            var d=town["Districts"]![0]!;
            d["DefinitionName"]=district;d["DistrictType"]="Extension";d["ConstructibleType"]="ExtensionDistrict";
            d["ExtractResource"]=true;d["IsWondrous"]=done;d["ExtractorResourceName"]=done?"Luxury16":null;
            d["ExtractorPoiConstraint"]=done?"Authorized":"AnyLuxuryDeposit";
            var h=n["Map"]!["ExploredHexTiles"]![0]!;
            h["VisibleDistrictGuid"]=1344;h["DistrictName"]=district;h["ResourceDepositName"]="Resource16";h["ResourceDepositIndex"]=56;
            town["DepositDevelopmentOptions"]=Node(new[]{new{TileIndex=1949,Column=49,Row=25,TerritoryIndex=41,DepositIndex=56,
                AlreadyExtracted=true,IsStrategic=false,ResourceName="Resource16",NormalizedResourceId="Luxury16",ExtractorDefinitionName=PriorLuxury}});
            var e=n["Economy"]!;e["MoneyStockRaw"]=done?10232:19232;e["MoneyStockExact"]=done?10.232m:19.232m;
            e["Resources"]=Node(new[]{new{Name="Luxury16",MapResourceName="Resource16",WondrousDefinitionName=item,
                IsDiscovered=true,HasAppeared=true,IsStrategic=false,HaveGodAccess=false,
                ProducedAccessCount=3,TotalAccessCount=5,TotalAccessCountExact=5}});
            var button=town["AvailableConstructions"]![0]!;
            button["DefinitionName"]=item;button["ExtractResource"]=true;button["IsWondrous"]=true;
            button["CanAffordMoneyBuyout"]=true;button["CanBeBoughtOutWithMoney"]=null;button["MoneyInstantExact"]=0;
            button["BuyoutMoneyExact"]=9;button["OrderMoneyBuyoutExact"]=9;button["ExtractorPoiConstraint"]="Authorized";
            button["ExtractorResourceName"]="Luxury16";
            button["RequiredResources"]=Node(new[]{new{IsStrategic=false,MinimalLevelAccess=2,OptimalLevelAccess=2,
                ResourceName="Resource16",ResourceDefinitionName="Luxury16"}});
            if(done)town["AvailableConstructions"]=new JsonArray();
        });
        J Sample(J raw,bool done)=>QEdit(raw,n=>{
            foreach(var key in new[]{"EconomicReadback","BilateralReadback","CommandReadback","TravelReadback","ProjectReadback",
                "ExtractorReadback","Version"})n[key]=1;
            n["Process"]=77;
            var mask=new byte[76*48/8];foreach(int tile in new[]{1949,2023})mask[tile>>3]|=(byte)(1<<(tile&7));
            Seat(n)["VisibleMask"]=Convert.ToBase64String(mask);Seat(n)["ExploredMask"]=Convert.ToBase64String(mask);
            Seat(n)["IsAlive"]=true;
            var items=Enumerable.Range(0,2).Select(i=>new{Id=200+i,Definition=i==0?part:"Infrastructure_B",
                Placed=false,Column=-1,Row=-1,TileIndex=-1,Shared=i==0,Cost=i==0?int.MaxValue:14000,Invested=i==0?0:2000}).ToArray();
            Seat(n)["OwnSites"]=Node(new[]{new{Id=736,Status="City",TileIndex=2023,Column=47,Row=26,Constructions=items}});
            var s=Sim(n);s["ExtractorReadback"]=1;s["UnlistedExtractorReadback"]=1;s["ProjectReadback"]=1;
            s["Balances"]!["Money"]=done?10232:19232;
            s["Projects"]=Node(new[]{new{Contributors=new[]{736},Observed=new{VerifiedSlot=true,Seat=2,
                Participation=part,Project=pool,Status="InConstruction",Tile=1810,Cost=29000,Invested=19500}}});
            var town=City(s);town["Land"]=Node(new{ReverseLinks=true,Territories=new[]{41}});
            town["Construction"]=Node(new{Updated=done?244:241,Count=2,Items=items});
            town["UnlistedExtractors"]=new JsonArray();
            town["Extractors"]=Node(new[]{new{Id=1344,Column=49,Row=25,Territory=41,Definition=done?item:PriorLuxury,
                Inactive="None",Resource="Resource16",Ledger="Luxury16",LocalProduced=1000,DepositAmount=1000,Produced=3000,Access=5000}});
        });
        var w=source with{Order=order,Primary=ticket,
            Args=QJson(new{cityId="736",mode="money",available=true,item,x=49,y=25}),
            Parameters=QJson(new{settlementGuid="736",currency="Money",constructibleName=item,tileIndex="1949"}),
            Before=View(source.Before,false),After=View(source.After,true)};
        var start=Sample(before.Snapshot,false);var end=Sample(after.Snapshot,true);
        Check Row(string stage,string key)=>new(stage,19,2,17,245,key,"Match","bound","bound");
        Check[] passed=[Row("ExecutionPair","single"),Row("ActionFrames","receipt"),
            Row("OrderReceipt","a"),Row("OrderReceipt","b"),Row("GameEffect",w.Kind+".DirectMoneySite")];
        J Index(J view,bool done)=>QJson(new{ActionId="test",ToolName="city_buyout",ActionType=w.Kind,Seq=done?2:1,
            Seat=2,Turn=19,Stage=done?"post_settle":"pre_action",SandboxFrame=done?245:242,
            TimestampUtc=view.P("Meta").S("CapturedAtUtc"),Bytes=System.Text.Encoding.UTF8.GetByteCount(view.GetRawText()),
            Sha256=Digest(view.GetRawText())});
        J FirstRevision(J newer)=>QEdit(newer,n=>{
            Sim(n)["Balances"]!["Money"]=0;
            n["Revision"]=0;n["BeganUtc"]="2026-12-01T00:00:02.500Z";n["Utc"]="2026-12-01T00:00:02.700Z";
        });
        TargetAssessment Review(ActionWitness who,J left,J right,Action<Trial>? change=null,
            Check[]? status=null,Action<JsonNode>? changeIndex=null,bool ordinary=false)
        {
            J first=Index(who.Before,false),last=Index(who.After,true);
            if(changeIndex!=null)last=QEdit(last,changeIndex);
            var t=new Trial(new SharedCashIndex([first,last]));
            void Bind(J raw,J v,bool done)
            {
                var meta=v.P("Meta");int frame=meta.I("SandboxFrame");
                var owner=raw.List("Seats").First();string hash=Digest(v.GetRawText());
                t.revisions[(19,frame)]=done ? [FirstRevision(raw),raw] : [raw];
                t.RegisterDirect(raw,owner.P("Simulation"),meta,hash,19,2,frame,1000,"AsOf");
                t.projectionByView[hash]=owner;
                int offset=t.checks.Count;
                foreach(string key in new[]{"Viewer","Frame"})
                    t.checks.Add(new("SimulationClock",19,2,0,frame,key,"Match","a","a"));
                t.ProjectRows(raw,owner,v,19,2,frame,1000,"AsOf",hash,!done);
                var obs=SampleQuality(19,2,frame,"AsOf",t.checks.Skip(offset));
                t.observationProof[hash]=obs;t.queueSampleRanges[obs]=(offset,t.checks.Count);
                t.NoteQueueSources(raw,owner,v,"AsOf",hash,!done);
            }
            Bind(left,who.Before,false);Bind(right,who.After,true);
            change?.Invoke(t);
            var historic=t.checks.ToArray();
            var result=ordinary?DirectMoneyResult(who,t.directByView[first.S("Sha256")],
                t.directByView[last.S("Sha256")],status??passed):t.DirectResultCore(who,first,last,status??passed);
            if(!historic.SequenceEqual(t.checks))throw new InvalidOperationException("SharedCash: modified existing checks");
            return result;
        }
        bool Match(TargetAssessment r)=>r is {State:"Match",Evidence:applied,
            Pre:{Length:64},Post:{Length:64},NativeBefore:{Length:64},NativeAfter:{Length:64}};
        Test(ReadDirectMoney(w) is {Luxury:{Ledger:"Luxury16"},Retained:true},"luxury");
        Test(Review(w,start,end,ordinary:true) is {State:"Unavailable",Evidence:"IncompleteDirectDistrictReadback"},"legacy");
        Test(Match(Review(w,start,end)),"dual-ledger");
        Test(Match(Review(w,start,end,changeIndex:n=>n["Sha256"]=Digest(w.After.GetRawText()).ToLowerInvariant())),
            "recorder-lowercase-digest");
        IndexFail("digest-truncated",n=>n["Sha256"]=Digest(w.After.GetRawText())[..63]);
        Test(!Match(Review(w,start,end,status:passed[..^1])),"no-effect");
        Test(!Match(Review(w,start,end,status:[..passed,passed[^1]])),"duplicate-effect");
        Test(!Match(Review(w,start,end,status:passed[1..])),"missing-execution");
        Test(!Match(Review(w,start,end,status:passed.Where(x=>x.Key!="b").ToArray())),"missing-receipt");
        void Deny(ActionWitness x,string why)=>Test(Review(x,start,end).State!="Match",why);
        void Raw(string why,Action<JsonNode> edit)=>Test(Review(w,start,QEdit(end,edit)).State!="Match",why);
        void Show(string why,Action<JsonNode> edit)=>Deny(w with{After=QEdit(w.After,edit)},why);
        void Break(string why,Action<Trial> edit)=>Test(Review(w,start,end,edit).State!="Match",why);
        void IndexFail(string why,Action<JsonNode> edit)=>Test(Review(w,start,end,changeIndex:edit).State!="Match",why);
        string finalHash=Digest(w.After.GetRawText());
        Break("no-view",t=>t.directByView.Remove(finalHash));
        Break("no-projection",t=>t.projectionByView.Remove(finalHash));
        Break("no-observation",t=>t.observationProof.Remove(finalHash));
        Break("ambiguous-clock",t=>t.ambiguousQueueKeys.Add((19,2,53)));
        Break("swapped-view",t=>t.queueSourceKeys[(19,2,53)]=Digest(w.Before.GetRawText()));
        Break("missing-amount",t=>t.projectViewCells.RemoveAt(t.projectViewCells.Count-1));
        Break("duplicate-amount",t=>t.projectViewCells.Add(t.projectViewCells[^1]));
        Break("relabelled-local",t=>t.projectViewCells[^1]=t.projectViewCells[^1] with{
            Reading=t.projectViewCells[^1].Reading with{Local="1"}});
        Break("adjacent-frame",t=>t.revisions.Remove((19,245)));
        Break("other-revision",t=>t.revisions[(19,245)][1]=QEdit(end,n=>Item(n,0)["Invested"]=100));
        Break("newer-eligible",t=>t.revisions[(19,245)].Add(QEdit(end,n=>{
            n["Revision"]=2;n["BeganUtc"]="2026-12-01T00:00:04.1Z";n["Utc"]="2026-12-01T00:00:04.9Z";})));
        Break("overlapping-next",t=>t.revisions[(19,245)].Add(QEdit(end,n=>{
            n["Revision"]=2;n["BeganUtc"]="2026-12-01T00:00:04.1Z";n["Utc"]="2026-12-01T00:00:05.1Z";})));
        Test(Match(Review(w,start,end,t=>t.revisions[(19,245)].Add(QEdit(end,n=>{
            n["Revision"]=2;n["BeganUtc"]="2026-12-01T00:00:05.1Z";n["Utc"]="2026-12-01T00:00:05.2Z";
            Item(n,0)["Invested"]=9000;})))),"later-not-used");
        IndexFail("identity",n=>n["ActionId"]="adjacent");
        IndexFail("stage",n=>n["Stage"]="post_accept");
        IndexFail("view-seq",n=>n["Seq"]=3);
        IndexFail("view-seat",n=>n["Seat"]=1);
        IndexFail("view-o",n=>n["SeatObservationSequence"]=54);
        void Echo(JsonNode n){
            n["SeatObservationSequence"]=53;
            n["CapturedAtUtc"]=w.After.P("Meta").S("CapturedAtUtc");
        }
        Test(Match(Review(w,start,end,changeIndex:Echo)),"complete-echo");
        Test(Match(Review(w,start,end,changeIndex:n=>n["TimestampUtc"]="2026-12-01T00:00:06.000Z")),"write-after-capture");
        IndexFail("missing-write",n=>n.AsObject().Remove("TimestampUtc"));
        IndexFail("written-earlier",n=>n["TimestampUtc"]="2026-12-01T00:00:01.000Z");
        IndexFail("missing-length",n=>n.AsObject().Remove("Bytes"));
        IndexFail("wrong-length",n=>n["Bytes"]=n["Bytes"]!.GetValue<int>()+1);
        IndexFail("digest-swap",n=>n["Sha256"]=Digest(w.Before.GetRawText()));
        IndexFail("echo-wrong-observation",n=>{Echo(n);n["SeatObservationSequence"]=54;});
        IndexFail("echo-wrong-time",n=>{Echo(n);n["CapturedAtUtc"]="2026-12-01T00:00:05.001Z";});
        IndexFail("echo-wrong-kind",n=>{Echo(n);n["SeatObservationSequence"]="53";});
        IndexFail("echo-only-time",n=>{Echo(n);n.AsObject().Remove("SeatObservationSequence");});
        IndexFail("echo-only-observation",n=>{Echo(n);n.AsObject().Remove("CapturedAtUtc");});
        IndexFail("view-at",n=>n["CapturedAtUtc"]="2026-12-01T00:00:05.001Z");
        Deny(w with{Args=QEdit(w.Args,n=>n["available"]=false)},"queued-buy");
        Deny(w with{Primary=QEdit(ticket,n=>n["ObservedBuyout"]!["ConstructionId"]=200)},"bought-head");
        Deny(w with{Primary=QEdit(ticket,n=>n["ObservedBuyout"]!["Completed"]=false)},"no-completion");
        Deny(w with{Primary=QEdit(ticket,n=>n["PostOrderResponse"]="Failed")},"post-rejected");
        Deny(w with{Before=QEdit(w.Before,n=>Head(n)["Presentation"]!["ProductionInvestedExact"]=null)},"before-missing");
        Test(Review(w,QEdit(start,n=>SourceRow(n,0)["Invested"]=1000),end).State!="Match","before-stale");
        Raw("wrong-seat",n=>Seat(n)["Seat"]=1);
        Raw("not-alive",n=>Seat(n)["IsAlive"]=false);
        Raw("wrong-game",n=>n["Game"]="elsewhere");
        Raw("wrong-load",n=>n["Load"]="other");
        Raw("process",n=>n["Process"]=101);
        Raw("wrong-scale",n=>n["One"]=100);
        Raw("wrong-tick",n=>Sim(n)["Frame"]=245);
        Raw("overlap",n=>n["BeganUtc"]="2026-12-01T00:00:02Z");
        Raw("late",n=>n["Utc"]="2026-12-01T00:00:05.001Z");
        Raw("hidden",n=>Seat(n)["VisibleMask"]="AA==");
        Raw("cash",n=>Sim(n)["Balances"]!["Money"]=10231);
        Raw("influence",n=>Sim(n)["Balances"]!["Influence"]=84451);
        Raw("no-upgrade",n=>Extractor(n)["Definition"]=PriorLuxury);
        Raw("other-extractor",n=>Extractor(n)["Id"]=777);
        Raw("other-tile",n=>Extractor(n)["Row"]=24);
        Raw("unlisted",n=>City(Sim(n))["UnlistedExtractors"]!.AsArray().Add(4));
        Raw("no-project-protocol",n=>Sim(n)["ProjectReadback"]=0);
        Raw("wrong-coordinate-type",n=>SourceRow(n,0)["Column"]="-1");
        Raw("wrong-local-id",n=>Item(n,0)["Id"]=202);
        Raw("missing-price",n=>SourceRow(n,0).AsObject().Remove("Cost"));
        Raw("zero-price",n=>Item(n,0)["Cost"]=0);
        Raw("sentinel-paid",n=>Item(n,0)["Invested"]=int.MaxValue);
        Raw("local-not-total",n=>Item(n,0)["Invested"]=19500);
        Raw("projection-not-local",n=>SourceRow(n,0)["Invested"]=19500);
        Raw("tail-cost",n=>Item(n,1)["Cost"]=14001);
        Raw("tail-invested",n=>Item(n,1)["Invested"]=1999);
        Raw("tail-definition",n=>Item(n,1)["Definition"]="OTHER");
        Raw("tail-site",n=>Item(n,1)["Placed"]=true);
        Raw("tail-local",n=>SourceRow(n,1)["Invested"]=1999);
        Raw("tail-shared",n=>Item(n,1)["Shared"]=true);
        Raw("project-identity",n=>Project(n)["Observed"]!["Participation"]="Different");
        Raw("project-duplicate",n=>Sim(n)["Projects"]!.AsArray().Add(Project(n).DeepClone()));
        Raw("contributors",n=>Project(n)["Contributors"]!.AsArray().Add(736));
        Raw("alias",n=>Project(n)["Contributors"]![0]="736");
        Raw("unsigned",n=>Project(n)["Observed"]!["VerifiedSlot"]=false);
        Raw("project-cost",n=>Project(n)["Observed"]!["Cost"]=29001);
        Raw("project-paid",n=>Project(n)["Observed"]!["Invested"]=19499);
        Show("other-id",n=>Head(n)["ConstructionId"]=201);
        Show("other-slot",n=>Head(n)["QueueIndex"]=1);
        Show("pooled-ui",n=>Head(n)["Presentation"]!["ProductionInvestedExact"]=19.5m);
        Show("absent-price",n=>Head(n)["Presentation"]!.AsObject().Remove("ProductionCostExact"));
        Show("ui-zero-price",n=>Head(n)["Presentation"]!["ProductionCostExact"]=0);
        Show("stale-head",n=>Head(n)["Presentation"]!["ConstructionQueueFrame"]=241);
        Show("wrong-mirror",n=>Head(n)["InvestedProduction"]=0);
        Show("wrong-price",n=>Head(n)["ProductionCostExact"]=30);
        Show("wrong-progress",n=>City(n)["CurrentProductionInvested"]=0);
        Show("tail-ui",n=>City(n)["ConstructionQueue"]![1]!["Presentation"]!["ProductionCostExact"]=null);
        Show("no-participants",n=>Card(n)["ParticipantsObserved"]=false);
        Show("other-member",n=>Card(n)["ParticipatingSettlementGuids"]![0]=737);
        Show("public-only",n=>Card(n)["VisibleSiteOnly"]=true);
        Show("other-status",n=>Card(n)["Status"]="Freezed");
        Show("no-project-link",n=>Card(n)["ParticipationDefinitionName"]="Wrong");
        Show("other-step",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
        J PartnerView(J original,int block=302)=>QEdit(original,n=>{
            Card(n)["ParticipatingSettlementGuids"]=Node(new[]{737,736});
            var other=Head(n).DeepClone();other["ConstructionId"]=block;
            n["Settlements"]!.AsArray().Add(Node(new{SettlementGuid=737,Status="City",TileIndex=2100,
                Column=48,Row=27,CurrentProductionInvested=19.5m,ObservedConstructionQueueLength=1,
                AvailableConstructions=Array.Empty<int>(),Districts=Array.Empty<int>(),ConstructionQueue=new[]{other}}));
        });
        J PartnerSample(J original,int block=302)=>QEdit(original,n=>{
            Project(n)["Contributors"]=Node(new[]{736,737});
            var line=Item(n,0).DeepClone();line["Id"]=block;
            var projected=SourceRow(n,0).DeepClone();projected["Id"]=block;
            Seat(n)["OwnSites"]!.AsArray().Add(Node(new{Id=737,Column=48,Row=27,TileIndex=2100,Status="City",Constructions=new[]{projected}}));
            Sim(n)["Settlements"]!.AsArray().Add(Node(new{Id=737,Column=48,Row=27,Status="City",Extractors=Array.Empty<int>(),
                Construction=new{Count=1,Updated=City(Sim(n))["Construction"]!["Updated"]!.GetValue<int>(),Items=new[]{line}}}));
        });
        var peers=w with{Before=PartnerView(w.Before),After=PartnerView(w.After)};
        var earlier=PartnerSample(start);var later=PartnerSample(end);
        Test(Match(Review(peers,earlier,later)),"two-members");
        // Cash and the visible state remain bound. Require the same native extractor
        // in the purchasing city, never a join on totals or on the resource name.
        var paidSite=ReadDirectMoney(peers)??throw new InvalidOperationException("SharedCash: site");
        var resource=paidSite.Luxury??throw new InvalidOperationException("SharedCash: resource");
        J Department(J snapshot)=>snapshot.List("Seats").Single(r=>r.I("Seat")==peers.Seat).P("Simulation");
        bool? HasPlant(J snapshot,bool settled){
            var view=settled?peers.After:peers.Before;
            var meta=view.P("Meta");var actual=Department(snapshot);
            var witness=new SimulationWitness(peers.T,peers.Seat,meta.I("SandboxFrame"),
                meta.I("WorldWidth"),meta.I("WorldHeight"),snapshot.I("One"),actual,Digest(actual.GetRawText()),snapshot);
            var home=settled?paidSite.Order.Last:paidSite.Order.First;
            var place=actual.List("Settlements").Single(r=>r.P("Id").Value()==paidSite.Order.City);
            return NativeLuxury(witness,view,home,place,paidSite,resource,settled);
        }
        Test(paidSite is {District:"1344",Order:{City:"736",Tile:1949,Paid:9m,Before:19.232m,After:10.232m}} &&
            resource is {Key:"Resource16",Ledger:"Luxury16",Produced:3m,Total:5m} &&
            HasPlant(earlier,false) is true && HasPlant(later,true) is true,"row.same-access");
        JsonArray Plants(JsonNode sample,int pos)=>Sim(sample)["Settlements"]![pos]!["Extractors"]!.AsArray();
        void NoPlant(string name,Action<JsonNode> change,bool settled=true){
            var sourceSample=settled?later:earlier;
            var mutated=QEdit(sourceSample,change);
            var direct=settled?Review(peers,earlier,mutated):Review(peers,mutated,later);
            Test(Department(sourceSample).P("Balances").GetRawText()==Department(mutated).P("Balances").GetRawText() &&
                HasPlant(mutated,settled) is not true && direct.State!="Match","row."+name);
        }
        NoPlant("already-upgraded",n=>Extractor(n)["Definition"]=item,false);
        NoPlant("wrong-prior-ledger",n=>Extractor(n)["Ledger"]="Luxury61",false);
        NoPlant("absent-after-charge",n=>Plants(n,0).Clear());
        NoPlant("only-peer",n=>{
            Plants(n,1).Add(Extractor(n).DeepClone());
            Plants(n,0).Clear();
        });
        NoPlant("two-cities-same-key",n=>Plants(n,1).Add(Extractor(n).DeepClone()));
        NoPlant("peer-reuses-id",n=>{
            var copy=Extractor(n).DeepClone();copy["Column"]=50;Plants(n,1).Add(copy);
        });
        NoPlant("peer-reuses-spot",n=>{
            var copy=Extractor(n).DeepClone();copy["Id"]=1345;Plants(n,1).Add(copy);
        });
        NoPlant("split-fulfilment",n=>{
            var other=Extractor(n).DeepClone();other["Id"]=1345;other["Column"]=50;
            Plants(n,1).Add(other);Extractor(n)["Definition"]=PriorLuxury;
        });
        NoPlant("different-valid-definition",n=>Extractor(n)["Definition"]="Extension_Wondrous_Resource17");
        NoPlant("near-definition",n=>Extractor(n)["Definition"]=item+"0");
        NoPlant("case-alias",n=>Extractor(n)["Definition"]=item.ToLowerInvariant());
        NoPlant("resource-alias",n=>Extractor(n)["Resource"]="Resource160");
        NoPlant("wrong-ledger",n=>Extractor(n)["Ledger"]="Luxury61");
        NoPlant("zero-local-with-global-stock",n=>{
            Extractor(n)["DepositAmount"]=0;Extractor(n)["LocalProduced"]=0;
        });
        NoPlant("no-local-reading",n=>Extractor(n).AsObject().Remove("LocalProduced"));
        NoPlant("wrong-deposit-amount",n=>Extractor(n)["DepositAmount"]=999);
        NoPlant("other-total-access",n=>Extractor(n)["Access"]=5001);
        NoPlant("inactive",n=>Extractor(n)["Inactive"]="CityBesieged");
        // Re-index each mutation, keeping the payment and both native queues identical.
        ActionWitness BothViews(Action<JsonNode> edit)=>peers with{
            Before=QEdit(peers.Before,edit),After=QEdit(peers.After,edit)};
        void Incomplete(ActionWitness x,string key)=>Test(Review(x,earlier,later) is
            {State:"Unavailable",Evidence:"IncompleteDirectDistrictReadback"},key);
        var otherReference=new string('B',64);
        Test(Match(Review(BothViews(n=>Card(n)["ProjectReference"]=otherReference),earlier,later)),"other-stable-reference");
        Incomplete(peers with{After=QEdit(peers.After,n=>Card(n)["ProjectReference"]=otherReference)},"allocation-replaced");
        Incomplete(BothViews(n=>Card(n).AsObject().Remove("ProjectReference")),"no-project-reference");
        Incomplete(BothViews(n=>Card(n)["ProjectReference"]=new string('a',64)),"reference-case");
        Incomplete(BothViews(n=>Card(n)["ProjectReference"]=new string('A',63)),"reference-length");
        Incomplete(BothViews(n=>Card(n)["ProjectReference"]=JsonNode.Parse(new string('1',64))),"reference-number");
        Incomplete(BothViews(n=>Card(n)["IsFrozen"]=true),"project-frozen");
        Incomplete(BothViews(n=>Card(n).AsObject().Remove("IsFrozen")),"freeze-unknown");
        Incomplete(BothViews(n=>Card(n)["IsFrozen"]="false"),"freeze-not-boolean");
        Incomplete(peers with{Before=QEdit(peers.Before,n=>Head(n)["Presentation"]!["Frozen"]=true)},"purchaser-head-frozen");
        Incomplete(peers with{After=QEdit(peers.After,n=>n["Settlements"]![1]!["ConstructionQueue"]![0]!
            ["Presentation"]!["Frozen"]=true)},"partner-head-frozen");
        Test(Review(w with{After=peers.After},start,later).State!="Match","member-entered");
        Test(Review(peers with{After=PartnerView(w.After,303)},earlier,PartnerSample(end,303)).State!="Match","peer-replaced");
        Test(Review(peers,earlier,QEdit(later,n=>Sim(n)["Settlements"]![1]!["Construction"]!["Items"]![0]!["Shared"]=false)).State!="Match","peer-local-flag");
        Test(Review(w with{After=QEdit(w.After,n=>Card(n)["TileIndex"]=1811)},start,
            QEdit(end,n=>Project(n)["Observed"]!["Tile"]=1811)).State!="Match","matching-new-site");
        var repriced=QEdit(w.After,n=>{
            var line=City(n)["ConstructionQueue"]![1]!;
            line["ProductionCost"]=15;line["ProductionCostExact"]=15;line["Presentation"]!["ProductionCostExact"]=15;
        });
        Test(Review(w with{After=repriced},start,QEdit(end,n=>{
            Item(n,1)["Cost"]=15000;SourceRow(n,1)["Cost"]=15000;
        })).State!="Match","joint-tail-reprice");
        var repaid=QEdit(w.After,n=>{
            Card(n)["InvestedExact"]=20;Head(n)["InvestedProduction"]=20;Head(n)["InvestedProductionExact"]=20;
            City(n)["CurrentProductionInvested"]=20;
        });
        Test(Review(w with{After=repaid},start,QEdit(end,n=>Project(n)["Observed"]!["Invested"]=20000)).State!="Match",
            "joint-project-progress");
    }
}
