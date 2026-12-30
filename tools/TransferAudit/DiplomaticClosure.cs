using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the incoming, previously reviewed request or proposed peace treaty.
    // Selecting a menu option or seeing an outgoing proposal is insufficient.
    static bool ClosureCase(ActionWitness w){
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction")return false;
        int peer=w.Args.I("empireId");
        return w.Parameters.S("action") switch{
            "AcceptDemands"=>w.Before.P("Diplomacy").List("Demands").Any(x=>x.I("InitiatorEmpireIndex")==peer &&
                x.I("TargetEmpireIndex")==w.Seat && x.S("GrievanceType") is "NotJoiningWar" or "RefusedMyAgreement"),
            "SignTreaty"=>Peer(w.Before,w.Seat,peer).List("PendingTreatyPropositions").Any(x=>x.S("TreatyType")=="EndWar"),
            _=>false
        };
    }

    sealed record ClosureFacts(int Peer,int First,bool Treaty,int Third,J Old,J Now,J Term,decimal Preview);
    static bool PeacePriceUnpublished(J p)=>p.P("Bribe").ValueKind==JsonValueKind.Null &&
        p.P("BribeExact").ValueKind==JsonValueKind.Null;
    static bool ClosureAlive(J r)=>r.B("OtherIsAlive") && r.B("IsFullyKnown") &&
        r.P("IsAtWar").ValueKind is JsonValueKind.False or JsonValueKind.True;
    static bool PeaceStart(J r)=>r.S("DiplomaticState")=="Peace" && r.P("IsAtWar").ValueKind==JsonValueKind.False &&
        r.P("WarStartingTurn").D()==-1 && r.P("WarInitiatorEmpireIndex").D()==-1;
    static int NewWarOpponent(ActionWitness w,int peer){
        // The action parameter in the historical receipt can be empty. Require
        // one observable new war across the complete, unchanged contact set.
        int[] Known(J v)=>v.P("Diplomacy").List("MajorRelations").Where(z=>z.B("IsFullyKnown"))
            .Select(z=>z.I("OtherEmpireIndex")).Order().ToArray();
        var ids=Known(w.Before);
        if(ids.Length<2 || ids.Any(i=>i<0 || i==w.Seat) || ids.Distinct().Count()!=ids.Length ||
            !ids.SequenceEqual(Known(w.After)))return -1;
        int selected=-1;
        foreach(int id in ids){
            var old=Peer(w.Before,w.Seat,id);var now=Peer(w.After,w.Seat,id);
            if(!ClosureAlive(old) || !ClosureAlive(now))return -1;
            if(old.S("DiplomaticState")==now.S("DiplomaticState") && old.B("IsAtWar")==now.B("IsAtWar"))continue;
            if(id==peer || selected>=0 || !PeaceStart(old) || old.I("TurnWhenStateBegun")<0 ||
                old.I("TurnWhenStateBegun")>w.T || now.S("DiplomaticState")!="War" || !now.B("IsAtWar") ||
                now.I("WarStartingTurn")!=w.T || now.I("WarInitiatorEmpireIndex")!=w.Seat || now.I("TurnWhenStateBegun")!=w.T)return -1;
            selected=id;
        }
        return selected;
    }
    static ClosureFacts? ReadClosure(ActionWitness w){
        var p=w.Parameters;var input=w.Args;int peer=input.I("empireId");int seat=w.Seat;int turn=w.T;
        if(!ClosureCase(w) || seat<0 || turn<=0 || peer<0 || peer==seat || !WholeObject(p,3) || !WholeObject(input,2) ||
            p.S("action")!=input.S("action") || p.S("otherEmpireIndex")!=peer.ToString() || p.S("review").Length!=64 ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")=="" || w.Primary.S("ActionType")!=w.Kind ||
            w.Primary.S("OrderType")!=w.Order)return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame || w.Frame<=a.I("SandboxFrame") ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} start || Stamp(b,"CapturedAtUtc") is not {} end || end<=start ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>m.I("Turn")!=turn || m.I("EmpireIndex")!=seat || !m.B("IsAlive") || m.P("WorldSeed").Known()) ||
            new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()))return null;
        var old=Peer(w.Before,seat,peer);var now=Peer(w.After,seat,peer);
        bool treaty=p.S("action")=="SignTreaty";
        if(new[]{old,now}.Any(rel=>!ClosureAlive(rel) || rel.I("TurnWhenStateBegun")<0 || rel.I("TurnWhenStateBegun")>turn ||
            !HasRows(rel,"PendingTreatyPropositions") || !HasRows(rel,"AvailableActions") ||
            AllianceTopics.Any(k=>!KnownLevel(rel.P("CurrentLevels").S(k)))) ||
            old.List("AvailableActions").Where(z=>z.S("Action")==p.S("action")).Take(2).ToArray() is not [var option] ||
            !option.B("IsAvailable") || !option.B("CanAfford") || option.S("FailureFlags")!="None" ||
            option.S("DestinationState")!=now.S("DiplomaticState") ||
            now.List("AvailableActions").Where(z=>z.S("Action")==p.S("action")).Take(2).ToArray() is not [var spent] ||
            spent.P("IsAvailable").ValueKind!=JsonValueKind.False || now.List("PendingTreatyPropositions").Any() ||
            now.At("Conflict.Treaty").ValueKind!=JsonValueKind.Null)return null;
        if(treaty){
            if(old.List("PendingTreatyPropositions").ToArray() is not [var offer] || offer.S("TreatyType")!="EndWar" ||
                offer.S("PropositionStatus")!="Proposed" || offer.I("TurnProposed")<old.I("TurnWhenStateBegun") ||
                offer.I("TurnProposed")>turn || p.S("review")!=TermReview(offer,false,seat,peer) ||
                p.S("review")!=TermReview(old.At("Conflict.Treaty"),true,seat,peer) ||
                !PeacePriceUnpublished(offer) || !PeacePriceUnpublished(old.At("Conflict.Treaty")) ||
                old.S("DiplomaticState")!="War" || !old.B("IsAtWar") || old.I("WarStartingTurn")!=old.I("TurnWhenStateBegun") ||
                old.I("WarInitiatorEmpireIndex")!=peer && old.I("WarInitiatorEmpireIndex")!=seat ||
                !PeaceStart(now) || now.I("TurnWhenStateBegun")!=turn)return null;
            return new(peer,a.I("SandboxFrame"),true,-1,old,now,offer,0);
        }
        if(IncomingRefusal(w))return ReadAgreementClosure(w,old,now,option,spent);
        var before=old.P("Conflict");var after=now.P("Conflict");
        J[] Pair(J v)=>v.P("Diplomacy").List("Demands").Where(z=>
            z.I("InitiatorEmpireIndex")==peer && z.I("TargetEmpireIndex")==seat ||
            z.I("InitiatorEmpireIndex")==seat && z.I("TargetEmpireIndex")==peer).ToArray();
        if(new[]{w.Before,w.After}.Any(v=>!HasRows(v.P("Diplomacy"),"Demands")) ||
            old.S("DiplomaticState")!="Alliance" || now.S("DiplomaticState")!="Alliance" || old.B("IsAtWar") || now.B("IsAtWar") ||
            old.I("TurnWhenStateBegun")!=now.I("TurnWhenStateBegun") || old.List("PendingTreatyPropositions").Any() ||
            before.P("Treaty").ValueKind!=JsonValueKind.Null || before.S("CrisisStatus")!="OnGoing" || after.S("CrisisStatus")!="None" ||
            new[]{before,after}.Any(z=>!z.B("DemandSourcesRead") || z.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False ||
                z.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null || z.P("HasStalled").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) ||
            after.B("HasStalled") || spent.S("FailureFlags")!="OtherHasNoDemand" ||
            Pair(w.Before) is not [var term] || Pair(w.After).Length!=0 || term.I("InitiatorEmpireIndex")!=peer ||
            term.I("TargetEmpireIndex")!=seat || term.S("Status")!="Valid" || term.S("GrievanceType")!="NotJoiningWar" ||
            term.I("GrievanceCount")!=1 || term.S("TargetGainType")!="DiplomaticAction" || term.P("TargetTerritoryIndex").D()!=-1 ||
            term.I("TurnCreated")<old.I("TurnWhenStateBegun") || term.I("TurnCreated")>turn || term.I("Index")<0 ||
            term.S("IncomingReference").Length!=64 || !term.S("IncomingReference").All(Uri.IsHexDigit) ||
            term.P("TargetGainParamName").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
            term.S("TargetGainParamName") is not ("" or "DeclareForcedWar") ||
            new[]{"MoneyValue","MoneyValueExact","ConversionGain","ConversionGainExact"}.Any(k=>term.P(k).ValueKind!=JsonValueKind.Null) ||
            p.S("review")!=ResponseReview([term],seat,peer,turn,"AcceptDemands") ||
            AllianceTopics.Any(k=>old.P("CurrentLevels").S(k)!=now.P("CurrentLevels").S(k)) ||
            option.P("MyWarSupportGainExact").D() is not decimal preview || preview is <=0 or >100 ||
            option.P("MyWarSupportGain").D()!=preview || new[]{"MyWarSupport","TheirWarSupport"}.Any(k=>
                old.P(k).D() is not (>=0 and <=100) || old.P(k).D()!=now.P(k).D()))return null;
        int third=NewWarOpponent(w,peer);
        return third>=0?new(peer,a.I("SandboxFrame"),false,third,old,now,term,preview):null;
    }
    static string ClosureLine(ClosureFacts r){
        if(r.Treaty)return $"SUCCESS: Confirmed SignTreaty with E{r.Peer}. State War -> Peace.";
        string flags=r.Now.At("ExternalTrade.TradeFailureFlags").Value();
        if(flags is not ("None" or "TradeLinkSuspended"))return "";
        int peer=r.Peer;
        string mine=Number(r.Old.P("MyWarSupport").D()!.Value),other=Number(r.Old.P("TheirWarSupport").D()!.Value);
        return $"SUCCESS: Diplomatic action `AcceptDemands` with Empire #{peer}. AcceptDemands confirmed for [Demand#D{r.Term.I("Index")}(NotJoiningWar, Created=T{r.Term.I("TurnCreated")}, RawStatus=Valid)]."+
            $" Native crisis OnGoing → None. Current trade flags {flags}."+
            $" | WarSupport(E{peer}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`"+
            $" [Note: preview MyWS=+{Number(r.Preview)} is registered via DiplomaticMoralHelper.Register (may apply as instant/next-turn delta or be cleared when CrisisStatus resets moral; not guaranteed immediate in-frame)]";
    }
    // Reconstruct the optional per-party observations independently from the
    // same two player views. Hidden support is never revived by an extra line.
    static string? ReviewedPeaceLine(ActionWitness w,ClosureFacts r){
        if(!r.Treaty)return null;
        var entries=new List<string>(2);
        void Add(int seat,string key){
            var a=r.Old.P(key);var b=r.Now.P(key);
            if(a.ValueKind==JsonValueKind.Number && b.ValueKind==JsonValueKind.Number && a.TryGetSingle(out var first) &&
                b.TryGetSingle(out var last) && first is >=0 and <=100 && last is >=0 and <=100)
                entries.Add(FormattableString.Invariant($"{first:R} -> {last:R} for E{seat}"));
        }
        Add(w.Seat,"MyWarSupport");
        if(r.Old.B("TheirWarSupportKnown") && r.Now.B("TheirWarSupportKnown"))Add(r.Peer,"TheirWarSupport");
        var signed=FormattableString.Invariant($" E{r.Peer} proposed EndWar on T{r.Term.I("TurnProposed")}. E{w.Seat} signed on T{w.T}.");
        return ClosureLine(r)+signed+(entries.Count==0?"":FormattableString.Invariant(
            $" War support from F{r.First} to F{w.Frame} was {string.Join(" and ",entries)}."));
    }
    static bool ClosureReceipt(ActionWitness w,ClosureFacts rule){
        if(w.Delivery!=null)return false;
        string text=ActionBody(w.Body,w.Before,w.After,w.Seat);
        var expected=ClosureLine(rule);
        string line=text.Split('\n',2)[0].TrimEnd('\r');
        return expected.Length!=0 && (line==expected || line==ReviewedPeaceLine(w,rule)) &&
            text.Split("SUCCESS: ",StringSplitOptions.None).Length==2;
    }
    // A host notice inside the authenticated delivery can independently
    // disclose the opponent. It cannot substitute for the decision receipt.
    static bool NamedWarAlert(ActionWitness w,ClosureFacts r){
        if(r.Treaty || r.Third<0 || !ClosureReceipt(w,r))return false;
        var opponent=Peer(w.After,w.Seat,r.Third);
        if(opponent.S("DiplomaticState")!="War" || !opponent.B("IsAtWar") ||
            opponent.I("WarInitiatorEmpireIndex")!=w.Seat || opponent.I("WarStartingTurn")!=w.T)return false;
        const string marker="- **[LIVE SIMULTANEOUS-TURN WAR ALERT]** ";
        string detail=opponent.S("WarScoreStatus")=="Linked"?"Linked conflict without a separate war score.":"Direct war.";
        string expected=marker+$"Empire #{r.Third} is now at war with you. {detail} Review current agreements and trade access on the diplomacy panel.";
        var text=ActionBody(w.Body,w.Before,w.After,w.Seat);
        return text.Split('\n').Skip(1).Where(x=>x.Contains(marker,StringComparison.Ordinal)).Take(2).ToArray() is [var row] &&
            row.TrimEnd('\r')==expected;
    }
    void CheckClosure(ActionWitness w){
        var rule=ReadClosure(w);string code=w.Parameters.S("action")=="SignTreaty"?"EndWarSignature":
            IncomingRefusal(w)?"IncomingAgreementDemand":"IncomingWarDemand";
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,code,"bound",rule!=null?"bound":"",
            rule==null?"UnboundDiplomaticClosure":null);
        if(rule==null)return;
        if(AgreementClosure(rule)){
            string detail=AgreementAcceptanceReceipt(w,rule);
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,code,"exact",
                detail=="Match"?"exact":"",detail);
            CheckValue("DiplomaticReceiptDetail",w.T,w.Seat,w.Round,w.Frame,code,"terms",
                detail=="Match"?"terms":"",detail);
            return;
        }
        bool receipt=ClosureReceipt(w,rule);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,code,"exact",receipt?"exact":"",w.Delivery);
        // The ordinary decision receipt does not state the hidden parameter,
        // economic settlement, nor every newly visible diplomatic consequence.
        bool explicitTerms=receipt && rule.Treaty &&
            ActionBody(w.Body,w.Before,w.After,w.Seat).Split('\n',2)[0].TrimEnd('\r')==ReviewedPeaceLine(w,rule);
        CheckValue("DiplomaticReceiptDetail",w.T,w.Seat,w.Round,w.Frame,code,"terms",explicitTerms?"terms":"",
            w.Delivery??(!receipt?"Unverified":explicitTerms?"Match":rule.Treaty?"TransitionOnly":"DemandAndCrisisFirstLine"));
        if(!rule.Treaty){
            bool named=NamedWarAlert(w,rule);
            CheckValue("DiplomaticWarAlert",w.T,w.Seat,w.Round,w.Frame,"NewOpponent","named",named?"named":"",
                w.Delivery??(named?null:"Unverified"));
        }
    }

    static TargetAssessment ClosureTarget(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadClosure(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.First,w.Frame))return Unread("UnboundDiplomaticClosure");
        int me=w.Seat,peer=r.Peer;
        J src=OpposingInput(a,peer),dst=OpposingInput(b,peer);
        if(src.I("BilateralReadback")!=1 || dst.I("BilateralReadback")!=1)return Unread("NoSynchronousCounterparty");
        bool agreement=AgreementClosure(r);
        if(agreement && !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
            return Unread("NoFreshAgreementPair");
        static J LinkOne(J sim,int target)=>sim.List("Partners").Where(z=>z.I("Peer")==target).Take(2).ToArray() is [var single]?single:default;
        static bool Mirrored(J x,J p,int owner,int other){
            return x.I("Viewer")==owner && x.I("Peer")==other && x.S("State")==p.S("DiplomaticState") &&
                x.I("Since")==p.I("TurnWhenStateBegun") && x.P("Stalled").ValueKind is JsonValueKind.True or JsonValueKind.False &&
                AllianceTopics.All(k=>KnownLevel(x.P("Levels").S(k)) && x.P("Levels").S(k)==p.P("CurrentLevels").S(k));
        }
        static bool ContactShape(J z)=>z.I("Viewer")>=0 && z.I("Peer")>=0 && z.I("Updated")>=0 && z.I("Since")>=0 &&
            z.S("State")!="" && z.P("War").ValueKind!=JsonValueKind.Undefined && z.P("Treaty").ValueKind!=JsonValueKind.Undefined &&
            z.P("Stalled").ValueKind is JsonValueKind.True or JsonValueKind.False &&
            AllianceTopics.All(k=>KnownLevel(z.P("Levels").S(k)));
        bool? Read(SimulationWitness s,J counterpart,bool post){
            var self=s.Actual;var view=post?w.After:w.Before;var shown=post?r.Now:r.Old;
            var relation=LinkOne(self,peer);var partner=LinkOne(counterpart,me);
            var meta=view.P("Meta");
            if(s.Snapshot.S("Game")!=meta.S("GameId") || s.Snapshot.S("Load")!=meta.S("LoadId") ||
                Stamp(s.Snapshot,"Utc") is not {} read || Stamp(meta,"CapturedAtUtc") is not {} at || read>at ||
                meta.I("WorldWidth")!=s.Width || meta.I("WorldHeight")!=s.Height || (long)s.Width*s.Height!=s.Snapshot.I("Tiles") ||
                self.I("BilateralReadback")!=1 || !ContactShape(relation) || !ContactShape(partner))return null;
            int[] contacts=view.P("Diplomacy").List("MajorRelations").Where(x=>x.B("IsFullyKnown")).Select(x=>x.I("OtherEmpireIndex")).Order().ToArray();
            if(!HasRows(self,"Partners") || !contacts.SequenceEqual(self.List("Partners").Select(x=>x.I("Peer")).Order()))return null;
            if(!r.Treaty && !agreement)foreach(var id in contacts){
                var native=LinkOne(self,id);var panel=Peer(view,me,id);
                if(!ContactShape(native) || !ClosureAlive(panel))return null;
                if(native.I("Updated")>self.I("Frame") || native.I("Viewer")!=me || native.S("State")!=panel.S("DiplomaticState") ||
                    native.I("Since")!=panel.I("TurnWhenStateBegun") || (native.S("State")=="War")!=panel.B("IsAtWar"))return false;
            }
            int updated=relation.I("Updated");
            if(updated<0 || updated!=partner.I("Updated") || updated>self.I("Frame") || post && updated<=r.First ||
                !Mirrored(relation,shown,me,peer) || !Mirrored(partner,shown,peer,me) ||
                relation.P("Stalled").ValueKind!=shown.At("Conflict.HasStalled").ValueKind)return false;
            foreach(J side in new[]{relation,partner}){
                if(r.Treaty && !post){
                    if(!side.P("War").Known() || !side.P("Treaty").Known() || !side.At("War.Turn").Known() ||
                        !side.At("War.Initiator").Known() || !side.At("Treaty.Initiator").Known() || !side.At("Treaty.Signer").Known() ||
                        !side.At("Treaty.Turn").Known() || !side.At("Treaty.Status").Known() || !side.At("Treaty.Category").Known())return null;
                    if(side.At("War.Turn").D()!=shown.I("WarStartingTurn") || side.At("War.Initiator").D()!=shown.I("WarInitiatorEmpireIndex") ||
                        !ActiveTerms(side.P("Treaty"),shown.At("Conflict.Treaty"),me,peer,w.T))return false;
                    // Native negative price is not published as a cost. Both
                    // accounts must agree, with no inferred transfer or zero.
                    if(NativeDecimal(side.At("Treaty.Bribe"),s.Scale) is not decimal amount)return null;
                    if(amount>=0 || side.At("Treaty.Bribe").D()!=relation.At("Treaty.Bribe").D())return false;
                }else if(side.P("War").ValueKind!=JsonValueKind.Null || side.P("Treaty").ValueKind!=JsonValueKind.Null)return false;
            }
            if(r.Treaty)return true;
            if(agreement){
                if(!UniqueKeys(relation) || !UniqueKeys(partner) || !UniqueKeys(relation.P("Levels")) ||
                   !UniqueKeys(partner.P("Levels")) || partner.P("Stalled").ValueKind!=JsonValueKind.False ||
                   !HasRows(self,"OutgoingDemands") || self.I("PersonalReadback")!=1 || self.I("TermReadback")!=1 ||
                   !UniqueKeys(self) || !UniqueKeys(counterpart) ||
                   !PublishedAt(self.I("Frame"),s.Frame) || self.I("Frame")!=counterpart.I("Frame"))return null;
                if(self.List("OutgoingDemands").Any(z=>z.I("Target")==peer))return false;
            }
            if(counterpart.I("PersonalReadback")!=1 || counterpart.I("TermReadback")!=1 || !HasRows(counterpart,"OutgoingDemands"))return null;
            var active=counterpart.List("OutgoingDemands").Where(z=>z.I("Target")==me).Take(2).ToArray();
            if(post){if(active.Length!=0)return false;}
            else{
                if(active is not [var d])return false;
                if(d.I("Slot")<0 || d.I("Viewer")<0 || d.I("Created")<0 || d.I("Count")<0 || d.S("Kind")=="" || d.S("Gain")=="" ||
                    d.P("Money").ValueKind==JsonValueKind.Undefined || d.P("EffectiveMoneyValidity").ValueKind==JsonValueKind.Undefined ||
                    d.P("Active").ValueKind is not (JsonValueKind.True or JsonValueKind.False) || d.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    d.P("Valid").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                if(d.I("Viewer")!=peer || !d.B("Active") || d.I("Created")!=r.Term.I("TurnCreated") ||
                    d.S("Kind")!=r.Term.S("GrievanceType") || d.I("Count")!=1 || d.S("Gain")!="DiplomaticAction" ||
                    d.P("Money").ValueKind!=JsonValueKind.Null || d.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null ||
                    d.B("Valid")!=d.B("StoredValidity"))return false;
            }
            if(agreement)return post || UniqueKeys(active[0]);
            // The sender's native slot and the recipient's viewer-local
            // selector are different identifiers. Compare the unique terms.
            var war=LinkOne(self,r.Third);var shownWar=Peer(view,me,r.Third);
            if(!ContactShape(war) || post && (!war.At("War.Turn").Known() || !war.At("War.Initiator").Known()))return null;
            if(!Mirrored(war,shownWar,me,r.Third) || war.I("Updated")<0 || war.I("Updated")>self.I("Frame"))return false;
            return post?war.I("Updated")==updated && war.At("War.Turn").D()==w.T && war.At("War.Initiator").D()==me:
                war.P("War").ValueKind==JsonValueKind.Null;
        }
        bool? before=Read(a,src,false),after=Read(b,dst,true);
        if(before==false || after==false)return Observed(false,"DiplomaticClosureConflict");
        if(before!=true || after!=true)return Unread("MissingDiplomaticClosureChannel");
        return new("Match",r.Treaty?"IncomingEndWarSignedAndPeaceOnBothSides":
            agreement?"IncomingDemandClearedAndOneAgreementLevelChanged":"SingleIncomingDemandClearedAndOwnWarStarted",
            PeerBefore:Digest(src.GetRawText()),PeerAfter:Digest(dst.GetRawText()));
    }
}
