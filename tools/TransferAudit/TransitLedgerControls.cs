using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] requestCalls,bool ledgerFixture):this(fixture,requestCalls){
        if(!ledgerFixture)throw new ArgumentException();
        game="g";load="l";m=JsonSerializer.SerializeToElement(new{RedactedConfig=new{PlayerRoundsPerTurn=80}});
    }
    static void TransitLedgerControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool okay,string name)=>check(okay,"TransitLedger."+name);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        string Clock(int frame)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).ToString("O");
        const string k1="22222222222222222222222222222222",k2="33333333333333333333333333333333";
        string DigestOf(J x)=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"));
        const string stamp="For continue_routes only. Use the latest complete CanFurtherGoToAction CSV. Live now: T8 E1 F25 ";
        J Menu(string? csv=null){
            var args=new JsonObject{["type"]="string",["description"]=stamp+
                (csv==null?"no eligible armies":"complete armyIds=\""+csv+"\"")+". Check again after movement."};
            if(csv!=null)args["examples"]=new JsonArray(JsonValue.Create(csv));
            var list=csv==null?new[]{"cancel_move"}:new[]{"cancel_move","continue_routes"};
            var props=new{armyIds=args,op=new{type="string",examples=list}};
            return D(new{tools=new[]{new{type="function",function=new{name="army_upkeep",parameters=new{properties=props}}}}});
        }
        string Read(J doc)=>MoveMenuState(doc,8,1,25,"44");
        const string bad="UnverifiedMenu";
        C(Read(Menu())=="EmptyGroupShown","menu-empty");
        C(Read(Menu("5,44,100"))=="InGroupShown","menu-current");
        C(Read(Menu("4,144"))=="OtherGroupShown","menu-exact-id");
        C(Read(D(new{tools=new[]{new{type="function",function=new{name="move_army"}}}}))=="UpkeepNotShown","menu-absent");
        foreach(string csv in new[]{"","04","44,44","4, 44","100,44","44,","444.0"})
            C(Read(Menu(csv))==bad,"menu-invalid-"+csv);
        var group=Menu("44");
        C(Read(default)==bad && MoveMenuState(group,9,1,25,"44")==bad &&
            MoveMenuState(group,8,2,25,"44")==bad && MoveMenuState(group,8,1,26,"44")==bad,"menu-scope");
        C(Read(edit(group,n=>n["tools"]!.AsArray().Add(n["tools"]![0]!.DeepClone())))==bad,"menu-duplicate");
        C(Read(edit(group,n=>n["tools"]![0]!["function"]!["name"]="ARMY_UPKEEP"))==bad,"menu-tool-case");
        JsonNode Props(JsonNode n)=>n["tools"]![0]!["function"]!["parameters"]!["properties"]!;
        C(Read(edit(group,n=>Props(n)["armyIds"]!["examples"]![0]="45"))==bad,"menu-mixed");
        C(Read(edit(group,n=>Props(n)["op"]!["examples"]!.AsArray().RemoveAt(1)))==bad,"menu-missing-op");
        C(Read(edit(Menu(),n=>Props(n)["op"]!["examples"]!.AsArray().Add("continue_routes")))==bad,"menu-extra-op");
        C(Read(edit(group,n=>Props(n)["op"]!["examples"]![1]="CONTINUE_ROUTES"))==bad,"menu-op-case");
        SelectionBoundary[] boundaries=[];
        RouteTraceRow Trace(string label,bool stationary=false,bool sameTurn=false){
            bool redirect=stationary || label is "redirect" or "offer2-step",reissue=label is "reissue" or "offer2-reissue",direct=redirect || reissue;
            int? dest=redirect?17:reissue || label=="progress"?18:null;
            int pos=stationary?11:direct || dest!=null || label=="short"?15:18;
            int turn=sameTurn?8:9,lateRound=sameTurn?5:3;
            J If(J x,string key,Action<JsonNode> change)=>label==key?edit(x,change):x;
            string Head(bool late)=>!late && label is "framed-head" or "false-head"?"- A player alert\n\n":"";
            string Footer(bool late)=>!late && label is "framed-tail" or "false-tail"?"\n- An own reading changed.":"";
            string Content(J c,bool late)=>Head(late)+"SUCCESS: "+c.S("VerificationMessage")+Footer(late);
            J Cmd(bool later){
                bool move=!later || direct;
                return D(new{Turn=later?turn:8,EmpireIndex=1,Round=later?lateRound:3,SubPhaseIndex=1,SubPhase=3,PhaseKind="Interactive",
                    ActionId=later?"b":"a",ToolCallId=later?"b":"a",ReceiptId=later?k2:k1,ActionType=move?"move_army":"further_actions",
                    OrderType=move?"OrderGoTo":"OrderFurtherActions",OrderResponse="Valid",PostOrderResponse="Valid",
                    Succeeded=true,IsTimeout=false,FailureCode="",EngineFailureFlags=Array.Empty<string>(),PostOrderResponseValue=1,Outcome="Applied",
                    VerificationMessage=move?"Army selected. Arrival is unconfirmed.":"The selected routes advanced or ended for 44. No end-turn order was submitted.\nOwn routes F40 -> F45 | armyId=44 (1,1) -> ("+(pos%10)+",1), destination (8,1). "+
                        (dest!=null?"Route still active, destination not reached.":pos==18?"At destination, route ended.":"Route ended away from its destination."),
                    Parameters=move?D(new{armyGuid="44",tileIndex=redirect && later?"17":"18",maxTurns="2"}):D(new{armyIds="44",origins="11"})});
            }
            bool Probe(bool late)=>late?label is "offer2" or "offer2-step" or "offer2-reissue":label.StartsWith("offer-",StringComparison.Ordinal);
            J Player(bool late,bool post){
                int? goal=post?(late?dest:label=="offer-other-goal"?17:18):late?18:null;
                int? counter=goal.HasValue?2:null;
                if(!post && label=="offer-stale-timer")counter=1;
                if(!post && label=="offer-stale-target")goal=42;
                if(post && label=="offer-missing-time")counter=null;
                return D(new{ArmyGuid=44,OwnerEmpireIndex=1,TileIndex=post?(late?pos:label=="offer-start-step"?12:11):11,State="Idle",IsLocked=false,
                    Units=new[]{new{UnitGuid=45}},GoToDestinationTileIndex=goal,GoToDestinationTurn=counter,
                    OwnCondition=new{HasGoToAction=post?label!="offer-stale":late,CanFurtherGoToAction=post && label=="offer-unknown"?(bool?)null:false}});
            }
            J Marked(J entry,J cmd,bool late){
                if(!Probe(late))return entry;
                JsonNode SelectionRow(bool post){
                    var actor=JsonNode.Parse(Player(late,post).GetRawText())!.AsObject();
                    actor.Remove("Units");actor.Remove("OwnerEmpireIndex");actor.Remove("OwnCondition");
                    actor["Members"]=new JsonArray(JsonValue.Create(45));
                    return new JsonObject{["UnavailableSections"]=new JsonArray(),["Selections"]=new JsonArray(
                        new JsonObject{["ActionId"]=cmd.S("ActionId"),["Armies"]=new JsonArray(actor)})};
                }
                return edit(entry,n=>{
                    n["TargetKey"]=label=="offer-key"?"45":"44";
                    var o=n["Observation"]!;o["Input"]=SelectionRow(false);o["Returned"]=SelectionRow(true);
                    var start=o["Input"]!["Selections"]![0]!;var stop=o["Returned"]!["Selections"]![0]!;
                    var aa=start["Armies"]![0]!;var zz=stop["Armies"]![0]!;
                    switch(label){
                        case "offer-wrong-army":zz["ArmyGuid"]=45;break;
                        case "offer-wrong-origin":aa["TileIndex"]=12;break;
                        case "offer-wrong-target":zz["GoToDestinationTileIndex"]=12;break;
                        case "offer-pre-action":start["ActionId"]="past";break;
                        case "offer-post-action":stop["ActionId"]="past";break;
                        case "offer-pre-member":aa["Members"]![0]=88;break;
                        case "offer-post-member":zz["Members"]![0]=88;break;
                        case "offer-type":zz["ArmyGuid"]="44";break;
                        case "offer-missing-selection":o["Input"]!["Selections"]=null;break;
                        case "offer-double-selection":o["Returned"]!["Selections"]!.AsArray().Add(stop.DeepClone());break;
                        case "offer-duplicate-army":stop["Armies"]!.AsArray().Add(zz.DeepClone());break;
                        case "offer-unknown-lock":zz["IsLocked"]=null;break;
                    }
                });
            }
            J Tool(J cmd,bool late){
                int begin=late?40:20;bool move=cmd.S("ActionType")=="move_army";
                string body=Content(cmd,late);
                var ob=new{GameId="g",LoadId="l",EmpireIndex=1,Turn=cmd.I("Turn"),ActionIds=new[]{cmd.S("ActionId")},InputFrame=begin,ReturnedFrame=begin+5};
                return D(new{Turn=cmd.I("Turn"),EmpireIndex=1,Round=cmd.I("Round"),ProviderCallSequence=late?21:11,
                    ToolName=move?"move_army":"army_upkeep",ToolCallId=cmd.S("ActionId"),ReceiptId=cmd.S("ReceiptId"),
                    IsEndTurnGate=false,Succeeded=true,PendingVerification=false,VerifiedActions=1,OrderRows=1,Observation=ob,
                    ArgumentsJson=move?D(new{armyId="44",x=redirect && late?7:8,y=1,maxTurns=2}).GetRawText():
                        D(new{op="continue_routes",armyIds="44"}).GetRawText(),
                    Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=begin,ReturnedFrame=begin+5,
                        InputObservation=begin,ReturnedObservation=begin+5,InputCapturedAtUtc=Clock(begin),ReturnedCapturedAtUtc=Clock(begin+5)}});
            }
            J a=Cmd(false),b=Cmd(true),first=Tool(a,false),last=Tool(b,true);
            a=If(a,"offer-error-path",n=>n["PathResultStatus"]="Fail");
            a=If(a,"offer-path-number",n=>n["PathResultStatus"]=1);
            a=If(a,"offer-other-submission",n=>n["SubmittedTargetTile"]=17);
            a=If(a,"offer-path-success",n=>n["PathResultStatus"]="Success");
            a=If(a,"offer-path-null",n=>n["PathResultStatus"]=null);
            a=If(a,"offer-failed-receipt",n=>n["OrderResponse"]="Invalid");
            a=If(a,"offer-blank",n=>n["PathResultStatus"]="");
            a=If(a,"offer-refused",n=>n["Outcome"]="Rejected");
            a=If(a,"offer-missing-post",n=>n["PostOrderResponse"]=null);
            first=Marked(first,a,false);last=Marked(last,b,true);
            if(Head(false)!="" || Footer(false)!=""){
                JsonNode Piece(string s)=>JsonSerializer.SerializeToNode(new{Chars=s.Length,Sha256=Digest(s)})!;
                first=edit(first,z=>{
                    var frame=new JsonObject{["Schema"]=1,["Action"]="move_army",["Reply"]=Piece("SUCCESS: "+a.S("VerificationMessage"))};
                    if(Head(false)!=""){
                        frame["Leading"]=Piece(Head(false));z["Delivery"]!["MovementAlert"]=Piece(Head(false));
                        if(label=="false-head")z["Delivery"]!["MovementAlert"]!["Chars"]=1;
                    }else{
                        frame["Trailing"]=Piece(Footer(false));
                        if(label=="false-tail")frame["Trailing"]!["Sha256"]=Digest("other");
                    }
                    z["Delivery"]!["OrderText"]=frame;
                });
            }
            b=If(b,"failed-path",z=>z["PathResultStatus"]="Failed");
            b=If(b,"destination",z=>z["Parameters"]!["origins"]="22");
            b=If(b,"time-out",z=>z["IsTimeout"]=true);
            b=If(b,"tool-sibling",z=>z["VerificationMessage"]="Other movement.");
            last=If(last,"wrong-body-hash",z=>z["Delivery"]!["BodySha256"]=Digest("bad"));
            last=If(last,"wrong-action",z=>z["Observation"]!["ActionIds"]![0]="d");
            last=If(last,"wrong-frame",z=>z["Delivery"]!["InputFrame"]=37);
            last=If(last,"wrong-utc",z=>z["Delivery"]!["ReturnedCapturedAtUtc"]=Clock(42));
            last=If(last,"missing-o",z=>z["Delivery"]!["InputObservation"]=null);
            last=If(last,"wrong-id",z=>z["ReceiptId"]=k1);
            last=If(last,"other-seat",z=>z["EmpireIndex"]=0);
            var aux=D(new{Turn=turn,EmpireIndex=1,Round=lateRound,ProviderCallSequence=21,ToolName="map_hex",ToolCallId="other",ArgumentsJson="{}",OrderRows=0});
            J Call(int seq,int t,int round,params J[] batch)=>D(new{CallSequence=seq,Turn=t,EmpireIndex=1,Round=round,
                SubPhase=1,SubPhaseIndex=1,CallIndexWithinTurn=round,PhaseKind="Interactive",FinishReason="tool_calls",
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
                RequestedModel="fixture",ServedModel="fixture",ReturnedToolDigests=batch.Select(DigestOf).ToArray(),
                OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1});
            J[] initial=label=="offer-prefix"?[first,edit(aux,n=>{n["ToolCallId"]="read";n["ProviderCallSequence"]=11;n["Turn"]=8;n["Round"]=3;})]:[first];
            var c=Call(11,8,3,initial);var d=Call(13,8,4,first);var e=Call(21,turn,lateRound,aux,last);var f=Call(24,turn,lateRound+1,aux);
            f=If(f,"phase",n=>n["SubPhaseIndex"]=2);f=If(f,"round",n=>n["Round"]=5);
            f=If(f,"ci",n=>n["CallIndexWithinTurn"]=5);f=If(f,"provider",n=>n["HttpStatusCode"]=0);
            J[] actions=label=="cancel" ? [a,D(new{Turn=9,EmpireIndex=1,ActionType="cancel_army_movement",Outcome="Applied",
                Parameters=new{armyGuid="44"}}),b] : [a,b];
            if(label=="offer-then-command")actions=[a,D(new{Turn=8,EmpireIndex=1,SubPhaseIndex=1,Round=3,
                ActionId="other",ToolCallId="other",ReceiptId="other",ActionType="move_army",Outcome="Applied",Parameters=new{armyGuid="44",tileIndex="12"}}),b];
            J[] declared=[..initial,aux,last];
            if(label is "offer-reused-input" or "offer-previous-overlap" or "offer-same-window" or "offer-earlier-observation" or "offer-fresh-input" or "offer-rejected-prior"){
                int edge=label switch{"offer-reused-input" or "offer-earlier-observation"=>20,"offer-previous-overlap"=>21,"offer-fresh-input"=>19,_=>25};
                var prevMove=D(new{ProviderCallSequence=10,Turn=8,EmpireIndex=1,Round=2,ToolName="move_army",
                    ToolCallId="old",ReceiptId="old",TargetKey="44",Succeeded=label!="offer-rejected-prior",
                    Delivery=new{Schema=1,ReturnedFrame=edge,ReturnedObservation=label=="offer-earlier-observation"?22:edge,ReturnedCapturedAtUtc=Clock(edge)}});
                declared=[prevMove,..declared];
            }
            var tr=new Trial(new TransitControl(actions,declared),[c,d,e,f],true);
            foreach(int n in new[]{11,13,21,24}){
                if(n!=24 || label!="missing-receiver")tr.transitProviders.Add(n);
                tr.mixedChecks.Add(new(n,1,"Fixture",true,true,true,true,label!="source" || n!=21));
            }
            void Register(int frame,int tile,int? to,bool opening=false){
                int t=frame>=30?turn:8;string hash=Digest("view"+frame);
                int member=label=="new-member" && frame>=40?88:45;
                var raw=D(new{Seat=1,Frame=frame+1,TravelReadback=1,
                    Armies=new[]{new{Id=44,Column=tile%10,Row=tile/10,Units=new[]{member}}},
                    Travel=new[]{new{Id=44,Viewer=1,Column=tile%10,Row=tile/10,Active=to.HasValue,Destination=to,Units=new[]{new{Id=member,Movement=500}}}}});
                if(frame==45){
                    raw=If(raw,"wrong-sim-tick",n=>n["Frame"]=frame);
                    raw=If(raw,"unlisted-active",n=>n["Travel"]![0]!["Active"]=true);
                    raw=If(raw,"residual-destination",n=>n["Travel"]![0]!["Destination"]=18);
                    raw=If(raw,"other-position",n=>n["Armies"]![0]!["Column"]=7);
                    raw=If(raw,"different-roster",n=>n["Travel"]![0]!["Units"]![0]!["Id"]=99);
                }
                var snapshot=D(new{Turn=t,Frame=frame,Game="g",Load="l",Tiles=60,Revision=0,One=1000,DetailSchema=3,
                    EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1,
                    BeganUtc=Clock(frame-2),Utc=Clock(frame-1),Seats=new[]{new{Seat=1,Simulation=raw}}});
                if(label.StartsWith("offer",StringComparison.Ordinal)){
                    snapshot=edit(snapshot,q=>{
                        q["RouteTimeReadback"]=1;
                        var seat=q["Seats"]![0]!;var sim=seat["Simulation"]!;var route=sim["Travel"]![0]!;
                        seat["IsAlive"]=label!="offer-native-owner" || frame!=25;
                        sim["RouteTimeReadback"]=1;
                        if(to.HasValue){route["FinalNodeTurn"]=3;route["ActionStart"]=0;}
                        var projected=JsonNode.Parse(D(new{Id=44,TileIndex=tile,TargetTile=to??-1,RouteTurn=to.HasValue?2:-1,
                            Members=new[]{new{Id=member,MovementRaw=500}}}).GetRawText())!;
                        seat["OwnArmies"]=new JsonArray(projected);
                        if(frame==20 && label=="offer-native-pre")projected["TargetTile"]=18;
                        if(frame!=25)return;
                        switch(label){
                            case "offer-native-target":projected["TargetTile"]=17;break;
                            case "offer-native-member":projected["Members"]![0]!["Id"]=46;break;
                            case "offer-native-duplicate":seat["OwnArmies"]!.AsArray().Add(projected.DeepClone());break;
                            case "offer-native-mp":projected["Members"]![0]!["MovementRaw"]=499;break;
                            case "offer-native-time":projected["RouteTurn"]=5;break;
                            case "offer-active-old-goal":route["Destination"]=17;break;
                        }
                    });
                    raw=snapshot.List("Seats").Single().P("Simulation");
                }
                if(frame==45){
                    snapshot=If(snapshot,"different-load",n=>n["Load"]="other");
                    snapshot=If(snapshot,"late",n=>n["Utc"]=Clock(46));
                    snapshot=If(snapshot,"pre-overlap",n=>n["BeganUtc"]=Clock(40));
                }
                tr.directByView[hash]=new(t,1,frame,10,6,1000,raw,Digest(raw.GetRawText()),snapshot);
                tr.observationProof[hash]=new(t,1,frame,label=="clock" && frame==45?"SamplingOverlap":"AsOf",true,0,0,0,0);
                tr.transitClocks[hash]=new("111","0.6.20",true,frame,DateTimeOffset.UnixEpoch.AddSeconds(frame));
                if(!opening)return;
                if(label=="skew-open")tr.transitClocks[hash]=tr.transitClocks[hash] with{Sequence=40};
                var actor=D(new{ArmyGuid=44,TileIndex=tile,OwnerEmpireIndex=1,Column=tile%10,Row=tile/10,
                    GoToDestinationTileIndex=to,UnitsTotalCount=1,Units=new[]{new{UnitGuid=member}},
                    OwnCondition=new{OwnRosterVerified=true,HasGoToAction=to.HasValue,IsLockedByBattle=false},IsLocked=false});
                var actorList=label is "on-shared" or "prior-shared"?new[]{actor,edit(actor,n=>{
                    n["ArmyGuid"]=99;n["Units"]![0]!["UnitGuid"]=100;})}:new[]{actor};
                tr.armyOpenings[(t,1)]=new(frame,10,6,hash,actorList.Select(ArmyMark).ToArray(),actorList);
                if(label!="unsealed")tr.signOpeningHashes[(t,1)]=hash;
            }
            int moved=label=="offer-start-step"?12:11;
            Register(20,11,null);Register(25,moved,18);
            if(!sameTurn)Register(30,label.StartsWith("on-",StringComparison.Ordinal)?18:11,
                label switch {"replaced" or "on-changed"=>16,"on-cleared" or "on-shared"=>null,_=>18},true);
            Register(40,11,label switch {"different-goal"=>13,"stale-before"=>null,"same-goal"=>17,_=>18});Register(45,pos,dest);
            Outcome Note(bool second){
                var cmd=second?b:a;var tool=second?last:first;var batch=second?new[]{aux,last}:initial;
                var from=second?e:c;var to=second?f:d;
                int seq=second?21:11,n=second?40:20,t=second?turn:8;
                bool move=!second || direct,absent=!second && label=="last-batch";
                var u=Digest("view"+n);var v=Digest("view"+(n+5));
                var result=new Outcome(t,1,cmd.I("Round"),seq,0,cmd.S("ActionType"),tool.S("ToolName"),n+5,"Match",
                    move?"InTransit":"Match",absent?"LastBatch":"Match",absent?"LastBatch":"FullBody",true,1,1,0,n,
                    tr.observationProof[u],tr.observationProof[v]);
                var proof=new TargetAssessment(move?"InTransit":"Match",move?"ConfirmedRouteOnly":"OwnRouteContinuationAndMovement",
                    u,v,tr.directByView[u].NativeSha256,tr.directByView[v].NativeSha256);
                if(second && !stationary)proof=proof with{ExistingMarch=[new("44",redirect?"Redirect":reissue?"Reissue":"Continue",11,18,
                    redirect?17:18,pos,dest!=null?"Active":pos==18?"AtTargetEnded":"StoppedShort",
                    label=="generic"?null:move?"CurrentPositionAndActiveGoal":"OwnRouteDetails")]};
                var state=absent?"LastBatch":"ExactToolBody";var key=Digest(cmd.S("ReceiptId"));var id=Digest(cmd.S("ActionId"));
                tr.attemptLinks[cmd]=[new(seq,0,1,key,state)];
                tr.byAction[(t,1,cmd.S("ActionId"))]=[result];tr.directTargets.Add((result,proof));
                if(move)tr.transitProofs[proof]=new(1,id,key,new("44",11,second?pos:moved,second?dest!.Value:18,1,
                    second?label=="offer2-reissue"?"ExistingRouteAdvanced":"Redirected":"Selected"),absent?null:new(seq,to.I("CallSequence"),to.I("Round"),batch.Length,true,id,key),!absent);
                if(absent)return result;
                object Echo(J x)=>new{id=x.S("ToolCallId"),type="function",function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}};
                var msgs=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
                string suffix=second && label is "tick" or "wrong-tick"?"\n\n[T9 E1 turn response 4/80] 77 response(s) left including this one.":"";
                var prev=D(new{messages=new[]{new{role="tool",content="\n\n[T9 E1 turn response 3/80] 78 response(s) left including this one."}}});
                foreach(var x in batch)msgs.Add(new{role="tool",tool_call_id=x.S("ToolCallId"),content=x.Equals(tool)?
                    Content(cmd,second)+suffix+(second && label is "unexplained" or "wrong-tick"?"X":""):"ack"});
                var stream=new[]{from,to};var envelope=D(new{messages=msgs});
                if(second){
                    if(label=="mis-set-limit"){
                        envelope=edit(envelope,z=>z["messages"]![2]!["content"]=Content(cmd,true)+"\n\n[T9 E1 turn response 4/81] 78 response(s) left including this one.");
                        prev=D(new{messages=new[]{new{role="tool",content="\n\n[T9 E1 turn response 3/81] 79 response(s) left including this one."}}});
                    }
                    if(label=="attempt-gap")stream=[from,Call(22,t,4,last),to];
                    envelope=If(envelope,"swapped",z=>{
                        var r=z["messages"]!.AsArray();var firstRow=r[1]!.DeepClone();r[1]=r[2]!.DeepClone();r[2]=firstRow;});
                    envelope=If(envelope,"typed",z=>z["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="changed");
                    tr.NoteSiteRecipient(tool,from,to,stream,batch,envelope);
                    tr.JoinReader(tool,from,to,stream,batch,envelope);
                }
                bool probe=Probe(second);
                if(probe){
                    var leg=tr.transitProofs[proof].Leg!;
                    J OwnPlayer(bool post)=>D(new{Military=new{OwnArmies=new[]{Player(second,post)}}});
                    tr.NoteMovePost(tool,proof,leg,OwnPlayer(false),OwnPlayer(true));
                    envelope=edit(envelope,z=>{
                        z["tools"]=JsonNode.Parse(Menu().P("tools").GetRawText().Replace("T8 E1 F25 ",$"T{t} E1 F{n+5} "));
                        if(label=="offer-tail")z["messages"]![1]!["content"]=Content(cmd,false)+"\nother";
                        if(label=="offer-body")z["messages"]![1]!["content"]="another";
                    });
                    if(label=="offer-gap")stream=[from,Call(12,8,4,first),to];
                    if(label=="offer-unsigned")tr.transitProviders.Remove(13);
                    if(label=="offer-clock")tr.transitClocks[v]=tr.transitClocks[v] with{Sequence=26};
                }
                tr.NoteTransitRelease(from,to,prev,envelope,stream,batch,new(){"map_hex","move_army","army_upkeep"},[]);
                if(probe){
                    if(label=="offer-duplicate")tr.NoteTransitRelease(from,to,prev,envelope,stream,batch,new(){"move_army"},[]);
                    var report=D(tr.RouteOfferCards());var rows=report.List("Rows").ToArray();
                    var seenLeg=tr.transitProofs[proof].Leg!;
                    bool include=label is "offer2" or "offer-signed" or "offer-tail" or "offer-missing-time" or
                        "offer-path-success" or "offer-blank" or "offer-reused-input" or "offer-fresh-input" or "offer-rejected-prior" or "offer-path-null" or "offer2-reissue" or "offer-start-step" or "offer2-step";
                    C(report.I("NewScoreCredit")==0 && report.I("HistoricalChanges")==0 && report.B("DiagnosticOnly") &&
                        (include ? rows is [var x] && x.S("Menu")=="EmptyGroupShown" &&
                         x.P("PlayerCanFurther").ValueKind==JsonValueKind.False &&
                         (label=="offer-missing-time"?x.P("PlayerRawDestinationTurn").ValueKind==JsonValueKind.Null:x.I("PlayerRawDestinationTurn")==2) &&
                         x.I("To")==seenLeg.To && x.I("Target")==seenLeg.Target && x.S("Change")==seenLeg.Change &&
                         x.I("Receiver")==to.I("CallSequence") && x.I("Slot")==batch.Length && x.I("SignedChars")==Content(cmd,second).Length &&
                         x.P("MenuObservation").ValueKind==JsonValueKind.Null && x.I("PostObservation")==n+5 &&
                         x.I("UncheckedTailChars")== (label=="offer-tail"?6:0) : rows.Length==0),label);
                }
                if(second && label=="duplicate")
                    tr.NoteTransitRelease(from,to,prev,envelope,stream,batch,new(){"map_hex","move_army","army_upkeep"},[]);
                return result;
            }
            var order=Note(false);Note(true);
            var root=tr.directTargets[0].Evidence;
            string original=D(tr.TransitFollowups()).GetRawText();
            var trace=tr.TransitLedgerRow(order,root);
            string oldLedger=D(tr.TransitReceiptLinks()).GetRawText();
            boundaries=tr.SelectionBoundaries();
            if(oldLedger!=D(tr.TransitReceiptLinks()).GetRawText())throw new InvalidOperationException();
            if(original!=D(tr.TransitFollowups()).GetRawText() || tr.checks.Count>0 ||
                tr.directTargets[0].Order.State!="InTransit" || tr.directTargets[0].Evidence.State!="InTransit")
                throw new InvalidOperationException();
            return trace;
        }
        foreach(string label in new[]{"offer-signed","offer-tail","offer-missing-time","offer-body","offer-gap","offer-unsigned","offer-duplicate","offer-stale","offer-unknown","offer-other-goal","offer-clock"}){
            var window=Trace(label);
            C((window.Orders.FirstOrDefault()?.Exact!=null)==(label is "offer-signed" or "offer-missing-time" or
                 "offer-stale" or "offer-unknown" or "offer-other-goal"),"unchanged-"+label);
        }
        foreach(string label in new[]{
            "offer-error-path","offer-path-number","offer-other-submission","offer-key",
            "offer-wrong-army","offer-wrong-origin","offer-wrong-target","offer-pre-action",
            "offer-post-action","offer-pre-member","offer-post-member","offer-stale-timer",
            "offer-stale-target","offer-type","offer-missing-selection","offer-double-selection",
            "offer-duplicate-army","offer-unknown-lock","offer-refused","offer-missing-post",
            "offer-native-target","offer-native-pre","offer-native-member","offer-native-owner",
            "offer-native-duplicate","offer-native-mp","offer-native-time","offer-active-old-goal",
            "offer-same-window","offer-earlier-observation","offer-previous-overlap","offer-then-command",
            "offer-prefix","offer-path-success","offer-blank","offer-reused-input",
            "offer-fresh-input","offer-rejected-prior","offer-path-null","offer-failed-receipt",
            "offer2-reissue","offer-start-step","offer2-step"})Trace(label);
        Trace("offer2",true);
        var exact=Trace("exact");
        C(exact is {LaterArrival:true,LaterReceipt:true,EveryOrderReceipt:true,Orders:[{From:11,To:11},{To:18,
            Fact:"LaterAtGoalRouteEnded",AfterGoal:null,Exact:{Receiver:24,Slot:2,Count:2}}]},"arrival-and-ordered-receipts");
        C(Trace("last-batch") is {LaterArrival:true,LaterReceipt:true,EveryOrderReceipt:false},"no-credit-first");
        C(Trace("progress") is {LaterArrival:false,Orders:[_,{Fact:"MovedStillActive"}]},"still-active");
        C(Trace("redirect") is {LaterArrival:false,Orders:[_,{Fact:"DistinctGoalNewOrder",AfterGoal:17}]},"redirect");
        C(Trace("reissue") is {LaterArrival:false,Orders:[_,{Fact:"SameGoalNewOrder",AfterGoal:18}]},"same-goal");
        C(Trace("short") is {LaterArrival:false,Orders:[_,{Fact:"StoppedOffGoal"}]},"off-site");
        C(Trace("tick") is {LaterReceipt:true,Orders:[_,{Exact.ClockChars:>0}]},"exact-clock-tail");
        C(Trace("framed-head") is {EveryOrderReceipt:true,Orders:[{Exact.Leading:>0},_]},"head");
        C(Trace("framed-tail") is {EveryOrderReceipt:true,Orders:[{Exact.Trailing:>0},_]},"tail");
        foreach(string label in new[]{"false-head","false-tail"})
            C(Trace(label) is {LaterArrival:true,LaterReceipt:true,EveryOrderReceipt:false},label);
        foreach(string label in new[]{"failed-path","destination","time-out","wrong-action","wrong-frame","wrong-utc","missing-o",
            "wrong-id","other-seat","new-member","wrong-sim-tick","unlisted-active","residual-destination","other-position",
            "different-roster","different-load","late","pre-overlap","clock","unsealed","different-goal","replaced"})
            C(Trace(label) is {LaterArrival:false,EveryOrderReceipt:false},label);
        foreach(string label in new[]{"mis-set-limit","tool-sibling","wrong-body-hash","phase","round","ci","provider","missing-receiver","source",
            "generic","wrong-tick","unexplained","attempt-gap","swapped","typed","duplicate"})
            C(Trace(label) is {LaterArrival:true,LaterReceipt:false,EveryOrderReceipt:false},label);
        var legacy=Trace("exact",true);
        C(legacy is {Boundary:"UnboundLaterOrder",LaterArrival:false,Orders:[_]} && boundaries is
            [{Observation:"StationaryActiveGoalChanged",Army:"44",Target:17,Position:11,
              EarlierCall:11,EarlierReceiver:13,ObservedCall:21,ObservedReceiver:24}],"stationary-linked-no-displacement");
        foreach(string key in new[]{"new-member","different-goal","replaced","unsealed","cancel","last-batch","prior-shared","skew-open"}){
            Trace(key,true);
            C(boundaries is [{Observation:"StationaryActiveGoalChanged",EarlierCall:null,EarlierReceiver:null,
                ObservedReceiver:24}],"selection-only-"+key);
        }
        foreach(string key in new[]{"failed-path","wrong-utc","wrong-frame","wrong-action","different-load","late",
            "pre-overlap","clock","wrong-sim-tick","other-seat","different-roster","other-position","time-out","stale-before","same-goal"}){
            Trace(key,true);
            C(boundaries.Length==0,"no-active-change-"+key);
        }
        foreach(string key in new[]{"missing-receiver","wrong-body-hash","attempt-gap","typed","swapped","phase"}){
            Trace(key,true);
            C(boundaries is [{ObservedReceiver:null,EarlierCall:null}],"no-unverified-receiver-"+key);
        }
        Trace("progress",false,true);
        C(boundaries is [{Observation:"SameTurnContinuation:MovedStillActive",Target:18,Position:15,
             ObservedCall:21,ObservedReceiver:24,EarlierReceiver:13}],"same-turn-advance");
        Trace("wrong-body-hash",false,true);
        C(boundaries is [{Observation:"SameTurnContinuation:LaterAtGoalRouteEnded",ObservedReceiver:null}],
            "same-turn-observation-only");
        Trace("different-roster",false,true);
        C(boundaries.Length==0,"same-turn-roster-conflict");
        foreach(var (key,expected) in new[]{("on-cleared","OpeningOnTileInactive"),
            ("on-active","OpeningOnTileSameGoalActive"),("on-changed","OpeningOnTileOtherGoalActive")}){
            Trace(key);
            C(boundaries is [{Position:18,ObservedCall:null,ObservedReceiver:null} seen] &&
                seen.Observation==expected,"opening-position-"+key);
        }
        Trace("on-shared");
        C(boundaries.Length==0,"no-shared-opening");
        Trace("exact");
        C(boundaries.Length==0,"ordinary-later-arrival-unmodified");
        MoveHandoffControls(check,edit);
    }
}
