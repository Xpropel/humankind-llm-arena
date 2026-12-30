using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No LastRefuser or CrisisStatus channel in this observer. Compare the retained
    // multiset on the sender's side and both partner records as context only.
    // Display aliases and native allocator slots are deliberately never paired.
    static bool RefusalPublication(ActionWitness w,RefusedBundle d,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,d.First,w.Frame) || a.Scale!=1000 ||
           string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))return false;
        string[] reads=["TermReadback","PersonalReadback","BilateralReadback"];
        int previous=-1;
        J[]? saved=null;
        foreach(var (s,v,post) in new[]{(a,w.Before,false),(b,w.After,true)}){
            var root=s.Snapshot;var m=v.P("Meta");
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.I("Turn")!=w.T || root.I("Frame")!=s.Frame || root.I("Tiles")!=(long)s.Width*s.Height ||
               m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height ||
               root.S("Game")!=m.S("GameId") || root.S("Load")!=m.S("LoadId") ||
               Stamp(root,"BeganUtc") is not {} begin || Stamp(root,"Utc") is not {} end ||
               begin>end || !(end<=Stamp(m,"CapturedAtUtc")) || reads.Any(k=>root.I(k)!=1))return false;
            int updated=-1;
            foreach(int owner in new[]{w.Seat,d.Peer}){
                bool own=owner==w.Seat;int peer=own?d.Peer:w.Seat;
                if(root.List("Seats").Where(x=>x.I("Seat")==owner).ToArray() is not [var holder] || !holder.B("IsAlive"))return false;
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=owner || sim.I("Frame")!=(long)s.Frame+1 || reads.Any(k=>sim.I(k)!=1) ||
                   own && (!Digest(sim.GetRawText()).Same(s.NativeSha256) || !Digest(s.Actual.GetRawText()).Same(s.NativeSha256)) ||
                   sim.List("Partners").Where(x=>x.I("Peer")==peer).ToArray() is not [var link] ||
                   !UniqueKeys(link) || link.I("Viewer")!=owner || link.S("State")!="Peace" || link.I("Since")!=d.Since ||
                   link.P("Treaty").ValueKind!=JsonValueKind.Null ||
                   link.P("Stalled").ValueKind!=(own && !post?JsonValueKind.True:JsonValueKind.False) ||
                   link.I("Updated")<=previous || link.I("Updated")>sim.I("Frame") ||
                   updated>=0 && updated!=link.I("Updated") || post && link.I("Updated")<=a.Frame ||
                   !HasRows(sim,"OutgoingDemands"))return false;
                updated=link.I("Updated");
                var sent=sim.List("OutgoingDemands").OrderBy(x=>x.I("Slot")).ToArray();
                if(own){if(sent.Length>0)return false;continue;}
                if(sent.Length!=d.Ids.Length || sent.Select(x=>x.I("Slot")).Distinct().Count()!=sent.Length ||
                   sent.Any(x=>PublishedRetainedMoney(x,d.Peer,w.Seat,w.T)?.Facts!=d.Term) ||
                   saved!=null && saved.Zip(sent).Any(x=>!SameData(x.First,x.Second)))return false;
                saved=sent;
            }
            previous=updated;
        }
        return saved!=null;
    }

    static TargetAssessment RefusalContext(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        var game=rows.Where(x=>x.Stage=="GameEffect").ToArray();
        if(RetainedHistoricalClaims(w,a,b,game))
            return new("ContextOnly","HistoricalMoneySetRetainedStallClearedNoNativeRefuserOrCrisis");
        if(game.Count(x=>x.Key==RefusedBundleKey)!=1 || game.Any(x=>x.Turn!=w.T || x.Seat!=w.Seat ||
           x.Frame!=w.Frame || x.Round!=w.Round || x.Status!="Match") ||
           ReadRefusedBundle(w) is not {} d || !RefusalPublication(w,d,a,b))
            return DecisionTarget(w,a,b);
        return new("ContextOnly","StallClearedSameMoneyBundleNoNativeRefuserOrCrisis");
    }
}
