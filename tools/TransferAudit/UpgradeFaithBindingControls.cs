using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void UpgradeFaithBindingControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool ok,string label)=>check(ok,"UpgradeFaithBinding."+label);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string Time(int second)=>DateTimeOffset.UnixEpoch.AddSeconds(second).ToString("O");
        const string head="Outpost 97 is now cityId=97 in territory 7. Influence 15.0 -> 9.0, Money 4.25 -> 4.25 (all balance changes).";
        const string detail=" At F32 the city's district faith field is 0. The 2 shown district rows sum to 7. The separate city total is 9."+
            " The field and rows differ. Refresh the city before using this rate.";
        const string gap=" At F32 the new city shows population 5. Your listed city populations sum to 16, but the empire field shows 11. Refresh before using the total.";
        const string later=" Later cityId=97 F32 | Queue empty.\n- **[ERA STAR PROGRESS]**: other facts";
        const string key="11111111111111111111111111111111";
        const string kind="evolve_outpost_to_city",native="OrderSettlementEvolveToCity";
        J Run(string mode){
            J If(J x,string when,Action<JsonNode> change)=>mode==when?edit(x,change):x;
            bool population=mode.StartsWith("pop-",StringComparison.Ordinal);
            string vm=head+detail+(population?gap:"")+later;
            string suffix="\n- **Updated this turn** Influence=9";
            switch(mode){
                case "pop-frame":vm=vm.Replace("F32 the new","F33 the new");break;
                case "pop-total":vm=vm.Replace("sum to 16","sum to 15");break;
                case "pop-empire":vm=vm.Replace("shows 11.","shows 10.");break;
                case "pop-town":vm=vm.Replace("population 5.","population 6.");break;
                case "pop-repeat":vm=head+detail+gap+gap+later;break;
                case "pop-interposed":vm=head+detail+gap+" stale"+later;break;
                case "pop-later":vm=head+detail+later+gap;break;
                case "pop-no-later":vm=head+detail+gap;break;
                case "historic":vm=head+later;break;
                case "other-notice":vm=head+detail+later+"\nOther non-faith observation.";break;
                case "after-later":vm=head+later.Split('\n')[0]+detail;break;
                case "joined":vm=head+detail+" trailing unrelated sentence.";break;
                case "outside":vm=head+later;suffix+="\n"+detail;break;
                case "inside-summary":vm=head+later+detail;break;
                case "wrapped":vm=head+" Summary:"+detail+later;break;
                case "wrong-header":vm=vm.Replace("cityId=97 in","cityId=98 in");break;
                case "wrong-territory":vm=vm.Replace("territory 7","territory 8");break;
                case "wrong-money":vm=vm.Replace("4.25 ->","2.25 ->");break;
                case "wrong-frame":vm=vm.Replace("F32 the","F31 the");break;
                case "duplicate":suffix+=detail;break;
                case "second-result":suffix+="\nSUCCESS: unrelated";break;
                case "no-total":vm=vm.Replace(" The separate city total is 9.","");break;
            }
            string body=(mode=="summary-only"?"summary of reply: ":"")+"SUCCESS: "+vm+suffix;
            if(mode=="only-body")vm="";
            if(mode=="short-vm")vm=head;
            J Site(bool after)=>D(new{SettlementGuid=97,Status=after?"City":"Camp",Column=3,Row=2,TileIndex=43,MainTerritoryIndex=7,
                LiveMeasures=new{ExactYields=new{Faith=0},SumOfFaithInSettlementExact=9,SumOfFaithInSettlement=9},Yields=new{Faith=0},
                Districts=new[]{new{DistrictGuid=18,DefinitionName="Farm",Column=3,Row=2,TileIndex=43,Yields=new{Faith=7}},
                    new{DistrictGuid=19,DefinitionName="Plaza",Column=4,Row=2,TileIndex=44,Yields=new{Faith=0}}}});
            J View(bool after)=>D(new{Meta=new{Turn=3,EmpireIndex=1,EmpireGuid=114,IsAlive=true,SandboxFrame=after?32:29,
                GameId="g",LoadId="l",BridgeVersion="0.6.20",WorldWidth=20,WorldHeight=5,WorldWrap=false,
                SeatObservationSequence=after?10:9,CapturedAtUtc=Time(after?12:6)},UnavailableSections=Array.Empty<string>(),
                Economy=new{FixedPointScale=1000,MoneyStockExact=4.25m,MoneyStockRaw=4250,InfluenceStockExact=after?9:15,InfluenceStockRaw=after?9000:15000},
                Settlements=new[]{Site(after)},Map=new{ExploredHexTiles=new[]{new{Column=3,Row=2,TileIndex=43,TerritoryIndex=7,VisibilityState="LiveVisible"}}}});
            var before=View(false);var after=View(true);
            JsonNode Town(JsonNode n)=>n["Settlements"]![0]!;
            if(population){
                J Add(J v,bool city)=>edit(v,n=>{
                    var ec=n["Economy"]!;var meta=n["Meta"]!;var town=Town(n);var map=n["Map"]!;
                    meta["ObservationSequence"]=city?101:100;meta["NumberOfMajorEmpires"]=4;
                    ec["TotalCitiesPopulation"]=11;
                    ec["CityCounts"]=JsonSerializer.SerializeToNode(new{ViewerEmpireIndex=1,Turn=3,SandboxFrame=city?32:29,SettlementCount=2,CityCount=city?2:1});
                    town["AttachedTerritoryIndices"]=JsonSerializer.SerializeToNode(new[]{7});
                    town["Population"]=city?5:2;town["LiveMeasures"]!["ExactYields"]!["Population"]=city?5:2;
                    n["Settlements"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{SettlementGuid=98,Column=6,Row=2,TileIndex=46,
                        MainTerritoryIndex=8,AttachedTerritoryIndices=new[]{8},Status="City",Population=11,Districts=Array.Empty<int>(),
                        LiveMeasures=new{ExactYields=new{Population=11}}}));
                    map["HexTilesIncluded"]=true;
                    map["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{Column=6,Row=2,TileIndex=46,
                        VisibilityState="LiveVisible",TerritoryIndex=8}));
                    map["ExploredTerritories"]=JsonSerializer.SerializeToNode(new[]{
                        new{TerritoryIndex=7,OwnerEmpireIndex=1,SettlementGuid=97,SettlementCenterTileIndex=43,SettlementStatus=city?"City":"Camp"},
                        new{TerritoryIndex=8,OwnerEmpireIndex=1,SettlementGuid=98,SettlementCenterTileIndex=46,SettlementStatus="City"}});
                });
                before=Add(before,false);after=Add(after,true);
                before=If(before,"pop-prior",n=>n["Economy"]!["TotalCitiesPopulation"]=12);
                after=If(after,"pop-missing",n=>Town(n)["LiveMeasures"]!["ExactYields"]!["Population"]=null);
                after=If(after,"pop-counter",n=>n["Economy"]!["TotalCitiesPopulation"]=16);
                after=If(after,"pop-coverage",n=>n["Economy"]!["CityCounts"]!["SettlementCount"]=3);
                after=If(after,"pop-cities",n=>n["Economy"]!["CityCounts"]!["CityCount"]=1);
                after=If(after,"pop-cities-unknown",n=>n["Economy"]!["CityCounts"]!["CityCount"]=null);
                after=If(after,"pop-cities-text",n=>n["Economy"]!["CityCounts"]!["CityCount"]="2");
                after=If(after,"pop-owner",n=>n["Map"]!["ExploredTerritories"]![1]!["OwnerEmpireIndex"]=2);
                after=If(after,"pop-clock",n=>n["Economy"]!["CityCounts"]!["SandboxFrame"]=31);
                after=If(after,"pop-mirror",n=>Town(n)["Population"]=2);
                after=If(after,"pop-other",n=>n["Settlements"]![1]!["SettlementGuid"]=99);
            }
            after=If(after,"no-total",n=>Town(n)["LiveMeasures"]!["SumOfFaithInSettlementExact"]=null);
            after=If(after,"missing-zero",n=>Town(n)["LiveMeasures"]!["ExactYields"]!["Faith"]=null);
            after=If(after,"sentinel",n=>Town(n)["Districts"]![1]!["Yields"]!["Faith"]=2147483.647m);
            after=If(after,"float-only",n=>Town(n)["Yields"]!["Faith"]=1);
            after=If(after,"duplicate-site",n=>Town(n)["Districts"]![1]!["DistrictGuid"]=18);
            after=If(after,"negative",n=>Town(n)["Districts"]![1]!["Yields"]!["Faith"]=-1);
            after=If(after,"wrong-load",n=>n["Meta"]!["LoadId"]="other");
            after=If(after,"hidden",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
            var arg=D(new{outpostId=mode=="wrong-id"?"98":"97"});var p=D(new{settlementGuid="97"});
            var order=D(new{Turn=3,EmpireIndex=1,Round=4,SubPhase=4,SubPhaseIndex=1,PhaseKind="Interactive",
                ActionId="abc",ToolCallId="abc",ReceiptId=key,ActionType=kind,OrderType=native,Outcome="Applied",OutcomeKind=1,
                Succeeded=true,IsTimeout=false,FailureCode="",EngineFailureFlags=Array.Empty<string>(),OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,Parameters=p,VerificationMessage=vm});
            order=If(order,"different-action",n=>n["ActionId"]="other");
            order=If(order,"no-vm",n=>n.AsObject().Remove("VerificationMessage"));
            var output=If(order,"wrong-ticket",n=>n["ActionId"]="other");
            output=If(output,"different-vm",n=>n["VerificationMessage"]=head);
            var report=D(new{Turn=3,EmpireIndex=1,Round=4,SubPhase=4,SubPhaseIndex=1,PhaseKind="Interactive",
                ToolCallId="abc",ReceiptId=key,Request=new{ExpectedTurn=3,Commands=new[]{new{ActionId="abc",ActionType=kind,Parameters=p}}},
                Response=new{Turn=3,EmpireIndex=1,TotalCommands=1,Results=new[]{output}}});
            bool aligned=AlignExecution(order,report,0,1,out var primary);
            var tool=D(new{Turn=3,EmpireIndex=1,Round=4,ProviderCallSequence=11,ToolName="upgrade_outpost",ToolCallId="abc",
                ReceiptId=key,ArgumentsJson=arg.GetRawText(),Succeeded=true,PendingVerification=false,VerifiedActions=1,OrderRows=1,IsEndTurnGate=false,
                Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=29,ReturnedFrame=32,
                    InputObservation=9,ReturnedObservation=10,InputCapturedAtUtc=Time(6),ReturnedCapturedAtUtc=Time(12)},
                Observation=new{GameId="g",LoadId="l",Turn=3,EmpireIndex=1,InputFrame=29,ReturnedFrame=32,ActionIds=new[]{"abc"},
                    Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
            tool=If(tool,"receipt",n=>n["ReceiptId"]="22222222222222222222222222222222");
            tool=If(tool,"clock",n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=Time(13));
            tool=If(tool,"observation",n=>n["Delivery"]!["ReturnedObservation"]=11);
            tool=If(tool,"hash",n=>n["Delivery"]!["BodySha256"]=Digest("other"));
            tool=If(tool,"two-actions",n=>n["Observation"]!["ActionIds"]!.AsArray().Add("def"));
            tool=If(tool,"unknown-framing",n=>n["Delivery"]!["OrderText"]=new JsonObject());
            J Other(string id)=>D(new{Turn=3,EmpireIndex=1,Round=4,ProviderCallSequence=11,ToolName="map_hex",ToolCallId=id,ArgumentsJson="{}"});
            J[] batch=[Other("read1"),tool,Other("read2"),Other("read3"),Other("read4"),Other("read5"),Other("read6")];
            string Hash(J x)=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"));
            J Call(int seq,int round)=>D(new{Turn=3,EmpireIndex=1,Round=round,SubPhase=1,SubPhaseIndex=1,CallSequence=seq,
                PhaseKind="Interactive",CallIndexWithinTurn=round,FinishReason="tool_calls",Succeeded=true,ParseSucceeded=true,
                HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,RequestedModel="fixture",ServedModel="fixture",
                OutputCapExceeded=false,ReturnedToolDigests=seq==11?batch.Select(Hash).ToArray():new[]{Hash(batch[0])},PromptTokens=1,CompletionTokens=1});
            var source=Call(11,4);var dest=Call(14,5);
            dest=If(dest,"seat",n=>n["EmpireIndex"]=2);dest=If(dest,"phase",n=>n["SubPhaseIndex"]=2);
            dest=If(dest,"round",n=>n["Round"]=6);
            J[] stream=mode=="gap"?[source,Call(12,6),dest]:[source,dest];
            J[] actions=mode=="twice"?[order,order]:[order];
            var trial=new Trial(new TransitControl(actions,batch),stream,true);
            foreach(int seq in new[]{11,14}){
                trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,1,"Fixture",true,true,true,true,mode!="unsigned-"+seq));
            }
            string Sample(bool last){
                int f=last?32:29;string status=last?"City":"Camp";
                var site=new{Id=97,Status=status,Column=3,Row=2,TileIndex=43,Measures=new{Faith=0}};
                var belief=new{Total=9000,DistrictSum=7000,Rows=new[]{new[]{3,2,7000},new[]{4,2,0}}};
                var sim=new{Seat=1,Frame=f+1,CityFaithReadback=1,EconomicReadback=1,
                    Settlements=new[]{new{Id=97,Status=status,Column=3,Row=2,Belief=belief}}};
                var frame=D(new{Turn=3,Frame=f,Game="g",Load="l",Token="T",Process=4,Tiles=100,One=1000,Revision=0,
                    DetailSchema=3,EconomicReadback=1,CityFaithReadback=1,BeganUtc=Time(last?7:2),Utc=Time(last?10:4),
                    Seats=new[]{new{Seat=1,IsAlive=true,OwnSites=new[]{site},Simulation=sim}}});
                JsonNode Slot(JsonNode n)=>n["Seats"]![0]!;
                if(last){
                    frame=If(frame,"native-overlap",n=>n["BeganUtc"]=Time(6));
                    frame=If(frame,"native-late",n=>n["Utc"]=Time(13));
                    frame=If(frame,"native-token",n=>n["Token"]="other");
                    frame=If(frame,"native-meter",n=>Slot(n)["OwnSites"]![0]!["Measures"]!["Faith"]=7000);
                    frame=If(frame,"native-total",n=>Town(Slot(n)["Simulation"]!)["Belief"]!["Total"]=7000);
                    frame=If(frame,"native-city",n=>Town(Slot(n)["Simulation"]!)["Status"]="Evolving");
                }else{
                    frame=If(frame,"wrong-camp",n=>Town(Slot(n)["Simulation"]!)["Id"]=98);
                    frame=If(frame,"native-origin",n=>Slot(n)["OwnSites"]![0]!["Column"]=0);
                    frame=If(frame,"before-late",n=>n["Utc"]=Time(7));
                }
                string sha=Digest((last?after:before).GetRawText());
                var actual=frame.List("Seats").First().P("Simulation");
                trial.revisions[(3,f)]=[frame];
                if(last && mode is ("ok" or "historic" or "other-notice")){
                    var initial=edit(frame,n=>{n["Utc"]=Time(8);Slot(n)["OwnSites"]![0]!["Measures"]!["Faith"]=7000;});
                    frame=edit(frame,n=>{n["Revision"]=1;n["BeganUtc"]=Time(9);});
                    trial.revisions[(3,f)]=[initial,frame];
                }
                trial.directByView[sha]=new(3,1,f,20,5,1000,actual,Digest(actual.GetRawText()),frame);
                if(last && mode=="later-only")trial.revisions[(3,f)].Add(edit(frame,n=>{
                    n["Revision"]=1;n["BeganUtc"]=Time(11);n["Utc"]=Time(12);}));
                return sha;
            }
            string pre=Sample(false),post=Sample(true);
            var proof=new TargetAssessment("Match","CampEvolvingOrCity",pre,post,trial.directByView[pre].NativeSha256,trial.directByView[post].NativeSha256);
            if(mode=="other-digest")proof=proof with{NativeAfter=proof.NativeBefore};
            if(mode=="no-pair")proof=proof with{State="Unavailable",Evidence="NoScopedSimulationPair"};
            var w=new ActionWitness(3,1,1,4,32,kind,native,p,arg,before,after,body,null){Primary=primary};
            trial.RememberAttempt(order,tool,1,0,1,body,null);
            trial.CheckTransition(w);
            foreach(var stage in new[]{"OrderReceipt","OrderReceipt","ExecutionPair","ActionFrames"})
                trial.checks.Add(new(stage,3,1,4,32,kind,aligned?"Match":"Unbound","1","1"));
            var prior=trial.checks.ToArray();
            trial.NoteUpgradeFaith(w,tool,order,proof,prior);
            object Echo(J item)=>new{id=item.S("ToolCallId"),type="function",function=new{name=item.S("ToolName"),arguments=item.S("ArgumentsJson")}};
            var messages=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
            foreach(var item in batch)messages.Add(new{role="tool",tool_call_id=item.S("ToolCallId"),content=item.Equals(tool)?body:"other"});
            var next=D(new{messages});
            next=If(next,"typed",n=>n["messages"]![0]!["tool_calls"]![1]!["function"]!["arguments"]="{}");
            next=If(next,"reordered",n=>{var m=n["messages"]!.AsArray();var a=m[1]!.DeepClone();m[1]=m[2]!.DeepClone();m[2]=a;});
            next=If(next,"another-tool",n=>{n["messages"]![2]!["content"]="other";n["messages"]![1]!["content"]=body;});
            next=If(next,"tail",n=>n["messages"]![2]!["content"]=body+"\n"+detail);
            next=If(next,"repeat-reply",n=>n["messages"]!.AsArray().Add(n["messages"]![2]!.DeepClone()));
            void Release()=>trial.NoteTransitRelease(source,dest,default,next,stream,batch,new(){"map_hex","upgrade_outpost"},[]);
            Release();if(mode=="repeat-binding")Release();
            var result=D(trial.UpgradeFaithReport());
            if(!trial.checks.SequenceEqual(prior) || trial.routeReleases.Count!=0 || result.I("ScoreCredit")!=0 ||
                result.GetRawText().Contains("Outpost 97",StringComparison.Ordinal))throw new InvalidOperationException();
            return result.List("Rows").Single();
        }
        var hit=Run("ok");
        Test(hit.B("JointEvidence") && hit.B("FaithInBoundVM") && hit.I("Receiver")==14 && hit.I("Slot")==2 &&
            hit.I("Tools")==7 && hit.At("NativeAfter.AsOfRevision").D()==1 && hit.At("NativeAfter.Meters.Field").D()==0 && hit.At("NativeAfter.Meters.Districts").D()==7 &&
            hit.At("NativeAfter.Meters.Total").D()==9,"separate-meters");
        Test(Run("pop-exact").B("JointEvidence"),"exact-intervening-population");
        Test(Run("other-notice").B("JointEvidence"),"subsequent-notice");
        var old=Run("historic");
        Test(old.S("Legacy")=="Missing" && !old.B("JointEvidence") && old.I("Receiver")==14 &&
            old.P("NativeAfter").Known() && !old.B("FaithInBoundVM"),"no-backfill");
        foreach(string mode in new[]{"pop-frame","pop-total","pop-empire","pop-town","pop-repeat","pop-interposed","pop-later",
            "pop-no-later","pop-prior","pop-missing","pop-counter","pop-coverage","pop-cities","pop-cities-unknown","pop-cities-text","pop-owner","pop-clock","pop-mirror","pop-other",
            "outside","after-later","joined","inside-summary","wrapped","wrong-header","wrong-territory","wrong-money",
            "wrong-frame","duplicate","second-result","no-total","only-body","short-vm","summary-only","missing-zero",
            "sentinel","float-only","duplicate-site","negative","wrong-load","hidden","wrong-id","different-action",
            "no-vm","wrong-ticket","different-vm","receipt","clock","observation","hash","two-actions","unknown-framing",
            "seat","phase","round","gap","twice","unsigned-11","unsigned-14","typed","reordered","another-tool","tail",
            "repeat-reply","repeat-binding"}){
            var x=Run(mode);
            Test(!x.B("JointEvidence") && !x.B("FaithInBoundVM") &&
                (mode!="outside" || x.S("Legacy")=="Match"),mode);
        }
        foreach(string mode in new[]{"native-overlap","native-late","native-token","native-meter","native-total","native-city",
            "wrong-camp","native-origin","before-late","later-only","other-digest","no-pair"}){
            var x=Run(mode);
            Test(!x.B("JointEvidence") && x.B("FaithInBoundVM") && !x.P("NativeAfter").Known(),mode);
        }
    }
}
