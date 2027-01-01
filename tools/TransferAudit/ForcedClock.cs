using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // CompareMessages already verified the signed prefix. Reproduce a single
    // terminal tool's host text separately. Never mine the clock for order facts.
    WinReturn ForcedClockWindow(J source,J receiver,J sent,J next,J[] issued,J tool,J args,J result,string body,J prev)
    {
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),r=source.I("Round"),peer=args.I("empireId");
        int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
        int to=receiver.I("CallSequence");
        bool send=args.P("submit").ValueKind==K.True;
        var d=tool.P("Delivery");
        var digests=source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(issued.Length!=1 || !issued[0].Equals(tool) || !DecisionKeys(args) || !DecisionKeys(tool) ||
           !DecisionKeys(result) || !DecisionKeys(d) || !UniqueKeys(d) || !UpperDigest(d.S("BodySha256")) ||
           !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || tool.S("ErrorCode")!="" ||
           tool.P("PendingVerification").ValueKind!=K.False || tool.P("IsEndTurnGate").ValueKind!=K.False ||
           tool.P("PassiveBattleWaitEnded").Known() || body!=body.TrimEnd() ||
           !m.P("RedactedConfig").B("RequireManualBattles") || limit is <6 or >100 || r<2 || limit-r<4 ||
           peer<0 || peer==seat || (send ? !WholeObject(args,3) :
               !WholeObject(args,4) || args.P("submit").ValueKind!=K.False || args.S("territories")=="") ||
           !SupersededDecision(source,turn,seat,r,out var initial) ||
           !SupersededDecision(receiver,turn,seat,r+1,out var decision) ||
           source.S("RequestSha256")==receiver.S("RequestSha256") ||
           !CivicPanelMenu(source,sent,out var menu) || !CivicPanelMenu(receiver,next,out var later) ||
           !menu.SetEquals(later) || !later.Contains("end_turn") ||
           !OneToOne(issued,digests) || !Binds(tool,turn,seat,r,digests,menu) ||
           DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
           CivicPanelClock(d,"Input") is not {} input || CivicPanelClock(d,"Returned")!=decision ||
           !DecisionOrdered(initial,input) || !DecisionOrdered(input,decision) || input.Frame>=decision.Frame ||
           DecisionUtc(source,"TimestampUtc") is not {} done || done>=input.Time ||
           DecisionUtc(tool,"TimestampUtc") is not {} written || written<decision.Time ||
           !SupersededBeforeRequest(written,receiver))return default;

        var history=next.List("messages").ToArray();
        if(history.Length<3 || !CivicBatchEcho(source,issued,history) ||
           history.Count(row=>row.S("role")=="tool" && row.S("tool_call_id")==tool.S("ToolCallId"))!=1 ||
           !PreservedControlLabels(sent,history[..^2],turn,seat,initial.Frame,out bool expired) || !expired)
            return default;

        string stem=$"\n\n[T{turn} E{seat} turn response ";
        string Tick(int round,int frame)=>stem+$"{round}/{limit}] {limit-round+1} response(s) left including this one."+
            $" Tactical instructions from frames before T{turn} E{seat} F{frame} have expired. Check current controls before acting.";
        string Draft(int frame)=>$" Your observed decisions at frame {frame}: SurrenderDraft {peer}:Draft:force.";
        var prior=sent.List("messages").LastOrDefault();
        string previous=prior.S("content");
        string old=Tick(r,initial.Frame)+Draft(initial.Frame);
        if(prior.S("role")!="tool" || !previous.EndsWith(old,StringComparison.Ordinal) ||
           previous.IndexOf(stem,StringComparison.Ordinal)!=previous.Length-old.Length ||
           previous.LastIndexOf(stem,StringComparison.Ordinal)!=previous.Length-old.Length ||
           !WinPriorClock(source,prev,sent,history[..^2],initial,old))return default;

        int f=decision.Frame;
        string tail=Tick(r+1,f)+(send?
            $"\nAt T{turn} E{seat} F{f}, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.":Draft(f));
        return result.S("content")==body+tail && source.P("BudgetCheck").B("Enforced") &&
            DeniedClockBody(source,sent,tail)==tail ? new WinReturn(to,send?WinStep.Send:WinStep.Add) : default;
    }

    // Independently bind the tool hosting the previous counter. It establishes
    // a clock only. Never award an action or a receipt to this earlier batch.
    bool WinPriorClock(J source,J prev,J sent,J[] held,RetiredStamp initial,string tail)
    {
        int turn=source.I("Turn"),seat=source.I("EmpireIndex"),round=source.I("Round")-1;
        int from=source.I("CallSequence");
        if(round<2 || calls.Where(x=>x.I("Turn")==turn && x.I("EmpireIndex")==seat &&
           x.I("SubPhaseIndex")==1 && x.I("Round")==round).Take(2).ToArray() is not [var prior] ||
           !SignPassage(prior) || !SupersededDecision(prior,turn,seat,round,out var decision) ||
           prior.S("ServedModel")!=source.S("ServedModel"))return false;
        int seq=prior.I("CallSequence");
        if(seq>=from || !transitProviders.Contains(seq) ||
           calls.Any(c=>c.I("EmpireIndex")==seat && c.I("CallSequence")>seq && c.I("CallSequence")<from) ||
           tools.Where(x=>x.I("ProviderCallSequence")==seq).Take(2).ToArray() is not [var row])return false;
        var digests=prior.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray();
        var d=row.P("Delivery");
        if(!CivicPanelMenu(prior,prev,out var menu) || !prior.P("BudgetCheck").B("Enforced") ||
           DeniedClockBody(prior,prev,tail)!=tail ||
           !DecisionKeys(row) || !DecisionKeys(d) || !UniqueKeys(row) || !UpperDigest(d.S("BodySha256")) ||
           !OneToOne([row],digests) || !Binds(row,turn,seat,round,digests,menu) ||
           !row.B("Succeeded") || row.S("ErrorCode")!="" || row.P("IsEndTurnGate").ValueKind!=K.False ||
           row.P("PendingVerification").ValueKind!=K.False ||
           DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
           CivicPanelClock(d,"Input") is not {} input || CivicPanelClock(d,"Returned")!=initial ||
           !DecisionOrdered(decision,input) || !DecisionOrdered(input,initial) ||
           DecisionUtc(prior,"TimestampUtc") is not {} done || DecisionUtc(row,"TimestampUtc") is not {} logged ||
           logged<done || logged<initial.Time || !SupersededBeforeRequest(logged,source))return false;
        string id=row.S("ToolCallId");
        bool Bound(J[] messages)
        {
            if(!CivicBatchEcho(prior,[row],messages) ||
               messages.Where(x=>x.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).Count(x=>x.S("id")==id)!=1 ||
               messages.Count(x=>x.S("role")=="tool" &&
               x.S("tool_call_id")==id)!=1)return false;
            var last=messages[^1];
            string content=last.S("content");
            return DecisionKeys(last) && last.S("role")=="tool" && last.S("tool_call_id")==id &&
                (!last.P("name").Known() || last.S("name")==row.S("ToolName")) &&
                VerifiedBody(d,content) is {} body && body==body.TrimEnd() && content==body+tail;
        }
        var inputMessages=sent.List("messages").ToArray();
        return tools.Count(t=>t.I("Turn")==turn && t.I("EmpireIndex")==seat && t.S("ToolCallId")==id)==1 &&
            ContiguousToolResults(sent,[row],1) && Bound(inputMessages) && Bound(held) &&
            PreservedControlLabels(prev,inputMessages[..^2],turn,seat,decision.Frame,out bool present) && present &&
            EarlierWinPanel(prev,turn,seat,round,prior,initial,decision);
    }

    // Expiry on the previous counter requires an already sent panel from
    // before that batch. A read at the counter's own frame cannot explain it.
    bool EarlierWinPanel(J sent,int turn,int seat,int round,J prior,RetiredStamp initial,RetiredStamp previous)
    {
        int from=prior.I("CallSequence");
        var pages=sent.List("messages").Where(x=>x.S("role")=="tool" &&
            x.S("content").StartsWith("[Player view T",StringComparison.Ordinal)).ToArray();
        foreach(var page in pages){
            string id=page.S("tool_call_id");
            if(tools.Where(x=>x.I("Turn")==turn && x.I("EmpireIndex")==seat &&
               x.S("ToolCallId")==id).Take(2).ToArray() is not [var row] ||
               row.S("ToolName") is not ("view_panel" or "battle_preview") || row.I("OrderRows")!=0 ||
               row.I("VerifiedActions")!=0 || row.P("IsEndTurnGate").ValueKind!=K.False ||
               row.P("PendingVerification").ValueKind!=K.False || row.P("ReceiptId").Known() || row.P("Observation").Known() ||
               page.P("name").Known() && page.S("name")!=row.S("ToolName"))continue;
            int seq=row.I("ProviderCallSequence");
            string hash=ToolDigest(id,row.S("ToolName"),row.S("ArgumentsJson"));
            if(seq<=0 || seq>=from || row.I("Round")<1 || row.I("Round")>=round ||
               !transitProviders.Contains(seq) || calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is not [var issuer] ||
               !SignPassage(issuer) || !SupersededDecision(issuer,turn,seat,row.I("Round"),out var at) ||
               issuer.I("Turn")!=turn || issuer.I("EmpireIndex")!=seat ||
               issuer.I("SubPhaseIndex")!=1 || issuer.S("PhaseKind")!="Interactive" || issuer.I("Round")!=row.I("Round") ||
               issuer.List("ActiveTools").Count(x=>x.Value()==row.S("ToolName"))!=1 ||
               issuer.List("ReturnedToolDigests").Count(h=>h.Value().Same(hash))!=1)
                continue;
            if(row.S("ToolName")=="view_panel"){
                J args;
                try{args=Parse(row.S("ArgumentsJson"));}
                catch(JsonException){continue;}
                if(!DecisionKeys(args) || !args.S("tab").Equals("military",StringComparison.OrdinalIgnoreCase))continue;
            }
            var proof=row.P("Delivery");
            int frame=proof.I("InputFrame");
            if(frame>=0 && frame<initial.Frame && proof.I("ReturnedFrame")==frame &&
               DecisionKeys(row) && DecisionKeys(proof) && UniqueKeys(row) &&
               DecisionUtc(proof,"InputCapturedAtUtc")!=null && DecisionUtc(proof,"ReturnedCapturedAtUtc")!=null &&
               CivicPanelClock(proof,"Input") is {} read && CivicPanelClock(proof,"Returned")==read &&
               DecisionOrdered(at,read) && DecisionOrdered(read,previous) &&
               DecisionUtc(issuer,"TimestampUtc") is {} done && DecisionUtc(row,"TimestampUtc") is {} logged &&
               logged>=done && logged>=read.Time && SupersededBeforeRequest(logged,prior) &&
               VerifiedBody(proof,page.S("content")) is {} panel &&
               panel.StartsWith($"[Player view T{turn} E{seat} F{frame}]\n",StringComparison.Ordinal))return true;
        }
        return false;
    }

    // A clocked reply can only identify the selected, zero-payment land edit or
    // submission. Check the already bound returned page, never a later refresh.
    static bool WinClockPage(ActionWitness w,WinProof proof)
    {
        var page=w.After;var meta=page.P("Meta");var events=page.P("EventsAndNotifications");
        static bool Inactive(J flag)=>flag.ValueKind is K.False or K.Null or K.Undefined;
        if(proof.Step is not (WinStep.Add or WinStep.Send) || proof.Terms.Coins!=0 ||
           proof.Terms.Chosen.Length!=1 || !DecisionKeys(meta) || meta.P("IsReady").ValueKind!=K.False ||
           !HasRows(meta,"MandatoryTurnBlockers") || !HasRows(page.P("Military"),"ActiveBattles") ||
           !HasRows(page.P("Diplomacy"),"PendingGifts") || !HasRows(page.P("CultureAndCivics"),"ActiveOsmosisEvents") ||
           page.P("EraAndCulture").ValueKind!=K.Object || !HasRows(events,"PendingNarrativeEvents") ||
           events.List("PendingNarrativeEvents").Any() || !Inactive(events.P("HasPendingNarrativeChoice")))return false;

        var blocking=new HashSet<string>(StringComparer.Ordinal);
        var all=new HashSet<string>(StringComparer.Ordinal);
        foreach(var b in page.P("Military").List("ActiveBattles")){
            string id=b.P("BattleGuid").Value(),phase=b.S("BattleState");
            var v=b.P("ViewerTurn");
            int a=b.I("AttackerEmpireIndex"),d=b.I("DefenderEmpireIndex");
            bool involved=a==w.Seat ? d!=w.Seat && v.S("ViewerRole")=="Attacker" :
                d==w.Seat ? v.S("ViewerRole")=="Defender" : v.S("ViewerRole")=="Reinforcement" &&
                    v.S("OwnGroupRole") is "Attacker" or "Defender";
            if(!DecisionKeys(b) || !DecisionKeys(v) || !PositiveId(id) || !all.Add(id) || !involved ||
               b.P("IsFinished").ValueKind!=K.False || v.I("EmpireIndex")!=w.Seat || v.S("BattleState")!=phase ||
               !v.B("OwnContenderVerified") || !v.B("RequireManualBattles") || !v.B("PlayerControlEnabled") ||
               v.P("ForceAIControl").ValueKind!=K.False || !Inactive(v.P("CanAcknowledgeResultNow")) ||
               !Inactive(v.P("CanContinueSiegeNow")))
                return false;
            // Passive siege is never a source of the opponent-turn reminder.
            if(phase=="Siege")continue;
            if(phase=="Confirmation"){
                if(!v.B("OwnConfirmationReady") || v.P("CanConfirmNow").ValueKind!=K.False)return false;
            }else if(phase!="ContenderRound" || b.I("CurrentRound")<0 ||
                b.I("EmpirePlayingIndex")<0 || b.I("EmpirePlayingIndex")==w.Seat)return false;
            blocking.Add(id);
        }
        if(blocking.Count==0)return false;
        bool needsDraft=proof.Step==WinStep.Add;
        foreach(var block in meta.List("MandatoryTurnBlockers")){
            if(!DecisionKeys(block))return false;
            string id=block.S("ReferenceId");
            if(block.S("Category")=="ActiveBattle" && blocking.Remove(id))continue;
            if(!needsDraft || block.S("Category")!="SurrenderTerms" ||
               id!=proof.Peer.ToString(CultureInfo.InvariantCulture))return false;
            needsDraft=false;
        }
        return !needsDraft && blocking.Count==0;
    }
}
