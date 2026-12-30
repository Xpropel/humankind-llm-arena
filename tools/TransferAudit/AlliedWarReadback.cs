using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record WarTermEvidence(int Peer,int Grievance,int Demand,bool Filed,string PublishedStatus,
        bool StoredValidity,string EffectiveMoneyValidity,string Scope,string Receipt,WarTrail? EarlierFiling=null);

    // EnginePersonal samples the sender's ongoing list and repeats the allocator's
    // storage bit as Valid. It calculates effective validity only for Money.
    // PublishedOwnGrievances is restricted to published cards. Absence of a
    // card after withdrawal cannot prove deletion from an allocator.
    static TargetAssessment AlliedTermTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        bool add=w.Kind=="grievance_action";
        var game=checks.Where(x=>x.Stage=="GameEffect").ToArray();
        var evidence=checks.Where(x=>x.Stage=="AlliedDemandBody" && x.Key==WarKey(add) &&
            x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame).ToArray();
        if(game.Count(x=>x.Key==WarKey(add))!=1 ||
           game.Any(x=>x.Turn!=w.T || x.Seat!=w.Seat || x.Round!=w.Round || x.Frame!=w.Frame || x.Status!="Match") ||
           ReadWarClaim(w) is not {} fact || !WitnessPair(a,b,w.T,w.Seat,fact.Start,w.Frame) ||
           a.Scale!=fact.Scale || !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
           return Unread("UnboundAlliedWarTerm");
        int previous=-1;bool? stored=null;
        var demand=fact.Term;
        foreach(var (s,v,linked) in new[]{(a,w.Before,!add),(b,w.After,add)}){
            var sim=s.Actual;var raw=s.Snapshot;var m=v.P("Meta");
            if(raw.I("Version")!=1 || raw.I("DetailSchema")!=3 || raw.I("One")!=s.Scale ||
               raw.I("Tiles")!=(long)s.Width*s.Height || s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") ||
               raw.I("Turn")!=w.T || raw.I("Frame")!=s.Frame || sim.I("Frame")!=(long)s.Frame+1 ||
               raw.S("Game")!=m.S("GameId") || raw.S("Load")!=m.S("LoadId") ||
               Stamp(raw,"BeganUtc") is not {} begin || Stamp(raw,"Utc") is not {} end ||
               begin>end || !(end<=Stamp(m,"CapturedAtUtc")) ||
               raw.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var seat] ||
               seat.P("Simulation").ValueKind!=JsonValueKind.Object || !UniqueKeys(sim) ||
               !Digest(sim.GetRawText()).Same(s.NativeSha256) ||
               !Digest(seat.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
               new[]{"TermReadback","PersonalReadback","BilateralReadback","EconomicReadback","OwnGrievanceReadback"}
                 .Any(k=>raw.I(k)!=1 || sim.I(k)!=1) ||
               !HasRows(sim,"OwnGrievances") || !HasRows(sim,"OutgoingDemands") ||
               !SenderDemandReading(s,w.Seat,demand.Target,fact.Since,fact.Balance,linked?demand:null,out int rev) ||
               sim.List("Partners").Single(r=>r.I("Peer")==demand.Target).P("War").ValueKind!=JsonValueKind.Null ||
               rev<=previous || s.Frame==b.Frame && rev<=a.Frame)return Unread("NoScopedAlliedWarTerm");
            previous=rev;
            var own=sim.List("OwnGrievances").ToArray();
            if(add || linked){
                if(own is not [var g] || g.I("Viewer")!=w.Seat || g.I("Peer")!=demand.Target ||
                   g.I("Slot")!=fact.Source || g.I("Observed")!=demand.Created || g.I("Duration")!=fact.Duration ||
                   g.S("Kind")!=demand.Kind || g.S("Gain")!=demand.Gain || g.P("Demand").D()!=(linked?demand.Slot:-1) ||
                   g.P("Renounced").ValueKind!=JsonValueKind.False || g.P("Superseded").ValueKind!=JsonValueKind.False)
                   return Unread("NoScopedAlliedGrievance");
            }else if(own.Length!=0)return Unread("ResidualAlliedGrievance");
            if(linked)stored=sim.List("OutgoingDemands").Single().B("StoredValidity");
        }
        var body=evidence is [{Status:"Match"}]?"FullExact":
            evidence is [{Status:"BoundActionCoreOnly"}]?"ActionCoreOnly":"Unconfirmed";
        return Observed(true,add?"OwnGrievanceAndActiveWarDemandLinked":"OwnActiveWarDemandRemovedNotCardDeletion")
            with{OwnAlliedTerm=new(demand.Target,fact.Source,demand.Slot,add,"Valid",stored!.Value,
                "NotApplicable","OwnActiveSlotOnlyNoAcceptanceOrParticipation",body)};
    }
}
