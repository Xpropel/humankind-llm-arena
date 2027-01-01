using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// This is a receipt for a deliberately completed turn. It never imports a
// save file and cannot convert a mid-turn provider error into a new budget.
internal sealed record TrialBoundaryPause(string RunId,string PreparationId,string GameId,string LoadId,
    int NextTurn,int NextFrame,PlayerMemory[] Memories,Dictionary<string,string> Journals)
{
    // Absent on older pauses. The original linked manifest covers this new field.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ClosingReceiptsSha256 { get; init; }

    internal string ClosingReceipts(string directory)=>HumankindArena.CliHost.EmpireStrategicMemoryStore.FinalBatchCheckpoint(
        directory,GameId,LoadId,NextTurn,NextFrame,Memories.Select(m=>m.Seat));

    private void CheckClosingReceipts(string directory)
    {
        if(ClosingReceiptsSha256!=null && ClosingReceiptsSha256!=ClosingReceipts(directory))
            throw new InvalidDataException("The final batch changed after the turn was paused.");
    }

    internal static string FileName(string directory,int turn) =>
        Path.Combine(directory,"operator_pauses",$"before_{turn:D4}.json");

    internal static string Digest(string path)
    {
        using var f=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    internal static Dictionary<string,string> Receipts(string directory,int turn)
    {
        string[] names=["scenario_reference.json","turn_metrics.jsonl","llm_calls.jsonl","tool_calls.jsonl",
            "action_audit.jsonl",$"operator_control/turn_{turn-1:D4}.json"];
        return names.ToDictionary(n=>n,n=>Digest(Path.Combine(directory,n)));
    }

    internal static TrialBoundaryPause Read(string path,MatchManifestRecord saved,string id,int start,
        GameOverviewDto game,int[] roster)
    {
        MatchTelemetryRecorder.RequireNoPendingActionView(path);
        int turn=game.ReadTurn();
        string name=FileName(path,turn);
        if (saved.Status!="Paused" || saved.ConfirmedGameEnd || saved.GameResult!=null ||
            start>=turn || saved.TotalTurnsCompleted!=turn-start || saved.LastRecordedTurn!=turn-1 ||
            saved.BoundaryPauseSha256==null || !File.Exists(name) || Digest(name)!=saved.BoundaryPauseSha256 ||
            File.Exists(name+".claimed") || Directory.Exists(Path.Combine(path,"turns",$"turn_{turn:D4}")) ||
            File.Exists(Path.Combine(path,"operator_control",$"turn_{turn:D4}.json")))
            throw new InvalidDataException("Only a completed, unused boundary can be continued.");
        var data=JsonSerializer.Deserialize<TrialBoundaryPause>(File.ReadAllBytes(name));
        if (data==null || data.GameId!=game.GameId || data.LoadId!=game.LoadId || data.PreparationId!=id ||
            data.RunId!=saved.RunId || data.NextTurn!=turn || data.NextFrame>game.ReadFrame() ||
            !data.Memories.Select(m=>m.Seat).Order().SequenceEqual(roster) ||
            data.Memories.Any(m=>m.Proposals.Any(p=>p.SenderEmpireIndex!=m.Seat || p.TurnSent>=turn)) ||
            !Receipts(path,turn).OrderBy(p=>p.Key).SequenceEqual(data.Journals.OrderBy(p=>p.Key)))
            throw new InvalidDataException("The pause belongs to a different game, turn, player roster or history.");
        var rows=File.ReadLines(Path.Combine(path,"turn_metrics.jsonl"))
            .Select(line=>JsonSerializer.Deserialize<TurnMetricLine>(line)!).ToArray();
        if (rows.Length!=turn-start || rows.Where((r,k)=>r.Played!=true || r.Turn!=start+k ||
            r.Following?.Turn!=r.Turn+1 || r.RoundCapAutoFinalizedSessions!=0).Any() ||
            rows[^1].Following!.Frame!=data.NextFrame)
            throw new InvalidDataException("The completed turn history is not continuous.");
        data.CheckClosingReceipts(path);
        return data;
    }

    internal void Claim(string path, CancellationToken cancellationToken = default)
    {
        CheckClosingReceipts(path);
        cancellationToken.ThrowIfCancellationRequested();
        MatchTelemetryRecorder.RequireNoPendingActionView(path);
        using var claim=new FileStream(FileName(path,NextTurn)+".claimed",FileMode.CreateNew,FileAccess.Write,FileShare.None);
        JsonSerializer.Serialize(claim,new { RunId,PreparationId,GameId,LoadId,NextTurn,NextFrame });
        claim.Flush(true);
    }
}

internal sealed record PlayerMemory(int Seat,List<string> Rejections,IncomingDemandProjector.OutgoingProposalRecord[] Proposals);

public sealed partial class MatchTelemetryRecorder
{
    internal void PauseAtBoundary(ArenaMatchRunner.Handoff prep,GameOverviewDto next,int completed,
        IReadOnlyDictionary<int,List<string>> previous,IReadOnlyDictionary<int,IncomingDemandProjector> history,
        SurvivorPauseProof.Readings? survivor=null)
    {
        lock (_fileLock)
        {
            RequireCurrentActionViewIndex();
            int turn=next.ReadTurn();
            if (!next.IsInGame || _manifest.GameId!=next.GameId || _manifest.LastLoadId!=next.LoadId ||
                completed+1!=turn || _manifest.LastRecordedTurn!=completed ||
                _manifest.TotalTurnsCompleted!=turn-prep.Turn || next.Session?.PreparationId!=prep.Id)
                throw new InvalidDataException("No verified next turn to pause.");
            var memories=history.OrderBy(p=>p.Key).Select(p=>new PlayerMemory(p.Key,
                previous.TryGetValue(p.Key,out var denied)?denied.ToList():new(),
                p.Value.CaptureOwn(p.Key,next.GameId,next.LoadId))).ToArray();
            var data=new TrialBoundaryPause(RunId,prep.Id,next.GameId,next.LoadId,turn,next.ReadFrame(),
                memories,TrialBoundaryPause.Receipts(RunDirectory,turn));
            data=data with{ClosingReceiptsSha256=data.ClosingReceipts(RunDirectory)};
            _manifest.BoundaryRecoverySha256=RecoveryDigest();
            string file=TrialBoundaryPause.FileName(RunDirectory,turn);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(output,data);
                output.Flush(true);
            }
            _manifest.BoundaryPauseSha256=TrialBoundaryPause.Digest(file);
            _manifest.SoleSurvivorPause=survivor==null?null:SurvivorPauseProof.Seal(survivor,_manifest.BoundaryPauseSha256);
        }
    }
}
