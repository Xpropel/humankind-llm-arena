using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The whole tool response is signed and echoed before this optional check.
    // Only the alert is about the inbox. It is never evidence about the contact.
    int? BoundAttackInbox(ActionWitness w,J tool,TargetAssessment ev,string reply,
        Func<string,int,int,int,string,bool,J> read)
    {
        if(live || preparation || !w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) ||
           w.Before.List("IncomingTelegrams").LastOrDefault() is not {ValueKind:JsonValueKind.Object} letter ||
           string.IsNullOrWhiteSpace(letter.S("Subject")) || !PositiveId(letter.P("TelegramId").Value()))return null;
        int sender=letter.I("SenderEmpireIndex"),issued=tool.I("ProviderCallSequence");
        string banner=PlayerInboxLine(sender);
        if(sender<0 || sender>=4 || sender==w.Seat || tool.S("StateDiffSummary")!=banner ||
           w.Body!=banner+"\n\n"+reply || w.Body.Split(PlayerInboxBanner).Length!=2 ||
           w.Body.Split("SUCCESS:").Length!=2 || w.Body.IndexOfAny(['\r','\0','\u2028','\u2029'])>=0)return null;

        // Use the immediate preceding indexed action view from this seat. Do not
        // search backwards for one that happens to make the counters line up.
        bool Here(J row)=>row.I("Turn")==w.T && row.I("Seat")==w.Seat;
        var local=views.Where(Here).ToArray();
        var selected=local.Where(r=>r.S("ActionId")==tool.S("ToolCallId")).Take(3).ToArray();
        if(selected is not [var pre,var post] || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           selected.Any(r=>r.S("ToolName")!="battle_command" || r.S("ActionType")!=w.Kind) ||
           pre.S("Sha256")!=ev.Pre || post.S("Sha256")!=ev.Post ||
           pre.I("SandboxFrame")!=w.Before.At("Meta.SandboxFrame").D() || post.I("SandboxFrame")!=w.Frame)return null;
        int at=Array.IndexOf(local,pre);
        if(at<1 || Array.IndexOf(local,post)!=at+1 ||
           local.Zip(local.Skip(1)).Any(x=>x.First.I("Seq")>=x.Second.I("Seq")))return null;
        var prior=local[at-1];
        int first=prior.I("Seq"),start=pre.I("Seq"),last=post.I("Seq");
        if(first<1 || first>=start || start>=last || prior.S("Stage")!="post_settle" ||
           prior.S("ActionId")=="" || prior.I("SandboxFrame")<0 || prior.I("SandboxFrame")>=pre.I("SandboxFrame") ||
           prior.S("Sha256").Length!=64 || !prior.S("Sha256").All(char.IsAsciiHexDigit) ||
           string.IsNullOrWhiteSpace(prior.S("RelativePath")) ||
           new[]{first,start,last}.Any(seq=>views.Count(r=>r.I("Seq")==seq)!=1))return null;
        try{
            var previous=read(prior.S("RelativePath"),w.T,w.Seat,prior.I("SandboxFrame"),prior.S("Sha256"),false);
            if(previous.At("Meta.SandboxFrame").D()!=prior.I("SandboxFrame"))return null;
            if(tools.Where(t=>t.I("EmpireIndex")==sender && t.I("Turn")==w.T &&
                t.S("ToolName")=="send_message" && t.I("ProviderCallSequence")>0 &&
                t.I("ProviderCallSequence")<issued &&
                OneInboxTransition(previous,w.Before,w.After,t,letter,w.Seat,w.T))
                .Take(2).ToArray() is not [var sent])return null;
            return AttackInboxSender(sent,letter,w.Seat);
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){
            // A malformed optional witness supplies no index. Normal ledger
            // validation and its hard failures are independent of this branch.
            return null;
        }
    }

    int? AttackInboxSender(J sent,J letter,int seat)
    {
        string id=sent.S("ToolCallId"),receipt=sent.S("ReceiptId");
        int provider=sent.I("ProviderCallSequence");
        bool Related(J x)=>x.S("ToolCallId")==id || x.S("ReceiptId").Same(receipt);
        if(sent.P("ErrorCode").Known() && (sent.P("ErrorCode").ValueKind!=JsonValueKind.String || sent.S("ErrorCode")!="") ||
           sent.I("VerifiedActions")!=0 || tools.Count(Related)!=1 ||
           orders.Where(r=>Related(r) || r.S("ActionId")==id).Take(2).ToArray() is not [var posted] ||
           !AttemptIds(posted,sent,1,0,1) || posted.S("ActionId")!=id || posted.S("PhaseKind")!="Interactive" ||
           posted.S("ActionType")!="send_diplomatic_telegram" || posted.S("OrderType")!="DiplomaticTelegram" ||
           !posted.B("Succeeded") || posted.S("OrderResponse")!="NotGameOrder" || posted.S("Outcome")!="NotGameOrder" ||
           posted.P("PostOrderResponse").Known() || posted.P("PostOrderResponseValue").Known() || posted.P("FailureCode").Known() ||
           !WholeObject(posted.P("Parameters"),3) || posted.P("Parameters").S("recipientEmpireIndex")!=seat.ToString() ||
           posted.P("Parameters").S("subject")!=letter.S("Subject") ||
           posted.P("Parameters").S("message")!=letter.S("Message"))return null;
        if(calls.Where(c=>c.I("CallSequence")==provider).Take(2).ToArray() is not [var call] ||
           !Valid(call) || call.S("PhaseKind")!="Interactive" || call.I("SubPhaseIndex")!=1 || call.I("SubPhase")!=1 ||
           call.I("Round")!=sent.I("Round") || call.I("CallIndexWithinTurn")!=call.I("Round") ||
           call.I("EmpireIndex")!=sent.I("EmpireIndex") || call.I("Turn")!=sent.I("Turn") ||
           !OneToOne(tools.Where(t=>t.I("ProviderCallSequence")==provider).ToArray(),
               call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()))return null;
        return provider;
    }
}
