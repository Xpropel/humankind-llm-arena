using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    private sealed partial class RunTailCache
    {
        private sealed record TelegramScope(string RunId,string GameId,string LoadId,int Seats);
        private TelegramScope? _telegramScope;
        private long? _lastTelegram;
        private int? _lastTelegramTurn;

        private void ResetTelegramRows()
        {
            _telegrams.Clear();
            _totalTelegramCount=0;
            _lastTelegram=null;
            _lastTelegramTurn=null;
        }

        private bool SameObservation(JsonNode? overview) =>
            _telegramScope is {} scope && overview is JsonObject obj &&
            obj["GameId"] is JsonValue game && game.TryGetValue<string>(out var g) && scope.GameId==g &&
            obj["LoadId"] is JsonValue load && load.TryGetValue<string>(out var l) && scope.LoadId==l;

        // No cached manifest fallback for the private observer journal. Missing
        // identity is not permission to adopt records from a different load.
        private void RefreshTelegramScope()
        {
            TelegramScope? next=null;
            try
            {
                string file=Path.Combine(_runDir,"match_manifest.json");
                using var doc=JsonDocument.Parse(ReadAllTextShared(file));
                var fields=Fields(doc.RootElement);
                if (fields!=null && Word(fields,"RunId")==_runId &&
                    Word(fields,"GameId") is string game && Word(fields,"LastLoadId") is string load &&
                    Int(fields,"NumberOfMajorEmpires") is int count && count>0)
                    next=new(_runId,game,load,count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                RecordTailError("telegramScope", ex);
            }
            if (next==_telegramScope) return;
            _telegramScope=next;
            _telegramsOffset=0;
            ResetTelegramRows();
        }

        private static Dictionary<string,JsonElement>? Fields(JsonElement row)
        {
            if (row.ValueKind!=JsonValueKind.Object)return null;
            var fields=new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in row.EnumerateObject())if (!fields.TryAdd(p.Name,p.Value))return null;
            return fields;
        }

        private static string? Word(Dictionary<string,JsonElement> fields,string key) =>
            fields.TryGetValue(key,out var x) && x.ValueKind==JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(x.GetString()) ? x.GetString():null;
        private static int? Int(Dictionary<string,JsonElement> fields,string key) =>
            fields.TryGetValue(key,out var x) && x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out int n) ? n:null;

        private void ProcessTelegramLine(string line)
        {
            using var doc=JsonDocument.Parse(line);
            var f=Fields(doc.RootElement);
            if (_telegramScope is not {} scope || f==null ||
                Word(f,"GameId")!=scope.GameId || Word(f,"LoadId")!=scope.LoadId ||
                f.TryGetValue("MailboxEmpireIndex",out var box) && box.ValueKind!=JsonValueKind.Null ||
                f.TryGetValue("MailboxLoadId",out var key) && key.ValueKind!=JsonValueKind.Null ||
                !f.TryGetValue("TelegramId",out var raw) || raw.ValueKind!=JsonValueKind.Number ||
                !raw.TryGetInt64(out long id) || id<=0 || id<=_lastTelegram ||
                Int(f,"Turn") is not int turn || turn<0 || turn<_lastTelegramTurn ||
                Int(f,"SenderEmpireIndex") is not int sender || sender<0 || sender>=scope.Seats ||
                Int(f,"RecipientEmpireIndex") is not int target || target< -1 || target>=scope.Seats || target==sender ||
                !f.TryGetValue("IsPublicBroadcast",out var audience) ||
                audience.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || audience.GetBoolean()!=(target==-1) ||
                Word(f,"Message") is not string body)return;
            _totalTelegramCount++;
            _telegrams.AddLast(new
            {
                // Int64 is serialized as canonical decimal text, including IDs
                // greater than the browser's largest exactly representable integer.
                telegramId=id.ToString(CultureInfo.InvariantCulture),
                turn,
                createdAtUtc=Word(f,"CreatedAtUtc"),
                senderEmpireIndex=sender,
                senderEmpireName=Word(f,"SenderEmpireName"),
                recipientEmpireIndex=target,
                isPublicBroadcast=audience.GetBoolean(),
                subject=Word(f,"Subject"),
                message=body
            });
            while (_telegrams.Count > MaxRetainedTelegrams)
                _telegrams.RemoveFirst();
            _lastTelegram=id;
            _lastTelegramTurn=turn;
        }
    }
}
