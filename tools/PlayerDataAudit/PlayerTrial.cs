using System.Text.Json;
using System.Text.Json.Nodes;

// Require both observed boundaries from the exact completed run. The operator
// condition, opening and player-result files are never inputs to a player.
internal sealed class PlayerTrial
{
    private readonly JsonElement reference;
    private readonly int start,stop,count,version;
    private static void Check(bool ok)
    {
        if(!ok)throw new InvalidDataException("The trial boundary is incomplete, inconsistent or unrelated.");
    }

    internal static byte[] ManifestBytes(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        var data=new byte[checked((int)input.Length)];
        input.ReadExactly(data);
        if (input.ReadByte()!=-1)throw new InvalidDataException("Manifest changed during audit.");
        return data;
    }

    internal static PlayerTrial Open(string root,int signature)
    {
        using var manifest=JsonDocument.Parse(ManifestBytes(Path.Combine(root,"match_manifest.json")));
        using var report=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"scenario_reference.json")));
        return new PlayerTrial(manifest.RootElement,report.RootElement.Clone(),signature);
    }

    private PlayerTrial(JsonElement m, JsonElement r,int signature)
    {
        reference=r; version=signature;
        start=r.GetProperty("Turn").GetInt32();
        stop=r.GetProperty("StopTurn").GetInt32();
        count=m.GetProperty("NumberOfMajorEmpires").GetInt32();
        var players=r.GetProperty("Players").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        Check(m.GetProperty("Status").GetString()=="Completed" && start>=1 && stop>start &&
            m.GetProperty("TotalTurnsCompleted").GetInt32()==stop-start &&
            m.GetProperty("TotalLlmCalls").GetInt32()>0 && !m.GetProperty("ConfirmedGameEnd").GetBoolean() &&
            m.GetProperty("FirstRecordedTurn").GetInt32()==start && m.GetProperty("LastRecordedTurn").GetInt32()==stop-1 &&
            m.GetProperty("GameId").GetString()==r.GetProperty("GameId").GetString() &&
            m.GetProperty("LastLoadId").GetString()==r.GetProperty("LoadId").GetString() &&
            players.Length>0 && players.Distinct().Count()==players.Length && players.All(x=>x>=0 && x<count) &&
            Guid.TryParseExact(r.GetProperty("Id").GetString(),"N",out var id) && id!=Guid.Empty &&
            r.GetProperty("Verified").GetBoolean() && r.GetProperty("FingerprintVersion").GetInt32()==signature);
    }

    internal void CheckBoundary(JsonElement r,int turn,int frame,int seats,int last)
    {
        bool opening=last<0;
        Check(seats==count && turn==(opening?start:stop) && frame>last &&
            r.GetProperty("Schema").GetInt32()==1 &&
            r.GetProperty("Mode").GetString()==(opening?"PlayerOpening":"PlayerResult") &&
            r.GetProperty("GameId").GetString()==reference.GetProperty("GameId").GetString() &&
            r.GetProperty("LoadId").GetString()==reference.GetProperty("LoadId").GetString() &&
            r.GetProperty("PreparationId").GetString()==reference.GetProperty("Id").GetString() &&
            r.GetProperty("StartTurn").GetInt32()==start && r.GetProperty("StopTurn").GetInt32()==stop &&
            r.GetProperty("CurrentSandboxState").GetString()=="SandboxState_TurnMain" &&
            r.GetProperty("AllSeatsHeld").GetBoolean() && r.GetProperty("FingerprintVersion").GetInt32()==version &&
            JsonNode.DeepEquals(JsonNode.Parse(r.GetProperty("Build").GetRawText()),
                JsonNode.Parse(reference.GetProperty("Build").GetRawText())) &&
            r.GetProperty("OpeningDigest").GetString()==reference.GetProperty("Fingerprint").GetString() &&
            r.GetProperty("ObservedDigest").GetString() is {Length:64} hash && hash.All(Uri.IsHexDigit) &&
            (!opening || frame==reference.GetProperty("SandboxFrame").GetInt32() &&
                hash==reference.GetProperty("Fingerprint").GetString()));
    }
}
