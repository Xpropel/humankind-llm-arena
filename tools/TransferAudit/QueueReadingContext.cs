using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Secondary explanation only. No replacement for the chosen as-of sample
    // or the original field status. No value is recovered from a later read.
    sealed record QueueSources(string Projection,string City,string Presentation);
    sealed record QueueReading(string Basis,string? Repeat,int? LaterRevision=null,string? LaterDiagnostic=null,
        QueueSources? Cost=null,QueueSources? Invested=null);
    readonly record struct ScienceCell(string Key,int Era,int Cost,int Invested);

    static string QuantityShape(J raw,bool fixedPoint)
    {
        if(raw.ValueKind==JsonValueKind.Undefined)return "Absent";
        if(raw.ValueKind==JsonValueKind.Null)return "Null";
        if(raw.ValueKind!=JsonValueKind.Number || raw.D() is not decimal value)return "Invalid";
        if(fixedPoint){
            if(!raw.TryGetInt32(out int n))return "Invalid";
            if(n==int.MaxValue)return "MaxSentinel";
            if(n==int.MinValue)return "MinSentinel";
        }
        return value<0?"Negative":value==0?"Zero":"Positive";
    }

    static QueueSources LocalSources(J agent,J local,J shown,string field)=>new(
        QuantityShape(agent.P(field),true),QuantityShape(local.P(field),true),
        QuantityShape(shown.P("Presentation").P("Production"+field+"Exact"),false));

    static ScienceCell[]? ScienceCells(J items,bool native)
    {
        if(items.ValueKind!=JsonValueKind.Array || items.GetArrayLength()>1024)return null;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var indexes=new HashSet<int>();
        var result=new List<ScienceCell>();
        foreach(var row in items.EnumerateArray()){
            string name=row.S("Definition");
            int era=row.I("EraIndex"),cost=row.I("Cost"),paid=row.I("Invested");
            if(!MemoryName(name) || !names.Add(name) || era is <0 or int.MaxValue || cost is <0 or int.MaxValue ||
                paid is <0 or int.MaxValue || native && (row.I("Index") is <0 or int.MaxValue || !indexes.Add(row.I("Index"))))return null;
            result.Add(new(name,era,cost,paid));
        }
        return result.ToArray();
    }

    static string? ProjectionShape(ScienceCell[] ai,ScienceCell[] direct)
    {
        if(ai.SequenceEqual(direct))return null;
        if(ai.Length==0 && direct.Length>0)return "EmptyProjection";
        if(ai.Length!=direct.Length)
            return ai.Length<direct.Length && ai.SequenceEqual(direct.Take(ai.Length))?"ProjectedPrefix":"DifferentLength";
        if(ai.Zip(direct).All(pair=>pair.First.Key==pair.Second.Key && pair.First.Cost==pair.Second.Cost &&
            pair.First.Era==pair.Second.Era))return "InvestedOnly";
        if(ai.OrderBy(x=>x.Key,StringComparer.Ordinal).SequenceEqual(
            direct.OrderBy(x=>x.Key,StringComparer.Ordinal)))return "OrderOnly";
        return "OtherProjectionDifference";
    }

    string? RepeatedReading(Discrepancy d)
    {
        if(d.Stage!="NativeQueueRepeat")return null;
        var earlier=discrepancies.Where(x=>x.Stage=="NativeQueue" && x.Turn==d.Turn && x.Seat==d.Seat &&
            x.Frame==d.Frame && x.Field==d.Field).Take(2).ToArray();
        if(earlier is not [var first] || first.Clock!="AsOf" || d.Clock!="AsOf")return "NoComparableFirst";
        if(first.Revision!=d.Revision)return "DifferentRevision";
        if(d.Projection.Length==0 || d.Shown.Length==0 || d.Simulation.Length==0 ||
            first.QueueReading==null || first.Result!=d.Result)return "NotComparable";
        return first.Projection==d.Projection && first.Shown==d.Shown && first.Simulation==d.Simulation?
            "SameRevisionAndReadings":"SameRevisionChangedReadings";
    }

    QueueReading? ExplainQueue(J sample,J raw,J view,Discrepancy d)
    {
        var meta=view.P("Meta");
        int scale=sample.I("One"),rev=d.Revision;
        if(d.Stage is not ("NativeQueue" or "NativeQueueRepeat") || d.Clock!="AsOf" ||
            d.Seat<0 || d.Turn<1 || d.Frame<0 || scale<=0 || meta.I("EmpireIndex")!=d.Seat ||
            meta.I("Turn")!=d.Turn || meta.I("SandboxFrame")!=d.Frame || !meta.B("IsAlive") ||
            meta.S("GameId")=="" || meta.S("LoadId")=="" || view.At("Economy.FixedPointScale").D()!=scale ||
            !revisions.TryGetValue((d.Turn,d.Frame),out var group) || rev<0 || rev>=group.Count ||
            Stamp(meta,"CapturedAtUtc") is not {} at || RevisionFor(group,at)!=rev ||
            !group[rev].Equals(sample) && group[rev].GetRawText()!=sample.GetRawText())return null;
        J ReadSeat(J captured,int index)
        {
            if(captured.S("Game")!=meta.S("GameId") || captured.S("Load")!=meta.S("LoadId") ||
                captured.I("One")!=scale || captured.I("Turn")!=d.Turn || captured.I("Frame")!=d.Frame ||
                captured.I("Revision")!=index || captured.List("Seats").Where(x=>x.I("Seat")==d.Seat)
                  .Take(2).ToArray() is not [var seat] || seat.At("Simulation.Seat").D()!=d.Seat ||
                !PublishedAt(seat.P("Simulation").I("Frame"),d.Frame))return default;
            return seat;
        }
        var selected=ReadSeat(sample,rev);
        if(!selected.Known() || !raw.Known() || !selected.Equals(raw) && selected.GetRawText()!=raw.GetRawText())return null;
        string? repeat=RepeatedReading(d);
        if(d.Field.StartsWith("Site",StringComparison.Ordinal)){
            var key=Regex.Match(d.Field,@"^Site([1-9][0-9]*)Q(0|[1-9][0-9]*)\.(Cost|Invested)$",
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
            if(!key.Success || !int.TryParse(key.Groups[2].Value,out int n) || d.Result!="ProjectTotalMatches")return null;
            string city=key.Groups[1].Value;
            ProjectAmount Value(string field)=>PooledAmount(raw,view,d.Seat,d.Frame,scale,city,n,field,d.Clock);
            var cost=Value("Cost");var invested=Value("Invested");
            if(!cost.Compared || !invested.Compared || cost.Status!="ProjectTotalMatches" ||
                invested.Status!="ProjectTotalMatches" || cost.Parent=="" || cost.Parent!=invested.Parent ||
                cost.Sources==null || invested.Sources==null)return null;
            // The two local readings can disagree independently of one another.
            var selectedField=key.Groups[3].Value=="Cost"?cost:invested;
            return new(AmountScope(selectedField),repeat,Cost:cost.Sources,Invested:invested.Sources);
        }
        if(!d.Field.StartsWith("Tech",StringComparison.Ordinal) ||
            d.Result is not ("SimulationAgreesWithPlayer" or "DifferentTechnology") ||
            !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            OrderedState(view,d.Turn,d.Seat,"") is not {} book)return null;
        var technology=view.P("Technology");
        var science=raw.P("Simulation").P("Science");
        int stamp=science.I("Updated");
        if(stamp<0 || stamp>raw.P("Simulation").I("Frame") ||
            !SameScience(science,book.Rows,technology,d.Seat,scale) ||
            ScienceCells(science.P("Rows"),true) is not {} actual ||
            ScienceCells(raw.P("Research"),false) is not {} before ||
            ProjectionShape(before,actual) is not {} basis)return null;
        for(int i=0;i<actual.Length;i++){
            var item=actual[i];
            if(book.Rows[i].I("EraIndex")!=item.Era ||
                technology.List("AllTechnologies").Where(x=>x.S("DefinitionName")==item.Key)
                    .Take(2).ToArray() is not [var node] || node.I("EraIndex")!=item.Era ||
                node.P("CostExact").D()!=item.Cost/(decimal)scale ||
                node.P("InvestedScienceExact").D()!=item.Invested/(decimal)scale)return null;
        }
        var reading=new QueueReading(basis,repeat);
        if(rev+1>=group.Count)return reading;
        var next=group[rev+1];
        var later=ReadSeat(next,rev+1);
        if(!later.Known() || Stamp(next,"BeganUtc") is not {} began || began<=at ||
            Stamp(next,"Utc") is not {} end || end<began ||
            ScienceCells(later.P("Research"),false) is not {} after)return reading;
        var check=later.P("Simulation").P("Science");
        if(stamp!=check.I("Updated") || ScienceCells(check.P("Rows"),true) is not {} again ||
            !actual.SequenceEqual(again) || !science.List("Rows").Select(x=>x.I("Index"))
                .SequenceEqual(check.List("Rows").Select(x=>x.I("Index"))) ||
            !SameScience(check,book.Rows,technology,d.Seat,scale))return reading;
        return reading with {LaterRevision=rev+1,LaterDiagnostic=actual.SequenceEqual(after)?
            "ProjectionConverged":before.SequenceEqual(after)?"ProjectionUnchanged":"ProjectionChanged"};
    }
}
