using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // A reversible heading in a later request is evidence of historical text only.
    // Neither case can turn a mismatch into a full receipt or a current observation.
    sealed record ResearchPanelTrace(int Turn,int Seat,int Round,int OpeningCall,int Sender,int Receiver,
        string SourceDecision,int? DecisionFrame,long? DecisionObservation,int PanelFrame,long PanelObservation,
        int PreSeq,int PostSeq,int ReceiverDecisionFrame,long ReceiverDecisionObservation,int NextToolFrame,
        long NextToolObservation,int PaletteChars,int FooterChars,ProjectionPage[] Pages)
    {
        public string OriginalStatus=>"Mismatch";
        public string HistoricalStatus=>"UnverifiedRetirement";
        public bool OriginalBodyReceived=>false;
        public bool ReconstructedDigestMatches=>true;
    }

    object ResearchPanelHistoryReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var rows=new List<ResearchPanelTrace>();
        int candidates=0,unreadable=0;
        var gaps=checks.Where(x=>x.Stage=="WholeFeedbackBody" && x.Key=="view_panel" && x.Status=="Mismatch")
            .GroupBy(x=>(x.Turn,x.Seat,x.Round));
        foreach(var gap in gaps){
            var (t,e,r)=gap.Key;
            if(!tools.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r &&
                x.S("ToolName")=="research_queue"))continue;
            candidates++;
            try{
                if(!preparation && ResearchPanelBatch(t,e,r,gap.Count(),request,read) is {} item)rows.Add(item);
            }
            catch(Exception error) when(error is InvalidDataException or IOException or UnauthorizedAccessException or
                JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException){
                // Incomplete optional evidence never changes the primary verdict.
                unreadable++;
            }
        }
        return new{Schema=1,DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,FeedbackCredit=0,
            DeliveryCredit=0,TargetCredit=0,OrderCredit=0,ScoreCredit=0,
            CurrentBatchOnly=true,EarlierControlsVerified=false,
            Scope="Only this batch's military pages, city page, research reply and control footer in the next request. Reconstructing the military heading and optional renderer CRLF does not establish verbatim receipt.",
            Limit="Opening and prior message equality bind the prefix only. Earlier replies and control footers are not certified. A missing sender decision stays unknown. No battle outcome, effect or consent is inferred.",
            Candidates=candidates,Unverified=candidates-rows.Count,Unreadable=unreadable,
            BoundDecisionPages=rows.Where(g=>g.DecisionFrame.HasValue).Sum(g=>g.Pages.Length),
            MissingDecisionPages=rows.Where(g=>!g.DecisionFrame.HasValue).Sum(g=>g.Pages.Length),
            Rows=rows.OrderBy(x=>x.Sender).ToArray()};
    }

    // Compare the exact opening messages and the entire prior prefix. Check every
    // assistant/tool slot against the ordered ledger, including the historical IDs.
    bool ResearchHistoryPrefix(J[] stream,J first,J sent,J received,int t,int e)
    {
        var opening=first.List("messages").ToArray();
        var before=sent.List("messages").ToArray();
        var all=received.List("messages").ToArray();
        if(opening.Length!=2 || !PlainWireMessage(opening[0],"system") || !PlainWireMessage(opening[1],"user") ||
           opening.Any(x=>string.IsNullOrWhiteSpace(x.S("content"))) || before.Length<2 || all.Length<=before.Length ||
           opening.Where((x,i)=>x.GetRawText()!=before[i].GetRawText()).Any() ||
           before.Where((x,i)=>x.GetRawText()!=all[i].GetRawText()).Any())return false;
        int pos=2;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        for(int k=0;k<stream.Length;k++){
            var call=stream[k];int seq=call.I("CallSequence");
            var batch=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
            var digest=call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
            var menu=call.List("ActiveTools").Select(x=>x.Value()).ToHashSet(StringComparer.Ordinal);
            if(batch.Length is <1 or >64 || !OneToOne(batch,digest) || menu.Count!=call.I("ActiveToolCount") ||
               batch.Where((x,i)=>!UniqueKeys(x) || !ids.Add(x.S("ToolCallId")) ||
                   !Binds(x,t,e,k+1,digest,menu) || !digest[i].Same(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))).Any())
                return false;
            if(k==stream.Length-1)break;
            if(k==stream.Length-2 && pos!=before.Length || pos+batch.Length>=all.Length ||
               all[pos].S("role")!="assistant")return false;
            var callsInMessage=all[pos++].List("tool_calls").ToArray();
            if(callsInMessage.Length!=batch.Length)return false;
            for(int i=0;i<batch.Length;i++){
                var x=batch[i];var result=all[pos++];
                if(callsInMessage[i].I("index")!=i || !TypedEcho(callsInMessage[i],x) ||
                   !PlainWireMessage(result,"tool") || result.S("tool_call_id")!=x.S("ToolCallId") ||
                   result.P("name").Known() && result.S("name")!=x.S("ToolName"))return false;
            }
        }
        return pos==all.Length && tools.Count(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
            ids.Contains(x.S("ToolCallId")))==ids.Count;
    }

    static bool ResearchPanelFacts(Check[] facts,J[] batch,int n,int open,int end)
    {
        bool One(string stage,string key,int f)=>facts.Where(x=>x.Stage==stage && x.Key==key).ToArray()
            is [var item] && item.Frame==f && item.Status=="Match";
        if(!One("ToolBatch","OneToOne",-1) || !One("OrderBinding","research_queue",-1) ||
           !One("ActionFrames","move_technology",end) || !One("ExecutionPair","move_technology",end) ||
           !One("OrderReceipt","move_technology",-1) || !One("OrderReceipt","move_technology.Execution",end) ||
           !One("GameEffect","move_technology.IndexAndRows",end) ||
           !One("FeedbackFacts","move_technology.OrderConfirmation",end) ||
           !One("FeedbackFacts","move_technology.SelectedChange",end))return false;
        var retired=facts.Where(x=>x.Stage=="HistoricalPanel").ToArray();
        if(retired.Length!=n || retired.Any(x=>x.Key!="RetiredAt" || x.Status!="UnverifiedRetirement" || x.Frame!=open))return false;
        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"}){
            var selected=facts.Where(x=>x.Stage==stage).ToArray();
            if(selected.Length!=batch.Length || selected.Where((x,i)=>x.Key!=batch[i].S("ToolName") ||
               x.Status!=(stage=="WholeFeedbackBody" && i<n?"Mismatch":"Match") ||
               stage=="WholeFeedbackBody" && x.Frame!=(i==batch.Length-1?end:open)).Any())return false;
        }
        return true;
    }

    static bool ResearchHistoryClock(J d,string side,RetiredStamp stamp)=>
        DecisionUtc(d,side+"CapturedAtUtc")==stamp.Time && CivicPanelClock(d,side)==stamp;

    // A missing decision marker is not permission to ignore earlier clocks.
    // A legacy frame alone can contradict a bound but never supplies an observation.
    bool ResearchClockPrefix(J[] stream,int t,int e,RetiredStamp opened,RetiredStamp start)
    {
        var previous=opened;
        int floor=opened.Frame;
        bool Advance(RetiredStamp point,DateTimeOffset until){
            if(point.Time>=until || point.Frame<floor || !DecisionOrdered(previous,point) ||
               !DecisionOrdered(point,start))return false;
            previous=point;floor=point.Frame;return true;
        }
        var ledger=tools.ToLookup(x=>x.I("ProviderCallSequence"));
        for(int i=0;i<stream.Length-1;i++){
            var call=stream[i];var h=call.P("DecisionView");
            int keys=call.EnumerateObject().Count(DecisionName);
            if(keys>0 && (keys!=1 || h.I("Turn")!=t || h.I("Seat")!=e || DecisionPoint(h) is not {} marker ||
                DecisionUtc(call,"TimestampUtc") is not {} issued || !Advance(marker,issued)))return false;
            if(i==stream.Length-2)break;
            if(DecisionUtc(stream[i+1],"TimestampUtc") is not {} next)return false;
            foreach(var row in ledger[call.I("CallSequence")]){
                var d=row.P("Delivery");
                foreach(string side in new[]{"Input","Returned"}){
                    if(!d.P(side+"Observation").Known() && !d.P(side+"CapturedAtUtc").Known()){
                        if(!d.P(side+"Frame").Known())continue;
                        int frame=d.I(side+"Frame");
                        if(frame<floor || frame>start.Frame)return false;
                        floor=frame;continue;
                    }
                    if(d.I("Schema")!=1 || CivicPanelClock(d,side) is not {} at ||
                       DecisionUtc(d,side+"CapturedAtUtc")!=at.Time || !Advance(at,next))return false;
                }
            }
        }
        return floor<=start.Frame && DecisionOrdered(previous,start);
    }

    sealed record ResearchMoveFrames(int PreSeq,int PostSeq,J First,J Last);

    // Re-read only the actor's relevant index rows through the verified decoder.
    // Equal bytes may have several index entries. Different bytes at the same
    // observation invalidate the window even when the action identifiers differ.
    ResearchMoveFrames? ResearchWindowViews(J pre,J post,int t,int e,ulong owner,RetiredStamp start,RetiredStamp end,
        RetiredStamp resumed,Func<string,int,int,int,string,bool,J> read)
    {
        int left=pre.I("Seq"),right=post.I("Seq");
        if(left<1 || left>=right || pre.S("Sha256").Same(post.S("Sha256")) ||
           pre.S("RelativePath").Same(post.S("RelativePath")))return null;
        var counts=views.ToLookup(x=>x.I("Seq"));
        bool InWindow(int frame)=>frame>=start.Frame && frame<=end.Frame;
        // Global sequence belongs to the recorder. Another seat's observation
        // can be older and does not supply a clock for this player.
        var span=views.Where(x=>x.I("Seq")>=left && x.I("Seq")<=right).ToArray();
        if(span.Length!=1L+right-left || span.Where((x,i)=>x.I("Seq")!=left+i || counts[left+i].Count()!=1 ||
           x.I("Turn")!=t || x.I("Seat") is <0 or >3 || x.I("SandboxFrame")<0 ||
           x.I("Seat")==e && !InWindow(x.I("SandboxFrame")) ||
           i>0 && i<span.Length-1 && x.I("Seat")==e && !x.S("Sha256").Same(pre.S("Sha256")) &&
             !x.S("Sha256").Same(post.S("Sha256"))).Any())return null;
        var seen=new Dictionary<long,(RetiredStamp Point,string Digest)>();
        bool Observe(RetiredStamp point,string digest){
            if(!UpperDigest(digest.ToUpperInvariant()) || !ResearchClockFits(point,start,end,resumed))return false;
            if(seen.TryGetValue(point.Observation,out var old))return old.Point==point && old.Digest.Same(digest);
            seen.Add(point.Observation,(point,digest));return true;
        }
        foreach(var image in decisionImages.Where(x=>x.Turn==t && x.Seat==e)){
            if(image.Clock is not {} stamp){
                if(InWindow(image.Frame))return null;
                continue;
            }
            if(image.Owner!=owner || image.Frame!=stamp.Frame || !Observe(stamp,image.Digest))return null;
        }
        bool Relevant(J row)=>InWindow(row.I("SandboxFrame")) ||
            row.P("SeatObservationSequence").D() is decimal o && o>=start.Observation && o<=resumed.Observation ||
            DecisionUtc(row,"CapturedAtUtc") is {} at && at>=start.Time && at<=resumed.Time;
        J first=default,last=default;
        foreach(var x in views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && Relevant(x))){
            int frame=x.I("SandboxFrame"),seq=x.I("Seq");string hash=x.S("Sha256");
            if(!InWindow(frame) || seq<=0 || counts[seq].Count()!=1 || string.IsNullOrWhiteSpace(x.S("RelativePath")) ||
               !UpperDigest(hash.ToUpperInvariant()))return null;
            var doc=read(x.S("RelativePath"),t,e,frame,hash,false);
            var meta=doc.P("Meta");
            if(!DecisionKeys(doc) || !DecisionKeys(meta) || meta.S("GameId")!=game || meta.S("LoadId")!=load ||
               meta.S("BridgeVersion")!="0.6.20" ||
               meta.I("Turn")!=t || meta.I("EmpireIndex")!=e || meta.I("SandboxFrame")!=frame ||
               !meta.B("IsAlive") || meta.P("WorldSeed").Known() || !HasRows(doc,"UnavailableSections") ||
               doc.List("UnavailableSections").Any() || meta.P("EmpireGuid").ValueKind!=K.Number ||
               !meta.P("EmpireGuid").TryGetUInt64(out ulong actor) || actor!=owner ||
               CivicPanelClock(meta,"") is not {} clock || DecisionUtc(meta,"CapturedAtUtc")!=clock.Time ||
               !EchoedProjectClock(x,clock.Observation,clock.Time) ||
               x.P("CapturedAtUtc").Known() && DecisionUtc(x,"CapturedAtUtc")!=clock.Time ||
               !Observe(clock,hash))return null;
            if(seq==left)first=doc;
            if(seq==right)last=doc;
        }
        return ProjectionViews(first,last,t,e,start,end)?new(left,right,first,last):null;
    }

    static bool ResearchClockFits(RetiredStamp point,RetiredStamp start,RetiredStamp end,RetiredStamp resumed)=>
        (DecisionOrdered(point,start) || DecisionOrdered(start,point)) &&
        (DecisionOrdered(point,end) || DecisionOrdered(end,point)) &&
        (DecisionOrdered(point,resumed) || DecisionOrdered(resumed,point));

    ResearchMoveFrames? ResearchHistoryAction(J tool,string signed,int t,int e,int r,ulong owner,
        RetiredStamp start,RetiredStamp end,RetiredStamp resumed,Func<string,int,int,int,string,bool,J> read)
    {
        const string kind="move_technology",native="OrderMoveTechnologyInQueue";
        string id=tool.S("ToolCallId"),key=tool.S("ReceiptId"),child=id+"_0";
        if(tool.S("ToolName")!="research_queue" || tool.S("TargetKey")!="research" ||
           !QueueReceiptKey(key) || tools.Count(x=>x.S("ReceiptId").Same(key))!=1 ||
           orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.I("SubPhaseIndex")==1)
              .ToArray() is not [var order] || order.S("PhaseKind")!="Interactive" || order.I("SubPhase")!=r ||
           !AttemptIds(order,tool,1,0,1) || order.S("ActionId")!=child ||
           orders.Count(x=>x.S("ToolCallId")==id || x.S("ToolCallId")==child || x.S("ActionId")==child ||
              x.S("ActionId")==id || x.S("ReceiptId").Same(key))!=1 ||
           !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
           link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(key) ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[key].ToArray() is not [var execution] ||
           !AlignExecution(order,execution.row,0,1,out var raw))return null;
        var index=views.Where(x=>x.S("ActionId")==child || x.S("BatchId")==child ||
            x.S("ActionId")==id || x.S("BatchId")==id).ToArray();
        if(index is not [var pre,var post] ||
           ResearchWindowViews(pre,post,t,e,owner,start,end,resumed,read) is not {} pair)return null;
        var w=new ActionWitness(t,e,1,r,end.Frame,kind,native,order.P("Parameters"),Parse(tool.S("ArgumentsJson")),
            pair.First,pair.Last,signed,null){Primary=raw};
        if(ScienceChildStep(null,w,order,tool,pre,post,0,1)==null ||
           CheckSelection(w) is not {Label.Length:>0} selection ||
           string.IsNullOrWhiteSpace(raw.S("VerificationMessage")) ||
           raw.S("VerificationMessage").Split(selection.Label,StringSplitOptions.None).Length!=2 ||
           signed.Split(raw.S("VerificationMessage"),StringSplitOptions.None).Length!=2)return null;
        return pair;
    }

    static bool ResearchRefreshMenu(J request,int count,int start,int end)
    {
        var functions=request.List("tools").Select(x=>x.P("function")).Where(x=>x.S("name")=="view_panel").ToArray();
        if(functions is not [var panel] || panel.At("parameters.properties.tab").List("enum")
           .Count(x=>x.ValueKind==K.String && x.Value()=="military")!=1)return false;
        string description=panel.S("description");
        string notice=$"Earlier military results ({count}) at F{start} predate F{end}. Recheck tab=military before orders. ";
        return description.StartsWith(notice,StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(description[notice.Length..]) &&
            description.Split("Earlier military results",StringSplitOptions.None).Length==2;
    }

    static bool ResearchToolBound(J x,RetiredStamp a,RetiredStamp b,int orders)
    {
        var d=x.P("Delivery");
        return x.B("Succeeded") && x.P("PendingVerification").ValueKind==K.False &&
            x.P("IsEndTurnGate").ValueKind==K.False && x.S("ErrorCode")=="" &&
            x.I("OrderRows")==orders && x.I("VerifiedActions")==orders &&
            (orders==0 ? !x.P("ReceiptId").Known() && !x.P("Observation").Known() : !d.P("PanelAlert").Known()) &&
            d.I("Schema")==1 && d.I("BodyChars") is >0 and <=1000000 && UpperDigest(d.S("BodySha256")) &&
            !d.P("OrderText").Known() && !d.P("MovementAlert").Known() && !d.P("ReadAlert").Known() &&
            ResearchHistoryClock(d,"Input",a) && ResearchHistoryClock(d,"Returned",b);
    }

    static bool ResearchReadContext(J[] batch,J[] following,string cityBody,RetiredStamp start,RetiredStamp resumed,
        ResearchMoveFrames pair,int t,int e)
    {
        int n=batch.Length-2;
        string Battle(J view){
            if(view.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
               b.S("BattleState")!="Confirmation" || b.P("IsFinished").ValueKind!=K.False)return "";
            var v=b.P("ViewerTurn");
            return v.I("EmpireIndex")==e && v.S("BattleState")=="Confirmation" && v.B("OwnContenderVerified") &&
                v.B("CanConfirmNow") && v.P("OwnConfirmationReady").ValueKind==K.False &&
                v.B("PlayerControlEnabled") && v.B("RequireManualBattles") && v.P("ForceAIControl").ValueKind==K.False
                ? JoinedNumber(b.P("BattleGuid")):"";
        }
        string id=Battle(pair.First);
        if(id=="" || Battle(pair.Last)!=id)return false;
        string[] targets=["battle:"+id,"battle:"+id+":roster","battle:"+id+":targets"];
        for(int i=0;i<n;i++){
            var row=batch[i];var arg=Parse(row.S("ArgumentsJson"));
            if(row.S("TargetKey")!="military" || arg.S("tab")!="military" ||
               (n==1 ? !WholeObject(arg,1) : !WholeObject(arg,2) || arg.S("targetId")!=targets[i]))return false;
        }

        // The adjacent city panel is unchanged. Its bytes cannot supply a missing
        // tactical page. The next tool is only a later boundary, never the decision.
        var city=batch[n];var args=Parse(city.S("ArgumentsJson"));
        if(!ResearchToolBound(city,start,start,0) || city.S("TargetKey")!="cities" || city.At("Delivery.PanelAlert").Known() ||
           !WholeObject(args,n==1?2:3) || args.S("tab")!="cities" || string.IsNullOrWhiteSpace(args.S("targetId")) ||
           n==3 && args.I("page")<=0 || VerifiedBody(city.P("Delivery"),cityBody) is not {} signed ||
           signed!=signed.TrimEnd() || cityBody!=signed+(n==1?"\r\n":"") ||
           PanelAnswer(city,signed,out string clean) is not ("AsRecorded" or "Separated") ||
           !clean.StartsWith($"[Panel input T{t} E{e} F{start.Frame}]\n[Panel page ",StringComparison.Ordinal) ||
           clean.Contains("[Superseded T",StringComparison.Ordinal))return false;
        var next=following[0];
        var input=Parse(next.S("ArgumentsJson"));
        return next.S("TargetKey")=="military" && WholeObject(input,2) &&
            input.S("tab")=="military" && !string.IsNullOrWhiteSpace(input.S("targetId")) &&
            ResearchToolBound(next,resumed,resumed,0);
    }

    ResearchPanelTrace? ResearchPanelBatch(int t,int e,int r,int n,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
        if(n is not (1 or 3) || t<1 || e is <0 or >3 || r is <2 or >96 || limit is <1 or >100 || limit-r<=4 ||
           string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || !expectedPlayers.Contains((t,e)) ||
           !openings.TryGetValue((t,e),out int f) || !signOpeningHashes.TryGetValue((t,e),out string? receipt) ||
           !UpperDigest(receipt.ToUpperInvariant()) || !CorePromptFacts(checks,t,e,f) ||
           checks.Where(x=>x.Stage=="SeatCoverage" && x.Turn==t && x.Key=="Declared").ToArray()
                is not [{Status:"Match"} declared] || declared.Frame!=f ||
           decisionImages.Where(x=>x.Opening && x.Turn==t && x.Seat==e).ToArray()
                is not [var origin] || origin.Owner==0 || origin.Frame!=f || !origin.Digest.Same(receipt) ||
           origin.Clock is not {} opened)return null;
        var stream=calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e)
            .OrderBy(x=>x.I("CallSequence")).Take(r+1).ToArray();
        if(stream.Length!=r+1 || DecisionComparison(stream[0]) is not {State:"SameRead",Source:"Opening" or "Both"} ||
           DecisionPoint(stream[0].P("DecisionView"))!=opened)return null;
        var sender=stream[^2];var receiver=stream[^1];
        int from=sender.I("CallSequence"),to=receiver.I("CallSequence");
        if(calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>from && x.I("CallSequence")<to))return null;
        var lastTime=opened.Time;
        for(int i=0;i<stream.Length;i++){
            var call=stream[i];
            if(!ProjectionKey(call,t,e,i+1) || call.I("Attempts")!=1 || !DecisionRequest(call,call.I("CallSequence"),t,e) ||
               !UpperDigest(call.S("RequestSha256")) || calls.Count(y=>y.S("RequestSha256").Same(call.S("RequestSha256")))!=1 ||
               DecisionUtc(call,"TimestampUtc") is not {} done || done<=lastTime)return null;
            lastTime=done;
        }
        J[] Batch(int seq)=>tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var group=Batch(from);var following=Batch(to);
        if(group.Length!=n+2 || group[^1].S("ToolName")!="research_queue" || following.Length<1 ||
           group.Take(n+1).Any(x=>x.S("ToolName")!="view_panel") || following[0].S("ToolName")!="view_panel" ||
           CivicPanelClock(group[^1].P("Delivery"),"Input") is not {} start ||
           CivicPanelClock(group[^1].P("Delivery"),"Returned") is not {} end ||
           CivicPanelClock(following[0].P("Delivery"),"Input") is not {} resumed ||
           start.Frame<=f || start.Time<=DecisionUtc(sender,"TimestampUtc") || start.Observation<=opened.Observation ||
           end.Frame<=start.Frame || !DecisionOrdered(start,end) || resumed.Frame!=end.Frame ||
           resumed.Observation<=end.Observation || resumed.Time<=lastTime ||
           DecisionComparison(receiver) is not {State:"SameRead",Source:"Action"} ||
           DecisionPoint(receiver.P("DecisionView"))!=end || !ResearchClockPrefix(stream,t,e,opened,start))return null;

        // The absence of a sender marker can only qualify the single alert case.
        // Never synthesize a marker from the first panel or a different read at the same frame.
        RetiredStamp? prior=DecisionPoint(sender.P("DecisionView"));
        if(n==1){
            if(DecisionComparison(sender).State!="Unmarked")return null;
        }else if(DecisionComparison(sender) is not {State:"SameRead",Source:"Action"} ||
                 prior is not {} dec || dec.Frame!=start.Frame || !DecisionOrdered(dec,start) ||
                 dec.Observation>=start.Observation)return null;
        var facts=checks.Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        if(!ResearchPanelFacts(facts,group,n,start.Frame,end.Frame))return null;
        var first=request(stream[0]);var sent=request(sender);var received=request(receiver);
        bool Envelope(J call,J doc)=>doc.ValueKind==K.Object && UniqueKeys(doc) && doc.P("stream").ValueKind==K.False &&
            doc.S("model")==call.S("ServedModel") && Digest(doc.GetRawText())==call.S("RequestSha256");
        if(!Envelope(stream[0],first) || !Envelope(sender,sent) || !Envelope(receiver,received) ||
           !ResearchHistoryPrefix(stream,first,sent,received,t,e) ||
           !CivicPanelMenu(sender,sent,out var old) || !CivicPanelMenu(receiver,received,out var fresh) ||
           !old.Contains("view_panel") || !fresh.Contains("view_panel") ||
           RetirementPalette(sender,receiver,old,fresh) is not {} palette ||
           (n==1 ? palette!=MountedBattle || !ActiveBattleChanged(sender,receiver,received) :
                   palette!="" || !old.SetEquals(fresh)))return null;
        var earlier=sent.List("messages").ToArray();var history=received.List("messages").ToArray();
        if(!PreservedControlLabels(sent,history[..earlier.Length],t,e,start.Frame,out bool expired) || expired ||
           !ResearchRefreshMenu(received,n,start.Frame,end.Frame))return null;

        string Message(int slot)=>history[earlier.Length+1+slot].S("content");
        var last=group[^1];string text=Message(group.Length-1);
        if(!ResearchToolBound(last,start,end,1) || VerifiedBody(last.P("Delivery"),text) is not {} signed ||
           signed!=signed.TrimEnd() || ResearchHistoryAction(last,signed,t,e,r,origin.Owner,start,end,resumed,read) is not {} pair)
            return null;
        string tail=text[signed.Length..];
        if(!ProjectionClock(earlier[^1],tail,pair.First,pair.Last,t,e,r,start,end,false,palette,fresh,limit))return null;
        var pages=new List<ProjectionPage>();
        for(int i=0;i<n;i++){
            var row=group[i];
            if(!ResearchToolBound(row,start,start,0) || n==1 && row.At("Delivery.PanelAlert").I("Schema")!=1 ||
               ProjectPage(row,Message(i),i,t,e,r,start.Frame,end.Frame) is not {} page ||
               page.Alert!=(n==1) || page.Form!=(n==1?"ExactHeadingOnly":"ExactHeadingAndRendererCRLF"))return null;
            pages.Add(page);
        }
        if(!ResearchReadContext(group,following,Message(n),start,resumed,pair,t,e))return null;
        return new(t,e,r,stream[0].I("CallSequence"),from,to,
            prior.HasValue?"SameFrameEarlierObservation":"SourceDecisionAbsent",prior?.Frame,prior?.Observation,
            start.Frame,start.Observation,pair.PreSeq,pair.PostSeq,end.Frame,end.Observation,resumed.Frame,
            resumed.Observation,palette.Length,tail.Length,pages.ToArray());
    }
}
