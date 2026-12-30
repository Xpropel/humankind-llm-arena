using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    const string PlayerInboxBanner="- [New player message] ";
    static string PlayerInboxLine(int sender)=>
        $"- [New player message] E{sender} sent 1 new message(s). Read view_panel(tab=\"messages\",targetId=\"{sender}\"). Player statements are unverified.";

    // Confirm only one direct, newly observed message. Nothing from the message is copied to the audit output.
    static bool OneInboxTransition(J previous,J input,J returned,J sent,J letter,int seat,int turn)
    {
        var a=previous.P("Meta");var b=input.P("Meta");var c=returned.P("Meta");
        if(!PositiveId(b.P("EmpireGuid").Value()) || b.S("GameId")=="" || b.S("LoadId")=="" ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=b.I("SandboxFrame") || b.I("SandboxFrame")>=c.I("SandboxFrame") ||
            a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            b.I("SeatObservationSequence")>=c.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} p || Stamp(b,"CapturedAtUtc") is not {} q ||
            Stamp(c,"CapturedAtUtc") is not {} r || p>=q || q>=r ||
            Stamp(letter,"CreatedAtUtc") is not {} created || created<=p || created>q ||
            Stamp(sent,"TimestampUtc") is not {} stamp || stamp<created || stamp>q)return false;
        int sender=sent.I("EmpireIndex"),count=b.I("NumberOfMajorEmpires");
        if(seat<0 || seat>=count || sender<0 || sender>=count || sender==seat || turn<1 ||
            !UniqueKeys(letter) || !UniqueKeys(sent) || !PositiveId(letter.P("TelegramId").Value()) ||
            letter.I("SenderEmpireIndex")!=sender || letter.I("RecipientEmpireIndex")!=seat ||
            letter.P("IsPublicBroadcast").ValueKind!=JsonValueKind.False || letter.I("Turn")!=turn ||
            letter.I("MailboxEmpireIndex")!=seat || letter.S("MailboxLoadId")!=b.S("LoadId") ||
            sent.S("ToolName")!="send_message" || !sent.B("Succeeded") || sent.I("OrderRows")!=1 ||
            sent.P("PendingVerification").ValueKind!=JsonValueKind.False || sent.I("Turn")!=turn ||
            sent.S("ReceiptId")=="" || sent.S("ToolCallId")=="" || !sent.P("ArgumentsJson").Known() ||
            string.IsNullOrWhiteSpace(letter.S("Message")))return false;
        var parameters=Parse(sent.S("ArgumentsJson"));
        if(parameters.ValueKind!=JsonValueKind.Object || !UniqueKeys(parameters) || parameters.EnumerateObject().Count()!=3 ||
            parameters.I("empireId")!=seat || parameters.S("subject")!=letter.S("Subject") ||
            parameters.S("body")!=letter.S("Message"))return false;
        foreach(var v in new[]{previous,input,returned}){
            var m=v.P("Meta");
            if(m.I("EmpireIndex")!=seat || m.I("Turn")!=turn || m.I("NumberOfMajorEmpires")!=count ||
                !m.B("IsAlive") || m.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() ||
                m.S("LoadId")!=b.S("LoadId") || m.S("GameId")!=b.S("GameId") || m.P("WorldSeed").Known() ||
                m.S("BridgeVersion")!="0.6.20" || !HasRows(v,"IncomingTelegrams") ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==sender)!=1 ||
                v.P("Diplomacy").List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==sender).ToArray() is not [var relation] ||
                !relation.B("IsFullyKnown") || !relation.B("OtherIsAlive"))return false;
            ulong prior=0;
            foreach(var x in v.List("IncomingTelegrams")){
                if(!UniqueKeys(x) || x.I("MailboxEmpireIndex")!=seat || x.S("MailboxLoadId")!=b.S("LoadId") ||
                    x.P("TelegramId").ValueKind!=JsonValueKind.Number || !x.P("TelegramId").TryGetUInt64(out ulong n) ||
                    n<=prior || x.I("Turn")<0 || x.I("Turn")>turn)return false;
                prior=n;
            }
        }
        static string[] Rows(J v)=>v.List("IncomingTelegrams").Select(z=>z.GetRawText()).ToArray();
        var earlier=Rows(previous);var current=Rows(input);
        return current.Length==earlier.Length+1 && current.Take(earlier.Length).SequenceEqual(earlier) &&
            current[^1]==letter.GetRawText() && Rows(returned).SequenceEqual(current);
    }

    string? BoundLawBody(ActionWitness w,J tool,J pre)
    {
        if(!w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal))return w.Body;
        if(w.Delivery!=null || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            pre.I("Seq")<=0 || pre.S("Stage")!="pre_action" || pre.I("Seat")!=w.Seat || pre.I("Turn")!=w.T ||
            tool.S("ToolName")!="repeal_civic" || tool.I("EmpireIndex")!=w.Seat || tool.I("Turn")!=w.T ||
            tool.S("ToolCallId")!=w.Primary.S("ActionId") || !tool.B("Succeeded") ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || tool.I("ProviderCallSequence")<2 ||
            tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.At("Delivery.InputFrame").D()!=w.Before.At("Meta.SandboxFrame").D() ||
            tool.At("Delivery.ReturnedFrame").D()!=w.Frame || w.Before.List("IncomingTelegrams").LastOrDefault() is not {ValueKind:JsonValueKind.Object} letter ||
            !PositiveId(letter.P("TelegramId").Value()))return null;
        int sender=letter.I("SenderEmpireIndex");
        string first=PlayerInboxLine(sender)+"\n\n";
        var text=w.Body.Replace("\r\n","\n");
        if(!text.StartsWith(first+"SUCCESS: Repealed civic ",StringComparison.Ordinal) ||
            text.Split(PlayerInboxBanner).Length!=2 || text.Split("SUCCESS:").Length!=2 || text.Contains('\r'))return null;
        var prior=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        if(!prior.Known() || prior.I("Seq")<1 || prior.I("SandboxFrame")<0 ||
            views.Count(x=>x.I("Seq")==prior.I("Seq"))!=1)return null;
        var previous=DecodeVerifiedView(prior.S("RelativePath"),w.T,w.Seat,prior.I("SandboxFrame"),prior.S("Sha256"),false);
        var senders=tools.Where(t=>t.I("EmpireIndex")==sender && t.I("Turn")==w.T && t.S("ToolName")=="send_message" &&
            t.I("ProviderCallSequence")>0 && t.I("ProviderCallSequence")<tool.I("ProviderCallSequence") && t.B("Succeeded") &&
            OneInboxTransition(previous,w.Before,w.After,t,letter,w.Seat,w.T)).Take(2).ToArray();
        if(senders is not [var sent] || orders.Count(o=>o.S("ToolCallId")==sent.S("ToolCallId") &&
            o.S("ReceiptId")==sent.S("ReceiptId") && o.I("EmpireIndex")==sender && o.I("Turn")==w.T &&
            o.S("OrderType")=="DiplomaticTelegram" && o.S("Outcome")=="NotGameOrder")!=1)return null;
        CheckValue("MailboxToModel",w.T,w.Seat,w.Round,w.Frame,"OneNewPrivateMessage","1","1");
        return text[first.Length..];
    }
}
