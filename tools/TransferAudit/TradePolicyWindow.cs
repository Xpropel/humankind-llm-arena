using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostics only. Never synthesize an ActionWitness spanning two orders.
    // Carry at most the prior public input view and typed import measurements.
    sealed record TradeEdge(int Call,int Next,int Slot,int Ledger,int Index,string Pre,string Post);
    sealed record PolicyLead(TradeEdge Key,J Start,string EndDigest,SingleImport Deal);
    PolicyLead? precedingImport;
    readonly List<object> tradePolicyWindows=[];
    readonly HashSet<(int Call,int PolicySlot)> windowSeen=[];

    TradeEdge? WindowEdge(ActionWitness w,J row,J tool,J pre,J post,Check[] evidence,TargetAssessment result,int receiver)
    {
        bool trade=w.Kind=="trade_resource";string name=trade?"trade_buy":"city_admin";
        int seq=tool.I("ProviderCallSequence"),first=pre.I("Seq");
        if(!trade && w.Kind!="set_assignment_policy" || w.Phase!=1 || w.Delivery!=null ||
            result is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",Pre:{Length:64},Post:{Length:64}} ||
            !result.Pre.All(char.IsAsciiHexDigit) || !result.Post.All(char.IsAsciiHexDigit) ||
            pre.S("Sha256")!=result.Pre || post.S("Sha256")!=result.Post || result.Pre.Same(result.Post) ||
            !SuccessfulOrder(row) || !SuccessfulOrder(w.Primary) || w.Primary.S("OrderType")!=w.Order ||
            w.Primary.S("ActionType")!=w.Kind || tool.S("ToolCallId")!=row.S("ActionId") ||
            !OwnSingleActionBound(w,row,tool,0,1,name) || AttemptReturn(tool.P("Delivery"),w.Body,w.Delivery)!="ExactToolBody" ||
            !DraftCancellationClock(tool,w.Before,w.After) || first<1 || post.I("Seq")!=first+1L ||
            !Index(pre,"pre_action",w.Before) || !Index(post,"post_settle",w.After) ||
            w.Before.P("Meta").I("SandboxFrame")>=w.Frame || w.After.P("Meta").I("SandboxFrame")!=w.Frame ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(w.After.P("Meta"),"CapturedAtUtc")))return null;
        bool Index(J key,string stage,J view)=>key.S("Stage")==stage && key.S("ToolName")==name &&
            key.S("ActionId")==row.S("ActionId") && key.S("ActionType")==w.Kind && key.I("Seat")==w.Seat &&
            key.I("Turn")==w.T && key.I("SandboxFrame")==view.P("Meta").I("SandboxFrame") &&
            views.Where(x=>x.I("Seq")==key.I("Seq")).Take(2).ToArray() is [var unique] && unique.Equals(key);
        bool Facts(string stage,string[] keys){
            var rows=evidence.Where(x=>x.Stage==stage).ToArray();
            return rows.All(x=>x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame) &&
                rows.Select(x=>x.Key).Order().SequenceEqual(keys.Order());
        }
        if(!Facts("ExecutionPair",[w.Kind]) || !Facts("ActionFrames",[w.Kind]) ||
            !Facts("GameEffect",trade?["LicenseRouteLedgerAndFunds"]:["set_assignment_policy.ActiveWeights",
                "set_assignment_policy.Selection","set_assignment_policy.Order"]) ||
            !Facts("FeedbackFacts",trade?["BuyerPartnerAndAmounts"]:["set_assignment_policy.PriorityCue",
                "set_assignment_policy.City","set_assignment_policy.Order","set_assignment_policy.PriorOrder"]))return null;
        var batch=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var session=calls.Where(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
            x.I("SubPhaseIndex")==w.Phase && x.I("CallSequence")>=seq).OrderBy(x=>x.I("CallSequence")).Take(2).ToArray();
        if(session is not [var src,var next] || seq<1 || src.I("CallSequence")!=seq || receiver<=seq ||
            next.I("CallSequence")!=receiver || src.I("Round")!=w.Round || next.I("Round")!=w.Round+1L ||
            session.Any(x=>!Valid(x) || x.S("PhaseKind")!="Interactive" || x.I("SubPhase")!=1 ||
                x.I("CallIndexWithinTurn")!=x.I("Round") || x.P("CodexUnclosed").ValueKind!=JsonValueKind.Undefined) ||
            src.S("ServedModel")!=next.S("ServedModel"))return null;
        var digests=src.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray();
        int slot=Array.IndexOf(batch,tool);
        var ledger=orders.Where(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat).ToArray();
        int position=Array.IndexOf(ledger,row);
        if(slot<0 || position<0 || !OneToOne(batch,digests) ||
            !batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).SequenceEqual(digests,StringComparer.OrdinalIgnoreCase) ||
            batch.Count(x=>x.S("ReceiptId")==tool.S("ReceiptId"))!=1 ||
            ledger.Count(x=>x.S("ActionId")==row.S("ActionId") || x.S("ReceiptId")==row.S("ReceiptId"))!=1)return null;
        return new(seq,receiver,slot,position,first,result.Pre,result.Post);
    }

    sealed record WindowStamp(int Frame,int Observation,int Inner,int Revision,int Samples,string Basis,
        decimal BeginMinusCaptureMs,decimal EndMinusCaptureMs);
    WindowStamp? WindowClock(J view,SimulationWitness z,bool delayed)
    {
        var m=view.P("Meta");var q=z.Snapshot;
        if(!revisions.TryGetValue((z.Turn,z.Frame),out var list) || Stamp(m,"CapturedAtUtc") is not {} captured ||
            Stamp(q,"BeganUtc") is not {} began || Stamp(q,"Utc") is not {} end || began>end ||
            !UniqueKeys(q) || q.I("DetailSchema")!=3 || q.I("Turn")!=z.Turn || q.I("Frame")!=z.Frame ||
            q.I("One")!=z.Scale || q.I("Tiles")!=(long)z.Width*z.Height || q.S("Game")!=game || q.S("Load")!=load ||
            m.S("GameId")!=game || m.S("LoadId")!=load || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
            m.I("Turn")!=z.Turn || m.I("EmpireIndex")!=z.Viewer || m.I("SeatObservationSequence")<=0 ||
            m.I("SandboxFrame")!=z.Frame || m.I("WorldWidth")!=z.Width || m.I("WorldHeight")!=z.Height ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            view.P("Economy").I("FixedPointScale")!=z.Scale || !PublishedAt(z.Actual.I("Frame"),z.Frame) ||
            z.Actual.I("Seat")!=z.Viewer || q.List("Seats").Where(x=>x.I("Seat")==z.Viewer).ToArray() is not [var seat] ||
            !seat.B("IsAlive") || !seat.P("Simulation").Known() || !UniqueKeys(z.Actual) ||
            !z.NativeSha256.Same(Digest(z.Actual.GetRawText())) || !z.NativeSha256.Same(Digest(seat.P("Simulation").GetRawText())))return null;
        int index=RevisionFor(list,captured);string basis=ClockBasis(list,captured,index);
        int selected=delayed?0:index;
        if(delayed?(list.Count!=1 || basis!="AfterCapture" || began<=captured || end-captured>TimeSpan.FromMilliseconds(100))
                  :(basis!="AsOf" || end>captured))return null;
        if(selected<0 || selected>=list.Count || selected!=q.I("Revision") || !q.Equals(list[selected]))return null;
        return new(z.Frame,m.I("SeatObservationSequence"),z.Actual.I("Frame"),selected,list.Count,basis,
            (began-captured).Ticks/10000m,(end-captured).Ticks/10000m);
    }

    sealed record WindowValues(decimal Licensed,decimal Delivered,decimal Own,decimal Money,decimal MoneyNet,
        bool OfferAgrees,bool? OwnAgrees,int? VisibleForeign,bool MoneyAgrees,bool RateAgrees,bool ExpertWeightsAgree)
    {
        public bool CompleteAgreement=>OfferAgrees && OwnAgrees==true && MoneyAgrees && RateAgrees && ExpertWeightsAgree;
    }
    sealed record WindowData(WindowValues Facts,AllocationState NativePolicy,AllocationState PlayerPolicy,
        int Tile,string BuyerDigest);

    static WindowData? WindowPoint(J view,SimulationWitness z,SingleImport r,string city)
    {
        var n=z.Actual;var e=view.P("Economy");var partner=Peer(view,z.Viewer,r.Seller);
        var trade=partner.P("ExternalTrade");var ea=partner.P("ViewerAccess");
        if(n.I("BuyerReadback")!=1 || n.I("CommandReadback")!=1 || n.I("AssignmentReadback")!=1 ||
            !partner.B("IsFullyKnown") || !partner.B("OtherIsAlive") || ea.I("ViewerEmpireIndex")!=z.Viewer ||
            ea.I("PartnerEmpireIndex")!=r.Seller || !trade.B("LuxuryCatalogVisible") || !trade.B("IsLuxuryTradeAllowed") ||
            trade.List("Offers").Where(x=>x.S("ResourceType").Same(r.Type) || x.S("ResourceName").Same(r.Name))
                .Take(2).ToArray() is not [var offer] || offer.S("ResourceType")!=r.Type || offer.S("ResourceName")!=r.Name ||
            offer.P("IsStrategic").ValueKind!=JsonValueKind.False || offer.P("IsSharedExchange").ValueKind!=JsonValueKind.False ||
            n.List("BuyerLedger").Where(x=>x.I("Seller")==r.Seller).Take(2).ToArray() is not [var ledger] ||
            ledger.I("Buyer")!=z.Viewer || ledger.List("Items").Where(x=>x.S("Code").Same(r.Type) || x.S("Name").Same(r.Name))
                .Take(2).ToArray() is not [var item] || item.S("Code")!=r.Type || item.S("Name")!=r.Name ||
            NativeDecimal(item.P("Licensed"),z.Scale) is not decimal licensed || licensed<0 ||
            NativeDecimal(item.P("Delivered"),z.Scale) is not decimal delivered || delivered<0 ||
            NativeDecimal(item.P("Own"),z.Scale) is not decimal own || own<0 ||
            NativeDecimal(n.At("Balances.Money"),z.Scale) is not decimal cash ||
            NativeDecimal(n.At("Balances.EconomyRate"),z.Scale) is not decimal rate ||
            BuyerCount(item,offer,z.Scale,false) is not bool licenseOk || BuyerCount(item,offer,z.Scale,true) is not bool deliveryOk ||
            e.P("MoneyStockExact").D() is not decimal visibleCash || e.P("MoneyNetExact").D() is not decimal visibleRate)return null;
        var rights=e.List("Resources").Where(x=>x.S("MapResourceName").Same(r.Type) || x.S("Name").Same(r.Name)).Take(2).ToArray();
        bool? ownOk=null;int? foreign=null;
        if(rights.Length!=0){
            if(rights is not [var res] || res.S("MapResourceName")!=r.Type || res.S("Name")!=r.Name ||
                !res.B("IsDiscovered") || res.P("IsStrategic").ValueKind!=JsonValueKind.False ||
                res.P("TotalAccessCountExact").D() is not decimal total || total<0)return null;
            int count=res.P("Receipt").I("Foreign");if(count<0)return null;
            foreign=count;ownOk=total==own;
        }
        var raw=Identified(n,"Settlements",city);
        if(raw.P("Id").ValueKind!=JsonValueKind.Number || !raw.P("Id").TryGetUInt64(out var key) || key==0 ||
            view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==city)
            .Take(2).ToArray() is not [var town] || town.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
            !town.P("SettlementGuid").TryGetUInt64(out var shownId) || shownId!=key ||
            town.P("OwnerEmpireIndex").Known() && town.I("OwnerEmpireIndex")!=z.Viewer ||
            !ExactSite(raw,town,z.Width,z.Height) || AssignmentAt(raw,true) is not {Expert:true} active ||
            AssignmentAt(town,false) is not {Expert:true} shown)return null;
        return new(new(licensed,delivered,own,cash,rate,licenseOk&&deliveryOk,ownOk,foreign,cash==visibleCash,rate==visibleRate,
            active.SameAs(shown)),active,shown,town.I("TileIndex"),Digest(ledger.GetRawText()));
    }

    void ObserveTradePolicyWindow(ActionWitness w,J row,J tool,J pre,J post,Check[] checksForOrder,
        TargetAssessment result,int receiver)
    {
        var prior=precedingImport;precedingImport=null;
        if(receiver<=0 || w.Kind is not ("trade_resource" or "set_assignment_policy") ||
            WindowEdge(w,row,tool,pre,post,checksForOrder,result,receiver) is not {} edge)return;
        if(w.Kind=="trade_resource"){
            if(FirstImport(w) is {Strategic:false} terms && directByView.ContainsKey(edge.Pre) &&
                !directByView.ContainsKey(edge.Post) && laterByView.ContainsKey(edge.Post))
                precedingImport=new(edge,w.Before,Digest(w.After.GetRawText()),terms);
            return;
        }
        if(prior==null || w.Order!="OrderSetAssignmentPolicyExpert" || prior.Key.Call!=edge.Call || prior.Key.Next!=receiver ||
            prior.Key.Slot+1!=edge.Slot || prior.Key.Ledger+1!=edge.Ledger || prior.Key.Index+2L!=edge.Index ||
            !prior.Key.Post.Same(edge.Pre) || prior.EndDigest!=Digest(w.Before.GetRawText()) ||
            !directByView.TryGetValue(prior.Key.Pre,out var a) || directByView.ContainsKey(edge.Pre) ||
            !laterByView.TryGetValue(edge.Pre,out var delayed) || !directByView.TryGetValue(edge.Post,out var b))return;
        var m=delayed.Observation;var start=prior.Start;var before=start.P("Meta");var shared=w.Before.P("Meta");
        if(!WitnessPair(a,m,w.T,w.Seat,before.I("SandboxFrame"),shared.I("SandboxFrame")) ||
            !WitnessPair(m,b,w.T,w.Seat,m.Frame,w.Frame) ||
            before.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(before.P("EmpireGuid").Value()) ||
            string.IsNullOrWhiteSpace(before.S("BridgeVersion")) || !IsReadyFlag(before,"WorldWrap") ||
            new[]{"BridgeVersion","EmpireGuid","WorldWrap","NumberOfMajorEmpires"}.Any(k=>
                !SameData(before.P(k),shared.P(k)) || !SameData(before.P(k),w.After.P("Meta").P(k))) ||
            WindowClock(start,a,false) is not {} left || WindowClock(w.Before,m,true) is not {} middle ||
            WindowClock(w.After,b,false) is not {} right || left.Observation>=middle.Observation || middle.Observation>=right.Observation ||
            !(Stamp(before,"CapturedAtUtc")<delayed.Captured) || delayed.Captured!=Stamp(shared,"CapturedAtUtc") ||
            delayed.Began!=Stamp(m.Snapshot,"BeganUtc") || delayed.Sampled!=Stamp(m.Snapshot,"Utc") ||
            !(delayed.Sampled<Stamp(b.Snapshot,"BeganUtc")))return;
        string city=w.Parameters.S("settlementGuid");var trade=prior.Deal;
        if(!PositiveId(city) || WindowPoint(start,a,trade,city) is not {} first ||
            WindowPoint(w.After,b,trade,city) is not {} last || first.Tile!=last.Tile ||
            !AssignmentSelected(w,last.PlayerPolicy) || !windowSeen.Add((edge.Call,edge.Slot)))return;

        // Only the first and last samples enter this endpoint comparison.
        bool outer=first.Facts.CompleteAgreement && last.Facts.CompleteAgreement &&
            first.Facts is {Licensed:0,Delivered:0} && last.Facts is {Licensed:1,Delivered:1} &&
            first.Facts.Own+1==last.Facts.Own && first.Facts.VisibleForeign is int imported &&
            last.Facts.VisibleForeign==imported+1L && first.Facts.Money-last.Facts.Money==trade.Quote &&
            !first.NativePolicy.SameAs(last.NativePolicy);
        var late=WindowPoint(w.Before,m,trade,city);
        if(late!=null && late.Tile!=first.Tile)late=null;
        tradePolicyWindows.Add(new{Turn=w.T,w.Seat,w.Round,Sequence=edge.Call,Receiver=receiver,
            TradeSlot=prior.Key.Slot,PolicySlot=edge.Slot,FirstViewIndex=prior.Key.Index,LastViewIndex=post.I("Seq"),
            DiagnosticOnly=true,DirectCredit=false,IndividualAttribution=false,OriginalReason="NoScopedSimulationPair",
            Endpoints=new{BothAsOf=true,ConsistentWithVisibleChanges=outer,
                QuoteAtStart=trade.Quote,ObservedMoneyDelta=last.Facts.Money-first.Facts.Money,
                Start=new{Clock=left,first.Facts},End=new{Clock=right,last.Facts}},
            LateComparison=new{Clock=middle,AsOf=false,Comparable=late!=null,Facts=late?.Facts,
                PolicyAlsoSeenAtStart=late==null?(bool?)null:first.NativePolicy.SameAs(late.NativePolicy),
                SameLedgerAtEnd=late==null?(bool?)null:late.BuyerDigest==last.BuyerDigest,
                SameBalanceAtEnd=late==null?(bool?)null:late.Facts.Money==last.Facts.Money && late.Facts.MoneyNet==last.Facts.MoneyNet}});
    }
}
