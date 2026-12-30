using HumankindArena.Audit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Audit the human views opened for decisions. Controller and boundary files
// establish scope only. They never enter the field walker or the temporal cache.
internal sealed class CampaignError(string reason):Exception(reason);

internal sealed record CampaignEvidence(int Schema, string Boundary, int FingerprintVersion,
    int FirstTurn, int LastTurn, int TurnsPlayed, int ObservedUntilTurn, int EndFrame,
    int NumberOfMajorEmpires, int AssignedPlayers, bool AllMajorSeatsSelected,
    int AdjacentSeatTurns, int[] LivingPerTurn, string ManualControlWitness, int Continuations, string ArchiveSha256);

internal sealed partial class PlayerCampaign
{
    private readonly string root;
    private readonly int signature;
    private readonly BuildStamp expected;
    private readonly IReadOnlySet<string> rootKeys;
    private readonly IncrementalHash archive;
    private readonly JsonElement reference, manifest;
    private readonly int[] players;
    private readonly HashSet<int> continued=new();
    private readonly int continuations;
    private readonly int size, start, stop, completed, last;
    private readonly string load, game, preparation, runId;
    private readonly bool manual, tactical, terminal;
    private readonly string[] openingHashes;

    private static void Need(bool valid,string reason)
    {
        if (!valid) throw new CampaignError(reason);
    }

    private static string Text(JsonElement obj,string key)
    {
        var text=obj.GetProperty(key).GetString();
        Need(!string.IsNullOrWhiteSpace(text),"Missing recording identity.");
        return text!;
    }
    private static int Number(JsonElement obj,string key)=>obj.GetProperty(key).GetInt32();
    private static bool Flag(JsonElement obj,string key)=>obj.GetProperty(key).GetBoolean();
    private static bool Digest(string hash) => hash.Length==64 && hash.All(Uri.IsHexDigit) && hash.Any(c=>c!='0');
    private static bool SameSeats(JsonElement ids,int[] expected) =>
        ids.EnumerateArray().Select(v=>v.GetInt32()).Order().SequenceEqual(expected);

    private static void Unique(JsonElement node)
    {
        if (node.ValueKind==JsonValueKind.Array)
        {
            foreach(var item in node.EnumerateArray())Unique(item);
        }
        if (node.ValueKind!=JsonValueKind.Object)return;
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var pair in node.EnumerateObject())
        {
            Need(names.Add(pair.Name),"Duplicate property in campaign evidence.");
            Unique(pair.Value);
        }
    }

    // Keep all reads in fixed paths below the selected run. Reject indirections
    // before reading either an operator receipt or any compressed player view.
    private static void Direct(string path,bool folder)
    {
        var flags=File.GetAttributes(path);
        Need((flags&FileAttributes.ReparsePoint)==0 &&
            ((flags&FileAttributes.Directory)!=0)==folder,"Missing or indirect campaign record.");
    }

    private string PathFor(string relative,bool directory=false)
    {
        var parts=relative.Split('/');
        string here=root;
        for(int i=0;i<parts.Length;i++)
        {
            here=Path.Combine(here,parts[i]);
            Direct(here,directory || i<parts.Length-1);
        }
        return here;
    }

    private void Bind(string relative,byte[] hash)
    {
        // Bind original, uncompressed seat hashes and exact operator file hashes,
        // with canonical relative paths. Never publish private text or raw identifiers.
        archive.AppendData(Encoding.UTF8.GetBytes(relative+"\0"));
        archive.AppendData(hash);
    }

    private JsonElement Read(string file) => Read(file,out _);

    private JsonElement Read(string file,out string digest)
    {
        var bytes=file=="match_manifest.json"?PlayerTrial.ManifestBytes(PathFor(file)):File.ReadAllBytes(PathFor(file));
        byte[] hash=SHA256.HashData(bytes);
        digest=Convert.ToHexString(hash);
        Bind(file,hash);
        using var doc=JsonDocument.Parse(bytes);
        Unique(doc.RootElement);
        return doc.RootElement.Clone();
    }

    private IEnumerable<JsonElement> Lines(string file)
    {
        using var stream=File.OpenRead(PathFor(file));
        using var sha=SHA256.Create();
        using var raw=new CryptoStream(stream,sha,CryptoStreamMode.Read);
        using var reader=new StreamReader(raw,new UTF8Encoding(false,true));
        while(reader.ReadLine() is {} line)
        {
            using var doc=JsonDocument.Parse(line);
            Unique(doc.RootElement);
            yield return doc.RootElement;
        }
        Bind(file,sha.Hash!);
    }

    private void Build(JsonElement data)
    {
        var modules=data.GetProperty("Game");
        Need(Text(modules,"Bridge")==expected.Bridge && Text(modules,"Simulation")==expected.Simulation &&
             Text(modules,"Contracts")==expected.Contracts && Text(data,"Contracts")==expected.Contracts &&
             Text(data,"Host")==expected.Host && Text(data,"Client")==expected.Client &&
             Text(data,"ManualsSha256")==expected.ManualsSha256,
             "Player reference or continuation belongs to another build.");
    }

    private void Identity(JsonElement row,int turn)
    {
        var mods=row.GetProperty("Modules");
        Need(Text(row,"GameId")==game && Text(row,"LoadId")==load && Number(row,"Turn")==turn &&
             Text(row,"PluginVersion")==ArenaRelease.Current && Number(row,"NumberOfMajorEmpires")==size &&
             Text(mods,"Bridge")==expected.Bridge && Text(mods,"Contracts")==expected.Contracts &&
             Text(mods,"Simulation")==expected.Simulation && Number(row,"Schema")==1,
             "Different load, turn, plugin, roster or game modules.");
    }

    private PlayerCampaign(string path,int version,BuildStamp build,IReadOnlySet<string> names,IncrementalHash hash)
    {
        root=path; signature=version; expected=build; rootKeys=names; archive=hash;
        Direct(root,true);
        manifest=Read("match_manifest.json");
        reference=Read("scenario_reference.json");
        start=Number(reference,"Turn");
        stop=Number(reference,"StopTurn");
        size=Number(manifest,"NumberOfMajorEmpires");
        completed=Number(manifest,"TotalTurnsCompleted");
        last=checked(start+completed-1);
        players=reference.GetProperty("Players").EnumerateArray().Select(x=>x.GetInt32()).Order().ToArray();
        load=Text(reference,"LoadId");
        game=Text(reference,"GameId");
        preparation=Text(reference,"Id");
        runId=Text(manifest,"RunId");
        manual=Flag(reference,"RequireManualBattles");
        terminal=Flag(manifest,"ConfirmedGameEnd");
        var cfg=manifest.GetProperty("RedactedConfig");
        tactical=Flag(cfg,"EnableTacticalBattles");
        Build(reference.GetProperty("Build"));
        var referenceBuild=ContinuationRules.ReadBuild(reference.GetProperty("Build"));
        // Historical manifests can lack Build. The verified reference and local binary checks still apply.
        Need(referenceBuild!=null && (!manifest.TryGetProperty("Build",out var manifestBuild) ||
             ContinuationRules.ReadBuild(manifestBuild)==referenceBuild),"Invalid or conflicting manifest build.");
        Need(Text(manifest,"Status")=="Completed" && start>=0 && stop>start && completed>0 &&
             last<stop && Number(manifest,"FirstRecordedTurn")==start &&
             manifest.GetProperty("TotalLlmCalls").GetInt64()>0 &&
             Text(manifest,"GameId")==game && Text(manifest,"LastLoadId")==load &&
             size is >=2 and <=10 && players.Length>0 && players.Distinct().Count()==players.Length &&
             players[0]>=0 && players[^1]<size && Flag(reference,"Verified") &&
             Guid.TryParseExact(preparation,"N",out var id) && id!=Guid.Empty &&
             signature>=12 && Number(reference,"FingerprintVersion")==signature &&
             Digest(Text(reference,"Fingerprint")) && Flag(cfg,"RequireModelDecisions") &&
             Flag(cfg,"RequireManualBattles")==manual && (!manual || tactical) &&
             (long)Number(cfg,"MaxTurns")+1==stop,
             "A completed, bound player run and its exact build are required.");
        if(File.Exists(Path.Combine(root,"trial_continuations.jsonl")))
        {
            var sequence=new ContinuationRules.Journal(start,last,game,load,players);
            foreach(var entry in Lines("trial_continuations.jsonl"))
            {
                Need(ContinuationRules.ReadBuild(entry.GetProperty("Build"))==referenceBuild,
                    "Continuation does not match the complete build.");
                Need(sequence.Check(entry,requireJournalFields:true,legacy:signature<14)==null,
                    "Invalid, duplicate or out-of-order continuation.");
                int t=Number(entry,"Turn");
                if (entry.TryGetProperty("Mode",out _))
                {
                    Need(signature>=13,"The recording predates boundary pauses.");
                    BoundaryResume(entry,t);
                }
                else continued.Add(t);
                continuations++;
            }
            Need(continuations>0,"Empty continuation journal.");
            if (between.Count>0)
            {
                int latest=between.Keys.Max();
                Need(Text(manifest,"BoundaryPauseSha256")==between[latest].Hash,
                    "Final pause digest mismatch.");
            }
        }
        openingHashes=Boundary(true,Number(reference,"SandboxFrame")).Hashes;
    }

    internal static CampaignEvidence Read(string run,string output,Action<JsonElement> count,int version,
        BuildStamp build,IReadOnlySet<string> names)
    {
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(run));
        var dest=Path.GetFullPath(output);
        Need(!dest.StartsWith(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) &&
             !Path.Exists(dest) && !Path.Exists(dest+".evidence.json"),
             "Use a new report path outside the recording.");
        using var archive=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        return new PlayerCampaign(path,version,build,names,archive).Collect(count);
    }

    private CampaignEvidence Collect(Action<JsonElement> count)
    {
        string authority=PathFor("operator_control",true);
        Need(Directory.EnumerateFileSystemEntries(authority).Count()==completed &&
             Directory.EnumerateDirectories(PathFor("turns",true)).Count()==completed,
             "Expected exactly one controller receipt and player opening directory per played turn.");

        int seen=0, previousFrame=-1, previousFollowing=-1, lastObserved=-1;
        var sizes=new List<int>();
        bool marker=false;
        long calls=0;
        var publication = terminal && signature == 14
            ? new TerminalPublicationClock(JsonObject.Create(manifest)!, JsonObject.Create(reference)!) : null;
        foreach(var row in Lines("turn_metrics.jsonl"))
        {
            // Observe once while each checked row is alive. Never re-read or re-hash the journal.
            publication?.Observe(JsonObject.Create(row)!);
            int t=Number(row,"Turn"), frame=Number(row,"OpeningFrame");
            if (between.TryGetValue(t,out var pause))
                Need(pause.Frame==previousFollowing && frame>=pause.Frame,
                    "Boundary resume does not join the two adjacent turns.");
            if (!Flag(row,"Played"))
            {
                // The runner may notice game over at the next loop entry. This
                // is an end marker only, never a playable turn or player sample.
                Need(terminal && !marker && seen==completed && t==last+1 && t==lastObserved &&
                     Number(row,"LlmCallCount")==0 && frame>=previousFollowing &&
                     row.GetProperty("Following").ValueKind==JsonValueKind.Null &&
                     row.GetProperty("BeforeRelease").ValueKind==JsonValueKind.Null,
                     "Unexpected non-player turn in campaign metrics.");
                marker=true;
                previousFollowing=frame;
                continue;
            }
            Need(!marker && seen<completed && t==start+seen && frame>previousFrame && frame>=previousFollowing &&
                 (seen==0 || t==lastObserved) && Number(row,"RoundCapAutoFinalizedSessions")==0 &&
                 row.GetProperty("RoundCapAutoFinalizedEmpires").GetArrayLength()==0 &&
                 Text(row,"EndGameStatus")!="EndGame",
                 "Missing, reordered, ended or automatically finalized player turn.");
            var following=row.GetProperty("Following");
            lastObserved=Number(following,"Turn");
            previousFollowing=Number(following,"Frame");
            bool ended=Text(following,"Status")=="EndGame";
            Need((lastObserved==t+1 || terminal && t==last && lastObserved==t && ended) && previousFollowing>=frame &&
                 (!ended || terminal && t==last),
                 "Missing or invalid turn transition.");
            previousFrame=frame;
            int n=Opening(row,t,frame,previousFollowing,count);
            int c=Number(row,"LlmCallCount");
            // A continuation can finish an already-started turn. The per-turn
            // metric then counts only calls made by the resumed process.
            Need(c>=0 && (continued.Contains(t) || c>=n),
                 "A complete player opening cannot have fewer calls than its living seats.");
            calls+=c;
            sizes.Add(n);
            seen++;
        }
        bool resumed=continued.Count>0;
        long recorded=manifest.GetProperty("TotalLlmCalls").GetInt64();
        int seatTurns=sizes.Sum();
        Need(seen==completed && seatTurns>=2 && recorded>=seatTurns &&
             Number(manifest,"LastRecordedTurn")==last+(marker?1:0) &&
             (resumed ? calls<=recorded : calls==recorded),
             "Inconsistent campaign length or player call total.");
        int endFrame=Finish(lastObserved,previousFollowing,marker ? null : publication);
        return new(1,terminal ? "NativeScoreboard" : "HeldAtStop",signature,start,last,completed,lastObserved,
            endFrame,size,players.Length,players.Length==size,adjacent,sizes.ToArray(),
            !manual ? "NotRequested" : signature>=13 ? "HookBound" : "LegacyNoHookEvidence",continuations,
            Convert.ToHexString(archive.GetHashAndReset()));
    }
}
