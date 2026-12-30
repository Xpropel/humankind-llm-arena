using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed partial class PlayerCampaign
{
    private HashSet<int> previousSeats=new();
    private int adjacent;
    private readonly Dictionary<int,ulong> empireGuids=new();

    private JsonElement[] Roster(JsonElement entries)
    {
        var rows=entries.EnumerateArray().OrderBy(x=>Number(x,"EmpireIndex")).ToArray();
        Need(rows.Length==size && rows.Select(x=>Number(x,"EmpireIndex")).SequenceEqual(Enumerable.Range(0,size)),
            "Duplicate or missing empire in opening or controller roster.");
        return rows;
    }

    // Match the host's selection at the first opening. A loaded position can
    // already contain an eliminated empire requested in the original settings.
    private void CheckAssignments(JsonElement[] opening)
    {
        var settings=manifest.GetProperty("RedactedConfig");
        var living=Enumerable.Range(0,size).Where(i=>Flag(opening[i],"IsAlive"));
        if (settings.TryGetProperty("PlayerSeats",out var list) && list.ValueKind!=JsonValueKind.Null)
        {
            var configured=list.EnumerateArray().Select(x=>x.GetInt32()).ToArray();
            Need(configured.Distinct().Count()==configured.Length && configured.All(i=>i>=0 && i<size) &&
                 living.Where(configured.Contains).SequenceEqual(players),
                 "Selected players disagree with the initial living roster.");
        }
        else
        {
            int n=Number(settings,"EmpireCount");
            Need(n>0 && living.Take(n).SequenceEqual(players),"Unexpected initial player assignment.");
        }
    }

    // A repeated identity invalidates the entire comparison for that object,
    // including fields that occur only once because the other value is null.
    // The observations still count towards sample coverage.
    internal static string?[] ObservationKeys(string parent,FieldTrace field,JsonElement array)
    {
        var keys=new string?[array.GetArrayLength()];
        var first=new Dictionary<string,int>(StringComparer.Ordinal);
        int index=0;
        foreach(var item in array.EnumerateArray())
        {
            string? id=TemporalChecks.ItemKey(parent,field,item);
            if (id!=null)
            {
                if (first.TryAdd(id,index))keys[index]=id;
                else keys[first[id]]=null;
            }
            index++;
        }
        return keys;
    }

    private int Opening(JsonElement metric,int turn,int frame,int following,Action<JsonElement> count)
    {
        string name=FormattableString.Invariant($"turn_{turn:D4}");
        var proof=Read("operator_control/"+name+".json");
        Identity(proof,turn);
        if(proof.TryGetProperty("Build",out var build))Build(build);
        var config=proof.GetProperty("Config");
        int barrier=Number(proof,"BarrierFrame");
        Need(Text(proof,"Mode")=="IndependentPlayerOpening" && Text(proof,"RunId")==runId &&
             Text(proof,"PreparationId")==preparation && Number(proof,"SandboxFrame")==frame &&
             (turn!=start || frame==Number(reference,"SandboxFrame")) && barrier>=frame && barrier<=following &&
             Flag(proof,"BarrierEnabled") && Flag(proof,"RequireModelDecisions") && Flag(config,"Enabled") &&
             Flag(config,"SuppressNativeAiBrainOnLlmEmpires") && Flag(config,"HoldTurnUntilLlmReady") &&
             !Flag(config,"AutoDelegateActiveBattlesOnEndTurn") && Flag(config,"RequireManualBattles")==manual &&
             Flag(config,"EnableTacticalBattles")==tactical && SameSeats(config.GetProperty("LlmControlledEmpireIndices"),players),
             "Missing live turn barrier, wrong controls, or different campaign.");
        if(manual && signature>=13)
        {
            var wait=proof.GetProperty("ManualBattleWait");
            Need(Flag(wait,"HookBound") && Flag(wait,"Enabled"),"Missing manual battle control witness.");
        }
        // Configured players remain on this list after elimination. For each turn
        // take the intersection with the live opening roster, not all major slots.
        var native=Roster(metric.GetProperty("Empires"));
        if(turn==start)CheckAssignments(native);
        var control=Roster(proof.GetProperty("Control"));
        var active=new HashSet<int>();
        for (int i=0;i<size;i++)
        {
            var row=control[i];
            bool alive=Flag(native[i],"IsAlive"), assigned=players.Contains(i);
            Need(Flag(row,"IsAlive")==alive && Flag(row,"IsLlmControlled")==assigned &&
                 row.GetProperty("SuppressedAiBrainRunCount").GetInt64()>=0 &&
                 row.GetProperty("BlockedOrderEmpireReadyCount").GetInt64()>=0,
                 "Opening roster disagrees with game control.");
            if (!assigned || !alive)continue;
            Need(!Flag(row,"IsEngineReady") && !Flag(row,"HasSubmittedEndTurnForCurrentTurn"),
                 "The player was already ready at the recorded opening.");
            active.Add(i);
        }
        Need(active.Count>0 && (turn!=start || active.SetEquals(players)),"Missing active player.");
        var before=metric.GetProperty("BeforeRelease");
        if (before.ValueKind!=JsonValueKind.Null)
        {
            Need(Number(before,"Turn")==turn && Number(before,"Frame")>=barrier && Number(before,"Frame")<=following,
                "Invalid release clock.");
            Roster(before.GetProperty("Empires"));
        }
        Roster(metric.GetProperty("Following").GetProperty("Empires"));
        var hashes=new Dictionary<int,string>();
        foreach(var key in proof.GetProperty("ArchiveSeatSha256").EnumerateArray())
        {
            int seat=Number(key,"Seat");
            string hash=Text(key,"Sha256");
            Need(active.Contains(seat) && Digest(hash) && hashes.TryAdd(seat,hash) &&
                 (turn!=start || hash==openingHashes[seat]),"Wrong person, duplicate or unbound seat digest.");
        }
        var group="turns/"+name;
        var dirs=Directory.EnumerateDirectories(PathFor(group,true)).Select(Path.GetFileName)
            .ToHashSet(StringComparer.Ordinal);
        Need(hashes.Count==active.Count && dirs.SetEquals(active.Select(i=>FormattableString.Invariant($"empire_{i}"))),
            "Missing, foreign, automated or eliminated seat in player openings.");
        DateTimeOffset? captured=null;
        foreach(int seat in active.Order())
        {
            string path=group+FormattableString.Invariant($"/empire_{seat}/human_view.json.gz");
            using var input=File.OpenRead(PathFor(path));
            using var gzip=new GZipStream(input,CompressionMode.Decompress);
            using var sha=SHA256.Create();
            using var payload=new CryptoStream(gzip,sha,CryptoStreamMode.Read);
            using var doc=JsonDocument.Parse(payload);
            Need(Convert.ToHexString(sha.Hash!)==hashes[seat],"The original uncompressed player SHA-256 changed.");
            Bind(path,sha.Hash!);
            var view=doc.RootElement;
            Unique(view);
            var meta=view.GetProperty("Meta");
            var time=meta.GetProperty("CapturedAtUtc").GetDateTimeOffset();
            captured??=time;
            Need(time!=default && time==captured,"Different capture within one player group.");
            CheckView(view,meta,turn,frame,seat);
            count(view);
        }
        adjacent+=previousSeats.Intersect(active).Count();
        previousSeats=active;
        return active.Count;
    }

    private void CheckView(JsonElement view,JsonElement meta,int turn,int frame,int seat)
    {
        Need(rootKeys.SetEquals(view.EnumerateObject().Select(x=>x.Name)) &&
             Number(meta,"EmpireIndex")==seat && Flag(meta,"IsAlive") &&
             meta.GetProperty("IsReady").ValueKind is (JsonValueKind.False or JsonValueKind.Null) &&
             Number(meta,"Turn")==turn && Number(meta,"SandboxFrame")==frame &&
             Number(meta,"NumberOfMajorEmpires")==size && Text(meta,"GameId")==game && Text(meta,"LoadId")==load &&
             Text(meta,"BridgeVersion")==ArenaRelease.Current &&
             Number(meta,"WorldWidth")==Number(manifest,"WorldWidth") &&
             Number(meta,"WorldHeight")==Number(manifest,"WorldHeight") &&
             RecordedGroups.HiddenSeed(meta) && Flag(view.GetProperty("Map"),"HexTilesIncluded") &&
             view.GetProperty("UnavailableSections").GetArrayLength()==0 &&
             view.GetProperty("Economy").GetProperty("Resources").EnumerateArray().All(x=>!Flag(x,"HaveGodAccess")),
             "Wrong seat, dead player, unmatched world, missing section or spectator information.");
        ulong empire=meta.GetProperty("EmpireGuid").GetUInt64();
        Need(empire!=0 && (empireGuids.TryAdd(seat,empire) || empireGuids[seat]==empire) &&
             !empireGuids.Any(k=>k.Key!=seat && k.Value==empire),
             "Different or shared empire identity.");
        var end=meta.GetProperty("EndGame");
        Need(!Flag(end,"FinalRankingsAvailable") && end.GetProperty("RankedEmpires").GetArrayLength()==0 &&
             end.GetProperty("FinalRankedEmpireIndexes").GetArrayLength()==0 &&
             end.GetProperty("EndGameStatus").GetString()!="EndGame" &&
             meta.GetProperty("GlobalEndGameStatus").GetString()!="EndGame" &&
             meta.GetProperty("SandboxStateName").GetString()!="SandboxState_GameOver",
             "A non-playable final observation was supplied as a player opening.");
        var pad=view.GetProperty("MemoryScratchpad");
        Need(Number(pad,"EmpireIndex")==seat && Number(pad,"UpdatedTurn")<=turn &&
             Number(view.GetProperty("Diplomacy"),"GrievanceViewerEmpireIndex")==seat,
             "Wrong owner of player-only records.");
        foreach(var part in new[]{"LateWarTelemetry","LateSocietyEconomy"})
        {
            var row=view.GetProperty(part);
            if(row.ValueKind!=JsonValueKind.Null)
                Need(Number(row,"ViewerEmpireIndex")==seat,"Foreign late telemetry owner.");
        }
        long lastMessage=0;
        foreach(var item in view.GetProperty("IncomingTelegrams").EnumerateArray())
        {
            int sender=Number(item,"SenderEmpireIndex"), to=Number(item,"RecipientEmpireIndex");
            long id=item.GetProperty("TelegramId").GetInt64();
            Need(Number(item,"MailboxEmpireIndex")==seat && Text(item,"MailboxLoadId")==load && id>lastMessage &&
                 Number(item,"Turn")>=0 && Number(item,"Turn")<=turn && sender>=0 && sender<size &&
                 (Flag(item,"IsPublicBroadcast") ? to==-1 : to>=0 && to<size && sender!=to && (sender==seat || to==seat)),
                 "Unscoped message in a player opening.");
            lastMessage=id;
        }
    }
}
