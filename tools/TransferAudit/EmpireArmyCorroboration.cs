using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Only scalars may leave this comparison. A matching count and two different
    // player observations do not recover or replace the missing panel input.
    sealed record EmpireArmyContext(int SimulationFrame,int SimulationArmies,int OtherProjectedFormations)
    {
        public string Scope=>"The F+1 simulation army roster matches the observer projection. "+
            "The count difference alone does not identify squadrons. Cross-frame rosters provide context only. "+
            "TotalMembers includes every army and squadron. The exact player page is missing. Scores are unchanged.";
        public EmpireAirBracket? CrossFrameRosters {get;init;}
    }
    sealed record EmpireAirBracket(int EarlierFrame,int LaterFrame,int MatchingSquadrons,int TotalMembers);

    // EmpireNativeRoster has already bound a single as-of projection to the panel.
    // Compare every simulation army, including its own members and occupied cell.
    // The remaining AI rows are not classified by subtraction.
    static HashSet<ulong>? EmpireArmyPartition(EmpireCountInput panel,EmpireRosterSource source)
    {
        var sim=source.Simulation;
        if(!DecisionKeys(sim) || sim.I("Seat")!=source.Map.Seat || !PublishedAt(sim.I("Frame"),panel.Clock.Frame) ||
           !HasRows(sim,"Armies") || sim.List("Armies").Any(x=>!DecisionKeys(x) ||
               x.I("OwnerEmpireIndex")!=source.Map.Seat ||
               x.P("TerritoryIndex").ValueKind!=K.Undefined &&
                   (!source.Rows.TryGetValue(RosterNumber(x.P("Id")),out var projected) ||
                    x.I("TerritoryIndex")!=projected.Territory)) ||
           ReadArmyList(sim,source.Map,2) is not {} direct || direct.Rows.Length!=panel.Armies)return null;
        var other=source.Rows.Keys.ToHashSet();
        foreach(var row in direct.Rows)
            if(!other.Remove(row.Id) || !source.Rows.TryGetValue(row.Id,out var projection) ||
               projection.Tile!=row.Tile || !projection.Members.SetEquals(row.Members))return null;
        return other.Count>0?other:null;
    }

    // Restrict context to the nearest verified pages on either side. Never skip an
    // intervening unknown or conflicting capture to find a pair that agrees.
    EmpireAirBracket? EmpireCrossFrameRosters(EmpirePanelDifference row,EmpireCountInput panel,
        EmpireRosterSource source,HashSet<ulong> other,Func<string,int,int,int,string,bool,J> read)
    {
        int t=row.Turn,e=row.Seat,f=row.Frame;
        var clock=panel.Clock;
        var images=decisionImages.Where(x=>x.Turn==t && x.Seat==e).ToArray();
        if(images.Where(x=>x.Opening).ToArray() is not [{Owner:>0 and <ulong.MaxValue,Clock:not null} opening])return null;
        var left=images.Where(x=>x.Clock?.Observation<clock.Observation).MaxBy(x=>x.Clock!.Value.Observation);
        var right=images.Where(x=>x.Clock?.Observation>clock.Observation).MinBy(x=>x.Clock!.Value.Observation);
        if(left?.Clock is not {} a || right?.Clock is not {} b || left.Opening || right.Opening ||
           a.Frame>=f || b.Frame<=f || !DecisionOrdered(a,clock) || !DecisionOrdered(clock,b) ||
           images.Any(x=>x.Frame>=a.Frame && x.Frame<=b.Frame &&
               (x.Clock==null || x.Owner!=opening.Owner || x.Clock.Value.Frame!=x.Frame)))return null;
        var indexed=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e).ToArray();
        var sequence=views.ToLookup(x=>x.I("Seq"));
        foreach(var index in indexed){
            int frame=index.I("SandboxFrame");
            if(frame<0)return null;
            if(frame<a.Frame || frame>b.Frame)continue;
            if(!DecisionKeys(index) || index.I("Seq")<=0 || sequence[index.I("Seq")].Count()!=1 ||
               string.IsNullOrWhiteSpace(index.S("RelativePath")) ||
               !UpperDigest(index.S("Sha256").ToUpperInvariant()) ||
               images.Where(x=>!x.Opening && x.Frame==frame && x.Digest.Same(index.S("Sha256"))).ToArray()
                   is not [{Clock:{} stamp}] || !EchoedProjectClock(index,stamp.Observation,stamp.Time) ||
               index.P("CapturedAtUtc").Known() && DecisionUtc(index,"CapturedAtUtc")!=stamp.Time)return null;
        }
        EmpireRosterCount? Verified(DecisionImage image,RetiredStamp expected,string stage)
        {
            if(indexed.Where(x=>x.I("SandboxFrame")==expected.Frame && image.Digest.Same(x.S("Sha256"))).ToArray()
                   is not [var index] || index.S("Stage")!=stage)return null;
            var v=read(index.S("RelativePath"),t,e,expected.Frame,index.S("Sha256"),false);
            var m=v.P("Meta");
            if(!DecisionKeys(v) || !DecisionKeys(m) || m.S("GameId")!=game || m.S("LoadId")!=load ||
               m.I("Turn")!=t || m.I("EmpireIndex")!=e || m.S("BridgeVersion")!="0.6.20" ||
               RosterNumber(m.P("EmpireGuid"))!=opening.Owner || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
               m.I("WorldWidth")!=source.Map.Width || m.I("WorldHeight")!=source.Map.Height ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               CivicPanelClock(m,"")!=expected || DecisionUtc(m,"CapturedAtUtc")!=expected.Time ||
               EmpirePlayerRoster(v,source,panel,expected,out var air) is not {} roster || !air.SetEquals(other))return null;
            return roster;
        }
        return Verified(left,a,"post_settle") is {} before && Verified(right,b,"pre_action") is {} after &&
            before.Members==after.Members ? new(a.Frame,b.Frame,other.Count,before.Members):null;
    }
}
