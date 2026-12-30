using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // EngineSample47 records war status and money but contains no private surrender
    // editor. A state refresh cannot independently prove opening, editing or sending.
    static TargetAssessment WinTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(ReadWinTerms(w) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.First,w.Frame) ||
           rows.Where(x=>x.Stage=="GameEffect").ToArray() is not [{Status:"Match"} c] ||
           c.Turn!=w.T || c.Seat!=w.Seat || c.Round!=w.Round || c.Frame!=w.Frame ||
           c.Key!=WinStepKey(f.Step) || a.Scale!=f.Scale ||
           string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || a.Snapshot.I("Process")!=b.Snapshot.I("Process"))
            return Unread("UnboundWinnerTerms");
        bool accept=f.Step==WinStep.Accept;
        decimal? priorPeer=null;int previous=-1;
        foreach(var (s,post) in new[]{(a,false),(b,true)}){
            var root=s.Snapshot;var meta=(post?w.After:w.Before).P("Meta");
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.S("Game")!=meta.S("GameId") || root.S("Load")!=meta.S("LoadId") ||
               root.I("Frame")!=s.Frame || root.I("Turn")!=w.T || root.I("Tiles")!=(long)s.Width*s.Height ||
               s.Width!=meta.I("WorldWidth") || s.Height!=meta.I("WorldHeight") ||
               root.I("Revision")<0 || !(Stamp(root,"BeganUtc")<=Stamp(root,"Utc")) ||
               !(Stamp(root,"Utc")<=Stamp(meta,"CapturedAtUtc")) ||
               post && !(Stamp(a.Snapshot,"Utc")<Stamp(root,"BeganUtc")))return Unread("MissingTermsClock");
            bool peace=post && accept;int update=-1;
            foreach(int viewer in new[]{w.Seat,f.Peer}){
                int other=viewer==w.Seat?f.Peer:w.Seat;
                if(root.List("Seats").Where(x=>x.I("Seat")==viewer).Take(2).ToArray() is not [var holder] ||
                   !holder.B("IsAlive"))return Unread("AbsentTermsSeat");
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=viewer || !PublishedAt(sim.I("Frame"),s.Frame) ||
                   new[]{"BilateralReadback","EconomicReadback"}.Any(k=>root.I(k)!=1 || sim.I(k)!=1) ||
                   !UniqueKeys(sim.P("Partners")) || !UniqueKeys(sim.P("Balances")) ||
                   viewer==w.Seat && (Digest(sim.GetRawText())!=s.NativeSha256 || Digest(s.Actual.GetRawText())!=s.NativeSha256) ||
                   sim.List("Partners").Where(x=>x.I("Peer")==other).Take(2).ToArray() is not [var link] ||
                   link.I("Viewer")!=viewer || link.I("Updated")<=previous || link.I("Updated")>sim.I("Frame") ||
                   post && link.I("Updated")<=a.Frame || update>=0 && link.I("Updated")!=update ||
                   NativeDecimal(sim.At("Balances.Money"),s.Scale) is not decimal current)return Unread("MissingTermsPair");
                var war=link.P("War");update=link.I("Updated");
                if(link.S("State")!=(peace?"Peace":"War") || link.I("Since")!=(peace?w.T:f.War) ||
                   (peace?war.ValueKind!=JsonValueKind.Null:war.I("Turn")!=f.War || war.I("Initiator")!=f.Starter))
                    return Observed(false,"SurrenderWarStateConflict");
                if(viewer==w.Seat){
                    if(current!=(post?f.End:f.Start))return Observed(false,"SurrenderOwnBalanceConflict");
                }else if(!post)priorPeer=current;
                else if(priorPeer==null || current-priorPeer!=(accept?f.Terms.Quote:0m))
                    return accept?Observed(false,"SurrenderCounterpartAmount"):Unread("ConcurrentPeerBalance");
            }
            previous=update;
        }
        // No credit for a transfer of territory. The winner may already hold it.
        return accept?Observed(true,"WarToPeaceAndOppositeReparationDeltas"):
            new("ContextOnly",f.Step==WinStep.Send?"WarPairWithoutSubmissionReadback":"WarPairWithoutSurrenderEditor");
    }
}
