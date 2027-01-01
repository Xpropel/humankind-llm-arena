using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Sidecar only. A player reading, not a later revision of the same sample,
    // must witness every step. None of these records is used by SampleQuality.
    sealed record FaithWindowPoint(int Frame,int Observation,int Revision,int CheckNumber,FaithReading Meters);
    sealed record FaithWindow(int Turn,int Seat,FaithWindowPoint Before,FaithWindowPoint[] Differences,
        FaithWindowPoint Later,decimal CityTotalMinusRows,decimal FirstDifferenceToLaterReadMs)
    {
        public string State=>"LaterFieldMatchesRowsSeparateTotal";
    }
    sealed record FaithWindowReview(int RawMismatches,int DistrictSumMismatches,int MissingOrUnboundChecks,
        int SeparatelyVerifiedDifferences,FaithWindow[] Windows)
    {
        public int WindowCount=>Windows.Length;
        public int DifferencesInWindows=>Windows.Sum(w=>w.Differences.Length);
        public int OtherMismatches=>RawMismatches-DistrictSumMismatches;
        public int UnverifiedDistrictSumMismatches=>DistrictSumMismatches-SeparatelyVerifiedDifferences;
        public bool DiagnosticOnly=>true;
        public int ScoreCredit=>0;
        public string Scope=>"SimulationCityFaith and repeats. One-based check numbers. The projection field, "+
            "listed district amounts and city total are verified against their own sources. Each window requires "+
            "consecutive player observations on distinct frames. The field later agrees with the rows while "+
            "the city total stays separate. No cause, exact update time, order effect or model receipt inferred.";
        public required FaithDifferenceCounts DifferenceSummary {get;init;}
    }

    sealed record FaithCheckCount(string Key,string Status,int Count);
    sealed record FaithDifferenceCounts(int VerifiedCityObservations,int DistinctSeatCities,int DistinctTurns,
        int DistinctSeats,int DistinctTurnFrames,int DistinctSeatFrames,int LaterProjectionEqualsRows,
        int StillDistinct,int NoVerifiedLaterRevision,FaithCheckCount[] NonNumericChecks)
    {
        public string Scope=>"One verified difference per city and player observation. City keys use seat and city ID "+
            "across turns. Frame keys include the turn. Only the next native revision of that frame can show "+
            "agreement with unchanged district rows. No verified revision leaves the later state unknown. "+
            "This does not establish a later player reading. Non-numeric checks are counted separately.";
    }

    // Do not retain view JSON, names, coordinates in the report, or archived request content.
    sealed record FaithWindowIdentity(ulong Empire,int Process,int Width,int Height,bool Wrap,
        string City,int Center,int Territory,string DistrictRoster);
    sealed record FaithWindowSample(FaithWindowIdentity Identity,FaithWindowPoint Point,
        DateTimeOffset Began,DateTimeOffset Captured,string DistrictValues,Check Original,bool? NextRevisionMatchesRows);
    readonly HashSet<string> faithWindowViews=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(int Turn,int Seat,int Observation),List<FaithWindowSample>?> faithWindowSamples=[];
    readonly Dictionary<(int Turn,int Seat,int Frame),int> faithWindowFrames=[];

    // Called only from ReadView after the archive digest, scope and duplicate-key checks
    // and CompareSample. Multiple references to precisely the same archive are harmless.
    void RememberFaithWindow(J v,string hash,int turn,int seat,int frame)
    {
        if(referenceToken==null || !faithWindowViews.Add(hash))return;
        var meta=v.P("Meta");
        int observation=meta.I("SeatObservationSequence");
        var key=(turn,seat,observation);
        var frameKey=(turn,seat,frame);
        faithWindowFrames[frameKey]=faithWindowFrames.GetValueOrDefault(frameKey)+1;
        if(!faithWindowSamples.TryAdd(key,null)){faithWindowSamples[key]=null;return;}
        if(turn<=0 || seat is <0 or >=4 || frame<0 || observation<1 ||
           meta.I("NumberOfMajorEmpires")!=4 || meta.S("BridgeVersion")!="0.6.20" ||
           !DecisionKeys(meta) || meta.P("EmpireGuid").ValueKind!=K.Number ||
           !meta.P("EmpireGuid").TryGetUInt64(out var empire) || empire==0 ||
           meta.P("WorldWrap").ValueKind is not (K.True or K.False) ||
           DecisionUtc(meta,"CapturedAtUtc") is not {} captured ||
           !observationProof.TryGetValue(hash,out var note) || note.Clock!="AsOf" || !note.SimulationAligned ||
           note.Turn!=turn || note.Seat!=seat || note.Frame!=frame ||
           !queueSampleRanges.TryGetValue(note,out var span) || span.Start<0 || span.End>checks.Count || span.End<=span.Start ||
           !directByView.TryGetValue(hash,out var w) || w.Scale!=1000 || w.Turn!=turn || w.Viewer!=seat || w.Frame!=frame ||
           w.Width!=meta.I("WorldWidth") || w.Height!=meta.I("WorldHeight") ||
           !projectionByView.TryGetValue(hash,out var projection) || !projection.B("IsAlive") ||
           projection.I("Seat")!=seat || !projection.P("Simulation").Equals(w.Actual) ||
           !revisions.TryGetValue((turn,frame),out var series))return;
        var sample=w.Snapshot;
        int revision=RevisionFor(series,captured);
        if(revision<0 || revision!=sample.I("Revision") || !series[revision].Equals(sample) ||
           sample.S("Game")!=game || sample.S("Load")!=load || sample.I("Process")<=0 ||
           sample.S("Token")!=referenceToken || string.IsNullOrWhiteSpace(referenceToken) ||
           !sample.List("Seats").Any(s=>s.Equals(projection)) ||
           DecisionUtc(sample,"BeganUtc") is not {} began || DecisionUtc(sample,"Utc") is not {} ended ||
           began>ended || ended>captured || !RequiredProjectionMeter(sample,projection,v,"CityFaithReadback") ||
           !HasRows(v,"Settlements"))return;

        var rows=new List<FaithWindowSample>();
        var towns=v.List("Settlements").ToArray();
        var index=Enumerable.Range(span.Start,span.End-span.Start).Select(i=>(c:checks[i],i))
            .Where(x=>x.c.Stage is "SimulationCityFaith" or "SimulationCityFaithRepeat" or
                "NativeProduction" or "NativeProductionRepeat").ToLookup(x=>(x.c.Stage,x.c.Key));
        foreach(var city in towns.Where(x=>x.S("Status")=="City")){
            string id=city.P("SettlementGuid").Value();
            int tile=city.I("TileIndex"),land=city.I("MainTerritoryIndex");
            var original=index[("SimulationCityFaith",id+".Faith")]
                .Concat(index[("SimulationCityFaithRepeat",id+".Faith")]).Take(2).ToArray();
            if(original is not [var entry])continue;
            var c=entry.c;
            // An aligned field equal to the city total cannot bound this kind of window.
            if(c.Status=="Match" && city.At("LiveMeasures.ExactYields.Faith").D()==
                city.At("LiveMeasures.SumOfFaithInSettlementExact").D())continue;
            if(city.P("SettlementGuid").ValueKind!=K.Number || !PositiveId(id) || land<0 ||
               city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=seat ||
               towns.Count(t=>t.I("TileIndex")==tile || t.I("MainTerritoryIndex")==land)!=1 ||
               Identified(projection,"OwnSites",id).P("Id").ValueKind!=K.Number ||
               Identified(w.Actual,"Settlements",id).P("Id").ValueKind!=K.Number ||
               ThreeFaithMeters(sample,v,turn,seat,frame,w.Scale,id) is not {Field:>=0,Districts:>=0,Total:>=0} meters ||
               OwnFaithTiles(v,city,w,id) is not {} byTile || byTile.Values.Any(d=>d.Amount<0))continue;
            bool differs=meters.Field!=meters.Districts;
            bool Here(Check x)=>x.Turn==turn && x.Seat==seat && x.Frame==frame && x.Round==0;
            string stage=c.Stage=="SimulationCityFaith"?"NativeProduction":"NativeProductionRepeat";
            bool Projection(string suffix,string expected,string seen)=>index[(stage,"Site"+id+suffix)].Take(2).ToArray() is [var x] &&
                Here(x.c) && x.c.Status=="Match" && x.c.Expected==expected && x.c.Seen==seen;
            if(!Here(c) || c.Expected!="Match" || c.Status!=(differs?"Mismatch":"Match") ||
               c.Seen!=(differs?"DistrictSumMismatch":"Match") ||
               !Projection(".Faith",Number(meters.Field),Number(meters.Field)) ||
               !Projection(".Yields.Faith",((float)meters.Field).ToString("R",System.Globalization.CultureInfo.InvariantCulture),
                   city.At("Yields.Faith").Value()))continue;

            // A sorted identity signature tolerates row reordering but not a rebuilt district.
            // The value signature also rejects offsetting changes hidden by the same sum.
            var ordered=byTile.OrderBy(x=>x.Key).ToArray();
            string roster=Digest(string.Join("\n",ordered.Select(x=>$"{x.Key}/{x.Value.Id}/{x.Value.Kind}")));
            string amounts=Digest(string.Join("\n",ordered.Select(x=>Number(x.Value.Amount))));
            // Use the exact same comparison as faith-clock. Do not search for a more favorable revision.
            var next=differs && revision+1<series.Count
                ? LaterFaithMeter(sample,series[revision+1],v,turn,seat,frame,w.Scale,id) : null;
            rows.Add(new(new(empire,sample.I("Process"),w.Width,w.Height,meta.B("WorldWrap"),id,tile,land,roster),
                new(frame,observation,revision,entry.i+1,meters),began,captured,amounts,c,
                next==null ? null : next.Field==meters.Districts));
        }
        faithWindowSamples[key]=rows;
    }

    FaithWindowReview FaithWindowReport()
    {
        var original=checks.Where(x=>x.Stage is "SimulationCityFaith" or "SimulationCityFaithRepeat").ToArray();
        var mismatches=original.Where(c=>c.Status=="Mismatch").ToArray();
        var windows=new List<FaithWindow>();
        var cities=new HashSet<(int Seat,string City)>();
        var frames=new HashSet<(int Turn,int Seat,int Frame)>();
        int aligned=0,distinct=0,unknown=0;
        int bound=0;
        var pages=faithWindowSamples.Where(p=>p.Value!=null)
            .SelectMany(p=>p.Value!.Select(s=>(p.Key.Turn,p.Key.Seat,Sample:s)))
            .Where(p=>faithWindowFrames[(p.Turn,p.Seat,p.Sample.Point.Frame)]==1 &&
                p.Sample.Point.CheckNumber<=checks.Count && ReferenceEquals(checks[p.Sample.Point.CheckNumber-1],p.Sample.Original))
            .GroupBy(p=>(p.Turn,p.Seat,p.Sample.Identity.City))
            .OrderBy(g=>g.Key.Turn).ThenBy(g=>g.Key.Seat).ThenBy(g=>g.Key.City,StringComparer.Ordinal);
        foreach(var page in pages){
            var readings=page.Select(p=>p.Sample).OrderBy(p=>p.Point.Observation).ToArray();
            static bool Gap(FaithWindowSample s)=>s.Point.Meters.Field!=s.Point.Meters.Districts;
            bound+=readings.Count(Gap);
            foreach(var s in readings.Where(Gap)){
                cities.Add((page.Key.Seat,page.Key.City));
                frames.Add((page.Key.Turn,page.Key.Seat,s.Point.Frame));
                if(s.NextRevisionMatchesRows==true)aligned++;
                else if(s.NextRevisionMatchesRows==false)distinct++;
                else unknown++;
            }
            for(int start=0;start<readings.Length;){
                if(!Gap(readings[start])){start++;continue;}
                int end=start+1;
                while(end<readings.Length && Gap(readings[end]))end++;
                if(start>0 && end<readings.Length && CompleteFaithWindow(readings,start,end)){
                    var before=readings[start-1].Point;
                    var elapsed=readings[end].Captured-readings[start].Captured;
                    windows.Add(new(page.Key.Turn,page.Key.Seat,before,readings[start..end].Select(x=>x.Point).ToArray(),
                        readings[end].Point,before.Meters.Total-before.Meters.Districts,
                        elapsed.Ticks/(decimal)TimeSpan.TicksPerMillisecond));
                }
                start=end;
            }
        }
        // The raw gate can emit a single check for an entire page, even when many cities are present.
        var other=original.Where(c=>c.Status is not ("Match" or "Mismatch"))
            .GroupBy(c=>(Key:c.Key is "Clock" or "Roster" or "Schema"?c.Key:"City",
                Status:c.Status is "OffClock" or "Unavailable" or "Ambiguous" or "Missing"?c.Status:"Other"))
            .OrderBy(g=>g.Key.Key,StringComparer.Ordinal).ThenBy(g=>g.Key.Status,StringComparer.Ordinal)
            .Select(g=>new FaithCheckCount(g.Key.Key,g.Key.Status,g.Count())).ToArray();
        return new(mismatches.Length,mismatches.Count(x=>x.Seen=="DistrictSumMismatch"),
            original.Count(x=>x.Status is not ("Match" or "Mismatch")),bound,windows.ToArray()){
            DifferenceSummary=new(bound,cities.Count,frames.Select(f=>f.Turn).Distinct().Count(),
                frames.Select(f=>f.Seat).Distinct().Count(),frames.Select(f=>(f.Turn,f.Frame)).Distinct().Count(),
                frames.Count,aligned,distinct,unknown,other)};
    }

    static bool CompleteFaithWindow(FaithWindowSample[] readings,int start,int end)
    {
        var previous=readings[start-1];
        var baseline=previous.Point.Meters;
        var changed=readings[start];
        var levels=changed.Point.Meters;
        decimal offset=baseline.Total-baseline.Districts;
        if(offset==0 || levels.Total-levels.Districts!=offset || levels.Total==levels.Field ||
           baseline.Field!=levels.Field || baseline.Field!=baseline.Districts || levels.Field==levels.Districts)return false;
        for(int i=start;i<=end;i++){
            var next=readings[i];
            var expected=i==end ? (levels with{Field=levels.Districts}) : levels;
            if(next.Identity!=previous.Identity || next.Point.Observation!=previous.Point.Observation+1L ||
               next.Point.Frame<=previous.Point.Frame || next.Began<=previous.Captured ||
               next.Point.Meters!=expected || next.DistrictValues!=changed.DistrictValues)return false;
            previous=next;
        }
        return true;
    }
}
