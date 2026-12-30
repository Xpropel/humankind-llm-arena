using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// The digest detects scope or row changes. It is not a signature or delivery receipt.
internal static class FinalBatchScope
{
    private const string Conflict = "conflicting-frames";
    private static bool Owner(EmpireStrategicNotebookDto book,string? directory,TurnMetaAndVictoryState m) =>
        !string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(book.GameId) &&
        !string.IsNullOrWhiteSpace(book.LoadId) && book.GameId==m.GameId && book.LoadId==m.LoadId &&
        book.EmpireIndex>=0 && book.EmpireIndex==m.EmpireIndex && book.LastUpdatedTurn>0 && m.SandboxFrame>=0;

    private static bool Valid(FinalToolObservation? row,EmpireStrategicNotebookDto book,int frame) =>
        row!=null && row.Turn==book.LastUpdatedTurn && row.Seat==book.EmpireIndex && row.Verified>0 &&
        row.Frame>=0 && row.Frame<=frame && row.Tool is {Length:>0 and <=64} &&
        (row.Exploration==null || row.Exploration.Matches(row)) &&
        row.Tool.All(c=>c=='_' || c is >= 'a' and <= 'z' || char.IsAsciiDigit(c)) &&
        row.Tool is not ("end_turn" or "save_notes" or "send_message" or "send_feedback" or "read_manual" or "map_ping");

    private static string Digest(EmpireStrategicNotebookDto book,string directory)
    {
        string run=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var envelope=new{Schema=1,Run=run,book.GameId,book.LoadId,book.EmpireIndex,book.LastUpdatedTurn,book.FinalBatch};
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(envelope)));
    }

    private static void Drop(EmpireStrategicNotebookDto book,bool conflict=false)
    {
        book.FinalBatch=null;
        book.FinalBatchBinding=conflict?Conflict:null;
    }

    // Validate the persisted owner before the legacy notebook loader fills blank identifiers.
    // Only the in-memory projection is filtered. Notes are never touched by this helper.
    internal static void Check(EmpireStrategicNotebookDto book,string directory,TurnMetaAndVictoryState m,bool forDisplay)
    {
        if(book.FinalBatch is not {Count:>0} rows)return;
        if(!Owner(book,directory,m) || (long)book.LastUpdatedTurn+(forDisplay?1:0)!=m.Turn ||
            !rows.All(x=>Valid(x,book,m.SandboxFrame)) || !rows.Select(x=>x.Frame).SequenceEqual(rows.Select(x=>x.Frame).Distinct().Order()) ||
            book.FinalBatchBinding!=Digest(book,directory))Drop(book);
    }

    internal static void Record(EmpireStrategicNotebookDto book,string? directory,TurnMetaAndVictoryState m,int turn,
        bool ended,IReadOnlyList<FinalToolObservation>? incoming)
    {
        if(book.LastUpdatedTurn!=turn)Drop(book);
        book.LastUpdatedTurn=turn;
        // With no run directory the caller is building one in-memory preview.
        // It has no previous file or durable identity. Render only this call's
        // verified rows, never mint a binding usable by the notebook loader.
        if(string.IsNullOrWhiteSpace(directory)){
            Drop(book);
            if(ended && incoming is {Count:>0} && turn>0 && turn==m.Turn &&
                book.EmpireIndex==m.EmpireIndex && m.EmpireIndex>=0 && m.SandboxFrame>=0 &&
                !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
                book.GameId==m.GameId && book.LoadId==m.LoadId){
                var selected=incoming.Where(r=>Valid(r,book,m.SandboxFrame)).ToList();
                if(selected.Count>0)book.FinalBatch=selected;
            }
            return;
        }
        // A direct caller may reuse a preview or an object from another run.
        // Recheck the prior binding before a persistent call can adopt its rows.
        Check(book,directory,m,forDisplay:false);
        if(!ended || incoming is not {Count:>0} || turn!=m.Turn || !Owner(book,directory,m) ||
            book.FinalBatchBinding==Conflict || !incoming.All(r=>Valid(r,book,m.SandboxFrame)))return;
        var merged=book.FinalBatch?.ToList()??[];
        foreach(var row in incoming){
            // In this seat, verified mutations are serial, with strictly increasing post frames.
            // Exact retries are idempotent even after JSON round trips and array reallocation.
            if(merged.Count>0 && row.Frame<=merged[^1].Frame){
                var old=merged.FirstOrDefault(x=>x.Frame==row.Frame);
                if(old!=null && JsonSerializer.Serialize(old)==JsonSerializer.Serialize(row))continue;
                Drop(book,conflict:true);
                return;
            }
            merged.Add(row);
        }
        book.FinalBatch=merged;
        book.FinalBatchBinding=Digest(book,directory!);
    }
}
