using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A view is identified by its verified byte digest. A shared seat/frame, observation
    // number or selected revision is never sufficient to transplant a project reading.
    sealed record ProjectViewKey(int Turn,int Seat,int Frame,long Observation,string CaptureClockSha256,
        string ViewSha256,int Revision,int SimulationFrame,string SimulationSha256,bool FirstComparedAtFrame);
    sealed record ProjectViewCell(ProjectViewKey View,string City,int Slot,string Field,ProjectAmount Reading,StampedHead? Head);
    readonly List<ProjectViewCell> projectViewCells=[];
    readonly Dictionary<string,int> unboundProjectFields=new(StringComparer.Ordinal);

    ProjectViewKey? ProjectViewSource(J sample,J owner,J view,int t,int seat,int frame,int unit,string basis,string hash,bool first)
    {
        var meta=view.P("Meta");var seq=meta.P("SeatObservationSequence");
        int rev=sample.I("Revision");
        if(t<1 || seat<0 || frame<0 || unit<=0 || basis!="AsOf" || string.IsNullOrWhiteSpace(game) ||
           string.IsNullOrWhiteSpace(load) || hash.Length!=64 || !hash.All(char.IsAsciiHexDigit) ||
           hash!=hash.ToLowerInvariant() && hash!=hash.ToUpperInvariant() ||
           meta.S("GameId")!=game || meta.S("LoadId")!=load || meta.I("Turn")!=t || meta.I("EmpireIndex")!=seat ||
           meta.I("SandboxFrame")!=frame || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
           view.At("Economy.FixedPointScale").D()!=unit || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           seq.ValueKind!=JsonValueKind.Number || !seq.TryGetInt64(out long obs) || obs<1 ||
           Stamp(meta,"CapturedAtUtc") is not {} captured || rev<0 || ProjectVersion(sample)!=1 ||
           sample.I("Turn")!=t || sample.I("Frame")!=frame || sample.I("One")!=unit ||
           sample.S("Game")!=game || sample.S("Load")!=load ||
           !revisions.TryGetValue((t,frame),out var list) || rev>=list.Count || !list[rev].Equals(sample) ||
           RevisionFor(list,captured)!=rev || Stamp(sample,"BeganUtc") is not {} begin ||
           Stamp(sample,"Utc") is not {} end || begin>end || end>captured ||
           sample.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var actual] ||
           !actual.Equals(owner) || !directByView.TryGetValue(hash,out var source) ||
           source.Turn!=t || source.Viewer!=seat || source.Frame!=frame || source.Scale!=unit ||
           !source.Snapshot.Equals(sample) || !source.Actual.Equals(owner.P("Simulation")) ||
           source.Width!=meta.I("WorldWidth") || source.Height!=meta.I("WorldHeight") ||
           source.Actual.I("ProjectReadback")!=1 || !HasRows(source.Actual,"Projects") ||
           !PublishedAt(source.Actual.I("Frame"),frame))return null;
        return new(t,seat,frame,obs,Digest(captured.UtcTicks.ToString(CultureInfo.InvariantCulture)),
            hash.ToUpperInvariant(),rev,source.Actual.I("Frame"),source.NativeSha256,first);
    }

    void IndexProjectField(ProjectViewKey? key,string city,int slot,string field,ProjectAmount amount,StampedHead? head)
    {
        if(key==null || !PositiveId(city) || slot<0 || field is not ("Cost" or "Invested")){
            string cause=key==null?"UnboundView":"InvalidIdentity";
            unboundProjectFields[cause]=unboundProjectFields.GetValueOrDefault(cause)+1;
            return;
        }
        projectViewCells.Add(new(key,city,slot,field,amount,head));
    }

    object ProjectViewIndex()
    {
        var views=projectViewCells.Select(x=>x.View).Distinct().ToArray();
        var collisions=views.GroupBy(k=>k.ViewSha256).Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet();
        var rows=new List<object>();
        var byFrame=views.ToLookup(k=>(k.Turn,k.Seat,k.Frame));
        var byObservation=views.ToLookup(k=>(k.Turn,k.Seat,k.Observation));
        foreach(var group in projectViewCells.GroupBy(x=>(x.View.ViewSha256,x.City,x.Slot))){
            var key=group.First().View;
            var related=byObservation[(key.Turn,key.Seat,key.Observation)];
            bool conflict=related.Any(q=>q.Frame!=key.Frame || q.CaptureClockSha256!=key.CaptureClockSha256 ||
                q.Revision!=key.Revision || q.SimulationSha256!=key.SimulationSha256);
            bool duplicate=collisions.Contains(key.ViewSha256) || group.Count()!=2 || group.Count(r=>r.Field=="Cost")!=1;
            var cost=duplicate?null:group.Single(r=>r.Field=="Cost").Reading;
            var invested=duplicate?null:group.Single(r=>r.Field=="Invested").Reading;
            bool totals=!conflict && cost!=null && invested!=null && cost.Parent!="" && cost.Parent==invested.Parent &&
                cost.Compared && invested.Compared && cost.Status=="ProjectTotalMatches" && invested.Status=="ProjectTotalMatches" &&
                cost.Sources!=null && invested.Sources!=null &&
                !AmountScope(cost).EndsWith("Mismatch",StringComparison.Ordinal) &&
                !AmountScope(invested).EndsWith("Mismatch",StringComparison.Ordinal);
            object? Value(ProjectAmount? x)=>x==null || duplicate || conflict?null:new{
                Assessment=AmountScope(x),x.Status,x.Sources,CitySimulation=x.Local,CityProjection=x.Projection,
                CityUi=x.Ui,ProjectSimulation=x.Simulation,ProjectView=x.PlayerProject,DisplayedQueue=x.Shown};
            rows.Add(new{key.Turn,key.Seat,key.Frame,SeatObservationSequence=key.Observation,key.CaptureClockSha256,
                key.ViewSha256,key.Revision,key.SimulationFrame,key.SimulationSha256,key.FirstComparedAtFrame,
                ViewsAtFrame=byFrame[(key.Turn,key.Seat,key.Frame)].Select(r=>r.ViewSha256).Distinct().Count(),
                ViewsWithThisObservationNumber=related.Select(r=>r.ViewSha256).Distinct().Count(),group.Key.City,group.Key.Slot,
                Status=duplicate?"AmbiguousViewOrField":conflict?"ObservationClockConflict":
                    totals?"ProjectTotalsVerified":"UnboundAmounts",Cost=Value(cost),Invested=Value(invested),
                HeadAmountsAtQueueStamp=totals && group.Key.Slot==0 && related.Count()==1
                    ? group.Single(r=>r.Field=="Invested").Head : null});
        }
        return new{DiagnosticOnly=true,Scope="Address by the exact view and native digests. Project totals do not prove city amounts or delivery.",
            UnboundFields=unboundProjectFields,Rows=rows};
    }
}
