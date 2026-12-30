using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RefusedMoneyControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Case(bool value,string name)=>check(value,"refused-money."+name);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        string When(int tick)=>DateTimeOffset.UnixEpoch.AddSeconds(tick).ToString("O");
        var terms=Enumerable.Range(1,3).Select(i=>{
            var reference=Digest("synthetic-demand-"+i);
            return D(new{Index=RefusalDisplayId(reference,1,2),IncomingReference=reference,InitiatorEmpireIndex=2,
                TargetEmpireIndex=1,GrievanceType="UnprovokedAttack",GrievanceCount=1,TurnCreated=50,Status="Valid",
                TargetGainType="Money",TargetGainParamName="",TargetTerritoryIndex=-1,MoneyValue=2000,
                MoneyValueExact=2000,ConversionGain=(int?)null,ConversionGainExact=(int?)null});
        }).ToArray();
        var args=D(new{action="RefuseDemands",empireId=2});
        var p=D(new{action="RefuseDemands",otherEmpireIndex="2",review=ResponseReview(terms,1,2,50,"RefuseDemands")});
        J View(bool late){
            object Button(string op,bool ready,string flags)=>new{Action=op,IsAvailable=ready,CanAfford=true,FailureFlags=flags};
            string reason=late?"DemandRefused":"None";
            var relation=new{OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,IsAtWar=false,DiplomaticState="Peace",
                TurnWhenStateBegun=25,MyWarSupport=85,TheirWarSupport=55,TheirWarSupportKnown=true,
                Conflict=new{ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState="Peace",DemandSourcesRead=true,
                    Treaty=(string?)null,CrisisStatus=late?"DemandRefused":"OnGoing",HasStalled=!late,
                    LastRefuserEmpireIndex=late?1:(int?)null,MustAnswerEnforcedDemand=false},
                ExternalTrade=new{TradeFailureFlags="OnGoingCrisis"},
                AvailableActions=new[]{Button("AcceptDemands",!late,reason),Button("RefuseDemands",!late,reason),
                    Button("StallForTime",false,late?"WrongTreatyStatus":"AlreadyStalling"),Button("ProposeAllianceTreaty",false,"OtherHasDemand")}};
            return D(new{Meta=new{GameId="g",LoadId="l",BridgeVersion="0.6.20",Turn=50,EmpireIndex=1,IsReady=false,IsAlive=true,
                    NumberOfMajorEmpires=4,EmpireGuid=31,SandboxFrame=late?637:634,SeatObservationSequence=late?279:277,
                    CapturedAtUtc=When(late?20:10),WorldWidth=10,WorldHeight=12,WorldWrap=false,
                    KnownFameStandings=new[]{new{EmpireIndex=2}}},
                UnavailableSections=Array.Empty<string>(),Diplomacy=new{GrievanceViewerEmpireIndex=1,MajorRelations=new[]{relation},
                    Demands=late?terms.Reverse().ToArray():terms},
                Economy=new{FixedPointScale=1000,MoneyStock=612.214m,MoneyStockExact=612.214m,MoneyStockRaw=612214}});
        }
        J row=D(new{Turn=50,Round=33,EmpireIndex=1,SubPhaseIndex=1,PhaseKind="Interactive",ReceiptId="single",ActionId="cmd",
            ToolCallId="cmd",OrderType="OrderDiplomaticAction",ActionType="diplomatic_action",Outcome="Applied",Parameters=p,
            OutcomeKind=1,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        J tool=D(new{Turn=50,Round=33,EmpireIndex=1,ToolName="diplomacy",ProviderCallSequence=14,ToolCallId="cmd",ReceiptId="single",
            OrderRows=1,VerifiedActions=1,PendingVerification=false,Succeeded=true,ArgumentsJson=args.GetRawText(),
            Delivery=new{Schema=1,InputObservation=277,ReturnedObservation=279,InputFrame=634,ReturnedFrame=637,
                InputCapturedAtUtc=When(10),ReturnedCapturedAtUtc=When(20)},
            Observation=new{Turn=50,EmpireIndex=1,GameId="g",LoadId="l",ActionIds=new[]{"cmd"},InputFrame=634,ReturnedFrame=637,
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
        J Index(bool final)=>D(new{Turn=50,Seat=1,ToolName="diplomacy",ActionId="cmd",ActionType="diplomatic_action",Seq=final?8:7,
            Stage=final?"post_settle":"pre_action",SandboxFrame=final?637:634,Sha256=Digest(final?"final":"start")});
        var w=new ActionWitness(50,1,1,33,637,"diplomatic_action","OrderDiplomaticAction",p,args,View(false),View(true),"",null)
            {Primary=row,ExactReceiver=15};
        var fact=ReadRefusedBundle(w);
        Case(fact!=null,"valid-shuffled");
        if(fact==null)return;
        var legacy=RefusedBundleMessage(fact);
        const string quote=" Prior AcceptDemands quote for 3 terms: 6000 Money. Treasury 612.214 → 612.214. No net debit observed. Individual charges cannot be inferred.";
        Case(RefusalQuoteText(fact)==quote && !legacy.Contains("6000 Money") && !legacy.Contains("2000 Money"),"quote-vs-balance");
        Check[] Audit(ActionWitness sample,string message,Action<JsonNode>? changeTool=null,Action<JsonNode>? changePost=null){
            J ticket=edit(sample.Primary,n=>n["VerificationMessage"]=message);
            var proof=edit(tool,n=>{
                var d=n["Delivery"]!;d["BodyChars"]=message.Length+9;d["BodySha256"]=Digest("SUCCESS: "+message);
                changeTool?.Invoke(n);
            });
            var subject=sample with{Primary=ticket,Body="SUCCESS: "+message};
            var runner=new Trial(new TransitControl([ticket],[proof]));
            runner.CheckDiplomatic(subject,proof,Index(false),changePost==null?Index(true):edit(Index(true),changePost),
                ticket,subject.ExactReceiver);
            return runner.checks.ToArray();
        }
        bool Feedback(Check[] result)=>result.Count(x=>x.Stage=="FeedbackFacts" && x.Status=="Match")==1;
        bool Effect(Check[] result)=>result.Count(x=>x.Stage=="GameEffect" && x.Key==RefusedBundleKey && x.Status=="Match")==1;
        var initial=Audit(w,legacy);var future=Audit(w,legacy+quote);
        Case(Feedback(initial) && Effect(initial) && initial.Single(x=>x.Stage=="RefusalPriceScope").Status=="LegacyNoAcceptanceQuote","legacy");
        Case(Feedback(future) && Effect(future) && future.Single(x=>x.Stage=="RefusalPriceScope").Status=="PriorQuoteAndUnchangedBalance","quoted");
        var noNext=Audit(w with{Delivery="LastBatch",ExactReceiver=0},legacy);
        Case(!Feedback(noNext) && Effect(noNext) && noNext.All(x=>x.Stage!="RefusalPriceScope"),"missing-next");
        Case(!Feedback(Audit(w with{ExactReceiver=14},legacy)),"same-sequence");
        Case(!Feedback(Audit(w with{Delivery="WakeBoundary"},legacy)),"wake");
        foreach(var bad in new[]{legacy+"\nSUCCESS: extra",legacy.Replace("Empire #2","Empire #0"),legacy.Replace("Status=Valid","Status=Invalid"),
                legacy.Replace("85 -> 85","85 -> 84"),legacy.Replace("OnGoing → DemandRefused","OnGoing → None"),
                legacy+quote.Replace("6000","2000"),legacy+quote.Replace("612.214","612.215"),legacy+quote+quote,legacy.TrimEnd('.')+"."}
            .Select((message,i)=>(message,i)))Case(!Feedback(Audit(w,bad.message)),"resigned-text-"+bad.i);
        Case(!Feedback(Audit(w,legacy,n=>n["Delivery"]!["BodySha256"]=Digest("other"))),"hash");
        Case(!Feedback(Audit(w,legacy,n=>n["Delivery"]!["OrderText"]=new JsonObject())),"extra-wrapper");
        Case(!Effect(Audit(w,legacy,n=>n["ReceiptId"]="wrong")),"ticket");
        Case(!Effect(Audit(w,legacy,n=>n["ToolCallId"]="wrong")),"call");
        Case(!Effect(Audit(w,legacy,n=>n["Observation"]!["ActionIds"]![0]="wrong")),"action");
        Case(!Effect(Audit(w,legacy,n=>n["Delivery"]!["InputObservation"]=276)),"stale-input");
        Case(!Effect(Audit(w,legacy,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=When(19))),"time");
        Case(!Effect(Audit(w,legacy,null,n=>n["Stage"]="post_accept")),"stage");
        Case(!Effect(Audit(w,legacy,null,n=>n["Seq"]=9)),"interleaved");
        Case(!Effect(Audit(w,legacy,null,n=>n["Seat"]=2)),"foreign-view");
        Case(!Effect(Audit(w,legacy,null,n=>n["Sha256"]=Digest("start"))),"replayed-view");
        JsonNode Relation(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!;
        JsonNode Conflict(JsonNode n)=>Relation(n)["Conflict"]!;
        JsonNode Rows(JsonNode n)=>n["Diplomacy"]!["Demands"]!;
        void Deny(string label,Action<JsonNode> mutation)=>Case(ReadRefusedBundle(w with{After=edit(w.After,mutation)})==null,label);
        Deny("wrong-refuser",n=>Conflict(n)["LastRefuserEmpireIndex"]=2);
        Deny("missing-refuser",n=>Conflict(n)["LastRefuserEmpireIndex"]=null);
        Deny("only-stall-cleared",n=>Conflict(n)["CrisisStatus"]="OnGoing");
        Deny("stalled",n=>Conflict(n)["HasStalled"]=true);
        Deny("missing-demand-source",n=>Conflict(n)["DemandSourcesRead"]=false);
        Deny("enforced",n=>Conflict(n)["MustAnswerEnforcedDemand"]=true);
        Deny("locked",n=>Relation(n)["AvailableActions"]![0]!["IsAvailable"]=true);
        Deny("stale-proposals",n=>Relation(n)["AvailableActions"]![3]!["FailureFlags"]="NoOtherHasDemand");
        Deny("unknown-support",n=>Relation(n)["TheirWarSupportKnown"]=false);
        Deny("changed-terms",n=>Rows(n)[1]!["MoneyValueExact"]=1999);
        Deny("lost-row",n=>Rows(n).AsArray().RemoveAt(0));
        Deny("duplicated-reference",n=>Rows(n)[1]!["IncomingReference"]=Rows(n)[2]!["IncomingReference"]!.GetValue<string>());
        Deny("alias",n=>Rows(n)[0]!["Index"]=9);
        Deny("counterclaim",n=>Rows(n)[0]!["InitiatorEmpireIndex"]=1);
        Deny("data-outside-review",n=>Rows(n)[0]!["WarScoreCost"]=3);
        Deny("snapshot-omission",n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy"));
        Deny("same-observation",n=>n["Meta"]!["SeatObservationSequence"]=277);
        Deny("wrong-empire",n=>n["Meta"]!["EmpireGuid"]=32);
        Deny("wrong-load",n=>n["Meta"]!["LoadId"]="other");
        Deny("wrong-frame",n=>n["Meta"]!["SandboxFrame"]=638);
        Deny("currency",n=>n["Economy"]!["MoneyStockRaw"]=612215);
        Deny("changed-funds",n=>{var e=n["Economy"]!;e["MoneyStockRaw"]=612213;e["MoneyStockExact"]=612.213m;e["MoneyStock"]=612.213m;});
        Case(ReadRefusedBundle(w with{Parameters=edit(p,n=>n["review"]=Digest("other"))})==null,"other-review");
        Case(ReadRefusedBundle(w with{Primary=edit(row,n=>n["IsTimeout"]=true)})==null,"timeout");
        Case(ReadRefusedBundle(w with{Before=edit(w.Before,n=>Conflict(n)["LastRefuserEmpireIndex"]=1)})==null,"previous-refusal");
        var inactive=w with{Before=edit(w.Before,n=>Relation(n)["AvailableActions"]![0]!["CanAfford"]=false)};
        Case(Feedback(Audit(inactive,legacy)) && !Feedback(Audit(inactive,legacy+quote)),"quote-unavailable");
        var unseen=w with{Before=edit(w.Before,n=>n["Meta"]!["KnownFameStandings"]=new JsonArray())};
        Case(!Feedback(Audit(unseen,legacy+quote)),"unseen-quote");
        var duplicate=w with{After=edit(w.After,n=>n["Meta"]!["KnownFameStandings"]!.AsArray().Add(new JsonObject{{"EmpireIndex",2}}))};
        Case(!Feedback(Audit(duplicate,legacy+quote)),"duplicated-quote-partner");
        var world=w with{After=edit(w.After,n=>n["Meta"]!["WorldWrap"]=true)};
        Case(!Feedback(Audit(world,legacy+quote)),"different-map-quote");
        // Re-sign the whole review after changing both endpoints. Equal totals alone do not bind each term.
        ActionWitness ReplaceTerms(Action<JsonNode> change){
            var first=edit(w.Before,n=>change(Rows(n)));var newRows=first.P("Diplomacy").List("Demands").ToArray();
            var last=edit(w.After,n=>n["Diplomacy"]!["Demands"]=JsonSerializer.SerializeToNode(newRows));
            return w with{Before=first,After=last,Parameters=edit(p,n=>n["review"]=ResponseReview(newRows,1,2,50,"RefuseDemands"))};
        }
        Case(ReadRefusedBundle(ReplaceTerms(n=>{
            n[0]!["MoneyValue"]=1999;n[0]!["MoneyValueExact"]=1999;
            n[1]!["MoneyValue"]=2001;n[1]!["MoneyValueExact"]=2001;
        }))==null,"same-total-substitution");
        Case(ReadRefusedBundle(ReplaceTerms(n=>n[0]!["Index"]=91))==null,"resealed-index");
        Case(ReadRefusedBundle(ReplaceTerms(n=>n[0]!["IncomingReference"]=n[1]!["IncomingReference"]!.GetValue<string>()))==null,"resealed-duplicate");
        Case(ReadRefusedBundle(ReplaceTerms(n=>n[0]!["ConversionGainExact"]=0))==null,"conversion");

        SimulationWitness Native(bool late){
            int frame=late?637:634;
            object Holder(int viewer){
                object[] sent=viewer==1?Array.Empty<object>():Enumerable.Range(0,3).Select(i=>(object)new{
                    Viewer=2,Target=1,Created=50,Count=1,Kind="UnprovokedAttack",Gain="Money",Money=2000,
                    Active=true,Valid=false,StoredValidity=false,EffectiveMoneyValidity=true,Slot=late?i:2-i}).ToArray();
                return new{Seat=viewer,IsAlive=true,Simulation=new{Seat=viewer,Frame=frame+1,
                    TermReadback=1,PersonalReadback=1,BilateralReadback=1,OutgoingDemands=sent,
                    Partners=new[]{new{Peer=3-viewer,Viewer=viewer,Since=25,State="Peace",Stalled=viewer==1 && !late,
                        Updated=late?635:613,Treaty=(string?)null}}}};
            }
            var sample=D(new{Version=1,DetailSchema=3,Game="g",Load="l",Token="scope",Process=1,
                Turn=50,Frame=frame,One=1000,Tiles=120,TermReadback=1,PersonalReadback=1,BilateralReadback=1,
                BeganUtc=When(late?16:6),Utc=When(late?18:8),Seats=new[]{Holder(1),Holder(2)}});
            var sim=sample.List("Seats").First().P("Simulation");
            return new(50,1,frame,10,12,1000,sim,Digest(sim.GetRawText()),sample);
        }
        var a=Native(false);var b=Native(true);
        var context=ObserveTarget(w,a,b,Index(true),initial);
        Case(context.State=="ContextOnly" && context.Evidence=="StallClearedSameMoneyBundleNoNativeRefuserOrCrisis","no-direct-refusal");
        Case(ObserveTarget(w,a,b,Index(true),[]).State!="ContextOnly","needs-bound-player-transition");
        JsonNode Sent(JsonNode n)=>n["Seats"]![1]!["Simulation"]!["OutgoingDemands"]!;
        void NoNative(string name,Action<JsonNode> mutation){
            var root=edit(b.Snapshot,mutation);var own=root.List("Seats").First().P("Simulation");
            var stale=b with{Snapshot=root,Actual=own,NativeSha256=Digest(own.GetRawText())};
            Case(!RefusalPublication(w,fact,a,stale),name);
        }
        NoNative("native-slot",n=>Sent(n)[1]!["Slot"]=0);
        NoNative("native-group",n=>Sent(n)[1]!["Count"]=2);
        NoNative("native-valid",n=>Sent(n)[1]!["Valid"]=true);
        NoNative("native-effective",n=>Sent(n)[1]!["EffectiveMoneyValidity"]=false);
        NoNative("native-substitution",n=>{Sent(n)[0]!["Money"]=1999;Sent(n)[1]!["Money"]=2001;});
        NoNative("native-stall",n=>n["Seats"]![0]!["Simulation"]!["Partners"]![0]!["Stalled"]=true);
        NoNative("native-mirror-time",n=>n["Seats"]![1]!["Simulation"]!["Partners"]![0]!["Updated"]=634);
        NoNative("native-absent",n=>Sent(n).AsArray().RemoveAt(0));
        NoNative("native-owner",n=>Sent(n)[0]!["Viewer"]=1);
        NoNative("native-reverse",n=>n["Seats"]![0]!["Simulation"]!["OutgoingDemands"]=Sent(n).DeepClone());
        NoNative("native-version",n=>n["TermReadback"]=0);
        NoNative("native-process",n=>n["Process"]=2);
        NoNative("native-load",n=>n["Load"]="different");
        NoNative("native-late",n=>n["Utc"]=When(21));
        NoNative("native-overlap",n=>n["BeganUtc"]=When(10));
    }
}
