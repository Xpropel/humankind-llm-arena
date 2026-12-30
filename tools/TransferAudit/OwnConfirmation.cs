using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static bool ConfirmedDeployment(J prior,J later,J panel,J command,J resumed,int turn,int seat,ulong battle)
    {
        int open=panel.I("InputFrame"),current=command.I("ReturnedFrame");
        if(open<0 || battle==0 || turn<1 || seat<0 || open>=current || panel.I("ReturnedFrame")!=open ||
            command.I("InputFrame")!=open || resumed.I("InputFrame")!=current ||
            panel.P("InputObservation").D() is not >0 || panel.P("ReturnedObservation").D()!=panel.P("InputObservation").D() ||
            panel.P("ReturnedObservation").D()!=command.P("InputObservation").D() ||
            !(command.P("ReturnedObservation").D()>command.P("InputObservation").D()) ||
            !(resumed.P("InputObservation").D()>=command.P("ReturnedObservation").D()) ||
            Stamp(panel,"InputCapturedAtUtc") is not {} early || Stamp(panel,"ReturnedCapturedAtUtc")!=early ||
            Stamp(command,"InputCapturedAtUtc")!=early || Stamp(command,"ReturnedCapturedAtUtc") is not {} late ||
            late<=early || Stamp(resumed,"InputCapturedAtUtc") is not {} fresh || fresh<late)return false;
        bool Player(J view,bool first,out string side){
            var m=view.P("Meta");side="";
            if(m.S("GameId")=="" || m.S("LoadId")=="" ||
                m.S("GameId")!=prior.P("Meta").S("GameId") || m.S("LoadId")!=prior.P("Meta").S("LoadId") ||
                m.I("Turn")!=turn || m.I("EmpireIndex")!=seat || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
                m.I("SandboxFrame")!=(first?open:current) ||
                m.P("SeatObservationSequence").D()!=command.P(first?"InputObservation":"ReturnedObservation").D() ||
                Stamp(m,"CapturedAtUtc")!=(first?early:late) || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                view.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==battle.ToString()).ToArray() is not [var active])
                return false;
            var v=active.P("ViewerTurn");side=v.S("ViewerRole");
            string state=first?"Confirmation":"Deployment";
            return (side=="Attacker" || side=="Defender") && active.S("BattleState")==state &&
                active.At("Report.SimulationBattleState").Value()==state && v.S("BattleState")==state &&
                active.P("IsFinished").ValueKind==JsonValueKind.False && v.B("OwnContenderVerified") &&
                v.B("RequireManualBattles") && v.B("PlayerControlEnabled") && v.I("EmpireIndex")==seat &&
                v.P("ForceAIControl").ValueKind==JsonValueKind.False && v.P("DeploymentReady").ValueKind==JsonValueKind.False &&
                v.P("OwnConfirmationReady").ValueKind==(first?JsonValueKind.False:JsonValueKind.True) &&
                v.P("CanConfirmNow").ValueKind==(first?JsonValueKind.True:JsonValueKind.False);
        }
        return Player(prior,true,out var before) && Player(later,false,out var after) && before==after;
    }

    // Two tools in one answer. The prior inspection was already obsolete by
    // the time the same seat's confirmation put that same battle in deployment.
    // This can establish historical delivery only. Never count a current panel.
    bool RetiredOnConfirmation(J tool,string wire,J first,J next,J request,J resumed,int current,out string historical)
    {
        historical="";
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=first.I("CallSequence");
        var p=tool.P("Delivery");
        if(!Valid(first) || !Valid(next) || first.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
            tool.S("ToolName")!="view_panel" || tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 ||
            tool.P("PendingVerification").ValueKind!=JsonValueKind.False || !tool.B("Succeeded") ||
            !resumed.B("Succeeded") || resumed.I("ProviderCallSequence")!=next.I("CallSequence") ||
            resumed.At("Delivery.InputFrame").D()!=current || current<=p.I("InputFrame"))return false;
        var sent=tools.Where(k=>k.I("ProviderCallSequence")==seq).ToArray();
        var batch=request.List("messages").Reverse().TakeWhile(x=>x.S("role")=="tool").Reverse().ToArray();
        var digests=first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(sent.Length!=2 || batch.Length!=2 || sent[0].S("ToolCallId")!=tool.S("ToolCallId") || batch[0].S("content")!=wire ||
            !SameMapEchoBlock(request,sent) || !OneToOne(sent,digests) ||
            !batch.Select(b=>b.S("tool_call_id")).SequenceEqual(sent.Select(k=>k.S("ToolCallId"))))return false;
        var menu=Request(first).List("tools").Select(x=>x.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
        var calls=request.List("messages").Where(z=>z.S("role")=="assistant").SelectMany(x=>x.List("tool_calls")).ToArray();
        if(sent.Any(k=>!Binds(k,t,e,r,digests,menu) || calls.Count(c=>TypedEcho(c,k))!=1))return false;
        var last=sent[1];var proof=last.P("Delivery");
        if(last.S("ToolName")!="battle_command" || !last.B("Succeeded") || last.I("OrderRows")!=1 || last.I("VerifiedActions")!=1 ||
            last.P("PendingVerification").ValueKind!=JsonValueKind.False || proof.I("ReturnedFrame")!=current ||
            string.IsNullOrEmpty(last.S("ReceiptId")) || !batch[1].S("content").Any())return false;
        var arg=Parse(last.S("ArgumentsJson"));var read=Parse(tool.S("ArgumentsJson"));
        string id=arg.P("battleId").Value();
        if(!WholeObject(read,2) || read.S("tab")!="military" || read.S("targetId")!="battle:"+id ||
            !WholeObject(arg,2) || arg.S("action")!="confirm" || !PositiveId(id) || !ulong.TryParse(id,out ulong battle) ||
            !SharedHistoryClock(proof,batch[1].S("content"),t,e,r+1,current,"Interactive",false,battle))return false;
        var matches=orders.Where(x=>x.S("ReceiptId")==last.S("ReceiptId") && x.S("ToolCallId")==last.S("ToolCallId")).ToArray();
        if(matches is not [var action] || action.I("Turn")!=t || action.I("EmpireIndex")!=e || action.I("Round")!=r ||
            action.I("SubPhaseIndex")!=first.I("SubPhaseIndex") || !SuccessfulOrder(action) || action.S("Outcome")!="Applied" ||
            action.S("ActionType")!="confirm_battle" || action.S("OrderType")!="OrderBattleConfirmation" ||
            !WholeObject(action.P("Parameters"),1) || action.P("Parameters").S("battleGuid")!=id ||
            SidecarsFor(action) is not [var receipt] || !AlignExecution(action,receipt.row,0,1,out var raw) ||
            raw.I("OutcomeKind")!=1)return false;
        var pair=views.Where(m=>m.S("ActionId")==action.S("ActionId")).OrderBy(m=>m.I("Seq")).ToArray();
        if(pair is not [var pre,var post] || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
            pre.I("Seq")<1 || pre.I("Seq")+1!=post.I("Seq") || pre.I("SandboxFrame")!=p.I("InputFrame") ||
            post.I("SandboxFrame")!=current || pair.Any(x=>x.I("Seat")!=e || x.I("Turn")!=t ||
            x.S("ToolName")!="battle_command" || x.S("ActionType")!="confirm_battle"))return false;
        J View(J row)=>DecodeVerifiedView(row.S("RelativePath"),t,e,row.I("SandboxFrame"),row.S("Sha256"),false);
        if(!ConfirmedDeployment(View(pre),View(post),p,proof,resumed.P("Delivery"),t,e,battle))return false;
        if(wire.EndsWith("\r\n",StringComparison.Ordinal))wire=wire[..^2];
        return ReverseOldPanel(p,wire,t,e,r+1,current,out historical);
    }
}
