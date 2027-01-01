using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic provider envelopes and published pages only. Changed fixtures
    // receive new hashes unless the proof itself is the intended negative case.
    static void EmpireSquadronControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        const string gameKey="synthetic-world",loadKey="synthetic-load",token="sample-scope";
        const string hidden="SYNTHETIC_PANEL_TEXT",id="synthetic-panel";
        const string line="- ControlledSettlements=3 | ControlledCities=2 (excludes captured cities) | OwnArmies=2";
        const string header="[Panel input T11 E1 F36]\n[Panel page 1/1]\n## E1 | Turn 11 | ";
        const string alive="- IsAlive=True | EliminationCountdown = unknown";
        string raw=header+hidden+"\n"+alive+"\r\n"+line+"\r\n- Other observations";
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        string At(int n)=>DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(n).ToString("O");
        const int ground=713001,other=713002,wing=713003;
        object Army(int key,int tile,params int[] units)=>new{ArmyGuid=key,OwnerEmpireIndex=1,TileIndex=tile,
            Column=tile%6,Row=tile/6,TerritoryIndex=2,OwnCondition=new{OwnRosterVerified=true},
            UnitsTotalCount=units.Length,Units=units.Select(k=>new{UnitGuid=k})};
        object Squadron(int key,int tile,int member)=>new{SquadronGuid=key,OwnerEmpireIndex=1,TileIndex=tile,
            Column=tile%6,Row=tile/6,TerritoryIndex=2,OwnRosterVerified=true,UnitCount=1,Units=new[]{new{UnitGuid=member}}};
        object Observed(int key,int tile,params int[] units)=>new{Id=key,TileIndex=tile,TerritoryIndex=2,
            Members=units.Select(k=>new{Id=k})};
        J Page(int observation,bool swap=false)=>D(new{
            Meta=new{Turn=11,EmpireIndex=1,EmpireGuid=91281,GameId=gameKey,LoadId=loadKey,IsAlive=true,
                BridgeVersion="0.6.20",SandboxFrame=36,SeatObservationSequence=observation,CapturedAtUtc=At(observation),
                WorldWidth=6,WorldHeight=4},UnavailableSections=Array.Empty<string>(),
            Economy=new{CityCounts=new{ViewerEmpireIndex=1,Turn=11,SandboxFrame=36,ArmyCount=2,CityCount=2.0m,SettlementCount=3.0m}},
            Military=new{OwnArmyCount=2,OwnArmiesTotalCount=2,
                OwnArmies=new[]{Army(ground,0,814301,814302),swap?Army(wing,8,814304):Army(other,8,814303)},
                OwnSquadrons=new[]{swap?Squadron(other,8,814303):Squadron(wing,8,814304)}}});
        var reference=D(new{Version=1,DetailSchema=3,Token=token,Game=gameKey,Load=loadKey,Turn=11,Frame=36,
            Tiles=24,One=1000,Revision=0,BeganUtc=At(7),Utc=At(9),
            Seats=new object[]{new{Seat=0},new{Seat=1,IsAlive=true,Simulation=new{Seat=1,Frame=37},
                VisibleMask="AAAA",OwnSites=new[]{new{Id=81},new{Id=82},new{Id=83}},
                OwnArmies=new[]{Observed(wing,8,814304),Observed(ground,0,814302,814301),Observed(other,8,814303)}},
                new{Seat=2},new{Seat=3}}});
        var manifest=D(new{GameId=gameKey,LastLoadId=loadKey,WorldWidth=6,WorldHeight=4,RedactedConfig=new{PlayerRoundsPerTurn=60}});
        var arg=D(new{tab="empire"}).GetRawText();
        var menu=new[]{new{type="function",function=new{name="view_panel",parameters=new{type="object",
            properties=new{tab=new{type="string",@enum=new[]{"empire","military"}}},required=new[]{"tab"}}}}};
        J[] greeting=[D(new{role="system",content="Test"}),D(new{role="user",content=hidden})];
        J ReadTool(int round,string text)=>D(new{Turn=11,EmpireIndex=1,Round=round,ToolName="view_panel",
            ProviderCallSequence=round*2,ToolCallId=round==1?id:"another-id",TargetKey=round==1?"empire":"military",
            ArgumentsJson=round==1?arg:D(new{tab="military"}).GetRawText(),
            Succeeded=true,PendingVerification=false,IsEndTurnGate=false,VerifiedActions=0,OrderRows=0,
            Delivery=new{Schema=1,InputFrame=36,ReturnedFrame=36,InputObservation=12,ReturnedObservation=12,
                InputCapturedAtUtc=At(12),ReturnedCapturedAtUtc=At(12),BodyChars=text.Length,BodySha256=Digest(text)}});
        J Provider(int r,J doc,J tool){
            string text=doc.GetRawText();
            return D(new{Turn=11,EmpireIndex=1,Round=r,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                CallIndexWithinTurn=r,CallSequence=r*2,TimestampUtc=At(r==1?12:16),TotalElapsedMs=120,Attempts=1,
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
                SseChunkCount=0,RequestedModel=RelayModel,ServedModel=RelayModel,RequestSha256=Digest(text),
                PromptTokens=100,CompletionTokens=10,FinishReason="tool_calls",CompactionApplied=false,
                CompactionTruncatedChars=0,BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(text)},
                ActiveToolCount=1,ActiveTools=new[]{"view_panel"},
                ReturnedToolDigests=new[]{ToolDigest(tool.S("ToolCallId"),"view_panel",tool.S("ArgumentsJson"))},
                DecisionView=new{Schema=1,Turn=11,Seat=1,Frame=36,SeatObservation=r==1?11:12,CapturedAtUtc=At(r==1?11:12)}});
        }
        var seed=D(new{opening=Page(11),pre=Page(13),exact=Page(12),reference});
        void Case(string test,string expect="none",Action<JsonNode>? change=null)
        {
            var input=change==null?seed:edit(seed,change);
            var first=input.P("opening");var adjacent=input.P("pre");var exact=input.P("exact");
            var sample=input.P("reference");
            string body=test switch{
                "twice"=>raw+"\n"+line,"relocated"=>raw.Replace(line,"- unrelated")+"\n"+line,
                "foreign-title"=>raw.Replace("## E1","## E2"),"page-two"=>raw.Replace("1/1","2/2"),
                "foreign-header"=>raw.Replace("T11 E1 F36","T11 E1 F37"),
                "number-prefix"=>raw.Replace("OwnArmies=2","OwnArmies=2.1"),
                "footer-only"=>raw[..raw.IndexOf(line,StringComparison.Ordinal)],_=>raw};
            var tool=ReadTool(1,body);var following=ReadTool(2,"Another synthetic reading");
            switch(test){
                case "wrong-time":tool=edit(tool,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=At(13));break;
                case "wrong-observation":tool=edit(tool,n=>n["Delivery"]!["ReturnedObservation"]=13);break;
                case "different-return":tool=edit(tool,n=>n["Delivery"]!["ReturnedFrame"]=37);break;
                case "no-clock":tool=edit(tool,n=>n["Delivery"]!.AsObject().Remove("InputObservation"));break;
                case "no-signature":tool=edit(tool,n=>n["Delivery"]!.AsObject().Remove("BodySha256"));break;
                case "wrong-target":tool=edit(tool,n=>n["TargetKey"]="cities");break;
                case "different-seat":tool=edit(tool,n=>n["EmpireIndex"]=2);break;
                case "id-reuse":following=edit(following,n=>n["ToolCallId"]=id);break;
            }
            var sent=D(new{model=RelayModel,stream=false,messages=greeting,tools=menu});
            var reply=D(new{role="assistant",content=(string?)null,tool_calls=new[]{new{index=0,id,type="function",
                function=new{name="view_panel",arguments=test=="wrong-echo"?"{}":arg}}}});
            string text=test=="footer-only"?body+"\n"+line:test=="altered"?body.Replace("OwnArmies=2","OwnArmies=3"):body+"\r\n";
            var result=D(new{role="tool",tool_call_id=id,content=text});
            var received=D(new{model=RelayModel,stream=false,messages=greeting.Concat(new[]{reply,result}),tools=menu});
            var source=Provider(1,sent,tool);var receiver=Provider(2,received,following);
            switch(test){
                case "bad-digest":receiver=edit(receiver,n=>n["RequestSha256"]=Digest("elsewhere"));break;
                case "receiver-seat":receiver=edit(receiver,n=>n["EmpireIndex"]=2);break;
                case "receiver-round":receiver=edit(receiver,n=>n["Round"]=3);break;
                case "receiver-clock":receiver=edit(receiver,n=>n["DecisionView"]!["SeatObservation"]=13);break;
                case "receiver-wire":receiver=edit(receiver,n=>n["WireMatches"]=false);break;
            }
            J[] series=test=="no-next"?[source]:[source,receiver];
            J[] toolsForTest=[tool,following];
            if(test is "another-panel" or "another-frame"){
                var extra=edit(tool,n=>{
                    n["ToolCallId"]="second-panel";
                    if(test=="another-frame")n["Delivery"]!["InputFrame"]=37;
                });
                toolsForTest=[tool,extra,following];
            }
            var index=new List<J>();
            var pages=new Dictionary<string,J>();
            void Add(J page,int seq,string name,string stage="pre_action"){
                pages.Add(name,page);
                index.Add(D(new{Seq=seq,Turn=11,Seat=1,SandboxFrame=36,Stage=stage,RelativePath=name,
                    Sha256=Digest(page.GetRawText()),SeatObservationSequence=page.At("Meta.SeatObservationSequence").D(),
                    CapturedAtUtc=page.P("Meta").S("CapturedAtUtc")}));
            }
            if(test is "exact" or "exact-conflict" or "same-hash" or "two-digests" or "underlying-gap"){
                Add(exact,3,"current");
                if(test=="two-digests")Add(edit(exact,n=>n["Extra"]=1),4,"changed");
                if(test=="same-hash")Add(exact,4,"repeated");
            }
            if(test!="opening-only")Add(adjacent,5,"pre",test=="wrong-stage"?"post_accept":"pre_action");
            if(test=="duplicate-seq")index.Add(D(new{Turn=11,Seat=2,Seq=5,SandboxFrame=36}));
            if(test=="other-seat")index.Add(D(new{Turn=11,Seat=2,Seq=6,SandboxFrame=36}));
            if(test=="reused-clock")index.Add(D(new{Turn=11,Seat=1,Seq=7,SandboxFrame=37,SeatObservationSequence=12}));
            if(test=="index-time")index[0]=edit(index[0],n=>n["CapturedAtUtc"]=At(14));
            if(test=="opening-exact")first=Page(12);
            var tr=new Trial(new TransitControl([],toolsForTest),series,index.ToArray(),manifest);
            foreach(var call in series){
                int seq=call.I("CallSequence");
                tr.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,true));
                tr.transitProviders.Add(seq);
                tr.NoteWireSize(call,seq==2?sent:received);
            }
            tr.referenceToken=token;
            if(test!="no-native")tr.RegisterSample(sample);
            if(test=="two-revisions")tr.RegisterSample(edit(sample,n=>{
                n["Revision"]=1;n["BeganUtc"]=At(10);n["Utc"]=At(11);n["Seats"]![0]!["Other"]=true;
            }));
            tr.expectedPlayers.Add((11,1));
            tr.openings[(11,1)]=36;
            tr.signOpeningHashes[(11,1)]=Digest(first.GetRawText());
            tr.RememberDecisionView(first,Digest(first.GetRawText()),true,11,1,36);
            foreach(var page in pages.Values)tr.RememberDecisionView(page,Digest(page.GetRawText()),false,11,1,36);
            if(test=="underlying-gap" || test=="bracket"){
                // Exercise the unchanged raw check and preserve its mismatch.
                tr.CompareDynamicInput(tool,body,null);
            }else{
                tr.checks.Add(new("PanelInput",11,1,1,36,"empire.Frame","Match","T11 E1 F36","T11 E1 F36"));
                tr.checks.Add(new("PanelInput",11,1,1,36,"empire.OwnArmies","Mismatch",test=="wrong-count"?"4":"3","2"));
                if(test=="duplicate-check")tr.checks.Add(tr.checks[^1]);
            }
            var original=tr.checks.ToArray();
            int oldTiming=tr.timings.Count;
            J Read(string path,int t,int seat,int frame,string digest,bool opening){
                if(test=="missing-file")throw new InvalidDataException("Synthetic read failed");
                var page=opening?first:pages[path];
                if(Digest(page.GetRawText())!=digest || t!=11 || seat!=1 || frame!=36 ||
                   opening && path!="turns/turn_0011/empire_1/human_view.json.gz")throw new InvalidDataException();
                return page;
            }
            var report=D(tr.EmpireSquadronReport(call=>call.I("CallSequence")==2?sent:received,Read));
            var rows=report.List("Rows").ToArray();
            bool safe=report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && report.I("DeliveryCredit")==0 &&
                report.I("RawMismatches")==rows.Length && rows.Length==(test=="duplicate-check"?2:1) &&
                tr.checks.SequenceEqual(original) && tr.timings.Count==oldTiming &&
                !new[]{hidden,gameKey,loadKey,token,"713001","814304","91281","BodySha256","ToolCallId"}
                    .Any(x=>report.GetRawText().Contains(x,StringComparison.Ordinal));
            bool Count(J x,int position)=>x.I("Observation")==position && x.I("Armies")==2 &&
                x.I("Squadrons")==1 && x.I("Members")==4;
            bool Paired(J x)=>x.I("Source")==2 && x.I("Receiver")==4 && x.I("PanelObservation")==12 &&
                x.I("PanelArmies")==2 && x.I("ObserverFormations")==3;
            bool ok=expect switch{
                "exact"=>report.I("ExactRosterMatches")==1 && report.I("BracketOnly")==0 && rows is [var row] &&
                    Paired(row) && row.S("State")=="SeparateSquadronScope" && Count(row.P("ExactRoster"),12),
                "bracket"=>report.I("ExactRosterMatches")==0 && report.I("BracketOnly")==1 && rows is [var pair] &&
                    Paired(pair) && pair.S("State")=="ExactPlayerPageMissing" && !pair.P("ExactRoster").Known() &&
                    Count(pair.At("SameFrameBracket.Opening"),11) && Count(pair.At("SameFrameBracket.PreAction"),13),
                _=>report.I("ExactRosterMatches")==0 && report.I("BracketOnly")==0 &&
                    rows.All(x=>!x.P("ExactRoster").Known() && !x.P("SameFrameBracket").Known() &&
                        x.S("State")!="SeparateSquadronScope") &&
                    (test!="exact-conflict" || rows[0].S("State")=="ExactRosterUnverified")
            };
            verify(safe && ok,"EmpireSquadronScope."+test);
        }

        Case("bracket","bracket");
        Case("other-seat","bracket");
        Case("exact","exact");
        Case("opening-exact","exact");
        Case("same-hash","exact");
        Case("underlying-gap","exact");
        Case("exact-conflict",change:n=>n["exact"]!["Military"]!["OwnArmyCount"]=3);
        Case("swapped-classes",change:n=>n["pre"]=JsonNode.Parse(Page(13,true).GetRawText()));
        foreach(string name in new[]{"twice","relocated","foreign-title","page-two","foreign-header","number-prefix",
            "footer-only","wrong-time","wrong-observation","different-return","no-clock","no-signature","wrong-target",
            "different-seat","id-reuse","wrong-echo","altered","bad-digest","receiver-seat","receiver-round",
            "receiver-clock","receiver-wire","no-next","another-panel","another-frame","two-digests","opening-only",
            "wrong-stage","duplicate-seq","reused-clock","index-time","no-native","two-revisions","wrong-count",
            "duplicate-check","missing-file"})Case(name);
        void Native(string name,Action<JsonNode> change)=>Case(name,change:n=>change(n["reference"]!));
        Native("native-clock",n=>n["Utc"]=At(13));
        Native("native-scope",n=>n["Token"]="wrong");
        Native("native-world",n=>n["Game"]="other");
        Native("native-load",n=>n["Load"]="old");
        Native("native-turn",n=>n["Turn"]=12);
        Native("native-frame",n=>n["Frame"]=35);
        Native("native-dimensions",n=>n["Tiles"]=20);
        Native("native-seat",n=>n["Seats"]![0]!["Seat"]=1);
        Native("native-dead",n=>n["Seats"]![1]!["IsAlive"]=false);
        Native("simulation-seat",n=>n["Seats"]![1]!["Simulation"]!["Seat"]=0);
        Native("simulation-off-clock",n=>n["Seats"]![1]!["Simulation"]!["Frame"]=36);
        void Observer(string name,Action<JsonNode> change)=>Native(name,n=>change(n["Seats"]![1]!["OwnArmies"]!));
        Observer("empty",n=>n.AsArray().Clear());
        Observer("duplicate",n=>n[0]!["Id"]=ground);
        Observer("zero",n=>n[0]!["Id"]=0);
        Observer("no-members",n=>n[0]!["Members"]=new JsonArray());
        Observer("repeated-unit",n=>n[0]!["Members"]![0]!["Id"]=814301);
        Observer("ambiguous-id",n=>n[0]!["id"]=wing);
        Observer("native-owner",n=>n[0]!["OwnerEmpireIndex"]=0);
        Observer("native-location",n=>n[0]!["TileIndex"]=9);
        Observer("native-territory",n=>n[0]!["TerritoryIndex"]=3);
        Observer("other-members",n=>{n[2]!["Members"]![0]!["Id"]=814304;n[0]!["Members"]![0]!["Id"]=814303;});
        foreach(string side in new[]{"opening","pre"}){
            void PageChange(string name,Action<JsonNode> change)=>Case(side+"-"+name,change:n=>change(n[side]!));
            void ArmyChange(string name,Action<JsonNode> change)=>PageChange(name,n=>change(n["Military"]!));
            PageChange("load",n=>n["Meta"]!["LoadId"]="other");
            PageChange("owner",n=>n["Meta"]!["EmpireGuid"]=131);
            PageChange("seat",n=>n["Meta"]!["EmpireIndex"]=2);
            PageChange("frame",n=>n["Meta"]!["SandboxFrame"]=35);
            PageChange("time",n=>n["Meta"]!["CapturedAtUtc"]=At(12));
            PageChange("gap",n=>n["Meta"]!["SeatObservationSequence"]=side=="opening"?10:14);
            PageChange("section",n=>n["UnavailableSections"]!.AsArray().Add("Military"));
            PageChange("counter",n=>n["Economy"]!["CityCounts"]!["ArmyCount"]=3);
            PageChange("counter-seat",n=>n["Economy"]!["CityCounts"]!["ViewerEmpireIndex"]=2);
            PageChange("counter-frame",n=>n["Economy"]!["CityCounts"]!["SandboxFrame"]=37);
            ArmyChange("unverified",n=>n["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false);
            ArmyChange("truncated",n=>n["OwnArmiesTotalCount"]=3);
            ArmyChange("army-count",n=>n["OwnArmyCount"]=3);
            ArmyChange("unit-count",n=>n["OwnArmies"]![1]!["UnitsTotalCount"]=2);
            ArmyChange("duplicate-member",n=>n["OwnArmies"]![0]!["Units"]![1]!["UnitGuid"]=814301);
            ArmyChange("air-missing",n=>n.AsObject().Remove("OwnSquadrons"));
            ArmyChange("air-empty",n=>n["OwnSquadrons"]!.AsArray().Clear());
            ArmyChange("air-ambiguous",n=>n["OwnSquadrons"]![0]!["SquadronGuid"]=other);
            ArmyChange("air-count",n=>n["OwnSquadrons"]![0]!["UnitCount"]=2);
            ArmyChange("air-unverified",n=>n["OwnSquadrons"]![0]!["OwnRosterVerified"]=null);
            ArmyChange("air-owner",n=>n["OwnSquadrons"]![0]!["OwnerEmpireIndex"]=2);
            ArmyChange("air-tile",n=>n["OwnSquadrons"]![0]!["TileIndex"]=24);
            ArmyChange("air-column",n=>n["OwnSquadrons"]![0]!["Column"]=3);
            ArmyChange("air-member",n=>n["OwnSquadrons"]![0]!["Units"]![0]!["UnitGuid"]=814301);
        }
    }
}
