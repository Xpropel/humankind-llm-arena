using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CampListingControls(Action<bool,string> check)
    {
        var basic=InvestorExample(alternate:true);
        static JsonNode Home(JsonNode n)=>n["Settlements"]![0]!;
        static JsonNode City(JsonNode n)=>n["Settlements"]![1]!;
        static JsonNode Ledger(JsonNode n)=>n["Economy"]!["Resources"]![0]!;
        static JsonNode Star(JsonNode n)=>n["EraAndCulture"]!["EraStars"]![0]!;
        static void Move(JsonNode n,int tile){n["TileIndex"]=tile;n["Column"]=tile%76;n["Row"]=tile/76;}
        J View(bool post)=>FlagEdit(post?basic.W.After:basic.W.Before,n=>{
            var home=Home(n);
            if(!post)home["Districts"]!.AsArray().Clear();
            home["OwnDistrictsTotalCount"]=0;home["ExtensionDistrictsCount"]=post?2:1;
            foreach(int tile in new[]{1295,1296})home["Districts"]!.AsArray().Add(new JsonObject{
                {"DistrictGuid",tile+500},{"TileIndex",tile},{"Column",tile%76},{"Row",tile/76},
                {"DefinitionName",tile==1295?"Extension_Outpost":"Exploitation"},{"ExtractResource",null}});
            n["Map"]!["ExploredTerritories"]![0]!["ExploredResourceDeposits"]![0]!["ProvidedAccessCount"]=4;
            var ledger=Ledger(n);var receipt=ledger["Receipt"]!;
            ledger["ProducedAccessCount"]=post?21:17;ledger["TotalAccessCount"]=post?21:17;ledger["TotalAccessCountExact"]=post?21:17;
            ledger["ExtractedInOwnTerritories"]=17;ledger["DepositsInOwnTerritories"]=25;
            receipt["Cities"]=17;receipt["Outposts"]=post?4:0;
            if(post)receipt["AccessesFromOutposts"]![0]!["Value"]=4;
            var city=City(n);city["Name"]="Ares";
            city["LiveMeasures"]!["Growth"]=new JsonObject{{"Net",3m}};
            city["LiveMeasures"]!["ExactYields"]!["Industry"]=post?237.5m:232.5m;
            for(int j=0;j<2;j++){
                var item=city.DeepClone();item["SettlementGuid"]=72+j;item["Name"]=j==0?"Stone":"Mills";
                item["LiveMeasures"]!["ExactYields"]!["Industry"]=j!=0?10m:post?113.4m:109.2m;
                item["MainTerritoryIndex"]=3+j;item["AttachedTerritoryIndices"]![0]=3+j;
                Move(item,17+j);item["Districts"]!.AsArray().RemoveAt(1);
                item["DepositDevelopmentOptions"]!.AsArray().RemoveAt(1);
                var row=item["Districts"]![0]!;row["DistrictGuid"]=112+j;Move(row,13+j);
                var opt=item["DepositDevelopmentOptions"]![0]!;opt["DepositIndex"]=6+j;
                opt["TerritoryIndex"]=3+j;Move(opt,13+j);n["Settlements"]!.AsArray().Add(item);
                var entry=receipt["AccessesFromCities"]![0]!.DeepClone();
                entry["SettlementGuid"]=72+j;entry["Value"]=j==0?5:4;receipt["AccessesFromCities"]!.AsArray().Add(entry);
            }
            n["EraAndCulture"]!["EraStarsEarned"]=15;
            var star=Star(n);star["LocalizedName"]="Builder Stars";star["UnlockedLevel"]=3;star["NextThresholdExact"]=null;star["CurrentScoreExact"]=post?55:54;
        });
        static SimulationWitness Raw(SimulationWitness s,Action<JsonNode> change){
            var current=FlagEdit(s.Actual,change);
            return s with{Actual=current,NativeSha256=Digest(current.GetRawText()),
                Snapshot=FlagEdit(s.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(current.GetRawText()))};
        }
        SimulationWitness Survey(bool post)=>Raw(post?basic.B:basic.A,n=>{
            foreach(var prev in City(n)["Extractors"]!.AsArray()){
                prev!["Produced"]=post?21000:17000;prev["Access"]=post?21000:17000;
            }
            for(int j=0;j<2;j++){
                var source=City(n).DeepClone();source["Id"]=72+j;source["Column"]=17+j;
                source["Land"]!["Territories"]![0]=3+j;source["Extractors"]!.AsArray().RemoveAt(1);
                var row=source["Extractors"]![0]!;
                row["Id"]=112+j;row["Column"]=13+j;row["Territory"]=3+j;
                row["LocalProduced"]=j==0?5000:4000;row["DepositAmount"]=j==0?5000:4000;
                n["Settlements"]!.AsArray().Add(source);
            }
            if(post){
                var cell=Home(n)["Extractors"]![0]!;
                cell["LocalProduced"]=4000;cell["DepositAmount"]=4000;cell["Produced"]=21000;cell["Access"]=21000;
            }
        });
        const string core="Extractor now visible at (4,18) · BuildExtractorForMe · use #4 · quoted 10 Influence. Observed net Money change 0.";
        const string more=" Own camp 2097, extractor 2109 now listed. Camp source 0->4. Net readings F251->F254. "+
            "Influence stock 475.854->465.854. Strategic03 produced access 17->21, total access 17->21. Separate AI territory reading 17/25 access units.";
        const string stars="\n- **[ERA STAR PROGRESS]**: Builder Stars `54 -> 55` [MAXED L3/3] | EraStars=`15/7` (live anytime via `view_panel(tab=\"cultures\")`).";
        const string updates="\n- **Updated this turn** Influence=465.854\n  - *Affected City Shifts vs previous observation `[L2.4]`*: Ares: Ind `232.5->237.5/t`; Stone: Ind `109.2->113.4/t`";
        var saved=basic with{W=basic.W with{Before=View(false),After=View(true),ExactReceiver=39},A=Survey(false),B=Survey(true)};
        InvestorFixture Put(string message,string notes=updates){
            var full="SUCCESS: "+message+notes;
            return saved with{W=saved.W with{Body=full,Primary=FlagEdit(saved.W.Primary,n=>n["VerificationMessage"]=message)},
                Order=FlagEdit(saved.Order,n=>n["VerificationMessage"]=message),
                Tool=FlagEdit(saved.Tool,n=>{n["IsEndTurnGate"]=false;n["Delivery"]!["BodyChars"]=full.Length;
                    n["Delivery"]!["BodySha256"]=Digest(full);})};
        }
        var r=Put(core+stars);
        void Test(InvestorFixture f,string tag,bool player=true,bool native=true,bool answer=true,bool detail=false){
            var t=new Trial(new TransitControl([f.Order],[f.Tool]));
            var w=f.W;var a=f.A;var b=f.B;
            var pre=FlagJson(new{SandboxFrame=a.Frame,Sha256=Digest(w.Before.GetRawText())});
            var post=FlagJson(new{SandboxFrame=b.Frame,Sha256=Digest(w.After.GetRawText())});
            t.revisions[(29,251)]=[a.Snapshot];t.revisions[(29,254)]=[b.Snapshot];
            t.directByView[pre.S("Sha256")]=a;t.directByView[post.S("Sha256")]=b;
            foreach(string k in new[]{"ActionFrames","ExecutionPair","OrderReceipt","OrderReceipt"})
                t.checks.Add(new(k,29,0,9,254,"test","Match","1","1"));
            t.CheckInvestor(w,f.Order,f.Tool,0,1);
            bool Match(string k)=>t.checks.Count(x=>x.Stage==k && x.Status=="Match")==1;
            var evidence=t.DirectResult(w,pre,post,t.checks.ToArray());
            void C(bool state,string suffix)=>check(state,"ACInvestor."+tag+suffix);
            C(Match("GameEffect")==player,".Player");
            C((evidence.State=="Match")==native && (!native ||
              evidence.Evidence=="OwnCampAdditionalListedExtractorAndNativeBalances"),".Observer");
            C(Match("FeedbackFacts")==answer,".Answer");
            C(Match("InvestorDetail")==detail && (!answer || detail ||
                t.checks.Any(x=>x.Status=="CampAccessNotReported")),".Detail");
        }
        Test(r,"Receipt");
        Test(Put(core+more+stars),"Details",detail:true);
        check(DirectDistrictStars(r.W)==null && ScopedProgress(r.W,false,maxedBuilder:true)==stars &&
            ScopedProgress(r.W,false,expansionistOnly:true)==null,"ACInvestor.CappedOnly");
        Test(r with{W=r.W with{ExactReceiver=0}},"NoReceiver",answer:false);
        Test(r with{W=r.W with{Delivery="LastBatch"}},"NoBody",answer:false);
        Test(Put(core+stars,updates+"\nUnrelated"),"Annex",answer:false);
        Test(Put(core+stars,updates.Replace("237.5","237.6")),"WrongCity",answer:false);
        Test(Put(core+more.Replace("17->21","17->17")+stars),"StaleCounter",answer:false);
        Test(Put(core+more.Replace("17/25","21/25")+stars),"WrongCount",answer:false);
        Test(Put(core+stars,updates.Split(';')[0]),"OmittedCity",answer:false);
        Test(Put(core+stars.Replace("55","56")),"ForgedStars",answer:false);
        Test(Put(core+stars.Replace("MAXED L3/3","MAXED L2/3")),"NewTier",answer:false);
        Test(Put(core),"NoScore",answer:false);
        Test(r with{W=r.W with{After=FlagEdit(r.W.After,n=>Star(n)["CurrentScoreExact"]=56)}},"TwoPoints",answer:false);
        Test(r with{W=r.W with{Before=FlagEdit(r.W.Before,n=>Star(n).AsObject().Remove("NextThresholdExact"))}},"AbsentThreshold",answer:false);
        Test(r with{W=r.W with{Before=FlagEdit(r.W.Before,n=>City(n)["Name"]="Elsewhere")}},"ChangedName",answer:false);
        Test(r with{Tool=FlagEdit(r.Tool,n=>n["Delivery"]!["BodySha256"]=Digest("other"))},"Digest",answer:false);
        int k=0;
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged",
            n=>Home(n)["Districts"]!.AsArray().Add(City(n)["Districts"]![0]!.DeepClone()),
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=2109,
            n=>City(n)["Districts"]![0]!["DistrictGuid"]=2109,
            n=>n["Map"]!["ExploredTerritories"]![0]!["ExploredResourceDeposits"]![0]!["HasExtractor"]=true,
            n=>Ledger(n)["Receipt"]!["AccessesFromCities"]![0]!["Frozen"]=true,
            n=>{var xs=Ledger(n)["Receipt"]!["AccessesFromCities"]!;xs[0]!["Value"]=5;xs[1]!["Value"]=3;},
            n=>n["Meta"]!["LoadId"]="different",n=>n["Meta"]!["EmpireIndex"]=3,
            n=>n["EraAndCulture"]!["PowerInvestor"]!["Deposits"]![0]!["OwnerEmpireIndex"]=1})
            Test(r with{W=r.W with{Before=FlagEdit(r.W.Before,change)}},"BadStart"+(++k),false,false,false);
        foreach(var change in new Action<JsonNode>[]{
            n=>Home(n)["Districts"]![1]!["DistrictGuid"]=2200,n=>Home(n)["ExtensionDistrictsCount"]=1,
            n=>Home(n)["Districts"]![1]!["DefinitionName"]="Changed",n=>Home(n)["Districts"]![2]!["Column"]=70,
            n=>Home(n)["Districts"]![0]!["DistrictGuid"]=2200,n=>Home(n)["Districts"]![0]!["ExtractResource"]=false,
            n=>Ledger(n)["Receipt"]!["AccessesFromOutposts"]![0]!["Value"]=5,
            n=>Ledger(n)["Receipt"]!["AccessesFromOutposts"]![0]!["SettlementGuid"]=71,
            n=>Ledger(n)["Receipt"]!["Foreign"]=1,n=>Ledger(n)["ProducedAccessCount"]=17,
            n=>n["Economy"]!["InfluenceStockRaw"]=475854})
            Test(r with{W=r.W with{After=FlagEdit(r.W.After,change)}},"BadEnd"+(++k),false,false,false);
        foreach(var change in new Action<JsonNode>[]{
            n=>Home(n)["Extractors"]![0]!["LocalProduced"]=3000,
            n=>Home(n)["Extractors"]![0]!["Id"]=9999,n=>Home(n)["Extractors"]![0]!["DepositAmount"]=0,
            n=>Home(n)["Land"]!["ReverseLinks"]=false,n=>Home(n)["Extractors"]!.AsArray().Clear(),
            n=>Home(n)["UnlistedExtractors"]!.AsArray().Add(City(n)["Extractors"]![0]!.DeepClone()),
            n=>City(n)["Extractors"]![1]!["Column"]=66,n=>City(n)["Extractors"]![1]!["Produced"]=17000,
            n=>City(n)["Extractors"]![1]!["LocalProduced"]=3500,n=>n["Balances"]!["Money"]=1000,
            n=>n["Seat"]=1,n=>n["Frame"]=256})
            Test(r with{B=Raw(r.B,change)},"Native"+(++k),native:false);
        Test(r with{B=r.B with{Snapshot=FlagEdit(r.B.Snapshot,n=>n["BeganUtc"]=DateTimeOffset.UnixEpoch)}},"EarlierRead",native:false);
        Test(r with{A=r.A with{NativeSha256=Digest("unknown")}},"NativeHash",native:false);
        Test(r with{Tool=FlagEdit(r.Tool,n=>n["Delivery"]!["ReturnedObservation"]=44)},"Clock",false,false,false);
        Test(r with{Order=FlagEdit(r.Order,n=>n["ActionId"]="reused")},"Identity",false,false,false);
    }
}
