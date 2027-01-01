using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Use only synthetic documents. Seed the existing provider checks, then run
    // NativeReceipt, the move-denial branch, the real release window and the attempt report.
    static void BusyPathReadControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool ok,string name)=>check(ok,"path.read-busy."+name);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string move="move_army",code="PlayerPathUnavailable",key="demo-read";
        const string receipt="a1370000000000000000000000000407";
        const string args="""{"armyId":"3076","x":8,"y":3,"maxTurns":2}""";
        const string reason="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent.";
        const string canonical="ERROR [PlayerPathUnavailable] "+reason+
            " You selected maxTurns=2. No path verdict confirmed. Refresh view_panel(tab=\"military\")."+
            " If still listed, check range:3076:2 for visible candidates only. No automatic retry.";
        string Clock(int n)=>$"\n\n[T14 E1 turn response {n}/80] {81-n} response(s) left including this one.";
        var parameters=new{armyGuid="3076",tileIndex="38",maxTurns="2"};
        var order=D(new{Turn=14,EmpireIndex=1,Round=4,SubPhase=4,SubPhaseIndex=1,PhaseKind="Interactive",
            ActionId=key,ToolCallId=key,ReceiptId=receipt,ActionType=move,Parameters=parameters,Outcome="Rejected",TimestampUtc=At(81),
            OrderType="",OrderResponse=code,Succeeded=false,IsTimeout=false,Message=reason,
            PostOrderResponse=(string?)null,PostOrderResponseValue=(int?)null,PathResultStatus=(string?)null,
            ValidationStatus=(string?)null,ValidationFrame=(int?)null,ValidationReadings=(string?)null,
            FailureCode=(string?)null,EngineFailureFlags=(string?)null,VerificationMessage=(string?)null});
        var primary=edit(order,n=>{
            foreach(string k in new[]{"Turn","EmpireIndex","Round","SubPhase","SubPhaseIndex","PhaseKind",
                "ToolCallId","ReceiptId","Parameters","Outcome","TimestampUtc"})n.AsObject().Remove(k);
            n["OutcomeKind"]=0;
        });
        var report=D(new{Turn=14,EmpireIndex=1,Round=4,SubPhase=4,SubPhaseIndex=1,PhaseKind="Interactive",
            ToolCallId=key,ReceiptId=receipt,Request=new{ExpectedTurn=14,Commands=new[]{
                new{ActionId=key,ActionType=move,Parameters=parameters}}},
            Response=new{EmpireIndex=1,Turn=14,TotalCommands=1,SucceededCount=0,FailedCount=1,
                EmpireMarkedReady=false,Results=new[]{primary}}});
        var army=new{ArmyGuid=3076,OwnerEmpireIndex=1,TileIndex=23,Column=3,Row=2,TerritoryIndex=7,State="Idle",
            IsLocked=false,IsRetreating=false,IsAutoExplore=false,GoToDestinationTileIndex=(int?)null,
            GoToDestinationTurn=(int?)null,OwnCondition=new{HasGoToAction=false,OwnRosterVerified=true,IsLockedByBattle=false},
            UnitsTotalCount=2,Units=new[]{new{UnitGuid=61,MovementRatio=1},new{UnitGuid=64,MovementRatio=1}}};
        J View(int frame,int observation)=>D(new{
            Meta=new{EmpireIndex=1,Turn=14,GameId="g",LoadId="l",BridgeVersion="0.6.20",EmpireGuid=7,
                NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=7,WorldWrap=true,IsAlive=true,IsReady=false,
                SandboxFrame=frame,SeatObservationSequence=observation,ObservationSequence=100+observation,
                CapturedAtUtc=At(frame)},UnavailableSections=Array.Empty<string>(),
            Military=new{OwnArmies=new[]{army},OwnArmyCount=1,OwnArmiesTotalCount=1,VisibleForeignArmies=Array.Empty<object>()},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                new{TileIndex=23,Column=3,Row=2,VisibilityState="LiveVisible",VisibleArmyGuid=3076},
                new{TileIndex=38,Column=8,Row=3,VisibilityState="ExploredFogged",VisibleArmyGuid=0}}}});
        var before=View(75,33);var after=View(79,36);
        var side=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{
            new{ActionId=key,Armies=new[]{new{army.ArmyGuid,army.TileIndex,army.State,army.IsLocked,
                army.GoToDestinationTileIndex,army.GoToDestinationTurn,Members=new[]{61,64}}}}}};
        J Issue(string text)=>D(new{Turn=14,EmpireIndex=1,Round=4,ProviderCallSequence=12,ToolCallId=key,ToolName=move,
            TargetKey="3076",ReceiptId=receipt,ArgumentsJson=args,OrderRows=1,VerifiedActions=0,PendingVerification=false,TimestampUtc=At(82),
            IsEndTurnGate=false,Succeeded=false,ErrorCode=code,Observation=new{Turn=14,EmpireIndex=1,GameId="g",LoadId="l",
                InputFrame=75,ReturnedFrame=79,Input=side,Returned=side,ActionIds=new[]{key}},
            Delivery=new{Schema=1,MovePairVersion=1,BodyChars=text.Length,BodySha256=Digest(text),
                InputFrame=75,ReturnedFrame=79,InputObservation=33,ReturnedObservation=36,
                InputCapturedAtUtc=At(75),ReturnedCapturedAtUtc=At(79)}});
        var peer=D(new{Turn=14,EmpireIndex=1,Round=4,ProviderCallSequence=12,ToolCallId="sibling",
            ToolName=move,ArgumentsJson=args.Replace("3076","9001"),OrderRows=1,
            ReceiptId="eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",Succeeded=true,VerifiedActions=1});
        var sibling=D(new{Turn=14,EmpireIndex=1,Round=4,ActionType=move,ActionId="sibling",ToolCallId="sibling",
            ReceiptId="eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",OrderType="OrderGoTo",Outcome="Applied",
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1});

        const string selected="ERROR [PlayerPathUnavailable] "+MissingRoute+" You selected maxTurns=2.";
        const string guidance=" Check range:3076:2 for visible waypoints. The missing path status does not establish a blocker or travel time. "+
            "Only you can choose a new destination or search horizon. No automatic retry.";
        const string marked=selected+" Own army 3076 at (3,2) on input F75."+
            " Your input map marked (8,3) Detected, outside live sight."+guidance;
        var sensor=edit(before,n=>{
            var map=n["Map"]!;
            map["TotalWorldTiles"]=70;map["VisibleTileCount"]=1;map["DetectedTileCount"]=1;map["ExploredTileCount"]=2;
            map["ExploredHexTiles"]![1]!["VisibilityState"]="Detected";
        });
        var undelivered=edit(order,n=>n["Message"]=MissingRoute);
        var refusal=edit(report,n=>n["Response"]!["Results"]![0]!["Message"]=MissingRoute);

        bool Replay(string mode="normal",J? rowValue=null,J? rawValue=null,J? item=null,
            J? input=null,J? output=null,string text=canonical,bool detected=false)
        {
            J row=rowValue??(detected?undelivered:order),execution=rawValue??(detected?refusal:report),tool=item??Issue(text);
            J first=input??(detected?sensor:before),last=output??after;
            J Index(int n,string stage,J view)=>D(new{Turn=14,Seat=1,Seq=n,Stage=stage,RelativePath=stage,
                ToolName=move,ActionType=move,ActionId=key,SandboxFrame=view.P("Meta").I("SandboxFrame"),TimestampUtc=At(n==3?77:80),
                Sha256=Digest(view.GetRawText()).ToLowerInvariant()});
            var pre=Index(3,"pre_action",first);var post=Index(5,"post_reject",last);
            if(mode=="late-index")pre=edit(pre,x=>x["TimestampUtc"]=At(79));
            var middle=edit(pre,n=>{n["Seq"]=4;n["Seat"]=mode=="interleaved"?1:0;n["ActionId"]="other";});
            J[] index=mode=="duplicate-view"?[pre,pre,post]:[pre,middle,post];
            bool single=mode is "single" or "strip-clock" or "wrong-clock" or "fake-advisory";
            var panel=D(new{Turn=14,EmpireIndex=1,Round=4,ProviderCallSequence=12,ToolCallId="panel",
                ToolName="map_hex",ArgumentsJson="""{"x":2,"y":1}""",OrderRows=0,Succeeded=true,VerifiedActions=0});
            J[] batch=single?[tool]:mode=="final"?[peer,tool]:mode=="middle"?[panel,tool,peer]:[tool,peer];
            string[] digests=batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray();
            if(mode=="reordered")Array.Reverse(digests);
            J Call(int seq,int round)=>D(new{Turn=14,EmpireIndex=1,Round=round,SubPhaseIndex=1,SubPhase=1,
                PhaseKind="Interactive",CallIndexWithinTurn=round,CallSequence=seq,RequestedModel="fixture",ServedModel="fixture",
                TimestampUtc=At(seq==12?76:85),TotalElapsedMs=1200,
                WireMatches=true,StreamRequested=false,SseChunkCount=0,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
                FinishReason="tool_calls",PromptTokens=13,CompletionTokens=4,ReturnedToolDigests=digests});
            J from=Call(12,4),to=Call(15,mode=="wrong-round"?6:5);
            if(mode=="other-seat")to=edit(to,n=>n["EmpireIndex"]=0);
            if(mode=="wrong-turn")to=edit(to,n=>n["Turn"]=15);
            if(mode=="early-receiver")to=edit(to,n=>n["TotalElapsedMs"]=4000);
            if(mode=="late-provider")from=edit(from,n=>n["TimestampUtc"]=At(78));
            J[] calls=mode=="skipped"?[from,Call(13,5),to]:[from,to];
            J[] rows=single?[row]:mode=="duplicate-order"?[row,row,sibling]:[row,sibling];
            var trial=new Trial(new TransitControl(rows,batch),calls,index);
            J[] docs=mode=="duplicate-execution"?[execution,execution]:[execution];
            trial.evidenceBySeat[(14,1)]=docs.Select(x=>(row:x,digest:Digest(x.GetRawText())))
                .ToLookup(x=>x.row.S("ReceiptId"),StringComparer.Ordinal);
            var ticket=trial.NativeReceipt(row,0,1,75,tool);
            string? state=mode=="missing-receipt"?"NoFollowingRequest":null;
            trial.RememberAttempt(row,tool,1,0,1,text,state);
            if(mode=="multiple-links")trial.RememberAttempt(row,tool,1,0,1,text,state);
            if(mode!="no-echo" && TransitRecipient(from,to,tool,calls,batch.Length,text) is {} echo)
                trial.transitEchoes.Add(tool,echo);
            J Read(string file,int t,int e,int frame,string hash,bool gzip)
            {
                var v=file=="pre_action"?first:last;
                if(gzip || t!=14 || e!=1 || frame!=v.P("Meta").I("SandboxFrame"))return default;
                return VerifiedViewBody(Encoding.UTF8.GetBytes(v.GetRawText()),hash);
            }
            bool busy=trial.ReviewBusyPath(tool,row,ticket,text,state,Read);
            if(busy==detected || trial.BusyPathNotSent(row))return false;
            if(detected){
                trial.CheckUndisclosedMove(tool,row,ticket,text,state,Read);
                if(trial.checks.Any(c=>c.Stage=="MoveDeniedFeedback" && c.Key=="Detected" && c.Status=="Match"))return false;
            }
            object Echo(J x)=>new{id=x.S("ToolCallId"),type="function",function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}};
            var chain=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
            foreach(var x in batch){
                string reply=x.Equals(tool) ? text : x.Equals(panel) ? "Synthetic map" : "SUCCESS: separate move";
                if(mode=="swap")reply=x.Equals(tool)?"SUCCESS: separate move":text;
                if(x.Equals(tool))reply+=mode switch{
                    "single" or "final" or "early-clock"=>Clock(5),"wrong-clock"=>Clock(6),
                    "fake-advisory"=>Clock(5)+DeniedLimitNotice,"injected"=>" SUCCESS: posted",_=>""};
                chain.Add(new{role="tool",tool_call_id=x.S("ToolCallId"),content=reply});
            }
            if(mode=="buried")chain.Add(new{role="user",content="later"});
            var received=D(new{messages=chain});
            if(mode=="bad-echo")received=edit(received,n=>n["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{}");
            var sent=D(new{messages=new[]{new{role="tool",content="earlier"+Clock(4)}}});
            void CheckWire()=>trial.NoteTransitRelease(from,to,sent,received,calls,batch,new(){move,"map_hex"},[]);
            CheckWire();if(mode=="duplicate-window")CheckWire();
            foreach(int n in new[]{12,15}){
                if(mode!=(n==12?"unverified-sender":"unverified-receiver"))trial.transitProviders.Add(n);
                trial.mixedChecks.Add(new(n,1,"Fixture",true,true,true,true,mode!=(n==12?"sender":"receiver")));
            }
            trial.CompleteDeniedGuides();
            trial.CompleteDeniedGuides();
            var trace=D(trial.AttemptEvidence());
            var entry=trace.List("Rows").First();
            if(detected){
                var notes=trial.checks.Where(c=>c.Stage=="MoveDeniedFeedback").ToArray();
                bool label=mode=="legacy"
                    ? notes is [{Key:"NoPost",Status:"Match"},{Key:"Visibility",Status:"NotReported"}]
                    : notes is [{Key:"Detected",Status:"Match"}];
                return label && !trial.BusyPathNotSent(row) && trial.NoRouteStatus(row) && !IsPathStop(row) &&
                    !Dispatched(row) && trial.directTargets.Count==0 && trial.outcomes.Count==0 &&
                    !trial.routeReleases.ContainsKey(tool) && trace.I("Attempts")==rows.Length &&
                    trace.I("Posted")==rows.Length-1 && trace.I("Applied")==rows.Length-1 &&
                    entry.S("Lane")=="PathUndisclosed" && entry.S("Binding")=="Matched" &&
                    entry.S("Response")=="NoPostFields" && entry.S("Disposition")=="Rejected";
            }
            return trial.BusyPathNotSent(row) && trial.checks.Where(c=>c.Stage=="MoveDenied").ToArray() is
                   [{Key:"NoPost",Status:"Match"}] && !trial.checks.Any(c=>c.Stage=="MoveDeniedFeedback") &&
                   !trial.NoRouteStatus(row) && !IsPathStop(row) && !Dispatched(row) &&
                   trial.directTargets.Count==0 && trial.outcomes.Count==0 && !trial.routeReleases.ContainsKey(tool) &&
                   trace.I("Attempts")==rows.Length && trace.I("Posted")==rows.Length-1 && trace.I("Applied")==rows.Length-1 &&
                   entry.S("Lane")=="PathReadUnavailable" && entry.S("Binding")=="Matched" &&
                   entry.S("Response")=="NoPostFields" && entry.S("Disposition")=="Rejected";
        }

        foreach(string mode in new[]{"normal","single","middle","final"})C(Replay(mode),"positive-"+mode);
        C(Replay(input:edit(before,n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="LiveVisible")),
            "no-map-verdict");
        foreach(string mode in new[]{"duplicate-view","interleaved","reordered","wrong-round","wrong-turn",
            "other-seat","skipped","duplicate-order","duplicate-execution","missing-receipt","multiple-links",
            "no-echo","swap","early-clock","strip-clock","wrong-clock","fake-advisory","injected","buried",
            "bad-echo","duplicate-window","unverified-sender","unverified-receiver","sender","receiver",
            "late-index","early-receiver","late-provider"})
            C(!Replay(mode),"blocked-"+mode);

        int serial=0;
        foreach(string changed in new[]{canonical+" ",canonical[..^1],canonical+canonical,
            canonical.Replace("No order sent.","Order sent."),canonical.Replace("3076","9001"),
            canonical.Replace("maxTurns=2","maxTurns=4"),canonical.Replace("3076:2","3076:4"),
            canonical.Replace("No path verdict confirmed.","Path failed."),canonical.Replace(reason,MissingRoute),
            canonical.Replace("AiSnapshotBusy","DispatchUnavailable")})
            C(!Replay(text:changed),"resigned-body-"+ ++serial);
        foreach(var change in new Action<JsonNode>[]{
            x=>x["Message"]=MissingRoute,x=>x["Message"]=reason+"!",x=>x["OrderType"]="OrderGoTo",
            x=>x["PostOrderResponse"]="Invalid",x=>x["PostOrderResponseValue"]=2,x=>x["PathResultStatus"]="Fail",
            x=>x["FailureCode"]="Other",x=>x["Succeeded"]=true,x=>x["IsTimeout"]=true,
            x=>x["EngineFailureFlags"]=new JsonArray(),x=>x["ValidationReadings"]=new JsonArray(),
            x=>x["ValidationStatus"]="Rechecked",x=>x["ValidationFrame"]=75,
            x=>x["VerificationMessage"]="complete",x=>x["SubmittedTargetTile"]=38,
            x=>x["ObservedBattleMove"]=new JsonObject(),x=>x.AsObject().Remove("PostOrderResponse")})
        {
            C(!Replay(rowValue:edit(order,change)),"action-"+ ++serial);
            C(!Replay(rawValue:edit(report,x=>change(x["Response"]!["Results"]![0]!))),"execution-"+ ++serial);
        }
        C(!Replay(rawValue:edit(report,x=>x["Request"]!["Commands"]![0]!["Parameters"]!["tileIndex"]="39")),
            "other-request");
        C(!Replay(rawValue:edit(report,x=>x["Response"]!["FailedCount"]=0)),"response-count");
        foreach(var change in new Action<JsonNode>[]{
            x=>x["OrderRows"]=2,x=>x["ToolCallId"]="other",x=>x["TargetKey"]="9001",
            x=>x["VerifiedActions"]=1,x=>x["PendingVerification"]=true,x=>x["IsEndTurnGate"]=true,
            x=>x["Succeeded"]=true,x=>x["ErrorCode"]="Other",x=>x["ReceiptId"]="other",
            x=>x["ArgumentsJson"]=args.Replace("3076","9001"),x=>x["ArgumentsJson"]=args.Replace("8","7"),
            x=>x["ArgumentsJson"]=args.Replace("}",",\"x\":8}"),
            x=>x["ArgumentsJson"]=args.Replace("}",",\"acceptDirectTransition\":false}"),
            x=>x["ArgumentsJson"]=args.Replace("2}","\"2\"}"),x=>x["ArgumentsJson"]="{",
            x=>x["Observation"]!["ActionIds"]![0]="other",x=>x["Observation"]!["Input"]!["Selections"]![0]!["ActionId"]="other",
            x=>x["Observation"]!["Returned"]!["Selections"]![0]!["Armies"]![0]!["Members"]![0]=9,
            x=>x["Delivery"]!["BodyChars"]=1,x=>x["Delivery"]!["BodySha256"]=Digest("altered"),
            x=>x["Delivery"]!["MovePairVersion"]=0,x=>x["Delivery"]!["March"]=new JsonObject(),
            x=>x["Delivery"]!["MovementAlert"]=new JsonObject(),x=>x["Delivery"]!["ReturnedObservation"]=33,
            x=>x["Delivery"]!["ReturnedCapturedAtUtc"]=At(75)})
            C(!Replay(item:edit(Issue(canonical),change)),"tool-"+ ++serial);
        foreach(var change in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireIndex"]=2,x=>x["Meta"]!["Turn"]=15,x=>x["Meta"]!["BridgeVersion"]="0.6.19",
            x=>x["Meta"]!["LoadId"]="other",x=>x["Meta"]!["GameId"]="other",x=>x["Meta"]!["EmpireGuid"]=8,
            x=>x["Meta"]!["WorldWidth"]=11,x=>x["Meta"]!["IsAlive"]=false,x=>x["Meta"]!["IsReady"]=true,
            x=>x["Meta"]!.AsObject().Remove("ObservationSequence"),
            x=>x["Meta"]!["CapturedAtUtc"]=At(91),x=>x["Military"]!["OwnArmyCount"]=2,
            x=>x["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false,
            x=>x["Military"]!["OwnArmies"]![0]!["Units"]![0]!["UnitGuid"]=99,
            x=>x["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"]=0,
            x=>x["Military"]!["OwnArmies"]![0]!["TileIndex"]=38,
            x=>x["Military"]!["OwnArmies"]![0]!["Units"]![0]!["MovementRatio"]=0})
            C(!Replay(input:edit(before,change)) && !Replay(output:edit(after,change)),"clock-or-actor-"+ ++serial);
        C(!Replay(output:edit(after,x=>x["Meta"]!["ObservationSequence"]=133)),"global-clock");
        C(AttemptLane(false,true,false,false,false,false,false,true)=="ConflictingMarkers" &&
            AttemptLane(false,false,true,false,false,false,false,true)=="ConflictingMarkers" &&
            AttemptLane(false,false,false,true,false,false,false,true)=="ConflictingMarkers","exclusive");

        // The input has the label. The returned page is fogged and cannot supply it.
        void Label(bool ok,string name)=>check(ok,"path.detected."+name);
        bool Detect(string mode="normal",string text=marked,J? input=null,J? output=null,J? item=null,
            J? action=null,J? raw=null)=>Replay(mode,action,raw,item,input,output,text,detected:true);
        foreach(string mode in new[]{"normal","single","middle","final"})Label(Detect(mode),"positive-"+mode);
        Label(Detect("legacy",selected+guidance),"legacy-not-reported");
        Label(Detect(input:edit(sensor,n=>n["Map"]!["DetectedTileCount"]=2)),"overlap");
        Label(Detect(input:edit(sensor,n=>{
            var cell=n["Map"]!["ExploredHexTiles"]![1]!;
            cell["TerrainType"]="Synthetic";cell["NodeFlags"]="Hidden";cell["VisibleArmyGuid"]=999;
        })),"no-hidden-fields");
        Label(!Detect(input:before,output:edit(after,n=>n["Map"]=JsonNode.Parse(sensor.P("Map").GetRawText()))),
            "no-later-map");
        foreach(string mode in new[]{"duplicate-view","interleaved","reordered","wrong-round","wrong-turn",
            "other-seat","skipped","duplicate-order","duplicate-execution","missing-receipt","multiple-links",
            "no-echo","swap","early-clock","strip-clock","wrong-clock","fake-advisory","injected","buried",
            "bad-echo","duplicate-window","unverified-sender","unverified-receiver","sender","receiver",
            "late-index","early-receiver","late-provider"})
            Label(!Detect(mode),"blocked-"+mode);
        serial=0;
        foreach(string changed in new[]{marked+" ",marked[..^1],marked+marked,marked.Replace("F75","F79"),
            marked.Replace("(8,3)","(3,8)"),marked.Replace("3076","3077"),marked.Replace("maxTurns=2","maxTurns=3"),
            marked.Replace("outside live sight.","outside live sight. Terrain: Synthetic."),
            marked.Replace("Detected","LiveVisible"),marked.Replace("No order sent.","Order sent."),
            marked.Replace("Own army 3076 at (3,2) on input F75. ",""),marked.Replace("Detected","Blocked")})
            Label(!Detect(text:changed),"resigned-"+ ++serial);
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Meta"]!["EmpireIndex"]=0,n=>n["Meta"]!["LoadId"]="other",n=>n["Meta"]!["BridgeVersion"]="0.6.19",
            n=>n["Meta"]!["ObservationSequence"]=140,n=>n["Meta"]!["CapturedAtUtc"]=At(72),
            n=>n["Map"]!["HexTilesIncluded"]=false,n=>n["Map"]!["TotalWorldTiles"]=71,
            n=>n["Map"]!["VisibleTileCount"]=2,n=>n["Map"]!["ExploredTileCount"]=1,
            n=>n["Map"]!["DetectedTileCount"]=0,n=>n["Map"]!["DetectedTileCount"]=3,
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0,
            n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged",
            n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="LiveVisible",
            n=>n["Map"]!["ExploredHexTiles"]![1]!["Column"]=6,
            n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(n["Map"]!["ExploredHexTiles"]![1]!.DeepClone()),
            n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false})
            Label(!Detect(input:edit(sensor,change)),"input-"+ ++serial);
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Delivery"]!["BodySha256"]=Digest("changed"),n=>n["Delivery"]!["ReturnedObservation"]=33,
            n=>n["VerifiedActions"]=1,n=>n["PendingVerification"]=true,n=>n["ArgumentsJson"]=args.Replace("2}","3}"),
            n=>n["ArgumentsJson"]=args.Replace("}",",\"acceptDirectTransition\":false}"),
            n=>n["Observation"]!["Input"]!["Selections"]![0]!["ActionId"]="other",
            n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Armies"]![0]!["Members"]![0]=7})
            Label(!Detect(item:edit(Issue(marked),change)),"tool-"+ ++serial);
        foreach(var change in new Action<JsonNode>[]{
            n=>n["PostOrderResponse"]="Invalid",n=>n["OrderType"]="OrderGoTo",n=>n["PathResultStatus"]="Fail",
            n=>n["EngineFailureFlags"]=new JsonArray(),n=>n["ValidationStatus"]="Rechecked",n=>n["SubmittedTargetTile"]=38}){
            Label(!Detect(action:edit(undelivered,change)),"order-"+ ++serial);
            Label(!Detect(raw:edit(refusal,n=>change(n["Response"]!["Results"]![0]!))),"execution-"+ ++serial);
        }
    }
}
