using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record QueueCountProof(string State,int ProjectionLength,int PlayerLength,int NativeLength,
        int MatchedRows,int SharedPrefix,string? Sequence);
    // Keep the discrepancy and its original assessment. A queue-length match
    // cannot verify the order, technology identities, invested amounts or era.
    static QueueCountProof? ReviewScienceCount(J raw,J view,int seat,int turn,int frame,int scale,string basis)
    {
        var m=view.P("Meta");var science=view.P("Technology");var sim=raw.P("Simulation");
        if(basis!="AsOf" || turn<=0 || frame<0 || seat<0 || scale<=0 || m.I("Turn")!=turn ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || m.I("SeatObservationSequence")<=0 ||
            view.At("Economy.FixedPointScale").D()!=scale || !HasRows(view,"UnavailableSections") ||
            view.List("UnavailableSections").Any() ||
            ResolveFact(raw,view,seat,frame,scale,"Tech.Count",basis).Status!="SimulationAgreesWithPlayer" ||
            OrderedState(view,turn,seat,"") is not {} roster)return null;
        J actual=sim.P("Science");
        int clock=actual.I("Updated");
        var names=roster.Rows.Select(r=>r.S("DefinitionName")).ToArray();
        var projection=raw.List("Research").Select(r=>r.S("Definition")).ToArray();
        var native=actual.List("Rows").ToArray();
        if(clock<0 || clock>sim.I("Frame") || names.Length==0 || names.Length!=native.Length ||
            native.Any(x=>x.I("Index")<0 || x.I("EraIndex")<0 || !MemoryName(x.S("Definition"))) ||
            native.Select(x=>x.I("Index")).Distinct().Count()!=native.Length ||
            !Price39(science,"ResearchNet",out var rate) || !Price39(view.P("Economy"),"ResearchNet",out var other) ||
            rate!=other || science.P("ResearchStockExact").D() is not >=0)return null;
        int prefix=0;
        while(prefix<Math.Min(projection.Length,names.Length) && projection[prefix]==names[prefix])prefix++;
        QueueCountProof Result(string state,int n)=>new(state,projection.Length,names.Length,native.Length,n,prefix,
            state=="QueueAndCatalogMatch"?Digest(string.Join("\n",names)):null);
        for(int i=0;i<names.Length;i++){
            var row=roster.Rows[i];var model=native[i];
            var entry=science.List("AllTechnologies").Single(x=>x.S("DefinitionName")==names[i]);
            if(row.I("EraIndex")<0 || entry.I("EraIndex")<0 || !Price39(row,"Cost",out var cost) ||
                !Price39(row,"InvestedScience",out var spent) || !Price39(entry,"Cost",out var listed) ||
                !Price39(entry,"InvestedScience",out var invested) ||
                NativeDecimal(model.P("Cost"),scale) is not decimal real || real<0 ||
                NativeDecimal(model.P("Invested"),scale) is not decimal paid || paid<0)return null;
            if(names[i]!=model.S("Definition") || row.I("EraIndex")!=model.I("EraIndex") ||
                cost!=real || spent!=paid)return Result("DifferentNativeRow",i);
            if(entry.I("EraIndex")!=row.I("EraIndex") || listed!=cost || invested!=spent)return Result("DifferentCatalogRow",i);
        }
        if(!SameScience(actual,roster.Rows,science,seat,scale))return Result("DifferentQueueReading",names.Length);
        return Result("QueueAndCatalogMatch",names.Length);
    }
}