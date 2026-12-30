using System.Text;

namespace HumankindArena.Orchestrator;

// Readers retain a handle to a single complete publication and let the
// producer rename its next draft over the same directory entry on Windows.
internal static class ManifestFile
{
    internal static FileStream Open(string path) =>
        new(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
    internal static string ReadText(string path)
    {
        using var file=Open(path);
        using var reader=new StreamReader(file,Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        return reader.ReadToEnd();
    }

    internal static bool Named(string path) =>
        string.Equals(Path.GetFileName(path),"match_manifest.json",StringComparison.OrdinalIgnoreCase);

    private static bool Regular(string path)
    {
        try
        {
            const FileAttributes invalid=FileAttributes.Directory|FileAttributes.ReadOnly|FileAttributes.ReparsePoint;
            return (File.GetAttributes(path)&invalid)==0;
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[ManifestFile] Attribute check failed for '{path}': {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    private static bool Transient(Exception error,string draft,string path,bool windows,int attempt)
    {
        if (!windows || error is not (IOException or UnauthorizedAccessException))return false;
        bool manifest=Named(path);
        if (attempt>=(manifest?8:5))return false;
        const int sharing=unchecked((int)0x80070020),locking=unchecked((int)0x80070021);
        const int denied=unchecked((int)0x80070005);
        if (error.HResult is sharing or locking)return true;
        // An open destination on Windows may also yield ERROR_ACCESS_DENIED.
        // Only consider that ambiguous result for an existing regular manifest
        // and a completed sibling draft. A permanent ACL denial still propagates.
        return manifest && error.HResult==denied && Regular(draft) && Regular(path);
    }

    // Only retry rename of this exact draft, never the tool or an append.
    internal static void Publish(string draft,string path,bool windows,Action move,Action<int> delay)
    {
        for(int attempt=0;;attempt++)
        {
            try { move();return; }
            catch(Exception e) when (Transient(e,draft,path,windows,attempt))
            {
                delay(10<<attempt);
            }
        }
    }
}
