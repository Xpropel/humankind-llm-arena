using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Exercise the projection, simulation and raw cross-meter checks before the sidecar.
    static void FaithObservationWindowControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool ok,string name)=>check(ok,"FaithObservationWindow."+name);
        const int turn=8,seat=1;
        string token=new string('a',32);
        static string Tick(int i)=>new DateTime(2032,2,1,0,0,i,DateTimeKind.Utc).ToString("O");
        static JsonNode Town(JsonNode n)=>n["Settlements"]![0]!;
        static JsonNode Own(JsonNode n)=>n["Seats"]![0]!;
        static JsonNode Belief(JsonNode n)=>Town(Own(n)["Simulation"]!)["Belief"]!;
        static JsonNode District(JsonNode n,int j=0)=>Town(n)["Districts"]![j]!;
        static JsonNode Measures(JsonNode n)=>Town(n)["LiveMeasures"]!;
        static JsonNode Projection(JsonNode n)=>Own(n)["OwnSites"]![0]!;

        (J Source,J View) Pair(int i,int offset){
            int f=70+i*2,field=i is 3 or 4?11:6,sum=i is >=1 and <=3?11:6,total=sum+offset;
            var belief=new{DistrictSum=sum*1000,Total=total*1000,Rows=new[]{new[]{1,1,sum*1000-750},new[]{2,1,750}}};
            var basis=new{Id=9,Column=1,Row=1,TileIndex=8,Status="City",Measures=new{Faith=field*1000}};
            var sim=new{Seat=seat,Frame=f+1,CityFaithReadback=1,EconomicReadback=1,
                Settlements=new[]{new{Id=9,Column=1,Row=1,Status="City",Belief=belief}}};
            var sample=new{Game="A",Load="B",Token=token,Process=4,Turn=turn,Frame=f,Revision=0,One=1000,Tiles=35,
                DetailSchema=3,EconomicReadback=1,CityFaithReadback=1,BeganUtc=Tick(i*3+1),Utc=Tick(i*3+2),
                Seats=new[]{new{Seat=seat,IsAlive=true,OwnSites=new[]{basis},Simulation=sim}}};
            var meta=new{GameId="A",LoadId="B",Turn=turn,EmpireGuid=33,EmpireIndex=seat,NumberOfMajorEmpires=4,
                BridgeVersion="0.6.20",IsAlive=true,WorldWidth=7,WorldHeight=5,WorldWrap=false,SandboxFrame=f,
                SeatObservationSequence=i+1,CapturedAtUtc=Tick(i*3+3)};
            object D(int x,decimal rate)=>new{DistrictGuid=x+4,DefinitionName="Synthetic_A",Column=x,Row=1,
                TileIndex=x+7,Yields=new{Faith=rate}};
            var town=new{SettlementGuid=9,Column=1,Row=1,TileIndex=8,MainTerritoryIndex=2,Status="City",
                Yields=new{Faith=field},Districts=new[]{D(1,sum-0.75m),D(2,0.75m)},
                LiveMeasures=new{ExactYields=new{Faith=field},SumOfFaithInSettlementExact=total,SumOfFaithInSettlement=total}};
            var view=new{Meta=meta,UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000},
                Settlements=new[]{town}};
            return (JsonSerializer.SerializeToElement(sample),JsonSerializer.SerializeToElement(view));
        }

        FaithWindowReview Review(Action<JsonNode>? native=null,Action<JsonNode>? shown=null,int at=2,
            int[]? order=null,int offset=2,string issue=""){
            var t=new Trial(new StampedFixture()){referenceToken=token};
            foreach(int i in order??new[]{0,1,2,3}){
                var (source,v)=Pair(i,offset);
                if(i==at){
                    if(native!=null)source=edit(source,native);
                    if(shown!=null)v=edit(v,shown);
                }
                string hash=Digest(v.GetRawText());
                int frame=70+i*2,start=t.checks.Count;
                if(i==at && issue=="revision")source=edit(source,n=>n["Revision"]=1);
                var m=v.P("Meta");var s=source.List("Seats").Single();var sim=s.P("Simulation");
                var group=t.revisions[(turn,frame)]=new List<J>{source};
                if(i==at && issue=="revision")
                    group.Insert(0,edit(source,n=>{
                        n["Revision"]=0;n["BeganUtc"]=Tick(5);n["Utc"]=Tick(6);
                        Projection(n)["Measures"]!["Faith"]=11000;
                    }));
                if(i==at && issue=="overlap")
                    group.Add(edit(source,n=>{n["Revision"]=1;n["BeganUtc"]=Tick(i*3+3);n["Utc"]=Tick(i*3+4);}));
                if(i==at && issue is "next-wrong-load" or "next-different-rows"){
                    group.Add(edit(source,n=>{
                        n["Revision"]=1;n["BeganUtc"]=Tick(i*3+4);n["Utc"]=Tick(i*3+5);
                        Projection(n)["Measures"]!["Faith"]=11000;
                        if(issue=="next-wrong-load")n["Load"]="Other";
                        else{
                            Belief(n)["Rows"]![0]![2]=10000;
                            Belief(n)["Rows"]![1]![2]=1000;
                        }
                    }));
                    // A favorable later revision cannot substitute for an unbound immediate successor.
                    group.Add(edit(source,n=>{
                        n["Revision"]=2;n["BeganUtc"]=Tick(i*3+6);n["Utc"]=Tick(i*3+7);
                        Projection(n)["Measures"]!["Faith"]=11000;
                    }));
                }
                bool first=i!=at || issue!="repeat";
                t.CompareDetails(v,s,turn,seat,frame,1000,first,true);
                t.CompareDirect(v,s,turn,seat,frame,1000,first);
                t.ObserveCityFaith(sim,v,turn,seat,frame,1000,"AsOf",first);
                t.RegisterDirect(source,sim,m,hash,turn,seat,frame,1000,"AsOf");
                t.projectionByView[hash]=s;
                var raw=t.checks.FindIndex(start,x=>x.Stage=="SimulationCityFaith");
                if(i==at){
                    if(issue=="extra-check")t.checks.Add(t.checks[raw]);
                    if(issue=="wrong-check")t.checks[raw]=t.checks[raw] with{Seen="TotalMismatch"};
                    if(issue=="no-as-of")t.directByView.Remove(hash);
                    if(issue=="projection"){
                        int pos=t.checks.FindIndex(start,x=>x.Stage=="NativeProduction" && x.Key=="Site9.Faith");
                        t.checks[pos]=t.checks[pos] with{Seen="99"};
                    }
                }
                var note=SampleQuality(turn,seat,frame,"AsOf",t.checks.Skip(start));
                t.observationProof[hash]=note;
                if(i!=at || issue!="no-range")t.queueSampleRanges[note]=(start,t.checks.Count);
                var before=t.checks.ToArray();
                t.RememberFaithWindow(v,hash,turn,seat,frame);
                t.RememberFaithWindow(v,hash,turn,seat,frame);
                if(i==at && issue=="ambiguous")t.RememberFaithWindow(v,Digest("another"),turn,seat,frame);
                if(!before.SequenceEqual(t.checks))throw new InvalidOperationException("Changed an existing check.");
                if(i==at && issue=="late-edit")t.checks[raw]=t.checks[raw] with{Status="Missing"};
            }
            var original=t.checks.ToArray();
            var result=t.FaithWindowReport();
            if(!result.DiagnosticOnly || result.ScoreCredit!=0 || !original.SequenceEqual(t.checks) ||
               JsonSerializer.Serialize(result)!=JsonSerializer.Serialize(t.FaithWindowReport()))
                throw new InvalidOperationException("Unstable diagnostics or score change.");
            return result;
        }
        var full=Review();
        Test(full is {RawMismatches:2,DistrictSumMismatches:2,SeparatelyVerifiedDifferences:2,
            WindowCount:1,DifferencesInWindows:2,UnverifiedDistrictSumMismatches:0},"two-frames-one-window");
        Test(full.Windows is [{Before.Meters:{Field:6,Districts:6,Total:8,Rows:2},
            Differences:[{Observation:2,Meters:{Field:6,Districts:11,Total:13}},{Observation:3}],
            Later:{Observation:4,Meters:{Field:11,Districts:11,Total:13}},CityTotalMinusRows:2,FirstDifferenceToLaterReadMs:6000}],
            "separate-total-retained");
        string output=JsonSerializer.Serialize(full);
        Test(new[]{"Synthetic_A",token,"EmpireGuid","DistrictGuid","CapturedAtUtc","Process","TileIndex","Sha256"}
            .All(x=>!output.Contains(x,StringComparison.Ordinal)),"no-private-identifiers");
        Test(Review(order:[3,1,0,2]).WindowCount==1,"out-of-order-archive");
        Test(Review(order:[0,1,2,3,4,5]) is {WindowCount:2,DifferencesInWindows:3},"second-downward-window");
        Test(Review(offset:-2).WindowCount==1,"separate-lower-total");
        Test(Review(offset:0) is {WindowCount:0,SeparatelyVerifiedDifferences:2},"total-equals-rows-outside-scope");
        Test(Review(shown:n=>{
            var rows=Town(n)["Districts"]!.AsArray();var first=rows[0]!.DeepClone();rows.RemoveAt(0);rows.Add(first);
        }).WindowCount==1,"reordered-rows");
        Test(Review(issue:"repeat").DifferencesInWindows==2,"repeat-check-keeps-its-own-number");
        Test(Review(issue:"revision").Windows is [{Differences:[{Revision:0},{Revision:1}]}],"selected-revision");
        Test(Review(order:[0,1,2]) is {WindowCount:0,SeparatelyVerifiedDifferences:2},"no-later-player-reading");
        Test(Review(order:[1,2,3]).WindowCount==0,"missing-earlier-alignment");
        Test(Review(order:[0,1,3]).WindowCount==0,"observation-gap");
        foreach(string problem in new[]{"overlap","extra-check","wrong-check","projection","no-as-of","no-range","ambiguous","late-edit"})
            Test(Review(issue:problem).WindowCount==0,problem);
        int index=0;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Load"]="Other",x=>x["Game"]="Other",x=>x["Turn"]=turn+1,x=>x["Frame"]=7,
            x=>x["Process"]=3,x=>x["Token"]="Other",x=>x["Revision"]=1,x=>x["One"]=100,
            x=>x["BeganUtc"]=Tick(6),x=>x["Utc"]=Tick(10),x=>x["BeganUtc"]="2032-02-01T00:00:07",
            x=>Own(x)["IsAlive"]=false,x=>Own(x)["Seat"]=2,x=>Own(x)["Simulation"]!["Frame"]=74,
            x=>Projection(x)["Id"]="9",x=>Projection(x)["Measures"]!["Faith"]="6000",
            x=>Projection(x)["Measures"]!["Faith"]=int.MaxValue,x=>Belief(x)["Total"]=100,
            x=>Belief(x)["Rows"]![0]![2]=100,x=>Belief(x)["Rows"]!.AsArray().RemoveAt(0)})
            Test(Review(native:change).WindowCount==0,"native-"+(++index));
        index=0;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireGuid"]=44,x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["WorldWrap"]=true,
            x=>x["Meta"]!["SeatObservationSequence"]=2,x=>x["Meta"]!["SeatObservationSequence"]=7,
            x=>x["Meta"]!["CapturedAtUtc"]=Tick(6),x=>x["Meta"]!["IsAlive"]=false,
            x=>x["UnavailableSections"]!.AsArray().Add("Settlements"),x=>Town(x)["SettlementGuid"]="9",
            x=>Town(x)["MainTerritoryIndex"]=3,x=>Town(x)["OwnerEmpireIndex"]=2,
            x=>x["Settlements"]!.AsArray().Add(Town(x).DeepClone()),
            x=>District(x)["DistrictGuid"]=7,x=>District(x)["DistrictGuid"]=6,
            x=>District(x)["DefinitionName"]="Synthetic_B",x=>District(x)["Yields"]!["Faith"]=1,
            x=>Town(x)["Yields"]!["Faith"]="6",x=>Measures(x)["SumOfFaithInSettlement"]=10,
            x=>Measures(x)["ExactYields"]!["Faith"]=null,x=>Measures(x)["SumOfFaithInSettlementExact"]=null})
            Test(Review(shown:change).WindowCount==0,"player-"+(++index));
        Test(Review(native:x=>{Belief(x)["Rows"]![0]![2]=10000;Belief(x)["Rows"]![1]![2]=1000;},
            shown:x=>{District(x)["Yields"]!["Faith"]=10;District(x,1)["Yields"]!["Faith"]=1;})
            is {WindowCount:0,SeparatelyVerifiedDifferences:2},"same-sum-different-rows");
        Test(Review(native:x=>Belief(x)["Total"]=12000,shown:x=>{
            Measures(x)["SumOfFaithInSettlementExact"]=12;Measures(x)["SumOfFaithInSettlement"]=12;
        },at:3).WindowCount==0,"total-changed-at-later-reading");
        Test(Review(shown:x=>Measures(x)["ExactYields"]!["Faith"]=null)
            is {WindowCount:0,MissingOrUnboundChecks:1},"missing-is-not-mismatch");
        Test(Review(native:x=>Belief(x)["Total"]=100)
            is {WindowCount:0,UnverifiedDistrictSumMismatches:1},"cross-meter-conflict-masks-wrong-total");
        Test(full.DifferenceSummary is {VerifiedCityObservations:2,DistinctSeatCities:1,DistinctSeatFrames:2,
            LaterProjectionEqualsRows:0,StillDistinct:0,NoVerifiedLaterRevision:2,NonNumericChecks:[]},
            "later-player-window-is-not-a-native-revision");
        foreach(string issue in new[]{"next-wrong-load","next-different-rows"})
            Test(Review(order:[2],issue:issue).DifferenceSummary is {VerifiedCityObservations:1,
                LaterProjectionEqualsRows:0,StillDistinct:0,NoVerifiedLaterRevision:1},issue);
        foreach(string issue in new[]{"overlap","ambiguous","extra-check","projection","late-edit"})
            Test(Review(order:[2],issue:issue).DifferenceSummary is {VerifiedCityObservations:0,
                DistinctSeatCities:0,DistinctSeatFrames:0,NoVerifiedLaterRevision:0},"exclude-"+issue);
        Test(Review(order:[2],issue:"repeat").DifferenceSummary is {VerifiedCityObservations:1,
            DistinctSeatCities:1,NoVerifiedLaterRevision:1},"include-verified-repeat");
        Test(Review(order:[2],shown:x=>Measures(x)["ExactYields"]!["Faith"]=null).DifferenceSummary is
            {VerifiedCityObservations:0,NonNumericChecks:[{Key:"City",Status:"Unavailable",Count:1}]},
            "separate-missing-city-value");
        FaithDifferenceCountControls(Test,Tick,token);
    }

    static void FaithDifferenceCountControls(Action<bool,string> test,Func<int,string> tick,string token)
    {
        var trial=new Trial(new StampedFixture()){referenceToken=token};
        // Two cities share a reading. A second viewer shares the frame. A city ID
        // appears for a different viewer in a later turn. No continuity is inferred.
        void Add(int t,int f,int instant,params (int Seat,int[] Cities)[] roster)
        {
            J Sample(int r)=>JsonSerializer.SerializeToElement(new{
                Game="A",Load="B",Token=token,Process=4,Turn=t,Frame=f,Revision=r,One=1000,Tiles=40,
                DetailSchema=3,EconomicReadback=1,CityFaithReadback=1,
                BeganUtc=tick(instant+3*r),Utc=tick(instant+3*r+1),
                Seats=roster.Select(s=>new{s.Seat,IsAlive=true,
                    OwnSites=s.Cities.Select(x=>new{Id=x,Column=x,Row=0,TileIndex=x,Status="City",
                        Measures=new{Faith=r==0?6000:x==3?8000:11000}}),
                    Simulation=new{s.Seat,Frame=f+1,CityFaithReadback=1,EconomicReadback=1,
                        Settlements=s.Cities.Select(x=>new{Id=x,Column=x,Row=0,Status="City",
                            Belief=new{Total=11000,DistrictSum=11000,Rows=new[]{new[]{x,0,11000}}}})}})
            });
            var source=Sample(0);
            if(!trial.RegisterSample(source) || instant==1 && !trial.RegisterSample(Sample(1)))
                throw new InvalidOperationException("Invalid synthetic faith sample.");
            foreach(var (e,ids) in roster){
                var view=JsonSerializer.SerializeToElement(new{
                    Meta=new{GameId="A",LoadId="B",Turn=t,EmpireIndex=e,EmpireGuid=e+10,NumberOfMajorEmpires=4,
                        BridgeVersion="0.6.20",IsAlive=true,WorldWidth=10,WorldHeight=4,WorldWrap=false,
                        SandboxFrame=f,SeatObservationSequence=instant,CapturedAtUtc=tick(instant+2)},
                    Economy=new{FixedPointScale=1000},UnavailableSections=Array.Empty<string>(),
                    Settlements=ids.Select(x=>new{SettlementGuid=x,Column=x,Row=0,TileIndex=x,
                        MainTerritoryIndex=x,Status="City",Yields=new{Faith=6},Districts=new[]{new{
                            DistrictGuid=20+x,Column=x,Row=0,TileIndex=x,DefinitionName="Synthetic_B",Yields=new{Faith=11}}},
                        LiveMeasures=new{ExactYields=new{Faith=6},SumOfFaithInSettlementExact=11,SumOfFaithInSettlement=11}})
                });
                string hash=Digest(view.GetRawText());
                var own=source.List("Seats").Single(x=>x.I("Seat")==e);
                var sim=own.P("Simulation");
                int start=trial.checks.Count;
                trial.CompareDetails(view,own,t,e,f,1000,true,true);
                trial.CompareDirect(view,own,t,e,f,1000,true);
                trial.ObserveCityFaith(sim,view,t,e,f,1000,"AsOf",true);
                trial.RegisterDirect(source,sim,view.P("Meta"),hash,t,e,f,1000,"AsOf");
                trial.projectionByView[hash]=own;
                var note=SampleQuality(t,e,f,"AsOf",trial.checks.Skip(start));
                trial.observationProof[hash]=note;
                trial.queueSampleRanges[note]=(start,trial.checks.Count);
                trial.RememberFaithWindow(view,hash,t,e,f);
                trial.RememberFaithWindow(view,hash,t,e,f);
                if(ids.Length==2)trial.ObserveCityFaith(sim,view,t,e,f,1000,"AfterCapture",false);
            }
        }
        Add(8,72,1,(1,[2,3]),(2,[4]));
        Add(8,74,7,(1,[2]));
        Add(9,74,13,(2,[2]),(1,[3]));
        var original=trial.checks.ToArray();
        var result=trial.FaithWindowReport();
        test(result is {RawMismatches:6,DistrictSumMismatches:6,SeparatelyVerifiedDifferences:6,
            MissingOrUnboundChecks:1,WindowCount:0,DiagnosticOnly:true,ScoreCredit:0} &&
            trial.checks.SequenceEqual(original),"counts-retain-legacy-evidence");
        test(result.DifferenceSummary is {VerifiedCityObservations:6,DistinctSeatCities:4,DistinctTurns:2,
            DistinctSeats:2,DistinctTurnFrames:3,DistinctSeatFrames:5,
            LaterProjectionEqualsRows:2,StillDistinct:1,NoVerifiedLaterRevision:3,
            NonNumericChecks:[{Key:"Clock",Status:"OffClock",Count:1}]},"seat-city-frame-and-revision-counts");
    }
}
