using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record PairedFixture(J Root);
    private Trial(PairedFixture data)
    {
        path=output=id="";game="g";load="l";m=default;live=preparation=false;
        calls=data.Root.List("Calls").ToArray();tools=data.Root.List("Tools").ToArray();
        orders=data.Root.List("Orders").ToArray();views=data.Root.List("Index").ToArray();
    }

    static void PairedControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool ok,string id)=>check(ok,"PairedMove."+id);
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        string Time(int frame,int offset=0)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).AddTicks(offset).ToString("O");
        J Example(bool overlap)
        {
            int[] ids=[100,200];int[][] members=[[101,102],[201]];
            int[][] tiles=[[8,19],[10,19],[10,20]];int[][] mp=[[1000,500],[200,500],[200,0]];
            int[] frames=[10,12,14];
            J Shot(int i){
                object Army(int k){
                    int tile=tiles[i][k];decimal ratio=mp[i][k]/1000m;
                    return new{ArmyGuid=ids[k],OwnerEmpireIndex=2,State="Idle",TileIndex=tile,Column=tile%7,Row=tile/7,
                        TerritoryIndex=2,GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,
                        IsAutoExplore=false,IsRetreating=false,UnitsTotalCount=members[k].Length,
                        OwnCondition=new{HasGoToAction=false,OwnRosterVerified=true,CanFurtherGoToAction=false,IsLockedByBattle=false},
                        Units=members[k].Select(x=>new{UnitGuid=x,MovementRatio=ratio,MovementRatioExact=ratio})};
                }
                return Data(new{Meta=new{GameId="g",LoadId="l",WorldWidth=7,WorldHeight=5,IsAlive=true,EmpireGuid=22,
                    WorldWrap=true,WorldSeed=(int?)null,BridgeVersion="0.6.20",Turn=3,EmpireIndex=2,SandboxFrame=frames[i],
                    SeatObservationSequence=frames[i]+1,CapturedAtUtc=Time(frames[i])},UnavailableSections=Array.Empty<int>(),
                    Military=new{OwnArmies=new[]{Army(0),Army(1)},OwnSquadrons=Array.Empty<int>(),VisibleForeignArmies=Array.Empty<int>()},
                    Map=new{ExploredTileCount=35,HexTilesIncluded=true,ExploredHexTiles=Enumerable.Range(0,35).Select(x=>new{
                      TileIndex=x,Column=x%7,Row=x/7,VisibleArmyGuid=x==8&&i==0?100:x==19&&i<2?200:0,VisibilityState="LiveVisible"})}});
            }
            J Sample(int i,int frame,int begin,int end,int revision=0){
                int[] at=frame==11?[9,19]:tiles[i];int[] range=[0,1];byte[] mask=[255,255,255,255,7];
                var seat=new{Seat=2,FixtureRevision=revision,VisibleMask=mask,ExploredMask=mask,
                    OwnArmies=range.Select(k=>new{Id=ids[k],TileIndex=at[k],State="Idle",
                        Members=members[k].Select(x=>new{Id=x,MovementRaw=mp[i][k]})}),
                    Simulation=new{Seat=2,Frame=frame+1,TravelReadback=1,
                        Armies=range.Select(k=>new{Id=ids[k],Column=at[k]%7,Row=at[k]/7,State="Idle",Units=members[k]}),
                        Travel=range.Select(k=>new{Id=ids[k],Viewer=2,Column=at[k]%7,Row=at[k]/7,Active=false,Destination=(int?)null,
                            Units=members[k].Select(x=>new{Id=x,Movement=mp[i][k]})})}};
                return Data(new{Game="g",Load="l",One=1000,Turn=3,Frame=frame,Revision=revision,BeganUtc=Time(frame,begin),
                    Utc=Time(frame,end),TravelReadback=1,CommandReadback=1,BilateralReadback=1,EconomicReadback=1,DetailSchema=3,
                    Tiles=35,Seats=new[]{seat}});
            }
            var shots=new[]{Shot(0),Shot(1),Shot(2)};var index=new List<J>();var actions=new List<J>();
            var tools=new List<J>();var echoes=new List<J>();var results=new List<J>();var hashes=new List<string>();
            for(int k=0;k<2;k++){
                string cmd="call"+k,receipt=(k+1).ToString("x32");int f=frames[k],g=frames[k+1],tile=tiles[k+1][k];
                string arg=Data(new{armyId=ids[k].ToString(),x=tile%7,y=tile/7,maxTurns=1}).GetRawText();
                var p=new{armyGuid=ids[k].ToString(),tileIndex=tile.ToString(),maxTurns="1"};
                int[] route=k==0?[8,9,10]:[19,20];
                var points=route.Select((x,n)=>new{Tile=x,Frame=n==0?f:n==route.Length-1?g:11}).Select(u=>new{
                     u.Tile,u.Frame,Observation=u.Frame+1,CapturedAtUtc=Time(u.Frame)}).ToArray();
                var march=new{Viewer=2,Army=ids[k],Turn=3,Width=7,Height=5,Target=tile,Horizon=1,Scope=Digest(Digest("g")+Digest("l")),
                    Roster=Digest(string.Join(",",members[k])),Selection=Digest(arg),Order=Digest(cmd),Positions=points};
                string source=$"Army `{ids[k]}` now at `({tile%7},{tile/7})` in Terr#2 (MP={(k==0?"20%":"0%")}, NewlyRevealedHexes=`+0`, "+
                    $"LiveCuriosityPins=`0`, MultiTurnGoTo=`None`). F{g} | {GapAnchor}{ids[k]} at ({tile%7},{tile/7}), {GapCaution}{GapRefresh}\n"+
                    $"Observed army {ids[k]} positions in T3 (sampled, steps between frames may be missing) "+
                    string.Join(" -> ",points.Select(x=>$"F{x.Frame} ({x.Tile%7},{x.Tile/7})"))+".";
                string text="SUCCESS: "+source;
                var del=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),March=march,InputFrame=f,ReturnedFrame=g,
                    InputObservation=f+1,ReturnedObservation=g+1,InputCapturedAtUtc=Time(f),ReturnedCapturedAtUtc=Time(g)};
                var obs=new{Turn=3,EmpireIndex=2,GameId="g",LoadId="l",InputFrame=f,ReturnedFrame=g,ActionIds=new[]{cmd}};
                tools.Add(Data(new{Turn=3,EmpireIndex=2,Round=2,ProviderCallSequence=6,ToolCallId=cmd,ToolName="move_army",
                    ArgumentsJson=arg,Succeeded=true,OrderRows=1,VerifiedActions=1,ReceiptId=receipt,IsEndTurnGate=false,
                    PendingVerification=false,Delivery=del,Observation=obs,StateDiffSummary=FirstAlertLine(text)}));
                actions.Add(Data(new{Turn=3,EmpireIndex=2,Round=2,SubPhaseIndex=1,SubPhase=2,PhaseKind="Interactive",ToolCallId=cmd,
                    ActionId=cmd,ReceiptId=receipt,ActionType="move_army",OrderType="OrderGoTo",Outcome="Applied",OutcomeKind=1,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,IsTimeout=false,Succeeded=true,
                    EngineFailureFlags=Array.Empty<int>(),FailureCode=(string?)null,Parameters=p,VerificationMessage=source,PathResultStatus="Success"}));
                foreach(int j in new[]{0,1})index.Add(Data(new{Seq=1+2*k+j,ActionId=cmd,SandboxFrame=frames[k+j],
                    Stage=j==0?"pre_action":"post_settle",Sha256=Digest(shots[k+j].GetRawText())}));
                hashes.Add(ToolDigest(cmd,"move_army",arg));
                echoes.Add(Data(new{id=cmd,type="function",function=new{name="move_army",arguments=arg}}));
                results.Add(Data(new{role="tool",tool_call_id=cmd,content=text}));
            }
            var messages=results.Prepend(Data(new{role="assistant",tool_calls=echoes})).ToArray();
            var calls=new[]{0,1}.Select(k=>new{Turn=3,EmpireIndex=2,Round=2+k,SubPhaseIndex=1,PhaseKind="Interactive",
                CallIndexWithinTurn=2+k,CallSequence=6+4*k,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
                StreamRequested=false,WireMatches=true,SseChunkCount=0,ServedModel="fixture",RequestedModel="fixture",
                RequestSha256=Digest(k.ToString())});
            var samples=new List<J>{Sample(0,10,-800000,-610000)};
            if(overlap)samples.Add(Sample(0,10,-400000,-100000,1));
            samples.Add(Sample(0,11,-300000,-50000));
            samples.Add(Sample(1,12,overlap?-127247:54304,overlap?31861:221912));
            samples.Add(Sample(2,14,-500000,-250000));
            return Data(new{Calls=calls,Tools=tools,Orders=actions,Index=index,Views=shots,Request=new{messages},Hashes=hashes,Samples=samples});
        }

        MoveWindow? Run(J data,string tweak="")
        {
            var q=new Trial(new PairedFixture(data));var all=data.List("Views").ToArray();var request=data.P("Request");
            var issued=q.ArrivalContext(q.calls[0],q.calls[1],q.tools,request,data.List("Hashes").Select(x=>x.Value()).ToArray(),
                ["move_army"],tweak=="reuse"?["call1"]:[]);
            if(issued==null)return null;
            foreach(var sample in data.List("Samples"))if(!q.RegisterSample(sample))return null;
            if(tweak=="ambiguous")q.revisions[(3,12)].Add(q.revisions[(3,12)][0]);
            foreach(int i in new[]{0,2}){
                var meta=all[i].P("Meta");int frame=meta.I("SandboxFrame");
                if(!q.revisions.TryGetValue((3,frame),out var options))return null;
                int revision=RevisionFor(options,Stamp(meta,"CapturedAtUtc"));
                if(revision<0 || tweak=="without" && i==2)continue;
                var sample=options[tweak=="cherry" && i==0?0:revision];
                var sim=sample.List("Seats").First().P("Simulation");
                q.RegisterDirect(sample,sim,meta,q.views[i==0?0:3].S("Sha256"),3,2,frame,1000,"AsOf");
            }
            for(int k=0;k<2;k++){
                var row=q.tools[k];var order=q.orders[k];var pre=q.views[2*k];var post=q.views[2*k+1];
                string body=request.List("messages").ElementAt(k+1).S("content");
                int n=post.I("SandboxFrame");var w=new ActionWitness(3,2,1,2,n,"move_army","OrderGoTo",order.P("Parameters"),
                    Parse(row.S("ArgumentsJson")),all[k],all[k+1],body,null){Primary=order};
                int start=q.checks.Count;q.RememberAttempt(order,row,1,0,1,body,null);
                q.CheckValue("ActionFrames",3,2,2,n,"move_army","1","1");
                q.CheckValue("ExecutionPair",3,2,2,n,"move_army","1","1",tweak=="execution"?"Mismatch":"Match");
                q.CheckValue("OrderReceipt",3,2,2,-1,"move_army","1","1");
                q.CheckValue("OrderReceipt",3,2,2,n,"move_army.Execution","1","1");
                q.CompareEffects(w,row,pre);q.CheckMarch(w,row);
                if(tweak=="receipt")q.CheckValue("FeedbackFacts",3,2,2,n,"move_army.Army","1","2");
                var old=new TargetAssessment("Unavailable",tweak=="scored"?"ArmyArrival":"NoScopedSimulationPair",
                    pre.S("Sha256"),post.S("Sha256"));
                int count=q.checks.Count,clocks=q.timings.Count;
                q.KeepArrival(issued,w,row,order,pre,post,old,start);
                if(q.checks.Count!=count || q.timings.Count!=clocks)throw new InvalidDataException("PairedMove.side-effects");
            }
            if(issued.Legs is not [var a,var b])return null;
            if(tweak=="same")b=b with{Army=a.Army};
            if(tweak=="slot")b=b with{Slot=3};
            if(tweak=="ledger")b=b with{Index=7};
            if(tweak=="body")b=b with{Before=all[0]};
            if(tweak=="clock")b=b with{BeforeClock="Match"};
            if(tweak=="other")b=b with{BeforeClock="SamplingOverlap"};
            if(tweak=="mid-direct")q.directByView[a.AfterHash]=q.directByView[a.BeforeHash];
            var oldCount=(q.directByView.Count,q.checks.Count,q.timings.Count);
            var report=q.PairedWindow(issued,a,b);
            if(oldCount!=(q.directByView.Count,q.checks.Count,q.timings.Count) || q.outcomes.Count!=0 || q.directTargets.Count!=0)
                throw new InvalidDataException("PairedMove.side-effects");
            return report;
        }
        J late=Example(false),overlap=Example(true);
        var row=Run(late);var prior=Run(overlap);
        Test(row is {MiddleClock:"AfterCapture",Call:6,Received:10,BeginMs:5.4304m,EndMs:22.1912m,Revisions:[0,0,0]},"after");
        Test(prior is {MiddleClock:"SamplingOverlap",BeginMs:-12.7247m,EndMs:3.1861m,Revisions:[1,0,0]},"overlap");
        Test(row?.First is {Tiles:[8,10,10],Goal:10,Points:3,ClockedPoints:2,MpSpentMembers:2,
            Markers:["OwnArmy","ExplicitZero","ExplicitZero"],ReceiptMarker:"ExactCautionText"},"first");
        Test(row?.Second is {Tiles:[19,19,20],Goal:20,Points:2,ClockedPoints:1,MpSpentMembers:1,
            Markers:["OwnArmy","OwnArmy","ExplicitZero"],ReceiptMarker:"ExactCautionText"},"second");
        foreach(string bad in new[]{"reuse","ambiguous","cherry","without","execution","receipt","scored","same","slot",
            "ledger","body","clock","other","mid-direct"})Test(Run(bad=="cherry"?overlap:late,bad)==null,bad);
        void Reject(string label,Action<JsonNode> change)=>Test(Run(edit(late,change))==null,label);
        JsonNode Side(JsonNode x,int i)=>x["Samples"]![i==0?0:i+1]!["Seats"]![0]!;
        JsonNode Travel(JsonNode x,int i,int k)=>Side(x,i)["Simulation"]!["Travel"]![k]!;
        JsonNode Native(JsonNode x,int i,int k)=>Side(x,i)["Simulation"]!["Armies"]![k]!;
        JsonNode Entry(JsonNode x,int i,int k)=>Side(x,i)["OwnArmies"]![k]!;
        JsonNode View(JsonNode x,int i)=>x["Views"]![i]!;
        JsonNode Own(JsonNode x,int i,int k)=>View(x,i)["Military"]!["OwnArmies"]![k]!;
        JsonNode Cell(JsonNode x,int i,int tile)=>View(x,i)["Map"]!["ExploredHexTiles"]![tile]!;
        void AllMp(JsonNode x,int i,int k,int u,int value){
            decimal p=value/1000m;var member=Own(x,i,k)["Units"]![u]!;
            member["MovementRatioExact"]=p;member["MovementRatio"]=p;
            Travel(x,i,k)["Units"]![u]!["Movement"]=value;
            Entry(x,i,k)["Members"]![u]!["MovementRaw"]=value;
        }
        void OtherMove(JsonNode x,int i,int k,int old,int tile){
            foreach(var obj in new[]{Own(x,i,k),Native(x,i,k),Travel(x,i,k)}){
                obj["Column"]=tile%7;obj["Row"]=tile/7;
            }
            Own(x,i,k)["TileIndex"]=tile;Entry(x,i,k)["TileIndex"]=tile;
            Cell(x,i,old)["VisibleArmyGuid"]=0;Cell(x,i,tile)["VisibleArmyGuid"]=k==0?100:200;
        }
        Reject("idle-before-moves",x=>OtherMove(x,0,1,19,18));
        Reject("idle-after-moves",x=>OtherMove(x,2,0,10,11));
        Reject("idle-before-spends",x=>AllMp(x,0,1,0,600));
        Reject("idle-after-spends",x=>AllMp(x,2,0,0,100));
        Reject("spends-nothing",x=>{AllMp(x,0,0,0,200);AllMp(x,0,0,1,200);});
        Reject("one-increases",x=>AllMp(x,0,0,1,50));
        Reject("negative",x=>AllMp(x,2,1,0,-1));
        Reject("too-much",x=>AllMp(x,0,0,1,1001));
        Reject("old-destination",x=>Own(x,0,1)["GoToDestinationTileIndex"]=20);
        Reject("still-active",x=>Travel(x,2,0)["Active"]=true);
        Reject("unbound-own",x=>Own(x,1,1)["OwnCondition"]!["OwnRosterVerified"]=false);
        Reject("different-member",x=>Own(x,1,0)["Units"]![1]!["UnitGuid"]=2001);
        Reject("member-recycled",x=>{
            Own(x,2,0)["Units"]![0]!["UnitGuid"]=307;Entry(x,2,0)["Members"]![0]!["Id"]=307;
            Travel(x,2,0)["Units"]![0]!["Id"]=307;Native(x,2,0)["Units"]![0]=307;});
        Reject("other-visible",x=>View(x,1)["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{{"TileIndex",19}}));
        Reject("cross-squadron",x=>View(x,1)["Military"]!["OwnSquadrons"]!.AsArray().Add(Own(x,1,0).DeepClone()));
        Reject("marker-mismatch",x=>Cell(x,1,10)["VisibleArmyGuid"]=200);
        Reject("stale-marker",x=>Cell(x,2,8)["VisibleArmyGuid"]=100);
        Reject("absent-not-zero",x=>Cell(x,2,20)["VisibleArmyGuid"]=null);
        Reject("fog",x=>Cell(x,0,19)["VisibilityState"]="ExploredFogged");
        Reject("native-fog",x=>Side(x,1)["VisibleMask"]="AAAAAAA=");
        Reject("native-unit",x=>Native(x,1,1)["Units"]![0]=999);
        Reject("native-display",x=>Entry(x,0,1)["Members"]![0]!["MovementRaw"]=501);
        Reject("late-travel",x=>Travel(x,1,0)["Units"]![1]!["Movement"]=199);
        Reject("late-position",x=>Native(x,1,1)["Column"]=4);
        Reject("late-state",x=>Native(x,1,0)["State"]="Defending");
        Reject("wrong-owner",x=>Travel(x,1,1)["Viewer"]=3);
        Reject("native-before",x=>Entry(x,0,1)["TileIndex"]=18);
        Reject("native-after",x=>Entry(x,2,0)["TileIndex"]=11);
        Reject("native-phase",x=>Side(x,1)["Simulation"]!["Frame"]=12);
        Reject("native-scale",x=>x["Samples"]![2]!["One"]=100);
        Reject("missing-middle",x=>x["Samples"]!.AsArray().RemoveAt(2));
        Reject("missing-path",x=>x["Samples"]!.AsArray().RemoveAt(1));
        Reject("path-not-clocked",x=>x["Samples"]![1]!["Utc"]=Time(11,200));
        Reject("middle-on-time",x=>{x["Samples"]![2]!["BeganUtc"]=Time(12,-300);x["Samples"]![2]!["Utc"]=Time(12,-100);});
        Reject("outside-window",x=>x["Samples"]![2]!["Utc"]=Time(14));
        Reject("load",x=>x["Samples"]![2]!["Load"]="other");
        Reject("game",x=>View(x,2)["Meta"]!["GameId"]="other");
        Reject("seat",x=>x["Calls"]![1]!["EmpireIndex"]=1);
        Reject("next-turn",x=>x["Calls"]![1]!["Turn"]=4);
        Reject("phase",x=>x["Calls"]![1]!["SubPhaseIndex"]=2);
        Reject("not-next",x=>x["Calls"]![1]!["CallIndexWithinTurn"]=4);
        Reject("failed",x=>x["Calls"]![1]!["Succeeded"]=false);
        Reject("not-echoed",x=>x["Request"]!["messages"]![0]!["tool_calls"]![1]!["function"]!["arguments"]="{}");
        Reject("not-received",x=>x["Request"]!["messages"]![2]!["tool_call_id"]="other");
        Reject("wrong-delivery",x=>x["Tools"]![1]!["Delivery"]!["InputObservation"]=100);
        Reject("pending",x=>x["Tools"]![0]!["PendingVerification"]=true);
        Reject("path-fail",x=>x["Orders"]![1]!["PathResultStatus"]="Fail");
        Reject("not-settled",x=>x["Index"]![1]!["Stage"]="post_cancel");
        Reject("different-view",x=>x["Index"]![2]!["Sha256"]=Digest("other"));
        Reject("not-consecutive",x=>{x["Index"]![2]!["Seq"]=7;x["Index"]![3]!["Seq"]=8;});
        Test(Run(edit(late,x=>x["Tools"]![0]!["StateDiffSummary"]=""))?.First.ReceiptMarker=="UnverifiedText","caution-not-credited");
        Test(Run(edit(late,x=>Cell(x,2,20)["VisibleArmyGuid"]=200))?.Second.ReceiptMarker=="UnverifiedText","changed-marker");
    }
}
