using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Only called on the independently hashed, decoded seat opening. This is
    // separate from opening call and prompt coverage, which are never waived.
    readonly HashSet<(int Turn,int Seat,int Frame,int Count,string Hash)> releaseOpenings=[];

    void RememberReleaseOpening(J view,int turn,int seat,int frame,string hash)
    {
        var a=view.P("Meta");
        if(DecisionKeys(a) && a.I("Turn")==turn && a.I("EmpireIndex")==seat && a.I("SandboxFrame")==frame &&
           a.S("GameId")==game && a.S("LoadId")==load && a.B("IsAlive") && !a.P("WorldSeed").Known() &&
           HasRows(view,"UnavailableSections") && !view.List("UnavailableSections").Any() &&
           hash.Length==64 && hash.All(Uri.IsHexDigit))
            releaseOpenings.Add((turn,seat,frame,a.I("NumberOfMajorEmpires"),hash));
    }

    static bool ExplicitFalse(J obj,string key)=>obj.P(key).ValueKind==K.False;

    bool EliminationJournalBound(J[] played,J[] losses)
    {
        int previous=0;
        var seats=new HashSet<int>();
        foreach(var entry in losses){
            int t=entry.I("Turn");
            if(!UniqueKeys(entry) || !DecisionKeys(entry) || entry.EnumerateObject().Count()!=9 ||
               entry.I("Schema")!=1 || entry.S("Mode")!="EliminatedBeforeRelease" ||
               entry.S("RunId")!=id || entry.S("GameId")!=game || entry.S("LoadId")!=load ||
               t<=previous || played.Count(row=>row.I("Turn")==t)!=1 || !entry.List("Seats").Any())return false;
            int last=-1;
            foreach(var item in entry.List("Seats")){
                int e=item.I("Seat");
                if(!DecisionKeys(item) || item.EnumerateObject().Count()!=4 || e<=last ||
                   e>=m.I("NumberOfMajorEmpires") || !seats.Add(e) || !item.B("Controlled") ||
                   !ExplicitFalse(item,"OverviewAlive") || !ExplicitFalse(item,"ControlAlive"))return false;
                last=e;
            }
            previous=t;
        }
        return true;
    }

    static bool ReleaseLife(J doc,string key,int count,out bool[] alive)
    {
        var rows=doc.List(key).OrderBy(x=>x.I("EmpireIndex")).ToArray();
        alive=[];
        if(count<=0 || rows.Length!=count || rows.Where((v,i)=>!DecisionKeys(v) ||
           v.I("EmpireIndex")!=i || v.P("IsAlive").ValueKind is not (K.True or K.False)).Any())return false;
        alive=rows.Select(v=>v.B("IsAlive")).ToArray();
        return true;
    }

    static bool ReleaseIds(J list,int[] expected)
    {
        if(list.ValueKind!=K.Array)return false;
        var ids=new List<int>();
        foreach(var n in list.EnumerateArray()){
            if(n.ValueKind!=K.Number || !n.TryGetInt32(out int i))return false;
            ids.Add(i);
        }
        return ids.Order().SequenceEqual(expected.Order());
    }

    static bool ReleaseHook(J hook)=>DecisionKeys(hook) && hook.B("HookBound") && hook.B("Enabled") &&
        hook.I("ReadFailures")==0 && hook.I("ObservedForcedReleases")==0;

    bool OpeningControllers(J root,J row,int[] active,out bool[] opened)
    {
        opened=[];
        int t=row.I("Turn"),frame=row.I("OpeningFrame"),count=m.I("NumberOfMajorEmpires");
        var opening=root.P("MetricOpening");var policy=root.P("Config");var cfg=m.P("RedactedConfig");
        var controls=root.List("Control").ToArray();
        if(!UniqueKeys(root) || !DecisionKeys(root) || !DecisionKeys(row) || !DecisionKeys(opening) ||
           !DecisionKeys(policy) || !DecisionKeys(cfg) || root.I("Schema")!=1 ||
           root.S("Mode")!="IndependentPlayerOpening" || string.IsNullOrWhiteSpace(root.S("PreparationId")) ||
           string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
           root.S("RunId")!=id || root.S("GameId")!=game || root.S("LoadId")!=load ||
           count<2 || count!=root.I("NumberOfMajorEmpires") || cfg.I("EmpireCount")!=count ||
           !root.B("BarrierEnabled") || !root.B("RequireModelDecisions") || !cfg.B("RequireModelDecisions") ||
           !policy.B("Enabled") || !policy.B("HoldTurnUntilLlmReady") || !policy.B("SuppressNativeAiBrainOnLlmEmpires") ||
           !ExplicitFalse(policy,"AutoDelegateActiveBattlesOnEndTurn") || !policy.B("EnableTacticalBattles") ||
           !policy.B("RequireManualBattles") || !cfg.B("EnableTacticalBattles") || !cfg.B("RequireManualBattles") ||
           !ReleaseHook(root.P("ManualBattleWait")) || t<1 || frame<0 || !row.B("Played") ||
           root.I("Turn")!=t || root.I("SandboxFrame")!=frame || root.I("BarrierFrame")<frame ||
           opening.I("Turn")!=t || opening.I("Frame")!=frame || opening.S("Status")!=row.S("EndGameStatus") ||
           !PlayableReleaseStatus(opening) || !ReleaseLife(root,"Control",count,out var registered) ||
           !ReleaseLife(row,"Empires",count,out opened) || !ReleaseLife(opening,"Empires",count,out var initial) ||
           !registered.SequenceEqual(opened) || !initial.SequenceEqual(opened) ||
           controls.Any(v=>v.P("IsLlmControlled").ValueKind is not (K.True or K.False)))return false;
        var assigned=controls.Where(v=>v.B("IsLlmControlled")).Select(v=>v.I("EmpireIndex")).ToArray();
        var liveRows=controls.Where(v=>v.B("IsLlmControlled") && v.B("IsAlive")).ToArray();
        if(!ReleaseIds(policy.P("LlmControlledEmpireIndices"),assigned) ||
           (cfg.P("PlayerSeats").ValueKind==K.Null ? controls.Any(v=>v.B("IsAlive") && !v.B("IsLlmControlled")) :
                !ReleaseIds(cfg.P("PlayerSeats"),assigned)) ||
           !RosterEqual(active,liveRows.Select(v=>v.I("EmpireIndex")).ToArray()) ||
           liveRows.Any(v=>!ExplicitFalse(v,"IsEngineReady") || !ExplicitFalse(v,"HasSubmittedEndTurnForCurrentTurn")))
            return false;
        var hashes=root.List("ArchiveSeatSha256").ToArray();
        return RosterEqual(active,hashes.Select(v=>v.I("Seat")).ToArray()) && hashes.All(v=>DecisionKeys(v) &&
            releaseOpenings.Contains((t,v.I("Seat"),frame,count,v.S("Sha256"))));
    }

    static bool PlayableReleaseStatus(J observation)=>observation.S("Status") is
        "NotEnded" or "LastTurn" or "None" or "InProgress" or "Undefined";

    bool ReleaseTimeline(J row,J op,J claim,J[] played,bool[] opened,int[] active,int[] lost)
    {
        int t=row.I("Turn"),f=row.I("OpeningFrame"),count=opened.Length;
        var before=row.P("BeforeRelease");var gate=row.P("BeforeReadyWait");var after=row.P("Following");
        int b=before.I("Frame"),barrier=gate.I("BarrierFrame"),next=after.I("Turn");
        bool SameScope(J snapshot)=>new[]{("GameId",game),("LoadId",load),("RunId",id)}
            .All(a=>snapshot.P(a.Item1).ValueKind==K.Undefined || snapshot.S(a.Item1)==a.Item2);
        if(!DecisionKeys(before) || !DecisionKeys(after) || !ReleaseHook(gate) || !PlayableReleaseStatus(before) ||
           !SameScope(row) || !SameScope(before) || !SameScope(gate) || !SameScope(after) ||
           gate.P("LastCheckedTurn").Known() && (gate.I("LastCheckedTurn")<0 || gate.I("LastCheckedTurn")>t) ||
           before.I("Turn")!=t || gate.I("Turn")!=t || b<=f || b<op.I("BarrierFrame") || barrier<b ||
           claim.I("OverviewFrame")!=b || claim.I("BarrierFrame")!=barrier || after.I("Frame")<barrier ||
           row.I("RoundCapAutoFinalizedSessions")!=0 || row.List("RoundCapAutoFinalizedEmpires").Any() ||
           !ReleaseLife(before,"Empires",count,out var held) || !ReleaseLife(after,"Empires",count,out var following) ||
           held.Where((alive,i)=>alive && !opened[i]).Any() || following.Where((alive,i)=>alive && !held[i]).Any() ||
           !lost.SequenceEqual(active.Where(e=>!held[e]).Order()))return false;
        // An already eliminated seat cannot lose a second release, even if
        // an earlier row omitted the operator record.
        foreach(var prior in played.Where(x=>x.I("Turn")<t)){
            foreach(var snapshot in new[]{prior,prior.P("BeforeRelease"),prior.P("Following")})
                if(snapshot.Known() && (!ReleaseLife(snapshot,"Empires",count,out var life) ||
                   lost.Any(e=>!life[e])))return false;
        }
        // Following describes a later observation. A death first seen there
        // cannot remove a ready order owed at BeforeRelease, even on the same turn.
        if(after.S("Status")=="EndGame"){
            var result=m.P("GameResult");
            if(!m.B("ConfirmedGameEnd") || m.I("LastRecordedTurn")!=t || played.Any(x=>x.I("Turn")>t) ||
               next!=t && next!=t+1L)return false;
            if(m.S("Status")=="EndedWithoutScoreboard")return result.ValueKind==K.Null;
            return m.S("Status")=="Completed" && DecisionKeys(result) && result.S("GameId")==game &&
                result.S("LoadId")==load && result.I("Turn")==next && result.I("SandboxFrame")==after.I("Frame");
        }
        if(next!=t+1L || !PlayableReleaseStatus(after))return false;
        foreach(var later in played.Where(x=>x.I("Turn")>t)){
            if(later.I("OpeningFrame")<after.I("Frame") ||
               !ReleaseLife(later,"Empires",count,out var laterOpen) || lost.Any(e=>laterOpen[e]) ||
               laterOpen.Where((alive,i)=>alive && !following[i]).Any())return false;
            foreach(string key in new[]{"BeforeRelease","Following"}){
                var observation=later.P(key);
                if(observation.Known() && (!ReleaseLife(observation,"Empires",count,out var cohort) ||
                   lost.Any(e=>cohort[e])))return false;
            }
        }
        return true;
    }
}
