using System.Text;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class PartialLedgerWrite(bool closeOnly) : MemoryStream
    {
        public int Attempts {get;private set;}
        public override void Write(byte[] buffer,int offset,int count){
            Attempts++;
            base.Write(buffer,offset,closeOnly?count:count/2);
            if(!closeOnly)throw new IOException("partial",unchecked((int)0x80070020));
        }
        protected override void Dispose(bool disposing){
            base.Dispose(disposing);
            if(disposing && closeOnly)throw new IOException("close",unchecked((int)0x80070020));
        }
    }

    private static void RunLedgerWriterTests(Action<string,Action> run)
    {
        RunDecisionPoint286Tests(run);
        RunNotebookDecision288Tests(run);
        const int blocked=unchecked((int)0x80070020);
        var utf=new UTF8Encoding(false,true);
        string line="{\"n\":1,\"city\":\"城\"}"+Environment.NewLine;
        byte[] data=utf.GetBytes(line);
        foreach(int failures in Enumerable.Range(0,10))run("Ledger contention before writing "+failures,()=>{
            var delays=new List<int>();
            using var output=new MemoryStream();int opens=0;
            Stream Open(){opens++;if(opens<=failures)throw new IOException("open",blocked);return output;}
            bool exhausted=false;
            try{LedgerWriter.AppendOnce(data,true,Open,delays.Add);}
            catch(IOException e) when(e.HResult==blocked){exhausted=true;}
            Assert(exhausted==(failures==9) && opens==Math.Min(failures+1,9) &&
                delays.SequenceEqual(Enumerable.Range(0,Math.Min(8,failures)).Select(i=>10<<i)),"bounded acquisition");
            Assert(exhausted?output.ToArray().Length==0:output.ToArray().SequenceEqual(data),"one row only");
        });
        foreach(var item in new (bool Windows,Exception Error)[]{
            (false,new IOException("unix",blocked)),(true,new UnauthorizedAccessException()),
            (true,new IOException("lock",unchecked((int)0x80070021))),(true,new FileNotFoundException()),
            (true,new IOException("disk",unchecked((int)0x80070070))),(true,new IOException())})
        run("Ledger preserves unrelated errors "+item.Error.Message,()=>{
            int attempts=0,waits=0;Exception? error=null;
            try{LedgerWriter.AppendOnce(data,item.Windows,()=>{attempts++;throw item.Error;},_=>waits++);}
            catch(Exception e){error=e;}
            Assert(error==item.Error && attempts==1 && waits==0,"non-sharing failure");
        });
        foreach(bool atClose in new[]{false,true})run("Never retry after ledger stream opens "+atClose,()=>{
            var sink=new PartialLedgerWrite(atClose);int acquired=0,waits=0;
            bool threw=false;
            try{LedgerWriter.AppendOnce(data,true,()=>{acquired++;return sink;},_=>waits++);}
            catch(IOException e) when(e.HResult==blocked){threw=true;}
            Assert(threw && acquired==1 && waits==0 && sink.Attempts==1 &&
                sink.ToArray().Length==(atClose?data.Length:data.Length/2),"no repeated bytes");
        });
        run("Ledger exercises the actual Windows reader conflict and shared reading",()=>{
            var folder=Directory.CreateTempSubdirectory("arena-logcheck-");
            string file=Path.Combine(folder.FullName,"probe.jsonl");
            try{
                LedgerWriter.AppendAllText(file,line,utf);
                LedgerWriter.AppendAllText(file,line,utf);
                if(OperatingSystem.IsWindows()){
                    using var cursor=File.ReadLines(file).GetEnumerator();
                    Assert(cursor.MoveNext(),"open active reader");
                    int delays=0;
                    LedgerWriter.AppendOnce(data,true,()=>new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.Read),
                        ms=>{delays++;cursor.Dispose();});
                    Assert(delays==1,"exclusive reader did not block first open");
                }else LedgerWriter.AppendAllText(file,line,utf);
                using(var reader=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    LedgerWriter.AppendAllText(file,line,utf);
                }
                Assert(File.ReadAllBytes(file).SequenceEqual(Enumerable.Range(0,4).SelectMany(_=>data)),"no lost or duplicated bytes");
                bool refused=false;
                try{LedgerWriter.AppendAllText(file,line,new UTF8Encoding(true));}
                catch(ArgumentException){refused=true;}
                Assert(refused && File.ReadAllLines(file).Length==4,"no BOM");
            }finally{File.Delete(file);folder.Delete(false);}
        });
    }
}
