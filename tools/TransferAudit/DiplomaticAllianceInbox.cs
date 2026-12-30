using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the first indexed action for this viewer and turn may use the
    // signed opening. It had no contact and no incoming messages. Never read
    // the text or subject, or query the other viewer's mailbox.
    static bool NewPartnerInbox(ActionWitness w,J opening,int peer)
    {
        var a=opening.P("Meta");var b=w.Before.P("Meta");
        int count=b.I("NumberOfMajorEmpires");
        if(peer<0 || peer>=count || w.Seat<0 || w.Seat>=count || peer==w.Seat ||
            !PositiveId(b.P("EmpireGuid").Value()) || a.I("SeatObservationSequence")<=0 ||
            a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=b.I("SandboxFrame") ||
            Stamp(a,"CapturedAtUtc") is not {} first || first==default || Stamp(b,"CapturedAtUtc") is not {} second || first>=second ||
            opening.List("IncomingTelegrams").Any() || a.List("KnownFameStandings").Any(x=>x.I("EmpireIndex")==peer) ||
            opening.P("Diplomacy").List("MajorRelations").Any(x=>x.I("OtherEmpireIndex")==peer) ||
            w.Before.List("IncomingTelegrams").ToArray() is not [var item] ||
            w.After.List("IncomingTelegrams").ToArray() is not [var stable])return false;
        foreach(var v in new[]{opening,w.Before,w.After}){
            var m=v.P("Meta");
            if(m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
                m.S("GameId")!=b.S("GameId") || m.S("LoadId")!=b.S("LoadId") || m.S("BridgeVersion")!=b.S("BridgeVersion") ||
                !SameData(m.P("EmpireGuid"),b.P("EmpireGuid")) || m.I("NumberOfMajorEmpires")!=count ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(v,"IncomingTelegrams") ||
                !HasRows(m,"KnownFameStandings") || !HasRows(v.P("Diplomacy"),"MajorRelations"))return false;
        }
        string[] fields=["TelegramId","MailboxEmpireIndex","MailboxLoadId","SenderEmpireIndex","RecipientEmpireIndex",
            "IsPublicBroadcast","Turn","CreatedAtUtc"];
        return fields.All(k=>item.P(k).Known() && SameData(item.P(k),stable.P(k))) &&
            item.P("TelegramId").ValueKind==JsonValueKind.Number && item.P("TelegramId").TryGetInt64(out long id) && id>0 &&
            item.I("MailboxEmpireIndex")==w.Seat && item.S("MailboxLoadId")==b.S("LoadId") && item.I("Turn")==w.T &&
            item.I("SenderEmpireIndex")==peer && item.I("RecipientEmpireIndex")==w.Seat &&
            item.P("IsPublicBroadcast").ValueKind==JsonValueKind.False &&
            Stamp(item,"CreatedAtUtc") is {} at && at>first && at<=second;
    }

    // A coincident science update carries no causal claim about diplomacy.
    // Both suffixes must match before the first line can be assessed.
    static string? AllianceInboxReply(ActionWitness w,J tool,J opening)
    {
        int peer=w.Args.I("empireId");
        if(w.Args.P("empireId").ValueKind!=JsonValueKind.Number || w.Args.P("empireId").GetRawText()!=peer.ToString() ||
            !NewPartnerInbox(w,opening,peer) || TreatyExitText(w,peer,tool.P("Delivery"))==null ||
            AllianceText(w,peer) is not {Length:>0} change ||
            ObservedResearch(w.Before) is not {Count:>0} start || ObservedResearch(w.After) is not {Count:>0} end ||
            start.Names[0]==end.Names[0] || end.Names.Contains(start.Names[0]) ||
            ScopedProgress(w,true) is not {Length:>0} stars)return null;
        int count=w.Before.P("Technology").I("CompletedCount"),done=w.After.P("Technology").I("CompletedCount");
        if(count<0 || done!=(long)count+1)return null;
        foreach(var (v,completed,expected) in new[]{(w.Before,count,"Available"),(w.After,done,"Completed")}){
            if(v.P("EraAndCulture").List("EraStars").Where(s=>s.S("Orientation")=="Scientist").ToArray() is not [var s] ||
                s.S("DefinitionName")!="Fame_EraStar_Scientist" || s.P("CurrentScoreExact").D()!=completed ||
                v.P("Technology").List("AllTechnologies").Where(z=>z.S("DefinitionName")==start.Names[0]).ToArray() is not [var old] ||
                old.S("State")!=expected ||
                AllianceTopics.Any(k=>!KnownLevel(Peer(v,w.Seat,peer).P("CurrentLevels").S(k))))return null;
        }
        string line=$"Confirmed SignTreaty with E{peer}. State Peace -> Alliance."+change;
        string verified=line+stars;
        string footer=$"\n- **Updated this turn** TechsCompleted={done}, Research={end.Names[0]}";
        return verified==w.Primary.S("VerificationMessage") &&
            w.Body==PlayerInboxLine(peer)+"\n\nSUCCESS: "+verified+footer?"SUCCESS: "+line:null;
    }
}
