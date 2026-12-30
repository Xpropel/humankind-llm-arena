using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Operator check only. The sender's slot never enters the recipient's reply.
    // The native source reports a stored bit and publishes effective validity
    // only for money. Do not interpret either as confirmation of treaty effects.
    static TargetAssessment EnemyTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(ReadEnemyAction(w) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Start,w.Frame) ||
           rows.Where(x=>x.Stage=="GameEffect").ToArray() is not [{Status:"Match"} c] ||
           c.Turn!=w.T || c.Seat!=w.Seat || c.Round!=w.Round || c.Frame!=w.Frame ||
           c.Key!=EnemyKey(f.Accept) || a.Scale!=f.Scale ||
           string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || a.Snapshot.I("Process")!=b.Snapshot.I("Process"))
            return Unread("UnboundAllyClaim");
        int sender=f.Accept?f.Peer:w.Seat,recipient=f.Accept?w.Seat:f.Peer,previous=-1;
        decimal? peerFunds=null;
        foreach(var (s,post) in new[]{(a,false),(b,true)}){
            var root=s.Snapshot;var meta=(post?w.After:w.Before).P("Meta");
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.S("Game")!=meta.S("GameId") || root.S("Load")!=meta.S("LoadId") ||
               root.I("Frame")!=s.Frame || root.I("Turn")!=w.T || root.I("Tiles")!=(long)s.Width*s.Height ||
               s.Width!=meta.I("WorldWidth") || s.Height!=meta.I("WorldHeight") ||
               root.I("Revision")<0 || !(Stamp(root,"BeganUtc")<=Stamp(root,"Utc")) ||
               !(Stamp(root,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
               post && !(Stamp(a.Snapshot,"Utc")<Stamp(root,"BeganUtc")))return Unread("MissingAllyClock");
            int update=-1;
            foreach(int viewer in new[]{sender,recipient}){
                int other=viewer==sender?recipient:sender;
                if(root.List("Seats").Where(x=>x.I("Seat")==viewer).Take(2).ToArray() is not [var holder] ||
                   !holder.B("IsAlive"))return Unread("AbsentAllySeat");
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=viewer || !PublishedAt(sim.I("Frame"),s.Frame) ||
                   new[]{"BilateralReadback","PersonalReadback","EconomicReadback","TermReadback"}.Any(k=>root.I(k)!=1 || sim.I(k)!=1) ||
                   !UniqueKeys(sim.P("Partners")) || !UniqueKeys(sim.P("Balances")) ||
                   !UniqueKeys(sim.P("OutgoingDemands")) || !HasRows(sim,"OutgoingDemands") ||
                   viewer==w.Seat && (Digest(sim.GetRawText())!=s.NativeSha256 || !s.Actual.Known() || Digest(s.Actual.GetRawText())!=s.NativeSha256) ||
                   sim.List("Partners").Where(x=>x.I("Peer")==other).Take(2).ToArray() is not [var link] ||
                   link.I("Viewer")!=viewer || link.I("Updated")<=previous || link.I("Updated")>sim.I("Frame") ||
                   post && link.I("Updated")<=a.Frame || update>=0 && link.I("Updated")!=update ||
                   NativeDecimal(sim.At("Balances.Money"),s.Scale) is not decimal current)return Unread("MissingAllyPair");
                update=link.I("Updated");
                if(link.S("State")!="Peace" || link.I("Since")!=f.Since ||
                   link.P("Treaty").ValueKind!=JsonValueKind.Null || link.P("Stalled").ValueKind!=JsonValueKind.False)return Unread("UnboundBilateralState");
                if(viewer==w.Seat){
                    if(current!=f.Funds)return Observed(false,"AllyClaimOwnBalanceConflict");
                }else if(!post)peerFunds=current;
                else if(peerFunds!=current)return Unread("ConcurrentCounterpartyBalance");
                var terms=sim.List("OutgoingDemands").ToArray();
                if(viewer!=sender || f.Accept==post){
                    if(terms.Length!=0)return Unread("ConcurrentOrRetainedClaim");
                    continue;
                }
                if(terms is not [var term] || term.I("Viewer")!=sender || term.I("Target")!=recipient ||
                   term.I("Slot")<0 || !f.Accept && term.I("Slot")!=f.Index || term.I("Created")!=f.Created ||
                   term.S("Kind")!=EnemyKind || term.S("Gain")!="DiplomaticAction" || term.I("Count")!=1 ||
                   !term.B("Active") || term.P("Valid").ValueKind!=JsonValueKind.False ||
                   term.P("StoredValidity").ValueKind!=JsonValueKind.False || term.P("Money").ValueKind!=JsonValueKind.Null ||
                   term.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null)return Unread("NoUniqueAllyTerm");
            }
            previous=update;
        }
        return Observed(true,f.Accept?"ReviewedActionDemandClosedNotAllianceChange":"OutgoingActionDemandFiledNotValidityOrAcceptance");
    }
}
