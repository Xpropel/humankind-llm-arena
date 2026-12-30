using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// C# port of tools/PlayerDataAudit/verify_recording.py.
/// Exercises PlayerDataAudit --openings against an isolated copy of a real opening group
/// (zero game or provider connection; all mutations stay in a temp directory).
/// </summary>
public static class VerifyRecordingPort
{
    public static int RunSelfTest(string repoRoot)
    {
        string root = Path.GetFullPath(repoRoot);
        string dll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
        if (!File.Exists(dll))
            throw new InvalidOperationException("Build PlayerDataAudit first: " + dll);
        string csvText = "a,b\n1,2\n";
        var rows = ParseCsvRows(csvText);
        if (rows.Count != 2 || rows[1][0] != "1" || rows[1][1] != "2")
            throw new InvalidOperationException("VerifyRecordingPort CSV parser self-test failed.");
        var node = JsonNode.Parse("{\"a\":[{\"b\":1}]}")!.AsObject();
        SetNested(node, new[] { "a", "0", "b" }, JsonValue.Create(2));
        if (ReadExactInt(node["a"]![0]!["b"], "nested b") != 2)
            throw new InvalidOperationException("VerifyRecordingPort nested mutation self-test failed.");
        Console.WriteLine("VerifyRecordingPort self-test passed (2/2 helpers + PlayerDataAudit binary present).");
        return 0;
    }

    private static int ReadExactInt(JsonNode? node, string label) =>
        node is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number && jv.TryGetValue<int>(out int val)
            ? val
            : throw new InvalidDataException($"Expected integer for {label}.");

    public static void Verify(string repoRoot, string sourceGroupDir)
    {
        string root = Path.GetFullPath(repoRoot);
        string source = Path.GetFullPath(sourceGroupDir);
        string binary = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
        if (!File.Exists(binary))
            throw new InvalidDataException("Build PlayerDataAudit first.");

        string tempDir = Path.Combine(Path.GetTempPath(), "arena-rec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string group = Path.Combine(tempDir, "source", "turns", Path.GetFileName(source));
            CopyDirectory(source, group);
            string dest = Path.Combine(tempDir, "fields.csv");
            string opPath = Path.Combine(group, "operator.json");
            string originalText = File.ReadAllText(opPath, new UTF8Encoding(false));
            JsonObject original = JsonNode.Parse(originalText.TrimStart('\uFEFF'))!.AsObject();
            string[] args = { binary, root, dest, "--openings", Path.GetDirectoryName(Path.GetDirectoryName(group))! };

            void RunCase(JsonObject obj, bool accept = false)
            {
                File.WriteAllText(opPath, obj.ToJsonString(), new UTF8Encoding(false));
                var (code, stderr) = RunDotnet(root, args);
                if ((code == 0) != accept || File.Exists(dest) != accept)
                    throw new InvalidOperationException($"Unexpected result code={code} exists={File.Exists(dest)} accept={accept}: {Trim(stderr, 250)}");
                if (!accept && (code != 4 || !stderr.Contains("Inconsistent observation group", StringComparison.Ordinal)))
                    throw new InvalidOperationException($"Expected exit 4 Inconsistent observation group, got {code}: {Trim(stderr, 250)}");
            }

            RunCase(Clone(original), accept: true);
            var csvRows = ParseCsvRows(File.ReadAllText(dest, Encoding.UTF8).TrimStart('\uFEFF'));
            var rows = new Dictionary<(string, string), string[]>();
            for (int i = 1; i < csvRows.Count; i++)
                if (csvRows[i].Length > 2) rows[(csvRows[i][1], csvRows[i][2])] = csvRows[i];

            int seats = ReadExactInt(original["Plan"]!["SeatCount"], "Plan.SeatCount");
            string seatStr = seats.ToString();
            if (rows.Count == 0 || rows.Values.Any(r =>
                r.Length != 30 || r[7] != seatStr || r[16] != "0" || r[17] != "0" ||
                (r[29] != "0" && r[29] != "1" && r[29] != "2")))
                throw new InvalidOperationException("Unexpected temporal or scalar counts for one fresh opening.");

            foreach (var (name, count) in new[] { ("EmpireIndex", "2"), ("Turn", "1"), ("WorldSeed", "0") })
                if (rows[("TurnMetaAndVictoryState", name)][29] != count)
                    throw new InvalidOperationException("Faulty cross-sectional evidence for " + name);

            File.Delete(dest);
            var topVariants = new (string Key, JsonNode? Value)[]
            {
                ("ArchiveSeatSha256", new JsonArray()),
                ("ArchiveSeatSha256", RepeatStringArray(new string('0', 64), seats)),
                ("DistinctCaptureFrames", JsonValue.Create(0)),
                ("Modules", new JsonObject()),
                ("FingerprintVersion", JsonValue.Create(1000000)),
                ("EndFrame", JsonValue.Create(ReadExactInt(original["EndFrame"], "EndFrame") + 1)),
                ("ConditionsMet", JsonValue.Create(false)),
                ("Fingerprint", JsonValue.Create("invalid"))
            };
            foreach (var (key, val) in topVariants)
            {
                var copy = Clone(original);
                copy[key] = val?.DeepClone();
                RunCase(copy);
            }

            var nestedVariants = new (string[] PathKeys, JsonNode? Value)[]
            {
                (new[] { "Modules", "Bridge" }, JsonValue.Create(new string('e', 32))),
                (new[] { "Modules", "Simulation" }, JsonValue.Create(new string('e', 32))),
                (new[] { "Modules", "Contracts" }, JsonValue.Create(new string('e', 32))),
                (new[] { "Build", "Host" }, JsonValue.Create(new string('e', 32))),
                (new[] { "Build", "Client" }, JsonValue.Create(new string('e', 32))),
                (new[] { "Build", "ManualsSha256" }, JsonValue.Create(new string('e', 64))),
                (new[] { "Plan", "SourceSha256" }, JsonValue.Create(new string('X', 64))),
                (new[] { "Plan", "Stocks" }, new JsonArray(new JsonObject())),
                (new[] { "Seats", "0", "MoneyStock" }, JsonValue.Create("changed")),
                (new[] { "Seats", "0", "Battles" }, new JsonArray(new JsonObject())),
                (new[] { "Seats", "0", "Seat" }, JsonValue.Create(1)),
                (new[] { "Seats", "0", "Turn" }, JsonValue.Create(ReadExactInt(original["Turn"], "Turn") + 1)),
                (new[] { "Captures", "-2", "Automatic" }, JsonValue.Create(true)),
                (new[] { "Captures", "-3", "Fingerprint" }, JsonValue.Create(""))
            };
            foreach (var (pathKeys, val) in nestedVariants)
            {
                var copy = Clone(original);
                SetNested(copy, pathKeys, val?.DeepClone());
                RunCase(copy);
            }

            string imagePath = Path.Combine(group, "empire_0", "human_view.json.gz");
            var view = JsonNode.Parse(DecompressGzip(File.ReadAllBytes(imagePath)).TrimStart('\uFEFF'))!.AsObject();
            var battles = view["Military"]!["ActiveBattles"]!.AsArray();
            battles.Add(new JsonObject { ["BattleGuid"] = 123, ["BattleState"] = "Siege" });
            File.WriteAllBytes(imagePath, CompressGzip(Encoding.UTF8.GetBytes(view.ToJsonString())));
            RunCase(Clone(original));

            battles.RemoveAt(battles.Count - 1);
            view["Meta"]!["WorldSeed"] = 0;
            byte[] modifiedRaw = Encoding.UTF8.GetBytes(view.ToJsonString());
            File.WriteAllBytes(imagePath, CompressGzip(modifiedRaw));
            original["ArchiveSeatSha256"]!.AsArray()[0] = Convert.ToHexString(SHA256.HashData(modifiedRaw));
            RunCase(Clone(original));

            Console.WriteLine("PASS one archive, 24 excluded variants, no adjacent pairs, scalar evidence 0/1/many");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception ex) { Console.Error.WriteLine("Cleanup warning: " + ex.Message); }
        }
    }

    private static JsonObject Clone(JsonObject src) => src.DeepClone().AsObject();

    private static JsonArray RepeatStringArray(string value, int count)
    {
        var arr = new JsonArray();
        for (int i = 0; i < count; i++) arr.Add(JsonValue.Create(value));
        return arr;
    }

    private static void SetNested(JsonNode root, string[] path, JsonNode? value)
    {
        JsonNode cur = root;
        for (int i = 0; i < path.Length - 1; i++)
        {
            if (cur is JsonArray arr)
            {
                int idx = int.Parse(path[i]);
                cur = arr[idx < 0 ? arr.Count + idx : idx]!;
            }
            else cur = cur[path[i]]!;
        }
        string last = path[^1];
        if (cur is JsonArray tailArr)
        {
            int idx = int.Parse(last);
            tailArr[idx < 0 ? tailArr.Count + idx : idx] = value;
        }
        else cur[last] = value;
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.EnumerateFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.EnumerateDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }

    private static byte[] CompressGzip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static string DecompressGzip(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static (int Code, string Stderr) RunDotnet(string cwd, string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = cwd,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        proc.StandardInput.Close();
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(120000))
        {
            try { proc.Kill(entireProcessTree: true); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
            throw new TimeoutException("VerifyRecordingPort dotnet call timed out after 120000ms.");
        }
        _ = outTask.GetAwaiter().GetResult();
        string err = errTask.GetAwaiter().GetResult();
        return (proc.ExitCode, err);
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max);

    internal static List<string[]> ParseCsvRows(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else inQuotes = false;
                }
                else cell.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row.ToArray()); row.Clear(); }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }
}
