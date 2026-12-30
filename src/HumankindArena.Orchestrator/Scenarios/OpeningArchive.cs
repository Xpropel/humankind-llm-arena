using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Explicit local archive for replay, calibration and UI coverage tests. No model
// profile, combined game state, prompts, private reasoning or process environment.
internal static class OpeningArchive
{
    // Bind archived, uncompressed per-seat payloads separately from the stable
    // cross-load fingerprint. A capture timestamp belongs only to the former.
    internal static string[] SeatHashes(IReadOnlyDictionary<int,EmpireCompleteHumanView> players) =>
        Enumerable.Range(0,players.Count).Select(i=>
        {
            using var sha=SHA256.Create();
            using var stream=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
            JsonSerializer.Serialize(stream,players[i],PlayerArchiveJson.Write);
            stream.FlushFinalBlock();
            return Convert.ToHexString(sha.Hash!);
        }).ToArray();

    internal static string Target(string root,int turn) =>
        Path.Combine(Path.GetFullPath(root),"turns",$"turn_{turn:D4}");

    internal static void Check(string root,int turn)
    {
        string dest=Target(root,turn);
        if (string.IsNullOrWhiteSpace(root) || Directory.Exists(dest) || File.Exists(dest))
            throw new IOException("Opening archive already exists. Use a new destination for each experiment branch.");
    }

    internal static void Publish(string root,GameOverviewDto game,Dictionary<int,EmpireCompleteHumanView> players,
        string preparation,string fingerprint,byte[] report)
    {
        Check(root,game.ReadTurn());
        if (!ExperimentFiles.ValidId(preparation) || !PlayerFrameBatch.SameCapture(game,players.Keys,players.Values) ||
            players.Count!=game.NumberOfMajorEmpires || ScenarioPlan.Fingerprint(players)!=fingerprint)
            throw new InvalidDataException("Incomplete opening archive.");
        using var doc=JsonDocument.Parse(report);
        var info=doc.RootElement;
        if (info.GetProperty("Fingerprint").GetString()!=fingerprint || !info.GetProperty("ConditionsMet").GetBoolean() ||
            info.GetProperty("PreparationId").GetString()!=preparation || info.GetProperty("LoadId").GetString()!=game.LoadId ||
            info.GetProperty("GameId").GetString()!=game.GameId || info.GetProperty("EndFrame").GetInt32()!=game.SandboxFrame)
            throw new InvalidDataException("Opening does not match its operator report.");
        foreach(var pair in players)
            PlayerViewBoundary.Check(pair.Value,pair.Key,game.GameId,game.Turn);
        PublishFiles(root,game.ReadTurn(),players,"operator.json",report);
        Console.WriteLine($"Opening archive {Target(root,game.ReadTurn())}");
    }

    internal static void PublishFiles(string root,int turn,Dictionary<int,EmpireCompleteHumanView> players,
        string noteName,byte[] note,int? battleFrame=null)
    {
        if (noteName is not ("operator.json" or "observation.json"))throw new ArgumentException("Unknown archive note.");
        if (battleFrame<0 || battleFrame!=null && noteName!="observation.json")
            throw new ArgumentException("Only observations can have an additional frame.");
        string target=battleFrame is int frame ?
            Path.Combine(Path.GetFullPath(root),"phases",$"T{turn:D4}-{frame:D6}") : Target(root,turn);
        string parent=Directory.GetParent(target)!.FullName;
        Directory.CreateDirectory(parent);
        // Consumers enumerate turns/* and phases/*. Keep unpublished files out of both
        // trees, even when a reader inspects the library while a frame is being serialized.
        string staging=Path.Combine(Path.GetFullPath(root),".incoming",Guid.NewGuid().ToString("N")+".building");
        Directory.CreateDirectory(staging);
        try
        {
            foreach(var pair in players)
            {
                string dir=Path.Combine(staging,$"empire_{pair.Key}");
                Directory.CreateDirectory(dir);
                using var stream=new FileStream(Path.Combine(dir,"human_view.json.gz"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                using var gz=new GZipStream(stream,CompressionLevel.Fastest);
                JsonSerializer.Serialize(gz,pair.Value,PlayerArchiveJson.Write);
            }
            File.WriteAllBytes(Path.Combine(staging,noteName),note);
            // A Windows search indexer or backup can briefly hold a completed member open.
            // Retry only the atomic publish of the already closed files, never the game action.
            for (int attempt=0; ; attempt++)
            {
                try { Directory.Move(staging,target); break; }
                catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33 &&
                    attempt<6 && !Directory.Exists(target) && !File.Exists(target))
                {
                    Thread.Sleep(40 << attempt);
                }
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging,recursive:true); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("A partial archive remains under .incoming. No turn was published.");
                }
            }
        }
    }
}
