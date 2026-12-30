using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The writer stamps pre_action before returning to SimulationOrderToolHandler.
    // Dispatch follows that return. This is NOT the instant of dispatch or a second AsOf cutoff.
    sealed record CashWindow(int Turn,int Seat,int Round,int Sequence,int PreSeq,int PostSeq,int InputFrame,int ReturnedFrame,
        string State="UnboundAction",string Clock="Unverified",int? InputObservation=null,int? ReturnedObservation=null,
        decimal? BeginAfterCaptureMs=null,decimal? EndAfterCaptureMs=null,decimal? EndBeforeIndexMs=null,
        int? SelectedPostRevision=null,int? PostSamples=null,string InputCash="Unchecked",string InputQueue="Unchecked",
        string PostCash="Unchecked",string PostQueue="Unchecked");
    readonly List<CashWindow> cashWindows=[];
    object CashWindowReport()=>new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,Original="NoScopedSimulationPair",
        Candidates=cashWindows.Count,
        Scope="Only OffClockBalancesAndQueueAgree corroborates balances and queue identities. One late input before its index timestamp. All retained post samples precede the result view. No as-of input, receipt, independent asset or causal credit.",
        Rows=cashWindows};

    CashWindow BeforeDispatchBuyout(ActionWitness w,J row,J tool,J pre,J post,Check[] facts)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int sequence=tool.I("ProviderCallSequence"),from=pre.I("SandboxFrame");
        var report=new CashWindow(w.T,w.Seat,w.Round,sequence,pre.I("Seq"),post.I("Seq"),from,w.Frame);
        string id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId"),city=w.Parameters.S("settlementGuid");
        string p=pre.S("Sha256"),q=post.S("Sha256");
        bool Matched(string stage,string key,int frame)=>facts.Where(x=>x.Stage==stage && x.Key==key).ToArray() is [var only] &&
            only.Turn==w.T && only.Seat==w.Seat && only.Round==w.Round && only.Frame==frame && only.Status=="Match";
        if(w.Args.ValueKind!=JsonValueKind.Object || !UniqueKeys(w.Args) || w.Phase!=1 || row.S("PhaseKind")!="Interactive" ||
            tool.I("OrderRows")!=1 || w.Kind!="buyout_construction" || w.Order!="OrderBuyoutConstructionAt" ||
            sequence<1 || !transitProviders.Contains(sequence) || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
            (tool.P("ErrorCode").Known() && tool.P("ErrorCode").ValueKind!=JsonValueKind.String) || tool.S("ErrorCode")!="" ||
            !Matched("ExecutionPair",w.Kind,w.Frame) || !Matched("ActionFrames",w.Kind,w.Frame) ||
            !Matched("OrderReceipt",w.Kind,-1) || !Matched("OrderReceipt",w.Kind+".Execution",w.Frame) ||
            !OwnSingleActionBound(w,row,tool,0,1,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
            string.IsNullOrWhiteSpace(id) || row.S("ActionId")!=id || !QueueReceiptKey(receipt) ||
            !SuccessfulOrder(row) || !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
            !UniqueKeys(w.Primary) || !SameData(row.P("ObservedBuyout"),w.Primary.P("ObservedBuyout")) ||
            tools.Where(x=>x.S("ReceiptId").Same(receipt)).Take(2).ToArray() is not [var onlyTool] || !onlyTool.Equals(tool) ||
            orders.Where(x=>x.S("ReceiptId").Same(receipt)).Take(2).ToArray() is not [var onlyRow] || !onlyRow.Equals(row) ||
            orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("ActionId")==id)!=1 ||
            calls.Where(x=>x.I("CallSequence")==sequence).Take(2).ToArray() is not [var source] ||
            !Valid(source) || source.I("Turn")!=w.T || source.I("EmpireIndex")!=w.Seat || source.I("Round")!=w.Round ||
            source.I("SubPhaseIndex")!=1 || source.S("PhaseKind")!="Interactive" ||
            !OneToOne(tools.Where(x=>x.I("ProviderCallSequence")==sequence).ToArray(),
                source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()))return report;

        report=report with{State="UnboundViews"};
        bool Indexed(J index,J v,string stage,RetiredStamp clock){
            string hash=index.S("Sha256");
            return FaithIndex(index,w,v,stage) && !index.P("BatchId").Known() && hash.Same(Digest(v.GetRawText())) &&
                index.I("Bytes")==Encoding.UTF8.GetByteCount(v.GetRawText()) &&
                EchoedProjectClock(index,clock.Observation,clock.Time);
        }
        if(CivicPanelClock(a,"") is not {} input || CivicPanelClock(b,"") is not {} outputClock ||
            !UniqueKeys(pre) || !UniqueKeys(post) || !UniqueKeys(w.Before) || !UniqueKeys(w.After) ||
            !ProjectionViews(w.Before,w.After,w.T,w.Seat,input,outputClock) || input.Observation>int.MaxValue ||
            outputClock.Observation>int.MaxValue || a.S("GameId")!=game || a.S("LoadId")!=load ||
            a.S("BridgeVersion")!="0.6.20" || b.S("BridgeVersion")!=a.S("BridgeVersion") ||
            !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")) ||
            a.I("NumberOfMajorEmpires")!=4 || b.I("NumberOfMajorEmpires")!=4 ||
            a.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !a.P("EmpireGuid").TryGetUInt64(out ulong guid) || guid==0 ||
            b.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !b.P("EmpireGuid").TryGetUInt64(out ulong later) || later!=guid ||
            !FaithSeatWindow(views,pre,post,w.T,w.Seat,4) || p.Same(q) ||
            !Indexed(pre,w.Before,"pre_action",input) || !Indexed(post,w.After,"post_settle",outputClock) ||
            views.Count(x=>x.I("Turn")==w.T && x.I("Seat")==w.Seat && x.S("ActionId")==id)!=2)return report;

        report=report with{State="UnboundIndexClock",InputObservation=(int)input.Observation,ReturnedObservation=(int)outputClock.Observation};
        if(Stamp(pre,"TimestampUtc") is not {} written || Stamp(post,"TimestampUtc") is not {} stored ||
            Stamp(tool,"TimestampUtc") is not {} done || Stamp(source,"TimestampUtc") is not {} called ||
            Stamp(row,"TimestampUtc") is not {} logged || stored>=logged || logged>=done ||
            called>=written || input.Time>=written || written>=outputClock.Time || outputClock.Time>=stored)return report;
        var last=written;
        foreach(var x in views.Where(x=>x.I("Seq")>pre.I("Seq") && x.I("Seq")<post.I("Seq"))){
            if(Stamp(x,"TimestampUtc") is not {} time || time<=last || time>=stored ||
                string.IsNullOrWhiteSpace(x.S("ActionId")) || x.S("ActionId")==id ||
                x.S("Sha256").Length!=64 || !x.S("Sha256").All(char.IsAsciiHexDigit) ||
                x.S("Sha256").Same(p) || x.S("Sha256").Same(q))return report;
            last=time;
        }

        report=report with{State="MissingLateInput"};
        if(directByView.ContainsKey(p) || !laterByView.TryGetValue(p,out var delayed) ||
            WindowClock(w.Before,delayed.Observation,true) is not {} timing ||
            timing.Observation!=input.Observation || timing.Frame!=input.Frame || delayed.Captured!=input.Time ||
            delayed.Began!=Stamp(delayed.Observation.Snapshot,"BeganUtc") ||
            delayed.Sampled!=Stamp(delayed.Observation.Snapshot,"Utc"))return report;
        var early=delayed.Observation;var snap=early.Snapshot;
        bool Scoped(J sample)=>QueueReceiptKey(referenceToken??"") && sample.S("Token")==referenceToken && sample.I("Process")>0 &&
            sample.I("Process")==snap.I("Process") && sample.I("Version")==1 && sample.I("DetailSchema")==3 &&
            sample.I("One")==1000 && sample.I("Tiles")==snap.I("Tiles") && sample.S("Game")==game &&
            sample.S("Load")==load && sample.I("Turn")==w.T && PriorityVersion(sample)==1 && UniqueKeys(sample) &&
            sample.List("Seats").Select(x=>x.I("Seat")).Order().SequenceEqual([0,1,2,3]);
        if(!Scoped(snap) || early.Scale!=1000 || early.Viewer!=w.Seat || early.Turn!=w.T || delayed.Began>=delayed.Sampled)return report;
        report=report with{BeginAfterCaptureMs=timing.BeginMinusCaptureMs,EndAfterCaptureMs=timing.EndMinusCaptureMs,
            EndBeforeIndexMs=(written-delayed.Sampled).Ticks/10000m};
        if(delayed.Sampled>=written)return report with{State="InputNotBeforeIndex"};
        report=report with{State="UnboundPostWindow"};
        if(!directByView.TryGetValue(q,out var after) || laterByView.ContainsKey(q) ||
            !WitnessPair(early,after,w.T,w.Seat,from,w.Frame) || WindowClock(w.After,after,false) is not {} stop ||
            stop.Observation!=outputClock.Observation || stop.Revision!=stop.Samples-1 ||
            !revisions.TryGetValue((w.T,w.Frame),out var group) || group.Count!=stop.Samples)return report;
        // All retained result samples are required. No choosing by value or borrowing a sibling view.
        var series=new List<SimulationWitness>();last=written;
        foreach(var sample in group){
            if(!Scoped(sample) || sample.I("Frame")!=w.Frame || sample.I("Revision")!=series.Count ||
                Stamp(sample,"BeganUtc") is not {} begin || Stamp(sample,"Utc") is not {} end ||
                begin<=last || end<=begin || end>=outputClock.Time ||
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var seat] || !seat.B("IsAlive"))return report;
            var sim=seat.P("Simulation");
            if(sim.I("Seat")!=w.Seat || !PublishedAt(sim.I("Frame"),w.Frame))return report;
            series.Add(after with{Actual=sim,NativeSha256=Digest(sim.GetRawText()),Snapshot=sample});
            last=end;
        }
        if(series.Count==0 || !after.Snapshot.Equals(series[^1].Snapshot) || after.NativeSha256!=series[^1].NativeSha256)return report;

        report=report with{State="UnboundPurchase",SelectedPostRevision=stop.Revision,PostSamples=series.Count};
        var tag=w.Primary.P("ObservedBuyout");
        if(!Matched("GameEffect",w.Kind+".SelectedPaymentAndQueue",w.Frame) || !Matched("GameEffect",w.Kind+".Asset",w.Frame) ||
            w.Args.EnumerateObject().Count()!=3 || w.Args.I("index")!=0 ||
            (w.Args.S("cityId")!=city && (w.Args.P("cityId").ValueKind!=JsonValueKind.Number || !w.Args.P("cityId").TryGetUInt64(out _))) ||
            tool.S("TargetKey")!=city+":queue" || tag.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
            !tag.P("ConstructionId").TryGetUInt64(out _) || tag.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
            !tag.P("SettlementGuid").TryGetUInt64(out _) ||
            CashEvidence(w,w.Primary) is not {Queued:true,Tile:>=0,Paid:>0} price ||
            !price.Item.StartsWith("Extension_",StringComparison.Ordinal) || !VisiblePurchase(price,w.After,w.Before) ||
            !ChainTown(w.Before,city,early.Width,early.Height,w.Seat,out int firstTile) ||
            !ChainTown(w.After,city,after.Width,after.Height,w.Seat,out int finalTile) || firstTile!=finalTile ||
            price.Before-price.After!=price.Paid || !Price39(w.Before.P("Economy"),"MoneyStock",out var cashA) ||
            !Price39(w.After.P("Economy"),"MoneyStock",out var cashB) || cashA!=price.Before || cashB!=price.After)return report;
        var head=price.First.List("ConstructionQueue").First();
        if(head.S("Category")!="ExtensionDistrict" || head.P("BuyoutMoneyExact").D()!=price.Paid ||
            price.First.List("ConstructionQueue").Skip(1).Any(x=>x.I("TargetTileIndex")==price.Tile) ||
            price.First.List("ConstructionQueue").Skip(1).Zip(price.Last.List("ConstructionQueue"))
                .Any(z=>z.First.S("Category")!=z.Second.S("Category")))return report;

        (string Funds,string Queue) Compare(J view,SimulationWitness s,decimal cash){
            if(s.Snapshot.I("EconomicReadback")!=1 || s.Actual.I("EconomicReadback")!=1)return ("Missing","Missing");
            var balance=NativeDecimal(s.Actual.At("Balances.Money"),s.Scale);
            var site=Identified(s.Actual,"Settlements",city);
            var identity=CityListingAt(view,city,s);
            int updated=site.P("Construction").I("Updated");
            return (balance==null?"Missing":balance==cash?"Same":"Different",
                updated<0 || updated>s.Actual.I("Frame")?"Missing":
                identity=="SameOrderedIdentities"?"Same":identity=="DifferentListing"?"Different":"Missing");
        }
        string Merge(IEnumerable<string> states)=>states.Contains("Different")?"Different":states.All(x=>x=="Same")?"Same":"Missing";
        var left=Compare(w.Before,early,cashA);var all=series.Select(s=>Compare(w.After,s,cashB)).ToArray();
        string funds=Merge(all.Select(x=>x.Funds)),listing=Merge(all.Select(x=>x.Queue));
        string status=Merge([left.Funds,left.Queue,funds,listing]) switch{
            "Same"=>"OffClockBalancesAndQueueAgree","Different"=>"DifferentReading",_=>"IncompleteReading"};
        return report with{Clock="AfterCaptureBeforeDispatch",State=status,InputCash=left.Funds,InputQueue=left.Queue,PostCash=funds,PostQueue=listing};
    }
}
