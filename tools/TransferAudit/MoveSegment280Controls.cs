using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    // Fixture begins after provider and native readers. All wire bytes, receipt
    // linkage, movement endpoints and joins below are checked by production code.
    private static void MoveSegmentControls280(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        // Same synthetic signed body in the host and TransferAudit controls. No file hand-off.
        const string prefix="Army `44` now at `(2,1)` in Terr#3 (MP=`1.0/4.0` (`25%`) [Observed MP 2 -> 1. "+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.], "+
            "MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`0`) "+
            "Destination (8,1) remains active. Arrival is unconfirmed. ";
        const string end="\nOwn order 44 | F20 (1,1) MP 2/4, no prior target | F25 (2,1) MP 1/4 | "+
            "selected (8,1) active. Arrival unconfirmed. Continue action unavailable now.";
        const string lead=prefix+"Check military for progress without resending. Recheck after moves.";
        const string sent="SUCCESS: "+lead+end;
        const string tick="\n\n[T61 E1 turn response 10/80] 71 response(s) left including this one.";
        const string warning=" The previous request used at least 70% of the local input estimate limit. "+
            "Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, "+
            "keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";

        void C(bool ok,string test)=>check(ok,"MoveSegments280."+test);
        J D(object x)=>JsonSerializer.SerializeToElement(x,SegmentWire);
        const string name="move_army",id="go",key="00000000000000000000000000000019";
        const string prev="\n\n[T61 E1 turn response 9/80] 72 response(s) left including this one.";
        const string continued="SUCCESS: The selected routes advanced or ended for 44. No end-turn order was submitted.\n"+
            "Own routes F20 -> F25 | armyId=44 (1,1) -> (2,1), destination (8,1). Route still active, destination not reached.";
        string When(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        object Piece(string s)=>new{Chars=s.Length,Utf8Bytes=SegmentBytes(s),Sha256=Digest(s)};
        string Receipt(J x)=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"));
        bool Case(string mode,bool high=false,bool mount=false,bool more=false)
        {
            J Edit(J x,string label,Action<JsonNode> f)=>mode==label?edit(x,f):x;
            string toolName=more?"army_upkeep":name,kind=more?"further_actions":name;
            string body=more?continued:sent;
            var a=more?D(new{armyIds="44",op="continue_routes"}):D(new{armyId="44",x=8,y=1,maxTurns=2});
            var p=more?D(new{armyIds="44",origins="11"}):D(new{armyGuid="44",tileIndex="18",maxTurns="2"});
            var command=D(new{Turn=61,EmpireIndex=1,Round=9,SubPhase=9,SubPhaseIndex=1,PhaseKind="Interactive",
                ActionId=id,ToolCallId=id,ReceiptId=key,OrderType=more?"OrderFurtherActions":"OrderGoTo",ActionType=kind,
                Outcome="Applied",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                Succeeded=true,IsTimeout=false,FailureCode="",EngineFailureFlags=Array.Empty<string>(),
                Parameters=p,VerificationMessage=body[9..]});
            command=Edit(command,"vm",n=>n["VerificationMessage"]="Other.");
            command=Edit(command,"option",n=>n["Parameters"]!["maxTurns"]="3");
            command=Edit(command,"actor",n=>n["Parameters"]!["armyGuid"]="45");
            command=Edit(command,"target",n=>n["Parameters"]!["tileIndex"]="17");
            command=Edit(command,"origins",n=>n["Parameters"]!["origins"]="13");
            command=Edit(command,"preflight",n=>n["OrderType"]="PreFlightValidation");
            command=Edit(command,"path",n=>n["PathResultStatus"]="Failed");
            command=Edit(command,"no-post",n=>n["PostOrderResponse"]=null);
            command=Edit(command,"rejected",n=>n["Outcome"]="Rejected");
            command=Edit(command,"engagement",n=>n["SubmittedTargetKind"]="Army");
            J Projection(bool after,bool selected)
            {
                int location=after?12:11;
                int? goal=after?18:null,turn=after?2:null;
                if(selected)return D(new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{ActionId=id,
                    Armies=new[]{new{ArmyGuid=44,TileIndex=location,State="Idle",IsLocked=false,
                        GoToDestinationTileIndex=goal,GoToDestinationTurn=turn,Members=new[]{45}}}}}});
                return D(new{Military=new{OwnArmies=new[]{new{ArmyGuid=44,TileIndex=location,State="Idle",IsLocked=false,
                    GoToDestinationTileIndex=goal,GoToDestinationTurn=turn,OwnerEmpireIndex=1,Units=new[]{new{UnitGuid=45}},
                    OwnCondition=new{HasGoToAction=after && mode!="removed",CanFurtherGoToAction=false}}}}});
            }
            var tool=D(new{ToolName=toolName,ToolCallId=id,ReceiptId=key,ArgumentsJson=a.GetRawText(),OrderRows=1,TargetKey="44",
                Turn=61,EmpireIndex=1,Round=9,ProviderCallSequence=41,VerifiedActions=1,PendingVerification=false,
                Succeeded=true,IsEndTurnGate=false,ErrorCode="",
                Observation=new{GameId="g",LoadId="l",Turn=61,EmpireIndex=1,InputFrame=20,ReturnedFrame=25,ActionIds=new[]{id},
                    Input=more?D(new{}):Projection(false,true),Returned=more?D(new{}):Projection(true,true)},
                Delivery=new{Schema=1,MovePairVersion=more?(int?)null:1,BodyChars=body.Length,BodySha256=Digest(body),
                    InputFrame=20,ReturnedFrame=25,InputObservation=20,ReturnedObservation=25,
                    InputCapturedAtUtc=When(20),ReturnedCapturedAtUtc=When(25)}});
            tool=Edit(tool,"selection",n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Armies"]![0]!["Members"]![0]=99);
            tool=Edit(tool,"stale-target",n=>n["Observation"]!["Input"]!["Selections"]![0]!["Armies"]![0]!["GoToDestinationTileIndex"]=13);
            tool=Edit(tool,"wrong-key",n=>n["TargetKey"]="99");
            tool=Edit(tool,"other-id",n=>n["Observation"]!["ActionIds"]![0]="die");
            tool=Edit(tool,"load",n=>n["Observation"]!["LoadId"]="next");
            tool=Edit(tool,"slot",n=>n["OrderRows"]=2);
            tool=Edit(tool,"dispatch",n=>n["Succeeded"]=false);
            tool=Edit(tool,"clock-o",n=>n["Delivery"]!["ReturnedObservation"]=26);
            tool=Edit(tool,"clock-utc",n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=When(26));
            tool=Edit(tool,"ticket",n=>n["Delivery"]!["BodySha256"]=Digest("other"));
            var probe=D(new{Turn=61,EmpireIndex=1,Round=9,ProviderCallSequence=41,ToolName="map_route",
                ToolCallId="probe",ArgumentsJson="{}",OrderRows=0,Delivery=new{Schema=1,BodyChars=9,BodySha256=Digest("Read only")}});
            J[] issued=[probe,tool];
            string[] old=["map_route",toolName],fresh=mount ? [.. old,"army_upkeep"] : old;
            object Definition(string commandName)
            {
                if(commandName!="army_upkeep" || mode=="menu-fields")return new{type="function",function=new{name=commandName}};
                var props=new{op=new{type="string",examples=new[]{"cancel_move"}},
                    armyIds=new{type="string",description="For continue_routes only. Use the latest complete CanFurtherGoToAction CSV. "+
                        "Live now: T61 E1 F25 no eligible armies. Check again after movement."}};
                return new{type="function",function=new{name=commandName,parameters=new{properties=props}}};
            }
            object Wire(List<object> rows,string[] names)=>new{model=RelayModel,max_tokens=393216,stream=false,
                tools=names.Select(Definition).ToArray(),messages=rows,
                tool_choice="auto",parallel_tool_calls=true,reasoning_effort="max",thinking=new{type="enabled"}};
            var messages=new List<object>{new{role="system",content="S"},new{role="user",content="U"},
                new{role="assistant",tool_calls=new[]{new{index=0,id="old",type="function",function=new{name="map_route",arguments="{}"}}}},
                new{role="tool",tool_call_id="old",content="Earlier"+(mode=="previous"?prev.Replace("9/","8/"):prev)}};
            if(high || mode=="below"){
                int size=high?998871:998870;
                messages[1]=new{role="user",content="U"+new string('x',size-SegmentBytes(D(Wire(messages,old)).GetRawText()))};
            }
            var source=D(Wire(messages,old));
            object Echo(J x,int i)=>new{index=mode=="index"?0:i,id=x.S("ToolCallId"),type="function",
                function=new{name=x.S("ToolName"),arguments=mode=="echo"?"{}":x.S("ArgumentsJson")}};
            if(mode=="rewrite")messages[1]=new{role="user",content="V"};
            messages.Add(new{role="assistant",content=(string?)null,tool_calls=issued.Select(Echo).ToArray()});
            messages.Add(new{role="tool",tool_call_id="probe",content=mode=="sibling"?"Read only!":"Read only"});
            string addition=mount?"\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060army_upkeep\u0060]":"";
            string notice=high?warning:"",header=tick;
            // These mutations re-sign the whole altered recipient request AND
            // all its segment hashes. The independent formatter must still object.
            switch(mode){
                case "swallow":addition+="\nFree text";break;
                case "extra":notice+=" ";break;
                case "missing":notice="";break;
                case "forged":notice=warning;break;
                case "changed":notice=warning.Replace("70%","71%");break;
                case "duplicate":notice+=warning;break;
                case "expired":header+=" Tactical instructions ...";break;
                case "actor-clock":header=tick.Replace("E1","E2");break;
                case "round-clock":header=tick.Replace("10/80","11/80");break;
                case "line-end":header=tick.Replace("\n","\r\n");break;
                case "menu":addition=addition.Replace("army_upkeep","city_queue");break;
            }
            string delivered=body+addition+header+notice;
            messages.Add(new{role="tool",tool_call_id=id,content=delivered});
            if(mode=="not-final")messages.Add(new{role="user",content="more"});
            if(mode=="swapped")(messages[^1],messages[^2])=(messages[^2],messages[^1]);
            var next=D(Wire(messages,fresh));
            int Bytes(J doc)=>SegmentBytes(doc.GetRawText());
            int Estimate(J doc)=>(Bytes(doc)*2+4)/5;
            object Limits(J doc,int actual)=>new{RequestSha=Digest(doc.GetRawText()),Bytes=Bytes(doc),Estimate=Estimate(doc),
                Actual=actual,Limit=570784,Window=1000000,Reserve=393216};
            int actual=high?1000:510000;
            var stamp=D(new{Schema=1,Turn=61,Seat=1,Round=9,Source=41,Receiver=46,Slot=2,Count=2,Frame=25,Observation=25,
                CaptureTicks=DateTimeOffset.UnixEpoch.AddSeconds(25).UtcDateTime.Ticks,ScopeSha=Digest(Digest("g")+Digest("l")),
                ActionSha=Digest(id),ReceiptSha=Digest(key),ToolDigest=Receipt(tool),Prior=Limits(source,actual),Next=Limits(next,2000),
                Body=Piece(body),Menu=addition==""?null:Piece(addition),Clock=Piece(header),Advisory=notice==""?null:Piece(notice),
                Delivered=Piece(delivered),JsonValueBytes=SegmentBytes(D(delivered).GetRawText())});
            if(mode.StartsWith("stamp.",StringComparison.Ordinal)){
                string field=mode[6..];
                stamp=edit(stamp,n=>{
                    int cut=field.IndexOf('.');
                    if(cut<0)n.AsObject().Remove(field);
                    else n[field[..cut]]!.AsObject().Remove(field[(cut+1)..]);
                });
            }
            stamp=Edit(stamp,"raw",n=>n["Text"]="untrusted");
            stamp=Edit(stamp,"lower",n=>n["ReceiptSha"]=Digest(key).ToLowerInvariant());
            stamp=Edit(stamp,"wrong-seq",n=>n["Receiver"]=47);
            stamp=Edit(stamp,"numeric",n=>n["Clock"]!["Chars"]="70");
            stamp=Edit(stamp,"encoded",n=>n["JsonValueBytes"]=SegmentBytes(delivered));
            stamp=Edit(stamp,"menu-bytes",n=>n["Menu"]!["Utf8Bytes"]=addition.Length);
            stamp=Edit(stamp,"shift",n=>{n["Body"]!["Chars"]=body.Length+1;n["Clock"]!["Chars"]=header.Length-1;});
            J Call(int number,int round,J doc,string[] names,int used,string[] digests)=>D(new{CallSequence=number,
                Turn=61,EmpireIndex=1,Round=round,CallIndexWithinTurn=round,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                FinishReason="tool_calls",Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,
                RequestedModel=RelayModel,ServedModel=RelayModel,ActiveTools=names,ActiveToolCount=names.Length,
                StreamRequested=false,SseChunkCount=0,OutputCapExceeded=false,PromptTokens=used,CompletionTokens=1,
                MaxOutputTokens=393216,ParallelToolCallsWireSent=true,ReasoningEffort="max",UsageReported=true,
                PromptUsageReported=true,CompletionUsageReported=true,CompactionApplied=false,CompactionTruncatedChars=0,
                EffectiveInputTokenCap=570784,EffectiveInputBudgetTokens=570784,EffectiveOutputReserveTokens=393216,
                ConfiguredContextWindowTokens=1000000,BudgetMode="EqualBudgetResearch",
                ReturnedToolDigests=digests,RequestSha256=Digest(doc.GetRawText()),BudgetCheck=new{
                    Mode="EqualBudgetResearch",InputLimit=570784,ContextWindow=1000000,OutputReserve=393216,Enforced=true,
                    CandidateUtf8Bytes=Bytes(doc),EstimatedInputTokens=Estimate(doc),ActualInput=used,
                    WireCompaction=(string?)null,PreflightViolation=(string?)null,PostflightViolation=(string?)null,
                    AgyPromptAndSchemaBytes=(string?)null}});
            var c=Call(41,9,source,old,actual,[Receipt(probe),Receipt(tool)]);
            var d=Call(46,10,next,fresh,2000,[Digest("reply")]);
            if(mode!="legacy")d=edit(d,n=>n["PreviousMoveSegments"]=JsonNode.Parse(stamp.GetRawText()));
            c=Edit(c,"source-size",n=>n["BudgetCheck"]!["CandidateUtf8Bytes"]=Bytes(source)+1);
            c=Edit(c,"estimate",n=>n["BudgetCheck"]!["EstimatedInputTokens"]=399549);
            c=Edit(c,"source-cap",n=>n["BudgetCheck"]!["InputLimit"]=999999);
            c=Edit(c,"cross-digest",n=>n["RequestSha256"]=Digest(next.GetRawText()));
            c=Edit(c,"transport",n=>n["StreamRequested"]=true);
            d=Edit(d,"r-gap",n=>n["Round"]=11);
            d=Edit(d,"ci-gap",n=>n["CallIndexWithinTurn"]=11);
            d=Edit(d,"phase",n=>n["SubPhaseIndex"]=2);
            d=Edit(d,"seat",n=>n["EmpireIndex"]=0);
            d=Edit(d,"next-turn",n=>n["Turn"]=62);
            d=Edit(d,"output",n=>n["MaxOutputTokens"]=1234);
            d=Edit(d,"actual",n=>n["BudgetCheck"]!["ActualInput"]=2001);
            d=Edit(d,"wire-fit",n=>n["BudgetCheck"]!["WireCompaction"]=new JsonObject());
            d=Edit(d,"history-fit",n=>n["CompactionApplied"]=true);
            d=Edit(d,"retry",n=>n["HttpStatusCode"]=502);
            d=Edit(d,"receiver-digest",n=>n["RequestSha256"]=Digest("wrong"));
            d=Edit(d,"wrong-menu",n=>n["ActiveTools"]![0]="map_city");
            J[] stream=mode=="gap"?[c,Call(44,10,next,fresh,2000,[Digest("retry")]),d]:[c,d];
            J[] actions=mode=="reuse"?[command,command]:mode=="later-order"?[command,D(new{Turn=61,EmpireIndex=1,
                Round=9,SubPhaseIndex=1,Outcome="Applied",ActionId="later"})]:[command];
            var tr=new Trial(new TransitControl(actions,issued),stream,true);
            foreach(var call in new[]{c,d}){
                int seq=call.I("CallSequence");
                if(seq!=46 || mode!="unverified")tr.transitProviders.Add(seq);
                tr.mixedChecks.Add(new(seq,1,"Fixture",true,true,true,true,seq!=41 || mode!="unsigned"));
                tr.envelopes.Add(new(seq,1,61,call.I("Round"),true,true,true,seq!=46 || mode!="xs",
                    call.I("PromptTokens"),1));
            }
            string Register(int frame,int position,int? goal)
            {
                bool right=frame==25;
                int unit=mode=="roster" && right?55:45;
                var actual=D(new{Seat=1,Frame=frame+1,TravelReadback=1,RouteTimeReadback=1,
                    Armies=new[]{new{Id=44,Column=position%10,Row=position/10,Units=new[]{unit}}},
                    Travel=new[]{new{Id=44,Viewer=1,Column=position%10,Row=position/10,Active=goal.HasValue,
                        Destination=goal,FinalNodeTurn=goal.HasValue?(int?)3:null,ActionStart=goal.HasValue?(int?)0:null,
                        Units=new[]{new{Id=unit,Movement=right?250:500}}}}});
                var snapshot=D(new{Turn=61,Frame=frame,Game="g",Load=mode=="native-load" && right?"other":"l",
                    Tiles=60,Revision=0,One=1000,DetailSchema=3,EconomicReadback=1,BilateralReadback=1,
                    CommandReadback=1,TravelReadback=1,BeganUtc=When(right && mode=="overlap"?20:frame-2),
                    Utc=When(frame-1),RouteTimeReadback=1,Seats=new[]{new{Seat=1,IsAlive=true,Simulation=actual,
                        OwnArmies=new[]{new{Id=44,TileIndex=position,TargetTile=goal??-1,
                            RouteTurn=right && mode=="native-counter"?8:goal.HasValue?2:-1,
                            Members=new[]{new{Id=unit,MovementRaw=right?(mode=="native-mp"?249:250):500}}}}}}});
                string hash=Digest("page"+frame);
                tr.directByView[hash]=new(61,1,frame,10,6,1000,actual,Digest(actual.GetRawText()),snapshot);
                tr.observationProof[hash]=new(61,1,frame,right && mode=="not-asof"?"Later":"AsOf",
                    true,0,right && mode=="conflict"?1:0,0,right && mode=="excluded"?1:0);
                tr.transitClocks[hash]=new("111","0.6.20",true,frame,DateTimeOffset.UnixEpoch.AddSeconds(frame));
                return hash;
            }
            string start=Register(20,11,more?18:null);
            string finish=Register(25,mode=="at-goal"?18:12,mode=="off-route"?null:mode=="another-goal"?17:18);
            var result=new Outcome(61,1,9,41,0,kind,toolName,25,"Match",more?"Match":"InTransit",
                "Match","FullBody",true,1,1,0,20,tr.observationProof[start],tr.observationProof[finish]);
            var proof=new TargetAssessment(result.State,more?"OwnRouteContinuationAndMovement":"ConfirmedRouteOnly",
                start,finish,tr.directByView[start].NativeSha256,tr.directByView[finish].NativeSha256);
            if(more)proof=proof with{ExistingMarch=[new("44","Continue",11,18,18,12,"Active",mode=="generic"?null:"OwnRouteDetails")]};
            tr.attemptLinks[command]=[new(41,0,1,Digest(key),mode=="short"?"LastBatch":"ExactToolBody")];
            tr.byAction[(61,1,id)]=[result];tr.directTargets.Add((result,proof));
            if(more){
                tr.JoinReader(tool,c,d,stream,issued,next);
                if(mode!="no-site")tr.NoteSiteRecipient(tool,c,d,stream,issued,next);
            }else tr.transitProofs[proof]=new(1,Digest(id),Digest(key),new("44",11,12,18,1,"Selected"),
                new(41,mode=="wrong-receiver"?44:46,10,2,true,Digest(id),Digest(key)),mode!="no-warning");
            if(!more && mode!="absent-window")
                tr.NoteMovePost(tool,proof,tr.transitProofs[proof].Leg!,Projection(false,false),Projection(true,false));
            void Bind()=>tr.NoteTransitRelease(c,d,source,next,stream,issued,old.ToHashSet(StringComparer.Ordinal),new());
            Bind();
            if(mode=="twice")Bind();
            var priorCards=D(tr.RouteOfferCards());
            var report=D(tr.MoveSegmentReport());
            if(mode=="legacy" || mode=="" && high && !mount && !more){
                C(priorCards.List("Rows").ToArray() is [var card] && card.I("SignedChars")==523 &&
                    card.I("UncheckedTailChars")==348 && card.I("Receiver")==46 && card.I("Slot")==2 &&
                    card.S("Menu")=="UpkeepNotShown" && D(tr.RouteOfferCards()).GetRawText()==priorCards.GetRawText(),
                    "v2-unchanged-"+(mode==""?"stamped":mode));
            }
            if(mode=="" && high)C(!tr.routeReleases.ContainsKey(tool),"budget-no-legacy-exact"+(more?"-more":"-move")+(mount?"-menu":""));
            if(mode=="" && !high && !mount)C(tr.routeReleases.ContainsKey(tool),"plain-clock-unchanged");
            if(mode=="legacy")C(report.I("Observed")==0,"old-ledger-no-synthetic-stamp");
            if(report.I("Bound")==0)return false;
            if(mode!="" && mode!="below")return true;
            return report.I("Bound")==1 && report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 &&
                report.I("HistoricalChanges")==0 && report.I("ArrivalCredit")==0 && report.List("Rows").ToArray() is [var only] &&
                only.S("Status")=="BoundActiveOffGoal" && only.I("Receiver")==46 && only.At("Detail.Source").D()==41 &&
                only.At("Detail.Frame").D()==25 && only.At("Detail.Observation").D()==25 &&
                only.At("Detail.Slot").D()==2 && only.At("Detail.Count").D()==2 &&
                only.At("Detail.SignedChars").D()==body.Length && only.At("Detail.ExternalChars").D()==addition.Length+70+(high?278:0) &&
                !report.GetRawText().Contains(key,StringComparison.Ordinal) && !report.GetRawText().Contains("SUCCESS:",StringComparison.Ordinal);
        }
        C(sent.Length==523 && tick.Length==70 && warning.Length==278,"fixture-size");
        C(Case("",true),"523-plus-348");
        C(Case("",true,true),"palette-clock-budget");
        C(Case("",true,false,true),"continuation");
        C(Case(""),"clock-only");
        C(Case("below"),"below-budget");
        foreach(string why in new[]{"changed","duplicate","missing","legacy"})C(!Case(why,true),"high-"+why);
        foreach(string why in new[]{"no-site","generic","origins"})C(!Case(why,false,false,true),"continue-"+why);
        foreach(string why in new[]{"menu","menu-bytes","menu-fields"})C(!Case(why,false,true),why);
        foreach(string why in new[]{"selection","removed","stale-target","wrong-key","engagement","later-order","absent-window","native-counter","native-mp",
            "vm","option","actor","target","preflight","path","no-post","rejected","other-id",
            "load","slot","dispatch","clock-o","clock-utc","ticket","previous","index","echo","rewrite","sibling",
            "swallow","extra","forged","expired","actor-clock","round-clock","line-end","not-final","swapped",
            "raw","lower","wrong-seq","numeric","encoded","shift","source-size","estimate","source-cap","cross-digest",
            "transport","r-gap","ci-gap","phase","seat","next-turn","output","actual","wire-fit","history-fit","retry",
            "receiver-digest","wrong-menu","gap","reuse","unverified","unsigned","xs","roster","native-load","overlap",
            "not-asof","conflict","excluded","at-goal","off-route","another-goal","short","wrong-receiver","no-warning","twice"})
            C(!Case(why),why);
        foreach(string field in new[]{"Schema","Turn","Seat","Round","Source","Receiver","Slot","Count","Frame","Observation",
            "CaptureTicks","ScopeSha","ActionSha","ReceiptSha","ToolDigest","Prior","Next","Body","Menu","Clock","Advisory",
            "Delivered","JsonValueBytes","Prior.Bytes","Prior.Actual","Prior.Estimate","Prior.Limit","Next.RequestSha","Next.Window",
            "Next.Reserve","Body.Sha256","Clock.Utf8Bytes","Delivered.Chars"})
            C(!Case("stamp."+field),"require-"+field);
    }
}
