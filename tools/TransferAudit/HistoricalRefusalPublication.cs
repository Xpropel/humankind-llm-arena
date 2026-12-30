using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Observer 49 has the sender's active slots and both stall bits. Neither
    // LastRefuser nor CrisisStatus is read. A treaty grievance is unrelated.
    static bool RetainedHistoricalClaims(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] game)
    {
        if(game.Length!=3 || new[]{"diplomacy.Intent","diplomacy.Participants",RefusedDemandEvidenceKey}
               .Any(k=>game.Count(x=>x.Key==k)!=1) ||
           game.Any(x=>x.Stage!="GameEffect" || x.Status!="Match" || x.Turn!=w.T || x.Seat!=w.Seat ||
               x.Frame!=w.Frame || x.Round!=w.Round) ||
           ReadRefusedDemandEvidence(w) is not {} d || !WitnessPair(a,b,w.T,w.Seat,d.First,w.Frame) ||
           a.Scale!=1000 || string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) ||
           a.Snapshot.S("Token")!=b.Snapshot.S("Token") || a.Snapshot.I("Process")<1 ||
           a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))return false;

        J[]? initial=null;
        int previous=-1;
        foreach(var (sample,v,last) in new[]{(a,w.Before,false),(b,w.After,true)}){
            var root=sample.Snapshot;var meta=v.P("Meta");
            string[] gates=["TermReadback","PersonalReadback","BilateralReadback"];
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=1000 ||
               root.I("Turn")!=w.T || root.I("Frame")!=sample.Frame || root.I("Revision")<0 ||
               root.S("Phase") is not ("Update" or "LateUpdate") ||
               root.I("Tiles")!=(long)sample.Width*sample.Height || meta.I("WorldWidth")!=sample.Width ||
               meta.I("WorldHeight")!=sample.Height || root.S("Game")!=meta.S("GameId") ||
               root.S("Load")!=meta.S("LoadId") || Stamp(root,"BeganUtc") is not {} begin ||
               Stamp(root,"Utc") is not {} end || begin>end || !(end<=Stamp(meta,"CapturedAtUtc")) ||
               gates.Any(k=>root.I(k)!=1))return false;
            int updated=-1;
            foreach(int owner in new[]{w.Seat,d.Peer}){
                bool viewer=owner==w.Seat;
                int other=viewer?d.Peer:w.Seat;
                if(root.List("Seats").Where(x=>x.I("Seat")==owner).Take(2).ToArray() is not [var holder] ||
                   !holder.B("IsAlive"))return false;
                var sim=holder.P("Simulation");
                if(sim.I("Seat")!=owner || sim.I("Frame")!=(long)sample.Frame+1 || gates.Any(k=>sim.I(k)!=1) ||
                   viewer && (!Digest(sim.GetRawText()).Same(sample.NativeSha256) ||
                       !Digest(sample.Actual.GetRawText()).Same(sample.NativeSha256)) ||
                   sim.List("Partners").Where(x=>x.I("Peer")==other).Take(2).ToArray() is not [var link] ||
                   !UniqueKeys(link) || link.I("Viewer")!=owner || link.S("State")!="Peace" ||
                   link.I("Since")!=d.Since || link.P("Treaty").ValueKind!=JsonValueKind.Null ||
                   link.P("Agreement").ValueKind!=JsonValueKind.Null ||
                   link.P("Stalled").ValueKind!=(viewer&&!last?JsonValueKind.True:JsonValueKind.False) ||
                   link.I("Updated")<=previous || link.I("Updated")>sim.I("Frame") ||
                   updated>=0 && updated!=link.I("Updated") || last && link.I("Updated")<=a.Frame ||
                   !HasRows(sim,"OutgoingDemands"))return false;
                updated=link.I("Updated");
                var sent=sim.List("OutgoingDemands").ToArray();
                if(viewer){if(sent.Length!=0)return false;continue;}
                if(!last)initial=sent;
                else if(initial==null || !SameStallRoster(w.Before.P("Diplomacy").List("Demands").ToArray(),
                    w.After.P("Diplomacy").List("Demands").ToArray(),initial,sent,d.Peer,w.Seat,w.T))return false;
            }
            previous=updated;
        }
        return initial!=null;
    }
}
