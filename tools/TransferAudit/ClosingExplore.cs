using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // A signed setting plus its literal history line is not an independent
    // observation. Keep this set separate from all prompt and receipt credits.
    sealed record ExploreHistoryRow(int Turn,int Seat,int Round,int Call,int Receiver,int InputFrame,int Frame);
    readonly HashSet<ExploreHistoryRow> exploreHistoryOnly=[];
    object ExploreHistoryReport()=>new{
        DiagnosticOnly=true,NewReceiptCredit=0,NewDirectCredit=0,
        Scope="Player setting and next opening history only. No original tool body delivery, current setting, or movement inferred.",
        Rows=exploreHistoryOnly.OrderBy(x=>x.Call).Select(x=>new{
            x.Turn,x.Seat,x.Round,x.Call,x.Receiver,x.InputFrame,x.Frame,
            History="PlayerHistoryVerified",Independent="NativeComparisonUnavailable",
            OriginalTarget="NoScopedSimulationPair",OriginalTool="LastBatch"})
    };

    bool MissingExploreSamples(Outcome o,TargetAssessment target)
    {
        if(live || preparation || m.S("Status") is not ("Completed" or "Paused") ||
           o is not {Acknowledged:"Match",State:"Match",NativePaired:false,Before:null,After:null,
              Issues:0,EffectChecks:1,FeedbackChecks:1} ||
           target is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",Pre:{Length:64} first,
              Post:{Length:64} last,NativeBefore:null,NativeAfter:null,PeerBefore:null,PeerAfter:null} ||
           boundCount.Contains(o) || boundDetail.Contains(o) || wakeDeliveries.Contains(o))return false;
        // Even a one-sided, ambiguous or late sample needs a different review.
        // Missing frames alone do not establish the observer's recording window.
        bool Absent(int frame,string hash)=>!samples.ContainsKey((o.Turn,frame)) &&
            !revisions.ContainsKey((o.Turn,frame)) && !observationProof.ContainsKey(hash) &&
            !directByView.ContainsKey(hash) && !laterByView.ContainsKey(hash);
        return Absent(o.InputFrame,first) && Absent(o.Frame,last) &&
            (m.S("Status")=="Completed" || PausedExploreHistory(o));
    }

    // Rebuild only the stationary setting recorded by FinalBatchObservations.
    // The opening is a receiver clock. It cannot supply a missing actor or setting.
    static bool ClosingExploreActor(J view,ExploreState state,J tool,string side)
    {
        var m=view.P("Meta");var f=view.P("Military");var map=view.P("Map");
        var all=f.List("OwnArmies").ToArray();string id=state.Id;
        if(!DecisionKeys(m) || !DecisionKeys(f) || !DecisionKeys(map) ||
           !HasRows(f,"VisibleForeignArmies") || !HasRows(f,"OwnSquadrons") ||
           all.Length!=f.I("OwnArmyCount") || all.Length!=f.I("OwnArmiesTotalCount") ||
           !UniquePositive(all.Select(x=>JoinedNumber(x.P("ArmyGuid")))) ||
           all.Any(x=>x.I("OwnerEmpireIndex")!=m.I("EmpireIndex")) ||
           all.Where(x=>JoinedNumber(x.P("ArmyGuid"))==id).ToArray() is not [var army] ||
           !army.P("OwnCondition").B("OwnRosterVerified") || !DecisionKeys(army) ||
           !army.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().SequenceEqual(state.Members) ||
           tool.At("Observation."+side).List("Selections").ToArray() is not [var echo] ||
           JoinedNumber(echo.At("OwnExploration.ArmyGuid"))!=id)return false;
        int tile=army.I("TileIndex");
        bool Here(J u)=>u.I("TileIndex")==tile || u.I("Column")==state.X && u.I("Row")==state.Y;
        if(all.Count(Here)!=1 || f.List("VisibleForeignArmies").Any(u=>u.ValueKind!=K.Object ||
              u.P("ArmyGuid").Value()==id || Here(u)) ||
           f.List("OwnSquadrons").Any(x=>x.P("SquadronGuid").Value()==id) ||
           all.Where(x=>x.P("ArmyGuid").Value()!=id).Concat(f.List("OwnSquadrons"))
               .Any(x=>!HasRows(x,"Units") || x.List("Units").Any(u=>JoinedNumber(u.P("UnitGuid"))=="" ||
                   state.Members.Contains(u.P("UnitGuid").Value()))))return false;
        return map.P("TotalWorldTiles").D()==(long)m.I("WorldWidth")*m.I("WorldHeight") &&
            map.I("ExploredTileCount")==map.List("ExploredHexTiles").Count() &&
            !map.List("ExploredHexTiles").Any(x=>x.ValueKind!=K.Object) &&
            map.List("ExploredHexTiles").Count(Here)==1 && ApproachMarker(view,tile,id,false,out _);
    }

    static RetiredStamp? ExploreReading(J obj,string side)=>
        CivicPanelClock(obj,side) is {} stamp && stamp.Time!=default &&
        DecisionUtc(obj,side+"CapturedAtUtc")==stamp.Time ? stamp:null;

    bool ExploreIndex(J entry,Outcome o,RetiredStamp stamp,bool returned,string hash,DateTimeOffset issued,
        DateTimeOffset recorded,out DateTimeOffset saved)
    {
        saved=default;
        int seq=entry.I("Seq");
        if(!UniqueKeys(entry) || !DecisionKeys(entry) || seq<=0 || views.Count(x=>x.I("Seq")==seq)!=1 ||
           entry.S("ToolName")!=o.Tool || entry.S("ActionType")!=o.Action ||
           entry.S("Stage")!=(returned?"post_settle":"pre_action") || entry.I("SandboxFrame")!=stamp.Frame ||
           stamp.Frame!=(returned?o.Frame:o.InputFrame) || entry.S("RelativePath")=="" || !entry.S("Sha256").Same(hash) ||
           entry.P("Round").ValueKind!=K.Undefined && entry.I("Round")!=o.Round ||
           entry.P("SubPhaseIndex").ValueKind!=K.Undefined && entry.I("SubPhaseIndex")!=1 ||
           entry.P("PhaseKind").ValueKind!=K.Undefined && entry.S("PhaseKind")!="Interactive" ||
           new[]{"BatchId","ItemIndex","BatchTotal","NativeOrder","Disposition","AutoQueuedPrerequisites"}
               .Any(k=>entry.P(k).Known()) || !EchoedProjectClock(entry,stamp.Observation,stamp.Time) ||
           entry.P("CapturedAtUtc").Known() && DecisionUtc(entry,"CapturedAtUtc")!=stamp.Time ||
           DecisionUtc(entry,"TimestampUtc") is not {} at || at<stamp.Time || at<issued || at>recorded)return false;
        saved=at;
        return true;
    }

    // Keep the three different keys separate. A tool id, a receipt id and an
    // action-view sequence are never interchangeable, even within one packet.
    string ExploreObservation(J tool,J order,int frame,RetiredStamp input,RetiredStamp result,
        ulong owner,J opening,DateTimeOffset issued,Func<string,int,int,int,string,bool,J> read,out bool historyOnly)
    {
        historyOnly=false;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),s=tool.I("ProviderCallSequence");
        string id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId");
        var d=tool.P("Delivery");
        if(!QueueReceiptKey(receipt) || string.IsNullOrWhiteSpace(id) || order.S("ActionId")!=id ||
           calls.Any(x=>x.S("PreviousRoundReceiptId").Same(receipt) || x.S("PreviousQueueReceiptId").Same(receipt) ||
               x.List("PreviousAgreementReceiptIds").Any(k=>k.Value().Same(receipt))) ||
           tools.Where(x=>x.S("ReceiptId").Same(receipt) || x.S("ToolCallId")==id ||
               x.P("Observation").List("ActionIds").Any(k=>k.Value()==id)).Take(2).ToArray() is not [var one] || !one.Equals(tool) ||
           orders.Where(x=>x.S("ReceiptId").Same(receipt) || x.S("ToolCallId")==id || x.S("ActionId")==id)
               .Take(2).ToArray() is not [var selected] || !selected.Equals(order) ||
           !SuccessfulOrder(order) || !DecisionKeys(order) || order.S("PhaseKind")!="Interactive" ||
           order.I("SubPhaseIndex")!=1 || order.I("SubPhase")!=r || order.S("ActionType")!="toggle_auto_explore" ||
           order.S("OrderType")!="OrderToggleAutoExplore" || !AttemptIds(order,tool,1,0,1) ||
           !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"LastBatch"} link] ||
           link.Call!=s || link.Digest!=Digest(receipt) ||
           !evidenceBySeat.TryGetValue((t,e),out var sidecars) || sidecars[receipt].ToArray() is not [var native] ||
           native.row.P("Response").I("SucceededCount")!=1 || native.row.P("Response").I("FailedCount")!=0 ||
           !AlignExecution(order,native.row,0,1,out var ticket) || ticket.P("ValidationFrame").Known() ||
           ticket.P("ValidationStatus").Known() && ticket.P("ValidationStatus").Value()!="" ||
           ticket.P("ValidationReadings").Known() && (!HasRows(ticket,"ValidationReadings") || ticket.List("ValidationReadings").Any()) ||
           !byAction.TryGetValue((t,e,id),out var matches) || matches is not [var o] ||
           o is not {Ordinal:0,Tool:"auto_explore",Action:"toggle_auto_explore",Returned:"LastBatch",Receipt:"LastBatch"} ||
           o.Seat!=e || o.Turn!=t || o.Round!=r || o.Sequence!=s || o.Frame!=frame ||
           directTargets.Where(x=>x.Order.Sequence==s && x.Order.Tool==o.Tool).ToArray() is not [var proof] ||
           !ReferenceEquals(proof.Order,o))return "";
        if(!Timed(o.Before,o.After) || o.Before?.Frame!=o.InputFrame || o.After?.Frame!=frame ||
           o.Before?.Turn!=t || o.Before?.Seat!=e || !ConfirmedTarget(proof) ||
           proof.Evidence.Evidence!="ArmyAndExplorationSetting" || proof.Evidence.NativeBefore==proof.Evidence.NativeAfter){
            if(!MissingExploreSamples(o,proof.Evidence))return "";
            historyOnly=true;
        }

        // Index publication follows capture and may be shared by a prior queue action.
        // The selected pair must still be unique, correctly ordered and tied to this tool.
        var own=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e).ToArray();
        if(views.Where(x=>x.S("ActionId")==id).ToArray() is not [var pre,var post] ||
           pre.I("Turn")!=t || post.I("Turn")!=t || pre.I("Seat")!=e || post.I("Seat")!=e ||
           pre.I("Seq")>=post.I("Seq") || Array.IndexOf(own,post)!=Array.IndexOf(own,pre)+1 ||
           own.Any(x=>x.I("Seq")>pre.I("Seq") && x.I("Seq")<post.I("Seq")) ||
           pre.S("Sha256").Same(post.S("Sha256")) ||
           DecisionUtc(order,"TimestampUtc") is not {} recorded ||
           DecisionUtc(tool,"TimestampUtc") is not {} logged || recorded>logged ||
           !ExploreIndex(pre,o,input,false,proof.Evidence.Pre!,issued,recorded,out var first) ||
           !ExploreIndex(post,o,result,true,proof.Evidence.Post!,issued,recorded,out var last) || last<first)return "";
        J Page(J v)=>read(v.S("RelativePath"),t,e,v.I("SandboxFrame"),v.S("Sha256"),false);
        bool paused=historyOnly && m.S("Status")=="Paused";
        if(paused && (!PausedExplorePage(pre) || !PausedExplorePage(post)))return "";
        J a,b;
        try{a=Page(pre);b=Page(post);}
        catch(Exception ex) when(paused && PauseReadFailure(ex)){return "";}
        var left=a.P("Meta");var right=b.P("Meta");
        bool ExactImage(J page,RetiredStamp stamp,string hash)=>page.S("GameId")==game && page.S("LoadId")==load &&
            page.S("BridgeVersion")=="0.6.20" && FieldFalse(page,"IsReady") && IsReadyFlag(page,"WorldWrap") &&
            page.P("EmpireGuid").ValueKind==K.Number && page.P("EmpireGuid").TryGetUInt64(out var seat) && seat==owner &&
            ExploreReading(page,"")==stamp &&
            decisionImages.Where(x=>x.Turn==t && x.Seat==e && x.Clock?.Observation==stamp.Observation).Take(2).ToArray()
                is [var image] && image.Clock==stamp && image.Owner==owner && image.Digest.Same(hash);
        if(!ExactImage(left,input,pre.S("Sha256")) || !ExactImage(right,result,post.S("Sha256")) ||
           new[]{"WorldWidth","WorldHeight","WorldWrap","EmpireGuid","NumberOfMajorEmpires","BridgeVersion"}
               .Any(key=>!SameData(opening.P(key),left.P(key))) ||
           !SameData(left.P("WorldWrap"),right.P("WorldWrap")) ||
           tool.P("Observation").List("ActionIds").ToArray() is not [{ValueKind:K.String}] ||
           d.ValueKind!=K.Object || d.EnumerateObject().Any(k=>k.Value.Known() && k.Name is not
               ("Schema" or "InputFrame" or "ReturnedFrame" or "InputObservation" or "ReturnedObservation" or
                "InputCapturedAtUtc" or "ReturnedCapturedAtUtc" or "BodyChars" or "BodySha256")))return "";
        J args;
        try{args=Parse(tool.S("ArgumentsJson"));}
        catch(JsonException){return "";}
        var w=new ActionWitness(t,e,1,r,frame,o.Action,order.S("OrderType"),order.P("Parameters"),
            args,a,b,"","LastBatch"){Primary=ticket};
        if(!OwnSingleActionBound(w,order,tool,0,1,"auto_explore") || !DraftCancellationClock(tool,a,b) ||
           Exploration(w) is not {} pair || !ExploreEcho(w,tool,pair.Before,pair.After))return "";
        var old=pair.Before;var now=pair.After;
        if(w.Args.S("armyId")!=old.Id || old.Id!=now.Id || (old.X,old.Y,old.Territory)!=(now.X,now.Y,now.Territory) ||
           tool.S("TargetKey")!="auto_explore:"+old.Id+":"+w.Parameters.S("enabled") ||
           !ClosingExploreActor(a,old,tool,"Input") || !ClosingExploreActor(b,now,tool,"Returned"))return "";
        string body=ExploreBody(old,now,true);
        return VerifiedBody(d,body)==body && order.S("VerificationMessage")==body[9..] && ticket.S("VerificationMessage")==body[9..]
            ?$" armyId={old.Id} AutoExplore={old.On}->{now.On}":"";
    }

    // Support exactly one ordinary batch with one toggle, optionally preceded
    // by one fully reconstructed queue edit. Metadata tools do not add rows.
    bool ExplorePrefix(J tool,string segment,int t,int e,int r,RetiredStamp input)
    {
        var d=tool.P("Delivery");var o=tool.P("Observation");string receipt=tool.S("ReceiptId");
        var edits=orders.Where(x=>x.S("ReceiptId").Same(receipt)).ToArray();
        if(tool.S("ToolName") is not ("city_queue" or "research_queue") || !QueueReceiptKey(receipt) ||
           tools.Count(x=>x.S("ReceiptId").Same(receipt))!=1 || edits.Length is <1 or >8 ||
           edits.Length!=tool.I("VerifiedActions") || edits.Length!=tool.I("OrderRows") ||
           o.I("Turn")!=t || o.I("EmpireIndex")!=e || o.S("GameId")!=game || o.S("LoadId")!=load ||
           !edits.Select(a=>a.S("ActionId")).SequenceEqual(o.List("ActionIds").Select(x=>x.Value())) ||
           edits.Any(a=>a.S("ReceiptId")!=receipt || a.I("EmpireIndex")!=e || a.I("Turn")!=t ||
              a.I("SubPhaseIndex")!=1 || a.I("Round")!=r || a.S("PhaseKind")!="Interactive" ||
              a.S("Outcome")!="Applied" || !SuccessfulOrder(a) || a.S("ToolCallId")!=tool.S("ToolCallId")) ||
           d.I("Schema")!=1 || ExploreReading(d,"Input") is not {} start || ExploreReading(d,"Returned") is not {} end ||
           start.Frame>=end.Frame || !DecisionOrdered(start,end) || !DecisionOrdered(end,input) ||
           o.I("InputFrame")!=start.Frame || o.I("ReturnedFrame")!=end.Frame)return false;
        string detail=FinalEdits(tool,edits,end.Frame);
        return detail!="" && segment==$"{tool.S("ToolName")}{detail} verified={edits.Length} F{end.Frame}";
    }

    bool ExploreRelease(int t,int e,int r,int seq,J gate,RetiredStamp result,RetiredStamp opened)
    {
        bool Passed(string stage,int seat,string key)=>checks.Where(x=>x.Stage==stage && x.Turn==t &&
            x.Seat==seat && x.Round==0 && x.Key==key).ToArray() is [{Status:"Match"}];
        var d=gate.P("Delivery");
        J args;
        try{args=Parse(gate.S("ArgumentsJson"));}
        catch(JsonException){return false;}
        if(!WholeObject(args,1) || string.IsNullOrWhiteSpace(args.S("summary")) ||
           gate.P("OrderRows").Known() || gate.P("ReceiptId").Known() || gate.P("Observation").Known())return false;
        return gateProofs.Where(x=>x.Turn==t && x.Seat==e).ToArray() is
            [{State:"Linked",SuccessfulGates:1,ReadyOrders:1,Phases:[var end]}] &&
            end.Kind=="Interactive" && end.Phase==1 && end.Round==r && end.ProviderCall==seq &&
            end.Clock=="FrameAndObservation" && end.AdvisorySource=="GateDecision" &&
            gate.B("IsEndTurnGate") && gate.S("ToolName")=="end_turn" && gate.I("VerifiedActions")==0 &&
            end.CallIdDigest==Digest(gate.S("ToolCallId")) && end.ReplyDigest==d.S("BodySha256") &&
            d.I("Schema")==1 && ExploreReading(d,"Input") is {} cutoff && ExploreReading(d,"Returned")==cutoff &&
            end.Frame==cutoff.Frame && end.Observation==cutoff.Observation &&
            DecisionOrdered(result,cutoff) && cutoff.Frame<opened.Frame && DecisionOrdered(cutoff,opened) &&
            DecisionUtc(gate,"TimestampUtc") is {} written && written>=cutoff.Time && written<opened.Time &&
            new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}
                .All(k=>Passed("TurnRelease",e,k)) &&
            new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Passed("TurnTransition",-1,k));
    }

    // Other seats may interleave. A later wake is a different phase and can
    // neither receive this final tool body nor replace the ordinary release.
    bool ExploreInterval(J source,J next,DateTimeOffset after,RetiredStamp opened)
    {
        int s=source.I("CallSequence"),n=next.I("CallSequence"),t=source.I("Turn"),e=source.I("EmpireIndex");
        var between=calls.Where(c=>c.I("CallSequence")>s && c.I("CallSequence")<n).ToArray();
        if(n<=s || between.Length!=n-s-1 || between.Any(c=>c.I("EmpireIndex") is <0 or >3) ||
           between.Select(c=>c.I("CallSequence")).Distinct().Count()!=between.Length ||
           calls.Any(c=>c.I("EmpireIndex")==e && (c.I("Turn")>=t+1 && c.I("CallSequence")<n ||
               c.I("Turn")<=t && c.I("CallSequence")>=n ||
               c.I("Turn")==t && c.I("CallSequence")<s && c.I("CallIndexWithinTurn")>=source.I("CallIndexWithinTurn"))))
            return false;
        int index=source.I("CallIndexWithinTurn");
        foreach(var c in between.Where(c=>c.I("EmpireIndex")==e).OrderBy(c=>c.I("CallSequence"))){
            int seq=c.I("CallSequence");
            if(c.I("Turn")!=t || c.I("SubPhaseIndex")<=1 || c.S("PhaseKind")!="WakeUp" ||
               c.I("CallIndexWithinTurn")<=index || !DecisionRequest(c,seq,t,e) ||
               NoticePeriod(c) is not {} at || (at.Done-after).Ticks/10000m-0.005m<at.Ms || at.Done>=opened.Time ||
               tools.Where(u=>u.I("ProviderCallSequence")==seq).Any(u=>u.S("ToolName")=="auto_explore" ||
                   DecisionUtc(u,"TimestampUtc") is not {} logged || logged<at.Done || logged>=opened.Time))return false;
            index=c.I("CallIndexWithinTurn");after=at.Done;
        }
        return true;
    }

    string EarlierExplore(J tool,J order,int frame,J next,J doc,string[] parts,Func<J,J> request,
        Func<string,int,int,int,string,bool,J> read)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),s=tool.I("ProviderCallSequence"),n=next.I("CallSequence");
        // A storage notice can precede the final batch. Require exactly the same
        // notebook heading and notice grammar used for a queued construction.
        if(preparation || t<1 || e<0 || r<1 || s<1 || n<=s || parts.Length is <1 or >2 ||
           !TypedMemoryHeader(doc,t,e,parts,construction:true) || !expectedPlayers.Contains((t,e)) || !expectedPlayers.Contains((t+1,e)) ||
           calls.Where(k=>k.I("CallSequence")==s).ToArray() is not [var src] ||
           src.I("Turn")!=t || src.I("EmpireIndex")!=e || src.I("Round")!=r || src.I("SubPhaseIndex")!=1 ||
           next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("Round")!=1 || next.I("SubPhaseIndex")!=1 ||
           !DecisionRequest(src,s,t,e) || !DecisionRequest(next,n,t+1,e) || src.S("ServedModel")!=next.S("ServedModel") ||
           !Digest(doc.GetRawText()).Same(next.S("RequestSha256")) ||
           !CivicPanelMenu(next,doc,out _) || next.I("ContinuationChars")!=0 || wireMeasures[n].ContinuationChars!=0 ||
           !FieldFalse(next,"CompactionApplied") || next.At("BudgetCheck.WireCompaction.Applied").ValueKind is not (K.Undefined or K.Null or K.False) ||
           !openings.TryGetValue((t+1,e),out int f) || !signOpeningHashes.TryGetValue((t+1,e),out var seal) ||
           !CorePromptFacts(checks,t+1,e,f) || !openings.TryGetValue((t,e),out int first) ||
           decisionImages.Where(x=>x.Opening && x.Turn==t+1 && x.Seat==e).ToArray() is not [var origin] ||
           origin.Owner==0 || origin.Frame!=f || !origin.Digest.Same(seal) || origin.Clock is not {} opened ||
           DecisionPoint(next.P("DecisionView"))!=opened ||
           DecisionComparison(next) is not {State:"SameRead",Source:"Opening" or "Both"} ||
           NoticePeriod(src) is not {} issued || NoticePeriod(next) is not {} received ||
           (received.Done-opened.Time).Ticks/10000m-0.005m<received.Ms)return "";

        // A source decision marker may predate every action snapshot. Treat it
        // only as a lower bound. Never reconstruct it from this actor's input.
        if(DecisionPoint(src.P("DecisionView")) is not {} point || point.Frame<first ||
           DecisionComparison(src).State is not ("NoFrame" or "SameFrameOtherRead" or "SameRead") ||
           ExploreReading(tool.P("Delivery"),"Input") is not {} input || !DecisionOrdered(point,input) ||
           ExploreReading(tool.P("Delivery"),"Returned") is not {} result || result.Frame!=frame ||
           result.Time<=issued.Done || !DecisionOrdered(input,result))return "";
        var sent=request(src);var batch=tools.Where(x=>x.I("ProviderCallSequence")==s).ToArray();
        int pos=parts.Length-1;
        if(!Digest(sent.GetRawText()).Same(src.S("RequestSha256")) || !CivicPanelMenu(src,sent,out var menu) ||
           batch.Length<pos+2 || !batch[pos].Equals(tool) ||
           !batch.Select(u=>ToolDigest(u.S("ToolCallId"),u.S("ToolName"),u.S("ArgumentsJson")))
               .SequenceEqual(src.List("ReturnedToolDigests").Select(x=>x.Value()),StringComparer.OrdinalIgnoreCase) ||
           batch.Any(u=>!UniqueKeys(u) || !DecisionKeys(u) || !menu.Contains(u.S("ToolName")) || !u.B("Succeeded") ||
               !FieldFalse(u,"PendingVerification") || u.S("ErrorCode")!="" ||
               DecisionUtc(u,"TimestampUtc") is not {} saved || saved<issued.Done || saved>=opened.Time) ||
           batch[..^1].Any(u=>!FieldFalse(u,"IsEndTurnGate")) || batch[(pos+1)..^1].Any(u=>!EditMetaOnly(u,t,e,r)) ||
           pos==1 && !ExplorePrefix(batch[0],parts[0],t,e,r,input) ||
           !ExploreRelease(t,e,r,s,batch[^1],result,opened) ||
           DecisionUtc(batch[^1],"TimestampUtc") is not {} closed || !ExploreInterval(src,next,closed,opened))return "";
        var opening=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,f,seal,true);
        var meta=opening.P("Meta");
        if(!DecisionKeys(meta) || meta.S("GameId")!=game || meta.S("LoadId")!=load || meta.I("EmpireIndex")!=e ||
           meta.I("Turn")!=t+1 || !meta.B("IsAlive") || !FieldFalse(meta,"IsReady") || meta.P("WorldSeed").Known() ||
           !HasRows(opening,"UnavailableSections") || opening.List("UnavailableSections").Any() ||
           ExploreReading(meta,"")!=opened)return "";
        string detail=ExploreObservation(tool,order,frame,input,result,origin.Owner,meta,issued.Done,read,out bool historyOnly);
        string exact=$"auto_explore{detail} verified=1 F{frame}";
        if(detail=="" || parts[pos]!=exact)return "";
        string content=doc.List("messages").Last().S("content");
        int at=content.IndexOf(exact,StringComparison.Ordinal);
        bool verified=at>=0 && next.I("PromptChars")<=content.Length &&
            !doc.GetRawText().Contains(tool.S("ReceiptId"),StringComparison.OrdinalIgnoreCase) &&
            at==content.LastIndexOf(exact,StringComparison.OrdinalIgnoreCase) &&
            at==content.IndexOf(exact,StringComparison.OrdinalIgnoreCase) && at+exact.Length<=next.I("PromptChars") &&
            !doc.List("messages").First().S("content").Contains(exact,StringComparison.OrdinalIgnoreCase);
        if(!verified)return "";
        if(!historyOnly)return detail;
        exploreHistoryOnly.Add(new(t,e,r,s,n,input.Frame,frame));
        return ""; // Retain the original mismatch. Never pass this detail to RememberBoundPrompt.
    }
}
