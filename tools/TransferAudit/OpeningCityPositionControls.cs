using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No trial input. Simulate the existing verifier's results, then rebind each edited envelope.
    static void OpeningCityControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        const string first="""# [L2] Turn 12 Empire Situational Overview — Empire #2 `local` (X, Era 3)""";
        const string head="""## [L2.4] Settlements: Yields, Built Assets, Active Queues & Build Options (`city_queue`, `city_buyout`, `city_workers`, `map_city`)""";
        const string a="""### [CAPITAL] City: **PrivateLeaf** (`cityId="7001"` @ `(1,0)`, MainTerr=`#5`, AttachedTerrs=`[5]`)""";
        const string b="""### City: **PrivateLeaf** (`cityId="7002"` @ `(2,1)`, MainTerr=`#8`, AttachedTerrs=`[8]`)""";
        const string compact="""- **Omitted Settlements (`1` more — inspect via `view_panel(tab="cities", targetId=...)`)**: PrivateLeaf(`cityId="7002"` @ `(2,1)`, Q=IDLE, Stab=90%)""";
        const string last="""## [L2.5] Technology Research Queue & Selectable Technologies (`research_queue`, `view_panel(tab="research")`)""";
        const string full=first+"\n"+head+"\n"+a+"\n"+b+"\n"+last;
        string Time(int k)=>DateTimeOffset.UnixEpoch.AddSeconds(k).ToString("O");
        J D(object data)=>JsonSerializer.SerializeToElement(data);
        J Town(int id,int n,int land)=>D(new{SettlementGuid=id,Status="City",IsCapital=id==7001,Column=n%4,Row=n/4,
            TileIndex=n,MainTerritoryIndex=land,AttachedTerritoryIndices=new[]{land}});
        J Hex(int n,int area)=>D(new{TileIndex=n,Column=n%4,Row=n/4,TerritoryIndex=area,VisibilityState="LiveVisible"});
        J Land(int id,int n,int area)=>D(new{TerritoryIndex=area,OwnerEmpireIndex=2,SettlementGuid=id,
            SettlementStatus="City",SettlementCenterTileIndex=n,Claimed=true,IsOwnedByCity=true});
        var v=D(new{Meta=new{Turn=12,EmpireIndex=2,SandboxFrame=81,SeatObservationSequence=17,CapturedAtUtc=Time(5),
            BridgeVersion="0.6.20",GameId="g",LoadId="l",EmpireGuid=77,IsAlive=true,WorldWidth=4,WorldHeight=2,NumberOfMajorEmpires=4},
            UnavailableSections=Array.Empty<string>(),Settlements=new[]{Town(7001,1,5),Town(7002,6,8)},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{Hex(1,5),Hex(6,8)},
            ExploredTerritories=new[]{Land(7001,1,5),Land(7002,6,8)}}});
        var mine=D(new{Seat=2,IsAlive=true,VisibleMask="Qg==",ExploredMask="Qg==",
            OwnSites=new[]{new{Id=7001,Column=1,Row=0,TileIndex=1,Status="City"},new{Id=7002,Column=2,Row=1,TileIndex=6,Status="City"}},
            Terrain=new[]{new object[]{1,5,0,"flat"},new object[]{6,8,0,"flat"}},
            Simulation=new{Frame=82,Seat=2,EconomicReadback=1,Settlements=new[]{
                new{Id=7001,Column=1,Row=0,Status="City"},new{Id=7002,Column=2,Row=1,Status="City"}}}});
        var seed=D(new{view=v,raw=new{Turn=12,Frame=81,Version=1,DetailSchema=3,Tiles=8,Revision=0,Game="g",Load="l",
            Token="scope",BeganUtc=Time(2),Utc=Time(3),Seats=new[]{D(new{Seat=0}),D(new{Seat=1}),mine,D(new{Seat=3})}}});
        void Test(string name,Func<J,bool> ok,string text=full,Action<JsonNode>? change=null)
        {
            var state=change==null?seed:edit(seed,change);
            var view=state.P("view");var sample=state.P("raw");
            var messages=new List<object>{new{role="system",content="local"},new{role="user",content=text}};
            if(name=="continued")messages.Add(new{role="assistant",content="later"});
            var doc=D(new{model=RelayModel,stream=false,messages,tools=new[]{new{type="function",function=new{name="view_panel"}}}});
            var payload=doc.GetRawText();
            var call=D(new{Turn=12,EmpireIndex=2,PhaseKind="Interactive",Round=1,SubPhase=1,SubPhaseIndex=1,
                CallSequence=17,CallIndexWithinTurn=1,Attempts=name=="retry"?2:1,TimestampUtc=Time(name=="old"?4:7),
                TotalElapsedMs=name=="long-request"?2200:11,PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),
                PriorConnectionFailures=new Dictionary<string,string>(),HttpStatusCode=200,StreamRequested=false,
                SseChunkCount=0,WireMatches=true,Succeeded=true,ParseSucceeded=true,ServedModel=RelayModel,RequestedModel=RelayModel,
                PromptTokens=17,CompletionTokens=11,FinishReason="tool_calls",CompactionApplied=name=="trimmed",
                RequestSha256=Digest(name=="wire-bytes"?"other":payload),ReturnedToolDigests=new[]{Digest("tool")},
                BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(payload)}});
            var manifest=D(new{Status=name=="running"?"Running":"Completed",GameId="g",LastLoadId="l"});
            var audit=new Trial(new TransitControl([],[]),name=="duplicate"?new[]{call,call}:new[]{call},manifest);
            audit.expectedPlayers.Add((12,2));audit.openings[(12,2)]=81;
            audit.signOpeningHashes[(12,2)]=Digest(name=="view-bytes"?"other":view.GetRawText());
            audit.CheckValue("SeatCoverage",12,-1,0,81,"Declared","bound",name=="authority"?"other":"bound");
            foreach(string key in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact",
                "MoneyNetExact","InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                audit.CheckValue("SeatToPrompt",12,2,1,81,key,"1",name=="core" && key=="Seat"?"2":"1");
            audit.mixedChecks.Add(new(17,2,"RemoteHttp",true,true,true,true,name!="provider"));
            if(name!="unsigned")audit.transitProviders.Add(17);
            audit.NoteWireSize(call,doc);
            if(name!="no-reference"){
                audit.referenceToken="scope";audit.revisions[(12,81)]=[sample];
                if(name is "overlap-next" or "future" or "latest"){
                    int start=name=="future"?6:4;
                    audit.revisions[(12,81)].Add(edit(sample,n=>{
                        n["Revision"]=1;n["BeganUtc"]=Time(start);n["Utc"]=Time(name=="latest"?5:7);
                        n["Seats"]![2]!["Simulation"]!["Settlements"]![0]!["Column"]=0;
                    }));
                }
            }
            var old=audit.checks.ToArray();
            var report=D(audit.OpeningCityReport(_=>doc,(_,_,_,_,_,_)=>view,()=>name=="resumed"));
            string encoded=report.GetRawText();
            verify(report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && audit.checks.SequenceEqual(old) &&
                audit.timings.Count==0 && !encoded.Contains("PrivateLeaf") && !encoded.Contains("7001") &&
                !encoded.Contains("7002") && !encoded.Contains("Qg==") && !encoded.Contains("(1,0)") &&
                report.List("Rows").ToArray() is [var row] && ok(row),"opening-city."+name);
        }

        J Field(J row,int i=0)=>row.List("Cities").ElementAtOrDefault(i);
        bool Empty(J row)=>row.S("Layout")=="Unverified" && !row.List("Cities").Any();
        bool Clear(J row)=>row.S("Transport")=="BoundFirstXS" && row.I("Observation")==17 &&
            row.S("NativeClock")=="AsOf" && row.I("Revision")==0 && row.List("Cities").Count()==2 &&
            row.List("Cities").All(x=>x.S("Form")=="Heading" && x.S("WireXY")=="Same" && x.S("WireMainTerr")=="Same" &&
                x.S("TerrainRegion")=="Same" && x.S("SimulationXY")=="Same" && x.S("ProjectionXY")=="Same");
        bool Hidden(J row)=>Field(row).S("Permission")=="Unverified" && Field(row).S("WireXY")=="Unverified" &&
            Field(row).S("SimulationXY")=="Unverified" && Field(row,1).S("WireXY")=="Same";
        bool NoPair(J row)=>Field(row).S("WireXY")=="Same" && Field(row).S("WireMainTerr")=="Same" &&
            Field(row).S("SimulationXY")=="Unverified" && Field(row).S("ProjectionXY")=="Unverified" &&
            Field(row).S("TerrainRegion")=="Unverified";

        Test("same-name",Clear);
        Test("windows",Clear,full.Replace("\n","\r\n"));
        Test("index",r=>Field(r,1).S("Form")=="Index" && Field(r,1).S("WireXY")=="Same" &&
            Field(r,1).S("WireMainTerr")=="NotPrinted" && Field(r,1).S("TerrainRegion")=="Same",full.Replace(b,compact));
        Test("moved",r=>Field(r).S("WireXY")=="Different" && Field(r).S("SimulationXY")=="Same",full.Replace("(1,0)","(0,0)"));
        Test("territory",r=>Field(r).S("WireMainTerr")=="Different" && Field(r).S("TerrainRegion")=="Same",full.Replace("#5`","#8`"));
        Test("index-moved",r=>Field(r,1).S("WireXY")=="Different",full.Replace(b,compact.Replace("(2,1)","(3,1)")));
        Test("spoof-tail",Empty,full.Replace(a,a+" | "+b));
        Test("duplicate-id",Empty,full.Replace("7002","7001"));
        Test("wrong-order",Empty,full.Replace(a+"\n"+b,b+"\n"+a));
        Test("count",Empty,full.Replace(b,compact.Replace("`1`","`2`")));
        Test("missing",Empty,full.Replace(b,""));
        Test("repeated",Empty,full.Replace(a,a+"\n"+a));
        Test("only-history",Empty,full.Replace(b,"")+"\n## [L4] memory\n"+b);
        Test("not-user",Empty,full.Replace("Empire #2","Empire #1"));
        Test("wrong-turn",Empty,full.Replace("Turn 12","Turn 120"));
        Test("twice",Empty,full+"\n"+full);
        Test("index-extra",Empty,full.Replace(b,compact+" MainTerr=`#8`"));
        foreach(var n in new[]{"running","resumed","unsigned","provider","trimmed","retry","duplicate","old","authority",
            "wire-bytes","view-bytes","core","continued","long-request"})Test(n,Empty);
        Test("wrong-load",Empty,change:n=>n["view"]!["Meta"]!["LoadId"]="other");
        Test("wrong-seat",Empty,change:n=>n["view"]!["Meta"]!["EmpireIndex"]=1);
        Test("wrong-frame",Empty,change:n=>n["view"]!["Meta"]!["SandboxFrame"]=82);
        Test("gap",Empty,change:n=>n["view"]!["UnavailableSections"]!.AsArray().Add("Map"));
        Test("fog",Hidden,change:n=>n["view"]!["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
        Test("peer",Hidden,change:n=>n["view"]!["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1);
        Test("alias",Hidden,change:n=>{var cells=n["view"]!["Map"]!["ExploredHexTiles"]!.AsArray();cells.Add(cells[0]!.DeepClone());});
        Test("no-reference",NoPair);
        Test("later",r=>NoPair(r) && r.S("NativeClock")=="AfterCapture",change:n=>{
            n["raw"]!["BeganUtc"]=Time(6);n["raw"]!["Utc"]=Time(7);});
        Test("overlap",r=>NoPair(r) && r.S("NativeClock")=="SamplingOverlap",change:n=>n["raw"]!["Utc"]=Time(6));
        Test("overlap-next",r=>NoPair(r) && r.S("NativeClock")=="Ambiguous");
        Test("future",Clear);
        Test("latest",r=>r.I("Revision")==1 && Field(r).S("SimulationXY")=="Different" && Field(r).S("WireXY")=="Same");
        Test("native-load",NoPair,change:n=>n["raw"]!["Load"]="other");
        Test("native-seat",NoPair,change:n=>n["raw"]!["Seats"]![2]!["Seat"]=3);
        Test("no-visibility",NoPair,change:n=>n["raw"]!["Seats"]![2]!["VisibleMask"]="QA==");
        Test("no-exploration",NoPair,change:n=>n["raw"]!["Seats"]![2]!["ExploredMask"]="QA==");
        Test("off-clock",r=>Field(r).S("SimulationXY")=="Unverified" && Field(r).S("ProjectionXY")=="Same",
            change:n=>n["raw"]!["Seats"]![2]!["Simulation"]!["Frame"]=81);
        Test("native-region",r=>Field(r).S("TerrainRegion")=="Different" && Field(r).S("WireMainTerr")=="Same",
            change:n=>n["raw"]!["Seats"]![2]!["Terrain"]![0]![1]=6);
        Test("projection",r=>Field(r).S("ProjectionXY")=="Different" && Field(r).S("SimulationXY")=="Same",change:n=>{
            var city=n["raw"]!["Seats"]![2]!["OwnSites"]![0]!;city["Column"]=0;city["TileIndex"]=0;});
    }
}
