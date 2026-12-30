using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LateApproachControls(Action<bool,string> check,ApproachLeg attack,ApproachLeg confirmation,
        PendingFight pending,OwnFight first,OwnFight last,J player,J simulation)
    {
        void Expect(bool ok,string tag)=>check(ok,"LateApproach."+tag);
        static J Data(object x)=>JsonSerializer.SerializeToElement(x);
        static J Edit(J original,Action<JsonNode> alter){
            var n=JsonNode.Parse(original.GetRawText())!;alter(n);return Parse(n.ToJsonString());
        }
        var units=confirmation.Start.Participants.Take(2).ToArray();
        var seen=confirmation.Start with{Participants=units};
        var before=seen with{Observation=seen.Observation+1,Captured=seen.Captured.AddMilliseconds(20)};
        var after=confirmation.End with{Observation=before.Observation+1,Participants=units};
        var move=attack with{End=attack.End with{Site=seen.Site},Receiver=confirmation.Sequence};
        var confirm=confirmation with{Round=move.Round+1,Start=before,End=after};
        var setting=new LateSetting(move,"99","setting","receipt","88",9,["89"],Digest("seen"),0,Digest("native"),seen);
        var trace=new LateRecheck(setting,confirm.Action,confirm.Sequence,Digest("before"),0,setting.Native);
        bool Chain(LateSetting? mid=null,ApproachLeg? end=null,LateRecheck? link=null,
            PendingFight[]? posts=null,OwnFight[]? hits=null)=>
            LateSequence(link??(trace with{Setting=mid??setting}),end??confirm,posts??[pending],hits??[first,last]);
        Expect(Chain(),"sameTileTwoObservationsOneNative");
        Expect(!Chain(setting with{Explorer=move.Pair.Actor}),"actorIsExplorer");
        Expect(!Chain(setting with{Explorer=move.Pair.Contact}),"contactIsExplorer");
        Expect(!Chain(setting with{Members=["61"]}),"sharedMember");
        Expect(!Chain(setting with{Tile=seen.Site}),"candidateAtBattle");
        Expect(!Chain(setting with{First=seen with{Observation=before.Observation}}),"sameObservation");
        Expect(!Chain(setting with{First=seen with{Captured=before.Captured}}),"sameCapture");
        Expect(!Chain(setting with{First=seen with{Began=move.End.Captured}}),"overlap");
        Expect(!Chain(setting with{First=seen with{Marker=false}}),"missingMainMarker");
        Expect(!Chain(setting with{First=seen with{Frame=seen.Frame-1}}),"earlierFrame");
        Expect(!Chain(setting with{First=seen with{Members=["61","89"]}}),"transfer");
        Expect(!Chain(setting with{First=seen with{Participants=confirmation.Start.Participants}}),"extraParticipant");
        Expect(!Chain(setting with{Move=attack}),"differentTile");
        Expect(!Chain(link:trace with{View=setting.View}),"sameView");
        Expect(!Chain(link:trace with{Revision=1}),"differentRevision");
        Expect(!Chain(link:trace with{Native=Digest("x")}),"differentSample");
        Expect(!Chain(end:confirm with{Scope=confirm.Scope with{Load="late"}}),"anotherLoad");
        Expect(!Chain(end:confirm with{Round=confirm.Round+1}),"skippedRound");
        Expect(!Chain(end:confirm with{Pair=confirm.Pair with{Target=34}}),"retarget");
        Expect(!Chain(end:confirm with{Battle="98"}),"differentBattle");
        Expect(!Chain(posts:[pending,pending]),"tokenReused");
        Expect(!Chain(hits:[first]),"missingConfirmation");
        Expect(!Chain(hits:[first,last with{Target="52"}]),"otherDefender");
        Expect(!Chain(hits:[first,last,first with{Frame=14}]),"earlierSighting");

        J Call(int n,int round,int count)=>Data(new{Turn=48,EmpireIndex=1,Round=round,CallSequence=n,CommandCount=count,
            CallIndexWithinTurn=round,SubPhaseIndex=1,PhaseKind="Interactive",Succeeded=true,ParseSucceeded=true,
            HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,RequestedModel="fixture",ServedModel="fixture"});
        J[] calls=[Call(1,1,2),Call(3,2,1)];
        string[] ids=[move.Action,setting.Toggle,confirm.Action],receipts=[move.Receipt,setting.Receipt,confirm.Receipt];
        string[] names=["attack","auto_explore","battle_command"];
        string[] kinds=["goto_and_create_battle","toggle_auto_explore","confirm_battle"];
        string[] native=["OrderGoToAndCreateBattle","OrderToggleAutoExplore","OrderBattleConfirmation"];
        ApproachPoint[] points=[move.Start,move.End,move.End,seen,before,after];
        string[] hashes=[Digest("a"),Digest("b"),Digest("b"),setting.View,trace.View,Digest("c")];
        var tx=Enumerable.Range(0,3).Select(i=>Data(new{Turn=48,EmpireIndex=1,Round=i==2?2:1,SubPhaseIndex=1,
            PhaseKind="Interactive",ActionId=ids[i],ToolCallId=ids[i],ReceiptId=receipts[i],ActionType=kinds[i],
            OrderType=native[i],Outcome="Applied",Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),
            EngagementReceipt=i==0?move.Pair.Token:null})).ToArray();
        var tools=Enumerable.Range(0,3).Select(i=>Data(new{Turn=48,EmpireIndex=1,Round=i==2?2:1,
            ToolName=names[i],ToolCallId=ids[i],ReceiptId=receipts[i],ProviderCallSequence=i==2?3:1,OrderRows=1,
            VerifiedActions=1,Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
            Delivery=new{Schema=1,InputFrame=points[i*2].Frame,ReturnedFrame=points[i*2+1].Frame,
                InputObservation=points[i*2].Observation,ReturnedObservation=points[i*2+1].Observation,
                InputCapturedAtUtc=points[i*2].Captured,ReturnedCapturedAtUtc=points[i*2+1].Captured}})).ToArray();
        var pages=Enumerable.Range(0,6).Select(i=>Data(new{Turn=48,Seat=1,Seq=i*2+1,SandboxFrame=points[i].Frame,
            Stage=i%2==0?"pre_action":"post_settle",ActionType=kinds[i/2],ActionId=ids[i/2],ToolName=names[i/2],
            Sha256=hashes[i]})).ToArray();
        bool Window(J[]? source=null,J[]? events=null,J[]? ledger=null,J[]? observed=null)=>
            LateLedger(trace,confirm,source??calls,events??tools,ledger??tx,observed??pages);
        static J[] Change(J[] set,int i,Action<JsonNode> edit)=>set.Select((x,j)=>i==j?Edit(x,edit):x).ToArray();
        Expect(Window(),"orderedThreePosts");
        Expect(!ApproachNoInterference(move,confirm,tools),"settingStillInterferes");
        Expect(!ApproachMatched(move,confirm,[pending],[first,last],tx),"oldChainStillRejects");
        Expect(!Window(source:[calls[0],Call(2,1,1),calls[1]]),"interveningCall");
        Expect(!Window(source:Change(calls,1,n=>n["WireMatches"]=false)),"unverifiedRequest");
        Expect(!Window(source:Change(calls,0,n=>n["CommandCount"]=3)),"wrongCommandCount");
        Expect(!Window(events:[tools[1],tools[0],tools[2]]),"permutation");
        Expect(!Window(events:Change(tools,1,n=>n["ToolName"]="move_army")),"otherCommand");
        Expect(!Window(events:Change(tools,1,n=>n["ReceiptId"]="alien")),"receiptMismatch");
        Expect(!Window(events:Change(tools,1,n=>n["PendingVerification"]=true)),"pending");
        Expect(!Window(events:Change(tools,1,n=>n["Delivery"]!["ReturnedObservation"]=before.Observation)),"reusedClock");
        Expect(!Window(ledger:[..tx,tx[1]]),"duplicateOrder");
        Expect(!Window(ledger:[tx[0],tx[2]]),"removedSetting");
        Expect(!Window(ledger:Change(tx,0,n=>n["EngagementReceipt"]="other")),"changedToken");
        Expect(!Window(ledger:Change(tx,1,n=>n["PostOrderResponse"]="Invalid")),"invalidSetting");
        Expect(!Window(ledger:Change(tx,2,n=>n["OrderType"]="OrderMoveArmy")),"wrongConfirmation");
        Expect(!Window(observed:Change(pages,2,n=>n["Sha256"]=Digest("substitute"))),"differentMiddlePage");
        Expect(!Window(observed:Change(pages,4,n=>n["Sha256"]=setting.View)),"mergedObservations");
        Expect(!Window(observed:Change(pages,3,n=>n["Stage"]="post_reject")),"rejected");
        Expect(!Window(observed:Change(pages,1,n=>n["Seq"]=1)),"duplicateViewIndex");

        static JsonNode Battle(JsonNode j)=>j["Military"]!["ActiveBattles"]![0]!;
        static JsonNode Candidate(JsonNode j)=>Battle(j)["Reinforcements"]![0]!;
        static JsonNode Explorer(JsonNode j)=>j["Military"]!["OwnArmies"]![1]!;
        var page=Edit(player,n=>{
            n["Military"]!["OwnArmies"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                ArmyGuid=88,OwnerEmpireIndex=1,TileIndex=9,Column=1,Row=1,TerritoryIndex=4,
                UnitsTotalCount=1,Units=new[]{new{UnitGuid=89}},IsAutoExplore=true,IsLocked=false,
                ViewerBattleSlot=(int?)null,NativeBattleIndex=(int?)null,GoToDestinationTileIndex=(int?)null,
                OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,AwakeState="Awake",HasGoToAction=false}}));
            n["Map"]!["ExploredHexTiles"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{TileIndex=9,
                Column=1,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible",VisibleArmyGuid=88}));
            var b=Battle(n);
            b["BattleType"]="Normal";
            b["BattleUnits"]=new JsonArray();
            b["Report"]!["Units"]!.AsArray().RemoveAt(2);
            b["ViewerTurn"]!["CanConfirmNow"]=true;
            b["Reinforcements"]=JsonSerializer.SerializeToNode(new[]{new{ArmyGuid=88,EmpireIndex=1,TileIndex=9,
                IsVisibleToViewer=true,OwnCandidate=true,Role="Attacker",IsThirdParty=false,
                OrderCheckFrame=16,CanJoinHere=false,CanJoin=false}});
        });
        var sample=Edit(simulation,n=>{
            n["ExploreReadback"]=1;
            n["Armies"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                Id=88,Column=1,Row=1,Units=new[]{89},Flags=new{AutoExplore=true}}));
            n["Travel"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{
                Id=88,Viewer=1,Column=1,Row=1,Active=false,Destination=(int?)null,Units=new[]{new{Id=89}}}));
            n["Battles"]![0]!["Units"]!.AsArray().RemoveAt(2);
        });
        bool Role(Action<JsonNode>? edit=null,Action<JsonNode>? actual=null)=>LateContact(
            edit==null?page:Edit(page,edit),actual==null?sample:Edit(sample,actual),
            move.Scope,move.Pair,"99","88",9,["89"],false);
        Expect(Role(),"separateCandidate");
        Expect(!Role(n=>Candidate(n)["CanJoin"]=true),"candidateCanJoin");
        Expect(!Role(n=>Candidate(n)["CanJoinHere"]=null),"unreportedPermission");
        Expect(!Role(n=>Candidate(n)["OrderCheckFrame"]=15),"stalePermission");
        Expect(!Role(n=>Candidate(n)["OwnCandidate"]=false),"notCandidate");
        Expect(!Role(n=>Candidate(n)["Role"]="Defender"),"defending");
        Expect(!Role(n=>Candidate(n)["IsThirdParty"]=true),"thirdParty");
        Expect(!Role(n=>Candidate(n)["IsVisibleToViewer"]=false),"hidden");
        Expect(!Role(n=>Battle(n)["Reinforcements"]!.AsArray().Add(Candidate(n).DeepClone())),"duplicateCandidate");
        Expect(!Role(n=>Explorer(n)["ViewerBattleSlot"]=0),"assigned");
        Expect(!Role(n=>Explorer(n)["IsLocked"]=true),"locked");
        Expect(!Role(n=>Explorer(n)["IsAutoExplore"]=false),"notEnabled");
        Expect(!Role(n=>Battle(n)["Report"]!["Units"]![0]!["ArmyGuid"]=88),"participant");
        Expect(!Role(n=>Battle(n)["Report"]!["Units"]![0]!["UnitGuid"]=89),"memberJoined");
        Expect(!Role(n=>Battle(n)["ViewerTurn"]!["OwnConfirmationReady"]=true),"alreadyReady");
        Expect(!Role(n=>Battle(n)["OwnEngagementReceipt"]="other"),"otherReceipt");
        Expect(!Role(actual:n=>n["Armies"]![1]!["Flags"]!["AutoExplore"]=false),"nativeOff");
        Expect(!Role(actual:n=>n["Travel"]![1]!["Active"]=true),"candidateOnRoute");
        Expect(!Role(actual:n=>n["Armies"]![1]!["Units"]![0]=90),"otherRoster");
    }
}
