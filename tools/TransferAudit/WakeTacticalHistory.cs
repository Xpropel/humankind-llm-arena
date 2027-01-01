using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Deliberately separate from wakeDeliveries, feedback checks and the native scorecard.
    sealed record TacticalBoundary(int Turn,int Seat,int Phase,int Round,int Source,int? Next,int? NextPhase,
        string Action,int? Frame,string Status,string OriginalTacticalBody,string EarlierRound,string EarlierTactic,
        string ReceiverScope);
    sealed record BoundTacticalSlot(TacticalEdge Edge,string Receipt,string Vm,DateTimeOffset Logged,
        int FirstIndex,int LastIndex,string FirstHash,string LastHash);
    const string TacticId="PreviousTacticalReceiptId",ExitId="PreviousRoundReceiptId";
    const string TacticTag="[Earlier own tactic",ExitTag="[Earlier battle result";

    bool TacticalPassage(J c,J doc,J[] group,out RetiredStamp mark,out DateTimeOffset finished)
    {
        mark=default;finished=default;
        int t=c.I("Turn"),e=c.I("EmpireIndex"),seq=c.I("CallSequence"),r=c.I("Round"),phase=c.I("SubPhaseIndex");
        var h=c.P("DecisionView");
        if(group.Length==0 || !DecisionKeys(c) || c.EnumerateObject().Count(DecisionName)!=1 ||
           phase<2 || t<1 || e is <0 or >3 || c.I("Attempts")!=1 || !DecisionRequest(c,seq,t,e) ||
           h.I("Turn")!=t || h.I("Seat")!=e || DecisionPoint(h) is not {} stamp ||
           DecisionUtc(c,"TimestampUtc") is not {} done || !SupersededBeforeRequest(stamp.Time,c) ||
           !DecisionOrder(c,seq,t,e,stamp,done) || !DecisionKeys(doc) || !UniqueKeys(doc) ||
           !Digest(doc.GetRawText()).Same(c.S("RequestSha256")) || !CivicPanelMenu(c,doc,out var menu) ||
           !menu.Contains("battle_command"))return false;
        var hashes=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(!OneToOne(group,hashes))return false;
        for(int i=0;i<group.Length;i++){
            var tool=group[i];var obs=tool.P("Observation");
            if(!DecisionKeys(tool) || !UniqueKeys(tool) || tool.I("ProviderCallSequence")!=seq ||
               !Binds(tool,t,e,r,hashes,menu) || !hashes[i].Same(ToolDigest(tool.S("ToolCallId"),tool.S("ToolName"),tool.S("ArgumentsJson"))) ||
               tool.P("PhaseKind").Known() && tool.S("PhaseKind")!="WakeUp" ||
               tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=phase ||
               obs.Known() && (!DecisionKeys(obs) || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
                   obs.I("EmpireIndex")!=e || obs.I("Turn")!=t))return false;
        }
        mark=stamp;finished=done;return true;
    }

    // Only use the exact check range already attached to this action. Other wake
    // phases routinely reuse local round numbers and sometimes share a frame.
    bool TacticalEffects(Outcome item,TacticalEdge edge)
    {
        if(item.Acknowledged!="Match" || item.State!="Match" || item.Action!="battle_tactical" || item.Tool!="battle_command" ||
           item.Ordinal!=0 || item.Turn!=edge.Turn || item.Seat!=edge.Seat || item.Round!=edge.Round ||
           item.InputFrame!=edge.Start.Frame || item.Frame!=edge.End.Frame || item.Returned!=item.Receipt ||
           item.Returned!=(edge.Operation=="end_round"?"WakeBoundary":live?"Pending":"NoFollowingRequest") ||
           !queueOrderRanges.TryGetValue(item,out var range))return false;
        var slice=checks.GetRange(range.Start,range.End-range.Start);
        bool Has(string stage,string key,int frame)=>slice.Where(x=>x.Stage==stage && x.Key==key).ToArray() is [var hit] &&
            hit.Status=="Match" && hit.Turn==item.Turn && hit.Seat==item.Seat && hit.Frame==frame && hit.Round==item.Round;
        string[] facts=edge.Operation switch{
            "end_round"=>["Intent","OwnSide","Manual","PhaseBound","RoundRelease","Counter"],
            "move_unit"=>["Intent","OwnSide","Manual","PhaseBound","Target","MatchedUnit","Identity","From","Destination","Event"],
            _=>["Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent",
                "SingleReceipt","Selection","NativeEvent","Counts","Damage","Origin"]};
        return Has("ActionFrames",item.Action,item.Frame) && Has("ExecutionPair",item.Action,item.Frame) &&
            Has("OrderReceipt",item.Action,-1) && Has("OrderReceipt",item.Action+".Execution",item.Frame) &&
            facts.All(k=>Has("GameEffect",edge.Operation+"."+k,item.Frame)) &&
            (edge.Operation!="move_unit" || Has("NativeMoveEvent","move_unit.Attribution",item.Frame));
    }

    BoundTacticalSlot? TacticalSlot(J c,J tool,J row,string? first,RetiredStamp lower,DateTimeOffset time,bool typed)
    {
        string ticket=tool.S("ReceiptId"),key=tool.S("ToolCallId");
        int t=c.I("Turn"),e=c.I("EmpireIndex"),p=c.I("SubPhaseIndex"),r=c.I("Round");
        var d=tool.P("Delivery");var obs=tool.P("Observation");
        if(key.Length is <1 or >160 || key.Any(ch=>!char.IsAsciiLetterOrDigit(ch) && ch is not ('_' or '-')) ||
           tools.Count(x=>x.S("ToolCallId")==key || x.S("ReceiptId").Same(ticket))!=1 || !QueueReceiptKey(ticket) ||
           tool.S("ToolName")!="battle_command" || tool.P("IsEndTurnGate").ValueKind!=K.False ||
           tool.P("PendingVerification").ValueKind!=K.False || !tool.B("Succeeded") || tool.S("ErrorCode")!="" ||
           tool.I("VerifiedActions")!=1 || !AttemptIds(row,tool,p,0,1) || !DecisionKeys(row) ||
           row.S("ActionId")!=key || row.S("PhaseKind")!="WakeUp" || row.I("SubPhase")!=(p-1L)*20+r ||
           row.S("Outcome")!="Applied" || row.S("ActionType")!="battle_tactical" || !SuccessfulOrder(row) ||
           orders.Count(x=>x.S("ToolCallId")==key || x.S("ActionId")==key || x.S("ReceiptId").Same(ticket))!=1 ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[ticket].ToArray() is not [var sidecar] ||
           !AlignExecution(row,sidecar.row,0,1,out var raw) || !byAction.TryGetValue((t,e,key),out var list) ||
           list is not [var item] || item.Sequence!=c.I("CallSequence") ||
           tacticalEdges.Where(x=>x.ActionId==key).ToArray() is not [var edge] || edge.Phase!=p ||
           !TacticalEffects(item,edge) || !WakeMoveArgs(tool,edge.Operation=="end_round"?2:5,out var args) ||
           args.S("action")!=edge.Operation || args.S("battleId")!=edge.Battle || !DecisionKeys(d) ||
           d.I("Schema")!=1 || !UpperDigest(d.S("BodySha256")) || d.P("TurnAlert").Known() || d.P("ReadAlert").Known() ||
           d.P("OrderText").Known() || d.P("PanelAlert").Known() || d.P("MovementAlert").Known() ||
           d.P("PassiveBattleWaitEnded").Known() || !DecisionKeys(obs) ||
           obs.List("ActionIds").ToArray() is not [var id] || id.ValueKind!=K.String || id.Value()!=key ||
           obs.I("InputFrame")!=item.InputFrame || obs.I("ReturnedFrame")!=item.Frame ||
           DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
           CivicPanelClock(d,"Input")!=edge.Start || CivicPanelClock(d,"Returned")!=edge.End ||
           !DecisionOrdered(lower,edge.Start) || lower!=edge.Start && edge.Start.Time<time ||
           DecisionUtc(row,"TimestampUtc") is not {} ordered || ordered<edge.End.Time || ordered<time ||
           DecisionUtc(tool,"TimestampUtc") is not {} logged || logged<ordered)return null;
        if(typed){
            // Only the second slot can reuse the preceding post page. The
            // first input must follow the decision and the provider response.
            if(first==null || first==key){
                if(edge.Start.Observation<=lower.Observation || edge.Start.Time<=time)return null;
            }else if(edge.End.Time<=time || logged<=time)return null;
            // The host requires a new native event for a tactical reminder.
            if(edge.Operation!="end_round" &&
               raw.P(edge.Operation=="move_unit"?"ObservedBattleMove":"ObservedTargetImpact")
                   .I("ObservedAtFrame")<=edge.Start.Frame)return null;
        }
        var pages=views.Where(v=>v.I("Turn")==t && v.I("Seat")==e && v.S("ActionId")==key).ToArray();
        bool Page(J page,string stage,RetiredStamp stamp)=>page.S("ActionType")==item.Action && page.S("ToolName")==item.Tool &&
            page.S("Stage")==stage && page.I("SandboxFrame")==stamp.Frame && page.I("Seq")>0 &&
            page.S("Sha256").Length==64 && page.S("Sha256").All(char.IsAsciiHexDigit) &&
            EchoedProjectClock(page,stamp.Observation,stamp.Time);
        if(pages is not [var a,var z] || !Page(a,"pre_action",edge.Start) || !Page(z,"post_settle",edge.End) ||
           a.I("Seq")>=z.I("Seq") || a.S("Sha256").Same(z.S("Sha256")))return null;
        string vm=raw.S("VerificationMessage");
        string issue=TacticalIssue(edge,vm,first);
        if(VerifiedBody(d,issue)!=issue)return null;
        return new(edge,ticket,vm,logged,a.I("Seq"),z.I("Seq"),a.S("Sha256"),z.S("Sha256"));
    }

    static string TacticalField(string name)=>name.Trim().Replace("_","").Replace("-","");
    static bool TacticalClaim(string name)
    {
        string key=TacticalField(name);
        return key.StartsWith("Previous",StringComparison.OrdinalIgnoreCase) &&
            (key.EndsWith("ReceiptId",StringComparison.OrdinalIgnoreCase) ||
             key.EndsWith("ReceiptIds",StringComparison.OrdinalIgnoreCase));
    }
    int TacticalUses(string ticket)=>calls.Where(c=>c.ValueKind==K.Object).Sum(c=>c.EnumerateObject().Where(k=>TacticalClaim(k.Name)).Sum(k=>
        k.Value.ValueKind==K.Array?k.Value.EnumerateArray().Count(v=>v.Value().Same(ticket)):
            k.Value.Value().Same(ticket)?1:0));

    string TacticalTail(J c,string user,BoundTacticalSlot last,BoundTacticalSlot? release)
    {
        bool typed=c.P(TacticId).ValueKind!=K.Undefined;
        bool old=c.P(ExitId).Known();
        bool Exact(string field,BoundTacticalSlot slot)=>c.S(field)==slot.Receipt && TacticalUses(slot.Receipt)==1;
        if(c.EnumerateObject().Any(k=>TacticalClaim(k.Name) && k.Name is not (ExitId or TacticId) &&
              (k.Value.Known() || k.Name is not ("PreviousQueueReceiptId" or "PreviousAgreementReceiptIds"))) ||
           user.Contains("[Earlier agreement result",StringComparison.OrdinalIgnoreCase) ||
           user.Contains("[Earlier queue result",StringComparison.OrdinalIgnoreCase) ||
           (typed?!Exact(TacticId,last):TacticalUses(last.Receipt)!=0) ||
           (old?release==null || !Exact(ExitId,release):release!=null && TacticalUses(release.Receipt)!=0) ||
           typed && release!=null && !old)return "UnboundHistory";
        string tail=typed?"\n"+last.Edge.History+"\n":"";
        if(old)tail+="\n"+release!.Edge.History+"\n";
        // An existing short-session round reminder can omit its final LF. The
        // new tactic channel never does. No arbitrary suffix or trimming here.
        if(old && !typed && m.P("RedactedConfig").I("TacticalWakeUpRounds") is 1 or 2 &&
           user.EndsWith(tail[..^1],StringComparison.Ordinal))tail=tail[..^1];
        if(!user.EndsWith(tail,StringComparison.Ordinal) || user.Length<=tail.Length)return "UnboundHistory";
        string prefix=user[..(user.Length-tail.Length)];
        if(prefix.Contains(TacticTag,StringComparison.OrdinalIgnoreCase) || prefix.Contains(ExitTag,StringComparison.OrdinalIgnoreCase) ||
           string.IsNullOrWhiteSpace(prefix))return "UnboundHistory";
        return typed?"BoundTacticalHistory":old?"EarlierRoundOnly":"NoTacticalHistory";
    }

    TacticalBoundary InspectTacticalBoundary(J c,J[] group,string op,Func<J,J> request)
    {
        int t=c.I("Turn"),e=c.I("EmpireIndex"),p=c.I("SubPhaseIndex"),r=c.I("Round"),seq=c.I("CallSequence");
        var next=calls.Where(x=>x.I("CallSequence")>seq && x.I("EmpireIndex")==e)
                      .OrderBy(x=>x.I("CallSequence")).FirstOrDefault();
        int? frame=null;
        TacticalBoundary Row(string status,bool fresh=false,bool exit=false)=>new(t,e,p,r,seq,
            next.Known()?next.I("CallSequence"):null,next.Known()?next.I("SubPhaseIndex"):null,op,frame,status,
            fresh?"AbsentFromFreshRequest":"Unverified",
            exit?"Exact":fresh && status!="UnboundHistory"?"Absent":"Unverified",
            status=="BoundTacticalHistory"?"Exact":fresh && status!="UnboundHistory"?"Absent":"Unverified",
            fresh?"SameTrialSeat":"Unverified");
        string failure="UntrustedSource";
        try{
            var batch=orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("SubPhaseIndex")==p && x.I("Round")==r).ToArray();
            if(!Valid(c) || group.Length is <1 or >2 || group.Length!=batch.Length || c.I("CommandCount")!=group.Length ||
               group.Length==2 && op!="attack_unit" ||
               !TacticalPassage(c,request(c),group,out var start,out var done))return Row(failure);
            BoundTacticalSlot? exit=null;
            bool typed=next.I("Turn")==t && next.I("SubPhaseIndex")>p && next.I("Round")==1 &&
                next.P(TacticId).ValueKind==K.String;
            string? key=null;
            if(group.Length==2){
                key=group[0].S("ToolCallId");
                exit=TacticalSlot(c,group[0],batch[0],key,start,done,typed);
                if(exit==null || exit.Edge.Operation!="end_round")return Row(failure);
                start=exit.Edge.End;done=exit.Logged;
            }
            var last=TacticalSlot(c,group[^1],batch[^1],key,start,done,typed);
            if(last==null || last.Edge.Operation!=op || last.Edge.Battle==exit?.Edge.Battle ||
               exit!=null && (exit.Edge.Owner!=last.Edge.Owner || exit.LastIndex>=last.FirstIndex ||
                   exit.Edge.End!=last.Edge.Start || !exit.LastHash.Same(last.FirstHash)) ||
               decisionImages.Any(x=>x.Seat==e && x.Turn==t && x.Clock!=null && x.Owner.ToString()!=last.Edge.Owner))return Row(failure);
            frame=last.Edge.End.Frame;
            if(!next.Known())return Row(live?"OpenHorizon":"NoSuccessor");
            if(next.I("Turn")>t)return Row("NoSameTurnSuccessor");
            if(!Valid(next) || next.I("SubPhaseIndex")==p)return Row("Interrupted");
            failure="UntrustedReceiver";
            int n=next.I("CallSequence");
            if(next.I("Turn")!=t || next.I("Round")!=1 || next.I("SubPhaseIndex")<=p ||
               calls.Any(k=>k.I("CallSequence")>seq && k.I("CallSequence")<n && k.I("EmpireIndex") is <0 or >3) ||
               c.S("ServedModel")!=next.S("ServedModel") || next.S("RequestSha256").Same(c.S("RequestSha256")) ||
               !SupersededBeforeRequest(last.Logged,next))return Row(failure);
            var received=request(next);
            var follow=tools.Where(k=>k.I("ProviderCallSequence")==n).ToArray();
            if(!TacticalPassage(next,received,follow,out var resumed,out _) || !DecisionOrdered(last.Edge.End,resumed) ||
               typed && (resumed.Frame<=last.Edge.End.Frame || resumed.Observation<=last.Edge.End.Observation ||
                   resumed.Time<=last.Logged) ||
               received.List("messages").ToArray() is not [var system,var human] ||
               !PlainWireMessage(system,"system") || !PlainWireMessage(human,"user"))return Row(failure);
            string user=human.S("content"),sys=system.S("content");
            bool Leaked(BoundTacticalSlot slot)=>user.Contains(slot.Vm,StringComparison.Ordinal) ||
                sys.Contains(slot.Vm,StringComparison.Ordinal) || user.Contains(slot.Receipt,StringComparison.OrdinalIgnoreCase) ||
                sys.Contains(slot.Receipt,StringComparison.OrdinalIgnoreCase);
            if(Leaked(last) || exit!=null && Leaked(exit) || sys.Contains(TacticTag,StringComparison.OrdinalIgnoreCase) ||
               sys.Contains(ExitTag,StringComparison.OrdinalIgnoreCase))return Row("UnexpectedContent");
            var result=TacticalTail(next,user,last,exit);
            bool shown=exit!=null && result is ("EarlierRoundOnly" or "BoundTacticalHistory");
            if(shown && VerifyExit(group[0],next,exit!.Edge.History,user)!="Match")result="UnboundHistory";
            return Row(result,true,shown && result!="UnboundHistory");
        }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or OverflowException or
                                     FormatException or IOException or InvalidDataException or UnauthorizedAccessException){
            return Row(failure);
        }
    }

    object WakeTacticalReport(Func<J,J> request)
    {
        var rows=new List<TacticalBoundary>();
        var groups=tools.ToLookup(x=>x.I("ProviderCallSequence"));
        foreach(var c in calls.Where(x=>x.S("PhaseKind")=="WakeUp" && x.I("SubPhaseIndex")>1)
                              .OrderBy(x=>x.I("CallSequence"))){
            var group=groups[c.I("CallSequence")].ToArray();
            if(group.Length==0 || group[^1].S("ToolName")!="battle_command" ||
               !WakeMoveArgs(group[^1],5,out var pick) || pick.S("action") is not ("attack_unit" or "move_unit") ||
               calls.Any(x=>x.I("Turn")==c.I("Turn") && x.I("EmpireIndex")==c.I("EmpireIndex") &&
                   x.I("SubPhaseIndex")==c.I("SubPhaseIndex") && x.I("CallSequence")>c.I("CallSequence") && Valid(x)))continue;
            rows.Add(InspectTacticalBoundary(c,group,pick.S("action"),request));
        }
        int unbound=calls.Count(c=>c.ValueKind==K.Object && c.EnumerateObject().Any(k=>TacticalField(k.Name).Same(TacticId)) &&
            !rows.Any(x=>x.Next==c.I("CallSequence") && x.Status=="BoundTacticalHistory"));
        return new{Schema=1,DiagnosticOnly=true,ScoreCredit=0,DeliveryCredit=0,NativeCredit=0,ExecutionCredit=0,
            ReceiverViewIndependentlyVerified=false,UnboundTacticalClaims=unbound,
            Scope="Terminal wake attacks or moves only. A fresh signed request may contain an exact historical cue. "+
                "SameTrialSeat binds the ledger and decision stamp, not an independent capture of the receiving view. "+
                "History is neither the original tool message nor evidence of current control or target state.",
            Counts=rows.GroupBy(x=>x.Status).ToDictionary(g=>g.Key,g=>g.Count()),Rows=rows};
    }
}
