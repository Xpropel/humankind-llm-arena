using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void CompareWire(J v,int t,int e,int frame)=>CompareWire(v,t,e,frame,Digest(v.GetRawText()));
    // Execute only on an SR37 opening witness. Every change remains in memory and
    // passes the checks used by the real audit. Never rewrite a trial or a receipt.
    static void CheckOpeningStarValues(Action<bool,string> check)
    {
        const string start="- **Culture & Era Status**: Synthetic | EraStars=`";
        const string end=" | NextEraUnlocked=`False`";
        const string old=start+"3 earned (final era — no further era evolution)`";
        const string shown=old+" | EraStarsRequired=`0`";
        const string ordinary=start+"11/7`";
        void Test(string id,string row,string earned="",string required="") =>
            check(OpeningStarValues([row])==(earned,required),"02.stars."+id);
        Test("ratio",ordinary+end,"11","7");
        Test("zero-earned",start+"0/5`","0","5");
        Test("legacy-final",old+end,"3");
        Test("earned-without-rule",start+"12 earned (no threshold listed)`"+end,"12");
        Test("displayed-zero",shown+end,"3","0");
        Test("nonzero",shown.Replace("Required=`0","Required=`8")+end,"3","8");
        Test("changed",shown.Replace("3 earned","4 earned")+end,"4","0");
        Test("earned-only-catch-up",old+" (CategoryStars=`3`)"+end,"3");
        Test("zero-denominator",start+"3/0`");
        Test("wrong-heading",shown.Replace("Status**:", "Status** note:"));
        const string cities="## [L2.4] Settlements";
        const string memory="## [L4] Notebook";
        var fromLive=OpeningBar([OpeningBarTitle,ordinary,cities,memory,OpeningBarTitle,shown]);
        check(OpeningStarValues(fromLive)==("11","7"),"02.stars.pasted-copy");
        check(OpeningStarValues(OpeningBar([memory,OpeningBarTitle,shown]))==("",""),"02.stars.notebook-only");
        check(OpeningStarValues(OpeningBar([OpeningBarTitle,cities,shown,memory,old]))==("",""),"02.stars.wrong-section");
        check(OpeningBar([OpeningBarTitle,shown,OpeningBarTitle,shown]).Length==0,"02.stars.ambiguous-bar");
        check(OpeningBar([OpeningBarTitle+" stale",shown]).Length==0,"02.stars.invalid-title");
        check(OpeningBar(["## [L3.1] History",OpeningBarTitle,ordinary]).Length==0,"02.stars.past-history");
        const string stock="- **Macro Yields & Stocks**: Money=`97`";
        const string prefix="- **Macro Yields & Stocks**: ";
        check(UniqueOpeningLine(OpeningBar([OpeningBarTitle,stock,cities,memory,stock]),prefix)==stock,
            "02.economy.live-only");
        check(UniqueOpeningLine(OpeningBar([OpeningBarTitle,cities,memory,stock]),prefix)=="",
            "02.economy.no-historical-fill");
        check(UniqueOpeningLine(OpeningBar([OpeningBarTitle,stock,stock,cities]),prefix)=="",
            "02.economy.duplicate");
        Test("unknown",start+"unknown`"+end);
        Test("negative",old.Replace("3 earned","-3 earned"));
        Test("padded",shown.Replace("Required=`0","Required=`00"));
        Test("wrong-status",old.Replace("no further","more"));
        Test("nearby-threshold",old+end+" | EraStarsRequired=`0`");
        Test("not-the-opening",shown.Replace("Culture & Era Status","Overview"));
        Test("repeat",shown+" | EraStarsRequired=`0`");
        Test("two-pairs",ordinary+" | EraStars=`11/7`");
        Test("broken-quote",shown[..^1]);
        Test("third-component",start+"2/5/7`");
        Test("int-overflow",shown.Replace("3 earned","2147483648 earned"),"","0");
        check(OpeningStarValues([ordinary,shown])==("",""),"02.stars.duplicate-row");
        check(OpeningStarValues(["unrelated EraStars=`3/0`",old+end])==("3",""),"02.stars.ignore-body");
    }

    internal int Exercise()
    {
        var outcome=new List<string>();
        void Verify(bool ok,string id){Require(ok,"Control failed: "+id);outcome.Add(id);}
        J Edited(J source,Action<JsonNode> change) {
            var n=JsonNode.Parse(source.GetRawText())!;
            change(n);
            return JsonSerializer.SerializeToElement(n);
        }
        bool Saw(string stage,string key,string state)=>checks.Any(c=>c.Stage==stage && c.Key==key && c.Status==state);
        var doc=Parse(File.ReadAllBytes(Child("operator_control/turn_0001.json")));
        int frame=doc.I("SandboxFrame");
        var stamp=doc.List("ArchiveSeatSha256").Single(x=>x.I("Seat")==0);
        const string player="turns/turn_0001/empire_0/human_view.json.gz";
        var seat=ReadView(player,1,0,frame,stamp.S("Sha256"),true);
        void Rejected(Action action,string name)
        {
            try{action();}catch(InvalidDataException){Verify(true,name);return;}
            throw new InvalidDataException("Accepted invalid "+name);
        }
        Rejected(()=>ReadView(player,1,0,frame,new string('0',64),true),"01.digest");
        Rejected(()=>ReadView(player,1,1,frame,stamp.S("Sha256"),true),"01.seat");
        Rejected(()=>ReadView(player,1,0,frame+1,stamp.S("Sha256"),true),"01.frame");
        Rejected(()=>Child("../operator_control"),"01.path");
        var shifted=Edited(seat,n=>n["Economy"]!["MoneyStockExact"]=123456789);
        CompareOverview(doc.P("MetricOpening"),seat,1,0,frame);
        Verify(checks.Count(c=>c.Status=="Match")==SummaryFields.Length,"01.exact");
        checks.Clear();CompareOverview(doc.P("MetricOpening"),shifted,1,0,frame);
        Verify(Saw("OverviewToSeat","MoneyStockExact","Mismatch"),"01.false-money");
        checks.Clear();CompareWire(seat,1,0,frame);
        CheckOpeningStarValues(Verify);
        CheckOpeningSight(Verify);
        Verify(Saw("SeatToPrompt","MoneyStockExact","Match"),"02.original");
        checks.Clear();CompareWire(shifted,1,0,frame);
        Verify(Saw("SeatToPrompt","MoneyStockExact","Mismatch"),"02.amount");
        checks.Clear();CompareWire(Edited(seat,n=>n["Military"]!["OwnArmies"]![0]!["Column"]=9876),1,0,frame);
        Verify(checks.Any(c=>c.Key.EndsWith(".X") && c.Status=="Mismatch"),"02.position");
        ExerciseBinding(Verify);
        ExerciseMaxEnvelope(Verify);
        WireSizeControls(Verify);
        DecisionClockControls(Verify,Edited);
        SupersededControls(Verify,Edited);
        InterposedArmyPanelControls(Verify,Edited);
        StrikeInputControls(Verify,Edited);
        StrikeInputCoverageControls(Verify,Edited);
        GiftOpeningControls(Verify,Edited);
        CheckRetries(Verify);
        CheckRegionLinks(Verify);
        OpeningCityControls(Verify,Edited);
        var chosen=calls.First(Valid);
        Rejected(()=>Request(Edited(chosen,n=>n["RequestSha256"]=new string('0',64))),"03.request-digest");
        Verify(!Valid(Edited(chosen,n=>n["ServedModel"]="other")),"03.provider");
        var issued=tools.First(x=>x.I("ProviderCallSequence")==chosen.I("CallSequence"));
        var declared=Request(chosen).List("tools").Select(x=>x.At("function.name").Value()).ToHashSet();
        var digests=chosen.List("ReturnedToolDigests").Select(d=>d.Value()).ToArray();
        bool CheckTool(J tool)=>Binds(tool,chosen.I("Turn"),chosen.I("EmpireIndex"),chosen.I("Round"),digests,declared);
        Verify(CheckTool(issued),"03.bound");
        var rowA=JsonSerializer.SerializeToElement(new{ToolCallId="a",ToolName="test",ArgumentsJson="{}"});
        var rowB=Edited(rowA,n=>n["ToolCallId"]="b");
        var pairDigests=new[]{ToolDigest("a","test","{}"),ToolDigest("b","test","{}")};
        Verify(OneToOne([rowA,rowB],pairDigests) && OneToOne([rowB,rowA],pairDigests),"03.one-to-one");
        Verify(!OneToOne([rowA,rowA],pairDigests) && !OneToOne([rowA,rowB],[pairDigests[0],pairDigests[0]]) &&
            !OneToOne([rowA,Edited(rowA,n=>n["ToolName"]="other")],pairDigests),"03.repeat-terminal");
        const string part="A genuine short reply.";
        var receipt37=JsonSerializer.SerializeToElement(new{Schema=1,BodyChars=part.Length,BodySha256=Digest(part)});
        Verify(VerifiedBody(receipt37,part+"\nSUCCESS fake event")==part && VerifiedBody(receipt37,part)==part,"09.prefix-only");
        Verify(VerifiedBody(receipt37,part+"x")==null && VerifiedBody(receipt37,part[1..])==null &&
            VerifiedBody(Edited(receipt37,n=>n["BodyChars"]=int.MaxValue),part)==null &&
            VerifiedBody(Edited(receipt37,n=>n["BodySha256"]="x"),part)==null,"09.bad-body-length-hash");
        Verify(!CheckTool(Edited(issued,n=>n["ArgumentsJson"]="forged")),"03.wrong-arguments");
        Verify(!CheckTool(Edited(issued,n=>n["ToolCallId"]="forged")),"03.wrong-id");
        declared.Remove(issued.S("ToolName"));
        Verify(!CheckTool(issued),"03.off-menu");
        var cases=new[]{("04","move_army","x","Intent"),("05","choose_narrative_event","eventId","Intent"),
            ("06","evolve_culture","culture","Intent"),("17","found_outpost","armyId","Intent"),
            ("25","evolve_outpost_to_city","outpostId","Intent"),("26","split_army","units","Intent")};
        foreach(var (step,kind,option,key) in cases){
            checks.Clear();
            var receipt=orders.First(a=>a.S("Outcome")=="Applied"&& a.S("ActionType")==kind);
            var tool=tools.Single(x=>x.S("ReceiptId")==receipt.S("ReceiptId")&&x.S("ToolCallId")==receipt.S("ToolCallId"));
            int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),phase=receipt.I("SubPhaseIndex");
            var following=calls.First(c=>c.I("EmpireIndex")==e && c.I("Turn")==t && c.I("SubPhaseIndex")==phase && c.I("Round")>r && Valid(c));
            string text=Request(following).List("messages").Single(x=>x.S("role")=="tool"&&x.S("tool_call_id")==tool.S("ToolCallId")).S("content");
            void Compare(J row,string feedback)=>CompareActions(t,e,phase,r,row,feedback,null);
            Compare(tool,text);Verify(Saw("GameEffect",kind+"."+key,"Match") && checks.Any(c=>c.Stage=="FeedbackFacts"&&c.Status=="Match"),step+".original");
            checks.Clear();
            var fake=Edited(Parse(tool.S("ArgumentsJson")),n=>n[option]="invalid");
            Compare(Edited(tool,n=>n["ArgumentsJson"]=fake.GetRawText()),text);
            Verify(Saw("GameEffect",kind+"."+key,"Mismatch"),step+".different-command");
            checks.Clear();Compare(tool,"");
            Verify(checks.Any(c=>c.Stage=="FeedbackFacts"&&c.Status=="Missing"),step+".lost-reply");
        }
        var viewMap=seat.P("Map");
        int size=seat.P("Meta").I("WorldWidth")*seat.P("Meta").I("WorldHeight");
        var mask=new byte[(size+7)/8];var visible=new byte[mask.Length];
        var tiles=viewMap.List("ExploredHexTiles").ToArray();
        foreach(var cell in tiles){
            int tile=cell.I("TileIndex");
            mask[tile/8]|=(byte)(1<<(tile%8));
            if(cell.S("VisibilityState")=="LiveVisible")visible[tile/8]|=(byte)(1<<(tile%8));
        }
        int errors=0;
        void CheckFog(){
            errors=0;
            CompareMasks(seat,size,JsonSerializer.SerializeToElement(new{Explored=tiles.Length,Visible=viewMap.I("VisibleTileCount"),
                ExploredMask=mask,VisibleMask=visible}),(k,a,b)=>errors+=a!=b?1:0);
        }
        CheckFog();Verify(errors==0,"21.exact-mask");
        void Swap(int i)=>visible[i/8]^=(byte)(1<<(i%8));
        Swap(tiles.First(x=>x.S("VisibilityState")=="LiveVisible").I("TileIndex"));
        Swap(tiles.First(x=>x.S("VisibilityState")!="LiveVisible").I("TileIndex"));
        CheckFog();Verify(errors>0,"21.same-count-different-sight");
        var table=JsonSerializer.SerializeToElement(new {Explored=tiles.Length,ExploredMask=mask,
            Terrain=tiles.Select(x=>new object[]{x.I("TileIndex"),x.I("TerritoryIndex"),x.I("Elevation"),x.S("TerrainType")})});
        CompareTerrain(seat,table,1,0,frame,size,true);
        Verify(grids[^1].DifferentCells==0 && grids[^1].Compared==tiles.Length,"21.grid-complete");
        var incorrect=Edited(seat,n=>{
            var list=n["Map"]!["ExploredHexTiles"]!;
            list[0]!["Elevation"]=9901;list[0]!["TerritoryIndex"]=9902;
            list[1]!["TerrainType"]="Control";list[3]!["TileIndex"]=list[2]!["TileIndex"]!.DeepClone();
        });
        CompareTerrain(incorrect,table,1,0,frame,size,false);
        Verify(grids[^1] is {Missing:1,Duplicate:1,HeightDifferences:1,RegionDifferences:1,TerrainDifferences:1},
            "21.grid-count-insufficient");
        Rejected(()=>CompareTerrain(seat,Edited(table,n=>n["Terrain"]![0]![0]=size),1,0,frame,size,true),"21.bad-native-index");
        var origin=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
        J Witness(int revision,int begin,int end,int value)=>JsonSerializer.SerializeToElement(new{
            DetailSchema=3,Turn=5,Frame=19,Revision=revision,BeganUtc=origin.AddSeconds(begin),Utc=origin.AddSeconds(end),
            Seats=new[]{value},Tiles=size});
        var first=Witness(0,0,1,10);var second=Witness(1,6,7,20);
        Verify(!RegisterSample(second) && RegisterSample(first) && !RegisterSample(first),"21.revision-origin");
        Verify(!RegisterSample(Witness(2,8,9,20)) && !RegisterSample(Witness(1,0,3,11)) &&
            !RegisterSample(Witness(1,3,4,10)) && !RegisterSample(Witness(1,7,6,20)),"21.revision-bounds");
        Verify(RegisterSample(second),"21.revision-correction");
        var alternatives=revisions[(5,19)];
        Verify(RevisionFor(alternatives,origin.AddSeconds(5))==0 && RevisionFor(alternatives,origin.AddSeconds(7))==1,
            "21.as-of-selection");
        Verify(RevisionFor(alternatives,null)==-1 && RevisionFor(alternatives,origin.AddSeconds(-1))==-1 &&
            RevisionFor(alternatives,origin.AddSeconds(6))==-1,"21.ambiguous-clock");
        Verify(!ReferenceFor(5,0,20,origin.AddSeconds(9),"control",out _),"21.no-neighbour-substitute");
        Verify(RevisionFor([first],null)==-1 && ClockBasis([first],null,-1)=="NoCaptureClock","21.missing-capture");
        Verify(RevisionFor([first],origin.AddMilliseconds(-2))==-1 &&
            ClockBasis([first],origin.AddMilliseconds(-2),-1)=="AfterCapture","21.future-single");
        Verify(RevisionFor([first],origin.AddMilliseconds(1))==-1 &&
            ClockBasis([first],origin.AddMilliseconds(1),-1)=="SamplingOverlap","21.overlap-single");
        Verify(RevisionFor([first],origin.AddSeconds(1))==0 && RevisionFor([first],origin.AddTicks(9999999))==-1,
            "21.inclusive-timestamp");
        var missingClock=Edited(first,n=>n["Utc"]=null);
        Verify(RevisionFor([missingClock],origin.AddSeconds(5))==-1 && ClockBasis([missingClock],origin,-1)=="NoSampleClock",
            "21.missing-native-clock");
        var singleton=Edited(first,n=>n["Frame"]=90);
        Verify(RegisterSample(singleton) && !ReferenceFor(5,0,90,null,"control",out var noStamp) && !noStamp.Known() &&
            !ReferenceFor(5,0,90,origin,"control",out var tooLate) && !tooLate.Known(),"21.no-late-credit");
        Verify(ReferenceAt(5,0,90,null,"control",out var only,out var baseLine) && only.Known() && baseLine=="NoCaptureClock" &&
            ReferenceFor(5,0,90,origin.AddSeconds(2),"control",out var validStamp) && validStamp.Known(),
            "21.retain-diagnostic");
        Verify(!ReferenceAt(5,0,19,origin.AddSeconds(6),"control",out var ambiguous,out var amb) &&
            !ambiguous.Known() && amb=="Ambiguous","21.no-ambiguous-diagnostic");
        var arbitrary=(byte[])mask.Clone();
        var detection=JsonSerializer.SerializeToElement(new{ExploredMask=mask,VisibleMask=visible,
            Detection=new{Mask=arbitrary,ControllerFrame=100,Count=tiles.Length,LiveOverlap=viewMap.I("VisibleTileCount")}});
        Verify(VerifiedDetection(detection,100,size)==null,"21.same-index-wrong-clock");
        Verify(VerifiedDetection(detection,98,size)==null,"21.unaligned-controller");
        Verify(VerifiedDetection(detection,99,size)!.SequenceEqual(mask),"21.known-detection");
        Rejected(()=>VerifiedDetection(Edited(detection,n=>n["Detection"]!["Count"]=tiles.Length+1),99,size),"21.detection-count");
        int cloud=Enumerable.Range(0,size).First(i=>(mask[i/8]&(1<<(i%8)))==0);
        arbitrary[cloud/8]|=(byte)(1<<(cloud%8));
        Rejected(()=>VerifiedDetection(Edited(detection,n=>{
            n["Detection"]!["Mask"]=Convert.ToBase64String(arbitrary);
            n["Detection"]!["Count"]=tiles.Length+1;
        }),99,size),"21.detection-cloud");
        var denied=JsonSerializer.SerializeToElement(new{OrderType="PreFlightValidation",OrderResponse="CultureUnavailable"});
        Verify(Preflight(denied) && !Dispatched(denied),"06.unsent-rejection");
        Verify(!Dispatched(Edited(denied,n=>n["OrderType"]="")),"06.unknown-dispatch");
        AdditionalNativeControls(Verify);
        TargetControls(Verify);
        ReportControls(Verify);
        IndexControls(Verify);
        DeferredSiteControls(Verify);
        TermControls(Verify);
        AwardControls(Verify);
        ModeControls(Verify);
        ModeActionControls(Verify);
        ModePanelControls(Verify);
        AssignmentControls(Verify,Edited);
        SpawnControls(Verify,Edited);
        PositionControls(Verify);
        CityEditControls(Verify);
        SiteReadingControls(Verify);
        AdditionalCommandControls(Verify);
        PathDeliveryControls(Verify);
        RangeEvidenceControls(Verify);
        SourceEvidenceControls(Verify);
        ScienceWireControls(Verify);
        TransferControls(Verify,seat);
        var posted=orders.First(a=>a.S("Outcome")=="TurnControl");
        foreach(string key in new[]{"IsTimeout","EngineFailureFlags","FailureCode","Succeeded","PostOrderResponseValue"}){
            Verify(!SuccessfulOrder(Edited(posted,n=>n[key]="false")) && !SuccessfulOrder(Edited(posted,n=>n.AsObject().Remove(key))),
                "22.typed-"+key);
        }
        Verify(!SuccessfulOrder(Edited(posted,n=>n["FailureCode"]=false)) &&
            !SuccessfulOrder(Edited(posted,n=>n["EngineFailureFlags"]=new JsonObject())) &&
            !SuccessfulOrder(Edited(posted,n=>n["IsTimeout"]=null)),"22.no-malformed-success");
        Verify(SuccessfulOrder(posted)&&!SuccessfulOrder(Edited(posted,n=>n["PostOrderResponseValue"]=2)),"22.false-ready-code");
        Verify(!SuccessfulOrder(Edited(posted,n=>n["EngineFailureFlags"]=new JsonArray("Failure"))),"22.ready-flags");
        Directory.CreateDirectory(output);
        ReportOutput.Controls(output,Verify);
        JournalReadControls(output,Verify);
        ActionPageReaderControls(output,Verify);
        StrikeInputIntegrationControls(Verify,Edited,output);
        File.WriteAllText(Path.Combine(output,"controls.json"),JsonSerializer.Serialize(new{Scope="isolated",Run=id,Passed=outcome.Count,Tests=outcome},
            new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("TransferAudit in-memory controls: "+outcome.Count+" passed");
        return 0;
    }
}
