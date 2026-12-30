using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void MoveWire280Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        // Same synthetic signed body in the host and TransferAudit controls. No file hand-off.
        const string prefix="Army `44` now at `(2,1)` in Terr#3 (MP=`1.0/4.0` (`25%`) [Observed MP 2 -> 1. "+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], "+
            "MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`0`) "+
            "Destination (8,1) remains active. Arrival is unconfirmed. ";
        const string end="\nOwn order 44 | F20 (1,1) MP 2/4, no prior target | F25 (2,1) MP 1/4 | "+
            "selected (8,1) active. Arrival unconfirmed. Continue action unavailable now.";
        const string lead=prefix+"Check military for progress without resending.";
        const string sent="SUCCESS: "+lead+end;
        const string previous="SUCCESS: "+prefix+"Read your army again before issuing another order."+end;
        const string tick="\n\n[T61 E1 turn response 10/80] 71 response(s) left including this one.";
        const string warning=" The previous request used at least 70% of the local input estimate limit. "+
            "Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, "+
            "keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";

        void C(bool ok,string why)=>check(ok,"MoveWire280."+why);
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        string StampAt(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string id="one",receipt="00000000000000000000000000000019";
        var args=Data(new{armyId="44",x=8,y=1,maxTurns=2});
        var parameters=Data(new{armyGuid="44",tileIndex="18",maxTurns="2"});
        J View(int frame,int tile,int? goal,decimal amount)
        {
            var actor=new{ArmyGuid=44,TileIndex=tile,Column=tile%10,Row=tile/10,OwnerEmpireIndex=1,TerritoryIndex=3,
                State="Idle",MovementSpeed=4,UnitsTotalCount=1,GoToDestinationTileIndex=goal,GoToDestinationTurn=goal.HasValue?(int?)1:null,
                IsAutoExplore=false,IsRetreating=false,IsLocked=false,
                OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=goal.HasValue,CanFurtherGoToAction=false},
                Units=new[]{new{UnitGuid=45,MovementRatioExact=amount,MovementRatio=(float)amount}}};
            return Data(new{Meta=new{GameId="g",LoadId="l",EmpireGuid=111,Turn=61,EmpireIndex=1,SandboxFrame=frame,
                BridgeVersion="0.6.20",SeatObservationSequence=frame,CapturedAtUtc=StampAt(frame),WorldWidth=10,WorldHeight=6,
                WorldWrap=true,IsAlive=true},UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{actor}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=Enumerable.Range(0,60).Select(n=>new{TileIndex=n,Column=n%10,Row=n/10,
                    VisibilityState=frame==20 && n==12?"ExploredFogged":"LiveVisible",VisibleArmyGuid=n==tile?44:0}).ToArray()}});
        }
        var before=View(20,11,null,.5m);var after=View(25,12,18,.25m);
        J Post(string text)=>Data(new{Turn=61,EmpireIndex=1,Round=9,SubPhase=9,SubPhaseIndex=1,PhaseKind="Interactive",
            OrderType="OrderGoTo",ActionType="move_army",ActionId=id,ToolCallId=id,ReceiptId=receipt,OutcomeKind=1,Outcome="Applied",
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>(),Parameters=parameters,VerificationMessage=text[9..]});
        J Tool(string text)=>Data(new{Turn=61,EmpireIndex=1,Round=9,ProviderCallSequence=41,ToolName="move_army",
            ToolCallId=id,ReceiptId=receipt,ArgumentsJson=args.GetRawText(),Succeeded=true,OrderRows=1,
            VerifiedActions=1,PendingVerification=false,IsEndTurnGate=false,ErrorCode="",
            Observation=new{Turn=61,EmpireIndex=1,GameId="g",LoadId="l",InputFrame=20,ReturnedFrame=25,
                ActionIds=new[]{id},Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}},
            Delivery=new{Schema=1,MovePairVersion=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=20,ReturnedFrame=25,
                InputObservation=20,ReturnedObservation=25,InputCapturedAtUtc=StampAt(20),ReturnedCapturedAtUtc=StampAt(25)}});
        ActionWitness Issued(string text)=>new(61,1,1,9,25,"move_army","OrderGoTo",parameters,args,before,after,text,null){Primary=Post(text)};
        bool Accepted(string text,J t)
        {
            var w=Issued(text);
            return ReadMovePair(w) is {Active:true} pair && "\n"+pair.Text==end && MovePairReceipt(w,t,pair);
        }
        C(Accepted(sent,Tool(sent)) && Accepted(previous,Tool(previous)),"both-signed-versions");
        C(!Accepted(previous,Tool(sent)) && !Accepted(sent,Tool(previous)),"cross-signed");
        foreach(var (why,from,to) in new[]{("actor","Army `44`","Army `54`"),("location","now at `(2,1)`","now at `(3,1)`"),
            ("goal","MultiTurnGoTo=`(8,1)`","MultiTurnGoTo=`(4,1)`"),("claim","Arrival is unconfirmed.","Arrival is confirmed."),
            ("pair","selected (8,1)","selected (4,1)"),("end","unavailable now.","available now.")}){
            string changed=sent.Replace(from,to,StringComparison.Ordinal);
            C(changed!=sent && !Accepted(changed,Tool(changed)),why);
        }
        C(!Accepted(sent,edit(Tool(sent),n=>n["Delivery"]!["ReturnedObservation"]=26)),"wrong-observation");
        var arrived=Issued(sent) with{After=View(25,18,19,.25m)};
        C(ReadMovePair(arrived)==null && !DeferredMessage(sent,before.P("Military").List("OwnArmies").Single(),
            arrived.After.P("Military").List("OwnArmies").Single(),10,6,1,18),"at-target-with-other-active-goal");
        var stale=Issued(sent) with{After=edit(after,n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["HasGoToAction"]=false)};
        C(ReadMovePair(stale)==null,"inactive-is-not-transit");

        // Exercise the original release parser, including its stricter, clock-only suffix.
        var tool=Tool(sent);var action=Post(sent);
        J Call(int seq,int round,params J[] rows)=>Data(new{CallSequence=seq,Turn=61,EmpireIndex=1,Round=round,
            SubPhase=1,SubPhaseIndex=1,CallIndexWithinTurn=round,PhaseKind="Interactive",FinishReason="tool_calls",
            Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            RequestedModel="fixture",ServedModel="fixture",OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1,
            ReturnedToolDigests=rows.Select(t=>ToolDigest(t.S("ToolCallId"),t.S("ToolName"),t.S("ArgumentsJson"))).ToArray()});
        var probe=Data(new{Turn=61,EmpireIndex=1,Round=9,ProviderCallSequence=41,ToolName="map_route",
            ToolCallId="preview",ArgumentsJson=args.GetRawText(),OrderRows=0});
        var parent=Data(new{messages=new[]{new{role="tool",content="earlier\n\n[T61 E1 turn response 9/80] 72 response(s) left including this one."}}});
        var fromCall=Call(41,9,probe,tool);var next=Call(46,10,probe);
        var body=VerifiedBody(tool.P("Delivery"),sent+tick+warning);
        C(body==sent && TransitRecipient(fromCall,next,tool,[fromCall,next],2,body!) is {Immediate:true,Received:46,Tools:2} &&
            TransitRecipient(fromCall,next,tool,[fromCall,next],2,sent+tick+warning)==null,"body-not-external-tail");
        RouteRelease? ParseRelease(string extra,bool swapped=false,bool wrongEcho=false)
        {
            object Echo(J item)=>new{id=item.S("ToolCallId"),type="function",function=new{name=item.S("ToolName"),
                arguments=wrongEcho && item.Equals(tool)?"{}":item.S("ArgumentsJson")}};
            var evidence=Data(new{messages=new object[]{new{role="assistant",tool_calls=new[]{Echo(probe),Echo(tool)}},
                new{role="tool",tool_call_id=swapped?id:"preview",content="preview"},
                new{role="tool",tool_call_id=swapped?"preview":id,content=sent+extra}}});
            var tr=new Trial(new TransitControl([action],[probe,tool]),[fromCall,next],true);
            tr.NoteTransitRelease(fromCall,next,parent,evidence,[fromCall,next],[probe,tool],new(){"move_army","map_route"},new());
            return tr.routeReleases.GetValueOrDefault(tool);
        }
        C(ParseRelease("") is {Slot:2,Count:2,Receiver:46,ClockChars:0},"no-tail");
        C(ParseRelease(tick) is {Slot:2,Count:2,Receiver:46,ClockChars:70},"clock-only");
        C((tick+warning).Length==348 && ParseRelease(tick+warning)==null,"budget-tail-outside-old-release-rule");
        C(ParseRelease(tick+" extra")==null && ParseRelease(tick,true)==null && ParseRelease(tick,false,true)==null,"strict-order-and-tail");
    }
}
