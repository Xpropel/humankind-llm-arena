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

    static void CaptureReadControls(Action<bool,string> check)
    {
        VerifiedPageControls(check);
        string[] lines=["{\"key\":\"科技\"}\r\n","{\"n\":9}\n","{\"key\":\"粮食\"}\r\n"];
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
