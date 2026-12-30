using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl seed,J[] identities,J[] stages):this(seed,identities,true)
    {
        views=stages;
        referenceToken="synthetic";
    }

    // No recordings or files. Mutate the native object BEFORE signing each
    // snapshot so that a bad field cannot be rejected just by a stale digest.
    static void AnnexControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string Clock(int t)=>DateTimeOffset.UnixEpoch.AddSeconds(t).ToString("O");
        const string kind="use_affinity_ability",rid="22222222222222222222222222222222";
        int[] members=[41,42,43,44];
        foreach(bool stop in new[]{false,true}){
            void C(bool ok,string key)=>check(ok,"Annex."+(stop?"Stop.":"Start.")+key);
            string State(bool post)=>stop!=post?"StealingTerritory":"Idle";
            J View(bool post){
                bool active=stop!=post;
                int frame=post?25:20;
                var actor=new{ArmyGuid=77,OwnerEmpireIndex=1,State=State(post),TileIndex=11,TerritoryIndex=3,Column=1,Row=1,
                    UnitsTotalCount=4,Units=members.Select(x=>new{UnitGuid=x,MovementRatioExact=0.5m}),
                    GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,IsLocked=false,IsAutoExplore=false,IsRetreating=false,
                    OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false,
                        Annexation=active?new{TurnAtStart=stop?7:8,TotalTurns=3,ObservedTurn=8}:null}};
                var target=new{TargetId=77,FailureFlags="None",Ready=true,Annexing=active,
                    CooldownTurns=(int?)null,TerritoryActionTurns=active?(int?)null:3};
                return D(new{Meta=new{Turn=8,EmpireIndex=1,EmpireGuid=111,GameId="g",LoadId="l",BridgeVersion="0.6.20",
                    SeatObservationSequence=post?6:5,SandboxFrame=frame,CapturedAtUtc=Clock(frame),IsAlive=true,
                    NumberOfMajorEmpires=4,WorldWidth=10,WorldHeight=6,WorldWrap=true},
                    EraAndCulture=new{AffinityOrientation="Expansionist",AffinityTargets=new{Ability=AnnexAbility,
                        ViewerEmpireIndex=1,Turn=8,SandboxFrame=frame,Targets=new[]{target}}},
                    Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=11,TerritoryIndex=3,
                        Column=1,Row=1,VisibilityState="LiveVisible",VisibleArmyGuid=77}}},
                    Military=new{OwnArmies=new[]{actor}},UnavailableSections=Array.Empty<string>()});
            }
            string text=stop?"expansionist_annex (armyId=77) | Own formation at (1,1) changed state StealingTerritory → Idle.":
                "expansionist_annex (armyId=77) | Own formation at (1,1) changed state Idle → StealingTerritory. 3/3 turns left [client calculation from UI pin, started T8, observed T8].";
            string body="SUCCESS: "+text;
            var arg=D(new{ability="expansionist_annex",armyId="77"});
            var p=D(new{ability="expansionist_annex",armyGuid="77",expectedOrigin="11",expectedState=State(false)});
            var row=D(new{Turn=8,EmpireIndex=1,Round=3,SubPhaseIndex=1,PhaseKind="Interactive",ToolCallId="a",ReceiptId=rid,
                ActionId="a",ActionType=kind,OrderType=AnnexOrder,Parameters=p,Succeeded=true,IsTimeout=false,FailureCode="",
                EngineFailureFlags=Array.Empty<string>(),OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                OutcomeKind=1,Outcome="Applied",VerificationMessage=text});
            var sections=new{UnavailableSections=Array.Empty<string>()};
            var tool=D(new{Turn=8,EmpireIndex=1,Round=3,ProviderCallSequence=11,ToolName="use_affinity",ToolCallId="a",
                ReceiptId=rid,Succeeded=true,PendingVerification=false,VerifiedActions=1,OrderRows=1,IsEndTurnGate=false,
                ArgumentsJson=arg.GetRawText(),Observation=new{GameId="g",LoadId="l",Turn=8,EmpireIndex=1,ActionIds=new[]{"a"},
                    InputFrame=20,ReturnedFrame=25,Input=sections,Returned=sections},
                Delivery=new{Schema=1,InputFrame=20,ReturnedFrame=25,InputObservation=5,ReturnedObservation=6,
                    InputCapturedAtUtc=Clock(20),ReturnedCapturedAtUtc=Clock(25),BodyChars=body.Length,BodySha256=Digest(body)}});
            var w=new ActionWitness(8,1,1,3,25,kind,AnnexOrder,p,arg,View(false),View(true),body,null){Primary=row,ExactReceiver=13};
            J Stage(bool post)=>D(new{Turn=8,Seat=1,ToolName="use_affinity",ActionType=kind,ActionId="a",
                Seq=post?9:8,Stage=post?"post_settle":"pre_action",SandboxFrame=post?25:20,
                Sha256=Digest((post?w.After:w.Before).GetRawText())});
            J pre=Stage(false),postRow=Stage(true);
            J Call(int seq,int r)=>D(new{CallSequence=seq,Turn=8,EmpireIndex=1,Round=r,SubPhase=1,SubPhaseIndex=1,
                CallIndexWithinTurn=r,PhaseKind="Interactive",FinishReason="tool_calls",Succeeded=true,ParseSucceeded=true,
                HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,RequestedModel="fixture",ServedModel="fixture",
                ReturnedToolDigests=new[]{ToolDigest("a","use_affinity",arg.GetRawText())},RequestSha256=Digest("request"+seq),
                OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1});

            J Snapshot(bool post){
                int f=post?25:20;
                var mask=new byte[8];mask[1]=8;
                var sim=new{Seat=1,Frame=f+1,TravelReadback=1,
                    Armies=new[]{new{Id=77,OwnerEmpireIndex=1,State=State(post),Column=1,Row=1,Units=members}},
                    Travel=new[]{new{Id=77,Viewer=1,Active=false,Destination=(int?)null,Column=1,Row=1,
                        Units=members.Select(x=>new{Id=x,Movement=500})}}};
                var seat=new{Seat=1,Simulation=sim,VisibleMask=mask,ExploredMask=mask,OwnArmies=new[]{new{Id=77,TileIndex=11,
                    State=State(post),Members=members.Select(x=>new{Id=x,MovementRaw=500})}}};
                return D(new{Turn=8,Frame=f,Game="g",Load="l",Tiles=60,Revision=0,One=1000,DetailSchema=3,
                    EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1,
                    BeganUtc=Clock(f-2),Utc=Clock(f-1),Seats=new[]{seat}});
            }
            J raw=Snapshot(true);
            Trial Run(J endpoint,ActionWitness scope,string basis="AsOf",bool signed=true){
                bool absent=scope.Delivery!=null;
                J[] providers=absent ? [Call(11,3)] : [Call(11,3),Call(13,4)];
                var tr=new Trial(new TransitControl([row],[tool]),providers,[pre,postRow]);
                foreach(var provider in providers){
                    int id=provider.I("CallSequence");
                    tr.transitProviders.Add(id);
                    tr.mixedChecks.Add(new(id,1,"Fixture",true,true,true,true,id==11 || signed));
                }
                void Bind(bool after,J frame){
                    int f=after?25:20;string key=(after?postRow:pre).S("Sha256");
                    var sim=frame.P("Seats")[0].P("Simulation");
                    tr.directByView[key]=new(8,1,f,10,6,1000,sim,Digest(sim.GetRawText()),frame);
                    tr.observationProof[key]=new(8,1,f,after?basis:"AsOf",true,0,0,0,0);
                    tr.RememberTransitClock(after?scope.After:scope.Before,key);
                }
                Bind(false,Snapshot(false));Bind(true,endpoint);
                tr.RememberAttempt(row,tool,1,0,1,scope.Body,scope.Delivery);
                tr.CheckValue("OrderReceipt",8,1,3,-1,kind,"1","1");
                tr.CheckValue("ActionFrames",8,1,3,25,kind,"pair","pair");
                tr.CheckValue("ExecutionPair",8,1,3,25,kind,"1","1");
                tr.CheckValue("OrderReceipt",8,1,3,25,kind+".Execution","1","1");
                tr.CheckAnnex(scope,row,tool,pre,postRow);
                var result=tr.DirectResult(scope,pre,postRow,tr.checks.ToArray(),row,tool);
                tr.RecordOutcome(row,tool,0,0,scope.Delivery,scope.Body,result);
                return tr;
            }
            var positive=Run(raw,w);
            bool Confirmed(Trial t)=>t.directTargets.Count==1 && ConfirmedTarget(t.directTargets[0]);
            bool Received(Trial t)=>t.annexNotes.Count==1 && t.AnnexReceived(t.annexNotes[0]);
            C(ReadAnnexChange(w) is {} parsed && parsed.Text==text && parsed.Started!=stop,"ExactTemplate");
            C(Confirmed(positive) && positive.directTargets[0].Evidence.Evidence==(stop?"OwnArmyStoppedStealingTerritory":
                "OwnArmyStartedStealingTerritory"),"DirectOnlyState");
            C(Received(positive) && positive.Specific(positive.outcomes[0]) &&
                positive.annexNotes[0].ClientPinTurns==(stop?(int?)null:3),"ExactSignedReceiver");
            var report=D(positive.AnnexReport());
            C(FieldFalse(report,"CompletionEvidence") && FieldFalse(report,"TerritoryTransferEvidence"),"NoTransferOrCompletion");
            C(positive.checks.Select(z=>z.Stage).SequenceEqual(new[]{"OrderReceipt","ActionFrames","ExecutionPair",
                "OrderReceipt","GameEffect","FeedbackFacts","SimulationTarget"}),"AppendOnly");
            var unsigned=Run(raw,w,signed:false);
            C(Confirmed(unsigned) && !Received(unsigned),"ReceiverPassage");
            var last=Run(raw,w with{ExactReceiver=0,Delivery="LastBatch",Body=""});
            C(Confirmed(last) && !Received(last) && !last.Specific(last.outcomes[0]),"NoReceiverStillObserved");
            var extra=Run(raw,w with{Body=body+" extra"});
            C(Confirmed(extra) && !Received(extra) && !extra.Specific(extra.outcomes[0]),"ExtraWords");
            var wrong=Run(raw,w with{Body=body.Replace("(armyId=77)","(armyId=87)")});
            C(Confirmed(wrong) && !Received(wrong) && !wrong.Specific(wrong.outcomes[0]),"WrongBody");
            var forged=w with{Body=body.Replace("(armyId=77)","(armyId=87)")};
            var proof=edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest(forged.Body));
            C(ReadAnnexChange(w) is {} expected && !AnnexText(forged,proof,expected),"WrongBodyRehashed");
            var missing=Run(raw,w with{ExactReceiver=0});
            C(Confirmed(missing) && !Received(missing) && !missing.Specific(missing.outcomes[0]),"NotNext");
            C(!Confirmed(Run(raw,w,"SamplingOverlap")),"ClockOverlap");
            C(!Confirmed(Run(raw,w,"AfterCapture")),"LateClock");
            C(ReadAnnexChange(w with{Primary=edit(row,n=>n["PostOrderResponse"]="Invalid")})==null,"PostRefusal");
            C(ReadAnnexChange(w with{Args=edit(arg,n=>n["armyId"]="87")})==null,"WrongSelection");
            C(ReadAnnexChange(w with{Parameters=edit(p,n=>n["expectedOrigin"]="12")})==null,"WrongOrigin");
            C(ReadAnnexChange(w with{Before=edit(w.Before,n=>n["Meta"]!["LoadId"]="other")})==null,"CrossLoad");
            C(ReadAnnexChange(w with{Primary=edit(row,n=>n["OrderType"]="PreFlightValidation")})==null,"LocalRefusal");
            C(!AnnexCase(w with{Order="PreFlightValidation"}),"PreflightExcluded");
            C(positive.BoundAnnex(w,row,edit(tool,n=>n["Observation"]!["ActionIds"]![0]="b"),pre,postRow)==null,"OtherAction");
            C(positive.BoundAnnex(w,row,edit(tool,n=>n["Delivery"]!["ReturnedObservation"]=7),pre,postRow)==null,"OtherObservation");
            C(positive.BoundAnnex(w,row,edit(tool,n=>n["ReceiptId"]=new string('3',32)),pre,postRow)==null,"OtherReceipt");
            C(positive.BoundAnnex(w,row,edit(tool,n=>n["OrderRows"]=2),pre,postRow)==null,"OtherOrder");
            C(positive.BoundAnnex(w,row,tool,pre,edit(postRow,n=>n["Stage"]="post_cancel"))==null,"Cancelled");
            foreach(var (key,mutate) in new (string,Action<JsonNode>)[]{
                ("MenuSeat",v=>v["EraAndCulture"]!["AffinityTargets"]!["ViewerEmpireIndex"]=2),
                ("Failure",v=>v["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["FailureFlags"]="ActionAlreadyPerformedByAnOtherArmy"),
                ("WrongToggle",v=>v["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["Annexing"]=stop),
                ("OtherTarget",v=>v["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["TargetId"]=87),
                ("Cooldown",v=>v["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["CooldownTurns"]=0),
                ("Marker",v=>v["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0),
                ("Hidden",v=>v["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),
                ("Moved",v=>v["Military"]!["OwnArmies"]![0]!["TileIndex"]=12),
                ("Roster",v=>v["Military"]!["OwnArmies"]![0]!["Units"]![1]!["UnitGuid"]=55),
                ("ActiveRoute",v=>v["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["HasGoToAction"]=true),
                ("StaleState",v=>v["Military"]!["OwnArmies"]![0]!["State"]=State(false)),
                ("Unverified",v=>v["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["OwnRosterVerified"]=false)})
                C(ReadAnnexChange(w with{After=edit(w.After,mutate)})==null,key);
            J InvalidPin(J v)=>edit(v,n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["Annexation"]!["ObservedTurn"]=7);
            C(ReadAnnexChange(stop ? w with{Before=InvalidPin(w.Before)} : w with{After=InvalidPin(w.After)})==null,"OldPin");
            foreach(var (key,mutate) in new (string,Action<JsonNode>)[]{
                ("SameClock",n=>n["BeganUtc"]=Clock(20)),
                ("LateRevision",n=>n["Utc"]=Clock(26)),
                ("OtherLoad",n=>n["Load"]="different"),
                ("Seat",n=>n["Seats"]![0]!["Seat"]=2),
                ("Tick",n=>n["Seats"]![0]!["Simulation"]!["Frame"]=25),
                ("Army",n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!["Id"]=87),
                ("Owner",n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!["OwnerEmpireIndex"]=2),
                ("MissingOwner",n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!.AsObject().Remove("OwnerEmpireIndex")),
                ("State",n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!["State"]=State(false)),
                ("Armies",n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!["Units"]![0]=45),
                ("Travel",n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Units"]![0]!["Id"]=45),
                ("Members",n=>n["Seats"]![0]!["OwnArmies"]![0]!["Members"]![0]!["Id"]=45),
                ("MP",n=>n["Seats"]![0]!["OwnArmies"]![0]!["Members"]![0]!["MovementRaw"]=499),
                ("NoMask",n=>n["Seats"]![0]!["VisibleMask"]=Convert.ToBase64String(new byte[8])),
                ("Destination",n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Destination"]=12)}){
                var test=Run(edit(raw,mutate),w);
                C(!Confirmed(test) && !Received(test) && test.outcomes[0].State=="Match","Native."+key);
            }
        }
    }
}
