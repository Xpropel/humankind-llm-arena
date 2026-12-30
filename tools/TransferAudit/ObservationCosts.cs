using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record PayloadTimes(double BeforeSerializationMs,double SerializationMs,double DedupeWindowMs,double AfterDedupeMs,bool Repeat);
    sealed record WindowCosts(double TotalMs,double[] Sections,long Frequency,long End,long LastStop,
        double BeforeFirstSeatMs,double BetweenSeatsMs,double AfterLastSeatMs,PayloadTimes? Payload=null);
    readonly List<WindowCosts> costDiagnostics=[];
    int missingWindows,missingPayloads,invalidPayloads;

    static bool CostTick(J raw,out long value){
        value=0;
        return raw.ValueKind==JsonValueKind.Number && raw.TryGetInt64(out value) && value>=0;
    }

    static PayloadTimes? ReadPayloadCost(WindowCosts window,J data,J revision)
    {
        if(!WholeObject(data,5) || !CostTick(data.P("Schema"),out var schema) || schema!=1 ||
            !IsReadyFlag(data,"Repeat") || !CostTick(revision,out var r) || r>int.MaxValue ||
            data.B("Repeat")!=(r>0) ||
            !CostTick(data.P("BeforePayload"),out var begin) || begin<window.LastStop ||
            !CostTick(data.P("AfterPayload"),out var after) || after<begin ||
            !CostTick(data.P("AfterDedupe"),out var retained) || retained<after || retained>window.End)return null;
        double Ms(long value)=>1000.0*value/window.Frequency;
        return new(Ms(begin-window.LastStop),Ms(after-begin),Ms(retained-after),Ms(window.End-retained),r>0);
    }

    // All timing is diagnostic. No sub-step replaces a batch end stamp and
    // no time from this channel is used by ReferenceAt or WitnessPair.
    static WindowCosts? ReadSampleCost(J window)
    {
        if(!WholeObject(window,4) || !CostTick(window.P("Schema"),out var schema) || schema!=1 ||
            !CostTick(window.P("Frequency"),out long frequency) || frequency<1 || frequency>100000000000L ||
            !CostTick(window.P("End"),out long end) || end>frequency*600L ||
            window.List("Offsets").ToArray() is not {Length:4} rows)return null;
        var sections=new double[7];var segments=new List<(long Begin,long Stop)>();
        foreach(var row in rows){
            if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=8 || !CostTick(row[0],out var start))return null;
            long prior=start;
            for(int n=1;n<=7;n++){
                if(!CostTick(row[n],out long stamp) || stamp<prior || stamp>end)return null;
                sections[n-1]+=1000.0*(stamp-prior)/frequency;
                prior=stamp;
            }
            segments.Add((start,prior));
        }
        long prev=0,gaps=0,first=segments.Min(g=>g.Begin);
        foreach(var group in segments.OrderBy(g=>g.Begin).ThenBy(g=>g.Stop)){
            if(group.Begin<prev)return null;
            gaps+=group.Begin-prev;
            prev=group.Stop;
        }
        double Ms(long value)=>1000.0*value/frequency;
        return new(Ms(end),sections,frequency,end,prev,Ms(first),Ms(gaps-first),Ms(end-prev));
    }

    void RecordCostWindow(J row)
    {
        if(row.I("FameModifierReadback")!=1)return;
        var x=ReadSampleCost(row.P("DiagnosticSampleCost"));
        if(x==null){missingWindows++;return;}
        var data=row.P("DiagnosticPayloadWindow");
        if(data.ValueKind==JsonValueKind.Undefined)missingPayloads++;
        else if(ReadPayloadCost(x,data,row.P("Revision")) is {} times)x=x with {Payload=times};
        else invalidPayloads++;
        costDiagnostics.Add(x);
    }
    object CostReport()
    {
        object Stats(IEnumerable<double> input)
        {
            double[] ms=input.Order().ToArray();
            double? At(int p)=>ms.Length==0?null:Math.Round(ms[(int)Math.Ceiling(p*ms.Length/100.0)-1],4);
            return new{Samples=ms.Length,MedianMs=At(50),P95Ms=At(95),P99Ms=At(99),MaxMs=At(100)};
        }
        string[] stages=["MapAndTerrain","Projection","ForcesAndBalances","Settlements","ProjectsAndDiplomacy",
            "TradeAndProgression","RemainingSeatWork"];
        var split=costDiagnostics.Select(c=>c.Payload).OfType<PayloadTimes>().ToArray();
        object PayloadSummary(IEnumerable<PayloadTimes> rows){
            var a=rows.ToArray();
            return new{Samples=a.Length,BeforeSerialization=Stats(a.Select(t=>t.BeforeSerializationMs)),
                Serialization=Stats(a.Select(t=>t.SerializationMs)),DedupeWindow=Stats(a.Select(t=>t.DedupeWindowMs)),
                AfterDedupe=Stats(a.Select(t=>t.AfterDedupeMs))};
        }
        return new{
            Scope="Retained four-seat polls, elapsed milliseconds. Includes seat serialization and the retention decision. Excludes discarded polls, identity serialization and file writes. Diagnostics never determine which observation was available.",
            InvalidOrMissing=missingWindows,Total=Stats(costDiagnostics.Select(c=>c.TotalMs)),
            BeforeFirstSeat=Stats(costDiagnostics.Select(t=>t.BeforeFirstSeatMs)),
            BetweenSeats=Stats(costDiagnostics.Select(t=>t.BetweenSeatsMs)),
            AfterLastSeat=Stats(costDiagnostics.Select(t=>t.AfterLastSeatMs)),
            PayloadWindow=new{Missing=missingPayloads,Invalid=invalidPayloads,All=PayloadSummary(split),
                FirstRevision=PayloadSummary(split.Where(t=>!t.Repeat)),UpdatedRevision=PayloadSummary(split.Where(t=>t.Repeat))},
            Stages=stages.Select((name,i)=>new{Stage=name,Time=Stats(costDiagnostics.Select(c=>c.Sections[i]))}).ToArray()
        };
    }
}
