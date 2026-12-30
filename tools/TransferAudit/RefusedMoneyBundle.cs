using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the viewer can identify the refuser. A cleared stall alone proves no refusal.
    const string RefusedBundleKey="diplomacy.ReviewedMoneyDemandsRefused";
    sealed record RefusedBundle(int Peer,int First,int Since,ClaimFacts Term,int[] Ids,int Mine,int Theirs,decimal Stock,
        bool OfferAvailable);

    static int RefusalDisplayId(string reference,int viewer,int peer)
    {
        if(!UpperDigest(reference))return -1;
        string label=FormattableString.Invariant($"claim-selector/{viewer}/{peer}/{reference}");
        return (int)(uint.Parse(Digest(label).AsSpan(0,8),NumberStyles.HexNumber,CultureInfo.InvariantCulture)&0x7fffffff);
    }

    static RefusedBundle? ReadRefusedBundle(ActionWitness w)
    {
        if(ReadRefusedMoneyTerms(w,false) is not {} d)return null;
        return new(d.Peer,d.First,d.Since,d.Terms[0],d.Ids,d.Mine,d.Theirs,d.Stock,d.OfferAvailable);
    }

    // Keep the legacy same-turn bundle homogeneous. A history carries every date
    // with its own sorted display ID and cannot supply the optional live quote.
    static RefusedDemandEvidence? ReadRefusedMoneyTerms(ActionWitness w,bool historical)
    {
        var p=w.Parameters;var m=w.Before.P("Meta");var n=w.After.P("Meta");
        int peer=w.Args.I("empireId"),seat=w.Seat,first=m.I("SandboxFrame");
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.Phase!=1 || w.T<1 || w.Round<1 ||
           !WholeObject(w.Args,2) || !WholeObject(p,3) || w.Args.S("action")!="RefuseDemands" ||
           p.S("action")!="RefuseDemands" || p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           !UpperDigest(p.S("review")) || peer is <0 or >3 || seat is <0 or >3 || peer==seat ||
           !UniqueKeys(w.Primary) || !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
           string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) || first<0 || first>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
           m.I("SeatObservationSequence")<1 || n.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
           Stamp(m,"CapturedAtUtc") is not {} t0 || !(Stamp(n,"CapturedAtUtc")>t0))return null;
        J old=Peer(w.Before,seat,peer);
        int since=old.I("TurnWhenStateBegun"),mine=old.I("MyWarSupport"),theirs=old.I("TheirWarSupport");
        if(since<0 || since>w.T || mine is <0 or >100 || theirs is <0 or >100 ||
           PlayerCash(w.Before) is not decimal stock || stock is <0 or >int.MaxValue)return null;
        J[]? saved=null;ClaimFacts? term=null;bool quoted=false;
        var terms=new List<ClaimFacts>();
        foreach(var (v,post) in new[]{(w.Before,false),(w.After,true)}){
            var meta=v.P("Meta");var dx=v.P("Diplomacy");var r=Peer(v,seat,peer);var c=r.P("Conflict");
            if(!UniqueKeys(meta) || !UniqueKeys(dx) || !UniqueKeys(v.P("Economy")) ||
               meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=seat || !meta.B("IsAlive") ||
               meta.P("IsReady").ValueKind!=JsonValueKind.False || meta.P("WorldSeed").Known() ||
               meta.S("BridgeVersion")!="0.6.20" || meta.I("NumberOfMajorEmpires")!=4 ||
               new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(meta.S(k)) || meta.S(k)!=m.S(k)) ||
               meta.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(meta.P("EmpireGuid").Value()) ||
               !SameData(meta.P("EmpireGuid"),m.P("EmpireGuid")) ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               v.P("Economy").I("FixedPointScale")!=1000 || PlayerCash(v)!=stock ||
               !Price39(v.P("Economy"),"MoneyStock",out var funds) || funds!=stock ||
               dx.I("GrievanceViewerEmpireIndex")!=seat || !r.B("IsFullyKnown") || !r.B("OtherIsAlive") ||
               r.P("IsAtWar").ValueKind!=JsonValueKind.False || r.S("DiplomaticState")!="Peace" ||
               c.S("EffectiveState")!="Peace" || r.I("TurnWhenStateBegun")!=since ||
               !r.B("TheirWarSupportKnown") || r.I("MyWarSupport")!=mine || r.I("TheirWarSupport")!=theirs ||
               r.At("ExternalTrade.TradeFailureFlags").Value()!="OnGoingCrisis" ||
               c.P("Treaty").ValueKind!=JsonValueKind.Null || !c.B("DemandSourcesRead") || c.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False ||
               c.S("CrisisStatus")!=(post?"DemandRefused":"OnGoing") ||
               c.P("HasStalled").ValueKind!=(post?JsonValueKind.False:JsonValueKind.True) ||
               (post?c.I("LastRefuserEmpireIndex")!=seat:c.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null))return null;
            bool Button(string key,bool open,string flags,out J action){
                var opts=r.List("AvailableActions").Where(x=>x.S("Action")==key).ToArray();
                action=opts.FirstOrDefault();
                return opts.Length==1 && action.P("IsAvailable").ValueKind==(open?JsonValueKind.True:JsonValueKind.False) &&
                    action.S("FailureFlags")==flags;
            }
            string status=post?"DemandRefused":"None";
            if(!Button("RefuseDemands",!post,status,out var refuse) || !post && !refuse.B("CanAfford") ||
               !Button("AcceptDemands",!post,status,out var offer) ||
               !Button("StallForTime",false,post?"WrongTreatyStatus":"AlreadyStalling",out _))return null;
            // Match the optional quote's additional prior-offer and visibility gates.
            // A missing public roster must never make an unissued quote verifiable.
            if(!post)quoted=offer.B("CanAfford");
            quoted&=meta.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)==1 &&
                meta.I("WorldWidth")==m.I("WorldWidth") && meta.I("WorldHeight")==m.I("WorldHeight") &&
                meta.P("WorldWrap").ValueKind is (JsonValueKind.True or JsonValueKind.False) &&
                meta.P("WorldWrap").ValueKind==m.P("WorldWrap").ValueKind;
            var locked=r.List("AvailableActions").Where(x=>x.S("Action").StartsWith("Propose",StringComparison.Ordinal) &&
                x.S("FailureFlags").Split(['|',',',' '],StringSplitOptions.RemoveEmptyEntries).Contains("OtherHasDemand")).ToArray();
            if(locked.Length==0 || locked.Any(x=>x.P("IsAvailable").ValueKind!=JsonValueKind.False))return null;
            var rows=dx.List("Demands").OrderBy(x=>x.I("Index")).ToArray();
            if(rows.Length is <2 or >16 || rows.Select(x=>x.S("IncomingReference")).Distinct().Count()!=rows.Length ||
               ResponseReview(rows,seat,peer,w.T,"RefuseDemands")!=p.S("review") ||
               saved!=null && (saved.Length!=rows.Length || saved.Zip(rows).Any(x=>!SameData(x.First,x.Second))))return null;
            foreach(var x in rows){
                if(PricedTerm(x,peer,seat,w.T,false) is not {Kind:"UnprovokedAttack",Count:1,Money:>0} f ||
                   x.P("TargetGainParamName").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
                   (historical ? f.Date<since || f.Date>=w.T || term!=null && f.Money!=term.Money :
                       f.Date!=w.T || term!=null && f!=term) || x.P("TargetTerritoryIndex").D()!=-1 ||
                   x.P("ConversionGain").ValueKind!=JsonValueKind.Null || x.P("ConversionGainExact").ValueKind!=JsonValueKind.Null ||
                   x.I("Index")<0 || x.I("Index")!=RefusalDisplayId(x.S("IncomingReference"),seat,peer))return null;
                if(!post)terms.Add(f);
                term=f;
            }
            saved=rows;
        }
        return saved!=null && term!=null?new(peer,first,since,saved.Select(x=>x.I("Index")).ToArray(),
            terms.ToArray(),mine,theirs,stock){OfferAvailable=!historical && quoted}:null;
    }

    static string RefusedBundleMessage(RefusedBundle d)
    {
        string terms=string.Join("; ",d.Ids.Select(i=>$"Demand#D{i}({d.Term.Kind}, Created=T{d.Term.Date}, RawStatus=Valid)"));
        string kept=string.Join(", ",d.Ids.Select(i=>$"Demand#D{i} `Status=Valid`"));
        return $"Diplomatic action `RefuseDemands` with Empire #{d.Peer}. RefuseDemands confirmed for [{terms}]. Retained rows: {kept}."+
            $" Normal proposals remain locked (`OtherHasDemand`). Only Empire #{d.Peer} can use `WithdrawDemands` on its own claim."+
            " Native crisis OnGoing → DemandRefused. Current trade flags OnGoingCrisis."+
            $" | WarSupport(E{d.Peer}): Mine=`{d.Mine} -> {d.Mine}`, Theirs=`{d.Theirs} -> {d.Theirs}`";
    }

    // Separate the conditional, pre-response offer from the two observed balances.
    // The older receipt has no monetary statement. Never infer its delivery.
    static string RefusalQuoteText(RefusedBundle d)
    {
        decimal due=d.Term.Money*d.Ids.Length;
        if(!d.OfferAvailable || d.Term.Money*1000>=int.MaxValue ||
           (d.Stock-due)*1000 is <=int.MinValue or >=int.MaxValue)return "";
        return $" Prior AcceptDemands quote for {d.Ids.Length} terms: {Number(due)} Money."+
            $" Treasury {Number(d.Stock)} → {Number(d.Stock)}. No net debit observed. Individual charges cannot be inferred.";
    }

    static bool RefusedBundleBound(ActionWitness w,J row,J tool,J pre,J post)
    {
        bool Id(J x,string stage,int f)=>x.S("Stage")==stage && x.I("SandboxFrame")==f && x.I("Seat")==w.Seat &&
            x.I("Turn")==w.T && x.S("ActionId")==row.S("ActionId") && x.S("ActionType")==w.Kind && x.S("ToolName")=="diplomacy" &&
            x.S("Sha256").Length==64 && x.S("Sha256").All(char.IsAsciiHexDigit);
        return row.S("PhaseKind")=="Interactive" && OwnSingleActionBound(w,row,tool,0,1,"diplomacy") &&
            row.S("ActionId")==tool.S("ToolCallId") && row.S("VerificationMessage")==w.Primary.S("VerificationMessage") &&
            DraftCancellationClock(tool,w.Before,w.After) && pre.I("Seq")>0 && post.I("Seq")==pre.I("Seq")+1L &&
            Id(pre,"pre_action",w.Before.P("Meta").I("SandboxFrame")) && Id(post,"post_settle",w.Frame) &&
            !pre.S("Sha256").Same(post.S("Sha256"));
    }

    void CheckRefusedMoneyBundle(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(ReadRefusedBundle(w) is not {} d || !RefusedBundleBound(w,row,tool,pre,post)){
            if(CheckRefusedDemandEvidence(w,row,tool,pre,post))return;
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"diplomacy.RefuseDemands","","","Unhandled");return;
        }
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,RefusedBundleKey,"observed","observed");
        string legacy=RefusedBundleMessage(d),extra=RefusalQuoteText(d);
        bool priced=extra.Length!=0 && w.Primary.S("VerificationMessage")==legacy+extra;
        string text=priced?legacy+extra:legacy;var proof=tool.P("Delivery");
        bool exact=BoundOrderScope(w,tool) && w.ExactReceiver>tool.I("ProviderCallSequence") &&
            !new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","TurnAlert"}.Any(k=>proof.P(k).Known()) &&
            w.Primary.S("VerificationMessage")==text && w.Body=="SUCCESS: "+text && VerifiedBody(proof,w.Body)==w.Body;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"diplomacy.RefusalAndRetainedClaims","exact",exact?"exact":"",
            w.Delivery??(w.ExactReceiver<=0?"MissingExactReceiver":null));
        if(exact)CheckValue("RefusalPriceScope",w.T,w.Seat,w.Round,w.Frame,"AcceptanceQuote","","",
            priced?"PriorQuoteAndUnchangedBalance":"LegacyNoAcceptanceQuote");
    }
}
