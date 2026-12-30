using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Offline operator audit. Use an entire player batch only to check the
// opening digest. The renderer still takes one player's own view at a time.
internal static class OpeningReplay
{
    internal sealed record Input(int Seat,int Turn,string Game,Func<EmpireCompleteHumanView> Read);

    internal static EmpireCompleteHumanView LoadArchived(string path,JsonElement record,int seat,int count)
    {
        if (!record.TryGetProperty("ArchiveSeatSha256",out var list) || list.ValueKind!=JsonValueKind.Array ||
            list.GetArrayLength()!=count || list[seat].ValueKind!=JsonValueKind.String)
            throw new InvalidDataException("Unbound player archive.");
        using var file=File.OpenRead(path);
        using var gzip=new GZipStream(file,CompressionMode.Decompress);
        using var sha=SHA256.Create();
        using var stream=new CryptoStream(gzip,sha,CryptoStreamMode.Read);
        var value=JsonSerializer.Deserialize<EmpireCompleteHumanView>(stream);
        if (value==null || stream.ReadByte()!=-1 || Convert.ToHexString(sha.Hash!)!=list[seat].GetString())
            throw new InvalidDataException("Player archive payload changed.");
        return value;
    }

    internal static EmpireCompleteHumanView Load(string path)
    {
        using var file=File.OpenRead(path);
        using var gzip=new GZipStream(file,CompressionMode.Decompress);
        return JsonSerializer.Deserialize<EmpireCompleteHumanView>(gzip) ??
            throw new InvalidDataException("Missing player view.");
    }

    internal static IEnumerable<Input> Inputs(string root,CancellationToken ct)
    {
        string? game=null;
        HashSet<int> seen=new();
        foreach (var path in Directory.EnumerateDirectories(Path.Combine(root,"turns"),"turn_*")
                     .Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(path).AsSpan(5),out int turn) ||
                !seen.Add(turn) || Path.GetFileName(path)!=$"turn_{turn:D4}")
                throw new InvalidDataException("Unexpected opening directory.");
            Dictionary<int,EmpireCompleteHumanView> players=new();
            try
            {
                using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path,"operator.json")));
                var r=doc.RootElement;
                var b=PreparedBranch.FromReport(r);
                game??=b.Game;
                int count=b.Plan.SeatCount;
                if (game!=b.Game || b.Turn!=turn || Directory.GetDirectories(path,"empire_*").Length!=count ||
                    r.GetProperty("Seats").GetArrayLength()!=count)
                    throw new InvalidDataException();
                for(int i=0;i<count;i++)
                {
                    var v=LoadArchived(Path.Combine(path,$"empire_{i}","human_view.json.gz"),r,i,count);
                    PlayerViewBoundary.Check(v,i,game,turn);
                    var m=v.Meta;
                    if (m.LoadId!=b.Load || m.SandboxFrame!=r.GetProperty("EndFrame").GetInt32() ||
                        m.NumberOfMajorEmpires!=count || !v.Map.HexTilesIncluded || v.UnavailableSections.Count!=0 ||
                        m.BridgeVersion!=r.GetProperty("PluginVersion").GetString() ||
                        !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))
                        throw new InvalidDataException();
                    players.Add(i,v);
                }
                if (ScenarioPlan.Fingerprint(players)!=b.Digest || b.Plan.Check(players).Any() ||
                    Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r.GetProperty("Seats"))))!=b.Digest)
                    throw new InvalidDataException();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidDataException($"Rejected opening T{turn}. {ex.GetType().Name} at {ex.TargetSite?.Name}");
            }
            foreach(var pair in players)
                yield return new(pair.Key,turn,game,()=>pair.Value);
        }
    }
}

internal sealed class OpeningPalette
{
    private sealed class Totals
    {
        internal readonly SortedSet<int> Turns=new();
        internal readonly Dictionary<int,int> Seats=new();
        internal readonly Dictionary<string,int> Reasons=new();
        internal int Offered,Locked,FirstSeat=-1;
        internal int First=-1;
    }

    private readonly Dictionary<string,Totals> counters=
        TurnToolCatalog.AllSpecs.Keys.ToDictionary(x=>x,_=>new Totals());
    private readonly HashSet<(int Turn,int Seat)> observed=new();
    private int inactive;
    internal int Available=>counters.Values.Count(x=>x.Offered>0);
    internal int Checked=>observed.Count-inactive;

    internal void Add(int turn,int seat,bool canPlay,DynamicToolPaletteSnapshot snap)
    {
        var active=snap.ActiveToolNames.ToHashSet(StringComparer.Ordinal);
        var excluded=snap.ExcludedToolsWithReason;
        if (seat is <0 or >9 || turn<0 || active.Count!=snap.ActiveToolNames.Count ||
            active.Count+excluded.Count!=counters.Count ||
            counters.Keys.Any(x=>active.Contains(x)==excluded.ContainsKey(x)) ||
            TurnToolCatalog.AllSpecs.Values.Any(x=>x.IsFixedPanelTool && !active.Contains(x.Name)) ||
            !observed.Add((turn,seat)))
            throw new InvalidDataException("Duplicate or incomplete tool palette.");
        if (!canPlay){inactive++;return;}
        foreach(var (name,c) in counters)
        {
            if (active.Contains(name))
            {
                c.Offered++;
                c.Turns.Add(turn);
                c.Seats[seat]=c.Seats.GetValueOrDefault(seat)+1;
                if (c.First==-1 || turn<c.First) {c.First=turn;c.FirstSeat=seat;}
            }
            else
            {
                // Do not export any values or free text from an exclusion message.
                string reason=excluded[name].Split('(',2)[0];
                if (reason.Length is <1 or >64 || !char.IsAsciiLetter(reason[0]) ||
                    reason.Any(x=>!char.IsAsciiLetterOrDigit(x) && x!='_'))reason="Other";
                c.Reasons[reason]=c.Reasons.GetValueOrDefault(reason)+1;
                c.Locked++;
            }
        }
    }

    internal void Write(string file)
    {
        if (Checked==0 || Path.GetExtension(file).ToLowerInvariant()!=".csv")
            throw new ArgumentException("Choose an opening bank with active seats and a CSV output.");
        var text=new StringBuilder("Tool,Zone,PlayerOpenings,Inactive,Offered,NotOffered,TurnsOffered,FirstTurn,SeatAtFirst,LastTurn,BySeat,ExcludedReasons\n");
        foreach(var (name,c) in counters.OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            if (c.Offered+c.Locked!=Checked)throw new InvalidDataException("Incomplete counts.");
            string seats=string.Join(" ",c.Seats.OrderBy(x=>x.Key).Select(x=>$"E{x.Key}={x.Value}"));
            string reasons=string.Join(" ",c.Reasons.OrderByDescending(x=>x.Value)
                .ThenBy(x=>x.Key,StringComparer.Ordinal).Select(x=>$"{x.Key}={x.Value}"));
            string sample=c.First<0?",,":$"{c.First},E{c.FirstSeat},{c.Turns.Max}";
            string zone=TurnToolCatalog.AllSpecs[name].IsFixedPanelTool?"fixed":"dynamic";
            text.AppendLine($"{name},{zone},{Checked},{inactive},{c.Offered},{c.Locked},{c.Turns.Count},{sample},{seats},{reasons}");
        }
        var target=Path.GetFullPath(file);
        string draft=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(draft,text.ToString(),new UTF8Encoding(true));
            File.Move(draft,target,overwrite:true);
        }
        finally {if(File.Exists(draft))File.Delete(draft);}
    }
}
