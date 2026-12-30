using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A DiplomaticAction entry omits the other party to any alliance. Do not
    // infer a third party or a treaty effect from the name of the grievance.
    const string EnemyKind="AlliedWithMyEnemy";
    sealed record EnemyFact(bool Accept,int Peer,int Start,int Since,int Scale,decimal Funds,decimal Mine,decimal Theirs,
        int Index,int Created,decimal Preview,FiledClaim? Filing);

    static bool EnemyCase(ActionWitness w)=>
        w.Kind=="grievance_action" && w.Parameters.S("action")=="CreateDemand" &&
            w.Before.P("Diplomacy").List("Grievances").Any(g=>g.I("Index")==w.Args.I("grievanceId") &&
                g.S("GrievanceType")==EnemyKind && g.S("TargetGainType")=="DiplomaticAction") ||
        w.Kind=="diplomatic_action" && w.Parameters.S("action")=="AcceptDemands" &&
            w.Before.P("Diplomacy").List("Demands").ToArray() is [var term] &&
            term.S("GrievanceType")==EnemyKind && term.S("Status")=="Valid" &&
            term.S("TargetGainType")=="DiplomaticAction";

    // Match DemandIdentity.Selector using this viewer's published reference.
    // This checks the display ID only. The receiving viewer does not have
    // the issuer's internal slot or the bridge's private signing key.
    static bool EnemyReview(J term,J p,int viewer,int peer,int turn)
    {
        string reference=term.S("IncomingReference");
        if(!UpperDigest(reference) || !UpperDigest(p.S("review")) ||
            ResponseReview([term],viewer,peer,turn,"AcceptDemands")!=p.S("review"))return false;
        var label=FormattableString.Invariant($"claim-selector/{viewer}/{peer}/{reference}");
        uint prefix=uint.Parse(Digest(label).AsSpan(0,8),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        return term.I("Index")==(int)(prefix&0x7fffffff);
    }

    static FiledClaim? EnemyFiling(ActionWitness w,int peer,int slot,int frame,int since,decimal funds,
        decimal mine,decimal other,int scale)
    {
        int id=w.Args.I("grievanceId");
        if(!ClaimCommand(w,true) || w.Args.P("grievanceId").ValueKind!=JsonValueKind.Number)return null;
        var first=w.Before.P("Diplomacy").List("Grievances").ToArray();
        var last=w.After.P("Diplomacy").List("Grievances").ToArray();
        if(first.Length==0 || first.Length!=last.Length ||
           new[]{first,last}.Any(a=>a.Select(x=>x.I("Index")).Distinct().Count()!=a.Length ||
               a.Any(g=>g.I("Index")<0 || g.I("AggrievedEmpireIndex")!=w.Seat || g.S("Status")!="Active" ||
                   g.P("LinkedDemandIndex").ValueKind!=JsonValueKind.Number ||
                   g.I("LinkedDemandIndex")!=(g.I("Index")==id && ReferenceEquals(a,last)?slot:-1))) ||
           first.Where(g=>g.I("Index")==id).ToArray() is not [var old] ||
           last.Where(g=>g.I("Index")==id).ToArray() is not [var selected] || !SameWarCard(old,selected) ||
           first.Where(g=>g.I("Index")!=id).Any(g=>last.Count(v=>SameData(g,v))!=1) ||
           old.I("OffenderEmpireIndex")!=peer || old.S("GrievanceType")!=EnemyKind ||
           old.S("TargetGainType")!="DiplomaticAction" || old.P("TargetTerritoryIndex").D()!=-1 ||
           old.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null || !NoPayment(old) || !old.B("IsCurrentlyValid") ||
           old.P("Renounced").ValueKind!=JsonValueKind.False || old.P("OverridedByDemand").ValueKind!=JsonValueKind.False ||
           old.I("TurnCreated")<0 || old.I("TurnCreated")>w.T || (long)w.T-old.I("TurnCreated")>=old.I("MaxDuration"))return null;
        var a=Peer(w.Before,w.Seat,peer);var b=Peer(w.After,w.Seat,peer);
        var offers=a.List("GrievanceOpportunities").Where(x=>x.I("GrievanceIndex")==id).ToArray();
        if(offers.Length!=2 || new[]{"CreateDemand","RenounceGrievance"}.Any(op=>offers.Count(x=>x.S("Action")==op &&
           x.S("GrievanceType")==EnemyKind && x.I("TurnObserved")==old.I("TurnCreated") &&
           x.B("IsAvailable") && x.B("BatchAvailable") && x.S("FailureFlags")=="None")!=1) ||
           !HasRows(b,"GrievanceOpportunities") || b.List("GrievanceOpportunities").Any(x=>x.I("GrievanceIndex")==id))return null;
        static bool Locked(J x)=>x.S("FailureFlags").Split(['|',',',' '],StringSplitOptions.RemoveEmptyEntries)
            .Contains("OwnerHasDemand",StringComparer.Ordinal);
        if(a.List("AvailableActions").Any(Locked) ||
           !b.List("AvailableActions").Any(x=>x.S("Action").StartsWith("Propose",StringComparison.Ordinal) && Locked(x)) ||
           b.List("AvailableActions").Any(x=>Locked(x) && x.P("IsAvailable").ValueKind!=JsonValueKind.False))return null;
        return new(frame,id,old.I("TurnCreated"),scale,"Peace",since,funds,mine,other,last.Length-1,1,0,true,"None",
            new(slot,peer,w.T,EnemyKind,"DiplomaticAction",-1),[]);
    }

    static EnemyFact? ReadEnemyAction(ActionWitness w)
    {
        bool accept=w.Kind=="diplomatic_action";
        var m=w.Before.P("Meta");var end=w.After.P("Meta");var p=w.Parameters;
        int peer=w.Args.I("empireId"),seat=w.Seat,first=m.I("SandboxFrame");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        if(!EnemyCase(w) || w.T<1 || w.Phase!=1 || w.Round<1 || seat is <0 or >=4 || peer is <0 or >=4 || peer==seat ||
           !UniqueKeys(w.Primary) || !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")=="" ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order || !WholeObject(p,3) ||
           !WholeObject(w.Args,accept?2:3) || w.Args.P("empireId").ValueKind!=JsonValueKind.Number ||
           p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           p.EnumerateObject().Any(x=>x.Value.ValueKind!=JsonValueKind.String) ||
           first<0 || first>=w.Frame || w.Frame!=end.I("SandboxFrame") || scale!=1000 ||
           m.I("SeatObservationSequence")<=0 || end.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
           Stamp(m,"CapturedAtUtc") is not {} dt || !(Stamp(end,"CapturedAtUtc")>dt))return null;
        var start=Peer(w.Before,seat,peer);var stop=Peer(w.After,seat,peer);
        int since=start.I("TurnWhenStateBegun");
        if(since<0 || since>w.T || start.P("MyWarSupport").D() is not decimal mine || mine is <0 or >100 ||
           start.P("TheirWarSupport").D() is not decimal other || other is <0 or >100 ||
           !Price39(w.Before.P("Economy"),"MoneyStock",out decimal funds))return null;
        foreach(var (v,post) in new[]{(w.Before,false),(w.After,true)}){
            var meta=v.P("Meta");var economy=v.P("Economy");var diplomacy=v.P("Diplomacy");
            var r=Peer(v,seat,peer);var c=r.P("Conflict");bool active=accept!=post;
            if(!UniqueKeys(meta) || !UniqueKeys(diplomacy) || !UniqueKeys(economy) ||
               new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(m.S(k)) || m.S(k)!=meta.S(k)) ||
               meta.I("EmpireIndex")!=seat || meta.I("Turn")!=w.T || !meta.B("IsAlive") ||
               meta.P("IsReady").ValueKind!=JsonValueKind.False || meta.S("BridgeVersion")!="0.6.20" ||
               meta.P("WorldSeed").Known() || meta.I("NumberOfMajorEmpires")!=4 ||
               meta.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(meta.P("EmpireGuid").Value()) ||
               !SameData(m.P("EmpireGuid"),meta.P("EmpireGuid")) || meta.I("WorldWidth")<1 || meta.I("WorldHeight")<1 ||
               meta.I("WorldWidth")!=m.I("WorldWidth") || meta.I("WorldHeight")!=m.I("WorldHeight") ||
               meta.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               meta.P("WorldWrap").ValueKind!=m.P("WorldWrap").ValueKind ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(diplomacy,"Demands") ||
               diplomacy.List("Demands").Count()!=(active?1:0) || !HasRows(r,"AvailableActions") ||
               diplomacy.I("GrievanceViewerEmpireIndex")!=seat || !r.B("IsFullyKnown") || !r.B("OtherIsAlive") ||
               r.P("IsAtWar").ValueKind!=JsonValueKind.False || r.S("DiplomaticState")!="Peace" ||
               r.I("TurnWhenStateBegun")!=since || !r.B("TheirWarSupportKnown") ||
               r.P("MyWarSupport").D()!=mine || r.P("TheirWarSupport").D()!=other ||
               r.P("ExternalTrade").S("TradeFailureFlags")!=(active?"OnGoingCrisis":"None") ||
               c.S("CrisisStatus")!=(active?"OnGoing":"None") || !c.B("DemandSourcesRead") ||
               c.P("HasStalled").ValueKind!=JsonValueKind.False || c.P("Treaty").ValueKind!=JsonValueKind.Null ||
               c.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False || c.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null ||
               economy.I("FixedPointScale")!=scale || !Price39(economy,"MoneyStock",out var current) ||
               current!=funds || NativeDecimal(economy.P("MoneyStockRaw"),scale)!=funds)return null;
        }
        var term=(accept?w.Before:w.After).P("Diplomacy").List("Demands").Single();
        int slot=term.I("Index"),created=term.I("TurnCreated");
        if(slot<0 || created<since || created>w.T || term.I("InitiatorEmpireIndex")!=(accept?peer:seat) ||
           term.I("TargetEmpireIndex")!=(accept?seat:peer) || term.S("GrievanceType")!=EnemyKind ||
           term.S("Status")!="Valid" || term.I("GrievanceCount")!=1 || term.S("TargetGainType")!="DiplomaticAction" ||
           term.P("TargetTerritoryIndex").D()!=-1 || !NoPayment(term) ||
           new[]{"ConversionGain","ConversionGainExact","WarScoreCost","WarScoreCostExact"}.Any(k=>term.P(k).ValueKind!=JsonValueKind.Null))return null;
        if(!accept){
            if(created!=w.T || term.P("IncomingReference").ValueKind!=JsonValueKind.Null ||
               EnemyFiling(w,peer,slot,first,since,funds,mine,other,scale) is not {} f)return null;
            return new(false,peer,first,since,scale,funds,mine,other,slot,created,0,f);
        }
        if(w.Order!="OrderDiplomaticAction" || w.Args.S("action")!="AcceptDemands" || !EnemyReview(term,p,seat,peer,w.T) ||
           start.List("AvailableActions").Where(x=>x.S("Action")=="AcceptDemands").ToArray() is not [var offer] ||
           !offer.B("IsAvailable") || !offer.B("CanAfford") || offer.S("FailureFlags")!="None" ||
           offer.S("DestinationState")!="Peace" || offer.P("MyWarSupportGainExact").D() is not decimal gain ||
           gain is <=0 or >100 || offer.P("MyWarSupportGain").D()!=gain ||
           stop.List("AvailableActions").Where(x=>x.S("Action")=="AcceptDemands").ToArray() is not [var spent] ||
           spent.P("IsAvailable").ValueKind!=JsonValueKind.False || spent.S("FailureFlags")!="OtherHasNoDemand" ||
           spent.P("MyWarSupportGainExact").D()!=0 || spent.P("MyWarSupportGain").D()!=0)return null;
        return new(true,peer,first,since,scale,funds,mine,other,slot,created,gain,null);
    }
}
