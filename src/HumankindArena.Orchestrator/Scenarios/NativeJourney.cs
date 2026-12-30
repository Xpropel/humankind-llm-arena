using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Operator-only observation of an offline native run. Copy new automatic saves before
/// rotation, and archive complete player groups. An in-flight sample never qualifies as
/// a handoff. Reopening a saved turn must still pass the normal barrier checks.
/// </summary>
internal sealed partial class NativeJourney
{
    private readonly string root,active,preparation;
    private readonly int start,goal;
    private readonly string startHash;
    private readonly int[] indices;
    private readonly HashSet<string> seen;
    private readonly SortedDictionary<int,Checkpoint> checkpoints=new();
    private readonly SortedDictionary<int,int> frames=new();
    private string? game,load;
    private TrialBuild? recordingBuild;
    private int last=-1;
    private int lastFrame=-1,phaseCount;
    private long nextSample;
    private string? combat;
    // Keep a full opening for each turn and periodically sample resolving battles.
    // Short-lived phases may finish between polls. Never issue combat commands here.
    internal bool NeedsCapture => last<0 || !frames.ContainsKey(last) || Environment.TickCount64>=nextSample;

    internal static string? BattleSignature(Dictionary<int,EmpireCompleteHumanView> players)
    {
        var events=players.OrderBy(p=>p.Key).SelectMany(p=>p.Value.Military.ActiveBattles
            .Where(b=>b.ViewerTurn?.EmpireIndex==p.Key).OrderBy(b=>b.BattleGuid)
            .Select(b=>new {Seat=p.Key,b.BattleGuid,b.BattleState,b.CurrentRound,b.EmpirePlayingIndex,
                Input=OpeningDecisions.BattleInputs(b.ViewerTurn),
                Units=b.Report?.Units?.OrderBy(x=>x.EmpireIndex).ThenBy(x=>x.BattleUnitGuid).ThenBy(x=>x.TileIndex)
                    .Select(x=>new{x.EmpireIndex,x.BattleUnitGuid,x.TileIndex,x.HealthRatio,x.BattleUnitState,
                        Input=x.EmpireIndex==p.Key ? OpeningDecisions.UnitInput(x.ViewerTurn) : null})})).ToList();
        return events.Count==0 ? null : Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(events)));
    }
    private sealed record Checkpoint(string Title,string Sha256);

    internal static void Check(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path) || File.Exists(path))
            throw new IOException("Use a new operator folder for each native recording.");
    }

    internal static string ActiveSaves()=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Mercury Terrain","Save Files");

    internal NativeJourney(string root,string active,ScenarioPlan plan,string id)
    {
        Check(root);
        if (!ExperimentFiles.ValidId(id) || !Directory.Exists(active))throw new InvalidDataException("Missing local save directory.");
        this.root=Path.GetFullPath(root);
        this.active=Path.GetFullPath(active);
        preparation=id;
        start=Math.Max(0,plan.SourceTurn);
        goal=plan.TargetTurn;
        indices=Enumerable.Range(0,plan.SeatCount).ToArray();
        seen=new HashSet<string>(Candidates(),StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(Path.Combine(this.root,"saves"));
        var markerData=JsonSerializer.SerializeToUtf8Bytes(new {Schema=1,PreparationId=id,plan.SeatCount,
            SourceTurn=start,plan.TargetTurn,Mode="NativeObservation",Started=DateTimeOffset.UtcNow,
            NewLobby=plan.NewGame!=null,NoOperatorInputs=CanObserveFinish(plan),
            SourceFileSha256=plan.SourceSha256,PublicEndRule=plan.NewGame?.EndGameConditions,
            RequestedSpeed=plan.NewGame?.GameSpeed,RequestedWorldSize=plan.NewGame?.WorldSize});
        startHash=Convert.ToHexString(SHA256.HashData(markerData));
        using var marker=new FileStream(Path.Combine(this.root,"recording.json"),FileMode.CreateNew);
        marker.Write(markerData);
    }

    private IEnumerable<string> Candidates()=>Directory.EnumerateFiles(active,"auto-save *.ctr",SearchOption.TopDirectoryOnly)
        .Where(p=>Regex.IsMatch(Path.GetFileName(p),@"^auto-save [0-9]+\.ctr$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
    internal void CollectSaves(int now)
    {
        foreach (var file in Candidates().Where(p=>!seen.Contains(p)).Order(StringComparer.OrdinalIgnoreCase))
        {
            string hash,title;int turn;
            try
            {
                if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
                // No shared write. During an autosave the file can be locked or not yet a complete archive.
                using var input=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
                (title,turn)=ScenarioSave.ReadStamp(input);
                if (turn>now)continue;
                if (turn<=start || turn>goal || Path.GetFileName(file)!=title+".ctr" || checkpoints.ContainsKey(turn))
                {seen.Add(file);continue;}
                input.Position=0;
                hash=Convert.ToHexString(SHA256.HashData(input));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException)
            {
                Console.Error.WriteLine($"[NativeJourney] Skipping unreadable save '{file}': {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            ScenarioSave.CopyChecked(file,Path.Combine(root,"saves"),title,turn,hash);
            checkpoints.Add(turn,new Checkpoint(title,hash));
            seen.Add(file);
        }
    }

    internal async Task ObserveAsync(BridgeApiClient bridge,GameOverviewDto g,CancellationToken ct)
    {
        if (g.Session?.PreparationId!=preparation || !g.IsInGame || g.Spectator?.AllAiAutoPlay!=true ||
            !PlayerViewBoundary.SupportsLiveOrders(g.PluginVersion) || g.Turn<start || g.Turn>goal ||
            g.NumberOfMajorEmpires!=indices.Length || g.Turn<last || string.IsNullOrWhiteSpace(g.LoadId) ||
            string.IsNullOrWhiteSpace(g.GameId) || (game!=null && (game!=g.GameId || load!=g.LoadId)))
            throw new InvalidDataException("The native recording is no longer bound to this game and load.");
        if (last!=g.Turn) {lastFrame=-1;combat=null;}
        game=g.GameId;load=g.LoadId;last=g.ReadTurn();
        bridge.BindLiveMatch(g);
        CollectSaves(last);
        bool extra=frames.ContainsKey(last);
        if (lastFrame==g.SandboxFrame || (!extra && g.CurrentSandboxState!="SandboxState_TurnMain"))return;
        bool fighting=g.MajorEmpires.Any(e=>e.IsInBattle==true);
        if (extra && Environment.TickCount64<nextSample && (combat!=null)==fighting)return;
        lastFrame=g.ReadFrame();
        var group=await Task.WhenAll(indices.Select(i=>bridge.GetEmpireHumanViewAsync(i,true,false,ct)));
        if (!PlayerFrameBatch.SameCapture(g,indices,group) || group.Any(v=>v!.Meta.IsAlive && v.UnavailableSections.Count!=0))return;
        var players=group.ToDictionary(v=>v!.Meta.EmpireIndex,v=>v!);
        var signature=BattleSignature(players);
        nextSample=Environment.TickCount64+(signature==null?2400:850);
        if (extra && signature==combat)return;
        combat=signature;
        recordingBuild??=TrialBuild.Require(g.Modules);
        if (!TrialBuild.SameGame(recordingBuild.Game,g.Modules))throw new InvalidDataException("Journey modules changed.");
        var note=JsonSerializer.SerializeToUtf8Bytes(new {Schema=1,Mode="NativeObservation",PreparationId=preparation,g.Modules,Build=recordingBuild,
            g.Turn,g.SandboxFrame,g.LoadId,g.GameId,g.PluginVersion,g.NumberOfMajorEmpires,g.CurrentSandboxState,
            FingerprintVersion=OpeningDecisions.Version,ObservedDigest=ScenarioPlan.Fingerprint(players),
            ArchiveSeatSha256=OpeningArchive.SeatHashes(players),BattleDigest=signature,AdditionalFrame=extra,Time=DateTimeOffset.UtcNow});
        OpeningArchive.PublishFiles(root,g.ReadTurn(),players,"observation.json",note,extra?g.ReadFrame():null);
        if (extra)phaseCount++;
        else frames.Add(g.ReadTurn(),g.ReadFrame());
    }

    internal void Finish(bool held,NativeMatchOutcome? terminal=null)
    {
        if (held || terminal!=null) CollectSaves(last);
        using var manifest=new FileStream(Path.Combine(root,"journey.json"),FileMode.CreateNew);
        JsonSerializer.Serialize(manifest,new {Schema=1,PreparationId=preparation,GameId=game,LoadId=load,
            RequestedTurn=goal,LastTurn=last,ReachedBarrier=held,GameResult=terminal,SourceTurn=start,StartSha256=startHash,Frames=frames,AdditionalFrames=phaseCount,Checkpoints=checkpoints,
            Finished=DateTimeOffset.UtcNow});
        Console.WriteLine($"Native recording {frames.Count} turns, {phaseCount} additional battle samples, {checkpoints.Count} new auto-saves. Last observed T{last}. Reopen and verify before using as starting conditions.");
    }
}
