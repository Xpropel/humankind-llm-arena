using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static bool Valid(J c)=>c.B("Succeeded") && c.B("ParseSucceeded") && c.I("HttpStatusCode")==200
        && c.B("WireMatches") && c.P("StreamRequested").ValueKind==JsonValueKind.False &&
        c.I("SseChunkCount")==0 && c.S("RequestedModel").Length>0 && c.S("RequestedModel")==c.S("ServedModel") &&
        (!CodexExpected(c) || LocalCodexReceipt(c));
    J Request(J c){
        var d=FilesForCall(c).VerifiedRequest(ReadCallFile);
        Require(PermitProviderInput(c,d),"Provider input mismatch");
        return d;
    }
    static bool Binds(J tool,int t,int e,int r,string[] digests,HashSet<string> menu){
        string toolId=tool.S("ToolCallId"),name=tool.S("ToolName");
        var hash=ToolDigest(toolId,name,tool.S("ArgumentsJson"));
        return tool.I("EmpireIndex")==e && tool.I("Turn")==t && tool.I("Round")==r && toolId.Length>0 &&
            digests.Count(h=>h.Same(hash))==1 && menu.Contains(name);
    }
    // Each returned digest and each call id is consumed once, even in a
    // final batch which has no subsequent assistant/tool echo to compare.
    static bool OneToOne(J[] rows,string[] hashes)
    {
        if(rows.Length!=hashes.Length || hashes.Any(x=>x.Length!=64) ||
            rows.Any(x=>string.IsNullOrWhiteSpace(x.S("ToolCallId"))) ||
            rows.Select(x=>x.S("ToolCallId")).Distinct(StringComparer.Ordinal).Count()!=rows.Length)return false;
        var remaining=new HashSet<string>(hashes,StringComparer.OrdinalIgnoreCase);
        if(remaining.Count!=hashes.Length)return false;
        return rows.All(x=>remaining.Remove(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))) && remaining.Count==0;
    }
    static string? VerifiedBody(J proof,string text)
    {
        int n=proof.I("BodyChars");
        return proof.I("Schema")==1 && n>0 && n<=text.Length && (n==text.Length || char.IsWhiteSpace(text[n])) &&
            Digest(text[..n]).Same(proof.S("BodySha256"))?text[..n]:null;
    }
    static bool TypedEcho(J call,J tool)=>
        call.S("id")!="" && call.S("id")==tool.S("ToolCallId") &&
        (!call.P("type").Known() || call.S("type")=="function") &&
        call.P("function").S("name")==tool.S("ToolName") && tool.S("ToolName")!="" &&
        call.At("function.arguments").ValueKind==JsonValueKind.String &&
        tool.P("ArgumentsJson").ValueKind==JsonValueKind.String &&
        call.P("function").S("arguments")==tool.S("ArgumentsJson");
    // For historical map witnesses only, require one parent with this exact
    // set of calls, then one contiguous block of associated results. Keep
    // ID-based matching within the block, independent of execution order.
    static bool SameMapEchoBlock(J next,J[] issued)=>ContiguousToolResults(next,issued,2);

    static bool ContiguousToolResults(J next,J[] issued,int minimum)
    {
        var ids=issued.Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        if(ids.Count!=issued.Length || ids.Count<minimum || ids.Contains(""))return false;
        var messages=next.List("messages").ToArray();
        int parent=-1;
        for(int i=0;i<messages.Length;i++){
            if(messages[i].S("role")!="assistant")continue;
            var calls=messages[i].List("tool_calls").Select(z=>z.S("id")).ToArray();
            if(!calls.Any(ids.Contains))continue;
            if(parent>=0 || calls.Length!=ids.Count || !ids.SetEquals(calls))return false;
            parent=i;
        }
        if(parent<0 || messages.Length-parent-1<issued.Length)return false;
        for(int i=1;i<=issued.Length;i++){
            var msg=messages[parent+i];
            if(msg.S("role")!="tool" || !ids.Remove(msg.S("tool_call_id")))return false;
        }
        return ids.Count==0;
    }
    // Extra receipt evidence only. CompareMessages already verified both request
    // digests, the unique returned tool, its typed assistant echo, and the player session.
    static bool ExactOrderTool(string name)=>name is "trade_buy" or "diplomacy" or "grievance" or "attach_outpost" or "develop_deposit" or "use_affinity" or "pick_tenet" or "city_admin" or "enact_civic" or "city_buyout";

    static bool ExactOrderResult(J source,J receiver,J[] stream,J next,J[] issued,J tool,J[] messages,string body)=>
        ExactOrderTool(tool.S("ToolName")) && tool.I("OrderRows")==1 &&
        messages is [var result] && result.S("role")=="tool" && result.S("tool_call_id")==tool.S("ToolCallId") &&
        result.S("content")==body && (!result.P("name").Known() || result.S("name")==tool.S("ToolName")) &&
        source.S("PhaseKind")=="Interactive" && receiver.S("PhaseKind")==source.S("PhaseKind") &&
        source.S("ServedModel")!="" && source.S("ServedModel")==receiver.S("ServedModel") &&
        TransitRecipient(source,receiver,tool,stream,issued.Length,body) is {Immediate:true} &&
        ContiguousToolResults(next,issued,1);

    void CompareMessages(){
        var seqs=calls.Select(c=>c.I("CallSequence")).ToArray();
        Require(seqs.All(s=>s>0)&&seqs.Distinct().Count()==seqs.Length,"Ambiguous provider sequence");
        var byCall=tools.ToLookup(o=>o.I("ProviderCallSequence"));
        foreach(var session in calls.GroupBy(c=>(Turn:c.I("Turn"),Seat:c.I("EmpireIndex"),Phase:c.I("SubPhaseIndex")))){
            var (t,e,phase)=session.Key;
            var stream=session.OrderBy(c=>c.I("CallSequence")).ToArray();
            var known=stream.Where(Valid).ToArray();
            var repeated=known.SelectMany(c=>byCall[c.I("CallSequence")]).GroupBy(w=>w.S("ToolCallId"))
                .Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet();
            foreach(var failed in stream.Where(c=>!Valid(c)))
                CheckValue("Provider",t,e,failed.I("Round"),-1,"ParsedReply","1","",failed.B("Succeeded")?"Invalid":"TransportFailed");
            J prev=default;J doc=default;
            for(int i=0;i<known.Length;i++){
                var c=known[i];
                if(i==0)doc=Request(c);
                int seq=c.I("CallSequence"),r=c.I("Round");
                bool chosen=CompareProvider(c,doc);
                if(chosen)transitProviders.Add(seq);
                if(chosen && phase==1 && i>0 && r==known[i-1].I("Round")+2)
                    NoteResumedReads(known[i-1],c,prev,doc,stream);
                var next=i+1<known.Length?Request(known[i+1]):default;
                var delivered=next.List("messages").Where(x=>x.S("role")=="tool").ToLookup(x=>x.S("tool_call_id"));
                var echoed=next.List("messages").Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).ToLookup(x=>x.S("id"));
                var menu=doc.List("tools").Select(x=>x.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
                var digests=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
                var issued=byCall[seq].ToArray();
                if(chosen && phase==1 && i+2<known.Length && known[i+1].I("Round")==r+1 && known[i+2].I("Round")==r+3)
                    RegisterEarlierReads(c,doc,issued);
                if(chosen && phase==1 && i>0 && resumedRelayReads.Count!=0)
                    NoteResumedReturns(known[i-1],c,prev,doc,stream);
                CheckValue("Provider",t,e,r,-1,"ParsedReply","1","1");
                CheckValue("ToolCount",t,e,r,-1,"ReturnedToLedger",digests.Length.ToString(),issued.Length.ToString(),
                    live&&i==known.Length-1&&digests.Length!=issued.Length?"Pending":null);
                bool oneToOne=OneToOne(issued,digests);
                if(!live && chosen && oneToOne && issued.Length>0 && i==known.Length-1 &&
                    seq<stream[^1].I("CallSequence") && issued.All(w=>!repeated.Contains(w.S("ToolCallId")) &&
                    Binds(w,t,e,r,digests,menu)) && stream.Where(x=>x.I("CallSequence")>seq).ToArray() is [var interrupted])
                {
                    NoteLocalAttempt(c,interrupted,issued);
                    NoteInterruptedRelay(c,interrupted,issued);
                }
                bool pending=live && i==known.Length-1 && issued.Length<digests.Length;
                CheckValue("ToolBatch",t,e,r,-1,"OneToOne","yes",oneToOne?"yes":"no",pending?"Pending":null);
                // Look up all peers from this one verified next request, independent
                // of their order in the ledger. No received text is retained.
                var mapPeers=chosen && oneToOne && i+1<known.Length &&
                    issued.Any(z=>z.S("ToolName")=="map_hex" && z.B("Succeeded") && !z.At("Delivery.MapPage").Known()) &&
                    SameMapEchoBlock(next,issued)
                    ?new MapPeerBatch(t,e,r,seq,issued,digests,menu,repeated,delivered,echoed):null;
                var window=chosen && oneToOne && i+1<known.Length && issued.Count(z=>z.S("ToolName")=="move_army")>=2
                    ?ArrivalContext(c,known[i+1],issued,next,digests,menu,repeated):null;
                int receiptOffset=checks.Count;
                foreach(var tool in issued){
                    var name=tool.S("ToolName");var toolId=tool.S("ToolCallId");
                    var bound=chosen && (pending || oneToOne) && !repeated.Contains(toolId) && Binds(tool,t,e,r,digests,menu);
                    CheckValue("ChosenTool",t,e,r,-1,name,"1",bound?"1":"0",pending?"Pending":null);
                    if(!bound)continue;
                    CompareArgumentSchema(tool,doc);
                    var messages=delivered[toolId].ToArray();
                    var assistants=echoed[toolId].ToArray();
                    string body=messages.Length==1?messages[0].S("content"):"";
                    bool echo=assistants.Length==1 && TypedEcho(assistants[0],tool) &&
                        (messages.Length!=1 || !messages[0].P("name").Known() || messages[0].S("name")==name);
                    bool released=issued.Any(x=>x.B("IsEndTurnGate") && x.B("Succeeded"));
                    string? state=i+1==known.Length?(released?(name=="end_turn"?"TurnClosed":"LastBatch"):live?"Pending":"NoFollowingRequest"):
                        repeated.Contains(toolId)?"ReusedId":messages.Length>1?"Ambiguous":!echo?"UnboundAssistant":null;
                    if(i+1==known.Length && !released && (LastWakeAction(c,tool) || LastWakeSignature(c,tool)))state="WakeBoundary";
                    CheckValue("FeedbackInRequest",t,e,r,-1,name,"present",body.Length>0?"present":"",state);
                    if(tool.P("Delivery").Known() && state==null){
                        var proof=tool.P("Delivery");
                        string? content=VerifiedBody(proof,body);
                        bool same=content!=null;
                        bool retired=!same && body.StartsWith("[Superseded T",StringComparison.Ordinal) && i+1<known.Length &&
                            CheckExpiredView(tool,body,c,known[i+1],next,byCall[known[i+1].I("CallSequence")].ToArray(),doc);
                        string? changed=retired?"RetiredView":null;
                        CheckValue("WholeFeedbackBody",t,e,r,proof.I("ReturnedFrame"),name,"complete",same?"complete":"altered",changed);
                        // Do not let a host alert appended to a tool message supply missing facts.
                        if(same)body=content!;
                        else { state=changed??"UnboundBody";body=""; }
                    }
                    MapReply(t,e,r,tool,body,state,mapPeers);
                    CompareIndex(tool,body,state,name=="view_panel" && state==null && body.Contains(SingleIndexLabel,StringComparison.Ordinal) &&
                        chosen && oneToOne && !pending && echo && messages.Length==1 && messages[0].S("content")==body &&
                        i+1<known.Length && stream.FirstOrDefault(x=>x.I("CallSequence")>seq).I("CallSequence")==known[i+1].I("CallSequence") &&
                        ContiguousToolResults(next,issued,1));
                    CheckPanelAlert(tool,body,state);
                    CheckCatalog(tool,body,state);
                    CheckModeMenu(tool,body,state);
                    CheckPlayerArmyPage(tool,body,state);
                    if(name=="army_upkeep" && state==null && oneToOne && !pending && i+1<known.Length)
                        NoteSiteRecipient(tool,c,known[i+1],stream,issued,next);
                    if(name=="diplomacy" && chosen && state==null && echo && oneToOne && !pending && i+1<known.Length &&
                       body.StartsWith("SUCCESS: Confirmed Break",StringComparison.Ordinal)){
                        int to=ReductionNoticeReceiver(c,known[i+1],stream,doc,next,issued,tool,messages,body,
                            m.P("RedactedConfig").I("PlayerRoundsPerTurn"));
                        if(to>seq)reductionSuffixes[seq]=(to,messages[0].S("content").Length-body.Length);
                    }
                    if(name=="grievance" && state==null && echo && oneToOne && chosen && !pending &&
                       i+1<known.Length && issued.Length==1 &&
                       DetectMoneyNotice(c,known[i+1],stream,doc,next,issued,tool,messages,body,
                           m.P("RedactedConfig").I("PlayerRoundsPerTurn")) is {} notice)
                        moneyNoticeWindows.TryAdd(tool,notice);
                    if(name=="grievance" && state==null && echo && oneToOne && chosen && !pending &&
                       i+1<known.Length && issued.Length==1 &&
                       MoneyNoticeShape(c,known[i+1],stream,doc,next,issued,tool,messages,body,
                           m.P("RedactedConfig").I("PlayerRoundsPerTurn"),true) is {} additional)
                        extraClaimWindows.TryAdd(tool,additional);
                    int routeCheckStart=checks.Count;
                    CheckPublishedPath(tool,body,state);
                    CheckPreviewLabels(tool,body,state,
                        name=="battle_preview" && tool.S("ErrorCode")=="BattlePreviewUnavailable" && state==null && echo &&
                        chosen && oneToOne && !pending && i+1<known.Length && messages.Length==1
                        ?ArmyAdviceReceiver(c,known[i+1],stream,next,issued,tool,body,doc.List("messages").LastOrDefault(),
                            m.P("RedactedConfig").I("PlayerRoundsPerTurn")):0);
                    CheckAbilityLookup(tool,body,state);
                    CheckModeHint(tool,body,state);
                    CheckTenetQuery(tool,body,state);
                    if(name=="view_panel" && tool.S("TargetKey")=="cultures" && state==null && echo && oneToOne && !pending &&
                       i+1<known.Length && messages.Length==1 && messages[0].S("content")==body)
                        MarkCulturePanel(tool,c,known[i+1],stream,next,issued);
                    if(name=="inspect_definition" && tool.B("Succeeded")){
                        J receiver=i+1<known.Length?known[i+1]:default;
                        bool immediate=receiver.Known() && stream.FirstOrDefault(x=>x.I("CallSequence")>seq).I("CallSequence")==receiver.I("CallSequence");
                        NoteDefinition(tool,c,receiver,body,state,oneToOne && !pending,
                            immediate && ContiguousToolResults(next,issued,1),immediate);
                    }
                    if((name is ("army_upkeep" or "attack") || name=="battle_command" && messages.Length==1 && echo &&
                        ExactOwnEcho(tool,messages[0],assistants[0],body)) &&
                       state==null && !pending && oneToOne && i+1<known.Length && tool.I("OrderRows")==1)
                        JoinReader(tool,c,known[i+1],stream,issued,next);
                    if(name=="attack" && state==null && chosen && echo && oneToOne && !pending &&
                       i+1<known.Length && !issued.Any(x=>repeated.Contains(x.S("ToolCallId"))) &&
                       BoundMajorEnvelope(c,known[i+1],stream,doc,next,issued,tool,messages,body,
                           m.P("RedactedConfig").I("PlayerRoundsPerTurn"),this) is {} majorEcho)
                        majorFieldEchoes.TryAdd(tool,majorEcho);
                    CheckBuyerPage(tool,body,state);
                    CompareRouteReads(tool,body,state,state==null && phase>1 && chosen && echo && oneToOne &&
                        !pending && messages.Length==1 && i+1<known.Length ?
                        ReadWakeRoute(c,known[i+1],doc,next,issued,tool,body,m.P("RedactedConfig")) : null);
                    RecordRouteType(tool,body,state,routeCheckStart);
                    CheckQueueStop(t,e,r,tool,body,state);
                    if(!live && name=="city_queue" && tool.S("ErrorCode")==ProjectSelectionStop && state==null &&
                       chosen && oneToOne && echo && !pending && i+1<known.Length && messages.Length==1)
                        NoteProjectStop(c,known[i+1],stream,next,issued,tool,body);
                    if(!live && name=="city_queue" && tool.S("ErrorCode") is "InvalidWonderPlacementSite" or "PlacementUnverified" &&
                       state==null && chosen && oneToOne && echo && !pending && i+1<known.Length && messages.Length==1)
                        NoteUnconfirmedSiteStop(c,known[i+1],stream,doc,next,issued,tool,body);
                    CheckStoppedBattle(tool,c,issued,body,state,oneToOne);
                    if(name is ("attack" or "army_upkeep") && state==null && chosen && oneToOne && echo && !pending &&
                       i+1<known.Length && body.StartsWith(Notice,StringComparison.Ordinal) &&
                       issued.All(z=>!repeated.Contains(z.S("ToolCallId"))) &&
                       messages.Length==1 &&
                       BattleTicketEcho(c,known[i+1],stream,doc,next,issued,tool,body,
                           m.P("RedactedConfig").I("PlayerRoundsPerTurn")) is {} ticketEcho)
                        battleTicketReceivers.TryAdd(tool,(ticketEcho,messages[0].S("content")!=body));
                    if(name=="move_army" && state==null && i+1<known.Length && messages.Length==1 && echo &&
                       oneToOne && !pending && ContiguousToolResults(next,issued,1) &&
                       TransitRecipient(c,known[i+1],tool,stream,issued.Length,body) is {} receiving)
                    {
                        transitEchoes[tool]=receiving;
                        RecordDeniedGuide(tool,c,known[i+1],stream,next,issued,body,doc);
                    }
                    if(name=="research_queue" && state==null && i+1<known.Length && messages.Length==1 && echo &&
                       oneToOne && !pending && ContiguousToolResults(next,issued,1) &&
                       TransitRecipient(c,known[i+1],tool,stream,issued.Length,body) is {Immediate:true} science)
                        researchReceivers[tool]=science;
                    if(name=="city_buyout" && state==null && chosen && oneToOne && echo && !pending &&
                       issued.Length==1 && i+1<known.Length && tool.At("Delivery.OrderText").Known() &&
                       ReplacementEnvelope(c,known[i+1],stream,doc,next,issued,tool,messages,body,
                           m.P("RedactedConfig").I("PlayerRoundsPerTurn")) is {} wire)
                        replacementWires.TryAdd(tool,wire);
                    if(tool.I("OrderRows")>0 || tool.I("VerifiedActions")>0)
                        CompareActions(t,e,phase,r,tool,state==null?body:"",state,
                            state==null && oneToOne && chosen && !pending && i+1<known.Length &&
                            (name!="grievance" || messages.Length==1 && messages[0].S("content")==body &&
                                ContiguousToolResults(next,issued,1))
                            ?known[i+1].I("CallSequence"):0,window,
                            state==null && echo && oneToOne && chosen && !pending && i+1<known.Length &&
                            (ExactOrderResult(c,known[i+1],stream,next,issued,tool,messages,body) ||
                             name=="enact_civic" && ClockedCivicResult(c,known[i+1],stream,doc,next,issued,tool,
                                messages,body,m.P("RedactedConfig").I("PlayerRoundsPerTurn")) ||
                             name=="trade_buy" && ClockedTradeResult(c,known[i+1],stream,doc,next,issued,tool,
                                messages,body,m.P("RedactedConfig").I("PlayerRoundsPerTurn")) ||
                             name=="attach_outpost" && ClockedAttachResult(c,known[i+1],stream,doc,next,issued,tool,
                                messages,body,m.P("RedactedConfig").I("PlayerRoundsPerTurn")) ||
                             name=="city_buyout" && ClockedBuyoutResult(c,known[i+1],stream,doc,next,issued,tool,
                                messages,body,m.P("RedactedConfig").I("PlayerRoundsPerTurn"))),
                            name=="grievance" && state==null && echo && oneToOne && chosen && !pending && i+1<known.Length
                            ?ConversionWindow(c,known[i+1],stream,doc,next,issued,tool,messages,body):0,
                            name=="surrender_terms" && state==null && echo && oneToOne && chosen && !pending && i+1<known.Length
                            ?WinWindow(c,known[i+1],stream,doc,next,issued,tool,messages,body,prev):default,
                            name=="diplomacy" && state==null && echo && oneToOne && chosen && !pending && i+1<known.Length
                            ?TreatyOfferWindow(c,known[i+1],stream,doc,next,issued,tool,messages,body):0,phase>1 && name=="battle_command"?next:default);
                }
                if (!live && chosen && oneToOne && !pending && i+1<known.Length) NoteSuperseded(c,known[i+1],doc,next,issued,repeated,receiptOffset);
                NoteReceiptWindow(c,stream,i+1<known.Length?known[i+1]:default,issued,digests.Length,
                    chosen && oneToOne && issued.All(w=>!repeated.Contains(w.S("ToolCallId")) &&
                        Binds(w,t,e,r,digests,menu)),receiptOffset);
                precedingImport=null;
                if(chosen && oneToOne && !pending && i+1<known.Length && issued.Any(WonderTab))
                    NoteWonderWire(c,known[i+1],stream,next,issued,menu,repeated);
                if(chosen && oneToOne && !pending && i+1<known.Length &&
                   issued.Any(z=>z.S("ToolName") is "move_army" or "army_upkeep" or "upgrade_outpost" && z.I("OrderRows")==1))
                    NoteTransitRelease(c,known[i+1],doc,next,stream,issued,menu,repeated);
                if(window!=null)
                    foreach(var (left,right) in window.Legs.Zip(window.Legs.Skip(1)))
                        if(PairedWindow(window,left,right) is {} pair)pairedArrivals.Add(pair);
                if(chosen && oneToOne && i+1<known.Length && issued.Any(z=>z.S("ToolName")=="view_panel"))
                    NoteHistoryFollowup(c,known[i+1],doc,next,stream,issued,
                        byCall[known[i+1].I("CallSequence")].ToArray(),repeated);
                prev=doc;doc=next;
            }
        }
        FinishFilingReceipts();
        FinishWinTerms();
        FinishEnemyActions();
        FinishOfferEnvelopes();
        CompleteOwnIndices();
        CompleteArmyAdvice();
        CompleteDeniedGuides();
    }
    void CompareActions(int t,int e,int phase,int r,J tool,string body,string? delivery,int windowReceiver=0,ArrivalBatch? window=null,bool exactReceiver=false,int conversionReceiver=0,WinReturn winnerReceiver=default,int offerReceiver=0,J wakeNext=default){
        string name=tool.S("ToolName"),id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId");
        var rows=orders.Where(a=>a.I("EmpireIndex")==e && a.I("Turn")==t && a.I("SubPhaseIndex")==phase &&
            a.I("Round")==r && a.S("ToolCallId")==id && receipt!="" && a.S("ReceiptId")==receipt).ToArray();
        CheckValue("OrderBinding",t,e,r,-1,name,tool.I("OrderRows").ToString(),rows.Length.ToString());
        if(rows.Length!=tool.I("OrderRows"))return;
        ScienceChild? scienceChain=null;
        for(int position=0;position<rows.Length;position++){
            var a=rows[position];
            var kind=a.S("ActionType");
            var native=a.S("OrderType");
            RememberAttempt(a,tool,phase,position,rows.Length,body,delivery);
            if(a.S("Outcome")!="Applied"){
                J declined=default;
                if(a.S("Outcome") is "Rejected" or "PendingOrUnverified"){
                    var decline=declined=NativeReceipt(a,position,rows.Length,tool.P("Delivery").I("InputFrame"),tool);

                    if(name=="minor_action" && kind=="patronize_minor" && a.S("OrderResponse")=="DispatchExpired")
                        CheckPatronExpiry(a,tool,decline,body,delivery);
                    if(name=="research_queue" && kind=="enqueue_technology" && a.S("Outcome")=="PendingOrUnverified")
                        PendingScience(tool,a,decline,body,delivery);
                    if(name=="found_outpost")RetainDelayedSite(a,decline,tool,body,delivery);
                    RetainSiteRoute(tool,a,decline,body,delivery);
                    if(a.S("Outcome")=="Rejected" && name=="army_upkeep" && kind is "join_battle" or "goto_and_join_battle")
                        ReviewDeclinedJoin(tool,a,decline,body,delivery);
                    else if(a.S("Outcome")=="Rejected" && name=="move_army" && kind=="move_army")
                        CheckDeclinedMove(tool,a,decline,body,delivery);
                    else if(a.S("Outcome")=="Rejected" && name=="found_outpost" && kind=="goto_and_settle")
                        ReviewWithheldSite(tool,a,decline,body,delivery);
                    else if(a.S("Outcome")=="Rejected" && name=="develop_deposit" && kind=="buyout_available_construction")
                        ReviewDeclinedDeposit(tool,a,decline,body,delivery);
                }
                CheckValue("OrderDisposition",t,e,r,-1,kind,"","",a.S("Outcome"));
                ReviewNonApplied(tool,a,body,delivery,declined,exactReceiver,windowReceiver);continue;
            }
            int start=checks.Count;
            TargetAssessment? independent=null;
            try{
            bool valid=SuccessfulOrder(a);
            CheckValue("OrderReceipt",t,e,r,-1,kind,"1",valid?"1":"0");
            if(!valid)continue;
            var index=views.Where(x=>x.I("Seat")==e && x.I("Turn")==t && x.S("ToolName")==name &&
                 x.S("ActionId")==a.S("ActionId") && x.S("ActionType")==kind).ToArray();
            var befores=index.Where(x=>x.S("Stage")=="pre_action").ToArray();
            bool queue=name is "city_queue" or "research_queue";
            var afters=BoundCompletionRows(index,a,tool);
            if(befores.Length!=1||afters.Length!=1){
                CheckValue("ActionFrames",t,e,r,-1,kind,"pair","",index.Length>0?"AmbiguousOrOtherStage":"Missing");continue;
            }
            int ticketOpening=checks.Count;
            using var prePage=OpenOrderPage(befores[0],t,e,name,kind,window!=null,out var b);
            using var postPage=OpenOrderPage(afters[0],t,e,name,kind,window!=null,out var f);
            int ticketResumed=checks.Count;
            int frame=f.At("Meta.SandboxFrame").GetInt32();
            bool clock=frame>b.At("Meta.SandboxFrame").GetInt32() && befores[0].I("Seq")<afters[0].I("Seq") &&
                BoundDraftClock(a,tool,b,f);
            CheckValue("ActionFrames",t,e,r,frame,kind,"pair",clock?"pair":"reversed");
            if(!clock)continue;
            var primary=NativeReceipt(a,position,rows.Length,frame,tool);
            CheckValue("OrderReceipt",t,e,r,frame,kind+".Execution","1",primary.Known()?"1":"0",primary.Known()?null:"Unbound");
            var p=a.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));
            var c=new ActionWitness(t,e,phase,r,frame,kind,native,p,arg,b,f,body,delivery){
                Primary=primary};
            if(exactReceiver && delivery==null && windowReceiver>tool.I("ProviderCallSequence") &&
                ExactOrderTool(name) && OwnSingleActionBound(c,a,tool,position,rows.Length,name) &&
                DraftCancellationClock(tool,b,f))c=c with{ExactReceiver=windowReceiver};
            if(name=="city_workers" && delivery=="LastBatch" && primary.Known() && afters[0].S("Stage")=="post_settle")
                NoteLastWorkers(tool,a,p,arg,b,f,t,e,frame);
            if(name=="city_admin" && kind=="set_assignment_policy" && delivery=="LastBatch" && primary.Known() &&
                afters[0].S("Stage")=="post_settle")NoteLastExpert(tool,a,c);
            if(name=="city_queue" && kind==PlaceShared && native==PlaceNative)
                CheckSite(c,befores[0],afters[0],position,rows.Length);
            else if(queue && ((kind=="enqueue_construction" && native=="OrderEnqueueConstructible") ||
                (kind=="participate_shared_project" && native=="OrderParticipateToEmpireWideConstruction" && name=="city_queue") ||
                (kind=="remove_construction" && native=="OrderRemoveConstructionAt" && name=="city_queue") ||
                (kind=="enqueue_technology" && native=="OrderEnqueueTechnology")))
                CheckQueue(c,befores[0],afters[0],position,rows.Length,rows[0].S("ActionId"),RecruitmentConfirmations(c,tool,rows,position));
            else if(name=="research_queue" && kind is "remove_technology_at" or "move_technology" ||
                name=="city_queue" && kind=="reorder_construction")
                InspectQueueRevision(c,befores[0],afters[0],position,rows.Length);
            else if((name=="grievance" && kind=="grievance_action" || name=="diplomacy" && kind=="diplomatic_action") && EnemyCase(c))
                CheckEnemyAction(c,a,tool,befores[0],afters[0],position,rows.Length);
            else if(name=="grievance" && ConversionFiling(c))
                CheckConversionFiling(c,a,tool,befores[0],afters[0],position,rows.Length,conversionReceiver);
            else if(name=="grievance" && RefusedFiling(c))
                AuditRefusedFiling(c,a,tool,befores[0],afters[0],position,rows.Length,windowReceiver);
            else if(name=="grievance" && kind=="grievance_action" && p.S("action")=="CreateDemand")CheckOutbound(c,true);
            else if(name=="grievance" && RenouncedEnemyAlliance(c))CheckEnemyAlliance(c,a,tool,position,rows.Length);
                else if(name=="grievance" && RefusedTreatyRenunciation(c))CheckRefusedRenunciation(c,a,tool,position,rows.Length);
            else if(name=="grievance" && (NoncashWarRenunciation(c) || ReligionRenunciation(c)))CheckRenouncedClaim(c);
            else if(name=="grievance" && BatchMoneyCase(c))
                CheckMoneyBatch(c,a,tool,befores[0],afters[0],position,rows.Length);
            else if(name=="grievance" && BatchRenunciation(c))
                CheckTrespassBatch(c,a,tool,befores[0],afters[0],position,rows.Length,windowReceiver);
            else if(name=="diplomacy" && IncomingConversionCase(c))CheckConversionAction(c,a,tool,position,rows.Length);
            else if(kind=="diplomatic_action" && name=="diplomacy" && native=="OrderDiplomaticAction"){
                int at=checks.Count;
                CheckDiplomatic(c,tool,befores[0],afters[0],a,c.ExactReceiver);
                if(IsAgreementReduction(c))NoteReductionTranscript(c,a,tool,befores[0],afters[0]);
                ReviewOfferEnvelope(c,a,tool,befores[0],afters[0],at,offerReceiver,DecodeVerifiedView);
            }
            else if(name=="surrender_terms" && IsDraftCancel(a))CheckDraftCancellation(c);
            else if(name=="surrender_terms" && ForceCase(c)){
                CheckWinTerms(c,a,tool,befores[0],afters[0],position,rows.Length,winnerReceiver);
                NoteLandPair(c,a,tool,befores[0],afters[0],position,rows.Length,windowReceiver);
            }
            else if(kind=="configure_surrender_terms" && name=="surrender_terms" &&
                OpeningDraft(c))CheckObservedDraft(c);
            else if(name=="attack" && kind is "create_battle" or "goto_and_create_battle")CheckBattleCreation(c,primary,a,tool);
            else if(name=="use_affinity" && ExternalInvestment(c))CheckExternalInvestment(c,a,tool,position,rows.Length);
            else if(name is ("develop_deposit" or "use_affinity") && InvestorTool(c)==name)CheckInvestor(c,a,tool,position,rows.Length);
            else if(name=="develop_deposit" && kind=="buyout_available_construction")CheckExtractor(c);
            else if(name=="city_buyout" && IsDirectPeopleBuilding(c))CheckDirectPeopleBuilding(c,a,tool,position,rows.Length);
            else if(name=="city_buyout" && IsAvailablePopulationDistrict(c))CheckAvailablePopulationDistrict(c,a,tool,position,rows.Length);
            else if(name=="city_buyout" && kind=="buyout_available_construction" && p.P("review").Known() &&
                p.S("currency")=="Money" && p.S("constructibleName")=="Extension_Base_Luxury")
                CheckReviewedCityExtractor(c,a,tool,position,rows.Length);
            else if(name=="city_buyout" && DirectMoneyCandidate(c))CheckDirectMoney(c,a,tool,position,rows.Length);
            else if(name=="city_buyout" && kind is "buyout_construction" or "buyout_available_construction")CheckPurchase(c,tool,a,position,rows.Length);
            else if(kind=="ack_battle_aftermath")CheckDismissal(c);
            else if(name=="map_ping" && kind=="acknowledge_map_ping" && native=="OrderAcknowledgePing")CheckPingAcknowledgement(c,tool);
            else if(name=="siege_command" && kind=="manage_siege" || name=="battle_command" && kind=="retreat_battle")
                CheckSiegeOrRetreat(c);
            else if(name=="battle_command" && EndUnitOperation(c))CheckUnitEnd(c,a,tool,position,rows.Length);
            else if(name=="battle_command")CheckBattle(c,primary.Known()?primary:a,tool.P("Delivery").Known());
            else if(kind=="adjust_workplace_population" && name=="city_workers" && native=="OrderMoveWorkplacePopulation")
                CheckWorkers(c,primary,tool);
            else if(kind=="set_assignment_policy" && native=="OrderSetAssignmentPolicyExpert")CheckAssignment(c);
            else if(name=="use_affinity" && kind=="use_affinity_ability" && p.S("ability") is BuilderMode or ScientistMode)CheckMode(c);
            else if(name=="use_affinity" && kind=="use_affinity_ability" && p.S("ability")==CulturalBlitz)CheckBlitz(c);
            else if(name=="use_affinity" && kind=="use_affinity_ability" && p.S("ability")==MigrationId)CheckMigration(c);
            else if(rows.Length==1 && name=="use_affinity" && AnnexCase(c))
                CheckAnnex(c,a,tool,befores[0],afters[0]);
            else if(name=="army_cursor_order" && CursorRule(c))CheckCursorMove(c,tool);
            else if(name=="army_cursor_order" && SplitRequested(c))CheckSplitLeg(c,a,tool,position,rows.Length);
            else if(name=="army_upkeep" && ForestStartRule(c))CheckForestStart(c,tool);
            else if(name=="army_upkeep" && StartRaidRule(c))CheckStationaryRaid(c,tool);
            else if(name=="army_upkeep" && JoinedShape(c))CheckJoined(c,tool);
            else if(name=="army_upkeep" && kind=="further_actions")CheckContinuation(c,tool);
            else if(name=="army_upkeep" && kind=="heal_units" && native=="OrderHealUnits")CheckArmyHeal(c);
            else if(name=="army_upkeep" && kind=="disband_units" && native=="OrderDisbandUnits" &&
                IsSingleDisband(c))CheckSingleDisband(c,tool,a,position,rows.Length);
            else if(name=="army_upkeep" && FullGroupDisband(c))CheckWholeDisband(c,tool);
            else if(name=="army_upkeep" && kind=="upgrade_units" && native=="OrderUpgradeUnits")CheckArmyUpgrade(c,tool);
            else if(name=="army_upkeep" && kind=="cancel_army_movement")CheckCancellation(c);
            else if(name=="auto_explore" && kind=="toggle_auto_explore")CheckExplore(c,tool);
            else if(name=="trade_buy" && kind=="trade_resource" && c.Args.S("op")=="reduce" && c.Args.I("count")==0)CheckClearedImport(c,tool);
            else if(name=="trade_buy" && kind=="trade_resource" && c.Args.S("op")=="buy" && c.Args.I("count")==1)CheckImport(c,tool);
            else if(name=="trade_buy" && kind=="trade_resource" && c.Args.S("op")=="buy" && c.Args.I("count")>1)CheckIncrease(c,tool);
            else if(name=="minor_action" && kind=="patronize_minor" && native=="OrderPatronizeMinorEmpire")
                CheckPatronage(c,tool);
            else if(name=="minor_action" && kind=="minor_treaty" && native=="OrderEnactTreatyMinorEmpire" &&
                p.S("replaces")!="")CheckMinorExchange(c);
            else if(name=="claim_wonder" && kind=="claim_wonder")CheckReservation(c);
            else if(name=="city_admin" && kind==ReleaseWonder && native==ReleaseOrder)CheckReleasedClaim(c,a,tool,position,rows.Length);
            else if(name=="change_unit_spawn_position" && kind==name)CheckSpawn(c,a,tool,position,rows.Length);
            else if(name=="enact_civic" && kind=="activate_civic")CheckLaw(c,tool);
            else if(name=="repeal_civic" && kind=="cancel_civic")CheckRepeal(c,tool,befores[0]);
            else if(name=="pick_tenet" && kind=="choose_religious_tenet" && native=="OrderCreateFirstReligion")CheckFirstFaith(c);
            else if(name=="pick_tenet" && kind=="choose_religious_tenet" && native=="OrderChooseNextTenet")CheckNextFaith(c,tool);
            else if(name=="adopt_religion" && kind=="change_state_religion" && native=="OrderChangeReligion")CheckAdoption(c);
            else if(name=="resolve_event" && kind=="resolve_osmosis_event" && native==AcceptedCivic &&
                p.S("decision")=="purchase" && CivicOffer(c))CheckLawAcceptance(c,a,tool,position,rows.Length);
            else if(name=="resolve_event" && kind=="resolve_osmosis_event" && native=="OrderDiscardCulturalOsmosisEvent" &&
                p.S("decision")=="discard" && CivicOffer(c))CheckPressure(c);
            else if(name=="resolve_event" && kind=="resolve_osmosis_event" && native=="OrderDiscardCulturalOsmosisEvent" &&
                p.S("decision")=="discard" && b.P("CultureAndCivics").List("ActiveOsmosisEvents").Any(k=>
                    k.S("PlayerEventId")==p.S("playerEventId") && k.S("OsmosisType")=="TechnologyForSale"))CheckScienceGrant(c);
            else if(name=="detach_territory" && kind=="detach_territory_from_city" && native=="OrderDetachTerritoryFromCity")
                CheckDetachment(c,tool);
            else if(rows.Length!=1 || name!="city_admin" || kind!="settlement_procession")
                CompareEffects(c,tool,befores[0]);
            if(name=="move_army" && kind=="move_army"){
                CheckMarch(c,tool);
                CheckMovePair(c,tool);
            }
            if(name=="found_outpost" && kind=="found_outpost")CheckFormerRoute(c,befores[0],afters[0]);
            independent=DirectResult(c,befores[0],afters[0],checks.Skip(start).ToArray(),a,tool);
            if(rows.Length==1 && kind=="buyout_construction" && replacementWires.ContainsKey(tool))
                NoteReplacement(c,tool,a,befores[0],afters[0],independent,checks.Skip(start).ToArray());
            if(rows.Length==1 && name=="upgrade_outpost" && kind=="evolve_outpost_to_city")
                NoteUpgradeFaith(c,tool,a,independent,checks.Skip(start).ToArray());
            if(name=="research_queue" && kind is ("move_technology" or "enqueue_technology"))
                scienceChain=ScienceChildStep(scienceChain,c,a,tool,befores[0],afters[0],position,rows.Length);
            if(position==rows.Length-1 && kind is ("move_technology" or "enqueue_technology" or "move_army"))
                NoteQueueRecipient(c,tool,independent,rows.Length,checks.Skip(start).ToArray(),scienceChain);
            if(rows.Length==1 && name=="city_admin" && kind=="settlement_procession")
                independent=WithProcessionReading(c,a,tool,befores[0],windowReceiver,independent);
            if(windowReceiver>0 && rows.Length==1 && independent.Evidence=="NoScopedSimulationPair" &&
                c.Kind is "trade_resource" or "set_assignment_policy")
                ObserveTradePolicyWindow(c,a,tool,befores[0],afters[0],checks.Skip(start).ToArray(),independent,windowReceiver);
            if(window!=null && name=="move_army" && kind=="move_army" && rows.Length==1)
                KeepArrival(window,c,tool,a,befores[0],afters[0],independent,start);
            if(SplitRequested(c) && independent.State=="InTransit")QueueSplitObservations(c,a,tool,afters[0],independent);
            if(rows.Length==1 && name=="army_upkeep" && kind=="further_actions")
                NoteSitePlayerStep(a,tool,c,independent);
            if(name=="battle_command" && kind=="retreat_battle" && independent.Evidence=="NoRetainedContender")
                independent=WithClosedWithdrawal(c,a,tool,position,rows.Length,befores[0],afters[0],start,independent);
            if(rows.Length==1 && kind is ("retreat_battle" or "ack_battle_aftermath"))
                ObserveExitPin(c,a,tool,independent,windowReceiver,wakeNext);
            if(name=="move_army" && kind=="move_army"){
                NoteArrivalMarker(c,tool,independent,start);
                RecordTransit(c,a,tool,independent,start);
            }
            if(rows.Length==1 && kind is "move_technology" or "remove_technology_at" or "further_actions")
                ObserveResearchAction(c,tool,independent,checks.Skip(start).ToArray());
            if(name=="army_upkeep" && kind=="goto_and_join_battle" && rows.Length==1)
                RecordDeploymentJoin(a,tool,c,independent);
            if(name=="attack" && kind=="create_battle" && rows.Length==1)
                independent=RecordFieldOpening(a,tool,c,independent);
            if(rows.Length==1 && kind is ("goto_and_create_battle" or "confirm_battle"))
                NoteApproachLeg(c,a,tool,independent,windowReceiver);
            if(rows.Length==1 && index.Length==2 && battleTicketReceivers.TryGetValue(tool,out var recipient) &&
               b.P("Meta").S("GameId")==game && b.P("Meta").S("LoadId")==load &&
               BattleTicketArchive(c,a,tool,BattleTicketActionChecks(checks,start,ticketOpening,ticketResumed),recipient.Progress) &&
               tools.Count(x=>x.S("ReceiptId").Same(receipt))==1 && orders.Count(x=>x.S("ReceiptId").Same(receipt))==1 &&
               BusyPathClock(tool,a,befores[0],afters[0],recipient.Echo))
                battleTicketSuffixes.Add((recipient.Echo.Issued,recipient.Echo.Received,kind,recipient.Progress));
            if(position==rows.Length-1 && c.Kind=="enqueue_construction" &&
                directByView.TryGetValue(afters[0].S("Sha256"),out var projection) &&
                AttachedAlert(c,tool,projection.Actual) is {} attached)returnedNotices.Add(attached);
            }finally{RecordOutcome(a,tool,position,start,delivery,body,independent);}
        }
    }
    sealed record ActionWitness(int T,int Seat,int Phase,int Round,int Frame,string Kind,string Order,
        J Parameters,J Args,J Before,J After,string Body,string? Delivery){
        public J Primary {get;init;}
        public int ExactReceiver {get;init;}
    }
}
