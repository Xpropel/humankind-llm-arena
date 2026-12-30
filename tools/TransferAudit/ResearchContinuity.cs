using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Follow an initial research investment into the next opening and retain
    // conflicting AI snapshots separately. No later observation can repair a
    // difference that was measured in the original frame.
    sealed record SciencePoint(int Turn,int Seat,int Frame,DateTimeOffset? CapturedAt,string Source,
        decimal? Stock,decimal? Rate,int Count,string[] Names,decimal? HeadInvested,decimal? HeadCost);
    readonly Dictionary<(int t,int e),SciencePoint> firstResearch=[];
    readonly List<object> transitions=[];
    static SciencePoint? ObservedResearch(J v){
        var q=v.P("Technology");var info=v.P("Meta");
        if(!q.B("QueueObserved") || q.I("QueueViewerEmpireIndex")!=info.I("EmpireIndex") ||
            q.P("Queue").ValueKind!=JsonValueKind.Array)return null;
        var entries=q.List("Queue").ToArray();
        var names=entries.Select(x=>x.S("DefinitionName")).ToArray();
        if(names.Any(x=>x==""||x.Length>150||x.Any(c=>c!='_'&&!char.IsAsciiLetterOrDigit(c))) ||
            entries.Where((x,i)=>x.I("QueueIndex")!=i).Any() || names.Distinct().Count()!=entries.Length)return null;
        var row=entries.FirstOrDefault();
        return new(info.I("Turn"),info.I("EmpireIndex"),info.I("SandboxFrame"),Stamp(info,"CapturedAtUtc"),
            Safe(q.S("QueueSource")),q.P("ResearchStockExact").D(),q.P("ResearchNetExact").D(),names.Length,names,
            row.P("InvestedScienceExact").D(),row.P("CostExact").D());
    }
    void RecordInitialResearch(ActionWitness w)
    {
        var prior=ObservedResearch(w.Before);var result=ObservedResearch(w.After);
        if(prior is not {Count:0} || result is not {Count:1} || w.Args.S("op")!="add" ||
            result.Names[0]!=w.Parameters.S("technologyName"))return;
        var priorNode=w.Before.P("Technology").List("AllTechnologies").Where(x=>x.S("DefinitionName")==result.Names[0]).ToArray();
        decimal? baseInvestment=priorNode.Length==1 && priorNode[0].P("IsInQueue").ValueKind==JsonValueKind.False
            ?priorNode[0].P("InvestedScienceExact").D():null;
        bool comparable=baseInvestment>=0 && prior.Source=="Simulation.TechnologyQueue" && prior.Source==result.Source &&
            prior.Stock>=0 && result.Stock>=0 && result.HeadInvested>=0 && result.HeadCost>prior.Stock+baseInvestment &&
            result.HeadCost>result.HeadInvested;
        string Text(decimal? n)=>n.HasValue?Number(n.Value):"";
        CheckValue("ResearchStock",w.T,w.Seat,w.Round,w.Frame,"ReleasedIntoHead",Text(prior.Stock-result.Stock),
            Text(result.HeadInvested-baseInvestment),comparable?null:"NotComparable");
        firstResearch.TryGetValue((w.T+1,w.Seat),out var next);
        bool same=next is {Count:>0} && next.Names[0]==result.Names[0];
        var previous=next is null?null:next.Names.FirstOrDefault();
        decimal? advanced=same?next!.HeadInvested-result.HeadInvested:null;
        CheckValue("LaterResearch",w.T,w.Seat,w.Round,w.Frame,"Head",result.Names[0],previous??"",
            next==null?(live?"Pending":"NoOpening"):same?"Match":"ChangedOrCompleted");
        // This rate is not guaranteed to remain constant until turn resolution.
        // State the observed change without assuming a payment or an exact forecast.
        var observations=new List<object>();
        if(referenceToken!=null){
            var relevant=samples.Where(x=>x.Key.turn==w.T && x.Key.frame>=w.Frame ||
                next!=null && x.Key.turn==next.Turn && x.Key.frame<=next.Frame).OrderBy(x=>x.Key.frame);
            string last="";int firstFrame=-1;
            foreach(var item in relevant){
                var candidates=revisions.TryGetValue(item.Key,out var group)?group:[item.Value];
                foreach(var sample in candidates){
                    var raw=sample.List("Seats").Single(x=>x.I("Seat")==w.Seat);
                    var data=raw.P("Research");
                    if(data.ValueKind!=JsonValueKind.Array)continue;
                    var records=data.EnumerateArray().ToArray();
                    string[] names=records.Select(x=>Safe(x.S("Definition"))).ToArray();
                    var top=records.FirstOrDefault();
                    decimal? invested=top.P("Invested").D()/sample.I("One");
                    var sim=raw.P("Simulation");
                    bool aligned=sim.I("Seat")==w.Seat && PublishedAt(sim.I("Frame"),item.Key.frame);
                    var department=aligned?sim.P("Science"):default;
                    var direct=department.List("Rows").ToArray();
                    string[]? simNames=department.Known()?direct.Select(x=>Safe(x.S("Definition"))).ToArray():null;
                    decimal? simInvested=direct.FirstOrDefault().P("Invested").D()/sample.I("One");
                    string signature=item.Key.turn+"#"+string.Join("|",names)+"#"+Text(invested)+"#"+
                        (simNames==null?"?":string.Join("|",simNames))+"#"+Text(simInvested);
                    if(signature==last || firstFrame>=0 && item.Key.frame<firstFrame)continue;
                    firstFrame=item.Key.frame;last=signature;
                    observations.Add(new{Turn=item.Key.turn,Frame=item.Key.frame,Revision=sample.I("Revision"),Utc=Stamp(sample,"Utc"),
                        AIItems=names,AIInvested=invested,DepartmentItems=simNames,DepartmentInvested=simInvested});
                }
            }
        }
        transitions.Add(new{Before=prior,PreviousInvestment=baseInvestment,Accepted=result,NextOpening=next,SameHead=same,ProgressDelta=advanced,
            MatchesInitialRate=advanced!=null && result.Rate.HasValue?(bool?)(advanced==result.Rate):null,ObservedChanges=observations,
            ObservationScope="ObservedChanges covers frame numbers, including revisions outside the observation times. ClockWindow is separate, limited to the selected readings and intervening samples. No cause or receipt inferred.",
            ClockWindow=StudyWindow(result,next)});
    }

    // The legacy ObservedChanges sequence intentionally remains the entire
    // frame range. This separate window excludes revisions outside the two
    // capture clocks. It never replaces a sampled value or a delivery check.
    sealed record StudyWindowRow(int Turn,int Frame,int Revision,string Position,int QueueStamp,int BookStamp,
        int DepartmentCount,int ProjectionCount,int HeadIndex,int Era,decimal Invested,decimal Cost,
        int? SameItemProjectionSlot,decimal? ProjectedInvestment,decimal? ProjectedCost);
    object? StudyWindow(SciencePoint first,SciencePoint? next)
    {
        if(next==null || first.Seat<0 || next.Seat!=first.Seat || next.Turn!=first.Turn+1 ||
           first.Frame<0 || next.Frame<=first.Frame || first.CapturedAt is not {} a ||
           next.CapturedAt is not {} b || a>=b || first.Source!="Simulation.TechnologyQueue" ||
           next.Source!=first.Source || !revisions.TryGetValue((first.Turn,first.Frame),out var lower) ||
           !revisions.TryGetValue((next.Turn,next.Frame),out var upper))return null;
        int begin=RevisionFor(lower,a),end=RevisionFor(upper,b);
        if(begin<0 || end<0)return null;
        var anchor=lower[begin];var opening=upper[end];
        if(anchor.I("One")!=1000 || anchor.S("Game")=="" || anchor.S("Load")=="" ||
           anchor.S("Token")=="" || anchor.I("Process")<=0 || anchor.I("Tiles")<=0 ||
           new[]{"One","Game","Load","Token","Process","Tiles"}.Any(k=>!SameData(anchor.P(k),opening.P(k))))return null;
        bool Endpoint(ScienceRead p,SciencePoint point,int revision)=>
            point.Count==p.Native.Length && p.R==revision && p.F==point.Frame &&
            point.Names.SequenceEqual(p.Native.Select(x=>x.Key)) && point.HeadInvested==p.Native[0].Invested/1000m &&
            point.HeadCost==p.Native[0].Cost/1000m && point.Stock==p.Stock/1000m &&
            point.Rate==p.Science.I("Rate")/1000m;
        int earlier=0,later=0,unknown=0,inside=0;
        var rows=new List<StudyWindowRow>();
        var frames=revisions.Where(pair=>pair.Key.turn==first.Turn && pair.Key.frame>=first.Frame ||
            pair.Key.turn==next.Turn && pair.Key.frame<=next.Frame).OrderBy(pair=>pair.Key.turn).ThenBy(pair=>pair.Key.frame);
        DateTimeOffset? previous=null;
        foreach(var ((turn,frame),group) in frames)
        for(int i=0;i<group.Count;i++){
            var sample=group[i];
            if(sample.I("Turn")!=turn || sample.I("Frame")!=frame || sample.I("Revision")!=i ||
               Stamp(sample,"BeganUtc") is not {} start || Stamp(sample,"Utc") is not {} finish || start>finish ||
               previous.HasValue && start<=previous.Value)return null;
            previous=finish;
            if(turn==first.Turn && frame==first.Frame && i<begin){earlier++;continue;}
            if(turn==next.Turn && frame==next.Frame && i>end){later++;continue;}
            bool left=sample.Equals(anchor),right=sample.Equals(upper[end]);
            if(left && finish>a || !left && start<=a || finish>b)return null;
            inside++;
            if(QueuePublication(sample,turn==first.Turn?anchor:opening,first.Seat) is not {} p){
                if(left || right)return null;
                unknown++;continue;
            }
            if(left && !Endpoint(p,first,begin) || right && !Endpoint(p,next,end))return null;
            var top=p.Native[0];
            int slot=Array.FindIndex(p.Projected,x=>x.Key==top.Key && x.Era==top.Era);
            rows.Add(new(turn,frame,i,left?"AcceptedAsOf":right?"OpeningAsOf":"Between",p.Updated,p.CatalogStamp,
                p.Native.Length,p.Projected.Length,p.Science.P("Rows")[0].I("Index"),top.Era,top.Invested/1000m,top.Cost/1000m,
                slot<0?null:slot,slot<0?null:p.Projected[slot].Invested/1000m,slot<0?null:p.Projected[slot].Cost/1000m));
        }
        if(rows.Count<2 || rows[0].Position!="AcceptedAsOf" || rows[^1].Position!="OpeningAsOf")return null;
        return new{DiagnosticOnly=true,ScoreCredit=0,EarlierRevisions=earlier,LaterRevisions=later,Inside=inside,
            UnknownInside=unknown,Rows=rows};
    }
}