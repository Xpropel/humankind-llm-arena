using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static (ActionWitness W,J Row,J Tool,J Pre,J Post) RefusedHistoryFixture(string message="synthetic")
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string When(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string id="refusal-order",receipt="8fb45f563b1843c08e51911d2525fcea";
        var terms=new[]{50,53,50,53,50}.Select((date,i)=>{
            string reference=Digest("retained-money-"+i);
            return D(new{Index=RefusalDisplayId(reference,1,2),IncomingReference=reference,
                InitiatorEmpireIndex=2,TargetEmpireIndex=1,TurnCreated=date,Status="Valid",
                GrievanceType="UnprovokedAttack",GrievanceCount=1,TargetGainType="Money",
                TargetGainParamName="",TargetTerritoryIndex=-1,MoneyValue=2000,MoneyValueExact=2000,
                ConversionGain=(int?)null,ConversionGainExact=(int?)null,WarScoreCost=(int?)null,WarScoreCostExact=(int?)null});
        }).ToArray();
        var args=D(new{action="RefuseDemands",empireId=2});
        var p=D(new{action="RefuseDemands",otherEmpireIndex="2",review=ResponseReview(terms,1,2,59,"RefuseDemands")});
        J Relation(bool last){
            object Menu(string op,bool available,string flags)=>new{Action=op,IsAvailable=available,CanAfford=true,FailureFlags=flags};
            string state=last?"DemandRefused":"None";
            return D(new{OtherEmpireIndex=2,OtherIsAlive=true,IsFullyKnown=true,IsAtWar=false,DiplomaticState="Peace",
                TurnWhenStateBegun=25,MyWarSupport=100,TheirWarSupport=100,TheirWarSupportKnown=true,
                Conflict=new{ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState="Peace",Treaty=(object?)null,
                    CrisisStatus=last?"DemandRefused":"OnGoing",LastRefuserEmpireIndex=last?1:(int?)null,
                    DemandSourcesRead=true,MustAnswerEnforcedDemand=false,HasStalled=!last,SurrenderSlotsRead=(bool?)null},
                ExternalTrade=new{TradeFailureFlags="OnGoingCrisis"},
                AvailableActions=new[]{Menu("AcceptDemands",!last,state),Menu("RefuseDemands",!last,state),
                    Menu("StallForTime",false,last?"WrongTreatyStatus":"AlreadyStalling"),
                    Menu("ProposeMilitaryAgreement",false,"OtherHasDemand"),Menu("ProposeAllianceTreaty",false,"OtherHasDemand")}});
        }
        J View(bool last)=>D(new{
            Meta=new{Turn=59,EmpireIndex=1,EmpireGuid=17,IsReady=false,IsAlive=true,NumberOfMajorEmpires=4,
                GameId="game",LoadId="load",BridgeVersion="0.6.20",WorldWidth=76,WorldHeight=43,WorldWrap=true,
                SandboxFrame=last?147:144,SeatObservationSequence=last?72:70,CapturedAtUtc=When(last?20:10),
                KnownFameStandings=new[]{new{EmpireIndex=2,IsAlive=true}}},
            UnavailableSections=Array.Empty<string>(),
            Diplomacy=new{GrievanceViewerEmpireIndex=1,MajorRelations=new[]{Relation(last)},
                Demands=last?terms.Reverse().ToArray():terms},
            Economy=new{FixedPointScale=1000,MoneyStock=2285.112m,MoneyStockExact=2285.112m,MoneyStockRaw=2285112}});
        J Projection(bool last){
            var r=Relation(last);var c=r.P("Conflict");
            var subset=(last?terms.Reverse().ToArray():terms).Select(x=>new{
                Index=x.I("Index"),TurnCreated=x.I("TurnCreated"),InitiatorEmpireIndex=2,TargetEmpireIndex=1,Status="Valid"});
            return D(new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{
                ActionId=id,OtherEmpireIndex=2,DiplomaticState="Peace",IsAtWar=false,
                CrisisStatus=c.S("CrisisStatus"),LastRefuserEmpireIndex=c.P("LastRefuserEmpireIndex"),
                HasStalled=!last,DemandSourcesRead=true,MustAnswerEnforcedDemand=false,SurrenderSlotsRead=(bool?)null,
                Treaty=(object?)null,Demands=subset.ToArray(),Terms=Array.Empty<object>()}}});
        }
        string body="SUCCESS: "+message;
        var row=D(new{Turn=59,Round=4,EmpireIndex=1,SubPhaseIndex=1,PhaseKind="Interactive",ActionId=id,
            ToolCallId=id,ReceiptId=receipt,OrderType="OrderDiplomaticAction",ActionType="diplomatic_action",
            Succeeded=true,IsTimeout=false,Outcome="Applied",OutcomeKind=1,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,
            EngineFailureFlags=Array.Empty<string>(),Parameters=p,VerificationMessage=message});
        var tool=D(new{Turn=59,Round=4,EmpireIndex=1,ToolName="diplomacy",ProviderCallSequence=52,ToolCallId=id,
            ReceiptId=receipt,Succeeded=true,OrderRows=1,VerifiedActions=1,PendingVerification=false,IsEndTurnGate=false,
            ArgumentsJson=args.GetRawText(),Delivery=new{Schema=1,InputFrame=144,ReturnedFrame=147,
                InputObservation=70,ReturnedObservation=72,InputCapturedAtUtc=When(10),ReturnedCapturedAtUtc=When(20),
                BodyChars=body.Length,BodySha256=Digest(body)},
            Observation=new{Turn=59,EmpireIndex=1,GameId="game",LoadId="load",ActionIds=new[]{id},
                InputFrame=144,ReturnedFrame=147,Input=Projection(false),Returned=Projection(true)}});
        J Site(bool last)=>D(new{Turn=59,Seat=1,ToolName="diplomacy",ActionId=id,ActionType="diplomatic_action",
            Seq=last?60:59,Stage=last?"post_settle":"pre_action",SandboxFrame=last?147:144,Sha256=Digest(last?"later":"earlier")});
        var w=new ActionWitness(59,1,1,4,147,"diplomatic_action","OrderDiplomaticAction",p,args,View(false),
            View(true),body,null){Primary=row,ExactReceiver=54};
        return (w,row,tool,Site(false),Site(true));
    }

    static void RefusedHistoryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Case(bool ok,string name)=>check(ok,"refused-history."+name);
        var (w,row,tool,pre,post)=RefusedHistoryFixture();
        var before=w.Before;var after=w.After;
        var proof=ReadRefusedDemandEvidence(w);
        Case(proof is {Peer:2,First:144,Since:25,Stock:2285.112m,Mine:100,Theirs:100,OfferAvailable:false} &&
            proof.Ids.Length==5 && proof.Terms.Length==5 && proof.Ids.SequenceEqual(proof.Ids.Order()) &&
            proof.Terms.Count(x=>x.Date==50)==3 && proof.Terms.Count(x=>x.Date==53)==2 &&
            proof.Ids.Zip(proof.Terms).All(x=>before.P("Diplomacy").List("Demands")
                .Count(k=>k.I("Index")==x.First && k.I("TurnCreated")==x.Second.Date)==1),"paired-alias-and-date");
        Case(ReadRefusedBundle(w)==null,"not-this-turn");
        Case(RefusedDemandOrderBound(w,row,tool,pre,post),"observations");
        Check[] Run(ActionWitness subject,J ticket,J line,J first,J last){
            var runner=new Trial(new TransitControl([ticket],[line]));
            runner.CheckDiplomatic(subject,line,first,last,ticket,subject.ExactReceiver);
            return runner.checks.ToArray();
        }
        bool Match(Check[] list)=>list.Count(c=>c.Stage=="GameEffect" &&
            c.Key==RefusedDemandEvidenceKey && c.Status=="Match")==1;
        var game=Run(w,row,tool,pre,post);
        HistoricalPublicationControls(w,game,check,edit);
        Case(Match(game) && !game.Any(x=>x.Stage=="FeedbackFacts" && x.Status=="Match") &&
            !game.Any(x=>x.Stage=="RefusalPriceScope"),"effect-without-content-credit");
        Case(Match(Run(w with{ExactReceiver=0,Delivery="LastBatch"},row,tool,pre,post)),"delivery-independent");
        Case(!Match(Run(w,row,tool,pre,edit(post,x=>x["Seq"]=61))),"unbound-no-effect");
        JsonNode Relation(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!;
        JsonNode Crisis(JsonNode n)=>Relation(n)["Conflict"]!;
        JsonNode Terms(JsonNode n)=>n["Diplomacy"]!["Demands"]!;
        JsonNode Choice(JsonNode n,string side="Returned")=>n["Observation"]![side]!["Selections"]![0]!;
        void Deny(string name,Action<JsonNode> mutate,bool initial=false){
            var x=initial?w with{Before=edit(before,mutate)}:w with{After=edit(after,mutate)};
            Case(ReadRefusedDemandEvidence(x)==null,name);
        }
        Deny("issuer",n=>Crisis(n)["LastRefuserEmpireIndex"]=2);
        Deny("absent-refuser",n=>Crisis(n).AsObject().Remove("LastRefuserEmpireIndex"));
        Deny("prior-refusal",n=>Crisis(n)["LastRefuserEmpireIndex"]=1,true);
        Deny("no-stall",n=>Crisis(n)["HasStalled"]=false,true);
        Deny("uncleared",n=>Crisis(n)["HasStalled"]=true);
        Deny("no-crisis-transition",n=>Crisis(n)["CrisisStatus"]="OnGoing");
        Deny("enforced",n=>Crisis(n)["MustAnswerEnforcedDemand"]=true);
        Deny("omitted-sources",n=>Crisis(n)["DemandSourcesRead"]=false);
        Deny("at-war",n=>Relation(n)["IsAtWar"]=true);
        Deny("trading",n=>Relation(n)["ExternalTrade"]!["TradeFailureFlags"]="None");
        Deny("unknown-ws",n=>Relation(n)["TheirWarSupportKnown"]=false);
        Deny("ws-delta",n=>Relation(n)["MyWarSupport"]=99);
        Deny("refuse-still-open",n=>Relation(n)["AvailableActions"]![1]!["IsAvailable"]=true);
        Deny("stall-reason",n=>Relation(n)["AvailableActions"]![2]!["FailureFlags"]="AlreadyStalling");
        Deny("hidden-cost",n=>Relation(n)["AvailableActions"]![0]!.AsObject().Remove("CanAfford"),true);
        Deny("duplicate-refusal",n=>Relation(n)["AvailableActions"]!.AsArray().Add(
            Relation(n)["AvailableActions"]![1]!.DeepClone()));
        Deny("proposal-unlocked",n=>Relation(n)["AvailableActions"]![3]!["IsAvailable"]=true);
        Deny("absent-contact",n=>n["Meta"]!["KnownFameStandings"]!.AsArray().Clear());
        Deny("not-alive",n=>n["Meta"]!["KnownFameStandings"]![0]!["IsAlive"]=false);
        Deny("width",n=>n["Meta"]!["WorldWidth"]=77);
        Deny("load",n=>n["Meta"]!["LoadId"]="other");
        Deny("seat",n=>n["Meta"]!["EmpireIndex"]=2);
        Deny("observation",n=>n["Meta"]!["SeatObservationSequence"]=70);
        Deny("time",n=>n["Meta"]!["CapturedAtUtc"]=before.P("Meta").S("CapturedAtUtc"));
        Deny("raw-money",n=>n["Economy"]!["MoneyStockRaw"]=2285113);
        Deny("lost",n=>Terms(n).AsArray().RemoveAt(1));
        Deny("same-price-new-date",n=>Terms(n)[1]!["TurnCreated"]=51);
        Deny("same-price-swapped-alias",n=>{var a=Terms(n);var x=a[0]!["TurnCreated"]!.GetValue<int>();
            a[0]!["TurnCreated"]=a[1]!["TurnCreated"]!.GetValue<int>();a[1]!["TurnCreated"]=x;});
        ActionWitness Reseal(Action<JsonNode> change){
            var b=edit(before,n=>change(Terms(n)));
            var terms=b.P("Diplomacy").List("Demands").ToArray();
            var f=edit(after,n=>n["Diplomacy"]!["Demands"]=JsonSerializer.SerializeToNode(terms));
            return w with{Before=b,After=f,Parameters=edit(w.Parameters,n=>
                n["review"]=ResponseReview(terms,1,2,59,"RefuseDemands"))};
        }
        void NoTerms(string name,Action<JsonNode> change)=>Case(ReadRefusedDemandEvidence(Reseal(change))==null,name);
        NoTerms("current-mixed",n=>n[0]!["TurnCreated"]=59);
        NoTerms("future",n=>n[0]!["TurnCreated"]=60);
        NoTerms("previous-state",n=>n[0]!["TurnCreated"]=24);
        NoTerms("one-age",n=>{foreach(var x in n.AsArray())x!["TurnCreated"]=50;});
        NoTerms("equal-aggregate",n=>{n[0]!["MoneyValue"]=1999;n[0]!["MoneyValueExact"]=1999;
            n[1]!["MoneyValue"]=2001;n[1]!["MoneyValueExact"]=2001;});
        NoTerms("reused-row",n=>n[1]=n[0]!.DeepClone());
        NoTerms("forged-label",n=>n[1]!["Index"]=2);
        NoTerms("cost",n=>n[0]!["WarScoreCostExact"]=0);
        NoTerms("lost-cost",n=>n[0]!.AsObject().Remove("WarScoreCost"));
        NoTerms("invalid",n=>n[0]!["Status"]="Invalid");
        NoTerms("territory",n=>n[0]!["TargetTerritoryIndex"]=3);
        NoTerms("other-gain",n=>n[0]!["TargetGainType"]="DiplomaticAction");
        NoTerms("other-party",n=>n[0]!["InitiatorEmpireIndex"]=0);
        NoTerms("multiple",n=>n[0]!["GrievanceCount"]=2);
        var fresh=Reseal(n=>{foreach(var x in n.AsArray())x!["TurnCreated"]=59;});
        Case(ReadRefusedBundle(fresh) is {OfferAvailable:true} && ReadRefusedDemandEvidence(fresh)==null,"legacy-separate");
        Case(ReadRefusedDemandEvidence(w with{Parameters=edit(w.Parameters,x=>x["review"]=Digest("other"))})==null,"review");
        Case(ReadRefusedDemandEvidence(w with{Args=edit(w.Args,x=>x["empireId"]="2")})==null,"peer-type");
        Case(ReadRefusedDemandEvidence(w with{Primary=edit(row,x=>x["IsTimeout"]=true)})==null,"timeout");
        void NoTool(string name,Action<JsonNode> mutate)=>Case(!RefusedDemandOrderBound(w,row,edit(tool,mutate),pre,post),name);
        NoTool("old-gate",n=>n["IsEndTurnGate"]=true);
        NoTool("wrong-receipt",n=>n["ReceiptId"]="different");
        NoTool("wrong-action",n=>n["Observation"]!["ActionIds"]![0]="other");
        NoTool("wrong-picked",n=>Choice(n)["ActionId"]="other");
        NoTool("prior-offer",n=>Choice(n,"Input")["LastRefuserEmpireIndex"]=1);
        NoTool("missing-field",n=>Choice(n,"Input").AsObject().Remove("LastRefuserEmpireIndex"));
        NoTool("terms",n=>Choice(n)["Terms"]!.AsArray().Add(1));
        NoTool("extra-selector",n=>n["Observation"]!["Input"]!["Selections"]!.AsArray().Add(Choice(n,"Input").DeepClone()));
        NoTool("mistimed",n=>n["Delivery"]!["ReturnedObservation"]=71);
        NoTool("cut-row",n=>Choice(n)["Demands"]!.AsArray().RemoveAt(1));
        NoTool("order",n=>{var a=Choice(n)["Demands"]!;var x=a[0]!.DeepClone();
            a[0]=a[1]!.DeepClone();a[1]=x;});
        NoTool("extra-data",n=>Choice(n)["Demands"]![0]!["Alias"]=0);
        Case(!RefusedDemandOrderBound(w,edit(row,x=>x["PostOrderResponseValue"]=0),tool,pre,post),"invalid-post");
        Case(!RefusedDemandOrderBound(w,row,tool,pre,edit(post,x=>x["Sha256"]=pre.S("Sha256"))),"duplicate-view");
        Case(!RefusedDemandOrderBound(w,row,tool,pre,edit(post,x=>x["Stage"]="post_accept")),"other-stage");
    }
}
