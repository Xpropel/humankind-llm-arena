using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // The dated group is a summary of earlier observations. It carries
    // neither the old response bodies nor a statement of current completion.
    sealed record CarryItem(int Tool,int Item,bool Removed,int Before,int After,int SummaryFrame,
        int HistoricalSlot,bool HistoricalDetail,bool NativeTarget,string AtOpening,int? OpeningSlot);
    sealed record CarryGroup(int Turn,int Seat,int Source,int? FirstAttempt,int Tools,int Orders,
        int OldDetailed,int? OpeningFrame,long? OpeningObservation,string State,CarryItem[] Items);
    sealed class CarryChain(int count){
        internal int Tools=>count;
        internal RetiredStamp? Opening;
        internal CarryItem[] Items=[];
    }

    CarryGroup[] ReleasedQueueChains(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        if(preparation)return [];
        var report=new List<CarryGroup>();
        foreach(var source in outcomes.GroupBy(z=>z.Sequence)){
            var orders=source.ToArray();var x=orders[0];
            if(x.Action!="remove_construction" || x.Ordinal!=0 || orders.Length<2 ||
                !orders.All(o=>o.Returned=="LastBatch" && o.Tool=="city_queue") ||
                !orders.Skip(1).All(o=>o.Action=="enqueue_construction"))continue;
            var chain=new CarryChain(orders.Count(o=>o.Ordinal==0));
            var next=calls.Where(c=>c.I("EmpireIndex")==x.Seat && c.I("CallSequence")>x.Sequence)
                .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
            string state=ReleasedQueueScope(orders,next,request,read,out _,chain);
            report.Add(new(x.Turn,x.Seat,x.Sequence,next.Known()?next.I("CallSequence"):null,chain.Tools,orders.Length,
                orders.Count(boundDetail.Contains),chain.Opening?.Frame,chain.Opening?.Observation,state,chain.Items));
        }
        return report.ToArray();
    }

    static bool ChainTown(J view,string city,int w,int h,int seat,out int tile)
    {
        tile=-1;
        if(!HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           view.At("Meta.WorldWidth").D()!=w || view.At("Meta.WorldHeight").D()!=h ||
           !PositiveId(city) || view.List("Settlements").Where(y=>y.P("SettlementGuid").Value()==city).ToArray() is not [var town] ||
           town.S("Status")!="City" || town.P("OwnerEmpireIndex").Known() && town.I("OwnerEmpireIndex")!=seat ||
           !ExactSite(town,town,w,h))return false;
        tile=town.I("TileIndex");return true;
    }

    // Absence is local to the verified city. It cannot establish completion,
    // cancellation, payment or the contents of another section of the prompt.
    static (string,int?) ChainAtOpening(J opening,int turn,int seat,string city,int tile,int w,int h,J row)
    {
        if(!ChainTown(opening,city,w,h,seat,out int now) || now!=tile ||
           OrderedState(opening,turn,seat,city) is not {} queue)return ("Unknown",null);
        var hits=queue.Rows.Where(x=>x.P("ConstructionId").Value()==row.P("ConstructionId").Value()).ToArray();
        if(hits.Length==0)return ("IdAbsentFromCity",null);
        if(hits is not [var item] || !SameQueueItem(row,item,false))return ("IdentityConflict",null);
        int slot=item.I("QueueIndex");
        return (slot==row.I("QueueIndex")?"SameRowAndSlot":"SameRowDifferentSlot",slot);
    }

    string CheckQueueChain(CarryChain chain,Outcome[] group,J[] batch,J nextDoc,J opening,GateRef gate,
        Func<string,int,int,int,string,bool,J> read)
    {
        int t=group[0].Turn,e=group[0].Seat,r=group[0].Round,position=0,seq=0,budget=1200;
        var gateClock=CivicPanelClock(batch[^1].P("Delivery"),"Returned");
        chain.Opening=CivicPanelClock(opening.P("Meta"),"");
        if(chain.Tools is <2 or >12 || !gateClock.HasValue || !chain.Opening.HasValue)return "OutsideChainScope";
        var expected=new List<string>();var counts=new List<string>();var items=new List<CarryItem>();
        var changed=new HashSet<(string,string)>();
        string? previous=null;
        for(int i=0;i<chain.Tools;i++){
            var tool=batch[i];var obs=tool.P("Observation");var d=tool.P("Delivery");
            int k=tool.I("OrderRows");string receipt=tool.S("ReceiptId"),id=tool.S("ToolCallId");
            bool remove=i==0;
            string action=remove?"remove_construction":"enqueue_construction";
            string native=remove?"OrderRemoveConstructionAt":"OrderEnqueueConstructible";
            string rule=remove?"ConstructionRemoved":"ConstructionInsertedAtTarget";
            J args;try{args=Parse(tool.S("ArgumentsJson"));}catch(JsonException){return "ChainRequest";}
            string city=args.P("cityId").Value();var requested=ReadRequested(args,false);
            if(tool.S("ToolName")!="city_queue" || k is <1 or >8 || position+k>group.Length || tool.I("VerifiedActions")!=k ||
               !UniqueKeys(args) || !PositiveId(city) || (remove?args.S("op")!="remove" || k!=1 || args.I("index")<0:
                   args.S("op")!="add" || requested.Length!=k) ||
               !QueueReceiptKey(receipt) || tools.Count(z=>z.S("ReceiptId").Same(receipt))!=1 ||
               obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
               obs.I("InputFrame")!=d.I("InputFrame") || obs.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
               !obs.List("ActionIds").Select(y=>y.Value()).SequenceEqual(Enumerable.Range(0,k).Select(j=>id+"_"+j)))
                return "ChainRequest";
            var ledger=orders.Where(a=>a.S("ReceiptId").Same(receipt)).ToArray();
            if(ledger.Length!=k || views.Count(a=>a.I("Turn")==t && a.I("Seat")==e && a.S("BatchId")==id+"_0")!=2*k)
                return "ChainSize";
            int end=d.I("ReturnedFrame");J first=default,last=default;
            var editRows=new List<J>();
            for(int j=0;j<k;j++){
                var a=ledger[j];var o=group[position++];var p=a.P("Parameters");string key=id+"_"+j;
                if(!UniqueKeys(a) || o.Ordinal!=j || o.Action!=action || a.S("ReceiptId")!=receipt ||
                   a.S("ActionId")!=key || a.S("ToolCallId")!=id || a.S("ActionType")!=action || a.S("OrderType")!=native ||
                   a.I("Turn")!=t || a.I("EmpireIndex")!=e || a.I("Round")!=r || a.I("SubPhase")!=r ||
                   a.I("SubPhaseIndex")!=1 || a.S("PhaseKind")!="Interactive" || !SuccessfulOrder(a) ||
                   a.S("Outcome")!="Applied" || p.S("settlementGuid")!=city ||
                   !byAction.TryGetValue((t,e,key),out var found) || found is not [var one] || !ReferenceEquals(o,one))
                    return "ChainOrder";
                var pair=views.Where(z=>z.I("Turn")==t && z.I("Seat")==e && z.S("ActionId")==key).OrderBy(z=>z.I("Seq")).ToArray();
                if(pair is not [var left,var right] || pair.Any(q=>q.S("BatchId")!=id+"_0" || q.I("BatchTotal")!=k ||
                   q.I("ItemIndex")!=j+1 || q.S("ActionType")!=action || q.S("NativeOrder")!=native || q.S("ToolName")!="city_queue" ||
                   q.S("RelativePath")=="" || q.S("Sha256").Length!=64 || !q.S("Sha256").All(char.IsAsciiHexDigit) ||
                   views.Count(y=>y.I("Seq")==q.I("Seq"))!=1) ||
                   left.I("Seq")<=seq || right.I("Seq")<=left.I("Seq") || left.S("Stage")!="pre_action" ||
                   right.S("Stage")!="post_accept" || left.S("Disposition")!="pre_action" || right.S("Disposition")!="confirmed" ||
                   left.I("SandboxFrame")!=o.InputFrame || right.I("SandboxFrame")!=o.Frame ||
                   previous!=null && !previous.Same(left.S("Sha256")) || left.S("Sha256").Same(right.S("Sha256")))
                    return "ChainViews";
                J View(J side)=>read(side.S("RelativePath"),t,e,side.I("SandboxFrame"),side.S("Sha256"),false);
                var before=View(left);last=View(right);if(j==0)first=before;
                int width=before.P("Meta").I("WorldWidth"),height=before.P("Meta").I("WorldHeight");
                if(CivicPanelClock(before.P("Meta"),"") is not {} start || CivicPanelClock(last.P("Meta"),"") is not {} finish ||
                   start.Frame!=o.InputFrame || finish.Frame!=o.Frame || !ProjectionViews(before,last,t,e,start,finish) ||
                   before.At("Meta.GameId").Value()!=game || before.At("Meta.LoadId").Value()!=load ||
                   !ChainTown(before,city,width,height,e,out int tile) || !ChainTown(last,city,width,height,e,out int finalTile) || tile!=finalTile ||
                   OrderedState(before,t,e,city) is not {} old || OrderedState(last,t,e,city) is not {} now)
                    return "ChainClockOrCity";
                J[] prev=old.Rows,curr=now.Rows;J row;
                bool Same(J[] aa,J[] bb)=>aa.Length==bb.Length && aa.Zip(bb).All(z=>SameQueueItem(z.First,z.Second,false));
                if(remove){
                    int slot=args.I("index");
                    if(slot>=prev.Length || p.S("constructionIndex")!=slot.ToString() || p.S("expectedQueue")!=old.Binding ||
                       !Same(prev.Where((_,n)=>n!=slot).ToArray(),curr))return "ChainRemoval";
                    row=prev[slot];
                }else{
                    if(curr.Length!=prev.Length+1 || !Same(prev,curr[..^1]) ||
                       !bool.TryParse(p.S("atTop"),out var top) || top)return "ChainAppend";
                    row=curr[^1];
                    int target=row.I("TargetTileIndex");
                    string location=target<0?"":$" ({row.I("TargetColumn")},{row.I("TargetRow")})";
                    if(row.S("DefinitionName")!=p.S("constructibleName") || requested[j].Name!=row.S("DefinitionName") ||
                       requested[j].Site!=location || (target<0?p.P("tileIndex").Known():p.S("tileIndex")!=target.ToString()))
                        return "ChainTarget";
                }
                if(!changed.Add((city,row.P("ConstructionId").Value())))return "ReusedIdentity";
                var (current,currentIndex)=ChainAtOpening(opening,t+1,e,city,tile,width,height,row);
                bool independent=directTargets.Where(v=>ReferenceEquals(v.Order,o)).ToArray() is [var q] && ConfirmedTarget(q) &&
                    q.Evidence.Evidence==rule && left.S("Sha256").Same(q.Evidence.Pre!) && right.S("Sha256").Same(q.Evidence.Post!);
                items.Add(new(i+1,j+1,remove,o.InputFrame,o.Frame,end,row.I("QueueIndex"),false,independent,current,currentIndex));
                editRows.Add(row);seq=right.I("Seq");previous=right.S("Sha256");
            }
            if(!DraftCancellationClock(tool,first,last) || d.I("ReturnedObservation")>=gateClock.Value.Observation ||
                Stamp(d,"ReturnedCapturedAtUtc") is not {} at || at>=gateClock.Value.Time ||
                OrderedState(last,t,e,city) is not {} ending)return "ChainToolClock";
            var memory=new List<MemoryRow>();
            for(int j=0;j<k;j++){
                var row=editRows[j];var key=(t,e,id+"_"+j);int slot=row.I("QueueIndex");
                if(!remove && (slot>=ending.Rows.Length || !SameQueueItem(row,ending.Rows[slot],false)))return "ChainToolEnd";
                string loc=row.I("TargetTileIndex")<0?"":$"@({row.I("TargetColumn")},{row.I("TargetRow")})";
                var fact=new MemoryRow(city,end,ending.Rows.Length,remove,$"[{slot}]={row.S("DefinitionName")}{loc}");
                if(!queueMemory.TryGetValue(key,out var recorded) || duplicateMemory.Contains(key) || fact!=recorded)
                    return "ChainMemory";
                memory.Add(fact);
            }
            string line=EditSummary(memory.ToArray(),false,end,[]);
            bool shown=line.Length>0 && line.Length<=budget;
            if(!shown)line="";
            else{
                budget-=line.Length;
                for(int j=items.Count-k;j<items.Count;j++)items[j]=items[j] with{HistoricalDetail=true};
            }
            expected.Add($"city_queue{line} verified={k} F{end}");
            counts.Add($"city_queue verified={k} F{end}");
        }
        if(position!=group.Length || group[^1].Frame!=gate.Frame)return "ChainLimit";
        bool full=TypedMemoryHeader(nextDoc,t,e,expected.ToArray(),construction:true);
        chain.Items=items.Select(v=>v with{HistoricalDetail=v.HistoricalDetail&&full}).ToArray();
        if(!full)return TypedMemoryHeader(nextDoc,t,e,counts.ToArray(),construction:true)?"HistoricalCountsOnly":"UnboundHistory";
        return chain.Items.All(v=>v.HistoricalDetail)?"OrderedHistory":"LimitedHistory";
    }
}
