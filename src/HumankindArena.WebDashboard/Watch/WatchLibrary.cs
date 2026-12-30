using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed record WatchMatch(string Id,string Title,string Date,string State,int Count,int[] Players,string[] Models,
    int? First,int? Last,int? Calls,bool Live,string SeriesKey="");
internal sealed record WatchPoint(string Key,int Turn,int? Frame,bool God,int[] Seats);
internal sealed record WatchArchive(WatchMatch Match,string Root,string Game,string Load,string LastLoad);
internal sealed record WatchLocation(WatchPoint Point,string Folder,string Load);
internal sealed record WatchLive(string Game,string Load,WatchMatch Match,WatchPoint Point,string Mode,bool? Minimized,bool Fresh,
    string Stage,int? Target,WatchArchive? Related,int? ObservedFrame);

internal sealed partial class WatchLibrary : IDisposable
{
    private readonly string runs;
    private readonly string[] extras;
    private readonly HttpClient client;
    private readonly object diskLock=new();
    private readonly SemaphoreSlim capture=new(1);
    private static long listScanErrorCount;
    private static string? lastListScanError;
    private readonly Dictionary<string,(DateTime At,WatchLocation[] Items)> indexes=new();
    private DateTime scanned;
    private WatchArchive[] archives=Array.Empty<WatchArchive>();
    private readonly Dictionary<string,(DateTime Time,WatchFrame Data)> cache=new();
    internal WatchLibrary(string root,string extra,string bridge)
        : this(root,ParseExtraRoots(extra),bridge) {}
    internal WatchLibrary(string root,IEnumerable<string> extraRoots,string bridge)
    {
        runs=Path.GetFullPath(root);
        extras=(extraRoots??Array.Empty<string>())
            .Where(p=>!string.IsNullOrWhiteSpace(p))
            .Select(p=>Path.GetFullPath(p.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var uri=new Uri(bridge.TrimEnd('/')+"/api/v1/");
        if(!uri.IsLoopback || uri.Scheme!=Uri.UriSchemeHttp || uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="")
            throw new ArgumentException("The spectator link must be a local HTTP bridge.");
        client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate})
            {Timeout=TimeSpan.FromSeconds(15),BaseAddress=uri};
    }
    internal static string[] ParseExtraRoots(string? spec)=>
        string.IsNullOrWhiteSpace(spec)
            ? Array.Empty<string>()
            : spec.Split(new[]{',',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .Where(p=>!string.IsNullOrWhiteSpace(p))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
    public void Dispose(){client.Dispose();capture.Dispose();}
    private static string Key(string input)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..20];
    private static bool Plain(string path)=>File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    private static bool Folder(string path)=>Directory.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    private static FileStream FileIn(string path)=>
        new(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan);
    private static JsonDocument Small(string path)
    {
        if(!Plain(path) || new FileInfo(path).Length>2_000_000)throw new InvalidDataException();
        using var f=FileIn(path);
        return JsonDocument.Parse(f);
    }
    private static int[] Indices(JsonElement x,string key,int count)=>x.Rows(key).Where(p=>p.ValueKind==JsonValueKind.Number)
        .Select(p=>p.GetInt32()).Where(i=>i>=0 && i<count).Distinct().Order().ToArray();

    internal WatchArchive[] List(bool force=false)
    {
        lock(diskLock)
        {
            if(!force && (DateTime.UtcNow-scanned).TotalSeconds<12)return archives;
            var result=new List<WatchArchive>();
            foreach(string parent in extras.Append(runs).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if(!Folder(parent))continue;
                foreach(string dir in Directory.EnumerateDirectories(parent))
                {
                    try
                    {
                        if(!Folder(dir))continue;
                        using var manifest=Small(Path.Combine(dir,"match_manifest.json"));
                        var m=manifest.RootElement;
                        if(m.Int("NumberOfMajorEmpires") is not int count || count is <1 or >10 ||
                            m.Text("GameId")=="" || !(Folder(Path.Combine(dir,"turns")) || Folder(Path.Combine(dir,"frames"))))
                            continue;
                        string name=Path.GetFileName(dir);
                        var config=m.Get("RedactedConfig");
                        int[] players=Indices(config,"PlayerSeats",count);
                        string stage=m.Label("Status",36);
                        if(players.Length==0 && m.Int("TotalLlmCalls")>0 && config.Int("EmpireCount")==count)
                            players=Enumerable.Range(0,count).ToArray();
                        string load=m.Text("LoadId");
                        string reference=Path.Combine(dir,"scenario_reference.json");
                        if(Plain(reference))
                        {
                            using var r=Small(reference);
                            if(r.RootElement.Text("GameId")!=m.Text("GameId"))continue;
                            load=r.RootElement.Text("LoadId");
                            players=Indices(r.RootElement,"Players",count);
                        }
                        var models=Enumerable.Range(0,count).Select(i=>{
                            if(!players.Contains(i))return "";
                            var model=config.Get("EmpireModelOverrides").Get(i.ToString()).Label("Model",58);
                            if(model=="")model=config.Get("DefaultModelProfile").Label("Model",58);
                            return Regex.IsMatch(model,@"^[A-Za-z0-9][A-Za-z0-9_.:+/-]{0,57}$")?model:"";
                        }).ToArray();
                        string title=m.Label("WatchTitle",64);
                        if(title=="")title=config.Label("RunName",64);
                        if(title=="")title=WatchJson.Clean(name,64);
                        if(title=="")title="Match";
                        string stamp=m.Text("StartedAtUtc");
                        if(!DateTimeOffset.TryParse(stamp,out var date))date=Directory.GetCreationTimeUtc(dir);
                        else date=date.ToUniversalTime();
                        string label=Key(dir+"|"+m.Text("GameId"));
                        var item=new WatchMatch(label,title,date.ToString("O"),stage,count,players,models,
                            m.Int("FirstRecordedTurn"),m.Int("LastRecordedTurn"),m.Int("TotalLlmCalls"),false,
                            stage=="SaveSeries" && Regex.IsMatch(m.Text("SeriesKey"),"^[a-f0-9]{24}$")?m.Text("SeriesKey"):"");
                        string recent=m.Text("LastLoadId");
                        var record=new WatchArchive(item,dir,m.Text("GameId"),load,recent==""?load:recent);
                        // A freshly started model run has a manifest before it
                        // writes any points. Include it for live seat labels only.
                        if(item.Live || stage is "Running" or "Paused" or "PausedForPlayerInput" or "PausedProviderOutage" || Scan(record).Any())result.Add(record);
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or FormatException)
                    {
                        Interlocked.Increment(ref listScanErrorCount);
                        Volatile.Write(ref lastListScanError, ex.GetType().Name);
                    }
                }
            }
            archives=result.OrderByDescending(x=>x.Match.Date,StringComparer.Ordinal).ToArray();
            scanned=DateTime.UtcNow;
            return archives;
        }
    }
    private static IEnumerable<WatchLocation> Scan(WatchArchive a)
    {
        foreach(string sub in new[]{"turns","frames"})
        {
            string root=Path.Combine(a.Root,sub);
            if(!Folder(root))continue;
            foreach(var dir in Directory.EnumerateDirectories(root))
            {
                if(!Folder(dir))continue;
                string key=Path.GetFileName(dir);
                var m=Regex.Match(key,sub=="turns"?@"^turn_([0-9]{1,9})$":@"^T([0-9]{1,9})-F([0-9]{1,9})$");
                if(!m.Success)continue;
                int turn=int.Parse(m.Groups[1].Value);
                int? frame=sub=="frames"?int.Parse(m.Groups[2].Value):null;
                bool god=Plain(Path.Combine(dir,"god_view_full_hexes.json.gz")) ||
                    Plain(Path.Combine(dir,"god_view_summary.json.gz"));
                int[] seats=Enumerable.Range(0,a.Match.Count).Where(i=>{
                    string folder=Path.Combine(dir,$"empire_{i}");
                    return Folder(folder) && Plain(Path.Combine(folder,"human_view.json.gz"));
                }).ToArray();
                if(god || seats.Length>0)
                    {
                        var load=a.Load;
                        string start=Path.Combine(dir,"overview_start.json");
                        bool series=a.Match.State=="SaveSeries";
                        if(series && (load!="" || !frame.HasValue || !Plain(start)))continue;
                        if(load=="" && Plain(start))
                        {
                            try
                            {
                                using var check=Small(start);
                                var v=check.RootElement;
                                if(v.Text("GameId")!=a.Game || v.Int("Turn")!=turn)continue;
                                load=v.Text("LoadId");
                                if(series && (load=="" || v.Int("SandboxFrame")!=frame ||
                                    v.Int("NumberOfMajorEmpires")!=a.Match.Count))continue;
                            }
                            catch(Exception ex) when(ex is JsonException or IOException or InvalidDataException)
                            {
                                Interlocked.Increment(ref listScanErrorCount);
                                Volatile.Write(ref lastListScanError, ex.GetType().Name);
                                continue;
                            }
                        }
                        yield return new(new WatchPoint(key,turn,frame,god,seats),dir,load);
                    }
            }
        }
    }
    internal WatchLocation[] Points(WatchArchive a)
    {
        bool live=a.Match.State is "Running" or "Paused" or "PausedForPlayerInput" or "PausedProviderOutage";
        lock(diskLock)
        {
            if(!live && indexes.TryGetValue(a.Match.Id,out var hit) && (DateTime.UtcNow-hit.At).TotalSeconds<20)return hit.Items;
            var found=Scan(a).OrderBy(x=>x.Point.Turn).ThenBy(x=>x.Point.Frame).ToArray();
            if(indexes.Count>=64)indexes.Clear();
            indexes[a.Match.Id]=(DateTime.UtcNow,found);
            return found;
        }
    }
    internal static bool Viewer(string? scope,int count,out int index)
    {
        index=-1;
        if(scope=="god")return true;
        if(scope?.Length!=2 || scope[0]!='e' || scope[1]<'0' || scope[1]>'9')return false;
        index=scope[1]-'0';
        return index<count;
    }
    private static WatchFrame Parse(JsonDocument data,int index,string game,string load,WatchPoint p,int count)
    {
        var projection=new WatchProjection(data.RootElement,index);
        if(projection.Game!=game || load!="" && projection.Load!=load)throw new InvalidDataException();
        var sample=projection.Build();
        var meta=data.RootElement.Get(index<0?"Overview":"Meta");
        if(meta.Int("NumberOfMajorEmpires")!=count || sample.Turn!=p.Turn || p.Frame!=null && sample.Frame!=p.Frame)
            throw new InvalidDataException();
        return sample;
    }
    internal async Task<WatchFrame?> ArchiveAsync(WatchArchive a,string point,int seat,CancellationToken ct)
    {
        var entry=Points(a).FirstOrDefault(x=>x.Point.Key==point);
        if(entry==null || !(seat<0?entry.Point.God:entry.Point.Seats.Contains(seat)))return null;
        // A source id and frame must come from the enumerated catalog. User strings
        // never form a path. No fall back to the world or another seat on a miss.
        string folder=seat<0?entry.Folder:Path.Combine(entry.Folder,$"empire_{seat}");
        string file=Path.Combine(folder,seat<0?"god_view_full_hexes.json.gz":"human_view.json.gz");
        if(seat<0 && !Plain(file))file=Path.Combine(folder,"god_view_summary.json.gz");
        if(!Folder(a.Root) || !Folder(Path.GetDirectoryName(entry.Folder)!) ||
            !Folder(entry.Folder) || !Folder(folder) || !Plain(file))return null;
        long stamp=File.GetLastWriteTimeUtc(file).Ticks;
        string activity=Path.Combine(a.Root,"tool_calls.jsonl");
        long logStamp=Plain(activity)?File.GetLastWriteTimeUtc(activity).Ticks:0;
        string name=a.Match.Id+"."+entry.Point.Key+"."+entry.Load+"."+seat+"."+stamp+"."+logStamp;
        // A later scoreboard must not be attached to a player's cache or
        // carried backwards to another frame of the match.
        bool finalCandidate=seat<0 && entry.Point.Frame==null && a.Match.State=="Completed" && a.Match.Last==entry.Point.Turn;
        await capture.WaitAsync(ct);
        try
        {
            if(cache.TryGetValue(name,out var hit))return finalCandidate?
                hit.Data with {Podium=EndOfRun(a,entry,hit.Data)??hit.Data.Podium}:hit.Data;
            await using var raw=FileIn(file);
            int maxBytes=file.EndsWith("god_view_summary.json.gz",StringComparison.OrdinalIgnoreCase)
                ? LiveTelemetryService.MaxGzipSummaryBytes
                : LiveTelemetryService.MaxGzipFullViewBytes;
            byte[] utf8Bytes=await LiveTelemetryService.ReadGzipBytesBoundedAsync(raw,maxBytes,ct);
            using var doc=JsonDocument.Parse(utf8Bytes);
            var sample=Parse(doc,seat,a.Game,entry.Load,entry.Point,a.Match.Count);
            // Per-frame replays stop at capture time. A conventional turn
            // archive has only the opening view, so its panel is a turn log.
            DateTimeOffset? cutoff=null;
            if(entry.Point.Frame.HasValue)
            {
                var stampText=doc.RootElement.Get(seat<0?"Overview":"Meta").Text("CapturedAtUtc");
                cutoff=DateTimeOffset.TryParse(stampText,out var taken)?taken:DateTimeOffset.MinValue;
            }
            await AppendActivity(a.Root,sample,seat,ct,cutoff,liveTail:false);
            Keep(name,sample);
            return finalCandidate?sample with {Podium=EndOfRun(a,entry,sample)??sample.Podium}:sample;
        }
        finally {capture.Release();}
    }
    private void Keep(string key,WatchFrame data)
    {
        while(cache.Count>0 && (cache.Count>=12 ||
            cache.Values.Sum(v=>v.Data.Tiles.Length)+data.Tiles.Length>125000))
            cache.Remove(cache.OrderBy(p=>p.Value.Time).First().Key);
        cache[key]=(DateTime.UtcNow,data);
    }
}
