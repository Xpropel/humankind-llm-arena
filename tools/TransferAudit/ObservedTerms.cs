using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Supports only a reviewed agreement counter and the opening of an unsent, own surrender draft.
    // A message, a command acknowledgement or the opposing side's hidden editor is never a native sample.
    static bool TermsInputs(ActionWitness w,int peer,out J first,out J last)
    {
        first=Peer(w.Before,w.Seat,peer);last=Peer(w.After,w.Seat,peer);
        if(w.Seat<0 || peer<0 || w.Seat==peer || w.T<1 || w.Order!="OrderDiplomaticAction" ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")=="" || w.Primary.S("ActionType")!=w.Kind ||
            w.Primary.S("OrderType")!=w.Order || w.Parameters.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
            !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) || w.Args.ValueKind!=JsonValueKind.Object ||
            w.Parameters.ValueKind!=JsonValueKind.Object)return false;
        var earlier=w.Before.P("Meta");var later=w.After.P("Meta");
        foreach(string key in new[]{"GameId","LoadId","BridgeVersion"})
            if(earlier.S(key)=="" || earlier.S(key)!=later.S(key))return false;
        if(earlier.I("SandboxFrame")<0 || w.Frame<=earlier.I("SandboxFrame") || later.I("SandboxFrame")!=w.Frame ||
           earlier.I("SeatObservationSequence")<=0 || later.I("SeatObservationSequence")<=earlier.I("SeatObservationSequence") ||
           earlier.I("NumberOfMajorEmpires")!=later.I("NumberOfMajorEmpires") ||
           w.Before.P("Economy").I("FixedPointScale")<=0 ||
           w.Before.P("Economy").I("FixedPointScale")!=w.After.P("Economy").I("FixedPointScale"))return false;
        foreach(var v in new[]{w.Before,w.After}){
            var meta=v.P("Meta");var rel=Peer(v,w.Seat,peer);
            if(meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
                Math.Max(w.Seat,peer)>=meta.I("NumberOfMajorEmpires") ||
                meta.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !rel.B("OtherIsAlive") || !rel.B("IsFullyKnown") || rel.At("Conflict.EffectiveState").Value()!=rel.S("DiplomaticState"))
                return false;
        }
        return true;
    }

    sealed record ReviewedCounter(int Peer,string Category,string Level,int Proposed,decimal Price);
    static ReviewedCounter? ReadObservedCounter(ActionWitness w){
        int peer=w.Args.I("empireId");
        if(!TermsInputs(w,peer,out var x,out var y) || w.Kind!="diplomatic_action" ||
            w.Parameters.S("action")!="CounterAgreement" || w.Args.S("action")!="CounterAgreement" ||
            w.Parameters.EnumerateObject().Count()!=3 || w.Args.EnumerateObject().Count()!=2 ||
            x.S("DiplomaticState") is not ("Peace" or "Alliance") || x.S("DiplomaticState")!=y.S("DiplomaticState") ||
            x.List("AvailableActions").Where(o=>o.S("Action")=="CounterAgreement").ToArray() is not [var can] ||
            !can.B("IsAvailable") || !can.B("CanAfford") || can.S("FailureFlags") is not ("" or "None"))return null;
        var old=x.P("PendingAgreementProposition");var current=y.P("PendingAgreementProposition");
        int date=old.I("TurnProposed");string topic=old.S("Category");
        string review=w.Parameters.S("review");
        string level=x.P("CurrentLevels").S(topic);
        if(topic is not ("Economical" or "Cultural" or "Information" or "Military") ||
            date<0 || date>w.T || old.P("BribeExact").D() is not decimal price || price<0 || price>int.MaxValue ||
            level is "" or "Unknown" || level!=y.P("CurrentLevels").S(topic) ||
            review.Length!=64 || review!=TermReview(old,true,w.Seat,peer) ||
            review!=TermReview(x.At("Conflict.Agreement"),true,w.Seat,peer))return null;
        bool Offer(J item,string status,int signer)=>SentProposal(item,true,topic,peer,signer,date,status) &&
            item.P("BribeExact").D()==price && item.P("Bribe").D() is decimal rounded &&
            (float)rounded==(float)price && item.P("TurnRefused").ValueKind==JsonValueKind.Null;
        if(!Offer(old,"Proposed",w.Seat) || !Offer(x.At("Conflict.Agreement"),"Proposed",w.Seat) ||
            !Offer(current,"Countered",peer) || !Offer(y.At("Conflict.Agreement"),"Countered",peer))return null;
        return new(peer,topic,level,date,price);
    }
    static string CounterDetail(ReviewedCounter c)=>FormattableString.Invariant(
        $" {c.Category} offer Countered. Awaiting E{c.Peer}. Counter price {c.Price:G29}. Current agreement remains {c.Level}.");
    void CheckObservedCounter(ActionWitness w){
        var proof=ReadObservedCounter(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"diplomacy.CounterAgreement","verified",
            proof==null?"":"verified",proof==null?"Unverified":null);
        if(proof==null)return;
        string state=Peer(w.Before,w.Seat,proof.Peer).S("DiplomaticState");
        string head=$"SUCCESS: Confirmed CounterAgreement with E{proof.Peer}. State {state} -> {state}.";
        string line=ActionBody(w.Body,w.Before,w.After,w.Seat).Split('\n',2)[0].TrimEnd('\r');
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"diplomacy.CounterTerms","shown",
            line==head+CounterDetail(proof)?"shown":"",w.Delivery??(line==head?"ReceiptOnly":null));
    }
    static TargetAssessment ObservedCounterTarget(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadObservedCounter(w) is not {} c ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoReviewedCounter");
        J Partner(SimulationWitness sample){
            var s=sample.Actual;
            return sample.Snapshot.I("BilateralReadback")==1 && s.I("BilateralReadback")==1 && s.List("Partners").Where(x=>x.I("Peer")==c.Peer)
                .Take(2).ToArray() is [var only]?only:default;
        }
        var old=Partner(a);var now=Partner(b);
        if(!old.Known() || !now.Known())return Unread("NoSameClockCounterParty");
        bool Side(J row,J view,SimulationWitness sample){
            var shown=Peer(view,w.Seat,c.Peer);var offer=row.P("Agreement");
            return SameContact(row,shown,w.Seat,c.Peer) && row.S("State")==shown.S("DiplomaticState") &&
                row.P("Levels").S(c.Category)==c.Level && row.I("Updated")>=0 &&
                row.I("Updated")<=sample.Actual.I("Frame") && ActiveTerms(offer,shown.At("Conflict.Agreement"),w.Seat,c.Peer,w.T) &&
                offer.P("Bribe").D() is decimal raw && raw>=0 && raw<=int.MaxValue && decimal.Truncate(raw)==raw &&
                raw==c.Price*sample.Scale;
        }
        return Observed(Side(old,w.Before,a) && Side(now,w.After,b) && now.I("Updated")>old.I("Updated") &&
            now.I("Updated")>a.Frame && a.Scale==w.Before.P("Economy").I("FixedPointScale"),
            "CounteredAtSameLevelAndPrice");
    }

    static bool OpeningDraft(ActionWitness w)=>
        w.Kind=="configure_surrender_terms" && w.Order=="OrderDiplomaticAction" &&
        w.Parameters.ValueKind==JsonValueKind.Object && w.Args.ValueKind==JsonValueKind.Object &&
        w.Parameters.EnumerateObject().Count()==3 && w.Args.EnumerateObject().Count()==3 &&
        w.Parameters.S("op")=="propose" && w.Parameters.S("submit")=="false" &&
        w.Args.S("op")=="propose" && w.Args.P("submit").ValueKind==JsonValueKind.False;
    sealed record ReviewedDraft(int Peer,int Count,decimal Score,decimal Demands,decimal Repairs,decimal Estimate,
        decimal Stock,decimal Cost,decimal Projected);
    static ReviewedDraft? ReadObservedDraft(ActionWitness w){
        int peer=w.Args.I("empireId");
        if(!OpeningDraft(w) || !TermsInputs(w,peer,out var first,out var last))return null;
        int war=first.I("WarStartingTurn"),declarer=first.I("WarInitiatorEmpireIndex");
        if(declarer!=peer && declarer!=w.Seat)return null;
        if(war<0 || war>w.T || !HasRows(w.Before.P("Diplomacy"),"SurrenderPropositions") ||
            w.Before.P("Diplomacy").List("SurrenderPropositions").Any() ||
            w.After.P("Diplomacy").List("SurrenderPropositions").ToArray() is not [var p] ||
            p.S("EditorSlot")!="CurrentSurrenderToOtherProposition" || p.S("Status")!="None" ||
            p.I("EmpireToFill")!=w.Seat || p.I("LoserEmpireIndex")!=w.Seat || p.I("WinnerEmpireIndex")!=peer ||
            p.P("ProposedAtTurn").ValueKind!=JsonValueKind.Null || p.P("IsForced").ValueKind!=JsonValueKind.Null ||
            !p.B("ReceivesEdits") || !p.B("IncludedTermsComplete") || !p.B("MustIncludeDemands") ||
            !p.B("MoneyRetributionIncluded") || p.P("SubmissionIncluded").ValueKind!=JsonValueKind.False ||
            p.P("TotalIncludedWarCostExact").ValueKind!=JsonValueKind.Null ||
            p.P("RemainingWarScoreExact").ValueKind!=JsonValueKind.Null)return null;
        foreach(var row in new[]{first,last})
            if(!row.B("IsAtWar") || row.S("DiplomaticState")!="War" || !row.At("Conflict.SurrenderSlotsRead").Known() ||
                !row.P("Conflict").B("SurrenderSlotsRead") || row.I("WarStartingTurn")!=war ||
                row.I("WarInitiatorEmpireIndex")!=declarer || row.I("TurnWhenStateBegun")!=war)return null;
        J Act(J rel,string name)=>rel.List("AvailableActions").Where(a=>a.S("Action")==name).Take(2).ToArray() is [var only]?only:default;
        bool Enabled(J a)=>a.B("IsAvailable") && a.B("CanAfford") && a.S("FailureFlags")=="None";
        bool Disabled(J a)=>a.P("IsAvailable").ValueKind==JsonValueKind.False;
        string open="StartToFillSurrenderProposition",cancel="CancelSurrenderProposition";
        var send=Act(last,"ProposeToSurrender");
        if(!Enabled(Act(first,open)) || !Disabled(Act(last,open)) || !Disabled(Act(first,cancel)) ||
           !Enabled(Act(last,cancel)) || !Disabled(send) || send.P("CanAfford").ValueKind!=JsonValueKind.False ||
           send.S("FailureFlags")!="NotEnoughInfluence")return null;

        // A paired display/exact reading is required. No conversions from missing totals to zero.
        decimal? Read(J item,string key){
            var exact=item.P(key+"Exact").D();
            return exact is >=0 and <=int.MaxValue && item.P(key).D() is decimal displayed &&
                (float)displayed==(float)exact.Value?exact:null;
        }
        bool Stocks(J economy){
            int scale=economy.I("FixedPointScale");
            bool Amount(string name)=>economy.P(name+"Raw").ValueKind==JsonValueKind.Number &&
                economy.P(name+"Raw").TryGetInt32(out int raw) && raw>=0 && raw!=int.MaxValue &&
                Read(economy,name)==raw/(decimal)scale;
            return scale>0 && Amount("InfluenceStock") && Amount("MoneyStock");
        }
        var economy=w.After.P("Economy");
        if(!Stocks(w.Before.P("Economy")) || !Stocks(economy))return null;
        if(Read(send,"InfluenceCost") is not decimal cost || Read(economy,"InfluenceStock") is not decimal stock ||
           stock>=cost || Read(economy,"MoneyStock") is not decimal money ||
           Read(w.Before.P("Economy"),"MoneyStock")!=money || Read(w.Before.P("Economy"),"InfluenceStock")!=stock ||
           Read(p,"WinnerWarScore") is not decimal score || last.P("TheirCurrentWarScoreExact").D()!=score ||
           Read(p,"IncludedTerritoriesCost")!=0 || Read(p,"IncludedDemandCost") is not decimal fees ||
           Read(p,"OverallDemandCost")!=fees || Read(p,"MoneyRetributionGainPer") is not decimal gain ||
           Read(p,"MoneyRetributionWarCostPer") is not decimal unit || p.I("MoneyRetributionCount")<0)return null;
        var claims=p.List("DemandTerms").ToArray();
        var land=p.List("TerritoryTerms").ToArray();
        var ids=p.List("IncludedTerritoryIndices").ToArray();
        var included=land.Where(x=>x.B("Included")).ToArray();
        // A complete, reparations-only editor may be opened by either side's war initiator.
        // Require explicit empty collections. No earlier or later editor can supply a missing value.
        if(claims.Length==0){
            if(!HasRows(p,"DemandTerms") || !HasRows(p,"IncludedTerritoryIndices") || ids.Length!=0 ||
               land.Length is 0 or >4096 || fees!=0 || !UniqueKeys(p) || CanceledDraftReview(p)=="" ||
               w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(first) || !UniqueKeys(last) ||
               first.P("TheirCurrentWarScoreExact").D()!=score || score<=0 || unit<=0 || gain<=0 ||
               land.Any(t=>t.P("Included").ValueKind!=JsonValueKind.False || t.I("TargetedByDemandCount")!=0 ||
                   Read(t,"WarCost")==null) || p.I("MoneyRetributionCount")<1 ||
               unit*p.I("MoneyRetributionCount")!=score)return null;
            decimal listed=gain*p.I("MoneyRetributionCount");
            return new(peer,0,score,0,listed,score,stock,cost,money-listed);
        }
        if(declarer!=peer || claims.Length>4096 || claims.Length!=included.Length || claims.Length!=ids.Length ||
           claims.Any(x=>!x.B("Included") || !x.B("CurrentValidity") || x.S("CurrentStatus")!="Valid" ||
               x.S("DemandGainType")!="Territory" || x.I("TargetTerritoryIndex")<0 || x.I("DemandIndex")<0 ||
               x.I("NumberOfGrievances")!=1 || x.B("IsObsolete") || Read(x,"WarCostPerGrievance")==null) ||
           claims.Select(x=>x.I("DemandIndex")).Distinct().Count()!=claims.Length ||
           land.Any(x=>x.I("TerritoryIndex")<0 || x.P("Included").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) ||
           land.Select(x=>x.I("TerritoryIndex")).Distinct().Count()!=land.Length ||
           included.Any(x=>x.I("TargetedByDemandCount")!=1) ||
           ids.Any(x=>x.ValueKind!=JsonValueKind.Number || !x.TryGetInt32(out _)))return null;
        var linked=claims.Select(x=>x.I("TargetTerritoryIndex")).Order().ToArray();
        if(!linked.SequenceEqual(included.Select(x=>x.I("TerritoryIndex")).Order()) ||
           !linked.SequenceEqual(ids.Select(x=>x.GetInt32()).Order()) ||
           claims.Sum(x=>Read(x,"WarCostPerGrievance")!.Value)!=fees)return null;
        int count=p.I("MoneyRetributionCount");
        decimal repairs=gain*count,estimate=fees+unit*count;
        return new(peer,linked.Length,score,fees,repairs,estimate,stock,cost,money-repairs);
    }

    static string PublishedDraftSelection(ActionWitness w,ReviewedDraft d){
        var m=w.After.P("Meta");
        var p=w.After.P("Diplomacy").List("SurrenderPropositions").ToArray();
        if(p is not [var editor] || editor.I("EmpireToFill")!=w.Seat || editor.I("WinnerEmpireIndex")!=d.Peer ||
            editor.I("LoserEmpireIndex")!=w.Seat || editor.S("Status")!="None" || !editor.B("ReceivesEdits") ||
            editor.S("EditorSlot")!="CurrentSurrenderToOtherProposition" ||
            editor.P("ProposedAtTurn").ValueKind!=JsonValueKind.Null || editor.P("IsForced").ValueKind!=JsonValueKind.Null ||
            editor.P("PoolAllocationIndex").Known() || editor.S("OfferReference").Length!=64 ||
            !editor.S("OfferReference").All(Uri.IsHexDigit) || m.I("EmpireIndex")!=w.Seat ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() ||
            !HasRows(w.After.P("Map"),"ExploredTerritories"))return "";
        var terms=editor.List("TerritoryTerms").ToArray();int listed=terms.Length;
        if(terms.Any(x=>x.I("TerritoryIndex")<0 || x.I("TargetedByDemandCount")!=(x.B("Included")?1:0) ||
            w.After.P("Map").List("ExploredTerritories").Count(t=>t.I("TerritoryIndex")==x.I("TerritoryIndex"))!=1))return "";
        var ids=terms.Where(x=>x.B("Included")).Select(x=>x.I("TerritoryIndex")).Order().ToArray();
        if(ids.Length==0 || ids.Length>=listed || ids.Length!=d.Count)return "";
        string names=string.Join(", ",ids.Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        return FormattableString.Invariant($"Your draft includes {ids.Length} of {listed} listed territories (IDs {names}). ");
    }
    static (bool Main,bool Clarified,bool Selection) DraftFeedback(ActionWitness w,ReviewedDraft d){
        string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        if(body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
            new[]{"Sent surrender","Surrender submitted","War ended"}.Any(x=>body.Contains(x,StringComparison.OrdinalIgnoreCase)))
            return (false,false,false);
        string line=body.Split('\n',2)[0].TrimEnd('\r');
        string head=$"SUCCESS: Draft only with E{d.Peer}. Winner E{d.Peer}, loser E{w.Seat}. "+
            $"Score={Number(d.Score)}, territories cost=0, demands cost={Number(d.Demands)}, reparations=True (read-only), vassalize=False. "+
            $"WarScoreBalance={Number(d.Estimate)}/{Number(d.Score)} (unused={Number(d.Score-d.Estimate)}) [ClientEstimate]. "+
            $"Submit available=False, cancel available=True. Submit Influence cost={Number(d.Cost)} (`ProposeToSurrender`). "+
            "Submission blocked (NotEnoughInfluence). ";
        string clarification=$"You have {Number(d.Stock)} Influence and need {Number(d.Cost-d.Stock)} more for this cost. "+
            (d.Count>0?$"Territories included through demands={d.Count}. Additional territory cost=0. Draft only. ":"");
        string tail=$"To cancel use only empireId={d.Peer}, op=cancel. Money claims 0 + separate reparations {Number(d.Repairs)}. "+
            $"Listed loser payment {Number(d.Repairs)}. Your projected balance before other effects {Number(d.Projected)}. "+
            $"Review view_panel(tab=\"diplomacy\",targetId=\"{d.Peer}\").";
        if(d.Count==0 && (w.Delivery!=null || line!="SUCCESS: "+w.Primary.S("VerificationMessage")))
            return (false,false,false);
        string selection=PublishedDraftSelection(w,d);
        bool named=selection.Length>0 && line==head+clarification+selection+tail;
        bool complete=named || line==head+clarification+tail;
        return (complete || line==head+tail,complete,named);
    }
    void CheckObservedDraft(ActionWitness w){
        var draft=ReadObservedDraft(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"surrender.UnsentOwnDraft","verified",
            draft==null?"":"verified",draft==null?"Unverified":null);
        if(draft==null)return;
        var shown=DraftFeedback(w,draft);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"surrender.DraftAndCosts","shown",
            shown.Main?"shown":"",w.Delivery);
        CheckValue("DraftClarification",w.T,w.Seat,w.Round,w.Frame,
            draft.Count==0?"surrender.InfluenceShortfallOnly":"surrender.ShortfallAndLinkedTerritories","shown",
            shown.Clarified?"shown":"",w.Delivery??(shown.Main && !shown.Clarified?"BaselineOnly":null));
        if(PublishedDraftSelection(w,draft).Length>0)
            CheckValue("DraftSelection",w.T,w.Seat,w.Round,w.Frame,"surrender.IncludedTerritoryIds","shown",
                shown.Selection?"shown":"",w.Delivery??(shown.Clarified && !shown.Selection?"CountOnly":null));
    }
    static TargetAssessment ObservedDraftContext(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadObservedDraft(w) is not {} d || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoReviewedOwnDraft");
        bool War(SimulationWitness s,J view){
            var rel=Peer(view,w.Seat,d.Peer);
            return s.Snapshot.I("BilateralReadback")==1 && s.Actual.I("BilateralReadback")==1 &&
                s.Actual.List("Partners").Where(x=>x.I("Peer")==d.Peer).Take(2).ToArray() is [var partner] &&
                SameContact(partner,rel,w.Seat,d.Peer) && partner.S("State")=="War" &&
                (d.Count!=0 || partner.I("Updated")>=0 && partner.I("Updated")<=s.Actual.I("Frame")) &&
                partner.I("Since")==rel.I("TurnWhenStateBegun") &&
                partner.P("War").I("Initiator")==rel.I("WarInitiatorEmpireIndex") &&
                partner.P("War").I("Turn")==rel.I("WarStartingTurn");
        }
        // EngineSample32 has no surrender editor readback. Agreement, demand, war or receipt rows cannot prove one.
        return War(a,w.Before) && War(b,w.After)?new("ContextOnly","WarPairWithoutSurrenderEditor"):
            Unread("NoSameClockWarPair");
    }
}
