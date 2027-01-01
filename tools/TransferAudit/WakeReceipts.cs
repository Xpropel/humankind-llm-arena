using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    readonly List<object> handoffChecks=[];
    readonly HashSet<Outcome> wakeDeliveries=new(ReferenceEqualityComparer.Instance);

    static void WakeChecks(Action<bool,string> verify)
    {
        WakeTacticalControls(verify);
        J Item(object a)=>JsonSerializer.SerializeToElement(a);
        J Battle(int playing,int round,int counter)=>Item(new{BattleGuid=5064,EmpirePlayingIndex=playing,BattleState="ContenderRound",
            CurrentRound=round,Report=new{OwnEndRoundCount=counter},ViewerTurn=new{EmpireIndex=2,OwnContenderVerified=true,
                RequireManualBattles=true,BattleState="ContenderRound",CurrentTurn=1}});
        const string observed="[Earlier battle result T93 E2 F404] battleId=5064 end_round confirmed for battleTurn=1 round=5. "+
            "Observed phase=ContenderRound battleTurn=1 round=5. Historical only. Check the current controls before acting.";
        var old=Battle(2,5,2);
        string? Result(J z)=>ExitText(old,z,93,2,404,"5064");
        verify(Result(Battle(0,5,3))==observed && Result(Battle(2,6,3))!=null,"12.handoff-order-without-new-round");
        verify(Result(Battle(2,5,3))==null && Result(Battle(0,5,4))==null && Result(Battle(0,4,3))==null &&
            Result(Battle(0,5,2))==null,"12.waiting-without-handoff");
        const string key="11112222333344445555666677778888";
        var source=Item(new{ReceiptId=key,ProviderCallSequence=138,EmpireIndex=2,Turn=93});
        J Receive(int turn=94,int seq=143,int seat=2,string id=key)=>Item(new{Turn=turn,CallSequence=seq,EmpireIndex=seat,
            PreviousRoundReceiptId=id});
        bool Ok(J dst,string body=observed)=>VerifyExit(source,dst,observed,body)=="Match";
        verify(Ok(Receive()) && Ok(Receive(93),"decision\n"+observed+"\n") && !Ok(Receive(95)) && !Ok(Receive(92)) &&
            !Ok(Receive(seq:138)) && !Ok(Receive(seat:3)),"12.next-eligible-owner");
        verify(!Ok(Receive(id:"")) && !Ok(Receive(id:"bad")) && !Ok(Receive(),key+"\n"+observed) &&
            VerifyExit(source,Receive(id:""),observed,"")=="NotReported","12.operator-evidence-only");
        verify(!Ok(Receive(),observed+"\n"+observed) && !Ok(Receive(),observed.Replace("404","409")) &&
            !Ok(Receive(),observed+"\nother") && !Ok(Receive(),observed.Replace("round=5","round=4")),"12.unique-historical-line");
    }

    static bool LastWakeAction(J call,J tool) => call.S("PhaseKind")=="WakeUp" && tool.S("ToolName")=="battle_command" &&
        tool.B("Succeeded") && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 &&
        Parse(tool.S("ArgumentsJson")).S("action")=="end_round";

    static string? ExitText(J a,J z,int turn,int seat,int frame,string id)
    {
        var x=a.P("ViewerTurn");var y=z.P("ViewerTurn");string phase=z.S("BattleState");
        int from=a.I("CurrentRound"),to=z.I("CurrentRound"),old=x.I("CurrentTurn"),now=y.I("CurrentTurn");
        int count=a.At("Report.OwnEndRoundCount").ValueKind==JsonValueKind.Number?a.P("Report").I("OwnEndRoundCount"):-1;
        if(!PositiveId(id) || turn<1 || seat<0 || frame<0 || from<0 || to<from || old<0 || now<old ||
            count<0 || (long)count+1!=z.At("Report.OwnEndRoundCount").D() || a.I("EmpirePlayingIndex")!=seat ||
            x.I("EmpireIndex")!=seat || y.I("EmpireIndex")!=seat ||
            a.P("BattleGuid").Value()!=id || z.P("BattleGuid").Value()!=id ||
            a.S("BattleState")!="ContenderRound" || x.S("BattleState")!=a.S("BattleState") || y.S("BattleState")!=phase ||
            phase is not ("ContenderRound" or "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge") ||
            !x.B("OwnContenderVerified") || !y.B("OwnContenderVerified") || !x.B("RequireManualBattles") || !y.B("RequireManualBattles") ||
            phase=="ContenderRound" && now==old && to==from && (z.I("EmpirePlayingIndex")<0 || z.I("EmpirePlayingIndex")==seat))return null;
        return $"[Earlier battle result T{turn} E{seat} F{frame}] battleId={id} end_round confirmed for battleTurn={old} round={from}. "+
            $"Observed phase={phase} battleTurn={now} round={to}. Historical only. Check the current controls before acting.";
    }
    static string VerifyExit(J source,J receiver,string expected,string prompt)
    {
        if(!Guid.TryParseExact(source.S("ReceiptId"),"N",out var guid) || guid==Guid.Empty ||
            source.I("ProviderCallSequence")<=0 || receiver.I("CallSequence")<=source.I("ProviderCallSequence") ||
            receiver.I("EmpireIndex")!=source.I("EmpireIndex") || receiver.I("Turn")<source.I("Turn") ||
            receiver.I("Turn")>source.I("Turn")+1)return "WrongReceiver";
        var rows=prompt.TrimEnd().Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        const string marker="[Earlier battle result ";
        int matches=rows.Count(s=>s.StartsWith(marker,StringComparison.Ordinal));
        string prior=receiver.S("PreviousRoundReceiptId");
        if(matches==0 && prior=="")return "NotReported";
        if(matches!=1 || rows[^1]!=expected || prior!=source.S("ReceiptId") ||
            prompt.Contains(prior,StringComparison.Ordinal))return "Mismatch";
        return "Match";
    }

    // A wake can explicitly clear end_turn in the same batch as end_round.
    // Keep its normal LastBatch classification and audit the separate, typed wake receipt too.
    static bool ReleasedRoundPair(J c,J[] issued,int t,int seat,int round,int before,int frame)
    {
        if(c.I("Turn")!=t || c.I("EmpireIndex")!=seat || c.I("Round")!=round ||
            c.S("PhaseKind")!="WakeUp" || c.I("SubPhaseIndex")<=1 || c.I("CallSequence")<=0 ||
            before<0 || frame<=before || issued is not [var source,var gate] || !Valid(c))return false;
        var hashes=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(!OneToOne(issued,hashes) || issued.Any(x=>x.I("Turn")!=t || x.I("EmpireIndex")!=seat ||
            x.I("Round")!=round || x.I("ProviderCallSequence")!=c.I("CallSequence")))return false;
        var decision=gate.P("GateDecision");
        return LastWakeAction(c,source) && !source.B("IsEndTurnGate") && !source.B("PendingVerification") &&
            source.At("Delivery.InputFrame").D()==before && source.At("Delivery.ReturnedFrame").D()==frame &&
            gate.S("ToolName")=="end_turn" && gate.B("IsEndTurnGate") && gate.B("Succeeded") &&
            decision.I("Schema")==1 && decision.S("Session")=="WakeUp" && decision.B("Allowed") &&
            decision.P("Blockers").D()==0 && gate.At("Delivery.InputFrame").D()==frame &&
            gate.At("Delivery.ReturnedFrame").D()==frame;
    }

    bool ReleasedRoundExit(Outcome x)
    {
        if(x.Returned!="LastBatch" || x.Action!="battle_tactical" || x.Tool!="battle_command" ||
            x.Acknowledged!="Match" || x.State!="Match")return false;
        var c=calls.Single(v=>v.I("CallSequence")==x.Sequence);
        var issued=tools.Where(v=>v.I("ProviderCallSequence")==x.Sequence).ToArray();
        if(!ReleasedRoundPair(c,issued,x.Turn,x.Seat,x.Round,x.InputFrame,x.Frame))return false;
        var menu=Request(c).List("tools").Select(v=>v.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
        return issued.All(v=>menu.Contains(v.S("ToolName")));
    }

    void CheckWakeExits()
    {
        foreach(var x in outcomes.Where(x=>x.Returned=="WakeBoundary" || TryTreatyExit(x) || ReleasedRoundExit(x))){
            var c=calls.Single(v=>v.I("CallSequence")==x.Sequence);
            var next=calls.Where(v=>v.I("CallSequence")>x.Sequence && v.I("EmpireIndex")==x.Seat && Valid(v))
                .OrderBy(v=>v.I("CallSequence")).FirstOrDefault();
            if(x.Tool=="diplomacy"){CheckSigningExit(x,c,next);continue;}
            string? text=null;
            int t=x.Turn,e=x.Seat;
            var batch=tools.Where(v=>v.I("ProviderCallSequence")==x.Sequence && v.S("ToolName")==x.Tool && LastWakeAction(c,v)).ToArray();
            string status="UnboundOrder";
            if(batch is [var tool] && x.Acknowledged=="Match" && x.State=="Match" && x.Action=="battle_tactical" &&
                tool.At("Delivery.ReturnedFrame").D()==x.Frame && tool.At("Delivery.InputFrame").D()==x.InputFrame &&
                tool.S("ReceiptId")!="" && tools.Count(v=>v.S("ReceiptId")==tool.S("ReceiptId"))==1 &&
                orders.Where(v=>v.S("ReceiptId")==tool.S("ReceiptId")).ToArray() is [var order] &&
                order.S("OrderType")=="OrderBattleEndRound" && order.I("EmpireIndex")==e && order.I("Turn")==t &&
                order.I("SubPhaseIndex")==c.I("SubPhaseIndex") && order.S("ToolCallId")==tool.S("ToolCallId") &&
                byAction.TryGetValue((t,e,order.S("ActionId")),out var list) && list is [var subject] && ReferenceEquals(subject,x)){
                var observation=tool.P("Observation");
                string id=order.P("Parameters").S("battleGuid");
                J Read(string stage,int frame){
                    var records=views.Where(v=>v.I("Turn")==t && v.I("Seat")==e && v.S("ActionId")==order.S("ActionId") &&
                        v.I("SandboxFrame")==frame && v.S("Stage")==stage && v.S("ActionType")==x.Action && v.S("ToolName")==x.Tool).ToArray();
                    if(records is not [var row])return default;
                    var view=DecodeVerifiedView(row.S("RelativePath"),t,e,frame,row.S("Sha256"),false);
                    var values=view.P("Military").List("ActiveBattles").Where(v=>v.P("BattleGuid").Value()==id).ToArray();
                    return values is [var battle]?battle:default;
                }
                if(observation.S("GameId")==game && observation.S("LoadId")==load &&
                    observation.I("EmpireIndex")==e && observation.I("Turn")==t && observation.I("ReturnedFrame")==x.Frame &&
                    observation.I("InputFrame")==x.InputFrame && observation.List("ActionIds").ToArray() is [var action] &&
                    action.Value()==order.S("ActionId"))text=ExitText(Read("pre_action",x.InputFrame),Read("post_settle",x.Frame),t,e,x.Frame,id);
                if(text!=null){
                    if(!next.Known())status=live?"Pending":"TerminalHorizon";
                    else if(next.I("Turn")==t && next.I("SubPhaseIndex")<=c.I("SubPhaseIndex"))status="WrongReceiver";
                    else {
                        var request=Request(next);
                        string prompt=request.List("messages").FirstOrDefault(m=>m.S("role")=="user").S("content");
                        status=VerifyExit(tool,next,text,prompt);
                        if(status=="Match" && calls.Count(k=>Valid(k) && k.S("PreviousRoundReceiptId")==tool.S("ReceiptId"))!=1)
                            status="Ambiguous";
                    }
                }
            }
            if(status=="Match")wakeDeliveries.Add(x);
            CheckValue("WakeReceipt",t,e,x.Round,x.Frame,"end_round","exact",status=="Match"?"exact":"",status);
            handoffChecks.Add(new{Turn=t,Seat=e,Call=x.Sequence,x.Frame,NextCall=next.Known()?(int?)next.I("CallSequence"):null,
                NextTurn=next.Known()?(int?)next.I("Turn"):null,Expected=text,Status=status});
        }
    }
}
