using J = System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void RetreatingRouteControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J command,J ticket,Check[] facts)
    {
        void Test(bool ok,string name)=>check(ok,"RetreatingRoute."+name);
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        string Clock(int f,int offset=0)=>DateTimeOffset.UnixEpoch.AddMilliseconds(f*1000+offset).ToString("O");
        const string receipt="a1234567890123456789012345678901";
        J Probe(string label)
        {
            J View(bool later)=>edit(later?w.After:w.Before,n=>{
                var side=n["Military"]!;var a=side["OwnArmies"]![0]!;
                side["OwnArmiesTotalCount"]=1;side["VisibleForeignArmies"]=new JsonArray();side["OwnSquadrons"]=new JsonArray();
                a["IsRetreating"]=true;a["IsLocked"]=false;a["State"]="Idle";
                a["ViewerBattleSlot"]=null;a["NativeBattleIndex"]=null;
                a["GoToDestinationTurn"]=later?(int?)2:null;
                a["Units"]![0]!["MovementRatio"]=later?0:1;
                a["Units"]![0]!["MovementRatioExact"]=later?0:1;
                int tile=later?13:11;
                a["TileIndex"]=tile;a["Column"]=tile%10;
                n["Map"]!["ExploredTileCount"]=4;
                n["Map"]!["ExploredHexTiles"]=JsonSerializer.SerializeToNode(new[]{11,12,13,18}.Select(x=>
                    new{TileIndex=x,Column=x%10,Row=1,VisibilityState="LiveVisible",VisibleArmyGuid=!later&&x==11?44:0}).ToArray());
                if(later){
                    var hex=n["Map"]!["ExploredHexTiles"]!;
                    switch(label){
                        case "not-retreating":a["IsRetreating"]=false;break;
                        case "unknown":a["IsRetreating"]=null;break;
                        case "locked":a["IsLocked"]=true;break;
                        case "battle":a["ViewerBattleSlot"]=0;break;
                        case "resumable":a["OwnCondition"]!["CanFurtherGoToAction"]=true;break;
                        case "timer":a["GoToDestinationTurn"]=3;break;
                        case "army":a["ArmyGuid"]=99;break;
                        case "roster":a["Units"]![0]!["UnitGuid"]=88;break;
                        case "positive-mp":a["Units"]![0]!["MovementRatioExact"]=0.5m;break;
                        case "speed":a["MovementSpeed"]=5;break;
                        case "named-marker":hex[2]!["VisibleArmyGuid"]=44;break;
                        case "other-marker":hex[2]!["VisibleArmyGuid"]=77;break;
                        case "missing-marker":hex[2]!.AsObject().Remove("VisibleArmyGuid");break;
                        case "string-marker":hex[2]!["VisibleArmyGuid"]="0";break;
                        case "elsewhere":hex[0]!["VisibleArmyGuid"]=44;break;
                        case "fog":hex[3]!["VisibilityState"]="ExploredFogged";break;
                        case "foreign":side["VisibleForeignArmies"]=JsonSerializer.SerializeToNode(new[]{new{ArmyGuid=66,TileIndex=13}});break;
                        case "shared":side["OwnSquadrons"]=JsonSerializer.SerializeToNode(new[]{new{Units=new[]{new{UnitGuid=45}}}});break;
                    }
                }else if(label=="old-no-flag")a["IsRetreating"]=false;
            });
            var initial=View(false);var last=View(true);
            var series=new[]{(20,11),(22,12),(25,13)};
            var points=series.Select(p=>new{Frame=p.Item1,Observation=p.Item1,CapturedAtUtc=Clock(p.Item1),Tile=p.Item2}).ToArray();
            string mask=Convert.ToBase64String(Enumerable.Repeat((byte)255,8).ToArray());
            J Sample(int frame,int tile){
                bool active=frame>20;int mp=frame==20?1000:frame==22?500:0;
                var raw=Data(new{Turn=8,Frame=frame,Game="g",Load="l",Tiles=60,Revision=0,DetailSchema=3,One=1000,
                    EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1,RouteTimeReadback=1,
                    BeganUtc=Clock(frame,-300),Utc=Clock(frame,-100),
                    Seats=new[]{new{Seat=1,IsAlive=true,VisibleMask=mask,ExploredMask=mask,
                        OwnArmies=new[]{new{Id=44,TileIndex=tile,TargetTile=active?18:-1,RouteTurn=active?2:-1,
                            Members=new[]{new{Id=45,MovementRaw=mp}}}},
                        Simulation=new{Seat=1,Frame=frame+1,RouteTimeReadback=1,TravelReadback=1,
                        Armies=new[]{new{Id=44,Column=tile%10,Row=1,Units=new[]{45}}},
                        Travel=new[]{new{Id=44,Viewer=1,Column=tile%10,Row=1,Active=active,Destination=active?(int?)18:null,
                            FinalNodeTurn=active?(int?)3:null,ActionStart=active?(int?)0:null,Units=new[]{new{Id=45,Movement=mp}}}}}}}});
                return edit(raw,n=>{
                    var seat=n["Seats"]![0]!;var sim=seat["Simulation"]!;
                    if(frame==22)switch(label){
                        case "overlap":n["Utc"]=Clock(frame,20);break;
                        case "earlier":n["BeganUtc"]=Clock(20);break;
                        case "wrong-load":n["Load"]="l2";break;
                        case "other-seat":seat["Seat"]=2;break;
                        case "no-mask":seat["VisibleMask"]="AA==";break;
                        case "no-travel":sim["TravelReadback"]=0;break;
                        case "missing-mp":seat["OwnArmies"]![0]!["Members"]![0]!.AsObject().Remove("MovementRaw");break;
                        case "wrong-mp":sim["Travel"]![0]!["Units"]![0]!["Movement"]=501;break;
                        case "foreign-id":sim["Armies"]![0]!["Units"]![0]=90;break;
                        case "unseen-step":sim["Travel"]![0]!["Column"]=4;break;
                        case "same-tick":sim["Frame"]=22;break;
                    }
                    if(frame==25)switch(label){
                        case "wrong-counter":seat["OwnArmies"]![0]!["RouteTurn"]=3;break;
                        case "start":sim["Travel"]![0]!["ActionStart"]=1;break;
                        case "last-node":sim["Travel"]![0]!["FinalNodeTurn"]=2;break;
                        case "invalid-last":sim["Travel"]![0]!["FinalNodeTurn"]=32768;break;
                        case "version":sim["RouteTimeReadback"]=0;break;
                        case "zero-missing":seat["OwnArmies"]![0]!["Members"]![0]!["MovementRaw"]=null;break;
                    }
                });
            }
            string header="Army `44` now at `(3,1)` in Terr#3 (MP=`0.0/4.0` (`0%`) [Observed MP 4 -> 0. Base terrain costs alone may differ from the actual path. Check map_route before movement.], MultiTurnGoTo=`(8,1)`, NewlyRevealedHexes=`+0`, LiveCuriosityPins=`0`) Destination (8,1) remains active. Arrival is unconfirmed. Read your army again before issuing another order.";
            const string note=" At F25 your roster shows IsRetreating=true and GoTo active. No army flag on the reported tile. Recheck map_hex(x=3,y=1) before targeting."+
                " Next turn check position and continue_routes in view_panel(tab=\"military\"). DestinationTurn alone cannot confirm progress.";
            header+=label switch{
                "future"=>note,"repeat"=>note+note,"wrong-place"=>note.Replace("x=3","x=2"),
                "earlier-note"=>note.Replace("F25","F22"),"unrelated"=>" Other","regular"=>TransitMapNote,_=>""};
            if(label=="cost")header=header.Replace("4 -> 0","3 -> 0");
            if(label=="other-label")header=header.Replace("Terr#3","Terr#4");
            string vm=header+"\nObserved army 44 positions in T8 (sampled, steps between frames may be missing) F20 (1,1) -> F22 (2,1) -> F25 (3,1)."+
                "\nOwn order 44 | F20 (1,1) MP 4/4, no prior target | F25 (3,1) MP 0/4 | selected (8,1) active. Arrival unconfirmed. Continue action unavailable now.";
            string body="SUCCESS: "+vm;
            var order=edit(command,n=>{
                n["ReceiptId"]=receipt;n["SubPhaseIndex"]=1;n["SubPhase"]=4;n["PhaseKind"]="Interactive";
                n["PathResultStatus"]=label=="path"?"Failed":"Success";
                n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());
                n["VerificationMessage"]=label=="detached"?vm+"!":vm;});
            var action=w with{Before=initial,After=last,Phase=1,Body=body,Primary=order};
            var tool=edit(ticket,n=>{
                n["ReceiptId"]=receipt;n["IsEndTurnGate"]=false;
                var d=n["Delivery"]!;
                d["BodyChars"]=body.Length;d["BodySha256"]=Digest(label=="tamper"?body+"x":body);
                d["March"]=JsonSerializer.SerializeToNode(new{Viewer=1,Turn=8,Army=44,Width=10,Height=6,
                    Target=18,Horizon=2,Scope=Digest(Digest("g")+Digest("l")),Selection=Digest(w.Args.GetRawText()),Order=Digest("m"),
                    Roster=Digest("45"),Positions=points});
                if(label=="selection")d["March"]!["Selection"]=Digest("another");
                if(label=="time")d["ReturnedObservation"]=24;
                if(label=="no-trace")d.AsObject().Remove("March");
                if(label=="step")d["March"]!["Positions"]![1]!["Tile"]=11;});
            J Call(int sequence,int round)=>Data(new{Turn=8,EmpireIndex=1,Round=round,PhaseKind="Interactive",CallSequence=sequence,
                CallIndexWithinTurn=round,SubPhaseIndex=1,SubPhase=1,FinishReason="tool_calls",Succeeded=true,
                ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
                RequestedModel="fixture",ServedModel="fixture",OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1,
                ReturnedToolDigests=new[]{ToolDigest("m","move_army",tool.S("ArgumentsJson"))}});
            var call=Call(41,4);var next=Call(46,label=="turn-gap"?6:5);
            var tr=new Trial(new TransitControl([order],[tool]),[call,next],true);
            var link=new DeliveryLink(41,0,1,Digest(receipt),"ExactToolBody");
            tr.attemptLinks[order]=[link];
            tr.transitProviders.UnionWith([41,46]);
            tr.mixedChecks.Add(new(41,1,"Fixture",true,true,true,true,label!="sender"));
            tr.mixedChecks.Add(new(46,1,"Fixture",true,true,true,true,label!="receiver"));
            tr.transitEchoes[tool]=new(41,46,5,1,true,Digest("m"),Digest(receipt));
            var msg=Data(new{messages=new object[]{
                new{role="assistant",tool_calls=new[]{new{id="m",type="function",function=new{name="move_army",arguments=tool.S("ArgumentsJson")}}}},
                new{role="tool",tool_call_id="m",content=label=="appended"?body+"X":body}}});
            void Echo()=>tr.NoteTransitRelease(call,next,default,msg,[call,next],[tool],new(){"move_army"},[]);
            if(label!="last")Echo();
            if(label=="duplicate")Echo();
            foreach(var (f,tile) in series){
                var shot=Sample(f,tile);
                if(f!=22 || label!="lost-sample")tr.RegisterSample(shot);
                if(f==22)continue;
                string hash=Digest("v"+f);
                var sim=shot.List("Seats").Single().P("Simulation");
                tr.directByView[hash]=new(8,1,f,10,6,1000,sim,Digest(sim.GetRawText()),shot);
                tr.observationProof[hash]=new(8,1,f,"AsOf",true,0,0,0,label=="excluded"?1:0);
                tr.transitClocks[hash]=new("111","0.6.20",true,f,DateTimeOffset.UnixEpoch.AddSeconds(f));
            }
            var u=Digest("v20");var v=Digest("v25");
            var o=new Outcome(8,1,4,41,0,"move_army","move_army",25,"Match","InTransit","Match","FullBody",
                true,1,1,0,20,tr.observationProof[u],tr.observationProof[v]);
            var proof=new TargetAssessment("InTransit","ConfirmedRouteOnly",u,v,
                tr.directByView[u].NativeSha256,tr.directByView[v].NativeSha256);
            tr.byAction[(8,1,"m")]=[o];tr.directTargets.Add((o,proof));
            tr.checks.AddRange(facts);
            if(label!="unrated")tr.checks.Add(new("FeedbackFacts",8,1,4,25,"move_army.PositionReadings","Match","1","1"));
            int originalCount=tr.checks.Count;
            tr.RecordTransit(action,order,tool,proof,0);
            string old=Data(tr.TransitReceiptLinks()).GetRawText();
            var result=Data(tr.RetreatingMoveReport());
            if(tr.checks.Count!=originalCount || tr.timings.Count!=0 || old!=Data(tr.TransitReceiptLinks()).GetRawText() ||
                tr.Specific(o) || ConfirmedTarget((o,proof)) || !result.B("DiagnosticOnly") ||
                result.I("ScoreCredit")!=0 || result.I("HistoricalChanges")!=0)
                throw new InvalidDataException("RetreatingRoute.ChangedHistory");
            return result;
        }
        foreach(string k in new[]{"legacy","future"}){
            var r=Probe(k);
            Test(r.List("Rows").ToArray() is [var x] && x.I("Call")==41 && x.I("Receiver")==46 &&
                x.S("Caution")==(k=="legacy"?"AbsentInSignedBody":"ExactScopedCaution") &&
                x.List("Points").Select(z=>z.I("Tile")).SequenceEqual([11,12,13]) &&
                x.List("Points").Select(z=>z.I("MinMovementRaw")).SequenceEqual([1000,500,0]) &&
                x.I("FinalNodeTurn")==3 && x.I("ActionStart")==0 && x.I("DestinationTurn")==2 &&
                x.B("FullBodyReceived") && !x.B("OriginalSpecificFeedback") && !x.B("ArrivalVerified") &&
                !x.B("NativeRetreatVerified"),k);
        }
        foreach(string k in new[]{"not-retreating","unknown","old-no-flag","locked","battle","resumable","timer","army",
            "roster","positive-mp","speed","named-marker","other-marker","missing-marker","string-marker","elsewhere",
            "fog","foreign","shared","overlap","earlier","wrong-load","other-seat","no-mask","no-travel","missing-mp",
            "wrong-mp","foreign-id","unseen-step","same-tick","wrong-counter","start","last-node","invalid-last",
            "version","zero-missing","repeat","wrong-place","earlier-note","unrelated","regular","cost","other-label",
            "path","detached","tamper","selection","time","no-trace","step","turn-gap","sender","receiver",
            "appended","last","duplicate","lost-sample","excluded","unrated"})
            Test(!Probe(k).List("Rows").Any(),k);
    }
}
