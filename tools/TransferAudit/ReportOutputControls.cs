using System.Text.Json;

internal static partial class ReportOutput
{
    internal static void Controls(string output,Action<bool,string> check)
    {
        // Use only synthetic files in a private child of the designated exercise output.
        string dir=Path.Combine(output,$".report-{Guid.NewGuid():N}");
        Source.Require(!Path.Exists(dir),"Report control directory already exists.");
        Directory.CreateDirectory(dir);
        string target=Path.Combine(dir,"checks.json"),blocked=Path.Combine(dir,"blocked.json");
        Guid token=Guid.NewGuid(),taken=Guid.NewGuid();
        string pending=Pending(target,token),foreign=Pending(target,taken),legacy=target+".pending";
        byte[] sentinel=[8,6,4,2];
        static Exception? Failure(Action attempt)
        {
            try { attempt(); }
            catch(InvalidDataException error) { return error.InnerException; }
            return null;
        }
        static bool SameBytes(string path,byte[] bytes)=>File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        bool Original(object value)=>SameBytes(target,
            JsonSerializer.SerializeToUtf8Bytes(value,new JsonSerializerOptions{WriteIndented=true}));
        try
        {
            File.WriteAllBytes(legacy,sentinel);
            File.WriteAllBytes(foreign,sentinel);
            var empty=Array.Empty<Check>();
            Write(target,empty);
            check(Original(empty),"report.empty-bytes");
            var rows=Enumerable.Range(0,512).Select(i=>new Check("Synthetic",1,0,1,i,
                "Text <>&\n\r\t\"\\\u0000","Match","\u00E9","\U0001F30D")).ToList();
            var report=new{Rows=rows,Amount=19.250m,At=DateTime.UnixEpoch,Missing=(string?)null,
                Nested=Source.Parse("{\"values\":[false,0.00,null]}")};
            Write(target,report);
            check(Original(report)&&SameBytes(legacy,sentinel),"report.indented-overwrite");

            bool streamed=false;
            IEnumerable<Check> Read(Stream sink)
            {
                foreach(var row in rows)yield return row;
                streamed=sink.Position>0;
            }
            Publish(target,token,s=>WriteJson(s,Read(s)));
            check(streamed&&Original(rows)&&!File.Exists(pending),"report.incremental-bytes");

            bool invoked=false;
            var collision=Failure(()=>Publish(target,taken,_=>invoked=true));
            check(collision is IOException && !invoked && SameBytes(foreign,sentinel) && Original(rows),
                "report.foreign-pending");
            var bad=Failure(()=>Write(target,new{Data=rows,Invalid=double.NaN}));
            check(bad is ArgumentException && Original(rows) && Directory.GetFiles(dir,"*.pending").Length==2,
                "report.serialization-failure");

            bool previousVisible=false;
            var fault=new IOException("Synthetic write fault");
            var interrupted=Failure(()=>Publish(target,token,s=>{
                s.WriteByte(1);
                s.Flush();
                previousVisible=Original(rows);
                Write(target,report);
                throw fault;
            }));
            check(ReferenceEquals(fault,interrupted) && previousVisible && Original(report) && !File.Exists(pending),
                "report.failed-writer-keeps-peer-commit");

            Directory.CreateDirectory(blocked);
            var failedMove=Failure(()=>Publish(blocked,token,s=>WriteJson(s,rows)));
            check((failedMove is IOException or UnauthorizedAccessException) && Directory.Exists(blocked) &&
                !File.Exists(pending) && Original(report) && SameBytes(foreign,sentinel) && SameBytes(legacy,sentinel),
                "report.commit-failure");
        }
        finally
        {
            File.Delete(target);
            File.Delete(foreign);
            File.Delete(legacy);
            if(Directory.Exists(blocked))Directory.Delete(blocked);
            Directory.Delete(dir);
        }
    }
}
