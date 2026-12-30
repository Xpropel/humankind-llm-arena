using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record AgreementReduction(int Peer,int First,int Since,string State,string Topic,string Prior,string Current);
    static bool IsAgreementReduction(ActionWitness w)=>w.Kind=="diplomatic_action" &&
        w.Order=="OrderDiplomaticAction" && w.Parameters.S("action") is "BreakEconomicalAgreement" or
            "BreakMilitaryAgreement" or "BreakCulturalAgreement" or "BreakInformationAgreement";

    // A break moves down the same agreement track. Changing the diplomatic state,
    // upgrading a level or changing several tracks does not prove that transition.
    static AgreementReduction? ReadReduction(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;int peer=arg.I("empireId");
        var op=p.S("action");var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(!IsAgreementReduction(w) || !WholeObject(arg,2) || !WholeObject(p,2) ||
            !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 || w.Primary.S("OrderType")!=w.Order ||
            w.Primary.S("ActionType")!=w.Kind || string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) ||
            arg.P("empireId").ValueKind!=JsonValueKind.Number || peer<0 || peer==w.Seat || w.Seat<0 ||
            w.T<=0 || w.Phase!=1 || arg.S("action")!=op || p.S("otherEmpireIndex")!=peer.ToString() ||
            m.I("SandboxFrame")<0 || n.I("SandboxFrame")!=w.Frame || w.Frame<=m.I("SandboxFrame") ||
            m.I("SeatObservationSequence")<=0 || n.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} first || Stamp(n,"CapturedAtUtc") is not {} last || first>=last ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("NumberOfMajorEmpires")!=n.I("NumberOfMajorEmpires") || m.I("NumberOfMajorEmpires")<=Math.Max(peer,w.Seat))return null;
        string topic=op["Break".Length..^"Agreement".Length];
        J Read(J v){
            var meta=v.P("Meta");var dx=v.P("Diplomacy");
            if(!UniqueKeys(meta) || meta.I("EmpireIndex")!=w.Seat || meta.I("Turn")!=w.T || !meta.B("IsAlive") ||
                meta.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                dx.I("GrievanceViewerEmpireIndex")!=w.Seat ||
                dx.List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).Take(2).ToArray() is not [var rel] ||
                !UniqueKeys(rel) || !rel.B("IsFullyKnown") || !rel.B("OtherIsAlive") ||
                rel.At("Conflict.PartnerEmpireIndex").D()!=peer || rel.At("Conflict.ViewerEmpireIndex").D()!=w.Seat ||
                rel.At("Conflict.EffectiveState").Value()!=rel.S("DiplomaticState") ||
                rel.S("DiplomaticState") is not ("Peace" or "Alliance") || rel.P("IsAtWar").ValueKind!=JsonValueKind.False ||
                rel.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null ||
                rel.At("Conflict.Agreement").ValueKind!=JsonValueKind.Null ||
                rel.I("TurnWhenStateBegun")<0 || rel.I("TurnWhenStateBegun")>w.T)return default;
            return rel;
        }
        var a=Read(w.Before);var b=Read(w.After);
        if(!a.Known() || !b.Known() || a.S("DiplomaticState")!=b.S("DiplomaticState") ||
            a.I("TurnWhenStateBegun")!=b.I("TurnWhenStateBegun") ||
            a.List("AvailableActions").Where(o=>o.S("Action")==op).Take(2).ToArray() is not [var button] ||
            !button.B("IsAvailable") || !button.B("CanAfford") || button.S("FailureFlags") is not ("" or "None"))return null;
        var before=a.P("CurrentLevels");var after=b.P("CurrentLevels");
        foreach(var key in new[]{"Military","Cultural","Information","Economical"}){
            string x=before.S(key),y=after.S(key);
            if(!MemoryName(x) || !MemoryName(y) || x is "Unknown" or "Count" || y is "Unknown" or "Count")return null;
            if(key!=topic ? x!=y : x==y || a.P("NextLevels").S(key)==y || b.P("NextLevels").S(key)!=x)return null;
        }
        return new(peer,m.I("SandboxFrame"),a.I("TurnWhenStateBegun"),a.S("DiplomaticState"),topic,before.S(topic),after.S(topic));
    }

    static string ReductionText(AgreementReduction d)=>
        $"Confirmed Break{d.Topic}Agreement with E{d.Peer}. State {d.State} -> {d.State}. "+
        $"{d.Topic} agreement {d.Prior} -> {d.Current}.";

    void CheckReduction(ActionWitness w,J row,J tool){
        var d=ReadReduction(w);
        bool effect=d!=null && tool.I("OrderRows")==1 && OwnSingleActionBound(w,row,tool,0,1,"diplomacy") &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") && DraftCancellationClock(tool,w.Before,w.After);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"diplomacy.AgreementReduced","verified",effect?"verified":"");
        if(!effect)return;
        var message=ReductionText(d!);
        bool exact=w.ExactReceiver>tool.I("ProviderCallSequence") && w.Primary.S("VerificationMessage")==message &&
            w.Body=="SUCCESS: "+message && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"diplomacy.AgreementLevels","exact",exact?"exact":"",
            w.Delivery??(w.ExactReceiver<=0?"MissingExactReceiver":null));
    }

    // Private comparison only. Never supply the other seat's simulation rows to a player.
    static bool ReductionSimulations(ActionWitness w,AgreementReduction d,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,d.First,w.Frame) || a.Snapshot.S("Token")=="" ||
            a.Snapshot.S("Token")!=b.Snapshot.S("Token") || a.Snapshot.I("Process")<1 ||
            a.Snapshot.I("Process")!=b.Snapshot.I("Process"))return false;
        int lastUpdate=-1;
        foreach(var (s,v,post) in new[]{(a,w.Before,false),(b,w.After,true)}){
            var root=s.Snapshot;var m=v.P("Meta");var shown=Peer(v,w.Seat,d.Peer);
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
                root.S("Game")!=m.S("GameId") || root.S("Load")!=m.S("LoadId") ||
                root.I("Frame")!=s.Frame || root.I("Turn")!=w.T || root.I("Tiles")!=(long)s.Width*s.Height ||
                m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height ||
                Stamp(root,"Utc") is not {} stamp || Stamp(m,"CapturedAtUtc") is not {} at || stamp>at ||
                root.I("BilateralReadback")!=1 || !HasRows(root,"Seats"))return false;
            int updated=-1;
            foreach(int owner in new[]{w.Seat,d.Peer}){
                int other=owner==w.Seat?d.Peer:w.Seat;
                if(root.List("Seats").Where(x=>x.I("Seat")==owner).Take(2).ToArray() is not [var holder] ||
                    !holder.B("IsAlive"))return false;
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=owner || !PublishedAt(sim.I("Frame"),s.Frame) || sim.I("BilateralReadback")!=1 ||
                    owner==w.Seat && (Digest(sim.GetRawText())!=s.NativeSha256 || Digest(s.Actual.GetRawText())!=s.NativeSha256) ||
                    sim.List("Partners").Where(x=>x.I("Peer")==other).Take(2).ToArray() is not [var link] ||
                    !UniqueKeys(link) || link.I("Viewer")!=owner || link.S("State")!=d.State || link.I("Since")!=d.Since ||
                    owner==w.Seat && !SameContact(link,shown,owner,other) ||
                    link.P("Agreement").ValueKind!=JsonValueKind.Null || link.I("Updated")<=lastUpdate ||
                    link.I("Updated")>sim.I("Frame") || updated>=0 && link.I("Updated")!=updated ||
                    post && link.I("Updated")<=a.Frame)return false;
                updated=link.I("Updated");
                foreach(string key in new[]{"Military","Cultural","Information","Economical"})
                    if(link.P("Levels").S(key)!=shown.P("CurrentLevels").S(key))return false;
            }
            lastUpdate=updated;
        }
        return true;
    }

    static TargetAssessment AgreementReductionTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Count(c=>c.Stage=="GameEffect" && c.Key=="diplomacy.AgreementReduced" && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Frame==w.Frame && c.Round==w.Round)!=1 ||
            ReadReduction(w) is not {} d || !ReductionSimulations(w,d,a,b))return Unread("NoJointAgreementReduction");
        return new("Match","BothPartiesReportOneAgreementLevelReduced");
    }
}
