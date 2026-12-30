using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // StallForTime acts on the full inbox. A repeated amount is not an identity.
    // Keep private aliases and native slot numbers in their own domains. Compare
    // term multiplicities across domains and row identities across time.
    sealed record StallInbox(J[] Public,J[] Native,int Since,int Updated);

    static bool SameStallRoster(J[] shown,J[] retained,J[] raw,J[] next,int sender,int seat,int t)
    {
        if(shown.Length is <2 or >8 || shown.Length!=retained.Length || shown.Length!=raw.Length ||
           shown.Length!=next.Length || sender<0 || seat<0 || seat==sender || t<=0)return false;
        var aliases=new HashSet<string>(StringComparer.Ordinal);
        var seen=new HashSet<int>();
        var slots=new HashSet<int>();
        var prices=new Dictionary<ClaimFacts,int>();
        foreach(var claim in shown){
            if(claim.ValueKind!=JsonValueKind.Object || !UniqueKeys(claim) ||
               claim.P("Index").ValueKind!=JsonValueKind.Number || !claim.P("Index").TryGetInt32(out int key) || key<0 ||
               !seen.Add(key) || !UpperDigest(claim.S("IncomingReference")) ||
               !aliases.Add(claim.S("IncomingReference")) || claim.S("TargetGainParamName")!="" ||
               claim.P("ConversionGain").ValueKind!=JsonValueKind.Null ||
               claim.P("ConversionGainExact").ValueKind!=JsonValueKind.Null ||
               claim.P("WarScoreCost").ValueKind!=JsonValueKind.Null ||
               claim.P("WarScoreCostExact").ValueKind!=JsonValueKind.Null ||
               PricedTerm(claim,sender,seat,t,false) is not {Count:>0,Money:>0} visible ||
               retained.Where(r=>r.I("Index")==key).Take(2).ToArray() is not [var other] ||
               !UniqueKeys(other) || !SameData(claim,other))return false;
            prices[visible]=prices.GetValueOrDefault(visible)+1;
        }
        foreach(var native in raw){
            if(PublishedRetainedMoney(native,sender,seat,t) is not {} item ||
               !slots.Add(item.Slot) || !prices.TryGetValue(item.Facts,out int count) || count<=0 ||
               next.Where(r=>r.I("Slot")==item.Slot).Take(2).ToArray() is not [var other] ||
               !UniqueKeys(other) || !SameData(native,other))return false;
            prices[item.Facts]=count-1;
        }
        return prices.Values.All(n=>n==0);
    }

    static TargetAssessment? CompleteStallInbox(ActionWitness w,SimulationWitness a,SimulationWitness b,int peer)
    {
        var m=w.Before.P("Meta");var last=w.After.P("Meta");
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.Phase!=1 ||
           w.Parameters.S("action")!="StallForTime" || w.Parameters.S("otherEmpireIndex")!=peer.ToString() ||
           w.Args.S("action")!="StallForTime" || w.Args.P("empireId").D()!=peer ||
           !WholeObject(w.Parameters,3) || !WholeObject(w.Args,2) || !UpperDigest(w.Parameters.S("review")) ||
           !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.S("ActionType")!=w.Kind ||
           w.Primary.S("OrderType")!=w.Order || !WitnessPair(a,b,w.T,w.Seat,m.I("SandboxFrame"),w.Frame) ||
           m.I("SeatObservationSequence")<=0 || last.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
           m.P("EmpireGuid").D() is not >0 || !SameData(m.P("EmpireGuid"),last.P("EmpireGuid")) ||
           !SameData(m.P("NumberOfMajorEmpires"),last.P("NumberOfMajorEmpires")) ||
           m.I("NumberOfMajorEmpires")<=Math.Max(w.Seat,peer) ||
           new[]{"LoadId","GameId"}.Any(k=>string.IsNullOrWhiteSpace(m.S(k)) || m.S(k)!=last.S(k)) ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           !(Stamp(m,"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return null;

        StallInbox? Inspect(J player,SimulationWitness sample,bool final)
        {
            var meta=player.P("Meta");var root=sample.Snapshot;
            var rel=Peer(player,w.Seat,peer);var conflict=rel.P("Conflict");
            if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.S("BridgeVersion")!="0.6.20" ||
               meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || meta.I("SandboxFrame")!=sample.Frame ||
               !HasRows(player,"UnavailableSections") || player.List("UnavailableSections").Any() ||
               root.I("Turn")!=w.T || root.I("Frame")!=sample.Frame ||
               root.S("Game")!=m.S("GameId") || root.S("Load")!=m.S("LoadId") ||
               !(Stamp(root,"BeganUtc")<=Stamp(root,"Utc")) || !(Stamp(root,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
               !rel.B("OtherIsAlive") || !rel.B("IsFullyKnown") || !FieldFalse(rel,"IsAtWar") ||
               rel.S("DiplomaticState")!="Peace" || conflict.S("CrisisStatus")!="OnGoing" ||
               !conflict.B("DemandSourcesRead") || !FieldFalse(conflict,"MustAnswerEnforcedDemand") ||
               conflict.P("HasStalled").ValueKind!=(final?JsonValueKind.True:JsonValueKind.False) ||
               rel.List("AvailableActions").Where(x=>x.S("Action")=="StallForTime").Take(2).ToArray() is not [var button] ||
               button.P("IsAvailable").ValueKind!=(final?JsonValueKind.False:JsonValueKind.True) ||
               button.S("FailureFlags")!=(final?"AlreadyStalling":"None") ||
               root.I("TermReadback")!=1 || root.I("PersonalReadback")!=1 ||
               root.List("Seats").Where(x=>x.I("Seat")==peer).ToArray() is not [var them] ||
               root.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var us] ||
               !them.B("IsAlive") || !us.B("IsAlive") || !SameData(us.P("Simulation"),sample.Actual) ||
               Digest(sample.Actual.GetRawText())!=sample.NativeSha256)return null;
            var sender=them.P("Simulation");var receiver=sample.Actual;
            if(sender.I("Seat")!=peer || !PublishedAt(sender.I("Frame"),sample.Frame) ||
               new[]{sender,receiver}.Any(s=>s.I("PersonalReadback")!=1 || s.I("TermReadback")!=1) ||
               sender.List("Partners").Where(x=>x.I("Peer")==w.Seat).ToArray() is not [var p] ||
               receiver.List("Partners").Where(x=>x.I("Peer")==peer).ToArray() is not [var q] ||
               p.I("Viewer")!=peer || q.I("Viewer")!=w.Seat || p.S("State")!="Peace" || q.S("State")!="Peace" ||
               p.I("Since")<0 || p.I("Since")>w.T || p.I("Since")!=q.I("Since") ||
               p.I("Updated")<0 || p.I("Updated")!=q.I("Updated") || !FieldFalse(p,"Stalled") ||
               q.P("Stalled").ValueKind!=(final?JsonValueKind.True:JsonValueKind.False) ||
               !HasRows(sender,"OutgoingDemands") || !HasRows(player.P("Diplomacy"),"Demands"))return null;
            var terms=player.P("Diplomacy").List("Demands").ToArray();
            var native=sender.List("OutgoingDemands").ToArray();
            if(ResponseReview(terms,w.Seat,peer,w.T,"StallForTime")!=w.Parameters.S("review"))return null;
            return new(terms,native,p.I("Since"),p.I("Updated"));
        }
        var x=Inspect(w.Before,a,false);var y=Inspect(w.After,b,true);
        if(x==null || y==null || y.Since!=x.Since || y.Updated<=x.Updated ||
           !SameStallRoster(x.Public,y.Public,x.Native,y.Native,peer,w.Seat,w.T))return null;
        return new("Match","StallWithUnchangedPublishedMoneySet",
            PeerBefore:Digest(JsonSerializer.Serialize(x.Native)),PeerAfter:Digest(JsonSerializer.Serialize(y.Native)));
    }
}
