using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static readonly string[] AllianceTopics=["Military","Economical","Cultural","Information"];
    static bool KnownLevel(string id)=>id is not ("" or "Unknown" or "None") && id.Length<=64 &&
        id.All(x=>x=='_' || char.IsAsciiLetterOrDigit(x));

    static bool AllianceOffer(ActionWitness w,int peer)
    {
        int seat=w.Seat,t=w.T;
        var p=w.Parameters;var arg=w.Args;
        if(peer<0 || seat<0 || peer==seat || t<1 || w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" ||
            !UniqueKeys(p) || !UniqueKeys(arg) || p.EnumerateObject().Count()!=3 || arg.EnumerateObject().Count()!=2 ||
            arg.S("action")!="SignTreaty" || arg.I("empireId")!=peer || p.S("action")!="SignTreaty" ||
            p.S("otherEmpireIndex")!=peer.ToString() || p.S("review").Length!=64)return false;
        var a=Peer(w.Before,seat,peer);var b=Peer(w.After,seat,peer);
        if(!a.Known() || !b.Known() || a.S("DiplomaticState")!="Peace" || b.S("DiplomaticState")!="Alliance" ||
            b.I("TurnWhenStateBegun")!=t || a.I("TurnWhenStateBegun")<0 || a.I("TurnWhenStateBegun")>t ||
            new[]{a,b}.Any(x=>!x.B("IsFullyKnown") || !x.B("OtherIsAlive") ||
                x.P("IsAtWar").ValueKind!=JsonValueKind.False || !HasRows(x,"PendingTreatyPropositions")) ||
            a.List("PendingTreatyPropositions").Take(2).ToArray() is not [var offer] || b.List("PendingTreatyPropositions").Any() ||
            b.At("Conflict.Treaty").ValueKind!=JsonValueKind.Null)return false;
        var conflict=a.At("Conflict.Treaty");
        return offer.S("TreatyType")=="Alliance" && offer.I("TurnProposed")>=0 && offer.I("TurnProposed")<=t &&
            offer.S("PropositionStatus") is "Proposed" or "Countered" && offer.P("BribeExact").D()>=0 &&
            p.S("review")==TermReview(offer,false,seat,peer) && p.S("review")==TermReview(conflict,true,seat,peer);
    }

    static bool AllianceSides(J one,J other,J shown,int seat,int peer,int turn,int scale,bool signed)
    {
        if(seat<0 || peer<0 || seat==peer || turn<=0 || scale<=0 || !SameContact(one,shown,seat,peer) ||
            other.I("Viewer")!=peer || other.I("Peer")!=seat || one.I("Updated")<0 || one.I("Updated")!=other.I("Updated"))return false;
        foreach(var sim in new[]{one,other}){
            if(sim.S("State")!=(signed?"Alliance":"Peace") || sim.S("State")!=shown.S("DiplomaticState") ||
                sim.I("Since")!=shown.I("TurnWhenStateBegun") || sim.I("Since")<0 || sim.I("Since")>turn ||
                signed && sim.I("Since")!=turn || sim.P("War").ValueKind!=JsonValueKind.Null ||
                !ActiveTerms(sim.P("Treaty"),shown.At("Conflict.Treaty"),seat,peer,turn))return false;
            if(signed){
                if(sim.P("Treaty").ValueKind!=JsonValueKind.Null)return false;
            }else if(sim.At("Treaty.Category").Value()!="Alliance" ||
                sim.At("Treaty.Status").Value() is not ("Proposed" or "Countered") ||
                sim.At("Treaty.Initiator").D()!=peer || sim.At("Treaty.Signer").D()!=seat ||
                NativeDecimal(sim.At("Treaty.Bribe"),scale) is not decimal quote || quote<0 ||
                quote!=shown.At("Conflict.Treaty.BribeExact").D())return false;
            if(!AllianceTopics.All(x=>KnownLevel(sim.P("Levels").S(x)) &&
                sim.P("Levels").S(x)==shown.P("CurrentLevels").S(x)))return false;
        }
        return true;
    }

    static TargetAssessment SignedAlliance(ActionWitness w,SimulationWitness a,SimulationWitness b,int peer)
    {
        if(!AllianceOffer(w,peer))return Unread("OutsideIncomingAlliance");
        var prior=OpposingInput(a,peer);var result=OpposingInput(b,peer);
        if(prior.I("BilateralReadback")!=1 || result.I("BilateralReadback")!=1)return Unread("NoSameClockEmbassy");
        J Relation(J sim,int other)=>sim.List("Partners").Where(r=>r.I("Peer")==other).Take(2).ToArray() is [var r]?r:default;
        var old=Relation(a.Actual,peer);var now=Relation(b.Actual,peer);
        bool success=old.I("Updated")<=a.Actual.I("Frame") && now.I("Updated")>a.Frame && now.I("Updated")<=b.Actual.I("Frame") &&
            AllianceSides(old,Relation(prior,w.Seat),Peer(w.Before,w.Seat,peer),w.Seat,peer,w.T,a.Scale,false) &&
            AllianceSides(now,Relation(result,w.Seat),Peer(w.After,w.Seat,peer),w.Seat,peer,w.T,b.Scale,true);
        return Observed(success,"AllianceAndFourLevelsOnBothSides") with{
            PeerBefore=Digest(prior.GetRawText()),PeerAfter=Digest(result.GetRawText())};
    }
    static string AllianceText(ActionWitness w,int peer)
    {
        if(!AllianceOffer(w,peer))return "";
        var a=Peer(w.Before,w.Seat,peer);var b=Peer(w.After,w.Seat,peer);
        string note=$" Alliance active since T{w.T} (F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame}).";
        var list=new List<string>();
        foreach(string topic in AllianceTopics){
            var x=a.P("CurrentLevels").S(topic);var y=b.P("CurrentLevels").S(topic);
            if(KnownLevel(x) && KnownLevel(y) && x!=y)list.Add($"{topic} {x} -> {y}");
        }
        if(list.Count>0)note+=" Agreement changes | "+string.Join(" | ",list)+".";
        int? Grievances(J v){
            var board=v.P("Diplomacy");var complaints=board.List("Grievances").ToArray();
            if(board.I("GrievanceViewerEmpireIndex")!=w.Seat || !HasRows(board,"Grievances") ||
                complaints.Select(x=>x.I("Index")).Distinct().Count()!=complaints.Length ||
                complaints.Any(x=>x.I("Index")<0 || x.I("AggrievedEmpireIndex")!=w.Seat ||
                    x.I("OffenderEmpireIndex")<0 || x.I("OffenderEmpireIndex")==w.Seat ||
                    x.I("TurnCreated")<0 || x.I("TurnCreated")>w.T))return null;
            var chosen=complaints.Where(x=>x.I("OffenderEmpireIndex")==peer).ToArray();
            if(chosen.Any(x=>x.S("Status") is not ("Active" or "Renounced" or "Superseded") ||
                x.S("Status")=="Active" && (x.B("Renounced") || x.B("OverridedByDemand"))))return null;
            return chosen.Count(x=>x.S("Status")=="Active");
        }
        if(Grievances(w.Before) is int n && n>0 && Grievances(w.After)==0)
            note+=$" Your active grievances against E{peer} went from {n} to 0. Signing clears prior grievances between the two empires.";
        return note;
    }
    static void AllianceControls(Action<bool,string> check)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        J Edit(J x,Action<JsonNode> f){var n=JsonNode.Parse(x.GetRawText())!;f(n);return D(n);}
        var offer=D(new{TreatyType="Alliance",PropositionStatus="Proposed",TurnProposed=12,InitiatorEmpireIndex=2,
            SignerEmpireIndex=3,Bribe=26.876f,BribeExact=26.876m});
        var ledger=D(new{Category="Alliance",Status="Proposed",TurnProposed=12,InitiatorEmpireIndex=2,
            SignerEmpireIndex=3,Bribe=26.876f,BribeExact=26.876m});
        var intent=D(new{empireId=2,action="SignTreaty"});
        var binding=D(new{otherEmpireIndex="2",action="SignTreaty",review=TermReview(offer,false,3,2)});
        object Levels(bool after)=>new{Military=after?"JoinBattle":"NonAggression",Economical=after?"CheapTrade":"LuxuryTrade",
            Cultural=after?"EnterCity":"OpenBorder",Information=after?"ShareVision":"ShareCapitalPosition"};
        J View(bool signed)=>D(new{Meta=new{Turn=12,EmpireIndex=3,SandboxFrame=signed?336:333},
            Diplomacy=new{GrievanceViewerEmpireIndex=3,Grievances=signed?Array.Empty<object>():new object[]{
                new{Index=0,AggrievedEmpireIndex=3,OffenderEmpireIndex=2,TurnCreated=9,Status="Active"}},
                MajorRelations=new[]{new{OtherEmpireIndex=2,OtherIsAlive=true,IsFullyKnown=true,IsAtWar=false,
                    DiplomaticState=signed?"Alliance":"Peace",TurnWhenStateBegun=signed?12:5,CurrentLevels=Levels(signed),
                    Conflict=new{ViewerEmpireIndex=3,PartnerEmpireIndex=2,Treaty=signed?(J?)null:ledger},
                    PendingTreatyPropositions=signed?Array.Empty<J>():new[]{offer}}}}});
        var w=new ActionWitness(12,3,1,1,336,"diplomatic_action","OrderDiplomaticAction",binding,intent,View(false),View(true),"",null);
        J Embassy(int seat,bool signed)=>D(new{Viewer=seat,Peer=5-seat,Updated=signed?334:313,State=signed?"Alliance":"Peace",
            Since=signed?12:5,War=(string?)null,Levels=Levels(signed),
            Treaty=signed?null:new{Category="Alliance",Status="Proposed",Initiator=2,Signer=3,Turn=12,Bribe=26876}});
        int idx=0;
        void C(bool ok)=>check(ok,"71.alliance."+(++idx));
        C(AllianceOffer(w,2));C(AllianceText(w,2).Contains("went from 1 to 0"));
        int test136=0;void Treaty(bool ok)=>check(ok,"136.treaty."+(++test136));
        J BoundView(bool signed)=>Edit(signed?w.After:w.Before,x=>{
            var m=x["Meta"]!;
            m["GameId"]="game";m["LoadId"]="load";m["IsAlive"]=true;m["BridgeVersion"]="0.6.20";
            m["SeatObservationSequence"]=signed?4300000001L:4300000000L;
            m["CapturedAtUtc"]=signed?"2026-01-01T01:02:03.999Z":"2026-01-01T01:02:03Z";
            var k=x["Diplomacy"]!["MajorRelations"]![0]!;
            k["Conflict"]!["EffectiveState"]=signed?"Alliance":"Peace";
            k["AvailableActions"]=JsonSerializer.SerializeToNode(new[]{new{Action="SignTreaty",IsAvailable=!signed,
                CanAfford=true,DestinationState="Alliance",FailureFlags="None"}});
        });
        var example=w with{Before=BoundView(false),After=BoundView(true)};
        var proof=D(new{Schema=1,InputFrame=333,ReturnedFrame=336,InputObservation=4300000000L,ReturnedObservation=4300000001L,
            InputCapturedAtUtc="2026-01-01T01:02:03Z",ReturnedCapturedAtUtc="2026-01-01T01:02:03.999Z"});
        const string line="[Earlier agreement result T12 E3 F336] SignTreaty with E2 confirmed. State Peace -> Alliance. Historical only. Check the current relationship before acting.";
        Treaty(TreatyExitText(example,2,proof)==line);
        Treaty(TreatyExitText(example,3,proof)==null);
        Treaty(TreatyExitText(example with{Seat=1},2,proof)==null);
        Treaty(TreatyExitText(example with{T=11},2,proof)==null);
        Treaty(TreatyExitText(example with{Frame=337},2,proof)==null);
        Treaty(TreatyExitText(example with{Order="unknown"},2,proof)==null);
        Treaty(TreatyExitText(example with{Parameters=Edit(binding,x=>x["review"]="wrong")},2,proof)==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Schema"]=2,x=>x["InputFrame"]=1,x=>x["ReturnedFrame"]=1,x=>x["InputObservation"]=1,
            x=>x["ReturnedObservation"]=4300000000L,x=>x["InputCapturedAtUtc"]="2026-01-01T01:02:03",
            x=>x["ReturnedCapturedAtUtc"]=null})
            Treaty(TreatyExitText(example,2,Edit(proof,change))==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["GameId"]="other",x=>x["LoadId"]="other",x=>x["IsAlive"]=false,x=>x["WorldSeed"]=1,
            x=>x["SeatObservationSequence"]=1,x=>x["BridgeVersion"]="0.6.19",x=>x["Turn"]=13,
            x=>x["EmpireIndex"]=2,x=>x["CapturedAtUtc"]=null,x=>x["SandboxFrame"]=932}){
            Treaty(TreatyExitText(example with{Before=Edit(example.Before,n=>change(n["Meta"]!))},2,proof)==null);
            Treaty(TreatyExitText(example with{After=Edit(example.After,n=>change(n["Meta"]!))},2,proof)==null);
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["AvailableActions"]![0]!["Action"]="IgnoreTreaty",
            x=>x["AvailableActions"]![0]!["IsAvailable"]=false,x=>x["AvailableActions"]![0]!["CanAfford"]=false,
            x=>x["AvailableActions"]![0]!["DestinationState"]="War",x=>x["AvailableActions"]![0]!["FailureFlags"]="Other",
            x=>x["AvailableActions"]!.AsArray().Add(x["AvailableActions"]![0]!.DeepClone()),
            x=>x["PendingTreatyPropositions"]![0]!["PropositionStatus"]="Signed",
            x=>x["Conflict"]!["Treaty"]!["InitiatorEmpireIndex"]=3,
            x=>x["Conflict"]!["EffectiveState"]="Unknown"}){
            Treaty(TreatyExitText(example with{Before=Edit(example.Before,n=>change(n["Diplomacy"]!["MajorRelations"]![0]!))},2,proof)==null);
        }
        const string rid="00010101223b48ccaeef15927cde527a";
        var good=D(new{ToolName="diplomacy",Succeeded=true,OrderRows=1,VerifiedActions=1,
            EmpireIndex=3,Turn=12,ProviderCallSequence=140,ReceiptId=rid,ArgumentsJson=intent.GetRawText()});
        var wake=D(new{PhaseKind="WakeUp"});Treaty(WakeTreaty(wake,good));Treaty(!LastWakeSignature(wake,good));
        Treaty(!WakeTreaty(Edit(wake,x=>x["PhaseKind"]="Main"),good));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["ToolName"]="other",x=>x["Succeeded"]=false,x=>x["OrderRows"]=2,x=>x["VerifiedActions"]=0,
            x=>x["ArgumentsJson"]="{\"action\":\"SignAgreement\"}"})
            Treaty(!WakeTreaty(wake,Edit(good,change)));
        var receiver=D(new{Turn=13,EmpireIndex=3,CallSequence=145,PreviousAgreementReceiptIds=new[]{rid}});
        Treaty(VerifySignedLevel(good,receiver,line,"intro\n"+line+"\n")=="Match");
        foreach(string word in new[]{"T12","E3","F336","SignTreaty","E2","Peace","Alliance","Historical only"})
            Treaty(VerifySignedLevel(good,receiver,line,line.Replace(word,"wrong"))!="Match");
        Treaty(VerifySignedLevel(good,receiver,line,line+"\n"+line)!="Match");
        Treaty(VerifySignedLevel(good,receiver,line,rid+"\n"+line)!="Match");
        Treaty(VerifySignedLevel(good,Edit(receiver,x=>x["Turn"]=14),line,line)!="Match");
        Treaty(TreatyDisposition("Match",0)=="Match");
        Treaty(TreatyDisposition("Match",1)=="MessageWithConflicts");
        Treaty(TreatyDisposition("Match",6)=="MessageWithConflicts");
        foreach(string state in new[]{"Pending","UnboundOrder","WrongReceiver","TerminalHorizon","Ambiguous","NotReported","Mismatch"})
            Treaty(TreatyDisposition(state,6)==state);
        C(!AllianceOffer(w with{Parameters=Edit(binding,n=>n["review"]="stale")},2));
        C(!AllianceOffer(w with{Args=Edit(intent,n=>n["empireId"]=1)},2));
        C(!AllianceOffer(w with{Args=Edit(intent,n=>n["extra"]=0)},2));
        C(!AllianceOffer(w with{Order="Other"},2));
        foreach(var change in new Action<JsonNode>[]{x=>x["SignerEmpireIndex"]=2,x=>x["InitiatorEmpireIndex"]=0,
            x=>x["Category"]="EndWar",x=>x["TurnProposed"]=11,x=>x["BribeExact"]=1,x=>x["Status"]="Countered"})
            C(!AllianceOffer(w with{Before=Edit(w.Before,n=>change(n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["Treaty"]!))},2));
        foreach(var signed in new[]{true,false}){
            var player=Peer(signed?w.After:w.Before,3,2);var self=Embassy(3,signed);var other=Embassy(2,signed);
            C(AllianceSides(self,other,player,3,2,12,1000,signed));
            foreach(var bad in new Action<JsonNode>[]{n=>n["Peer"]=7,n=>n["Viewer"]=1,n=>n["Updated"]=5,n=>n["Since"]=6,
                n=>n["Levels"]!["Military"]="Different",n=>n["Levels"]!["Economical"]="Unknown",n=>n["Levels"]!["Information"]="",
                n=>n["Levels"]!["Cultural"]="Missing",n=>n["State"]="War",n=>n["War"]=new JsonObject(),
                n=>n["Treaty"]=signed?JsonNode.Parse(ledger.GetRawText()):null}){
                C(!AllianceSides(Edit(self,bad),other,player,3,2,12,1000,signed));
                C(!AllianceSides(self,Edit(other,bad),player,3,2,12,1000,signed));
            }
        }
    }
}