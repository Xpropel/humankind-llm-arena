using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Observation of a rewrite, not a second path through CheckExpiredView or CompareActions.
    sealed record WakePage(int Turn,int Seat,int Phase,int Round,int Sent,int Received,string Selector,
        int InputFrame,long InputObservation,int RetiredFrame,long RetiredObservation,int NextFrame,long NextObservation,
        int PresentedChars,int ReconstructedChars,int CommandChars,int FooterChars)
    {
        public string ReceivedForm=>"Superseded";
        public bool OriginalBodyReceived=>false;
        public bool ReconstructedOriginalDigestMatches=>true;
        public int ChangedRoundControls=>1;
        public int RendererCRLFChars=>2;
    }
    readonly List<WakePage> wakePages=[];
    object WakeHistoryReport(){
        bool Bound(int n)=>transitProviders.Contains(n) && calls.Where(c=>c.I("CallSequence")==n).ToArray() is [var c] && SignPassage(c);
        var rows=wakePages.Where(x=>wakePages.Count(y=>y.Sent==x.Sent || y.Received==x.Received)==1 &&
            Bound(x.Sent) && Bound(x.Received)).OrderBy(x=>x.Sent).ToArray();
        return new{DiagnosticOnly=true,FullBodyCredit=0,CurrentPanelCredit=0,FeedbackCredit=0,TargetCredit=0,ScoreCredit=0,
            Scope="Next same-seat WakeUp request contained the historical rendering. Original digest recovered by inversion only.",
            Rows=rows};
    }

    void NoteWakeHistory(J c,J next,J sent,J received,J[] batch,J[] following,HashSet<string> repeated){
        if(live || preparation || c.S("PhaseKind")!="WakeUp" || batch.Length!=2 ||
           batch[0].S("ToolName")!="view_panel" || batch[1].S("ToolName")!="battle_command")return;
        int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),p=c.I("SubPhaseIndex");
        string id=batch[1].S("ToolCallId"),ticket=batch[1].S("ReceiptId");
        if(calls.Any(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>c.I("CallSequence") && x.I("CallSequence")<next.I("CallSequence")) ||
           batch.Concat(following).Any(x=>repeated.Contains(x.S("ToolCallId"))) ||
           !QueueReceiptKey(ticket) || tools.Count(x=>x.S("ReceiptId").Same(ticket))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(ticket) || x.S("ActionId")==id || x.S("ToolCallId")==id)!=1 ||
           orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.I("SubPhaseIndex")==p).ToArray() is not [var order] ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[ticket].ToArray() is not [var sidecar] ||
           !AlignExecution(order,sidecar.row,0,1,out _))return;
        // Only the segment emitted by this provider call. Other phases can reuse the same round.
        int start=checks.FindLastIndex(x=>x.Stage=="ToolBatch");
        if(start<0)return;
        var slice=checks.Skip(start).Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        var cfg=m.P("RedactedConfig");
        var row=ReadWakePage(c,next,sent,received,batch,following,order,game,load,
            cfg.I("PlayerRoundsPerTurn"),cfg.I("TacticalWakeUpRounds"));
        if(row!=null && WakeChecks(slice,row))wakePages.Add(row);
    }

    static bool WakeChecks(Check[] slice,WakePage page){
        bool One(string stage,string key,int frame,string status)=>slice.Where(x=>x.Stage==stage && x.Key==key).ToArray()
            is [var one] && one.Frame==frame && one.Status==status;
        return One("ToolBatch","OneToOne",-1,"Match") && One("HistoricalPanel","RetiredAt",page.InputFrame,"UnverifiedRetirement") &&
            One("WholeFeedbackBody","view_panel",page.InputFrame,"Mismatch") &&
            One("WholeFeedbackBody","battle_command",page.RetiredFrame,"Match") &&
            One("ActionFrames","battle_tactical",page.RetiredFrame,"Match") &&
            One("ExecutionPair","battle_tactical",page.RetiredFrame,"Match") &&
            One("OrderReceipt","battle_tactical.Execution",page.RetiredFrame,"Match") &&
            new[]{"ChosenTool","FeedbackInRequest","ArgumentSchema"}.All(stage=>
                slice.Where(x=>x.Stage==stage).ToArray() is [{Key:"view_panel",Status:"Match"},{Key:"battle_command",Status:"Match"}]);
    }

    static WakePage? ReadWakePage(J c,J next,J sent,J received,J[] batch,J[] following,J order,
        string server,string session,int rounds,int limit){
        int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),p=c.I("SubPhaseIndex");
        int a=c.I("CallSequence"),b=next.I("CallSequence"),stride=Math.Max(20,Math.Max(rounds,limit));
        bool Scope(J k,int n)=>Valid(k) && k.I("Turn")==t && k.I("EmpireIndex")==e && k.I("Round")==n &&
            k.I("SubPhase")==p && k.I("SubPhaseIndex")==p && k.S("PhaseKind")=="WakeUp" && k.I("CommandCount")==1 &&
            k.I("CallIndexWithinTurn")==(p-1L)*stride+n;
        bool Group(J k,J doc,J[] rows){
            if(!CivicPanelMenu(k,doc,out var menu))return false;
            var hashes=k.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
            return OneToOne(rows,hashes) && !rows.Where((x,i)=>!UniqueKeys(x) || x.I("ProviderCallSequence")!=k.I("CallSequence") ||
                !Binds(x,t,e,k.I("Round"),hashes,menu) || !hashes[i].Same(ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))).Any();
        }
        if(t<1 || e is <0 or >3 || p<2 || rounds is <1 or >100 || limit is <1 or >40 || r<1 || r>=limit ||
           a<=0 || b<=a || string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(session) || !Scope(c,r) || !Scope(next,r+1) ||
           c.S("ServedModel")!=next.S("ServedModel") || batch is not [var panel,var command] || following.Length is <2 or >64 ||
           !Group(c,sent,batch) || !Group(next,received,following) || !SameMapEchoBlock(received,batch) ||
           batch.Concat(following).Select(x=>x.S("ToolCallId")).Distinct().Count()!=batch.Length+following.Length ||
           panel.S("ToolName")!="view_panel" || panel.S("TargetKey")!="military" || panel.P("ReceiptId").ValueKind!=JsonValueKind.Null ||
           panel.P("Observation").ValueKind!=JsonValueKind.Null || command.S("ToolName")!="battle_command" || !QueueReceiptKey(command.S("ReceiptId")) ||
           following[0].S("ToolName")!="view_panel" || following[0].I("OrderRows")!=0 || following[0].P("Delivery").I("Schema")!=1 ||
           following.Where(x=>x.I("OrderRows")>0).ToArray() is not [var later] ||
           later.S("ToolName")!="battle_command" || later.I("OrderRows")!=1 || later.P("Delivery").I("Schema")!=1)return null;
        var proof=panel.P("Delivery");var anchor=command.P("Delivery");
        if(CivicPanelClock(proof,"Input") is not {} at || CivicPanelClock(proof,"Returned")!=at ||
           CivicPanelClock(anchor,"Input")!=at || CivicPanelClock(anchor,"Returned") is not {} post ||
           CivicPanelClock(following[0].P("Delivery"),"Input") is not {} resumed ||
           CivicPanelClock(following[0].P("Delivery"),"Returned")!=resumed || CivicPanelClock(later.P("Delivery"),"Input")!=resumed ||
           at.Frame>=post.Frame || post.Frame>=resumed.Frame || at.Time>=post.Time || post.Time>=resumed.Time ||
           at.Observation>=post.Observation || post.Observation>=resumed.Observation)return null;
        bool Context(J tool,int frame){
            var obs=tool.P("Observation");
            return obs.S("GameId")==server && obs.S("LoadId")==session && obs.I("Turn")==t && obs.I("EmpireIndex")==e &&
                obs.I("InputFrame")==frame && obs.I("ReturnedFrame")==tool.P("Delivery").I("ReturnedFrame") &&
                obs.List("ActionIds").ToArray() is [var action] && action.ValueKind==JsonValueKind.String && action.Value()==tool.S("ToolCallId");
        }
        var msgs=received.List("messages").ToArray();
        if(!Context(command,at.Frame) || !Context(later,resumed.Frame) || msgs.Length<3 || msgs[^3].S("role")!="assistant" ||
           !PreservedControlLabels(sent,msgs[..^3],t,e,at.Frame,out bool expired) || !expired ||
           msgs[^3].List("tool_calls").ToArray() is not {Length:2} echo)return null;
        for(int i=0;i<2;i++){
            var x=batch[i];var d=x.P("Delivery");var m=msgs[msgs.Length-2+i];string id=x.S("ToolCallId");
            if(!TypedEcho(echo[i],x) || m.S("role")!="tool" || m.S("tool_call_id")!=id || m.P("name").Known() && m.S("name")!=x.S("ToolName") ||
               msgs.Count(y=>y.S("role")=="tool" && y.S("tool_call_id")==id)!=1 ||
               sent.List("messages").Any(y=>y.S("tool_call_id")==id || y.List("tool_calls").Any(z=>z.S("id")==id)) ||
               !x.B("Succeeded") || x.I("OrderRows")!=i || x.I("VerifiedActions")!=i || x.S("ErrorCode")!="" ||
               x.P("PendingVerification").ValueKind!=JsonValueKind.False || x.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
               d.I("Schema")!=1 || !UpperDigest(d.S("BodySha256")) || d.P("PanelAlert").Known() || d.P("ReadAlert").Known() ||
               d.P("MovementAlert").Known() || d.P("OrderText").Known())return null;
        }
        J args,act;
        try{args=Parse(panel.S("ArgumentsJson"));act=Parse(command.S("ArgumentsJson"));}catch(JsonException){return null;}
        string battle=act.P("battleId").Value(),baseKey="battle:"+battle,target=args.S("targetId");
        var parameters=order.P("Parameters");
        if(!WholeObject(args,2) || args.S("tab")!="military" || !PositiveId(battle) || target!=baseKey && target!=baseKey+":roster" ||
           !UniqueKeys(act) || act.S("action")!="attack_unit" || !AttemptIds(order,command,p,0,1) ||
           order.S("ActionId")!=command.S("ToolCallId") || order.S("ActionType")!="battle_tactical" ||
           order.S("OrderType")!="OrderBattleAttack" || order.S("PhaseKind")!="WakeUp" || order.I("SubPhase")!=(p-1L)*20+r ||
           !SuccessfulOrder(order) || order.S("Outcome")!="Applied" || parameters.S("battleGuid")!=battle ||
           parameters.S("operation")!="attack_unit" || parameters.S("phase")!="ContenderRound" ||
           !PositiveId(parameters.S("battleUnitGuid")) || parameters.S("battleUnitGuid")!=act.P("battleUnitId").Value())return null;
        string text=msgs[^2].S("content"),last=msgs[^1].S("content");
        if(!WakeRoundText(panel,text,t,e,r,at.Frame,post.Frame,battle) ||
           VerifiedBody(anchor,last) is not {} core || order.S("VerificationMessage")=="" ||
           core!="SUCCESS: "+order.S("VerificationMessage") || core!=core.TrimEnd() ||
           !WakeRoundClock(t,e,r+1,limit,post.Frame,battle,last[core.Length..]))return null;
        return new(t,e,p,r,a,b,target==baseKey?"Battle":"Roster",at.Frame,at.Observation,post.Frame,post.Observation,
            resumed.Frame,resumed.Observation,text.Length,proof.I("BodyChars"),core.Length,last.Length-core.Length);
    }

    static bool WakeRoundText(J panel,string text,int t,int e,int r,int frame,int retired,string battle){
        var proof=panel.P("Delivery");
        if(text.Length is <3 or >1000000 || !text.EndsWith("\r\n",StringComparison.Ordinal) || char.IsWhiteSpace(text[^3]) ||
           VerifiedBody(proof,text)!=null || !ReverseOldPanel(proof,text[..^2],t,e,r+1,retired,out var old) ||
           PanelAnswer(panel,old,out var clean)!="AsRecorded" || clean!=old)return false;
        const string from="You can end this side's round directly with",to="Previous round control was";
        string label=$"[Player view T{t} E{e} F{frame}]\n";
        string head=$"[Superseded T{t} E{e} F{frame}. Historical observation only. Use the current controls at F{retired}, or refresh before acting.]\n";
        string line=from+$" battle_command(battleId=\"{battle}\",action=\"end_round\").";
        if(!old.StartsWith(label+"[Panel page 1/1]\n",StringComparison.Ordinal) ||
           old.Split("[Panel page ",StringSplitOptions.None).Length!=2 || old.Split(from,StringSplitOptions.None).Length!=2 ||
           old.Contains(to,StringComparison.Ordinal) || !old.Replace("\r\n","\n").Split('\n').Contains(line))return false;
        // Forward image allows exactly these two rewrites, regardless of what the general inverse can decode.
        return head+old[label.Length..].Replace(from,to,StringComparison.Ordinal)+"\r\n"==text;
    }

    static bool WakeRoundClock(int t,int e,int response,int limit,int f,string battle,string tail){
        int remaining=limit-response+1;
        // No short decision expansion, input advisory or other tail is reconstructed here.
        return remaining is 3 or 4 && tail==
            $"\n\n[T{t} E{e} reply response {response}/{limit}] {remaining} response(s) left including this one."+
            $" Tactical instructions from frames before T{t} E{e} F{f} have expired. Check current controls before acting."+
            $" Your observed decisions at frame {f}: ActiveBattle {battle}.\n"+
            $"Manual input for E{e} at T{t} F{f}. Instant resolution and AI delegation are disabled.\n"+
            $"battleId={battle}, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:{battle}\"). "+
            "Use end_round to finish this phase."+
            (remaining==3?" Your private notes do not close decisions or submit end_turn.":"");
    }
}
