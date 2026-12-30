using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record PingTest;
    Trial(PingTest _){path=output=game=load=id="";m=default;calls=tools=orders=views=[];live=preparation=false;}
    static J PingJ(object v)=>JsonSerializer.SerializeToElement(v);
    static J PingEdit(J old,Action<JsonNode> change){
        var node=JsonNode.Parse(old.GetRawText())!;
        change(node);return Parse(node.ToJsonString());
    }
    sealed record PCase(ActionWitness A,J Tool);
    static string FakeMark(char c)=>string.Concat("ping:",new string(c,32));
    static PCase SyntheticPing(bool extra=false){
        const int s=3,t=149,round=6;
        const string id="action",kind="acknowledge_map_ping",order="OrderAcknowledgePing";
        string token=FakeMark('a');
        J Mark(char c,int peer,int tile,string label)=>PingJ(new{Reference=FakeMark(c),Content=label,SourceEmpireIndex=peer,TileIndex=tile});
        J View(bool post){
            int f=post?478:475;
            var m=new{GameId="game",LoadId="load",Turn=t,SandboxFrame=f,SeatObservationSequence=post?39:37,ObservationSequence=post?653:648,
                WorldWidth=4,WorldHeight=3,NumberOfMajorEmpires=4,BridgeVersion="0.6.20",EmpireIndex=s,EmpireGuid=123,IsAlive=true,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f)};
            var rows=new List<J>();
            if(!post)rows.Add(Mark('a',1,6,"Here"));
            if(extra){
                rows.Add(Mark('b',s,5,"Here"));rows.Add(Mark('c',1,6,"There"));rows.Add(Mark('d',2,8,"Here"));
                if(post)rows.Reverse();
            }
            var map=new{MapPings=new{m.GameId,m.LoadId,m.Turn,Frame=f,ViewerEmpireIndex=s,
                Contents=new[]{"Here","There"},TargetFilters=new[]{"Friends"},Items=rows},HexTilesIncluded=true,
                ExploredHexTiles=new[]{6,5,8}.Select(tile=>new{TileIndex=tile,Column=tile%4,Row=tile/4,VisibilityState=post?"ExploredFogged":"LiveVisible"})};
            var view=JsonSerializer.SerializeToNode(new{Meta=m,Map=map,UnavailableSections=Array.Empty<string>(),
                Diplomacy=new{MajorRelations=new[]{1,2}.Select(x=>new{OtherEmpireIndex=x})}})!;
            view["Meta"]!["KnownFameStandings"]=JsonSerializer.SerializeToNode(new[]{1,2,3}.Select(x=>new{EmpireIndex=x}));
            return Parse(view.ToJsonString());
        }
        var left=View(false);var right=View(true);
        var args=PingJ(new{op="acknowledge",reference=token});
        var ticket=PingJ(new{ActionId=id,ActionType=kind,OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,OutcomeKind=1,ObservedPingAcknowledgement=token,EngineFailureFlags=Array.Empty<int>(),FailureCode=""});
        var action=new ActionWitness(t,s,1,round,478,kind,order,PingJ(new{reference=token}),args,left,right,PingAckLine,null){Primary=ticket};
        var side=new{UnavailableSections=Array.Empty<int>(),Selections=new object?[]{null}};
        var tool=PingJ(new{ToolName="map_ping",ToolCallId=id,ReceiptId="receipt",ProviderCallSequence=44,EmpireIndex=s,Turn=t,Round=round,
            VerifiedActions=1,OrderRows=1,Succeeded=true,PendingVerification=false,ArgumentsJson=args.GetRawText(),
            Observation=new{Turn=t,EmpireIndex=s,GameId="game",LoadId="load",ActionIds=new[]{id},Input=side,Returned=side,InputFrame=475,ReturnedFrame=478},
            Delivery=new{Schema=1,InputFrame=475,ReturnedFrame=478,InputObservation=37,ReturnedObservation=39,
                InputCapturedAtUtc=left.At("Meta.CapturedAtUtc"),ReturnedCapturedAtUtc=right.At("Meta.CapturedAtUtc"),
                BodyChars=PingAckLine.Length,BodySha256=Digest(PingAckLine)}});
        return new(action,tool);
    }
    private static void PingMapControls(Action<bool,string> check)
    {
        void Confirm(bool good,string key)=>check(good,"Marker."+key);
        void RunPingCase(PCase pair,string key,string effect="Match",string? reply="Match"){
            var w=pair.A;
            var tr=new Trial(new PingTest());
            tr.CheckPingAcknowledgement(w,pair.Tool);
            Confirm(tr.checks.Single(x=>x.Stage=="GameEffect").Status==effect &&
                tr.checks.SingleOrDefault(x=>x.Stage=="FeedbackFacts")?.Status==reply &&
                tr.checks.Count==(reply==null?1:2) && tr.checks.All(c=>new[]{c.Key,c.Expected,c.Seen}.All(
                    value=>!value.Contains("ping:",StringComparison.OrdinalIgnoreCase))),key);
        }
        void NoPingDirect(PCase p,string key){
            var w=p.A;
            var tr=new Trial(new PingTest());
            tr.CheckPingAcknowledgement(w,p.Tool);
            J rowA=PingJ(new{Sha256="snap1",SandboxFrame=475});J rowB=PingJ(new{Sha256="snap2",SandboxFrame=478});
            foreach(var k in new[]{"ExecutionPair","OrderReceipt","OrderReceipt","ActionFrames"})
                tr.CheckValue(k,149,3,6,478,w.Kind,"bound","bound");
            var rows=tr.checks.ToArray();
            Confirm(tr.DirectResult(w,rowA,rowB,rows).State=="Unavailable",key+"-no-sample");
            foreach(var r in new[]{rowA,rowB}){
                var m=r.I("SandboxFrame")==475?w.Before.P("Meta"):w.After.P("Meta");
                var current=PingJ(new{Frame=r.I("SandboxFrame")+1,Seat=3,MapPings=new{Items=Array.Empty<int>()}});
                tr.RegisterDirect(PingJ(new{DetailSchema=3,Tiles=m.I("WorldWidth")*m.I("WorldHeight")}),current,m,r.S("Sha256"),149,3,r.I("SandboxFrame"),1000,"AsOf");
            }
            Confirm(tr.DirectResult(w,rowA,rowB,rows) is {State:"OutsideScope",Evidence:"NoDirectRule"},key+"-no-native-ping-proof");
        }
        var s=SyntheticPing();var z=SyntheticPing(true);var a=s.A;var t=s.Tool;var b=z.A;
        RunPingCase(s,"one-incoming");RunPingCase(z,"many-reordered");NoPingDirect(s,"synthetic");
        void Bad(string key,ActionWitness? w=null,J? tool=null)=>RunPingCase(new(w??a,tool??t),key,"Unverified",null);
        void Pre(string key,Action<JsonNode> action)=>Bad(key,a with{Before=PingEdit(a.Before,action)});
        void Post(string key,Action<JsonNode> action)=>Bad(key,a with{After=PingEdit(a.After,action)});
        void Ticket(string key,Action<JsonNode> action)=>Bad(key,a with{Primary=PingEdit(a.Primary,action)});
        void Tool(string key,Action<JsonNode> action)=>Bad(key,null,PingEdit(t,action));
        void Multi(string key,Action<JsonNode> action)=>Bad(key,b with{After=PingEdit(b.After,action)});
        JsonArray Pins(JsonNode view)=>view["Map"]!["MapPings"]!["Items"]!.AsArray();
        JsonNode Board(JsonNode v)=>v["Map"]!["MapPings"]!;
        JsonNode Tile(JsonNode v)=>v["Map"]!["ExploredHexTiles"]![0]!;
        Pre("no-board",v=>v["Map"]!.AsObject().Remove("MapPings"));
        Post("no-after-board",v=>v["Map"]!["MapPings"]=null);
        Pre("no-items",v=>Board(v).AsObject().Remove("Items"));Post("null-items",v=>Board(v)["Items"]=null);
        Pre("no-old-pin",v=>Pins(v).Clear());
        Pre("own-sent",v=>Pins(v)[0]!["SourceEmpireIndex"]=3);
        Pre("source-unknown",v=>Pins(v)[0]!["SourceEmpireIndex"]=0);
        Pre("source-range",v=>Pins(v)[0]!["SourceEmpireIndex"]=4);
        Pre("source-null",v=>Pins(v)[0]!["SourceEmpireIndex"]=null);
        Pre("wrong-token",v=>Pins(v)[0]!["Reference"]=FakeMark('b'));
        Pre("bad-content",v=>Pins(v)[0]!["Content"]="Mystery");
        Pre("missing-source",v=>Pins(v)[0]!.AsObject().Remove("SourceEmpireIndex"));
        Pre("unknown-row-field",v=>Pins(v)[0]!["extra"]=1);
        Pre("repeat-pin",v=>Pins(v).Add(Pins(v)[0]!.DeepClone()));
        Pre("repeat-source-content",v=>{var p=Pins(v)[0]!.DeepClone();p["Reference"]=FakeMark('b');Pins(v).Add(p);});
        Pre("repeat-token-new-row",v=>{var p=Pins(v)[0]!.DeepClone();p["SourceEmpireIndex"]=2;Pins(v).Add(p);});
        Post("still-there",v=>Pins(v).Add(JsonNode.Parse(a.Before.At("Map.MapPings.Items").EnumerateArray().Single().GetRawText())));
        Post("replacement",v=>{var p=JsonNode.Parse(a.Before.At("Map.MapPings.Items").EnumerateArray().Single().GetRawText())!;p["Reference"]=FakeMark('b');Pins(v).Add(p);});
        Multi("second-loss",v=>Pins(v).RemoveAt(0));Multi("lost-own",v=>Pins(v).RemoveAt(2));
        Multi("same-key-different-ref",v=>Pins(v)[0]!["Reference"]=FakeMark('e'));
        Multi("same-ref-different-tile",v=>Pins(v)[0]!["TileIndex"]=6);
        Multi("extra-row",v=>{var p=Pins(v)[0]!.DeepClone();p["Reference"]=FakeMark('e');p["Content"]="There";Pins(v).Add(p);});
        Multi("same-ref-different-source",v=>Pins(v)[1]!["SourceEmpireIndex"]=2);
        Multi("same-ref-different-content",v=>Pins(v)[1]!["Content"]="Here");
        Pre("known-repeat",v=>v["Meta"]!["KnownFameStandings"]!.AsArray().Add(v["Meta"]!["KnownFameStandings"]![0]!.DeepClone()));
        Post("forgotten",v=>v["Meta"]!["KnownFameStandings"]!.AsArray().RemoveAt(0));
        Post("missing-relation",v=>v["Diplomacy"]!["MajorRelations"]!.AsArray().RemoveAt(0));
        Post("ambiguous-relation",v=>v["Diplomacy"]!["MajorRelations"]!.AsArray().Add(v["Diplomacy"]!["MajorRelations"]![0]!.DeepClone()));
        Pre("out-of-map",v=>Pins(v)[0]!["TileIndex"]=12);Post("fog",v=>Tile(v)["VisibilityState"]="Unknown");
        Post("missing-tile",v=>v["Map"]!["ExploredHexTiles"]!.AsArray().RemoveAt(0));
        Post("duplicate-tile",v=>v["Map"]!["ExploredHexTiles"]!.AsArray().Add(Tile(v).DeepClone()));
        Post("bad-coords",v=>Tile(v)["Column"]=0);
        Pre("no-cells",v=>v["Map"]!["HexTilesIncluded"]=false);
        Post("filters-change",v=>Board(v)["TargetFilters"]![0]="Other");
        Pre("label-repeat",v=>Board(v)["Contents"]!.AsArray().Add("Here"));
        Post("lost-sections",v=>v["UnavailableSections"]!.AsArray().Add("Map"));
        Pre("dead",v=>v["Meta"]!["IsAlive"]=false);
        Pre("bridge",v=>v["Meta"]!["BridgeVersion"]="0.6.18");
        Post("version-swap",v=>v["Meta"]!["BridgeVersion"]="0.6.21");
        Post("stale-obs",v=>v["Meta"]!["SeatObservationSequence"]=37);
        Post("stale-all",v=>v["Meta"]!["ObservationSequence"]=648);
        Post("stale-time",v=>v["Meta"]!["CapturedAtUtc"]=a.Before.At("Meta.CapturedAtUtc").GetString());
        Post("seat-change",v=>v["Meta"]!["EmpireIndex"]=2);
        Post("id-change",v=>v["Meta"]!["EmpireGuid"]=124);
        Post("world-change",v=>v["Meta"]!["WorldWidth"]=5);
        Post("next-turn",v=>v["Meta"]!["Turn"]=150);
        Post("load-change",v=>v["Meta"]!["LoadId"]="other");
        Post("game-change",v=>v["Meta"]!["GameId"]="other");
        Post("stale-meta",v=>v["Meta"]!["SandboxFrame"]=475);
        Post("stale-board",v=>Board(v)["Frame"]=475);
        Post("viewer-mismatch",v=>Board(v)["ViewerEmpireIndex"]=1);
        Pre("wrong-board-turn",v=>Board(v)["Turn"]=148);
        Post("wrong-board-load",v=>Board(v)["LoadId"]="other");
        Post("wrong-board-game",v=>Board(v)["GameId"]="other");
        Bad("wrong-kind",a with{Kind="withdraw_map_ping"});
        Bad("wrong-native",a with{Order="OrderRemovePing"});
        Bad("no-command",a with{Parameters=default});
        Bad("wrong-command",a with{Parameters=PingJ(new{reference=FakeMark('b')})});
        Bad("extra-command",a with{Parameters=PingEdit(a.Parameters,p=>p["content"]="There")});
        Bad("repeated-command-field",a with{Parameters=Parse("{\"reference\":\"\",\"reference\":\""+FakeMark('a')+"\"}")});
        void Arg(string key,J q)=>Bad(key,a with{Args=q},PingEdit(t,v=>v["ArgumentsJson"]=q.GetRawText()));
        Arg("wrong-op",PingEdit(a.Args,v=>v["op"]="withdraw"));Arg("extra-arg",PingEdit(a.Args,v=>v["content"]="Here"));
        Arg("wrong-request",PingEdit(a.Args,v=>v["reference"]=FakeMark('b')));
        Arg("duplicate-arg",Parse("{\"op\":\"withdraw\",\"op\":\"acknowledge\",\"reference\":\""+FakeMark('a')+"\"}"));
        foreach(var bad in new[]{"",FakeMark('A'),FakeMark('0')+" ",FakeMark('!'),FakeMark('a')[..^1]}){
            var q=PingJ(new{op="acknowledge",reference=bad});
            Bad("opaque-format",a with{Before=PingEdit(a.Before,v=>Pins(v)[0]!["Reference"]=bad),
                Parameters=PingJ(new{reference=bad}),Args=q,Primary=PingEdit(a.Primary,v=>v["ObservedPingAcknowledgement"]=bad)},
                PingEdit(t,v=>v["ArgumentsJson"]=q.GetRawText()));
        }
        Ticket("wrong-ticket",v=>v["ObservedPingAcknowledgement"]=FakeMark('f'));
        Ticket("no-ticket",v=>v.AsObject().Remove("ObservedPingAcknowledgement"));
        Ticket("wrong-action",v=>v["ActionId"]="other");Ticket("wrong-ticket-kind",v=>v["ActionType"]="withdraw_map_ping");
        Ticket("wrong-ticket-order",v=>v["OrderType"]="OrderRemovePing");
        Ticket("timeout",v=>v["IsTimeout"]=true);Ticket("not-applied",v=>v["OutcomeKind"]=2);
        Ticket("not-success",v=>v["Succeeded"]=false);Ticket("rejected",v=>v["OrderResponse"]="Invalid");
        Ticket("expired",v=>v["PostOrderResponse"]="DispatchExpired");Ticket("wrong-return",v=>v["PostOrderResponseValue"]=0);
        Ticket("failure",v=>v["FailureCode"]="No");Ticket("flags",v=>v["EngineFailureFlags"]!.AsArray().Add(1));
        Tool("wrong-tool",v=>v["ToolName"]="unused");Tool("wrong-args",v=>v["ArgumentsJson"]="{}");
        Tool("unknown-call",v=>v["ProviderCallSequence"]=0);Tool("dup-tool",v=>v["OrderRows"]=2);
        Tool("wrong-seat",v=>v["EmpireIndex"]=2);Tool("invalid-tool",v=>v["Succeeded"]=false);
        Tool("unverified",v=>v["VerifiedActions"]=0);Tool("pending",v=>v["PendingVerification"]=true);
        Tool("receipt-id",v=>v["ReceiptId"]="");Tool("tool-binding",v=>v["ToolCallId"]="other");
        Tool("other-observation",v=>v["Observation"]!["ActionIds"]![0]="other");
        Tool("second-observation",v=>v["Observation"]!["ActionIds"]!.AsArray().Add("extra"));
        Tool("wrong-delivery",v=>v["Delivery"]!["InputFrame"]=472);
        Tool("late-delivery",v=>v["Delivery"]!["ReturnedObservation"]=40);
        Tool("late-time",v=>v["Delivery"]!["InputCapturedAtUtc"]=v["Delivery"]!["ReturnedCapturedAtUtc"]!.DeepClone());
        Tool("old-session",v=>v["Observation"]!["LoadId"]="other");
        Tool("bad-side",v=>v["Observation"]!["Returned"]!["UnavailableSections"]!.AsArray().Add("Map"));
        Tool("extra-selected",v=>v["Observation"]!["Input"]!["Selections"]!.AsArray().Add(2));
        foreach(string body in new[]{"",PingAckLine[..^1]," "+PingAckLine,"ERROR\n"+PingAckLine,
            PingAckLine+"\nERROR",PingAckLine+" ",PingAckLine+"\n"+PingAckLine,PingAckLine.ToLowerInvariant()}){
            var doc=PingEdit(t,v=>{v["Delivery"]!["BodyChars"]=body.Length;v["Delivery"]!["BodySha256"]=Digest(body);});
            RunPingCase(new(a with{Body=body},doc),"nonexact-first-line","Match","Mismatch");
        }
        RunPingCase(new(a,PingEdit(t,v=>v["Delivery"]!["BodySha256"]=Digest("x"))),"wrong-digest","Match","Mismatch");
        RunPingCase(new(a,PingEdit(t,v=>v["Delivery"]!["BodyChars"]=1)),"wrong-length","Match","Mismatch");
        RunPingCase(new(a with{Delivery="NoFollowingRequest"},t),"no-delivery","Match","NoFollowingRequest");
        RunPingCase(new(a with{Delivery="UnboundAssistant"},t),"no-parent","Match","UnboundAssistant");
        RunPingCase(new(a with{Delivery="Ambiguous"},t),"duplicate-message","Match","Ambiguous");
        RunPingCase(new(a with{Delivery="UnboundBody"},t),"changed-message","Match","UnboundBody");
    }
}
