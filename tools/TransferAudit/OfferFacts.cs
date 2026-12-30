using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ReviewedOfferFacts(string Action,int Peer,bool Treaty,bool Sent,string Original,string Detailed,
        int Since,int Proposed,decimal Amount,decimal Funds,decimal Influence,decimal FinalInfluence);
    static bool OfferFunds(J v,out decimal money,out decimal influence)
    {
        money=influence=0;
        var e=v.P("Economy");
        return UniqueKeys(e) && e.I("FixedPointScale")==1000 &&
            Price39(e,"MoneyStock",out money) && NativeDecimal(e.P("MoneyStockRaw"),1000)==money &&
            Price39(e,"InfluenceStock",out influence) && NativeDecimal(e.P("InfluenceStockRaw"),1000)==influence;
    }

    static ReviewedOfferFacts? ReadReviewedOffer(ActionWitness w)
    {
        string op=w.Parameters.S("action");int me=w.Seat,peer=w.Args.I("empireId");
        bool treaty=op=="IgnoreTreaty",send=op=="ProposeMilitaryAgreement";
        var start=w.Before.P("Meta");var end=w.After.P("Meta");
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.Phase!=1 || w.T<1 || w.Round<1 ||
           me is <0 or >=4 || peer is <0 or >=4 || me==peer ||
           op is not ("IgnoreTreaty" or "IgnoreAgreement" or "ProposeMilitaryAgreement") ||
           !WholeObject(w.Args,2) || w.Args.S("action")!=op || w.Args.P("empireId").GetRawText()!=peer.ToString(CultureInfo.InvariantCulture) ||
           !WholeObject(w.Parameters,send?2:3) || w.Parameters.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           !UniqueKeys(w.Primary) || !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           start.I("SandboxFrame")<0 || end.I("SandboxFrame")!=w.Frame || start.I("SandboxFrame")>=w.Frame ||
           start.I("SeatObservationSequence")<1 || end.I("SeatObservationSequence")<=start.I("SeatObservationSequence") ||
           !(Stamp(end,"CapturedAtUtc")>Stamp(start,"CapturedAtUtc")) ||
           !OfferFunds(w.Before,out decimal funds,out decimal from) || !OfferFunds(w.After,out decimal cash,out decimal to) || funds!=cash)return null;
        var a=Peer(w.Before,me,peer);var b=Peer(w.After,me,peer);
        int since=a.I("TurnWhenStateBegun");
        if(since<0 || since>w.T || new[]{w.Before,w.After}.Any(v=>{
            var m=v.P("Meta");var r=Peer(v,me,peer);
            return !UniqueKeys(m) || !UniqueKeys(v.P("Diplomacy")) || m.S("BridgeVersion")!="0.6.20" ||
                m.I("NumberOfMajorEmpires")!=4 || m.I("Turn")!=w.T || m.I("EmpireIndex")!=me || !m.B("IsAlive") ||
                m.P("WorldSeed").Known() || m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0 ||
                !PositiveId(m.P("EmpireGuid").Value()) || new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(m.S(k))) ||
                new[]{"EmpireGuid","GameId","LoadId","WorldWidth","WorldHeight","WorldWrap"}.Any(k=>
                   !m.P(k).Known() || !SameData(m.P(k),start.P(k))) ||
                m.List("KnownFameStandings").Count(o=>o.I("EmpireIndex")==peer)!=1 ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                r.S("DiplomaticState")!="Peace" || r.At("Conflict.EffectiveState").Value()!="Peace" ||
                r.At("Conflict.ExternalSubState").Value()=="PartialyKnown" || !r.B("IsFullyKnown") ||
                !r.B("OtherIsAlive") || r.P("IsAtWar").ValueKind!=JsonValueKind.False || r.I("TurnWhenStateBegun")!=since;
        }))return null;
        if(a.List("AvailableActions").Where(x=>x.S("Action")==op).ToArray() is not [var button] ||
           !button.B("IsAvailable") || !button.B("CanAfford") || button.S("FailureFlags")!="None" ||
           button.P("MoneyCost").ValueKind!=JsonValueKind.Null || button.P("MoneyCostExact").ValueKind!=JsonValueKind.Null ||
           !Price39(button,"InfluenceCost",out decimal cost) || from-to!=cost ||
           b.List("AvailableActions").Where(x=>x.S("Action")==op).ToArray() is not [var spent] ||
           spent.P("IsAvailable").ValueKind!=JsonValueKind.False || (send?cost<=0:cost!=0 || spent.S("FailureFlags")!="WrongTreatyStatus"))return null;
        string type=treaty?"Treaty":"Agreement";string category=treaty?"Alliance":"Military";
        var term=(send?b:a).P("Conflict").P(type);
        int date=term.I("TurnProposed");
        if(date<1 || date<since || date>w.T || send && date!=w.T ||
           !Price39(term,"Bribe",out decimal amount) || amount<=0 || amount*1000>=int.MaxValue || decimal.Truncate(amount*1000)!=amount*1000)return null;
        bool Price(J x)=>Price39(x,"Bribe",out var value) && value==amount;
        bool Same(J x,string status,bool compact=false)=>SentProposal(x,!compact,category,send?me:peer,send?peer:me,date,status) &&
            Price(x) && (compact || x.P("TurnRefused").ValueKind==JsonValueKind.Null);
        if(!Same(term,"Proposed"))return null;
        string head=$"Confirmed {op} with E{peer}. State Peace -> Peace.";
        string detail;
        if(send){
            if(!Same(b.P("PendingAgreementProposition"),"Proposed") || a.At("CurrentLevels.Military").Value()!="Skirmish" ||
               a.At("NextLevels.Military").Value()!="NonAggression" || a.At("MaximumLevels.Military").Value()!="NonAggression" ||
               a.At("Conflict.Agreement.Status").Value() is "Proposed" or "Countered" ||
               a.At("Conflict.Agreement.InitiatorEmpireIndex").D()==me && a.At("Conflict.Agreement.TurnProposed").D()==w.T &&
                   a.At("Conflict.Agreement.Category").Value()==category ||
               ProposedTerms(a,b,op,me,peer,w.T) is not {Length:>0} levels)return null;
            head+=" Your proposal is awaiting their reply."+levels;
            detail=$" Influence quote {Number(cost)}. Observed Influence {Number(from)} → {Number(to)} (net -{Number(cost)}, including concurrent changes).";
        }else{
            if(!Same(b.P("Conflict").P(type),"Refused") || !UpperDigest(w.Parameters.S("review")) ||
               TermReview(term,true,me,peer)!=w.Parameters.S("review"))return null;
            if(treaty){
                if(a.List("PendingTreatyPropositions").ToArray() is not [var entry] ||
                   !Same(entry,"Proposed",true) || TermReview(entry,false,me,peer)!=w.Parameters.S("review") ||
                   !HasRows(b,"PendingTreatyPropositions") || b.List("PendingTreatyPropositions").Any())return null;
                detail=$" Your embassy shows the T{date} Alliance treaty as Refused. Peace continues.";
            }else{
                var prior=a.P("PendingAgreementProposition");
                if(!Same(prior,"Proposed") || TermReview(prior,true,me,peer)!=w.Parameters.S("review") ||
                   b.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null ||
                   !RefusedMilitaryPreview(a,b))return null;
                detail=$" Your embassy shows the T{date} Military proposal for NonAggression as Refused. The active level remains Skirmish.";
            }
        }
        detail+=$" Offer Bribe field {Number(amount)}. Observed Money {Number(funds)} → {Number(funds)}. No net Money debit observed.";
        return new(op,peer,treaty,send,head,head+detail,since,date,amount,funds,from,to);
    }

    static bool RefusedMilitaryPreview(J a,J b)
    {
        if(a.At("CurrentLevels.Military").Value()!="Skirmish" || a.At("NextLevels.Military").Value()!="NonAggression" ||
           b.At("NextLevels.Military").Value()!="NonAggression" || a.At("MaximumLevels.Military").Value()!="NonAggression" ||
           a.List("AvailableActions").Where(v=>v.S("Action")=="SignAgreement").ToArray() is not [var sign] ||
           !sign.B("IsAvailable") || !sign.B("CanAfford") || sign.S("FailureFlags")!="None" || sign.S("DestinationState")!="Peace")return false;
        string[] keys=["Military","Economical","Cultural","Information"];
        bool Set(string value,bool preview){
            if(value.Length is 0 or >640 || value.Any(char.IsControl))return false;
            if(value[0]==39 && value[^1]==39 && value.Length>=2)value=value[1..^1];
            var terms=value.Split(',',StringSplitOptions.TrimEntries);
            return terms.Length==4 && terms.Distinct().Count()==4 && terms.Order(StringComparer.Ordinal).SequenceEqual(
                keys.Select(k=>preview && k=="Military"?"NonAggression":a.P("CurrentLevels").S(k)).Order(StringComparer.Ordinal));
        }
        return keys.All(k=>MemoryName(a.P("CurrentLevels").S(k)) && a.P("CurrentLevels").S(k)==b.P("CurrentLevels").S(k)) &&
            Set(a.S("ActiveAgreements"),false) && Set(b.S("ActiveAgreements"),false) && Set(sign.S("DestinationAgreements"),true);
    }
}
