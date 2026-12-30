using System.Text;

namespace HumankindArena.Orchestrator;

internal static class LedgerWriter
{
    private const int SharingViolation=unchecked((int)0x80070020);

    // Opening an append stream can race an ordinary Windows reader. A write,
    // flush or close may already have committed bytes and must never be replayed.
    internal static void AppendAllText(string path,string line,Encoding encoding,Action? beforeWrite=null)
    {
        if(encoding.CodePage!=Encoding.UTF8.CodePage || !encoding.Preamble.IsEmpty)
            throw new ArgumentException("Arena ledgers require UTF-8 without a preamble.",nameof(encoding));
        byte[] bytes=encoding.GetBytes(line);
        AppendOnce(bytes,OperatingSystem.IsWindows(),
            ()=>new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read),Thread.Sleep,beforeWrite);
    }

    internal static void AppendOnce(byte[] bytes,bool windows,Func<Stream> acquire,Action<int> delay,Action? beforeWrite=null)
    {
        Stream stream;
        for(int attempt=0;;attempt++){
            try { stream=acquire();break; }
            catch(IOException ex) when(windows && ex.HResult==SharingViolation && attempt<8){
                if(attempt==0)Console.Error.WriteLine("[LedgerWriter] Waiting for a reader before the first write.");
                delay(10<<attempt);
            }
        }
        using(stream){
            beforeWrite?.Invoke();
            stream.Write(bytes,0,bytes.Length);
        }
    }
}
