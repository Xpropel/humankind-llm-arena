using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Exercise the two production comparisons against in-memory player messages.
    // The sender's already-verified provider result is a synthetic fixture.
    static void WakeRouteReadControls(Action<bool,string> check)
    {
        void Test(bool ok,string id)=>check(ok,"wake.read-route."+id);
        string Time(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string lead="Route withheld outside live sight. Your explored map shows TerrainType_RockyField at (3,0). "+
            "Travel time, path, costs and blockers are unknown. ";
        const string checkGo="Check an existing GoTo in view_panel(tab=\"military\"). ";
        const string move="move_army with armyId=40, x=3, y=0 and an explicit maxTurns. "+
            "The game must return a complete path to that cell. No order sent.";
        const string fog=lead+checkGo+"Read-only request with armyId=40, x=3, y=0 and an explicit maxTurns. "+
            "Whole-army moves are unavailable in this reply. No order sent.";
        const string panel="[Player view T31 E2 F22]\n[Panel page 1/1]\n"+
            "## Visible movement range · 2 turn(s) · armyId=40 at (0,0)\r\n"+
            "Native range status Success. The current turn counts as turn 1.\r\n"+
            "Army and battle controls F22. Range result F23. Different frames.\r\n"+
            "Search limited to live sight. Use map_route with the same maxTurns to check an endpoint.\r\n"+
            "Listed candidates 1.\r\n- y=0 · (1,0)";
        string hint="\n"+RouteRangeHint("40",2);

        (bool Bound,bool Match) Run(bool range,string body,string mode="normal",
            Action<JsonNode>? mutate=null,Action<JsonNode>? wire=null)
        {
            const int t=31,e=2,r=3;
            string name=range?"view_panel":"map_route";
            var args=range?Data(new{tab="military",targetId="range:40:2"}):Data(new{armyId="40",x=3,y=0,maxTurns=2});
            object? note=range?new{Viewer=e,Turn=t,InputFrame=22,SearchFrame=23,Width=4,Height=2,
                Army=40,Origin=0,Horizon=2,State="Success",Candidates=1,CandidateSha256=Digest("1"),
                Scope=Digest(Digest("g")+Digest("l"))}:null;
            J tool=Data(new{Turn=t,EmpireIndex=e,Round=r,ToolName=name,ToolCallId="p",ProviderCallSequence=11,
                TargetKey=range?"military":"40->(3,0)",ArgumentsJson=args.GetRawText(),OrderRows=0,VerifiedActions=0,
                Succeeded=true,ErrorCode="",PendingVerification=false,IsEndTurnGate=false,Observation=(object?)null,ReceiptId=(string?)null,
                Delivery=new{Schema=1,InputFrame=22,ReturnedFrame=22,InputObservation=7,ReturnedObservation=7,
                    InputCapturedAtUtc=Time(80),ReturnedCapturedAtUtc=Time(80),Range=note,
                    BodyChars=body.Length,BodySha256=Digest(body)}});
            if(mutate!=null)tool=FlagEdit(tool,mutate);
            J neighbor=Data(new{ToolName="map_hex",ToolCallId="b",ProviderCallSequence=11,Turn=t,EmpireIndex=e,
                Round=r,ArgumentsJson="{\"x\":0,\"y\":0}"});
            J[] batch=mode=="last"?[neighbor,tool]:[tool,neighbor];
            string[] names=mode=="strategic"?[name,"map_hex","army_upkeep"]:[name,"map_hex"];
            J sent=Data(new{tools=names.Select(n=>new{function=new{name=n}}).ToArray()});
            object Echo(J a)=>new{type="function",id=a.S("ToolCallId"),function=new{
                name=a.S("ToolName"),arguments=a.S("ArgumentsJson")}};
            var rows=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
            rows.AddRange(batch.Select((z,k)=>new{role="tool",tool_call_id=z.S("ToolCallId"),
                content=(z.Equals(tool)?body:"ok")+(k==1?"\n\n[T31 E2 reply response 4/12] 9 response(s) left including this one.":"")}));
            J next=Data(new{messages=rows});
            if(wire!=null)next=FlagEdit(next,wire);
            int p=mode=="interactive"?1:mode=="phase3"?3:2;
            J Call(int seq,int round)=>Data(new{CallSequence=seq,Turn=t,EmpireIndex=e,Round=round,SubPhaseIndex=p,
                PhaseKind=p>1?"WakeUp":"Interactive",SubPhase=p,CallIndexWithinTurn=(p-1)*80+round,
                RequestedModel="fixture",ServedModel="fixture",FinishReason="tool_calls",PromptTokens=10,CompletionTokens=5,
                StreamRequested=false,SseChunkCount=0,Succeeded=true,WireMatches=true,ParseSucceeded=true,HttpStatusCode=200,
                ReturnedToolDigests=batch.Select(z=>ToolDigest(z.S("ToolCallId"),z.S("ToolName"),z.S("ArgumentsJson"))).ToArray()});
            J source=Call(11,r),receiver=Call(13,r+1);
            if(mode=="wrong-phase")source=FlagEdit(source,n=>n["SubPhase"]=1);
            if(mode=="bad-stride")source=FlagEdit(source,n=>n["CallIndexWithinTurn"]=23);
            if(mode=="bad-batch")source=FlagEdit(source,n=>n["ReturnedToolDigests"]![1]=Digest("other"));
            if(mode=="sender-seat")source=FlagEdit(source,n=>n["EmpireIndex"]=0);
            if(mode=="receiver-seat")receiver=FlagEdit(receiver,n=>n["EmpireIndex"]=1);
            if(mode=="receiver-round")receiver=FlagEdit(receiver,n=>n["Round"]=5);
            if(mode=="receiver-phase")receiver=FlagEdit(receiver,n=>n["PhaseKind"]="Interactive");
            if(mode=="receiver-model")receiver=FlagEdit(receiver,n=>n["ServedModel"]="other");
            J intervening=FlagEdit(Call(12,r),n=>n["EmpireIndex"]=mode=="interrupted"?e:1);
            var cfg=Data(new{PlayerRoundsPerTurn=80,TacticalWakeUpRounds=12});
            if(mode=="limits")cfg=FlagEdit(cfg,n=>n["TacticalWakeUpRounds"]="12");
            var manifest=Data(new{GameId="g",LastLoadId="l",WorldWidth=4,WorldHeight=2,RedactedConfig=cfg});
            var tr=new Trial(new TransitControl([],batch),[source,intervening,receiver],manifest){referenceToken=tool.I("EmpireIndex")==e?"synthetic":null};
            if(mode!="no-source")tr.transitProviders.Add(11);
            tr.mixedChecks.Add(new(11,e,"Fixture",true,true,true,true,mode!="unverified"));
            tr.samples[(t,22)]=Data(new{Turn=t,Frame=22,Tiles=8,Game="g",Load=mode=="reload"?"other":"l",Utc=Time(mode=="late"?81:79),
                BeganUtc=Time(78),Seats=new[]{new{Seat=e,ExploredMask=new byte[]{15},
                    VisibleMask=new byte[]{mode=="live"?(byte)15:(byte)3},OwnArmies=new[]{new{Id=40,TileIndex=0}},
                    Terrain=new[]{new object[]{3,0,0,"TerrainType_RockyField"}}}}});
            var witness=tr.ReadWakeRoute(source,receiver,sent,next,batch,tool,body,cfg);
            tr.CompareRouteReads(tool,body,null,witness);
            string stage=range?"RangeToPlayer":"RouteInput",key=range?"FilteredNativeSet":"map_route.TerrainOnly";
            return (witness!=null,tr.checks.Count(a=>a.Stage==stage && a.Key==key && a.Status=="Match")==1);
        }
        foreach(bool range in new[]{false,true}){
            string reply=range?panel:fog;
            foreach(string variant in new[]{"normal","last","phase3"})
                Test(Run(range,reply,variant)==(true,true),range+"-"+variant);
            foreach(string variant in new[]{"interactive","wrong-phase","sender-seat","receiver-seat","receiver-round",
                "receiver-phase","receiver-model","bad-stride","bad-batch","interrupted","strategic","limits","no-source","unverified"})
                Test(Run(range,reply,variant)==(false,false),range+"-"+variant);
            int i=0;
            foreach(var mutation in new Action<JsonNode>[]{
                n=>n["ProviderCallSequence"]=12,n=>n["EmpireIndex"]=0,n=>n["VerifiedActions"]=1,n=>n["OrderRows"]=1,
                n=>n["ReceiptId"]="order",n=>n["Observation"]=new JsonObject(),n=>n["PendingVerification"]=true,
                n=>n["PhaseKind"]="Interactive",n=>n["SubPhaseIndex"]=1,
                n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=Time(81),n=>n["Delivery"]!["ReturnedObservation"]=8,
                n=>n["Delivery"]!["BodySha256"]=Digest("other")})
                Test(Run(range,reply,mutate:mutation)==(false,false),range+"-input-"+(++i));
            foreach(var mutation in new Action<JsonNode>[]{
                n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}",
                n=>n["messages"]![1]!["content"]="wrong",n=>n["messages"]![1]!["content"]=reply+"\nextra",
                n=>n["messages"]![2]!["tool_call_id"]="p",n=>n["messages"]!.AsArray().Add(new JsonObject())})
                Test(Run(range,reply,wire:mutation)==(false,false),range+"-wire-"+(++i));
        }
        Test(Run(false,lead+"For the whole army use "+move,"interactive")== (false,true),"legacy");
        Test(Run(false,lead+checkGo+"For a new whole-army order use "+move,"interactive")== (false,true),"clarified");
        Test(Run(false,fog+hint)==(true,true),"range-hint");
        Test(!Run(false,fog,"live").Match && !Run(false,fog,"late").Match,"no-wrong-native");
        Test(!Run(false,fog,"reload").Match && !Run(false,fog,mutate:z=>z["TargetKey"]="40->(2,0)").Match,"no-reload-or-other-goal");
        int k=0;
        foreach(string bad in new[]{fog+hint+hint,fog+hint.Replace("40:2","41:2"),fog+"\nPlayer path status Success.",
            fog.Replace("No order sent.","Confirmed."),fog.Replace("40","41"),fog.Replace("at (3,0)","at (2,0)")})
            Test(!Run(false,bad).Match,"terrain-"+(++k));
        Test(Run(true,panel.Replace("Different frames.","Check current controls before joining."),"interactive")== (false,true),"old-clock");
        Test(Run(true,panel.Replace("F23. Different frames.","F22."),"interactive",
            n=>n["Delivery"]!["Range"]!["SearchFrame"]=22)==(false,true),"same-clock");
        Test(Run(true,panel.Replace("Player view","Panel input"))==(true,true),"no-active-battle");
        Test(!Run(true,panel,mutate:z=>z["TargetKey"]="empire").Match,"panel-key");
        foreach(string bad in new[]{panel.Replace("F23.","F24."),panel.Replace("F22. Range","F21. Range"),
            panel.Replace("Different frames.","Different frames!"),panel.Replace("T31 E2","T31 E1"),
            panel.Replace("armyId=40","armyId=41"),panel.Replace("(1,0)","(2,0)")})
            Test(!Run(true,bad).Match,"range-"+(++k));
        foreach(var bad in new Action<JsonNode>[]{n=>n["Viewer"]=1,n=>n["Turn"]=32,n=>n["Scope"]=Digest("else"),
            n=>n["InputFrame"]=21,n=>n["SearchFrame"]=22,n=>n["Army"]=41,n=>n["CandidateSha256"]=Digest("2")})
            Test(!Run(true,panel,mutate:n=>bad(n["Delivery"]!["Range"]!)).Match,"note-"+(++k));
    }
}
