using System.IO.Compression;

namespace HumankindArena.ScenarioBank;

public static partial class SbTestCrossoverPort
{
    internal static void WriteGzipBytes(string path, byte[] raw)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var gz = new GZipStream(fs, CompressionMode.Compress);
        gz.Write(raw, 0, raw.Length);
    }
}
