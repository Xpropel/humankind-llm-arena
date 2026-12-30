using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed partial class WatchLibrary
{
    private async Task<JsonDocument> Fetch(string local,WatchLive? live,CancellationToken ct)
    {
        using var req=new HttpRequestMessage(HttpMethod.Get,local);
        req.Headers.Add("X-Arena-Observer","1");
        if(live!=null)
        {
            req.Headers.Add("X-Arena-Game",live.Game);
            req.Headers.Add("X-Arena-Session",live.Load);
            req.Headers.Add("X-Arena-Turn",live.Point.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        using var reply=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        reply.EnsureSuccessStatusCode();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await using var raw=await reply.Content.ReadAsStreamAsync(timeout.Token);
        return await JsonDocument.ParseAsync(raw,cancellationToken:timeout.Token);
    }

    internal async Task<WatchLive?> LiveAsync(CancellationToken ct)
    {
        try
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            using var health=await Fetch("health",null,deadline.Token);
            var h=health.RootElement;
            if(h.Flag("IsInGame")!=true || h.Get("Session").Flag("LoadingScreenVisible")!=false ||
                h.Get("Session").Flag("SandboxStarted")!=true ||
                h.Get("Session").Text("LastSessionAction") is "LeaveGameRequested" or "LeavingToOutGame" ||
                h.Get("MainThreadAgeMs").ValueKind!=JsonValueKind.Undefined &&
                h.Value("MainThreadAgeMs") is not (>=0 and <10000))return null;
            using var overview=await Fetch("game/overview?fresh=false&cacheOnly=true",null,deadline.Token);
            var g=overview.RootElement;
            if(g.Int("NumberOfMajorEmpires") is not int count || count is <1 or >10 ||
                g.Int("Turn") is not int turn || turn<0)return null;
            string load=g.Text("LoadId"),game=g.Text("GameId");
            if(g.Flag("IsInGame")!=true || game=="" || load=="" ||
                g.Get("Session").Flag("LoadingScreenVisible")!=false)return null;
            int[] seats=Enumerable.Range(0,count).ToArray();
            var current=RelatedRun(game,load,count);
            var (stage,target)=ObserveStage(h.Get("Session"),current,turn);
            var render=h.Get("Render");
            var match=new WatchMatch("live-"+Key(game+" "+load),"Live match","","Live",count,
                current?.Match.Players??Array.Empty<int>(),current?.Match.Models??Array.Empty<string>(),turn,turn,current?.Match.Calls,true);
            // Live observer polling never forces fresh ExtractAndPublish captures to avoid AiApiMutex contention.
            bool needsFresh=false;
            return new(game,load,match,new WatchPoint("now",turn,null,true,seats),render.Label("Mode"),
                render.Flag("WindowMinimized"),needsFresh,stage,target,current,WatchJson.NonNegative(g.Int("SandboxFrame")));
        }
        catch(OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch(Exception ex) when(ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            Interlocked.Increment(ref liveFetchErrorCount);
            Volatile.Write(ref lastLiveFetchError, ex.GetType().Name);
            return null;
        }
    }

    internal async Task<WatchFrame?> CurrentAsync(WatchLive live,int seat,CancellationToken ct)
    {
        string name=live.Match.Id+"."+live.Point.Turn+"."+seat;
        await capture.WaitAsync(ct);
        try
        {
            // A seat's scoreboard permission lives on its own fresh response.
            // The public overview frame alone cannot prove that it is unchanged.
            if(seat<0 && !live.Fresh && cache.TryGetValue(name,out var hit) && hit.Data.Frame==live.ObservedFrame &&
                (DateTime.UtcNow-hit.Time).TotalSeconds<1.75)
                return hit.Data with {Runtime=Observe(live,seat)};
            string path=seat<0?"spectator/god-view":"empires/"+seat+"/human-view";
            using var doc=await Fetch(path+"?includeHexes=true&fresh=false&cacheOnly=true",live,ct);
            var sample=Parse(doc,seat,live.Game,live.Load,live.Point,live.Match.Count);
            if(sample.Frame<live.ObservedFrame)return null;
            var record=live.Related;
            if(record!=null && live.Stage is "Playing" or "Paused")await AppendActivity(record.Root,sample,seat,ct,liveTail:true);
            using var final=await Fetch("game/overview?fresh=false&cacheOnly=true",live,ct);
            var g=final.RootElement;
            if(g.Text("GameId")!=live.Game || g.Text("LoadId")!=live.Load || g.Int("Turn")!=sample.Turn ||
                g.Flag("IsInGame")!=true || g.Get("Session").Flag("LoadingScreenVisible")!=false)return null;
            sample=sample with {Runtime=Observe(live,seat)};
            if(seat<0)Keep(name,sample);
            return sample;
        }
        finally {capture.Release();}
    }

    private long liveFetchErrorCount;
    private string? lastLiveFetchError;
    private long activityParseErrorTotal;
    private string? lastActivityParseErrorSnippet;
    private string? lastActivityParseErrorAtUtc;
    private sealed record ActionHeader(int EmpireIndex,int Round,string ToolName,string Outcome,long Sequence,DateTimeOffset? At);
    private sealed class ActivityCache
    {
        public long Offset,Sequence,LastUsedSeq,ParseErrorCount;
        public int PrunedBeforeTurn;
        public DateTime Modified;
        public string? LastParseErrorSnippet;
        public string? LastParseErrorAtUtc;
        public readonly Dictionary<(int Turn,int Seat),Queue<ActionHeader>> Recent=new();
    }
    internal object GetDiagnostics() => new
    {
        liveFetchErrorCount = Interlocked.Read(ref liveFetchErrorCount),
        lastLiveFetchError = Volatile.Read(ref lastLiveFetchError),
        listScanErrorCount = Interlocked.Read(ref listScanErrorCount),
        lastListScanError = Volatile.Read(ref lastListScanError),
        activityParseErrorCount = Interlocked.Read(ref activityParseErrorTotal),
        lastActivityParseErrorSnippet = Volatile.Read(ref lastActivityParseErrorSnippet),
        lastActivityParseErrorAtUtc = Volatile.Read(ref lastActivityParseErrorAtUtc)
    };
    private long activityAccessSeq;
    private readonly Dictionary<string,ActivityCache> activities=new();
    private static string SanitizeSnippet(byte[] bytes,int offset,int count)
    {
        int take=Math.Min(Math.Max(0,count),48);
        string raw=System.Text.Encoding.UTF8.GetString(bytes,offset,take).Replace('\r',' ').Replace('\n',' ').Trim();
        return Regex.Replace(raw,@"(?i)(sk-[a-z0-9_-]+|bearer\s+\S+)","[redacted]");
    }
    private void ReadActivity(ActivityCache state,byte[] bytes,int length)
    {
        int bom=length>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191 ? 3:0;
        try
        {
            using var row=JsonDocument.Parse(bytes.AsMemory(bom,length-bom));
            var obj=row.RootElement;
            if(obj.Int("Turn") is not int turn || turn<0 ||
                obj.Int("EmpireIndex") is not int who || who is <0 or >=10 ||
                obj.Int("Round") is not int round || round<0)return;
            string action=obj.Label("ToolName",52);
            if(!Regex.IsMatch(action,"^[a-z][a-z0-9_]+$") ||
                action is "view_panel" or "read_manual" or "save_notes" or "send_feedback" or "send_telegram" or
                    "read_notes" or "send_message" or "map_atlas" or "map_city" or "map_hex" or "map_pins" or "map_route" or
                    "inspect_definition" or "battle_preview" or "army_cursor_preview" ||
                obj.Flag("Succeeded") is not bool succeeded)return;
            if(!state.Recent.TryGetValue((turn,who),out var q))state.Recent[(turn,who)]=q=new();
            string outcome=obj.Text("ErrorCode")=="TurnAdvancedBeforeDispatch"?"expired":
                obj.Flag("PendingVerification")==true?"pending":succeeded?"ok":"blocked";
            q.Enqueue(new(who,round,action,outcome,++state.Sequence,
                DateTimeOffset.TryParse(obj.Text("TimestampUtc"),out var at)?at:null));
            if(q.Count>512)q.Dequeue();
        }
        catch(JsonException ex)
        {
            long total = Interlocked.Increment(ref activityParseErrorTotal);
            state.ParseErrorCount++;
            string snippet = SanitizeSnippet(bytes, bom, length - bom);
            string atUtc = DateTimeOffset.UtcNow.ToString("O");
            state.LastParseErrorSnippet = snippet;
            state.LastParseErrorAtUtc = atUtc;
            Volatile.Write(ref lastActivityParseErrorSnippet, snippet);
            Volatile.Write(ref lastActivityParseErrorAtUtc, atUtc);
            if (total <= 5 || total % 50 == 0)
                Console.Error.WriteLine($"[WatchLive] tool_calls.jsonl parse error #{total}: {ex.GetType().Name}");
        }
    }

    private async Task AppendActivity(string root,WatchFrame sample,int seat,CancellationToken ct,DateTimeOffset? cutoff=null,bool liveTail=false)
    {
        string file=Path.Combine(root,"tool_calls.jsonl");
        if(!Plain(file))return;
        await using var f=FileIn(file);
        var stamp=File.GetLastWriteTimeUtc(file);
        if(!activities.TryGetValue(file,out var state) || state.Offset>f.Length ||
            state.Offset==f.Length && stamp!=state.Modified ||
            state.PrunedBeforeTurn>0 && sample.Turn<state.PrunedBeforeTurn)
        {
            if(!activities.ContainsKey(file))
            {
                while(activities.Count>=6)
                {
                    string? oldestKey=null;
                    long oldestSeq=long.MaxValue;
                    foreach(var kv in activities)
                    {
                        if(kv.Value.LastUsedSeq<oldestSeq)
                        {
                            oldestSeq=kv.Value.LastUsedSeq;
                            oldestKey=kv.Key;
                        }
                    }
                    if(oldestKey==null)break;
                    activities.Remove(oldestKey);
                }
            }
            activities[file]=state=new();
        }
        state.LastUsedSeq=++activityAccessSeq;
        // Read only through the size observed on entry, and commit complete
        // LF/CRLF lines. A concurrent append or cancellation cannot skip a
        // partial line or duplicate a submitted order on the next request.
        long end=f.Length;
        if(state.Offset<end)
        {
            long pos=state.Offset;
            f.Position=pos;
            byte[] block=new byte[32768];
            using var row=new MemoryStream();
            bool skip=false;
            while(pos<end)
            {
                int n=await f.ReadAsync(block.AsMemory(0,(int)Math.Min(block.Length,end-pos)),ct);
                if(n<=0)break;
                int begin=0;
                while(begin<n)
                {
                    int stop=Array.IndexOf(block,(byte)'\n',begin,n-begin);
                    int amount=(stop<0?n:stop)-begin;
                    skip|=row.Length+amount>1_048_576;
                    if(!skip)row.Write(block,begin,amount);
                    if(stop<0)break;
                    if(!skip && row.Length>0)ReadActivity(state,row.GetBuffer(),(int)row.Length);
                    state.Offset=pos+stop+1;
                    begin=stop+1;
                    row.SetLength(0);
                    skip=false;
                }
                pos+=n;
            }
            state.Modified=stamp;
        }
        if(liveTail && cutoff==null && sample.Turn>2)
        {
            int minKeepTurn=sample.Turn-2;
            List<(int Turn,int Seat)>? staleKeys=null;
            foreach(var key in state.Recent.Keys)
                if(key.Turn<minKeepTurn)(staleKeys??=new()).Add(key);
            if(staleKeys!=null)
                foreach(var key in staleKeys)state.Recent.Remove(key);
            if(minKeepTurn>state.PrunedBeforeTurn)state.PrunedBeforeTurn=minKeepTurn;
        }
        var ops=state.Recent.Where(p=>p.Key.Turn==sample.Turn && (seat<0 || p.Key.Seat==seat))
            .SelectMany(x=>x.Value).Where(x=>cutoff==null || x.At.HasValue && x.At<=cutoff)
            .OrderByDescending(x=>x.Sequence).Take(36)
            .Select(x=>new WatchActivity(x.EmpireIndex,x.Round,x.ToolName,x.Outcome,null));
        sample.Activity.InsertRange(0,ops);
    }
}
