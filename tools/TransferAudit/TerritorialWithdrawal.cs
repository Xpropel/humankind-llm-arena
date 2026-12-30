using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record LandWithdrawal(ClaimFrame Clock,string Kind,int Slot,int Region,int Created,int Grievance,int Born,decimal Gain,int Scale);

    static bool TerritoryClaim(ActionWitness w)=>w.Before.P("Diplomacy").List("Demands").Any(d=>
        d.I("InitiatorEmpireIndex")==w.Seat && d.I("TargetEmpireIndex")==w.Args.I("empireId") && d.S("TargetGainType")=="Territory");
    static LandWithdrawal? TerritorialWithdrawal(ActionWitness w){
        if(ClaimBoundary(w,false) is not {} c || c.Start.P("WorldSeed").Known() || c.End.P("WorldSeed").Known() ||
            c.Start.S("BridgeVersion")!="0.6.20" || c.Start.P("CapturedAtUtc").ValueKind!=JsonValueKind.String ||
            c.End.P("CapturedAtUtc").ValueKind!=JsonValueKind.String ||
            !c.Start.P("CapturedAtUtc").TryGetDateTimeOffset(out var earlier) ||
            !c.End.P("CapturedAtUtc").TryGetDateTimeOffset(out var later) || earlier==default || earlier>=later ||
            c.Full.List("Demands").ToArray() is not [var term] || c.Empty.List("Demands").Any() ||
            c.Full.List("Grievances").ToArray() is not [var g] || c.Empty.List("Grievances").Any() ||
            ReviewOutgoing(term,w.Seat,c.Peer,w.T)!=w.Parameters.S("review"))return null;
        int region=term.I("TargetTerritoryIndex"),slot=term.I("Index"),created=term.I("TurnCreated");
        string kind=term.S("GrievanceType");
        bool Claim(J item)=>item.S("TargetGainType")=="Territory" && item.S("TargetGainParamName")=="" &&
            item.P("MoneyValue").ValueKind==JsonValueKind.Null && item.P("MoneyValueExact").ValueKind==JsonValueKind.Null &&
            item.I("TargetTerritoryIndex")==region && item.S("GrievanceType")==kind;
        // A published invalid term can still occupy an outgoing slot. Check
        // the withdrawal action itself, never reinterpret it as enforcement.
        if(region<0 || slot<0 || created<c.Since || created>w.T || !MemoryName(kind) || term.S("Status")!="Invalid" ||
            term.I("GrievanceCount")!=1 || !Claim(term) || !Claim(g) || g.I("Index")<0 || g.I("LinkedDemandIndex")!=slot ||
            g.I("TurnCreated")<0 || g.I("TurnCreated")>created || g.I("AggrievedEmpireIndex")!=w.Seat ||
            g.I("OffenderEmpireIndex")!=c.Peer || g.S("Status")!="Active" || g.I("MaxDuration")<=0 ||
            g.P("IsCurrentlyValid").ValueKind!=JsonValueKind.False || g.P("Renounced").ValueKind!=JsonValueKind.False ||
            g.P("OverridedByDemand").ValueKind!=JsonValueKind.False || !Price39(term,"ConversionGain",out _) ||
            c.From.List("AvailableActions").Where(z=>z.S("Action")=="WithdrawDemands").ToArray() is not [var cancel] ||
            !cancel.B("IsAvailable") || cancel.S("FailureFlags")!="None" || !Price39(cancel,"MyWarSupportGain",out var gain) ||
            gain<=0 || gain>100)return null;
        int scale=w.Before.At("Economy.FixedPointScale").D() is >0?w.Before.P("Economy").I("FixedPointScale"):-1;
        if(scale<=0)return null;
        foreach(var v in new[]{w.Before,w.After}){
            var e=v.P("Economy");
            if(e.I("FixedPointScale")!=scale || !Price39(e,"MoneyStock",out var funds) || funds!=c.Treasury ||
                NativeDecimal(e.P("MoneyStockRaw"),scale)!=funds)return null;
        }
        return new(c,kind,slot,region,created,g.I("Index"),g.I("TurnCreated"),gain,scale);
    }
    static string LandReply(LandWithdrawal r,bool detail){
        var c=r.Clock;string funds=Number(c.Treasury),mine=Number(c.Mine),other=Number(c.Theirs);
        string extra=detail?$" Withdrew the claim to territory {r.Region} (grievance #{r.Grievance}, T{r.Born}). This does not establish a land transfer.":"";
        return $"SUCCESS: Diplomatic action `WithdrawDemands` with Empire #{c.Peer}. WithdrawDemands confirmed for [Demand#{r.Slot}({r.Kind}, Created=T{r.Created}, PublishedStatus=Invalid)]."+
            extra+$" Observed treasury {funds} → {funds}. Native crisis OnGoing → None. Current trade flags None."+
            $" | WarSupport(E{c.Peer}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`"+
            $" [Note: preview MyWS=+{Number(r.Gain)} did not apply immediately in-frame; CrisisStatus reset or over-time modifiers can defer or alter the net next-turn delta (not guaranteed 1:1 next turn — recheck WarSupport after turn roll)]";
    }
    void CheckLandWithdrawal(ActionWitness w){
        var term=TerritorialWithdrawal(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"WithdrawnTerritoryClaim","observed",term!=null?"observed":"",
            term==null?"UnboundSingleTerritoryClaim":null);
        if(term==null)return;
        var text=ActionBody(w.Body,w.Before,w.After,w.Seat);
        bool detail=text==LandReply(term,true),prior=text==LandReply(term,false);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"WithdrawnTerritoryClaim","exact",detail || prior?"exact":"",w.Delivery);
        CheckValue("WithdrawalDetails",w.T,w.Seat,w.Round,w.Frame,"RegionAndGrievance","included",detail?"included":"",
            w.Delivery??(prior?"TerritoryOmitted":null));
    }
    static TargetAssessment DirectLandWithdrawal(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(TerritorialWithdrawal(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.Clock.Start.I("SandboxFrame"),w.Frame) ||
            a.Scale!=r.Scale)return Unread("UnboundTerritoryClaim");
        bool? Present(SimulationWitness s,bool start){
            var v=s.Actual;
            if(v.I("TermReadback")!=1 || v.I("EconomicReadback")!=1 || v.I("PersonalReadback")!=1 || v.I("BilateralReadback")!=1 ||
                !HasRows(v,"OutgoingDemands") || NativeDecimal(v.At("Balances.Money"),s.Scale) is not decimal balance ||
                s.Snapshot.List("Seats").Where(z=>z.I("Seat")==r.Clock.Peer).ToArray() is not [var partner])return null;
            var other=partner.P("Simulation");
            if(other.I("Seat")!=r.Clock.Peer || other.I("Frame")!=v.I("Frame") || other.I("BilateralReadback")!=1)return null;
            foreach(var (sim,peer) in new[]{(v,r.Clock.Peer),(other,w.Seat)}){
                if(sim.List("Partners").Where(p=>p.I("Peer")==peer).ToArray() is not [var pair] ||
                    pair.I("Updated")<0 || pair.I("Updated")>sim.I("Frame") || pair.I("Viewer")!=sim.I("Seat"))return null;
                if(pair.S("State")!="Peace" || pair.I("Since")!=r.Clock.Since || pair.P("Stalled").ValueKind!=JsonValueKind.False)return false;
            }
            if(balance!=r.Clock.Treasury)return false;
            var active=v.List("OutgoingDemands").ToArray();
            if(!start)return active.Length==0;
            if(active is not [var entry])return false;
            if(entry.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                entry.P("Valid").ValueKind!=entry.P("StoredValidity").ValueKind ||
                entry.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null)return null;
            // The observer establishes withdrawal of this slot, not the
            // target region or a change of territory ownership.
            return entry.I("Viewer")==w.Seat && entry.I("Target")==r.Clock.Peer && entry.I("Slot")==r.Slot && entry.B("Active") &&
                entry.I("Created")==r.Created && entry.S("Kind")==r.Kind && entry.I("Count")==1 &&
                entry.S("Gain")=="Territory" && entry.P("Money").ValueKind==JsonValueKind.Null;
        }
        bool? before=Present(a,true),after=Present(b,false);
        if(before==false || after==false)return Observed(false,"ClaimSlotFundsOrPeaceChanged");
        return before==true && after==true?Observed(true,"TerritoryDemandRemovedNotLandTransfer"):Unread("NoBilateralWithdrawalSample");
    }
}