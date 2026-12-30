using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A retained money demand is a separate slot in the viewer's own embassy.
    // Never identify it with the grievance by matching numeric indices.
    sealed record SeparateDemand(int Peer,int Slot,int Created,string Kind,decimal Price);
    static SeparateDemand? DistinctMoneyClaim(ActionWitness w)
    {
        int other=w.Args.I("empireId");
        if(!ReligionRenunciation(w) || !WholeObject(w.Args,3) || !WholeObject(w.Parameters,3) ||
            w.Before.P("Diplomacy").P("Demands").ValueKind!=JsonValueKind.Array ||
            w.After.P("Diplomacy").P("Demands").ValueKind!=JsonValueKind.Array ||
            w.Before.At("Diplomacy.Demands").GetRawText()!=w.After.At("Diplomacy.Demands").GetRawText())return null;
        SeparateDemand? result=null;
        foreach(var v in new[]{w.Before,w.After}){
            var rel=Peer(v,w.Seat,other);var d=v.P("Diplomacy");
            if(rel.P("IsAtWar").ValueKind!=JsonValueKind.False || rel.At("Conflict.CrisisStatus").Value()!="None" ||
                rel.At("Conflict.HasStalled").ValueKind!=JsonValueKind.False ||
                rel.At("ExternalTrade.TradeFailureFlags").Value()!="None" ||
                d.List("Grievances").Count()!=1 || d.List("Demands").ToArray() is not [var term] ||
                term.I("Index")<0 || term.P("IncomingReference").ValueKind!=JsonValueKind.Null)return null;
            int target=term.I("TargetEmpireIndex");
            if(target<0 || target==w.Seat || target==other || target>=v.P("Meta").I("NumberOfMajorEmpires") ||
                !Peer(v,w.Seat,target).B("IsFullyKnown") ||
                PricedTerm(term,w.Seat,target,w.T,false) is not {Count:1,Money:>0,Kind:"Trespassing"} fact ||
                fact.Date>=w.T)return null;
            var actual=new SeparateDemand(target,term.I("Index"),fact.Date,fact.Kind,fact.Money);
            if(result!=null && result!=actual)return null;
            result=actual;
        }
        return result;
    }

    static TargetAssessment SeparateDemandTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,
        RenouncedClaim f,SeparateDemand other)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,f.Start,w.Frame) || a.Scale!=f.Scale || other.Peer==f.Peer)
            return Unread("NoSameSeatReligionPair");
        bool allLegacy=true,allNew=true;
        foreach(var sample in new[]{a,b}){
            var s=sample.Actual;var head=sample.Snapshot;
            if(new[]{"EconomicReadback","TermReadback","OwnGrievanceReadback","BilateralReadback"}
                .Any(tag=>s.I(tag)!=1 || head.I(tag)!=1) ||
                NativeDecimal(s.At("Balances.Money"),sample.Scale) is not decimal funds ||
                !HasRows(s,"OwnGrievances") || !HasRows(s,"OutgoingDemands") ||
                s.List("Partners").Where(x=>x.I("Peer")==f.Peer).ToArray() is not [var link])return Unread("NoReligionReadings");
            if(funds!=f.Money || link.I("Viewer")!=w.Seat || link.S("State")!="Peace" ||
                link.I("Since")!=Peer(w.Before,w.Seat,f.Peer).I("TurnWhenStateBegun") ||
                link.P("Stalled").ValueKind!=JsonValueKind.False || s.List("OutgoingDemands").ToArray() is not [var d])
                return Observed(false,"OtherMoneyClaimOrBalanceConflict");
            if(d.P("EffectiveMoneyValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                d.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                d.P("Valid").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return Unread("NoMoneyValidityReadings");
            if(d.I("Viewer")!=w.Seat || d.I("Target")!=other.Peer || d.I("Slot")!=other.Slot || !d.B("Active") ||
                d.I("Created")!=other.Created || d.S("Kind")!=other.Kind || d.I("Count")!=1 || d.S("Gain")!="Money" ||
                d.P("Money").D()!=other.Price || d.B("StoredValidity")!=d.B("Valid") || !d.B("EffectiveMoneyValidity"))
                return Observed(false,"OtherMoneyClaimOrBalanceConflict");
            bool legacy=head.P("OwnReligionGrievanceReadback").ValueKind==JsonValueKind.Undefined &&
                s.P("OwnReligionGrievanceReadback").ValueKind==JsonValueKind.Undefined;
            bool current=head.I("OwnReligionGrievanceReadback")==1 && s.I("OwnReligionGrievanceReadback")==1;
            allLegacy&=legacy;allNew&=current;
            if(legacy){
                if(s.List("OwnGrievances").Any())return Unread("LegacyGrievanceScopeUnknown");
                continue;
            }
            if(!current || s.List("OwnGrievances").ToArray() is not [var g])return Unread("NoReligionGrievanceRow");
            if(g.I("Slot")!=f.Slot || g.I("Viewer")!=w.Seat || g.I("Peer")!=f.Peer ||
                g.I("Observed")!=f.Born || g.I("Duration")!=f.Duration || g.S("Kind")!="FollowingADifferentReligion" ||
                g.S("Gain")!="ForceReligion" || g.P("Demand").D()!=-1 || g.P("Superseded").ValueKind!=JsonValueKind.False ||
                g.P("Renounced").ValueKind!=(sample.Frame==f.Start?JsonValueKind.False:JsonValueKind.True))
                return Observed(false,"ReligionGrievanceRowConflict");
        }
        return allLegacy?new("ContextOnly","RetainedSeparateMoneyDemandNoReligionRows"):
            allNew?Observed(true,"OwnReligionGrievanceRenouncedSeparateDemandKept"):Unread("MixedReligionReadback");
    }

    // Withdrawing a current demand does not prove its historical source grievance.
    // Bind the selected active slot directly, with no inferred expiry or grievance index.
    static OutboundFact? UnlinkedWithdrawal(ActionWitness w)
    {
        if(ClaimBoundary(w,false) is not {} scope)return null;
        var (peer,since,a,b,from,to,full,empty,mine,theirs,balance)=scope;
        if(full.List("Demands").ToArray() is not [var term] || empty.List("Demands").Any() ||
            term.P("IncomingReference").ValueKind!=JsonValueKind.Null || term.I("Index")<0 ||
            PricedTerm(term,w.Seat,peer,w.T,false) is not {Count:1,Money:>0,Kind:"UnprovokedAttack"} claim ||
            claim.Date<since || claim.Date>=w.T || ReviewOutgoing(term,w.Seat,peer,w.T)!=w.Parameters.S("review") ||
            full.P("Grievances").GetRawText()!=empty.P("Grievances").GetRawText() ||
            full.List("Grievances").Any(g=>g.I("LinkedDemandIndex")==term.I("Index")) ||
            !from.B("IsFullyKnown") || !to.B("IsFullyKnown") ||
            from.List("AvailableActions").Where(x=>x.S("Action")=="WithdrawDemands").ToArray() is not [var cancel] ||
            to.List("AvailableActions").Where(x=>x.S("Action")=="WithdrawDemands").ToArray() is not [var done] ||
            !cancel.B("IsAvailable") || cancel.S("FailureFlags")!="None" ||
            cancel.P("MyWarSupportGainExact").D() is not decimal gain || gain is <=0 or >100 ||
            cancel.P("MyWarSupportGain").D()!=gain || done.P("IsAvailable").ValueKind!=JsonValueKind.False ||
            done.S("FailureFlags")!="OwnerHasNoDemand" ||
            Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start))return null;
        foreach(var view in new[]{w.Before,w.After}){
            var econ=view.P("Economy");
            if(econ.I("FixedPointScale")<=0 || NativeDecimal(econ.P("MoneyStockRaw"),econ.I("FixedPointScale"))!=balance)
                return null;
        }
        return new(a.I("SandboxFrame"),peer,since,claim.Date,term.I("Index"),-1,-1,claim.Kind,claim.Money,
            balance,mine,theirs,false,0,gain);
    }

    static OutboundFact? VerifiedOutgoing(ActionWitness w,bool add) =>
        OutgoingState(w,add)??(add?null:UnlinkedWithdrawal(w));

    static string VisibleLandNotice(ActionWitness w,int peer)
    {
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" ||
            !WholeObject(w.Args,2) || !WholeObject(w.Parameters,3) || w.T<1 || w.Seat<0 || peer<0 || peer==w.Seat ||
            w.Parameters.S("action")!="StallForTime" || w.Args.S("action")!="StallForTime" ||
            w.Args.I("empireId")!=peer || w.Parameters.S("otherEmpireIndex")!=peer.ToString() ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
            w.Primary.S("ActionId")=="" || w.Parameters.S("review").Length!=64)return "";
        var start=w.Before.P("Meta");var finish=w.After.P("Meta");
        if(start.I("SandboxFrame")<0 || start.I("SandboxFrame")>=w.Frame || finish.I("SandboxFrame")!=w.Frame ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(start.S(k)) || start.S(k)!=finish.S(k)) ||
            start.I("SeatObservationSequence")<=0 || finish.I("SeatObservationSequence")<=start.I("SeatObservationSequence") ||
            Stamp(start,"CapturedAtUtc") is not {} low || !(Stamp(finish,"CapturedAtUtc")>low))return "";
        int? region=null;string? reference=null;
        foreach(var (v,post) in new[]{(w.Before,false),(w.After,true)}){
            var meta=v.P("Meta");var rel=Peer(v,w.Seat,peer);
            if(meta.I("EmpireIndex")!=w.Seat || meta.I("Turn")!=w.T || !meta.B("IsAlive") ||
                meta.P("IsReady").ValueKind!=JsonValueKind.False || !HasRows(v,"UnavailableSections") ||
                v.List("UnavailableSections").Any() || !rel.B("IsFullyKnown") || !rel.B("OtherIsAlive") ||
                rel.P("IsAtWar").ValueKind!=JsonValueKind.False || rel.S("DiplomaticState")!="Peace" ||
                !rel.P("Conflict").B("DemandSourcesRead") ||
                rel.At("Conflict.HasStalled").ValueKind!=(post?JsonValueKind.True:JsonValueKind.False) ||
                rel.At("Conflict.CrisisStatus").Value()!="OnGoing")return "";
            var selected=v.P("Diplomacy").List("Demands").Where(x=>x.I("InitiatorEmpireIndex")==peer &&
                x.I("TargetEmpireIndex")==w.Seat).ToArray();
            if(selected is not [var claim] || claim.I("TargetTerritoryIndex")<0 || claim.I("Index")<0 ||
                claim.S("TargetGainType")!="Territory" || claim.S("GrievanceType")!="OppressingTheFaithful" ||
                claim.S("Status")!="Valid" || claim.I("TurnCreated")<0 || claim.I("TurnCreated")>w.T ||
                claim.I("GrievanceCount")!=1 || claim.P("MoneyValueExact").Known() ||
                claim.P("MoneyValue").Known() || claim.P("ConversionGain").Known() || claim.P("ConversionGainExact").Known() ||
                claim.S("TargetGainParamName")!="" || claim.S("IncomingReference").Length!=64 ||
                (reference!=null && reference!=claim.S("IncomingReference")) ||
                ResponseReview(selected,w.Seat,peer,w.T,"StallForTime")!=w.Parameters.S("review"))return "";
            int territory=claim.I("TargetTerritoryIndex");
            if(region.HasValue && region!=territory || v.P("Map").List("ExploredTerritories")
                .Where(x=>x.I("TerritoryIndex")==territory).ToArray() is not [var land] || land.I("OwnerEmpireIndex")!=w.Seat)return "";
            region=territory;
            reference=claim.S("IncomingReference");
        }
        return FormattableString.Invariant($" Retained claim to territory {region}. Still shown as yours at F{w.Frame}. Stalling leaves the demand open.");
    }

    static bool LandOrHistoricalStatus(ActionWitness w,J claim,int peer,string line)
    {
        string prefix=$"Demand#D{claim.I("Index")}({claim.S("GrievanceType")}, Created=T{claim.I("TurnCreated")}, ";
        string old=prefix+"RawStatus="+claim.S("Status")+")";
        string published=prefix+"PublishedStatus="+claim.S("Status")+")";
        const string marker=" Retained claim to territory ";
        if(!line.Contains("PublishedStatus=") && !line.Contains(marker))return line.Contains(old);
        string notice=VisibleLandNotice(w,peer);
        return notice.Length>0 && line.Split(published).Length==2 && !line.Contains("RawStatus=") &&
            line.Split(marker).Length==2 && line.Contains(notice);
    }

    static bool RetainedLandKind(ActionWitness w,SimulationWitness a,SimulationWitness b,int peer)
    {
        if(VisibleLandNotice(w,peer).Length==0 || !WitnessPair(a,b,w.T,w.Seat,w.Before.At("Meta.SandboxFrame").GetInt32(),w.Frame))
            return false;
        foreach(var (v,s) in new[]{(w.Before,a),(w.After,b)}){
            var claim=v.P("Diplomacy").List("Demands").Single(x=>x.I("InitiatorEmpireIndex")==peer &&
                x.I("TargetEmpireIndex")==w.Seat);
            if(s.Snapshot.I("PersonalReadback")!=1 || s.Snapshot.I("TermReadback")!=1 ||
                s.Snapshot.List("Seats").Where(x=>x.I("Seat")==peer).ToArray() is not [var side])return false;
            var sender=side.P("Simulation");
            if(sender.I("PersonalReadback")!=1 || sender.I("TermReadback")!=1 ||
                sender.I("Seat")!=peer || !PublishedAt(sender.I("Frame"),s.Frame) ||
                sender.List("Partners").Count(x=>x.I("Viewer")==peer && x.I("Peer")==w.Seat)!=1 ||
                sender.List("OutgoingDemands").Where(x=>x.I("Target")==w.Seat).ToArray() is not [var term] ||
                term.I("Viewer")!=peer || !term.B("Active") || term.S("Gain")!="Territory" || term.P("Money").Known() ||
                term.S("Kind")!=claim.S("GrievanceType") || term.I("Count")!=1 || term.I("Created")!=claim.I("TurnCreated"))return false;
        }
        // The current engine sample lacks the region id. This can only refine ContextOnly.
        return true;
    }
}
