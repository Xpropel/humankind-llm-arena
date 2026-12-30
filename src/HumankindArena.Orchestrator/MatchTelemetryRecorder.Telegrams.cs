using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    private readonly Dictionary<long,byte[]> _recordedTelegramIds=new();
    private long? _lastObserverId;
    private int? _lastObserverTurn;
    private static readonly JsonSerializerOptions TelegramRead=new(){Converters={new TelegramWire()}};
    private static byte[] DigestOf(DiplomaticTelegramDto message) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(message));

    // A single original load owns this observer journal. Player mailbox IDs
    // are intentionally unrelated and must never participate in deduplication.
    private void RestoreTelegramArchive()
    {
        if(File.Exists(_telegramsPath))
        {
            using (var stream=File.OpenRead(_telegramsPath))
            {
                if(stream.Length>0)
                {
                    stream.Seek(-1,SeekOrigin.End);
                    if(stream.ReadByte()!='\n')throw new InvalidDataException("Incomplete telegram journal.");
                }
            }
            foreach(string line in File.ReadLines(_telegramsPath,Utf8NoBom))
            {
                using var doc=JsonDocument.Parse(line);
                var obj=doc.RootElement;
                TelegramWire.Fields(obj,"GameId","LoadId");
                if(string.IsNullOrWhiteSpace(_manifest.GameId) || string.IsNullOrWhiteSpace(_manifest.LastLoadId) ||
                    obj.GetProperty("GameId").GetString()!=_manifest.GameId ||
                    obj.GetProperty("LoadId").GetString()!=_manifest.LastLoadId ||
                    _manifest.NumberOfMajorEmpires is not int roster || _manifest.LastRecordedTurn is not int through)
                    throw new InvalidDataException("Unbound observer telegram journal.");
                var row=obj.Deserialize<DiplomaticTelegramDto>(TelegramRead)??throw new InvalidDataException("Missing observer telegram.");
                int minTurn = _lastObserverTurn.HasValue ? _lastObserverTurn.Value : 0;
                TelegramWire.RequireMessage(row,roster,minTurn,through);
                if(_lastObserverId.HasValue && row.TelegramId-_lastObserverId.Value!=1)
                    throw new InvalidDataException("Missing or repeated observer telegram.");
                _recordedTelegramIds.Add(row.TelegramId,DigestOf(row));
                _lastObserverId=row.TelegramId;
                _lastObserverTurn=row.Turn;
            }
        }
        if(_recordedTelegramIds.Count!=_manifest.TotalDiplomaticTelegrams)
            throw new InvalidDataException("Observer message count does not match the journal.");
    }

    public void RecordNewTelegrams(TelegramFeedDto feed,int turn)
    {
        lock(_fileLock)
        {
            if(turn<0 || string.IsNullOrWhiteSpace(_manifest.GameId) || string.IsNullOrWhiteSpace(_manifest.LastLoadId) ||
                _manifest.NumberOfMajorEmpires is not int count)
                throw new InvalidDataException("Missing observer recording scope.");
            TelegramWire.RequireObserver(feed,_manifest.GameId,_manifest.LastLoadId,turn,Math.Max(0,turn-1),count);
            long? last=_lastObserverId;
            int? prior=_lastObserverTurn;
            var pending=new List<(long Id,int Turn,byte[] Digest,System.Text.Json.Nodes.JsonObject Line)>();
            foreach(var t in feed.Telegrams)
            {
                byte[] hash=DigestOf(t);
                if(_recordedTelegramIds.TryGetValue(t.TelegramId,out var recorded))
                {
                    if(!recorded.AsSpan().SequenceEqual(hash))throw new InvalidDataException("Observer sequence reused for another message.");
                    continue;
                }
                if(last.HasValue && t.TelegramId-last.Value!=1 || t.Turn<prior)
                    throw new InvalidDataException("Observer message history is discontinuous.");
                var obj=JsonSerializer.SerializeToNode(t)!.AsObject();
                obj.Add("GameId",feed.GameId);obj.Add("LoadId",feed.LoadId);
                pending.Add((t.TelegramId,t.Turn,hash,obj));
                last=t.TelegramId;prior=t.Turn;
            }
            foreach(var entry in pending)
            {
                AppendJsonLine(_telegramsPath,entry.Line);
                _recordedTelegramIds.Add(entry.Id,entry.Digest);
                _lastObserverId=entry.Id;_lastObserverTurn=entry.Turn;
                _manifest.TotalDiplomaticTelegrams++;
            }
            if(pending.Count>0)FlushManifest();
        }
    }
}
