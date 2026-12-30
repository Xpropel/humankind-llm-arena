using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Keep mismatches scored at the player capture. This diagnostic reports only
    // the very next independently clocked state, even if it is still different.
    readonly List<object> rosterDrift=[];
    void FirstSubsequentRoster(J view,J snapshot,int seat,int turn,int frame,string hash)
    {
        var captured=Stamp(view.P("Meta"),"CapturedAtUtc");
        var nativeAt=Stamp(snapshot,"Utc");
        if(!captured.HasValue || !nativeAt.HasValue)return;
        var raw=snapshot.List("Seats").Single(x=>x.I("Seat")==seat);
        string[] Roster(J actor,bool native)=>actor.List("OwnArmies").Select(row=>{
            string id=row.P(native?"Id":"ArmyGuid").Value();
            string tile=row.P("TileIndex").Value();
            string[] ids=row.List(native?"Members":"Units").Select(x=>x.P(native?"Id":"UnitGuid").Value()).Order().ToArray();
            return id+"@"+tile+"["+string.Join(",",ids)+"]";
        }).Order().ToArray();
        var actual=Roster(raw,true);
        var shown=Roster(view.P("Military"),false);
        if(actual.SequenceEqual(shown))return;
        IEnumerable<J> AllSamples()
        {
            foreach(var x in samples.Where(a=>a.Key.turn==turn && a.Key.frame>=frame).OrderBy(a=>a.Key.frame))
                if(revisions.TryGetValue(x.Key,out var group)){foreach(var entry in group)yield return entry;}
                else yield return x.Value;
        }
        var later=AllSamples().FirstOrDefault(x=>Stamp(x,"Utc")>captured && Stamp(x,"Utc")>nativeAt);
        var next=later.Known()?Roster(later.List("Seats").Single(x=>x.I("Seat")==seat),true):null;
        bool? aligned=next==null?null:shown.SequenceEqual(next);
        var read=views.Where(x=>x.S("Sha256").Same(hash)).Select(x=>x.S("Stage")).Distinct().Order().ToArray();
        rosterDrift.Add(new{
            Turn=turn,Seat=seat,Frame=frame,ObservationStages=read,ViewSha256=hash,
            CapturedAt=captured,SampledAt=nativeAt,LagMs=Math.Round((captured.Value-nativeAt.Value).TotalMilliseconds,3),
            IndependentRoster=actual,PlayerRoster=shown,
            SubsequentFrame=later.P("Frame").D(),SubsequentAt=Stamp(later,"Utc"),
            SubsequentRoster=next,SameAsSubsequent=aligned,OriginalComparisonUnchanged=true
        });
    }
}