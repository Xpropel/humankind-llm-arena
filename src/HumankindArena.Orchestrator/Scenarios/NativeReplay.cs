using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Independent reloads never count as temporal evidence. Native turn and phase archives have
// their own manifest and identities. They are not a match transcript or a playable handoff.
internal static class NativeReplay
{
    private static JsonElement Read(string path)
    {
        using var document=JsonDocument.Parse(File.ReadAllBytes(path));
        return document.RootElement.Clone();
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidDataException("Native archive rejected. " + reason);
    }

    internal static IEnumerable<OpeningReplay.Input> Inputs(string root, bool phases, CancellationToken ct)
    {
        var manifest=Read(Path.Combine(root,"journey.json"));
        var plan=Read(Path.Combine(root,"recording.json"));
        string id=manifest.GetProperty("PreparationId").GetString() ?? "";
        string game=manifest.GetProperty("GameId").GetString() ?? "";
        string load=manifest.GetProperty("LoadId").GetString() ?? "";
        if (manifest.TryGetProperty("StartSha256",out var stamp))
        {
            string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                File.ReadAllBytes(Path.Combine(root,"recording.json"))));
            Require(hash==stamp.GetString(),"Start record changed.");
            if (manifest.TryGetProperty("GameResult",out var final) && final.ValueKind==JsonValueKind.Object)
                Require(plan.GetProperty("NoOperatorInputs").GetBoolean() &&
                    Read(Path.Combine(root,"game_result.json")).GetProperty("StartSha256").GetString()==hash,
                    "Mismatched native end and start records.");
        }
        else throw new InvalidDataException("Native archive rejected. Missing start record digest.");
        int start=plan.GetProperty("SourceTurn").GetInt32();
        int end=plan.GetProperty("TargetTurn").GetInt32();
        int count=plan.GetProperty("SeatCount").GetInt32();
        int last=manifest.GetProperty("LastTurn").GetInt32();
        bool held=manifest.GetProperty("ReachedBarrier").GetBoolean();
        Require(ExperimentFiles.ValidId(id) && plan.GetProperty("PreparationId").GetString()==id &&
            !string.IsNullOrWhiteSpace(game) && !string.IsNullOrWhiteSpace(load) &&
            plan.GetProperty("Mode").GetString()=="NativeObservation" &&
            plan.GetProperty("Schema").GetInt32()==1 && manifest.GetProperty("Schema").GetInt32()==1 &&
            manifest.GetProperty("SourceTurn").GetInt32()==start && start>=0 && end>=start &&
            manifest.GetProperty("RequestedTurn").GetInt32()==end && count is >=2 and <=10 &&
            (held ? last==end && (!manifest.TryGetProperty("GameResult",out var result) ||
                result.ValueKind==JsonValueKind.Null) : NativeJourney.EndWitness(root,manifest,count,end)),"Unconfirmed recording.");
        var frames=manifest.GetProperty("Frames").EnumerateObject()
            .ToDictionary(x=>int.Parse(x.Name,System.Globalization.CultureInfo.InvariantCulture),x=>x.Value.GetInt32());
        string directory=Path.Combine(root,phases?"phases":"turns");
        var folders=Directory.Exists(directory) ? Directory.GetDirectories(directory).Order(StringComparer.Ordinal).ToArray() : [];
        int expected=phases ? manifest.GetProperty("AdditionalFrames").GetInt32() : frames.Count;
        Require(folders.Length==expected && frames.Count>0 && frames.All(x=>x.Key>=start && x.Key<=last && x.Value>=0),
            "Recording group count or frame table differs.");
        int lastTurn=-1,lastFrame=-1;
        foreach (string folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            var record=Read(Path.Combine(folder,"observation.json"));
            int turn=record.GetProperty("Turn").GetInt32();
            int frame=record.GetProperty("SandboxFrame").GetInt32();
            string? version=record.GetProperty("PluginVersion").GetString();
            Require(record.GetProperty("Schema").GetInt32()==1 && record.GetProperty("Mode").GetString()=="NativeObservation" &&
                record.GetProperty("PreparationId").GetString()==id && record.GetProperty("GameId").GetString()==game &&
                record.GetProperty("LoadId").GetString()==load && record.GetProperty("NumberOfMajorEmpires").GetInt32()==count &&
                record.GetProperty("AdditionalFrame").GetBoolean()==phases && PlayerViewBoundary.SupportsLiveOrders(version) &&
                record.GetProperty("FingerprintVersion").GetInt32()==OpeningDecisions.Version &&
                frames.TryGetValue(turn,out int opening) && (phases ? frame>opening : frame==opening) &&
                Path.GetFileName(folder)==(phases?$"T{turn:D4}-{frame:D6}":$"turn_{turn:D4}") &&
                lastTurn<=turn && lastFrame<frame && Directory.GetDirectories(folder,"empire_*").Length==count,
                $"T{turn} identity, order or capture mismatch.");
            var players=new Dictionary<int,EmpireCompleteHumanView>();
            for(int seat=0;seat<count;seat++)
            {
                var view=OpeningReplay.LoadArchived(Path.Combine(folder,$"empire_{seat}","human_view.json.gz"),record,seat,count);
                PlayerViewBoundary.Check(view,seat,game,turn);
                var meta=view.Meta;
                Require(meta.LoadId==load && meta.SandboxFrame==frame && meta.NumberOfMajorEmpires==count &&
                    meta.BridgeVersion==version && view.Map.HexTilesIncluded &&
                    (!meta.IsAlive || view.UnavailableSections.Count==0) &&
                    (seat==0 || meta.CapturedAtUtc==players[0].Meta.CapturedAtUtc),
                    $"Incomplete or unrelated T{turn} seat.");
                players.Add(seat,view);
            }
            Require(record.GetProperty("ObservedDigest").GetString()==ScenarioPlan.Fingerprint(players) &&
                record.GetProperty("BattleDigest").GetString()==NativeJourney.BattleSignature(players),
                $"T{turn} content differs from the recorded group.");
            lastTurn=turn;
            lastFrame=frame;
            foreach (var pair in players)
                yield return new OpeningReplay.Input(pair.Key,turn,game,()=>pair.Value);
        }
    }
}
