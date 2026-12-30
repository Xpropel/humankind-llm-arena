using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic only. An endpoint compares ordered construction identities, never
    // money, progress, refund, completion, or the origin of a later observation.
    sealed record CityQueueCut(int Frame,long Observation,string Clock,int Revisions,
        string Root="Unavailable",int? Revision=null,decimal? BeginMs=null,decimal? EndMs=null,
        string SeatWindow="Unavailable",decimal? EnterMs=null,decimal? LeaveMs=null,string Listing="NotCompared");
    sealed record CityQueueGap(int Turn,int Seat,int Round,int Sequence,int ToolSlot,int Ordinal,int Count,
        string Operation,string ReceiptStatus,string Selection,CityQueueCut Input,CityQueueCut Result);
    readonly List<CityQueueGap> cityQueueGaps=[];
    int cityQueueMissingScope;
    object CityQueueCoverage()=>new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
        Original="NoScopedSimulationPair",Candidates=cityQueueMissingScope,Unbound=cityQueueMissingScope-cityQueueGaps.Count,
        Scope="One applied city removal or insertion per row. ReceiptStatus is tool-wide. Slot and ordinal are zero-based. Each clock is relative to that action endpoint. Later listings never replace an as-of sample.",
        Rows=cityQueueGaps};

    static string CityListingAt(J view,string city,SimulationWitness z)
    {
        var sim=z.Actual;
        if(z.Snapshot.I("EconomicReadback")!=1 || sim.I("EconomicReadback")!=1 ||
           !HasRows(sim,"Settlements") || !UniquePositive(sim.List("Settlements").Select(x=>x.P("Id").Value())) ||
           OrderedState(view,z.Turn,z.Viewer,city) is not {} queue ||
           view.List("Settlements").Where(v=>v.P("SettlementGuid").Value()==city).ToArray() is not [var town] ||
           town.P("SettlementGuid").ValueKind!=JsonValueKind.Number)return "Unavailable";
        var native=Identified(sim,"Settlements",city);var c=native.P("Construction");
        if(native.P("Id").ValueKind!=JsonValueKind.Number || native.S("Status")!="City" ||
           !ExactSite(native,town,z.Width,z.Height) || !HasRows(c,"Items"))return "Unavailable";
        var items=c.List("Items").ToArray();
        if(c.I("Count")!=items.Length || !UniquePositive(items.Select(x=>x.P("Id").Value())) ||
           items.Any(x=>x.P("Id").ValueKind!=JsonValueKind.Number || !MemoryName(x.S("Definition")) ||
               !IsReadyFlag(x,"Shared") || !IsReadyFlag(x,"Placed")) ||
           queue.Rows.Any(y=>y.P("ConstructionId").ValueKind!=JsonValueKind.Number || y.S("Category")==""))return "Unavailable";
        bool same=items.Length==queue.Rows.Length && items.Zip(queue.Rows).All(pair=>{
            var x=pair.First;var y=pair.Second;
            return x.P("Id").Value()==y.P("ConstructionId").Value() && x.S("Definition")==y.S("DefinitionName") &&
                x.B("Shared")==(y.S("Category")=="EmpireWideConstructionParticipation") && ExactQueueSite(x,y,z.Width,z.Height);
        });
        return same?"SameOrderedIdentities":"DifferentListing";
    }

    CityQueueCut CityQueueEndpoint(J view,string sha,string city,int turn,int seat,RetiredStamp at,
        DateTimeOffset? allowLateUntil)
    {
        var key=(turn,at.Frame);
        var empty=new CityQueueCut(at.Frame,at.Observation,"NoReference",0);
        if(referenceToken==null)return empty;
        if(!revisions.TryGetValue(key,out var group) || group.Count==0)
            return empty with{Clock=samples.ContainsKey(key)?"NoRevisionClock":"NoNativeFrame"};
        int index=RevisionFor(group,at.Time);
        string basis=ClockBasis(group,at.Time,index);
        var cut=empty with{Clock=basis,Revisions=group.Count};
        if(index<0 && basis!="AfterCapture"){
            var edge=group.Count==1 && Stamp(group[0],"Utc") is {} sampled
                ?SingleSamplingWindow(group,turn,seat,at.Frame,at.Time,sampled,1)
                :ClockBoundary(group,turn,seat,at.Frame,at.Time,1);
            return cut with{Root=edge.Root,Revision=edge.Revision,BeginMs=edge.BeginMs,EndMs=edge.EndMs,
                SeatWindow=edge.SeatWindow,EnterMs=edge.EnterMs,LeaveMs=edge.LeaveMs};
        }
        bool late=basis=="AfterCapture";
        int chosen=late?0:index;
        var sample=group[chosen];
        if(Stamp(sample,"BeganUtc") is not {} begin || Stamp(sample,"Utc") is not {} end)return cut;
        cut=cut with{Root=late?"BeforeFirstBatch":"Completed",Revision=chosen,
            BeginMs=(begin-at.Time).Ticks/10000m,EndMs=(end-at.Time).Ticks/10000m};
        // Never read a late input, cross a child boundary or search for a matching revision.
        if(late && (allowLateUntil is not {} limit || end>limit))return cut;
        var native=late?laterByView.GetValueOrDefault(sha)?.Observation:directByView.GetValueOrDefault(sha);
        if(native==null)return cut with{Listing=late?"NotCompared":"NoScopedSimulation"};
        if(native.Turn!=turn || native.Viewer!=seat || native.Frame!=at.Frame ||
           sample.S("Token")!=referenceToken || sample.I("Version")!=1 || sample.I("Process")<=0 ||
           WindowClock(view,native,late) is not {} stamp || stamp.Revision!=chosen || stamp.Basis!=basis ||
           stamp.Observation!=at.Observation || !sample.Equals(native.Snapshot))return cut;
        string shape=CityListingAt(view,city,native);
        return cut with{Listing=late?"Later"+shape:shape};
    }

    CityQueueGap? CityQueueWindow(ActionWitness w,J pre,J post,J order,J tool,Check[] checksForOrder)
    {
        string id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId"),city=w.Parameters.S("settlementGuid");
        int n=tool.I("OrderRows"),i=pre.I("ItemIndex")-1,call=tool.I("ProviderCallSequence");
        bool remove=w.Kind=="remove_construction";
        var d=tool.P("Delivery");var o=tool.P("Observation");
        var before=w.Before.P("Meta");var after=w.After.P("Meta");
        var batch=tools.Where(x=>x.I("ProviderCallSequence")==call).ToArray();
        int slot=Array.IndexOf(batch,tool);
        var own=orders.Where(x=>x.S("ReceiptId").Same(receipt)).ToArray();
        if(w.Args.ValueKind!=JsonValueKind.Object || !UniqueKeys(w.Args) || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           slot<0 || batch.Count(x=>x.S("ToolCallId")==id)!=1 || n is <1 or >8 || i<0 || i>=n || w.Phase!=1 || tool.S("ToolName")!="city_queue" ||
           !QueueReceiptKey(receipt) || tools.Count(x=>x.S("ReceiptId").Same(receipt))!=1 ||
           own.Length!=n || !own[i].Equals(order) || own.Where((x,j)=>!AttemptIds(x,tool,w.Phase,j,n) ||
               x.S("ActionId")!=id+"_"+j || x.S("ActionType")!=w.Kind || x.S("OrderType")!=w.Order ||
               x.At("Parameters.settlementGuid").Value()!=city || x.S("Outcome")!="Applied" || !SuccessfulOrder(x)).Any() ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           !tool.B("Succeeded") || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.I("VerifiedActions")!=n ||
           !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           order.S("ActionId")!=id+"_"+i || w.Primary.S("ActionId")!=order.S("ActionId") ||
           order.S("ActionType")!=w.Kind || order.S("OrderType")!=w.Order ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           !OrderedPairs(order.P("Parameters"),w.Parameters) || !PositiveId(city) || city!=w.Args.P("cityId").Value() ||
           (remove? n!=1 || w.Order!="OrderRemoveConstructionAt" || w.Args.S("op")!="remove" :
              w.Kind!="enqueue_construction" || w.Order!="OrderEnqueueConstructible" ||
              w.Args.S("op") is not ("add" or "top") || w.Args.S("op")=="top" && n!=1) ||
           o.I("Turn")!=w.T || o.I("EmpireIndex")!=w.Seat || o.S("GameId")!=game || o.S("LoadId")!=load ||
           !o.List("ActionIds").Select(x=>x.ValueKind==JsonValueKind.String?x.Value():"")
                .SequenceEqual(Enumerable.Range(0,n).Select(j=>id+"_"+j)) ||
           d.I("Schema")!=1 || d.I("InputFrame")!=o.I("InputFrame") || d.I("ReturnedFrame")!=o.I("ReturnedFrame") ||
           CivicPanelClock(before,"") is not {} a || CivicPanelClock(after,"") is not {} b || b.Frame!=w.Frame ||
           !ProjectionViews(w.Before,w.After,w.T,w.Seat,a,b) || before.S("GameId")!=game || before.S("LoadId")!=load ||
           !IsReadyFlag(before,"WorldWrap") || !SameData(before.P("WorldWrap"),after.P("WorldWrap")) ||
           before.S("BridgeVersion")!="0.6.20" || after.S("BridgeVersion")!="0.6.20" ||
           before.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !before.P("EmpireGuid").TryGetUInt64(out var guid) ||
           guid==0 || after.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !after.P("EmpireGuid").TryGetUInt64(out var other) ||
           other!=guid || Stamp(tool,"TimestampUtc") is not {} done || done<b.Time)return null;
        if(CivicPanelClock(d,"Input") is not {} start || CivicPanelClock(d,"Returned") is not {} finish ||
           (i==0 ? a!=start : a.Frame<=start.Frame || a.Observation<=start.Observation || a.Time<=start.Time) ||
           (i==n-1 ? b!=finish : b.Frame>=finish.Frame || b.Observation>=finish.Observation || b.Time>=finish.Time) ||
           finish.Time>done)return null;
        int width=before.I("WorldWidth"),height=before.I("WorldHeight");
        if(width<=0 || height<=0 || (long)width*height>1000000 ||
           !ChainTown(w.Before,city,width,height,w.Seat,out int oldTile) ||
           !ChainTown(w.After,city,width,height,w.Seat,out int newTile) || oldTile!=newTile ||
           OrderedState(w.Before,w.T,w.Seat,city)==null || OrderedState(w.After,w.T,w.Seat,city)==null)return null;
        var chain=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.S("BatchId")==id+"_0")
            .OrderBy(x=>x.I("Seq")).ToArray();
        if(chain.Length!=2*n || !chain[i*2].Equals(pre) || !chain[i*2+1].Equals(post) ||
           pre.I("SandboxFrame")!=a.Frame || post.I("SandboxFrame")!=b.Frame ||
           chain[0].I("SandboxFrame")!=start.Frame || chain[^1].I("SandboxFrame")!=finish.Frame)return null;
        for(int k=0;k<chain.Length;k++){
            var x=chain[k];bool first=k%2==0;
            if(x.I("Seq")<=0 || views.Count(y=>y.I("Seq")==x.I("Seq"))!=1 ||
               x.S("ToolName")!="city_queue" || x.S("ActionType")!=w.Kind || x.S("NativeOrder")!=w.Order ||
               x.S("ActionId")!=id+"_"+(k/2) || x.I("ItemIndex")!=k/2+1 || x.I("BatchTotal")!=n ||
               x.S("Stage")!=(first?"pre_action":"post_accept") || x.S("Disposition")!=(first?"pre_action":"confirmed") ||
               !UpperDigest(x.S("Sha256").ToUpperInvariant()) || x.S("Sha256").All(c=>c=='0') ||
               k>0 && (first ? x.I("SandboxFrame")!=chain[k-1].I("SandboxFrame") || !x.S("Sha256").Same(chain[k-1].S("Sha256"))
                             : x.I("SandboxFrame")<=chain[k-1].I("SandboxFrame") || x.S("Sha256").Same(chain[k-1].S("Sha256"))))return null;
        }
        bool Has(string stage,string key)=>checksForOrder.Where(z=>z.Stage==stage && z.Key==w.Kind+"."+key).ToArray()
            is [var hit] && hit.Status=="Match" && hit.Turn==w.T && hit.Seat==w.Seat && hit.Round==w.Round && hit.Frame==w.Frame;
        var facts=remove?new[]{"ItemBinding","Intent","RowsBound","ExpectedQueue","Removed"}:
            new[]{"ItemBinding","Intent","RowsBound","Added","ExistingOrder","InsertedPosition","TailBound","RetainedAtBatchEnd"};
        if(facts.Any(key=>!Has("GameEffect",key)) || checksForOrder.Any(k=>k.Stage=="GameEffect" && k.Status!="Match"))return null;
        string body=AttemptReturn(d,w.Body,w.Delivery);
        string selection="NotVerified";
        if(body=="ExactToolBody" && Has("FeedbackFacts","ConfirmationFrame") && Has("FeedbackFacts","BatchSize")){
            if(remove && Has("FeedbackFacts","RowTransition") &&
               MatchCityEdit(w.Body,w.Before,w.After,city,w.Args.I("index"),-1)=="Match")selection="PrintedRemoval";
            if(!remove && Has("FeedbackFacts","PrintedFinalItem"))selection="PrintedBatchEndItem";
        }
        return new(w.T,w.Seat,w.Round,call,slot,i,n,w.Args.S("op"),body,selection,
            CityQueueEndpoint(w.Before,pre.S("Sha256"),city,w.T,w.Seat,a,null),
            CityQueueEndpoint(w.After,post.S("Sha256"),city,w.T,w.Seat,b,n==1?done:null));
    }
}
