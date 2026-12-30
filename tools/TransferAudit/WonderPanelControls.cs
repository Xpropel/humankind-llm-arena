using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record WonderFixture(J[] Calls,J[] Tools,J[] ActionViews);
    Trial(WonderFixture input):this(new StampedFixture()){
        calls=input.Calls;tools=input.Tools;views=input.ActionViews;
    }

    // All envelopes, names, clock values and views below are synthetic.
    static void WonderPanelControls(Action<bool,string> check)
    {
        void C(bool ok,string name)=>check(ok,"WonderPanel."+name);
        const string early="2030-02-02T00:00:03Z",later="2030-02-02T00:00:45.2649264Z";
        string line=("- Garden (~SharedPool~) @ (8,1) (Owner=E1, ~InConstruction~, PlacedIn=~Town~"+
            " | Progress=~47.5%~ (client display of native ratio) (~19/40~ Ind), Participants=[Town]"+
            " (L1 SettlementParticipations, 1 own city) | T11 E1 F100 O9. Project total counts once. "+
            "Local UI invested/cost (Ind, ? unknown, q queue stamp) · cityId=21 slot=0 0/? q=98. "+
            "Cumulative city contributions unknown.) => Contribute from an eligible City via "+
            "~city_queue(cityId, op=\"shared\", item=\"Contribute\")~").Replace('~',(char)96);
        string page="[Panel input T11 E1 F100]\n[Panel page 1/1]\n## Cultural Wonders, Shared Projects & Competitive Deeds\r\n"+
            "### Active Shared / Wonder Constructions\r\n"+line+"\r\n- Note: Synthetic";
        page=page.PadRight(15969,'x');
        var view=QEdit(QView(),v=>{
            var meta=v["Meta"]!;meta["BridgeVersion"]="0.6.20";meta["NumberOfMajorEmpires"]=4;meta["EmpireGuid"]=90;
            var wp=v["WondersAndProjects"]!;var p=wp["EmpireWideConstructions"]![0]!;
            p["Cost"]=40;p["Invested"]=19;p["InvestedResource"]=19;p["IsArtificialWonder"]=true;
            p["IsFrozen"]=false;p["ProductionInvestedRatio"]=.475m;
            wp["ArtificialWonders"]=new JsonArray(new JsonObject{
                ["DefinitionName"]="SharedPool",["ParticipationDefinitionName"]="Contribute",
                ["IsInConstruction"]=true,["IsClaimedByViewer"]=true,["IsBuilt"]=false,
                ["ClaimerEmpireIndex"]=1,["ClaimedByEmpireIndex"]=1,["CurrentEmpireIndex"]=1,
                ["BuiltTileIndex"]=20,["Column"]=8,["Row"]=1,["IsFrozen"]=false,["EngineProductionCostExact"]=40});
            var c=v["Settlements"]![0]!;c["Status"]="City";c["CurrentProductionInvested"]=19;
            var row=c["ConstructionQueue"]![0]!;row["ProductionCost"]=40;row["InvestedProduction"]=19;
            row["Presentation"]!["ConstructionQueueFrame"]=98;
        });
        var sample=QEdit(QSample(),n=>{
            n["Tiles"]=144;foreach(string f in new[]{"EconomicReadback","BilateralReadback","CommandReadback","TravelReadback","ProjectReadback"})n[f]=1;
            var a=n["Seats"]![0]!;a["IsAlive"]=true;a["OwnSites"]![0]!["Status"]="City";
            var s=a["Simulation"]!;s["EconomicReadback"]=1;var city=s["Settlements"]![0]!;city["Status"]="City";
            city["Construction"]!["Items"]![0]!["Placed"]=false;
        });
        var stamp=CivicPanelClock(view.P("Meta"),"")!.Value;
        var nextAt=stamp with {Observation=9,Time=stamp.Time.AddTicks(422649264)};
        var expected=OwnWonderFigures(view,1,100);
        C(expected is {City:"21",Local:0,Stamp:98,Slot:0,Paid:19,Price:40,Percent:47.5m} &&
            WonderPanelFigures(page,11,1,nextAt)==expected,"readBothSides");
        C(WonderPanelFigures(page,11,1,stamp)==null,"sameFrameDifferentObservation");
        C(WonderPanelFigures(page.Replace("\r\n","\n"),11,1,nextAt)==expected,"lf");
        void Reject(string name,string before,string after)=>C(WonderPanelFigures(page.Replace(before,after),11,1,nextAt)==null,name);
        Reject("wrongSeat","Owner=E1","Owner=E10");
        Reject("wrongTurn","T11 E1 F100 O9","T12 E1 F100 O9");
        Reject("staleHeader","input T11 E1 F100","input T11 E1 F99");
        Reject("stampFuture","q=98","q=102");
        Reject("notNative","q=98","q=2147483647");
        Reject("fakeCost","0/? q=98","0/0 q=98");
        Reject("substitutedProject","0/? q=98","19/40 q=98");
        Reject("slot","slot=0","slot=1");
        Reject("duplicate",line,line+"\r\n"+line);
        Reject("splitLine","Local UI invested"," \r\n- Local UI invested");
        Reject("extraPrice","19/40","19/40"+(char)96+" Ind "+(char)96+"19/40");
        Reject("partial","1/1","1/2 | next page=2");
        Reject("withdrawn","InConstruction","Finished");
        Reject("moreCities","1 own city","2 own cities");
        Reject("badPercent","47.5%","101%");
        Reject("extraLocal","q=98","q=98, cityId=22 slot=0 0/? q=98");
        Reject("unknown","19/40","?/40");
        void BadView(string name,Action<JsonNode> change)=>C(OwnWonderFigures(QEdit(view,change),1,100)==null,name);
        JsonNode Root(JsonNode n)=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!;
        JsonNode Entry(JsonNode n)=>n["Settlements"]![0]!["ConstructionQueue"]![0]!;
        BadView("duplicateCard",n=>{var all=n["WondersAndProjects"]!["ArtificialWonders"]!.AsArray();all.Add(all[0]!.DeepClone());});
        BadView("duplicateParent",n=>n["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray().Add(Root(n).DeepClone()));
        BadView("secondContributor",n=>Root(n)["ParticipatingSettlementGuids"]!.AsArray().Add(22));
        BadView("foreign",n=>Root(n)["EmpireIndex"]=2);
        BadView("frozen",n=>Root(n)["IsFrozen"]=true);
        BadView("missing",n=>n["UnavailableSections"]!.AsArray().Add("City"));
        BadView("alias",n=>Root(n)["ParticipationDefinitionName"]="sharedpool");
        BadView("mirror",n=>Root(n)["Invested"]=18.9m);
        BadView("queueAlias",n=>Entry(n)["DefinitionName"]="contribute");
        BadView("missingCost",n=>Entry(n)["Presentation"]!.AsObject().Remove("ProductionCostExact"));
        BadView("unobserved",n=>Entry(n)["Presentation"]!["ProductionInvestedExact"]=null);
        BadView("missingTile",n=>Entry(n).AsObject().Remove("TargetTileIndex"));
        BadView("rowStamp",n=>Entry(n)["Presentation"]!["ConstructionQueueFrame"]=102);
        BadView("duplicateTown",n=>n["Settlements"]!.AsArray().Add(n["Settlements"]![0]!.DeepClone()));

        J Report(string variation)
        {
            bool same=variation=="same";
            string content=same?page.Replace(" F100 O9."," F100 O8."):page;
            if(variation=="cost")content=content.Replace("19/40","19/41");
            if(variation=="forgedZero")content=content.Replace("0/? q=98","0/0 q=98");
            if(variation=="name")content=content.Replace("SharedPool","OtherPool");
            if(variation=="site")content=content.Replace("@ (8,1)","@ (7,1)");
            if(variation=="slot2")content=content.Replace("cityId=21","cityId=22");
            string at=same || variation=="tied"?early:later;
            J Tool(int i){
                bool own=i==5;
                return QJson(new{ToolName=own?"view_panel":"read_manual",TargetKey=own?"wonders":"rules",
                    ArgumentsJson=own?"{\"tab\":\"wonders\"}":"{}",Turn=11,EmpireIndex=1,Round=1,ProviderCallSequence=1,
                    ToolCallId="read"+i,IsEndTurnGate=false,OrderRows=0,VerifiedActions=0,PendingVerification=false,
                    Succeeded=true,ErrorCode="",Delivery=new{Schema=1,InputFrame=100,ReturnedFrame=100,
                    InputObservation=same?8:9,ReturnedObservation=same?8:9,InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,
                    BodyChars=content.Length,BodySha256=Digest(content)}});
            }
            J[] batch=Enumerable.Range(1,9).Select(Tool).ToArray();
            void ToolEdit(string key,Action<JsonNode> edit){if(variation==key)batch[4]=QEdit(batch[4],edit);}
            ToolEdit("unknownHash",n=>n["Delivery"]!["BodySha256"]=Digest("other"));
            ToolEdit("frames",n=>n["Delivery"]!["ReturnedFrame"]=101);
            ToolEdit("observations",n=>n["Delivery"]!["ReturnedObservation"]=8);
            ToolEdit("capture",n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=early);
            ToolEdit("ordered",n=>n["OrderRows"]=1);
            ToolEdit("receipt",n=>n["ReceiptId"]="extra");
            ToolEdit("pending",n=>n["PendingVerification"]=true);
            ToolEdit("wrongPanel",n=>n["TargetKey"]="cities");
            if(variation=="sameId")batch[1]=batch[0];
            J Call(int seq,int round)=>QJson(new{CallSequence=seq,Turn=11,EmpireIndex=1,Round=round,
                SubPhase=1,SubPhaseIndex=1,CallIndexWithinTurn=round,PhaseKind="Interactive",FinishReason="tool_calls",
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
                RequestedModel="fixture",ServedModel="fixture",RequestSha256=Digest("request"+seq),
                ReturnedToolDigests=batch.Select(b=>ToolDigest(b.S("ToolCallId"),b.S("ToolName"),b.S("ArgumentsJson"))),
                OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1});
            J from=Call(1,1),to=Call(3,2);
            if(variation=="crossSeat")to=QEdit(to,n=>n["EmpireIndex"]=2);
            if(variation=="digestOrder")from=QEdit(from,n=>{
                var a=n["ReturnedToolDigests"]!.AsArray();var first=a[0]!.DeepClone();a.RemoveAt(0);a.Add(first);
            });
            var replies=new List<J>{QJson(new{role="assistant",tool_calls=batch.Select(b=>new{
                id=b.S("ToolCallId"),type="function",function=new{name=b.S("ToolName"),arguments=b.S("ArgumentsJson")}})})};
            replies.AddRange(batch.Select((b,i)=>QJson(new{role="tool",tool_call_id=b.S("ToolCallId"),name=b.S("ToolName"),
                content=i!=4?"other":variation=="extra"?content+"\nextra":variation=="cut"?content[..^1]:content})));
            if(variation=="shuffled")(replies[1],replies[2])=(replies[2],replies[1]);
            if(variation=="duplicateReply")replies.Add(replies[5]);
            if(variation=="missingPeer")replies.RemoveAt(6);
            if(variation=="wrongEcho")replies[0]=QEdit(replies[0],n=>n["tool_calls"]![4]!["function"]!["arguments"]="{}");
            if(variation=="otherRole")replies[5]=QEdit(replies[5],n=>n["role"]="user");
            var envelope=QJson(new{messages=replies});
            J[] sequence=variation=="interrupted"?[from,Call(2,2),to]:[from,to];
            J[] index=variation=="missingIndex"?[QJson(new{Seat=1,Turn=11,SandboxFrame=100,Sha256=Digest("missing")})]:[];
            var tr=new Trial(new WonderFixture(sequence,batch,index));
            foreach(int n in new[]{1,3}){
                tr.transitProviders.Add(n);
                tr.mixedChecks.Add(new(n,1,"Fixture",true,true,true,true,n==1 || variation!="badReceiver"));
            }
            var raw=sample;
            if(variation=="overlap")raw=QEdit(sample,n=>n["Utc"]="2030-02-02T00:00:04Z");
            if(variation=="otherLoad")raw=QEdit(sample,n=>n["Load"]="C");
            if(variation=="fakePrice")raw=QEdit(sample,n=>n["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Cost"]=0);
            if(variation=="differentProjection")raw=QEdit(sample,n=>n["Seats"]![0]!["OwnSites"]![0]!["Constructions"]![0]!["Invested"]=1000);
            if(variation=="oldStamp")raw=QEdit(sample,n=>n["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Construction"]!["Updated"]=97);
            string hash=Digest(view.GetRawText());
            var owner=raw.List("Seats").Single();tr.revisions[(11,100)]=[raw];
            if(variation!="noPair"){
                tr.RegisterDirect(raw,owner.P("Simulation"),view.P("Meta"),hash,11,1,100,1000,"AsOf");
                tr.projectionByView[hash]=owner;
                tr.ProjectRows(raw,owner,view,11,1,100,1000,"AsOf",hash,true);
            }
            tr.signOpeningHashes[(11,1)]=hash;tr.openings[(11,1)]=100;
            if(variation!="noPrompt")tr.investmentInputs.Add(new(11,1,100,hash,"Site21Q0.Invested",1,true,true,98,"BothLevelsInOpening","0","0"));
            int baseline=tr.checks.Count;
            if(variation!="noView")tr.RememberWonderPoint(view,hash,11,1,100);
            if(variation=="duplicateClock")tr.RememberWonderPoint(view,Digest("different"),11,1,100);
            if(variation=="laterView"){
                var v=QEdit(view,n=>{n["Meta"]!["SeatObservationSequence"]=9;n["Meta"]!["CapturedAtUtc"]=later;});
                tr.RememberWonderPoint(v,Digest(v.GetRawText()),11,1,100);
            }
            if(variation!="noReceiver")
                tr.NoteWonderWire(from,to,sequence,envelope,batch,new(){"view_panel","read_manual"},
                    variation=="reused"?new(){"read5"}:new());
            var report=QJson(tr.WonderPanelReport());
            if(!report.B("DiagnosticOnly") || report.I("ScoreChange")!=0 || tr.checks.Count!=baseline ||
               tr.timings.Count!=0 || report.GetRawText().Contains("SharedPool") || report.GetRawText().Contains("Synthetic"))
                throw new InvalidDataException("Unscoped wonder diagnostics");
            return report.List("Rows").SingleOrDefault();
        }
        var laterRead=Report("gap");
        C(laterRead.S("Envelope")=="ExactToolBody" && laterRead.I("Issued")==1 && laterRead.I("Receiver")==3 &&
            laterRead.I("Position")==5 && laterRead.I("BatchSize")==9 && laterRead.I("OpeningObservation")==8 &&
            laterRead.I("Observation")==9 && laterRead.I("SameFrameGapTicks")==422649264 &&
            laterRead.B("OpeningBothAmountsReceived") && laterRead.S("OpeningNative")=="StampedLocalAndProject" &&
            laterRead.At("Panel.ProjectInvested").D()==19 && laterRead.At("Panel.UiInvested").D()==0 &&
            laterRead.At("Panel.UiCost").ValueKind==System.Text.Json.JsonValueKind.Null &&
            laterRead.S("Comparison")=="SameFrameLaterObservationNumbersAgree" &&
            laterRead.S("ToolView")=="NoExactToolView" && !laterRead.B("ToolAmountsMatchExactView") &&
            !laterRead.P("ToolNativeSha256").Known() && !laterRead.P("ToolRevision").Known() &&
            laterRead.S("ToolNative")=="Unverified","laterObservationIsNotAnotherWitness");
        var exact=Report("same");
        C(exact.S("Comparison")=="SameClockNumbersAgree" && exact.S("ToolView")=="ExactIndexedView" &&
            exact.B("ToolAmountsMatchExactView") && exact.S("ToolNative")=="ExactViewAmountsConfirmed","exactClock");
        var independent=Report("laterView");
        C(independent.S("ToolView")=="ExactIndexedView" && independent.B("ToolAmountsMatchExactView") &&
            !independent.P("ToolRevision").Known() && independent.S("ToolNative")=="Unverified","newViewNeedsOwnNative");
        foreach(string test in new[]{"shuffled","duplicateReply","missingPeer","wrongEcho","otherRole",
            "crossSeat","digestOrder","interrupted","reused","sameId","unknownHash","ordered","receipt",
            "pending","extra","cut","badReceiver","noReceiver"}){
            var row=Report(test);
            C(row.S("Envelope")!="ExactToolBody" && !row.P("Panel").Known() && !row.P("Receiver").Known(),test);
        }
        C(!Report("wrongPanel").Known(),"wrongPanel");
        foreach(string test in new[]{"frames","observations","capture"})
            C(Report(test).S("Comparison")=="UnboundToolClock",test);
        foreach(string test in new[]{"noPair","otherLoad","overlap","differentProjection","oldStamp","fakePrice"}){
            var row=Report(test);
            C(row.S("OpeningNative")=="Unverified" && row.S("ToolNative")=="Unverified" &&
                row.S("Envelope")=="ExactToolBody" && !row.B("OpeningBothAmountsReceived"),test);
        }
        C(Report("forgedZero").S("Comparison")=="UnsupportedOrAmbiguousLine","freshHashDoesNotSignAnUnknownAsZero");
        C(Report("cost").S("Comparison")=="SameFrameLaterObservationDiffers","differentReading");
        foreach(string test in new[]{"name","site","slot2"})C(Report(test).S("Comparison")=="DifferentSelection",test);
        C(Report("tied").S("Comparison")=="ClockConflict","tied");
        C(Report("missingIndex").S("ToolView")=="IncompleteViewIndex","partialIndex");
        C(Report("duplicateClock").S("Comparison")=="NoVerifiedOpeningAmounts","duplicateClock");
        C(Report("noView").S("Comparison")=="NoVerifiedOpeningAmounts","noView");
        var absent=Report("noPrompt");
        C(!absent.B("OpeningBothAmountsReceived") && absent.S("OpeningNative")=="StampedLocalAndProject" &&
            absent.S("Envelope")=="ExactToolBody","openingDeliveryIndependent");
    }
}
