using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The provider checks and two independent action outcomes are fixture inputs.
    // Recompute every view, simulation, response and request digest after mutation.
    static void AdjacentFaithControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string Utc(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string heading="### Testville (`cityId=300`, Status=`City`, CAPITAL, MainTerr=#2, Attached=[2,3])";
        const string page="[Panel input T7 E0 F34]\n[Panel page 1/1]\n## Settlements & Full Build Catalogs (1) [Filter=projects]\r\n"+
            heading+"\r\n- **Yields**: EngineNetFoodGrowth=`9/t` | Faith=`+10/t` (city total), FaithNetFromDistricts=`+6/t` (city field), "+
            "shown district rows (2) sum=`+10/t` [City field differs from the shown rows. Keep the city total separate.]"+
            ", StateReligionFollowers=`12` | Inf=`+3.5/t`\r\nDO_NOT_PRINT";
        J View(bool last){
            int value=last?10:6;
            var tiles=new[]{new{DistrictGuid=30,Column=1,Row=1,TileIndex=11,DefinitionName="A",Yields=new{Faith=7}},
                new{DistrictGuid=31,Column=2,Row=1,TileIndex=12,DefinitionName="B",Yields=new{Faith=3}}};
            return D(new{Meta=new{IsAlive=true,Turn=7,GameId="g",LoadId="l",EmpireGuid=34,EmpireIndex=0,WorldWidth=10,WorldHeight=8,
                BridgeVersion="0.6.20",SandboxFrame=34,SeatObservationSequence=last?43:41,CapturedAtUtc=Utc(last?10:4)},
                UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000},
                Settlements=new[]{new{SettlementGuid=300,Column=1,Row=1,TileIndex=11,Status="City",Name="Testville",
                    IsCapital=true,MainTerritoryIndex=2,AttachedTerritoryIndices=new[]{2,3},Yields=new{Faith=value},
                    LiveMeasures=new{ExactYields=new{Faith=value},SumOfFaithInSettlementExact=10,SumOfFaithInSettlement=10},
                    Districts=tiles}}});
        }
        J Snapshot(bool last){
            var data=new{Total=10000,DistrictSum=10000,Rows=new[]{new[]{1,1,7000},new[]{2,1,3000}}};
            var own=new{Seat=0,IsAlive=true,OwnSites=new[]{new{Id=300,Column=1,Row=1,TileIndex=11,Status="City",
                Measures=new{Faith=last?10000:6000}}},Simulation=new{Seat=0,Frame=35,EconomicReadback=1,CityFaithReadback=1,
                Settlements=new[]{new{Id=300,Status="City",Column=1,Row=1,Belief=data}}}};
            return D(new{DetailSchema=3,EconomicReadback=1,CityFaithReadback=1,One=1000,Token="proof",Process=3,
                Game="g",Load="l",Turn=7,Frame=34,Revision=last?1:0,BeganUtc=Utc(last?7:2),Utc=Utc(last?8:3),
                Tiles=80,Seats=new[]{own}});
        }
        const string city="city_buyout",query="view_panel",research="research_queue";
        string Key(int i)=>i==0?"purchase":i==1?"panel":"research";
        string Name(int i)=>i==0?city:i==1?query:research;
        string Receipt(int i)=>i==0?new string('a',32):new string('b',32);
        string Kind(int i)=>i==0?"buyout_construction":"move_technology";
        int Round(int i)=>i==2?2:1;
        J Order(int i)=>D(new{Turn=7,EmpireIndex=0,Round=Round(i),SubPhaseIndex=1,ActionId=Key(i)+(i==0?"":"_0"),
            ToolCallId=Key(i),ActionType=Kind(i),ReceiptId=Receipt(i),Succeeded=true,Outcome="Applied",IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        J Tool(int i,string body,string selector){
            var d=D(new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=i==0?31:34,
                ReturnedFrame=i==2?37:34,InputObservation=i==0?40:i==1?42:43,ReturnedObservation=i==0?41:i==1?42:44,
                InputCapturedAtUtc=Utc(i==0?1:i==1?5:10),ReturnedCapturedAtUtc=Utc(i==0?4:i==1?5:11)});
            return D(new{EmpireIndex=0,Turn=7,Round=Round(i),ProviderCallSequence=i==2?20:17,ToolCallId=Key(i),
                ReceiptId=i==1?null:Receipt(i),ToolName=Name(i),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                VerifiedActions=i==1?0:1,OrderRows=i==1?0:1,Delivery=d,TimestampUtc=Utc(i==0?4:i==1?6:11),
                ArgumentsJson=i==1?D(new{tab="cities",targetId=selector}).GetRawText():"{}"});
        }

        void Case(string label,bool pass=false,string text=page,string selector="300:projects",Action<JsonNode>? alter=null){
            var seed=D(new{before=View(false),after=View(true),sample=Snapshot(false),next=Snapshot(true),
                rows=new[]{Tool(0,"purchase",selector),Tool(1,text,selector),Tool(2,"queued",selector)}});
            var state=alter==null?seed:edit(seed,alter);
            var rows=state.List("rows").ToArray();var cmd=new[]{Order(0),Order(2)};
            J Envelope(bool received){
                var list=new List<object>{new{role="system",content="test"},new{role="user",content="input"}};
                if(received){
                    list.Add(new{role="assistant",content=(string?)null,tool_calls=rows.Take(2).Select((x,i)=>
                        new{index=i,type="function",id=Key(i),function=new{name=Name(i),arguments=x.S("ArgumentsJson")}}).ToArray()});
                    list.Add(new{role="tool",tool_call_id=Key(0),content="purchase"});
                    list.Add(new{role="tool",tool_call_id=Key(1),content=text+(label=="outside"?"\nmore":"")});
                }
                return D(new{model=RelayModel,stream=false,messages=list,
                    tools=new[]{city,query,research}.Select(x=>new{type="function",function=new{name=x}}).ToArray()});
            }
            var docs=new[]{Envelope(false),Envelope(true)};
            J Call(int k){
                int n=k==0?17:20;string json=docs[k].GetRawText();
                return D(new{Turn=7,EmpireIndex=0,Round=k+1,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",Attempts=1,
                    CallSequence=n,CallIndexWithinTurn=k+1,TimestampUtc=Utc(k==0?1:9),Succeeded=true,ParseSucceeded=true,
                    WireMatches=true,StreamRequested=false,HttpStatusCode=200,SseChunkCount=0,ServedModel=RelayModel,
                    RequestedModel=RelayModel,FinishReason="tool_calls",PromptTokens=1,CompletionTokens=1,
                    CompactionApplied=false,RequestSha256=Digest(json),BudgetCheck=new{Enforced=true,
                        CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(json)},ReturnedToolDigests=rows
                        .Where(y=>y.I("ProviderCallSequence")==n).Select(y=>ToolDigest(y.S("ToolCallId"),y.S("ToolName"),y.S("ArgumentsJson"))).ToArray()});
            }
            var calls=new[]{Call(0),Call(1)};
            if(label=="intervening")calls=calls.Append(D(new{CallSequence=18,EmpireIndex=0,Succeeded=false})).ToArray();
            var left=state.P("before");var right=state.P("after");
            J Index(int i)=>D(new{Seq=i==0?21:label=="sequence"?23:22,Turn=7,Seat=0,SandboxFrame=34,ToolName=Name(i),
                Stage=i==0?"post_settle":"pre_action",ActionId=cmd[i/2].S("ActionId"),ActionType=Kind(i),
                RelativePath=i==0?"left":"right",Sha256=Digest((i==0?left:right).GetRawText())});
            var indexes=new[]{Index(0),Index(2)};
            var tr=new Trial(new TransitControl(cmd,rows),calls,indexes);
            for(int k=0;k<2;k++){
                int n=k==0?17:20;string hash=indexes[k].S("Sha256");
                var frame=state.P(k==0?"sample":"next");var sim=frame.List("Seats").Single().P("Simulation");
                if(!tr.RegisterSample(frame))throw new InvalidOperationException("Bad synthetic revision");
                tr.directByView[hash]=new(7,0,34,10,8,1000,sim,Digest(sim.GetRawText()),frame);
                tr.mixedChecks.Add(new(n,0,"RemoteHttp",true,true,true,true,k!=1 || label!="provider"));
                tr.transitProviders.Add(n);tr.NoteWireSize(calls[k],docs[k]);
                var at=new Observation(7,0,34,"AsOf",true,0,0,0,0);
                var outcome=new Outcome(7,0,k+1,n,0,Kind(k*2),Name(k*2),k==0?34:37,"Match","Match","Match",
                    "FullBody",true,1,1,0,k==0?31:34,k==0?at with{Frame=31}:at,k==0?at:at with{Frame=37});
                var native=Digest(sim.GetRawText());string aux=Digest("unused");
                tr.directTargets.Add((outcome,new TargetAssessment(label=="unbound"?"Unavailable":"Match",
                    k==0?"NativePaymentAndQueueWithCompletionReceipt":"ExactResearchPosition",
                    k==0?aux:hash,k==0?hash:aux,k==0?aux:native,k==0?native:aux)));
                tr.byAction[(7,0,cmd[k].S("ActionId"))]=[outcome];
            }
            var report=D(tr.AdjacentFaithPanels(x=>docs[x.I("CallSequence")==17?0:1],
                (path,_,_,_,_,_)=>path=="left"?left:right));
            var hits=report.List("Rows").ToArray();
            bool good=pass?hits is [var row] && row.I("PanelObservation")==42 && row.I("RevisionAtPanel")==0 &&
                row.At("EarlierView.Observation").D()==41 && row.At("LaterView.Observation").D()==43 &&
                row.At("Displayed.Field").D()==6 && row.At("Displayed.Total").D()==10 && row.At("Displayed.Districts").D()==10 &&
                row.At("LaterView.Meters.Field").D()==10 && !row.B("CausalAttribution") && !row.B("PanelViewIdentityProven"):hits.Length==0;
            verify(good && report.I("ScoreCredit")==0 && tr.checks.Count==0 && !report.GetRawText().Contains("DO_NOT_PRINT"),
                "adjacent-faith."+label);
        }

        Case("exact",true);
        Case("outside");
        Case("sequence");
        Case("provider");
        Case("intervening");
        Case("unbound");
        Case("selector",selector:"301:projects");
        Case("header",text:page.Replace("cityId=300","cityId=301"));
        Case("capital",text:page.Replace(", CAPITAL",""));
        Case("frame",text:page.Replace("F34","F35"));
        Case("multipage",text:page.Replace("1/1","1/2"));
        Case("wrong-filter",text:page.Replace("Filter=projects","Filter=overview"));
        Case("copy",text:page+"\n"+heading);
        const string catalog="#### Selectable Build Catalog for Testville (`cityId=300`, Industry=`+391.3/t`, Stability=`100%->98.25%` [Settled])";
        const string detail=page+"\r\n"+catalog;
        Case("catalog",true,detail);
        Case("catalog-quoted",true,detail.Replace("Testville","\"Test City\""),alter:n=>{
            n["before"]!["Settlements"]![0]!["Name"]="Test City";
            n["after"]!["Settlements"]![0]!["Name"]="Test City";
        });
        Case("catalog-wrong-id",text:page+"\n"+catalog.Replace("300","301"));
        Case("catalog-wrong-name",text:page+"\n"+catalog.Replace("Testville","Elsewhere"));
        Case("catalog-wrong-case",text:page+"\n"+catalog.Replace("Testville","TestVille"));
        Case("catalog-duplicate",text:detail+"\n"+catalog);
        Case("catalog-unanchored",text:page+"\n> "+catalog);
        Case("catalog-shadow",text:detail+"\n(`cityId=300`)");
        Case("catalog-incomplete",text:detail[..^2]);
        Case("catalog-extra",text:detail+" ##");
        Case("catalog-misplaced",text:page.Replace(heading,heading+"\n"+catalog));
        Case("catalog-foreign-title",text:detail.Replace(heading,heading.Replace("300","301")));
        Case("catalog-counterfeit",text:page+"\n"+catalog.Replace("Selectable Build Catalog","Other"));
        Case("catalog-second-yields",text:detail+"\n- **Yields**: another");
        Case("projected",text:page.Replace("+6/t","+10/t"));
        Case("wrong-count",text:page.Replace("rows (2)","rows (3)"));
        Case("warning",text:page.Replace("Keep the city total separate.","Use the field only."));
        Case("extra",text:page+"\nFaith=`+7/t`");
        Case("claim",text:page.Replace(" (city total)"," (city total) paid"));
        Case("utc",alter:n=>n["rows"]![1]!["Delivery"]!["InputCapturedAtUtc"]=Utc(4));
        Case("reuse",alter:n=>n["rows"]![1]!["Delivery"]!["InputObservation"]=41);
        Case("unknown",alter:n=>n["rows"]![1]!["Delivery"]!["PanelAlert"]=true);
        Case("wrong-load",alter:n=>n["after"]!["Meta"]!["LoadId"]="other");
        Case("new-revision-overlap",alter:n=>n["next"]!["BeganUtc"]=Utc(5));
        Case("past-before-player",alter:n=>n["sample"]!["Utc"]=Utc(5));
        Case("unseen-seat",alter:n=>n["next"]!["Seats"]![0]!["IsAlive"]=false);
        Case("new-district",alter:n=>n["after"]!["Settlements"]![0]!["Districts"]![0]!["DistrictGuid"]=900);
        Case("new-definition",alter:n=>n["after"]!["Settlements"]![0]!["Districts"]![0]!["DefinitionName"]="C");
        Case("duplicate-tiles",alter:n=>n["after"]!["Settlements"]![0]!["Districts"]![1]!["TileIndex"]=11);
        Case("different-source",alter:n=>n["next"]!["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Belief"]!["Total"]=9000);
        Case("later-total",alter:n=>n["after"]!["Settlements"]![0]!["LiveMeasures"]!["SumOfFaithInSettlementExact"]=9);
    }
}
