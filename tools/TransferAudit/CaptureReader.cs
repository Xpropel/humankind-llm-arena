using System.Text;
using static Source;

internal sealed partial class Trial
{
    // Read only bytes present on opening. A concurrently published replacement
    // keeps its own handle, and an append is never denied by this reader.
    static byte[] ReadPublishedBytes(string file)
    {
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        int count=checked((int)stream.Length);
        byte[] data=GC.AllocateUninitializedArray<byte>(count);
        stream.ReadExactly(data);
        return data;
    }

    static int CompleteLength(byte[] data)=>Array.LastIndexOf(data,(byte)'\n')+1;

    // A full line may still be pending if its stream failed on close.
    static void JournalStable(string root) =>
        Require(!Directory.EnumerateFileSystemEntries(root,"action_view_index.pending").Any(),
            "Action view write active or incomplete. Check the recorder before auditing.");

    static void JournalReadControls(string output, Action<bool,string> check)
    {
        var directory = Path.Combine(output, ".read-" + Guid.NewGuid().ToString("N"));
        Require(!Path.Exists(directory), "Journal control directory exists.");
        Directory.CreateDirectory(directory);
        var pending = Path.Combine(directory, "action_view_index.pending");
        bool Blocked()
        {
            try { JournalStable(directory); return false; }
            catch (InvalidDataException) { return true; }
        }
        try
        {
            check(!Blocked(), "journal.clean");
            File.WriteAllBytes(pending, [42]);
            check(Blocked() && File.ReadAllBytes(pending) is [42], "journal.pending-file");
            File.Delete(pending);
            Directory.CreateDirectory(pending);
            check(Blocked() && Directory.Exists(pending), "journal.pending-directory");
        }
        finally
        {
            if (File.Exists(pending)) File.Delete(pending);
            if (Directory.Exists(pending)) Directory.Delete(pending);
            Directory.Delete(directory);
        }
    }

    static void CaptureReadControls(Action<bool,string> check)
    {
        VerifiedPageControls(check);
        PanelProjectionBoundsControls(check);
        ReferenceStreamControls(check);
        string[] lines=["{\"key\":\"\u79d1\u6280\"}\r\n","{\"n\":9}\n","{\"key\":\"\u7cae\u98df\"}\r\n"];
        var bytes=Encoding.UTF8.GetBytes(string.Concat(lines));
        var sizes=lines.Select(Encoding.UTF8.GetByteCount).ToArray();
        int[] ends=[0,sizes[0],sizes[0]+sizes[1],bytes.Length];
        for(int n=0;n<=bytes.Length;n++){
            int length=CompleteLength(bytes[..n]);
            check(length==ends.Last(e=>e<=n),"186.complete-"+n);
        }
        check(CompleteLength(Encoding.UTF8.GetBytes("{}"))==0,"186.no-lf");
        check(CompleteLength([13,10,13])==2,"186.cr-tail");
        check(CompleteLength([10,10,10])==3,"186.lf");
    }
}
