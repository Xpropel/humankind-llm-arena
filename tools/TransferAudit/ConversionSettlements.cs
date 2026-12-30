using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A partner's recorded debit or credit is operator evidence only.
    // It never enters the recipient's model view or the host command path.
    private sealed record ConversionSettlement(int Peer,int First,int Since,int Scale,int Terms,decimal Quote,
        decimal Start,decimal End,bool Stalled,string SupportText);
    private readonly List<object> conversionReadings=[];

    static bool IncomingConversionCase(ActionWitness w)=>w.Kind=="diplomatic_action" &&
        w.Order=="OrderDiplomaticAction" && w.Parameters.S("action")=="AcceptDemands" &&
        w.Before.P("Diplomacy").List("Demands").Any(x=>x.I("InitiatorEmpireIndex")==w.Args.I("empireId") &&
            x.I("TargetEmpireIndex")==w.Seat && x.S("Status")=="Invalid");

    private static ConversionSettlement? ClosedConversion(ActionWitness w)
    {
        int payer=w.Seat,peer=w.Args.I("empireId");
        var x=w.Before.P("Meta");var y=w.After.P("Meta");var p=w.Parameters;
        int first=x.I("SandboxFrame"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(!IncomingConversionCase(w) || !WholeObject(w.Args,2) || !UniqueKeys(w.Args) ||
            w.Args.S("action")!="AcceptDemands" || !WholeObject(p,3) || !UniqueKeys(p) ||
            p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) || !UpperDigest(p.S("review")) ||
            w.T<1 || w.Phase<1 || w.Round<1 || payer<0 || peer<0 || peer==payer || first<0 || first>=w.Frame || scale<=0 ||
            !SuccessfulOrder(w.Primary) || !UniqueKeys(w.Primary) || w.Primary.S("ActionId")=="" ||
            w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            w.Primary.I("PostOrderResponseValue")!=1 || w.Primary.S("FailureCode")!="" ||
            x.I("SeatObservationSequence")<1 || y.I("SeatObservationSequence")<=x.I("SeatObservationSequence") ||
            Stamp(x,"CapturedAtUtc") is not {} dt || !(Stamp(y,"CapturedAtUtc")>dt) ||
            x.S("GameId")=="" || x.S("LoadId")=="" || !PositiveId(x.P("EmpireGuid").Value()) ||
            !SameData(x.P("EmpireGuid"),y.P("EmpireGuid")) || x.I("WorldWidth")<=0 || x.I("WorldHeight")<=0)return null;
        var a=Peer(w.Before,payer,peer);var b=Peer(w.After,payer,peer);
        int since=a.I("TurnWhenStateBegun");
        if(since<0 || since>w.T || a.At("Conflict.HasStalled").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            a.List("AvailableActions").Where(z=>z.S("Action")=="AcceptDemands").ToArray() is not [var option] ||
            !option.B("IsAvailable") || !option.B("CanAfford") || option.S("FailureFlags")!="None" ||
            option.S("DestinationState")!="Peace" || b.List("AvailableActions").Where(z=>z.S("Action")=="AcceptDemands")
                .Take(2).ToArray() is not [var closed] || closed.P("IsAvailable").ValueKind!=JsonValueKind.False ||
            closed.S("FailureFlags")!="OtherHasNoDemand")return null;
        decimal start=0,end=0;
        foreach(var (view,rel,post) in new[]{(w.Before,a,false),(w.After,b,true)}){
            var meta=view.P("Meta");var econ=view.P("Economy");var dip=view.P("Diplomacy");var c=rel.P("Conflict");
            if(!UniqueKeys(meta) || !UniqueKeys(rel) || !UniqueKeys(dip.P("Demands")) ||
                meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
                meta.I("EmpireIndex")!=payer || meta.I("Turn")!=w.T || meta.I("NumberOfMajorEmpires")!=x.I("NumberOfMajorEmpires") ||
                Math.Max(peer,payer)>=meta.I("NumberOfMajorEmpires") ||
                meta.I("WorldWidth")!=x.I("WorldWidth") || meta.I("WorldHeight")!=x.I("WorldHeight") ||
                meta.S("LoadId")!=x.S("LoadId") || meta.S("GameId")!=x.S("GameId") ||
                meta.I("SandboxFrame")!=(post?w.Frame:first) || !HasRows(view,"UnavailableSections") ||
                view.List("UnavailableSections").Any() || dip.I("GrievanceViewerEmpireIndex")!=payer ||
                !HasRows(dip,"Demands") || post && dip.List("Demands").Any() ||
                !rel.B("IsFullyKnown") || !rel.B("OtherIsAlive") || rel.S("DiplomaticState")!="Peace" ||
                rel.P("IsAtWar").ValueKind!=JsonValueKind.False || rel.I("TurnWhenStateBegun")!=since ||
                c.S("CrisisStatus")!=(post?"None":"OnGoing") || !c.B("DemandSourcesRead") ||
                c.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False ||
                c.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null ||
                post && c.P("HasStalled").ValueKind!=JsonValueKind.False || econ.I("FixedPointScale")!=scale ||
                !Price39(econ,"MoneyStock",out decimal funds) || NativeDecimal(econ.P("MoneyStockRaw"),scale)!=funds)return null;
            if(post)end=funds;else start=funds;
        }
        var terms=w.Before.P("Diplomacy").List("Demands").ToArray();
        if(terms.Length==0 || terms.Select(z=>z.S("IncomingReference")).Distinct().Count()!=terms.Length ||
           ResponseReview(terms,payer,peer,w.T,"AcceptDemands")!=p.S("review"))return null;
        decimal? unit=null;
        foreach(var d in terms){
            if(!d.S("IncomingReference").All(char.IsAsciiHexDigit) || d.I("TurnCreated")<since ||
               d.S("Status")!="Invalid" || d.S("TargetGainType")!="DiplomaticAction" ||
               d.P("TargetTerritoryIndex").D()!=-1 || d.I("GrievanceCount")<1 || !MemoryName(d.S("GrievanceType")) ||
               d.P("MoneyValue").ValueKind!=JsonValueKind.Null || d.P("MoneyValueExact").ValueKind!=JsonValueKind.Null ||
               !Price39(d,"ConversionGain",out var amount) || amount<=0 || amount>=int.MaxValue ||
               amount*scale>=int.MaxValue || decimal.Truncate(amount*scale)!=amount*scale ||
               unit.HasValue && unit.Value!=amount)return null;
            unit=amount;
        }
        if(unit==null || unit.Value*terms.Length!=start-end || (start-end)*scale>=int.MaxValue)return null;
        string support="";
        if(option.P("MyWarSupportGainExact").D() is >0 and <=100 &&
           Price39(option,"MyWarSupportGain",out decimal offer) &&
           a.P("MyWarSupport").D() is decimal shown && shown is >=0 and <=100 && b.P("MyWarSupport").D()==shown)
            support=$" War support was unchanged in these readings (preview +{Number(offer)}).";
        return new(peer,first,since,scale,terms.Length,start-end,start,end,a.At("Conflict.HasStalled").ValueKind==JsonValueKind.True,support);
    }

    private static string ConversionSentence(ActionWitness w,ConversionSettlement f)
    {
        string settled=f.Terms==1?"The reviewed Invalid term cleared.":$"All {f.Terms} reviewed Invalid terms cleared.";
        return $"Diplomatic action `AcceptDemands` with Empire #{f.Peer}. {settled} Native crisis OnGoing → None. "+
            $"Observed F{f.First} -> F{w.Frame} | treasury {Number(f.Start)} -> {Number(f.End)} Money. "+
            $"Conversion quote {Number(f.Quote)} Money. Net decrease matches the quote. Concurrent changes are included."+f.SupportText;
    }


    // Check both public ledgers at the exact paired readings, using only the
    // reviewed conditions to match the claim. No counterparty balances are
    // included in the exported detail.
    private static bool BilateralConversion(ActionWitness w,ConversionSettlement f,
        SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,f.First,w.Frame) || a.Scale!=f.Scale ||
           w.Before.At("Meta.WorldWidth").D()!=a.Width || w.Before.At("Meta.WorldHeight").D()!=a.Height ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || b.Snapshot.I("Process")!=a.Snapshot.I("Process"))return false;
        var terms=w.Before.P("Diplomacy").List("Demands").ToArray();
        decimal? start=null;
        int lastUpdate=-1;
        foreach(var (s,post) in new[]{(a,false),(b,true)}){
            var root=s.Snapshot;
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
                root.S("Game")!=w.Before.At("Meta.GameId").Value() || root.S("Load")!=w.Before.At("Meta.LoadId").Value() ||
                root.I("Frame")!=s.Frame || root.I("Turn")!=w.T || root.I("Tiles")!=(long)s.Width*s.Height ||
                !HasRows(root,"Seats"))return false;
            int update=-1;
            foreach(var owner in new[]{w.Seat,f.Peer}){
                int other=owner==w.Seat?f.Peer:w.Seat;
                if(root.List("Seats").Where(x=>x.I("Seat")==owner).Take(2).ToArray() is not [var holder] ||
                   !holder.B("IsAlive"))return false;
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=owner || !PublishedAt(sim.I("Frame"),s.Frame) ||
                    owner==w.Seat && (Digest(sim.GetRawText())!=s.NativeSha256 || Digest(s.Actual.GetRawText())!=s.NativeSha256) ||
                    new[]{"TermReadback","PersonalReadback","BilateralReadback","EconomicReadback"}.Any(k=>root.I(k)!=1 || sim.I(k)!=1) ||
                    !UniqueKeys(sim.P("Balances")) || !UniqueKeys(sim.P("Partners")) || !UniqueKeys(sim.P("OutgoingDemands")) ||
                    NativeDecimal(sim.At("Balances.Money"),s.Scale) is not decimal funds ||
                    sim.List("Partners").Where(x=>x.I("Peer")==other).Take(2).ToArray() is not [var link] ||
                    link.I("Viewer")!=owner || link.S("State")!="Peace" || link.I("Since")!=f.Since ||
                    link.I("Updated")<=lastUpdate || link.I("Updated")>sim.I("Frame") ||
                    update>=0 && update!=link.I("Updated") || post && link.I("Updated")<=a.Frame ||
                    link.P("Stalled").ValueKind!=(!post && owner==w.Seat && f.Stalled?JsonValueKind.True:JsonValueKind.False) ||
                    !HasRows(sim,"OutgoingDemands"))return false;
                update=link.I("Updated");
                var outgoing=sim.List("OutgoingDemands").Where(r=>r.I("Target")==other).ToArray();
                if(owner==w.Seat){
                    if(funds!=(post?f.End:f.Start) || outgoing.Length!=0)return false;
                    continue;
                }
                if(post){
                    if(start==null || funds-start!=f.Quote || outgoing.Length!=0)return false;
                    continue;
                }
                start=funds;
                if(outgoing.Length!=terms.Length || outgoing.Select(z=>z.I("Slot")).Distinct().Count()!=terms.Length ||
                   terms.Select(d=>(d.I("TurnCreated"),d.S("GrievanceType"),d.I("GrievanceCount"),d.S("TargetGainType"))).Distinct().Count()!=terms.Length)
                    return false;
                // All indices in this native table belong to the sender. The
                // recipient instead has viewer-local aliases. Never compare IDs across them.
                foreach(var d in terms){
                    if(outgoing.Where(row=>row.I("Created")==d.I("TurnCreated") && row.S("Kind")==d.S("GrievanceType") &&
                        row.I("Count")==d.I("GrievanceCount") && row.S("Gain")==d.S("TargetGainType")).Take(2).ToArray()
                            is not [var term] || term.I("Slot")<0 || term.I("Viewer")!=owner ||
                        !term.B("Active") || term.P("StoredValidity").ValueKind!=JsonValueKind.False ||
                        term.P("Valid").ValueKind!=JsonValueKind.False || term.P("Money").ValueKind!=JsonValueKind.Null ||
                        term.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null)return false;
                }
            }
            lastUpdate=update;
        }
        return true;
    }

    static TargetAssessment ConversionPaymentTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(c=>c.Stage=="GameEffect" && c.Key=="ReviewedConversionCleared" && c.Status=="Match" &&
               c.Turn==w.T && c.Seat==w.Seat && c.Frame==w.Frame && c.Round==w.Round)!=1 ||
           ClosedConversion(w) is not {} f || !BilateralConversion(w,f,a,b))return Unread("ConversionNotIndependentlyPaired");
        return new("Match","ReviewedConversionAndOppositeCashDeltas");
    }

    void CheckConversionAction(ActionWitness w,J action,J tool,int position,int count)
    {
        var f=ClosedConversion(w);
        bool applied=f!=null && w.Primary.I("OutcomeKind")==1 &&
            OwnSingleActionBound(w,action,tool,position,count,"diplomacy") && DraftCancellationClock(tool,w.Before,w.After) &&
            w.Primary.S("VerificationMessage")==action.S("VerificationMessage");
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"ReviewedConversionCleared","bound",
            applied?"bound":"",applied?null:"MissingConversionEvidence");
        if(!applied)return;
        string reply=ConversionSentence(w,f!);
        string core="SUCCESS: "+reply;
        bool received=w.ExactReceiver>tool.I("ProviderCallSequence") && w.Delivery==null &&
            w.Primary.S("VerificationMessage")==reply && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body &&
            (w.Body==core || w.Body==core+"\n- **Updated this turn** Money="+Number(f!.End));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ConversionQuoteAndCash","exact",
            received?"exact":"",w.Delivery??(w.ExactReceiver<=0?"MissingExactReceiver":null));
    }

    // Reconcile old pending tickets without changing their original disposition
    // or treating the missing acknowledgement as newly delivered feedback.
    void PendingConversion(J tool,J row,J primary,string body,string? delivery,bool exactReceiver,int receiver,J before,J after)
    {
        if(row.At("Parameters.action").Value()!="AcceptDemands" || row.S("OrderType")!="OrderDiplomaticAction" ||
           !SuccessfulOrder(primary) || !SuccessfulOrder(row) || primary.I("OutcomeKind")!=2 ||
           tool.P("Succeeded").ValueKind!=JsonValueKind.False || tool.I("OrderRows")!=1 ||
           tool.I("VerifiedActions")!=0 || !tool.B("PendingVerification") ||
           tool.S("ErrorCode")!="PendingOrUnverified" || row.S("Outcome")!="PendingOrUnverified" ||
           row.S("ActionId")!=primary.S("ActionId") || row.S("ActionId")!=tool.S("ToolCallId") ||
           row.S("VerificationMessage")!=primary.S("VerificationMessage") ||
           !AttemptIds(row,tool,row.I("SubPhaseIndex"),0,1))return;
        int t=row.I("Turn"),e=row.I("EmpireIndex"),r=row.I("Round");
        string id=row.S("ActionId");
        var all=views.Where(x=>x.S("ActionId")==id).OrderBy(x=>x.I("Seq")).ToArray();
        if(all is not [var pre,var post] || all.Any(x=>x.I("Turn")!=t || x.I("Seat")!=e ||
            x.S("ToolName")!="diplomacy" || x.S("ActionType")!="diplomatic_action" || x.S("Sha256").Length!=64 || !x.S("Sha256").All(char.IsAsciiHexDigit)) ||
           pre.I("Seq")<=0 || post.I("Seq")<=pre.I("Seq") || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_verify" ||
           views.Any(x=>x.I("Seat")==e && x.I("Seq")>pre.I("Seq") && x.I("Seq")<post.I("Seq")))return;
        if(!DraftCancellationClock(tool,before,after))return;
        var w=new ActionWitness(t,e,row.I("SubPhaseIndex"),r,post.I("SandboxFrame"),row.S("ActionType"),row.S("OrderType"),
            row.P("Parameters"),Parse(tool.S("ArgumentsJson")),before,after,body,delivery){Primary=primary};
        if(!IncomingConversionCase(w))return;
        var fact=ClosedConversion(w);
        bool both=fact!=null && directByView.TryGetValue(pre.S("Sha256"),out var first) &&
            directByView.TryGetValue(post.S("Sha256"),out var last) && BilateralConversion(w,fact,first,last);
        string pending=primary.S("VerificationMessage");
        bool returned=exactReceiver && receiver>tool.I("ProviderCallSequence") && delivery==null &&
            VerifiedBody(tool.P("Delivery"),body)==body && pending.StartsWith("PENDING [Unverified]",StringComparison.Ordinal) &&
            body.Split(pending,StringSplitOptions.None).Length==2;
        conversionReadings.Add(new{Turn=t,Seat=e,Round=r,Sequence=tool.I("ProviderCallSequence"),
            InputFrame=pre.I("SandboxFrame"),ReturnedFrame=w.Frame,OriginalOutcome="PendingOrUnverified",
            PlayerConversionMatch=fact!=null,OppositeBalanceChangesAndTermClosure=both,
            PendingNoticeInVerifiedBody=returned,Quote=fact?.Quote,Before=fact?.Start,After=fact?.End});
    }
}
