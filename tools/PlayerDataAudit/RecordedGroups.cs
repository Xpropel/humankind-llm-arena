using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

// Count only published groups. A native journey supports comparisons within its
// single load. Reopened positions are cross-sectional observations only.
internal static class RecordedGroups
{
    internal static bool HiddenSeed(JsonElement meta) =>
        meta.TryGetProperty("WorldSeed",out var seed) && (seed.ValueKind==JsonValueKind.Null ||
            seed.ValueKind==JsonValueKind.Number && seed.TryGetInt32(out var value) && value==0 &&
            (!meta.TryGetProperty("BridgeVersion",out var version) ||
                Version.TryParse(version.GetString(),out var v) && v < new Version(0,6,17)));

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidDataException("Inconsistent observation group or recording scope.");
    }

    private static bool Digest(string? value) => value is {Length:64} && value.All(Uri.IsHexDigit);

    private static void Stable(JsonElement r, int endFrame)
    {
        var digest = r.GetProperty("Fingerprint").GetString();
        var samples = r.GetProperty("Captures").EnumerateArray().ToArray();
        int frame = r.GetProperty("StartFrame").GetInt32();
        Check(Digest(digest) && samples.Length >= 3 && frame >= 0 &&
            frame == samples[0].GetProperty("SandboxFrame").GetInt32());
        for (int index=0; index<samples.Length; index++)
        {
            var sample = samples[index];
            int current = sample.GetProperty("SandboxFrame").GetInt32();
            Check(current >= frame && current <= endFrame);
            frame = current;
            // Allow earlier automatic stages and movement during loading. The native
            // capture procedure requires the last three reads to agree and be idle.
            if (index>=samples.Length-3)
                Check(!sample.GetProperty("Automatic").GetBoolean() &&
                    sample.GetProperty("Fingerprint").GetString()==digest);
        }
        Check(frame==endFrame);
        if (r.TryGetProperty("DistinctCaptureFrames",out var distinct))
            Check(distinct.GetInt32()==samples.Select(s=>s.GetProperty("SandboxFrame").GetInt32()).Distinct().Count());
    }

    public static void Read(string root, bool openings, Action<JsonElement> count, int maxSignature, BuildStamp? expected, bool scenarios, bool phases=false, bool playerTrial=false)
    {
        string file = openings ? "operator.json" : "observation.json";
        var loads = new HashSet<string>(StringComparer.Ordinal);
        var trial=playerTrial?PlayerTrial.Open(root,maxSignature):null;
        var directory=Path.Combine(playerTrial?Path.Combine(root,"scenario"):root,phases?"phases":"turns");
        var folders = Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal).ToList();
        Check(folders.Count>0 && !(phases && openings) && (!playerTrial ||
            folders.Count==2 && !phases && !openings && expected!=null));
        using var manifest = (openings || playerTrial) ? null : JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"journey.json")));
        int priorFrame=-1,priorTurn=-1,expectedSeats=0;
        if (manifest!=null)
        {
            var run=manifest.RootElement;
            byte[] marker=File.ReadAllBytes(Path.Combine(root,"recording.json"));
            using var plan=JsonDocument.Parse(marker);
            var r=plan.RootElement;
            if(run.TryGetProperty("StartSha256",out var hash))
            {
                Check(hash.GetString()==Convert.ToHexString(SHA256.HashData(marker)));
                if(!run.GetProperty("ReachedBarrier").GetBoolean())Check(r.GetProperty("NoOperatorInputs").GetBoolean());
            }
            else Check(maxSignature<12 && !r.TryGetProperty("NewLobby",out _));
            int first=run.GetProperty("SourceTurn").GetInt32(),last=run.GetProperty("LastTurn").GetInt32();
            int stop=r.GetProperty("TargetTurn").GetInt32();
            expectedSeats=r.GetProperty("SeatCount").GetInt32();
            bool held=run.GetProperty("ReachedBarrier").GetBoolean();
            if (held)Check(last==stop && (!run.TryGetProperty("GameResult",out var leaked) ||
                leaked.ValueKind==JsonValueKind.Null));
            else Check(JourneyEnd.CheckResult(root,run,expectedSeats,expected) && last<=stop);
            var table=run.GetProperty("Frames").EnumerateObject().ToArray();
            Check(run.GetProperty("Schema").GetInt32()==1 && r.GetProperty("Schema").GetInt32()==1 &&
                r.GetProperty("Mode").GetString()=="NativeObservation" &&
                run.GetProperty("PreparationId").GetString()==r.GetProperty("PreparationId").GetString() &&
                first>=0 && last>=first && r.GetProperty("SourceTurn").GetInt32()==first &&
                run.GetProperty("RequestedTurn").GetInt32()==stop &&
                table.Length>0 && table.All(x=>int.TryParse(x.Name,out int t) && t>=first && t<=last && x.Value.GetInt32()>=0) &&
                (phases ? run.GetProperty("AdditionalFrames").GetInt32() : table.Length)==folders.Count);
        }
        int size=0;
        BuildStamp? batch=null;
        (string?,int)? format=null;
        foreach(var folder in folders)
        {
            using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,file)));
            var r=doc.RootElement;
            if (expected!=null) Check(r.GetProperty("PluginVersion").GetString()==ArenaRelease.Current);
            var stamp=BuildStamp.Read(r);
            if (expected!=null && stamp!=expected)
                throw new InvalidDataException("Inconsistent observation group. Expected the current game, host, client and manual builds. Use --historical-openings only for historical coverage.");
            if (stamp==null && r.GetProperty("PluginVersion").GetString()!="0.6.16")
                throw new InvalidDataException("Inconsistent observation group. Missing module identifiers.");
            batch??=stamp;
            Check(stamp==batch);
            var game=r.GetProperty("GameId").GetString();
            var load=r.GetProperty("LoadId").GetString();
            int turn=r.GetProperty("Turn").GetInt32();
            int frame=r.GetProperty(openings ? "EndFrame":"SandboxFrame").GetInt32();
            int seats=openings?r.GetProperty("Plan").GetProperty("SeatCount").GetInt32():r.GetProperty("NumberOfMajorEmpires").GetInt32();
            if (size==0)size=seats;
            Check(size==seats && seats is >=2 and <=10 && !string.IsNullOrWhiteSpace(game) && !string.IsNullOrWhiteSpace(load) &&
                  turn>=0 && frame>=0 && r.GetProperty("PluginVersion").GetString() is ("0.6.16" or "0.6.17" or "0.6.18" or "0.6.19" or ArenaRelease.Current) &&
                  Path.GetFileName(folder)==(phases?$"T{turn:D4}-{frame:D6}":$"turn_{turn:D4}") && Directory.GetDirectories(folder,"empire_*").Length==seats);
            if (openings)
            {
                var plan=r.GetProperty("Plan");
                int signature=r.GetProperty("FingerprintVersion").GetInt32();
                string? version=r.GetProperty("PluginVersion").GetString();
                format ??= (version,signature);
                Check(format.Value==(version,signature));
                if (expected!=null) Check(signature==maxSignature);
                if (version is "0.6.17" or "0.6.18" or "0.6.19" or ArenaRelease.Current)
                {
                    Stable(r,frame);
                    Check(plan.GetProperty("NewGame").ValueKind==JsonValueKind.Null &&
                        (scenarios || plan.GetProperty("Players").ValueKind==JsonValueKind.Null) &&
                        r.GetProperty("Seats").EnumerateArray().Select((item,index)=>
                            item.GetProperty("Seat").GetInt32()==index && item.GetProperty("Turn").GetInt32()==turn).All(x=>x));
                }
                Check(r.GetProperty("Schema").GetInt32()==2 &&
                    (version=="0.6.16" && signature==5 || (version is "0.6.17" or "0.6.18" or "0.6.19" or ArenaRelease.Current) && signature>=6 && signature<=maxSignature) &&
                    r.GetProperty("ConditionsMet").GetBoolean() && r.GetProperty("Failures").GetArrayLength()==0 &&
                    r.GetProperty("Seats").GetArrayLength()==seats && plan.GetProperty("TargetTurn").GetInt32()==turn &&
                    (scenarios ? plan.GetProperty("SourceTurn").GetInt32()<=turn : plan.GetProperty("SourceTurn").GetInt32()==turn) &&
                    Digest(plan.GetProperty("SourceSha256").GetString()) &&
                    (scenarios || new[]{"Stocks","BeforeHandoff","AtHandoff"}.All(k=>plan.GetProperty(k).GetArrayLength()==0)) &&
                    loads.Add(load!));
            }
            else if(trial!=null)
            {
                trial.CheckBoundary(r,turn,frame,seats,priorFrame);
                priorFrame=frame;
            }
            else
            {
                var run=manifest!.RootElement;
                int opening=run.GetProperty("Frames").GetProperty(turn.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetInt32();
                Check(seats==expectedSeats && turn>=priorTurn && frame>priorFrame &&
                    (phases ? frame>opening : frame==opening) &&
                    r.GetProperty("FingerprintVersion").GetInt32()==maxSignature);
                Check(r.GetProperty("Schema").GetInt32()==1 && r.GetProperty("Mode").GetString()=="NativeObservation" &&
                    r.GetProperty("AdditionalFrame").GetBoolean()==phases && run.GetProperty("GameId").GetString()==game &&
                    run.GetProperty("LoadId").GetString()==load &&
                    run.GetProperty("PreparationId").GetString()==r.GetProperty("PreparationId").GetString() &&
                    Digest(r.GetProperty("ObservedDigest").GetString()));
                priorFrame=frame;
                priorTurn=turn;
            }
            var hashes=default(JsonElement);
            bool bound=r.GetProperty("FingerprintVersion").GetInt32()>=11;
            if (bound)
            {
                Check(r.TryGetProperty("ArchiveSeatSha256",out hashes) && hashes.ValueKind==JsonValueKind.Array &&
                    hashes.GetArrayLength()==seats);
                if (openings)
                    Check(Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(r.GetProperty("Seats"))))==
                        r.GetProperty("Fingerprint").GetString());
            }
            DateTimeOffset? captured=null;
            for(int i=0;i<seats;i++)
            {
                using var input=File.OpenRead(Path.Combine(folder,$"empire_{i}","human_view.json.gz"));
                using var gzip=new GZipStream(input,CompressionMode.Decompress);
                using var digest=SHA256.Create();
                using var payload=new CryptoStream(gzip,digest,CryptoStreamMode.Read);
                using var view=JsonDocument.Parse(payload);
                if (bound) Check(hashes[i].ValueKind==JsonValueKind.String && hashes[i].GetString()==Convert.ToHexString(digest.Hash!));
                var v=view.RootElement;
                var m=v.GetProperty("Meta");
                if (expected!=null)
                {
                    var time=m.GetProperty("CapturedAtUtc").GetDateTimeOffset();
                    captured??=time;
                    Check(time!=default && time==captured);
                }
                Check(m.GetProperty("EmpireIndex").GetInt32()==i && HiddenSeed(m) &&
                    m.GetProperty("GameId").GetString()==game && m.GetProperty("LoadId").GetString()==load &&
                    m.GetProperty("NumberOfMajorEmpires").GetInt32()==seats && m.GetProperty("Turn").GetInt32()==turn &&
                    m.GetProperty("SandboxFrame").GetInt32()==frame && m.GetProperty("BridgeVersion").GetString()==r.GetProperty("PluginVersion").GetString() &&
                    v.GetProperty("Map").GetProperty("HexTilesIncluded").GetBoolean() &&
                    (!m.GetProperty("IsAlive").GetBoolean() || v.GetProperty("UnavailableSections").GetArrayLength()==0) &&
                    v.GetProperty("Economy").GetProperty("Resources").EnumerateArray().All(x=>!x.GetProperty("HaveGodAccess").GetBoolean()));
                count(v);
            }
        }
    }
}
