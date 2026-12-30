using HumankindArena.Audit;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed partial class PlayerCampaign
{
    private readonly Dictionary<int,(int Frame,string Hash)> between=new();

    // A clean pause occurs before the next strategic session. It has no reply
    // waves. The original receipt contains the exact byte hashes at that time.
    // Recompute them up to that turn, preserving CRLF or LF and row order.
    private string DigestBefore(string relative,int turn)
    {
        using var stream=File.OpenRead(PathFor(relative));
        if (!relative.EndsWith(".jsonl",StringComparison.Ordinal))
            return Convert.ToHexString(SHA256.HashData(stream));
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var line=new MemoryStream();
        var buffer=new byte[65536];
        int read;
        bool done=false, prior=false;
        while ((read=stream.Read(buffer,0,buffer.Length))>0)
        {
            int position=0;
            while (position<read)
            {
                int end=Array.IndexOf(buffer,(byte)'\n',position,read-position);
                int next=end<0 ? read : end+1;
                line.Write(buffer,position,next-position);
                position=next;
                if (end<0)break;
                var data=line.GetBuffer().AsMemory(0,checked((int)line.Length));
                using var row=JsonDocument.Parse(data);
                int t=Number(row.RootElement,"Turn");
                Need(t>=start && t<=last+1 && !(done && t<turn),"Reordered pause journal.");
                if (t>=turn)done=true;
                else
                {
                    prior=true;
                    sha.AppendData(data.Span);
                }
                line.SetLength(0);
                line.Position=0;
            }
        }
        Need(prior && line.Length==0,"Incomplete pause journal.");
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private void BoundaryResume(JsonElement entry,int turn)
    {
        int frame=Number(entry,"NextFrame");
        string file=FormattableString.Invariant($"operator_pauses/before_{turn:D4}.json");
        var record=Read(file,out string hash);
        var claim=Read(file+".claimed");
        Need(ContinuationRules.CheckBoundary(record,claim,entry,hash,runId,game,load,preparation,players)==null,
            "Pause receipt, claim, digest, roster or session mismatch.");
        string[] required=ContinuationRules.JournalNames(turn);
        var journals=record.GetProperty("Journals");
        Need(journals.EnumerateObject().Count()==required.Length &&
            required.All(name=>Text(journals,name)==DigestBefore(name,turn)),
            "Required pre-pause journal or digest mismatch.");
        Need(between.TryAdd(turn,(frame,hash)),"Boundary receipt was consumed twice.");
    }
}
