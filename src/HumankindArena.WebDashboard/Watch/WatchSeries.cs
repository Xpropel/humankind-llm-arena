using System.IO.Compression;
using System.Text.Json;

namespace HumankindArena.WebDashboard;

// One file per seat. The player graph never opens another participant's
// series. SaveSeries reads indexed handoff files; live/archived LLM matches
// synthesize per-seat time series strictly from each seat's own turn archive.
internal sealed record WatchMeasure(int Turn,int? Frame,int? Era,string Culture,double? Fame,double? Money,
    double? Income,double? Population,double? Influence,double? Research,double? Armies,double? Cities,double? Wars,
    int? Engaged,int? Sieges,int? Captured,int? Occupied,int? Technologies,int? Shortfall,int? Demands,int? Drafts,int? WarCounter);
internal sealed record WatchLine(int Seat,List<WatchMeasure> Points);

internal sealed partial class WatchLibrary
{
    private readonly Dictionary<string,(string Fingerprint,WatchLine[] Lines)> seriesCache=new();

    internal WatchLine[]? Series(WatchArchive archive,int viewer)
    {
        if(!Folder(archive.Root))return null;
        if(archive.Match.State=="SaveSeries")
            return ReadSaveSeries(archive,viewer);
        if(archive.Match.State is "Completed" or "Running" or "Paused" or "PausedForPlayerInput" or "PausedProviderOutage"
            or "Stopped" or "Failed" or "Aborted" or "EndedWithoutScoreboard" or "Cancelled")
            return SynthesizeTurnSeries(archive,viewer);
        return null;
    }

    private WatchLine[]? ReadSaveSeries(WatchArchive archive,int viewer)
    {
        var points=Points(archive);
        if(points.Length==0 || points.Length>5000 || points[0].Point.Turn!=archive.Match.First ||
            points[^1].Point.Turn!=archive.Match.Last || archive.Match.Last-archive.Match.First+1!=points.Length)
            return null;
        var lines=new List<WatchLine>();
        for(int i=0;i<archive.Match.Count;i++)
        {
            if(viewer>=0 && viewer!=i)continue;
            string file=Path.Combine(archive.Root,$"progress_{i}.json");
            if(!Plain(file))return null;
            using var doc=Small(file);
            var data=doc.RootElement;
            if(data.Text("GameId")!=archive.Game || data.Int("Seat")!=i || data.Count("Points")!=points.Length)return null;
            var values=new List<WatchMeasure>();
            foreach(var sample in data.Rows("Points"))
            {
                var point=points[values.Count];
                var p=point.Point;
                if(sample.Int("EmpireIndex")!=i || !p.Frame.HasValue || !p.Seats.Contains(i) ||
                    p.Turn!=archive.Match.First+values.Count || sample.Int("Turn")!=p.Turn ||
                    sample.Int("Frame")!=p.Frame || sample.Text("LoadId")!=point.Load ||
                    point.Load.Length==0 || viewer<0 && !p.God)return null;
                values.Add(new(p.Turn,p.Frame.Value,WatchJson.NonNegative(sample.Int("Era")),
                    sample.Label("Culture",96),sample.Value("Fame"),sample.Value("Money"),sample.Value("Income"),
                    WatchJson.NonNegative(sample.Int("Population")),sample.Value("Influence"),sample.Value("Research"),
                    WatchJson.NonNegative(sample.Int("Armies")),WatchJson.NonNegative(sample.Int("Cities")),
                    WatchJson.NonNegative(sample.Int("Wars")),WatchJson.NonNegative(sample.Int("Engaged")),
                    WatchJson.NonNegative(sample.Int("Sieges")),WatchJson.NonNegative(sample.Int("Captured")),
                    WatchJson.NonNegative(sample.Int("Occupied")),WatchJson.NonNegative(sample.Int("Technologies")),
                    WatchJson.NonNegative(sample.Int("Shortfall")),WatchJson.NonNegative(sample.Int("Demands")),
                    WatchJson.NonNegative(sample.Int("Drafts")),
                    sample.Int("WarCounter") is int w && w>=0 && w<archive.Match.Count ? w : null));
            }
            lines.Add(new(i,values));
        }
        return lines.ToArray();
    }

    private WatchLine[]? SynthesizeTurnSeries(WatchArchive archive,int viewer)
    {
        var timeline=Points(archive);
        if(timeline.Length==0 || timeline.Length>5000)return null;
        bool isRunning=archive.Match.State is "Running" or "Paused" or "PausedForPlayerInput" or "PausedProviderOutage";
        string cacheKey=archive.Match.Id+"."+viewer;
        string seatSig=BuildTurnSeatSignature(timeline,isRunning);
        string fingerprint=$"{timeline.Length}:{timeline[0].Point.Turn}:{timeline[^1].Point.Turn}:{archive.Match.State}:{archive.Match.Last}:{seatSig}";
        lock(diskLock)
        {
            if(seriesCache.TryGetValue(cacheKey,out var hit) && hit.Fingerprint==fingerprint)
                return hit.Lines;
        }
        var seats=viewer>=0
            ? new[]{viewer}
            : Enumerable.Range(0,archive.Match.Count).ToArray();
        var perSeat=seats.ToDictionary(i=>i,i=>new List<WatchMeasure>(timeline.Length));
        var hasObserved=seats.ToDictionary(i=>i,i=>false);
        static WatchMeasure EmptyMeasure(int turn,int? frame)=>
            new(turn,frame,null,"",null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null);
        foreach(var entry in timeline)
        {
            bool dirOk=Folder(entry.Folder);
            JsonDocument? godDoc=null;
            try
            {
                foreach(int seat in seats)
                {
                    WatchMeasure? measured=null;
                    if(dirOk)
                    {
                        measured=ReadSeatMeasureFromHumanFile(archive,entry,seat);
                        // God scope only: if a seat has no per-seat file for this turn, fall back to god_view_summary/full_hexes.
                        if(measured==null && viewer<0 && entry.Point.God)
                        {
                            godDoc??=OpenGodDocForSeries(entry.Folder);
                            if(godDoc!=null)
                                measured=ReadSeatMeasureFromGodDoc(archive,entry,godDoc.RootElement,seat);
                        }
                    }
                    if(measured!=null)
                    {
                        hasObserved[seat]=true;
                        perSeat[seat].Add(measured);
                    }
                    else
                    {
                        perSeat[seat].Add(EmptyMeasure(entry.Point.Turn,entry.Point.Frame));
                    }
                }
            }
            finally
            {
                godDoc?.Dispose();
            }
        }
        var lines=seats.Where(i=>hasObserved[i]).Select(i=>new WatchLine(i,perSeat[i])).ToArray();
        if(lines.Length==0)return null;
        lock(diskLock)
        {
            if(seriesCache.Count>=16)seriesCache.Clear();
            seriesCache[cacheKey]=(fingerprint,lines);
        }
        return lines;
    }

    private static WatchMeasure? ReadSeatMeasureFromHumanFile(WatchArchive archive,WatchLocation entry,int seat)
    {
        string empDir=Path.Combine(entry.Folder,$"empire_{seat}");
        string file=Path.Combine(empDir,"human_view.json.gz");
        if(!Folder(empDir) || !Plain(file))return null;
        try
        {
            using var raw=FileIn(file);
            byte[] utf8Bytes=LiveTelemetryService.ReadGzipBytesBounded(raw,LiveTelemetryService.MaxGzipFullViewBytes);
            using var doc=JsonDocument.Parse(utf8Bytes);
            return ExtractMeasureFromHumanView(doc.RootElement,archive,entry.Point.Turn,entry.Point.Frame,seat);
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref listScanErrorCount);
            Volatile.Write(ref lastListScanError, $"seriesHuman:{ex.GetType().Name}");
            return null;
        }
    }

    private static JsonDocument? OpenGodDocForSeries(string turnFolder)
    {
        string file=Path.Combine(turnFolder,"god_view_summary.json.gz");
        if(!Plain(file))file=Path.Combine(turnFolder,"god_view_full_hexes.json.gz");
        if(!Plain(file))return null;
        try
        {
            using var raw=FileIn(file);
            int maxBytes=file.EndsWith("god_view_summary.json.gz",StringComparison.OrdinalIgnoreCase)
                ? LiveTelemetryService.MaxGzipSummaryBytes
                : LiveTelemetryService.MaxGzipFullViewBytes;
            byte[] utf8Bytes=LiveTelemetryService.ReadGzipBytesBounded(raw,maxBytes);
            return JsonDocument.Parse(utf8Bytes);
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref listScanErrorCount);
            Volatile.Write(ref lastListScanError, $"seriesGod:{ex.GetType().Name}");
            return null;
        }
    }

    private static WatchMeasure? ReadSeatMeasureFromGodDoc(WatchArchive archive,WatchLocation entry,JsonElement godRoot,int seat)
    {
        var ov=godRoot.Get("Overview");
        if(ov.Text("GameId")!=archive.Game || ov.Int("Turn")!=entry.Point.Turn ||
            (entry.Point.Frame.HasValue && ov.Int("SandboxFrame")!=entry.Point.Frame.Value) ||
            ov.Int("NumberOfMajorEmpires")!=archive.Match.Count)return null;
        foreach(var view in godRoot.Rows("MajorEmpireViews"))
        {
            if(view.Get("Meta").Int("EmpireIndex")==seat)
                return ExtractMeasureFromHumanView(view,archive,entry.Point.Turn,entry.Point.Frame,seat);
        }
        foreach(var emp in ov.Rows("MajorEmpires"))
        {
            if(emp.Int("EmpireIndex")!=seat)continue;
            return new WatchMeasure(
                entry.Point.Turn,
                entry.Point.Frame,
                WatchJson.NonNegative(emp.Int("EraIndex")),
                emp.Label("CurrentFactionName",96),
                emp.Value("FameExact")??emp.Value("Fame"),
                emp.Value("MoneyStockExact")??emp.Value("MoneyStock"),
                emp.Value("MoneyNetExact")??emp.Value("MoneyNet"),
                null,
                emp.Value("InfluenceStockExact")??emp.Value("InfluenceStock"),
                emp.Value("ResearchNetExact")??emp.Value("ResearchNet"),
                WatchJson.NonNegative(emp.Int("ArmyCount")),
                WatchJson.NonNegative(emp.Int("CityCount")),
                null,null,null,null,null,null,null,null,null,null);
        }
        return null;
    }

    private static WatchMeasure? ExtractMeasureFromHumanView(JsonElement view,WatchArchive archive,int expectedTurn,int? expectedFrame,int seat)
    {
        var m=view.Get("Meta");
        if(m.Text("GameId")!=archive.Game || m.Int("EmpireIndex")!=seat ||
            m.Int("Turn")!=expectedTurn ||
            (expectedFrame.HasValue && m.Int("SandboxFrame")!=expectedFrame.Value) ||
            m.Int("NumberOfMajorEmpires")!=archive.Match.Count)
            return null;
        var e=view.Get("Economy");
        var a=view.Get("EraAndCulture");
        var army=view.Get("Military");
        var dip=view.Get("Diplomacy");
        var counts=e.Get("CityCounts");
        int? cities=view.Get("Settlements").ValueKind==JsonValueKind.Array
            ? view.Rows("Settlements").Count(c=>c.Text("Status")=="City")
            : null;
        int? wars=null;
        if(dip.Get("MajorRelations").ValueKind==JsonValueKind.Array)
        {
            bool allBool=true;
            int warCount=0;
            foreach(var rel in dip.Rows("MajorRelations"))
            {
                var isAtWar=rel.Flag("IsAtWar");
                if(isAtWar==null){allBool=false;break;}
                if(isAtWar==true)warCount++;
            }
            if(allBool)wars=warCount;
        }
        int? engaged=null;
        if(army.Get("ActiveBattles").ValueKind==JsonValueKind.Array)
        {
            int count=0;
            foreach(var b in army.Rows("ActiveBattles"))
            {
                var own=b.Get("ViewerTurn");
                if(b.Flag("IsFinished")!=false || own.Int("EmpireIndex")!=seat ||
                    own.Text("BattleState")!=b.Text("BattleState"))continue;
                if(own.Text("ViewerRole")=="Reinforcement")
                {
                    bool verified=own.Flag("OwnContenderVerified")==true ||
                        b.Get("Report").Rows("Units").Any(u=>u.Int("EmpireIndex")==seat && u.Flag("IsVisibleToViewer")==true);
                    if(verified)count++;
                }
                else if(b.Int("AttackerEmpireIndex")==seat || b.Int("DefenderEmpireIndex")==seat ||
                    b.Get("AttackerEmpireIndex").ValueKind==JsonValueKind.Undefined &&
                    b.Get("DefenderEmpireIndex").ValueKind==JsonValueKind.Undefined)
                {
                    count++;
                }
            }
            engaged=count;
        }
        int? sieges=null;
        if(army.Get("ActiveSieges").ValueKind==JsonValueKind.Array)
        {
            sieges=army.Rows("ActiveSieges").Count(q=>
                q.Flag("IsVisibleToViewer")==true &&
                (q.Text("ViewerRole")=="Besieger" && q.Int("BesiegerEmpireIndex")==seat ||
                 q.Text("ViewerRole")=="Defender" && q.Int("DefenderEmpireIndex")==seat));
        }
        int? drafts=null;
        if(dip.Get("SurrenderPropositions").ValueKind==JsonValueKind.Array)
        {
            drafts=dip.Rows("SurrenderPropositions").Count(p=>
                p.Int("EmpireToFill")==seat &&
                p.Text("Status") is "None" or "Draft" or "Filling" or "WaitingToBeFilled");
        }
        int? demands=null;
        if(dip.Get("Demands").ValueKind==JsonValueKind.Array)
        {
            bool hasRelations=dip.Get("MajorRelations").ValueKind==JsonValueKind.Array;
            var contacts=hasRelations
                ? dip.Rows("MajorRelations")
                    .Select(x=>x.Int("OtherEmpireIndex"))
                    .Where(x=>x is int idx && idx>=0 && idx<archive.Match.Count && idx!=seat)
                    .Select(x=>x!.Value)
                    .ToHashSet()
                : null;
            demands=dip.Rows("Demands").Count(q=>
                q.Text("Status")=="Valid" &&
                q.Int("InitiatorEmpireIndex") is int init && q.Int("TargetEmpireIndex") is int target &&
                init!=target && init>=0 && init<archive.Match.Count && target>=0 && target<archive.Match.Count &&
                (contacts!=null
                    ? (init==seat && contacts.Contains(target) || target==seat && contacts.Contains(init))
                    : (init==seat || target==seat)));
        }
        int? warCounter=dip.Int("NumberOfWars") is int w && w>=0 && w<archive.Match.Count ? w : null;
        return new WatchMeasure(
            expectedTurn,
            expectedFrame,
            WatchJson.NonNegative(a.Int("CurrentEraIndex")),
            a.Label("CurrentFactionName",96),
            m.Value("OwnFameExact")??m.Value("OwnFame"),
            e.Value("MoneyStockExact")??e.Value("MoneyStock"),
            e.Value("MoneyNetExact")??e.Value("MoneyNet"),
            WatchJson.NonNegative(e.Int("TotalCitiesPopulation")??m.Get("EmpireInfo").Int("PopulationTotal")),
            e.Value("InfluenceStockExact")??e.Value("InfluenceStock"),
            e.Value("ResearchNetExact")??e.Value("ResearchNet"),
            army.Count("OwnArmies"),
            cities,
            wars,
            engaged,
            sieges,
            WatchJson.NonNegative(counts.Int("CapturedCityCount")),
            WatchJson.NonNegative(counts.Int("OccupiedCityCount")),
            WatchJson.NonNegative(view.Get("Technology").Int("CompletedCount")),
            null,
            demands,
            drafts,
            warCounter);
    }

    private static string BuildTurnSeatSignature(WatchLocation[] turnPoints,bool includeLatestFileStamps)
    {
        var sb=new System.Text.StringBuilder(turnPoints.Length*10);
        for(int i=0;i<turnPoints.Length;i++)
        {
            if(i>0)sb.Append(',');
            var p=turnPoints[i].Point;
            int mask=p.God ? (1<<16) : 0;
            foreach(int seat in p.Seats)
                if(seat is >=0 and <16)mask|=1<<seat;
            sb.Append(p.Turn);
            if(p.Frame.HasValue)sb.Append('F').Append(p.Frame.Value);
            sb.Append(':').Append(mask.ToString("X"));
        }
        if(includeLatestFileStamps && turnPoints.Length>0)
        {
            var latest=turnPoints[^1];
            sb.Append('|');
            foreach(int seat in latest.Point.Seats)
            {
                string file=Path.Combine(latest.Folder,$"empire_{seat}","human_view.json.gz");
                if(Plain(file))
                {
                    var fi=new FileInfo(file);
                    sb.Append('s').Append(seat).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(fi.Length).Append(';');
                }
            }
            if(latest.Point.God)
            {
                string gFile=Path.Combine(latest.Folder,"god_view_summary.json.gz");
                if(!Plain(gFile))gFile=Path.Combine(latest.Folder,"god_view_full_hexes.json.gz");
                if(Plain(gFile))
                {
                    var fi=new FileInfo(gFile);
                    sb.Append("g:").Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(fi.Length).Append(';');
                }
            }
        }
        return sb.ToString();
    }
}
