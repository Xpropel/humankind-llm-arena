using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RunDiplomaticClosureControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const int me=1,peer=0,third=2,turn=9;
        var clock=DateTimeOffset.UnixEpoch.AddHours(1);
        var receipt=Data(new{OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true,
            IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=(string?)null,ActionId="sample",
            ActionType="diplomatic_action",OrderType="OrderDiplomaticAction"});
        var incoming=Data(new{InitiatorEmpireIndex=peer,TargetEmpireIndex=me,Index=17,TurnCreated=turn,
            Status="Valid",GrievanceType="NotJoiningWar",GrievanceCount=1,TargetGainType="DiplomaticAction",TargetGainParamName="",
            TargetTerritoryIndex=-1,MoneyValue=(int?)null,MoneyValueExact=(int?)null,ConversionGain=(int?)null,ConversionGainExact=(int?)null,
            IncomingReference=Digest("visible-selector")});
        var proposal=Data(new{TreatyType="EndWar",PropositionStatus="Proposed",InitiatorEmpireIndex=peer,SignerEmpireIndex=me,
            TurnProposed=turn,Bribe=(int?)null,BribeExact=(int?)null});
        var visible=Data(new{Category="EndWar",Status="Proposed",InitiatorEmpireIndex=peer,SignerEmpireIndex=me,
            TurnProposed=turn,Bribe=(int?)null,BribeExact=(int?)null});
        var levels=new{Military="JoinBattle",Economical="FreeTrade",Cultural="EnterCity",Information="ShareVision"};
        foreach(bool treaty in new[]{false,true}){
            string op=treaty?"SignTreaty":"AcceptDemands";
            string label=treaty?"closure.endwar.":"closure.incoming.";
            string review=treaty?TermReview(proposal,false,me,peer):ResponseReview([incoming],me,peer,turn,op);
            J Sent(bool post){
                int f=post?15:12;
                var rel=Data(new{OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState=treaty?(post?"Peace":"War"):"Alliance",
                    TurnWhenStateBegun=treaty && post?turn:8,IsAtWar=treaty && !post,WarStartingTurn=treaty && !post?8:-1,
                    WarInitiatorEmpireIndex=treaty && !post?me:-1,CurrentLevels=levels,MyWarSupport=55,TheirWarSupport=50,
                    ExternalTrade=new{TradeFailureFlags="None"},PendingTreatyPropositions=treaty && !post?new[]{proposal}:Array.Empty<J>(),
                    Conflict=new{ViewerEmpireIndex=me,PartnerEmpireIndex=peer,Treaty=treaty && !post?(J?)visible:null,
                        CrisisStatus=!treaty && !post?"OnGoing":"None",HasStalled=!post && !treaty,LastRefuserEmpireIndex=(int?)null,
                        DemandSourcesRead=true,MustAnswerEnforcedDemand=false},
                    AvailableActions=new[]{new{Action=op,IsAvailable=!post,CanAfford=true,FailureFlags=post?"OtherHasNoDemand":"None",
                        DestinationState=treaty?"Peace":"Alliance",MyWarSupportGain=10,MyWarSupportGainExact=10}}});
                var foreign=Data(new{OtherEmpireIndex=third,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState=post?"War":"Peace",
                    TurnWhenStateBegun=post?turn:7,IsAtWar=post,WarStartingTurn=post?turn:-1,WarInitiatorEmpireIndex=post?me:-1,
                    CurrentLevels=levels,Conflict=new{ViewerEmpireIndex=me,PartnerEmpireIndex=third}});
                return Data(new{Meta=new{GameId="mock",LoadId="mock-load",BridgeVersion="0.6.20",EmpireIndex=me,Turn=turn,IsAlive=true,
                    SandboxFrame=f,SeatObservationSequence=f,WorldWidth=4,WorldHeight=2,CapturedAtUtc=clock.AddSeconds(f)},UnavailableSections=Array.Empty<string>(),
                    Diplomacy=new{MajorRelations=treaty?new[]{rel}:new[]{rel,foreign},Demands=!treaty && !post?new[]{incoming}:Array.Empty<J>()}});
            }
            SimulationWitness Native(bool post){
                int f=post?15:12;
                var nativeTreaty=new{Initiator=peer,Signer=me,Turn=turn,Category="EndWar",Status="Proposed",Bribe=-500};
                J Row(int viewer,int partner,bool warPeer)=>Data(new{Viewer=viewer,Peer=partner,Updated=post?13:11,
                    Since=warPeer?(post?turn:7):treaty && post?turn:8,State=warPeer?(post?"War":"Peace"):treaty?(post?"Peace":"War"):"Alliance",
                    War=warPeer && post || !warPeer && treaty && !post?new{Initiator=me,Turn=warPeer?turn:8}:null,
                    Treaty=!warPeer && treaty && !post?nativeTreaty:null,Levels=levels,Stalled=viewer==me && !post && !treaty && !warPeer});
                var act=Data(new{Seat=me,Frame=f+1,BilateralReadback=1,Partners=treaty?new[]{Row(me,peer,false)}:
                    new[]{Row(me,peer,false),Row(me,third,true)}});
                var claim=Data(new{Viewer=peer,Target=me,Created=turn,Kind="NotJoiningWar",Count=1,Gain="DiplomaticAction",
                    Active=true,Slot=3,StoredValidity=false,Valid=false,EffectiveMoneyValidity=(bool?)null,Money=(int?)null});
                var other=Data(new{Seat=peer,Frame=f+1,BilateralReadback=1,PersonalReadback=1,TermReadback=1,
                    Partners=new[]{Row(peer,me,false)},OutgoingDemands=!treaty && !post?new[]{claim}:Array.Empty<J>()});
                var snapshot=Data(new{DetailSchema=3,Game="mock",Load="mock-load",Turn=turn,Frame=f,One=1000,Tiles=8,
                    Utc=clock.AddSeconds(f).AddTicks(-1),Seats=new[]{new{Seat=me,Simulation=act},new{Seat=peer,Simulation=other}}});
                return new(turn,me,f,4,2,1000,act,Digest(act.GetRawText()),snapshot);
            }
            var a=Native(false);var b=Native(true);
            var w=new ActionWitness(turn,me,1,4,15,"diplomatic_action","OrderDiplomaticAction",
                Data(new{action=op,review,otherEmpireIndex="0"}),Data(new{action=op,empireId=peer}),Sent(false),Sent(true),"",null){Primary=receipt};
            if(!treaty)AgreementAcceptanceControls(check,edit,w,a,b);
            var fact=ReadClosure(w);
            check(fact!=null,label+"visible");
            if(fact==null)continue;
            string line=ClosureLine(fact);w=w with{Body=line};
            check(ClosureReceipt(w,fact) && ClosureTarget(w,a,b).State=="Match",label+"baseline");
            if(treaty){
                PeaceOpeningControls(check,edit,w,a,b);
                const string proposalDetail=" E0 proposed EndWar on T9. E1 signed on T9.";
                const string own=" War support from F12 to F15 was 55 -> 55 for E1.";
                const string both=" War support from F12 to F15 was 55 -> 55 for E1 and 50 -> 50 for E0.";
                ClosureFacts Details(bool previous,bool now)=>fact with{
                    Old=edit(fact.Old,n=>n["TheirWarSupportKnown"]=previous),
                    Now=edit(fact.Now,n=>n["TheirWarSupportKnown"]=now)};
                string one=line+proposalDetail+own;
                string full=line+proposalDetail+both;
                var all=Details(true,true);
                check(ReviewedPeaceLine(w,all)==full && ClosureReceipt(w with{Body=full},all),label+"double-read");
                check(ClosureReceipt(w,all) && !ClosureReceipt(w with{Body=one},all),label+"no-partial-claim");
                foreach(var pair in new[]{(true,false),(false,true),(false,false)}){
                    var hidden=Details(pair.Item1,pair.Item2);
                    check(ReviewedPeaceLine(w,hidden)==one && !ClosureReceipt(w with{Body=full},hidden),label+"hidden-"+pair);
                }
                foreach(string field in new[]{"E0 proposed","EndWar","on T9","E1 signed","F12","F15","55 ->","50 ->","for E0."})
                    check(!ClosureReceipt(w with{Body=full.Replace(field,"bad")},all),label+"altered-"+field);
                check(!ClosureReceipt(w with{Body=full+" Payment 0."},all) &&
                    !ClosureReceipt(w with{Body=full,Delivery="UnboundBody"},all),label+"payment-or-unbound");
                var hiddenSelf=fact with{Now=edit(fact.Now,n=>n["MyWarSupport"]=null)};
                check(ReviewedPeaceLine(w,hiddenSelf)==line+proposalDetail,label+"no-support");
            }else check(ReviewedPeaceLine(w,fact)==null,label+"not-peace");
            check(!ClosureReceipt(w with{Body="other\n"+line},fact),label+"no-suffix-evidence");
            if(!treaty){
                const string alert="- **[LIVE SIMULTANEOUS-TURN WAR ALERT]** Empire #2 is now at war with you. Direct war. Review current agreements and trade access on the diplomacy panel.";
                check(NamedWarAlert(w with{Body=line+"\n"+alert},fact),label+"war-alert");
                check(!NamedWarAlert(w,fact),label+"no-alert");
                check(!NamedWarAlert(w with{Body=line+"\n"+alert.Replace("#2","#0")},fact),label+"wrong-alert-peer");
                check(!NamedWarAlert(w with{Body=line+"\n"+alert+"\n"+alert},fact),label+"duplicate-alert");
                check(!NamedWarAlert(w with{Body=alert},fact),label+"alert-alone");
                check(!NamedWarAlert(w with{Body=line+"\nx"+alert},fact),label+"embedded-alert");
                check(!NamedWarAlert(w with{Body=line+"\n"+alert,Delivery="UnboundBody"},fact),label+"unbound-alert");
            }
            check(!ClosureReceipt(w with{Body=line+"\n"+line},fact),label+"no-double");
            check(!ClosureReceipt(w with{Body=line+"x"},fact),label+"no-trailing");
            check(!ClosureReceipt(w with{Delivery="UnboundBody"},fact),label+"body-required");
            check(!ClosureReceipt(w with{Body=line.Replace(treaty?"E0":"Empire #0",treaty?"E2":"Empire #2")},fact),label+"reply-party");
            foreach(var (name,bad) in new (string,ActionWitness)[]{
                ("wrong-seat",w with{Seat=2}),("wrong-turn",w with{T=8}),("wrong-frame",w with{Frame=16}),
                ("order",w with{Order="Other"}),("receipt",w with{Primary=edit(receipt,x=>x["IsTimeout"]=true)}),
                ("viewer",w with{After=edit(w.After,x=>x["Meta"]!["EmpireIndex"]=third)}),
                ("clock",w with{After=edit(w.After,x=>x["Meta"]!["CapturedAtUtc"]=clock.AddSeconds(12))}),
                ("observation",w with{After=edit(w.After,x=>x["Meta"]!["SeatObservationSequence"]=12)}),
                ("moved-load",w with{After=edit(w.After,x=>x["Meta"]!["LoadId"]="other")}),
                ("args",w with{Args=edit(w.Args,x=>x["empireId"]=third)}),
                ("review",w with{Parameters=edit(w.Parameters,x=>x["review"]=Digest("wrong"))}),
                ("extra",w with{Args=edit(w.Args,x=>x["extra"]=1)}),
                ("unavailable",w with{Before=edit(w.Before,x=>x["UnavailableSections"]!.AsArray().Add("Diplomacy"))}),
                ("unknown",w with{Before=edit(w.Before,x=>x["Diplomacy"]!["MajorRelations"]![0]!["IsFullyKnown"]=false)}),
                ("menu",w with{Before=edit(w.Before,x=>x["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["IsAvailable"]=false)})})
                check(ReadClosure(bad)==null && ClosureTarget(bad,a,b).State!="Match",label+name);
            JsonNode Acting(JsonNode x)=>x["Partners"]![0]!;
            JsonNode Opponent(JsonNode x)=>x["Seats"]![1]!["Simulation"]!;
            JsonNode OtherRow(JsonNode x)=>Opponent(x)["Partners"]![0]!;
            SimulationWitness EditNative(SimulationWitness v,Action<JsonNode> f,bool snapshot)=>snapshot?
                v with{Snapshot=edit(v.Snapshot,f)}:v with{Actual=edit(v.Actual,f)};
            void NativeBad(string k,bool post,bool snap,Action<JsonNode> editRow){
                var result=post?ClosureTarget(w,a,EditNative(b,editRow,snap)):ClosureTarget(w,EditNative(a,editRow,snap),b);
                check(result.State!="Match",label+k);
            }
            check(ClosureTarget(w,a with{Actual=edit(a.Actual,x=>Acting(x)["Levels"]=null)},b).State=="Unavailable",label+"levels-unread");
            check(ClosureTarget(w,a with{Snapshot=edit(a.Snapshot,x=>x["Tiles"]=9)},b).State=="Unavailable",label+"map-unbound");
            check(ClosureTarget(w,a with{Actual=edit(a.Actual,x=>x["Partners"]!.AsArray().Add(new JsonObject()))},b).State=="Unavailable",label+"missing-contact");
            NativeBad("peer-clock",false,true,x=>Opponent(x)["Frame"]=16);
            NativeBad("future-native",true,true,x=>x["Utc"]=clock.AddSeconds(15).AddTicks(1));
            NativeBad("wrong-native-load",false,true,x=>x["Load"]="other");
            NativeBad("absent-bilateral",true,true,x=>Opponent(x)["BilateralReadback"]=null);
            NativeBad("duplicate-peer",true,true,x=>x["Seats"]!.AsArray().Add(x["Seats"]![1]!.DeepClone()));
            NativeBad("native-party",true,false,x=>Acting(x)["Viewer"]=third);
            NativeBad("mirrored-party",true,true,x=>OtherRow(x)["Peer"]=third);
            NativeBad("mirrored-update",true,true,x=>OtherRow(x)["Updated"]=14);
            NativeBad("future-partner",true,false,x=>Acting(x)["Updated"]=18);
            NativeBad("different-level",false,true,x=>OtherRow(x)["Levels"]!["Military"]="Other");
            NativeBad("same-name",true,false,x=>x["Partners"]!.AsArray().Add(Acting(x).DeepClone()));
            if(treaty){
                foreach(var (name,change) in new (string,Action<JsonNode>)[]{
                    ("outbound",x=>x["InitiatorEmpireIndex"]=me),("unsigned",x=>x["SignerEmpireIndex"]=peer),
                    ("counter",x=>x["PropositionStatus"]="Countered"),("alliance",x=>x["TreatyType"]="Alliance"),
                    ("paid",x=>x["BribeExact"]=0),("future",x=>x["TurnProposed"]=turn+1)})
                    check(ReadClosure(w with{Before=edit(w.Before,z=>change(z["Diplomacy"]!["MajorRelations"]![0]!["PendingTreatyPropositions"]![0]!))})==null,label+"offer-"+name);
                check(!ClosureReceipt(w with{Body=line.Replace("Peace","Alliance")},fact),label+"wrong-state");
                NativeBad("wrong-signer",false,true,x=>OtherRow(x)["Treaty"]!["Signer"]=peer);
                NativeBad("wrong-proposer",false,false,x=>Acting(x)["Treaty"]!["Initiator"]=me);
                NativeBad("wrong-war",false,false,x=>Acting(x)["War"]!["Initiator"]=peer);
                NativeBad("price",false,true,x=>OtherRow(x)["Treaty"]!["Bribe"]=-501);
                NativeBad("missing-price",false,true,x=>OtherRow(x)["Treaty"]!["Bribe"]=null);
                NativeBad("known-cost",false,false,x=>Acting(x)["Treaty"]!["Bribe"]=0);
                NativeBad("no-peace",true,false,x=>Acting(x)["State"]="War");
                NativeBad("not-cleared",true,true,x=>OtherRow(x)["Treaty"]=new JsonObject());
            }else{
                foreach(var (name,change) in new (string,Action<JsonNode>)[]{
                    ("sender",x=>x["InitiatorEmpireIndex"]=third),("target",x=>x["TargetEmpireIndex"]=third),
                    ("money",x=>x["MoneyValueExact"]=5),("wrong-count",x=>x["GrievanceCount"]=2),
                    ("inactive",x=>x["Status"]="Invalid"),("other-term",x=>x["TargetGainType"]="Money"),
                    ("hidden",x=>x["IncomingReference"]=null),("wrong-param",x=>x["TargetGainParamName"]="Other")})
                    check(ReadClosure(w with{Before=edit(w.Before,z=>change(z["Diplomacy"]!["Demands"]![0]!))})==null,label+name);
                check(ReadClosure(w with{Before=edit(w.Before,x=>x["Diplomacy"]!["Demands"]!.AsArray().Add(x["Diplomacy"]!["Demands"]![0]!.DeepClone()))})==null,label+"multiple");
                check(ReadClosure(w with{After=edit(w.After,x=>x["Diplomacy"]!["Demands"]!.AsArray().Add(JsonNode.Parse(incoming.GetRawText())))})==null,label+"retained");
                check(ReadClosure(w with{After=edit(w.After,x=>x["Diplomacy"]!["MajorRelations"]![1]!["WarInitiatorEmpireIndex"]=third)})==null,label+"declared-on-us");
                check(!ClosureReceipt(w with{Body=line.Replace("D17","D18")},fact),label+"wrong-selector");
                check(!ClosureReceipt(w with{Body=line.Replace("+10","+11")},fact),label+"wrong-preview");
                JsonNode Entry(JsonNode x)=>Opponent(x)["OutgoingDemands"]![0]!;
                NativeBad("unmeasured",false,true,x=>Opponent(x)["OutgoingDemands"]=null);
                NativeBad("wrong-target",false,true,x=>Entry(x)["Target"]=third);
                NativeBad("bad-gain",false,true,x=>Entry(x)["Gain"]="Money");
                NativeBad("bad-status",false,true,x=>Entry(x)["StoredValidity"]=true);
                NativeBad("inactive-slot",false,true,x=>Entry(x)["Active"]=false);
                NativeBad("duplicate-slot",false,true,x=>Opponent(x)["OutgoingDemands"]!.AsArray().Add(Entry(x).DeepClone()));
                NativeBad("bad-military",true,false,x=>x["Partners"]![1]!["War"]!["Initiator"]=third);
                NativeBad("new-at-other-tick",true,false,x=>x["Partners"]![1]!["Updated"]=14);
                NativeBad("no-war",true,false,x=>x["Partners"]![1]!["War"]=null);
                NativeBad("no-observer",true,true,x=>Opponent(x)["TermReadback"]=null);
                NativeBad("remaining",true,true,x=>Opponent(x)["OutgoingDemands"]!.AsArray().Add(JsonNode.Parse(a.Snapshot.List("Seats").Last().P("Simulation").List("OutgoingDemands").Single().GetRawText())));
            }
        }
    }
}
