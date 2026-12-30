using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/record_watch.py atomic publishing, Library writer/linker,
/// and symlink-safe archive conversion.
/// </summary>
internal static class RecordWatchLibrary
{
    private static readonly Regex BadTitleRegex = new("(?i)sk-|://|apikey", RegexOptions.Compiled);
    private static readonly Regex SafeModelRegex = new(@"^[a-zA-Z0-9][a-zA-Z0-9_:/+.-]{0,57}\z", RegexOptions.Compiled);
    private static readonly Regex BadModelRegex = new("(?i)sk-|://", RegexOptions.Compiled);
    private static readonly Regex TicketRegex = new(@"^[a-z][a-z0-9_]{1,51}\z", RegexOptions.Compiled);
    private static readonly Regex StampRegex = new(@"^[0-9T:.Z+-]+\z", RegexOptions.Compiled);
    private static readonly Regex FrameDirRegex = new(@"^T([0-9]{1,9})-F([0-9]{1,9})\z", RegexOptions.Compiled);
    private static readonly Regex TurnDirRegex = new(@"^turn_([0-9]{1,9})\z", RegexOptions.Compiled);

    private static bool IsPrintableTitleChar(char c)
    {
        if (c == ' ') return true;
        if (char.IsWhiteSpace(c)) return false;
        UnicodeCategory cat = char.GetUnicodeCategory(c);
        return cat != UnicodeCategory.Control &&
               cat != UnicodeCategory.Format &&
               cat != UnicodeCategory.LineSeparator &&
               cat != UnicodeCategory.ParagraphSeparator &&
               cat != UnicodeCategory.SpaceSeparator &&
               cat != UnicodeCategory.Surrogate &&
               cat != UnicodeCategory.PrivateUse &&
               cat != UnicodeCategory.OtherNotAssigned;
    }

    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal)
    {
        "send_telegram", "send_message", "save_notes", "read_notes", "send_feedback",
        "read_manual", "view_panel", "map_atlas", "map_city", "map_hex", "map_pins", "map_route",
        "inspect_definition", "battle_preview", "army_cursor_preview"
    };

    internal static byte[] Encode(JsonNode doc) =>
        ObserverJson.Utf8NoBom.GetBytes(doc.ToJsonString(ExportWatchValidators.CompactJson));

    internal static void Publish(string path, byte[] content)
    {
        string dir = Path.GetDirectoryName(path) ?? ".";
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    internal static bool IsReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    internal sealed class Library
    {
        public string Root { get; }
        public string Name { get; }
        public long LimitBytes { get; }
        public long WrittenBytes { get; private set; }
        public int SampleCount { get; private set; }
        public string? RunDir { get; }
        public JsonObject? Manifest { get; private set; }
        public (long Turn, long Frame)? LastPosition { get; private set; }
        public bool Quiet { get; set; }
        private readonly Action<string, byte[]> _publisher;

        public Library(string root, string title, int maxMb, string? runDir = null, Action<string, byte[]>? publisher = null)
        {
            Root = root;
            Name = title.Trim();
            ObserverJson.Require(Name.Length > 0 && Name.Length <= 64 && Name.All(IsPrintableTitleChar) &&
                                 !BadTitleRegex.IsMatch(Name), "Use a short public title");
            ObserverJson.Require(maxMb > 0, "Expected positive archive size limit");
            LimitBytes = maxMb * 1048576L;
            RunDir = runDir;
            _publisher = publisher ?? Publish;
            ObserverJson.Require(!Directory.Exists(Root) && !File.Exists(Root), "Choose a new archive folder");
        }

        public bool Add(JsonObject world, Dictionary<long, JsonObject>? seatFiles = null, bool perTurn = false)
        {
            var (observed, seats) = RecordWatchHuman.ReduceFrame(world, Manifest, seatFiles);
            JsonObject m = observed["Overview"]!.AsObject();
            long turn = ExportWatchValidators.ReadLong(m["Turn"]);
            long frame = ExportWatchValidators.ReadLong(m["SandboxFrame"]);
            var pos = (turn, frame);
            if (LastPosition == pos) return true;
            ObserverJson.Require(!LastPosition.HasValue || ComparePos(LastPosition.Value, pos) < 0, "Out-of-order sampling");

            if (Manifest == null)
            {
                Manifest = RecordWatchCore.Pick(m, "GameId LoadId NumberOfMajorEmpires");
                Manifest["StartedAtUtc"] = m["CapturedAtUtc"]?.DeepClone();
                Manifest["Status"] = "Recorded";
                Manifest["FirstRecordedTurn"] = turn;
                Manifest["LastRecordedTurn"] = turn;
                Manifest["TotalLlmCalls"] = 0L;
                Manifest["WatchTitle"] = Name;
                Link(save: false);
            }

            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["god_view_full_hexes.json.gz"] = GzipCompress(Encode(observed))
            };
            foreach (var kv in seats)
            {
                long seatFrame = ExportWatchValidators.ReadLong(kv.Value["Meta"]!["SandboxFrame"]);
                ObserverJson.Require(perTurn || seatFrame == frame, "Different player frame");
                blobs[$"empire_{kv.Key}/human_view.json.gz"] = GzipCompress(Encode(kv.Value));
            }
            long amount = blobs.Values.Sum(b => (long)b.Length);
            if (amount + WrittenBytes > LimitBytes) return false;

            string place = Path.Combine(Root, perTurn ? "turns" : "frames");
            string key = perTurn ? $"turn_{turn:D4}" : $"T{turn:D4}-F{frame:D7}";
            string tmpFolder = Path.Combine(place, "." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpFolder);
            try
            {
                foreach (var kv in blobs)
                {
                    string target = Path.Combine(tmpFolder, kv.Key);
                    string? parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.WriteAllBytes(target, kv.Value);
                }
                Directory.Move(tmpFolder, Path.Combine(place, key));
            }
            catch
            {
                if (Directory.Exists(tmpFolder)) Directory.Delete(tmpFolder, recursive: true);
                throw;
            }
            WrittenBytes += amount;
            SampleCount++;
            LastPosition = pos;
            Manifest["LastRecordedTurn"] = turn;
            _publisher(Path.Combine(Root, "match_manifest.json"), Encode(Manifest));
            if (!Quiet) Console.WriteLine($"Saved {key} {seats.Count} player snapshots {amount} bytes");
            return true;
        }

        public void Link(bool save)
        {
            if (string.IsNullOrEmpty(RunDir) || Manifest == null) return;
            JsonObject m = ObserverJson.ReadObject(Path.Combine(RunDir, "match_manifest.json"));
            JsonObject c = ObserverJson.GetObj(m, "RedactedConfig") ?? new JsonObject();
            string refPath = Path.Combine(RunDir, "scenario_reference.json");
            JsonObject r = File.Exists(refPath) ? ObserverJson.ReadObject(refPath) : new JsonObject();
            string mLoad = ObserverJson.GetStrOrNull(m, "LoadId") ?? ObserverJson.GetStrOrNull(m, "LastLoadId") ?? string.Empty;
            string rLoad = ObserverJson.GetStrOrNull(r, "LoadId") ?? mLoad;
            string rGame = ObserverJson.GetStrOrNull(r, "GameId") ?? (ObserverJson.GetStrOrNull(m, "GameId") ?? string.Empty);
            ObserverJson.Require(
                ObserverJson.GetStrOrNull(Manifest, "GameId") == ObserverJson.GetStrOrNull(m, "GameId") &&
                ObserverJson.GetStrOrNull(Manifest, "GameId") == rGame &&
                ObserverJson.GetStrOrNull(Manifest, "LoadId") == rLoad &&
                ExportWatchValidators.ReadLong(Manifest["NumberOfMajorEmpires"]) == ExportWatchValidators.ReadLong(m["NumberOfMajorEmpires"]),
                "Attempted to link a different run");

            long majorCount = ExportWatchValidators.ReadLong(m["NumberOfMajorEmpires"]);
            JsonArray? seatsArr = ObserverJson.GetArr(r, "Players") ?? ObserverJson.GetArr(c, "PlayerSeats");
            List<long> seats;
            if (seatsArr != null)
            {
                seats = new List<long>();
                foreach (JsonNode? sn in seatsArr)
                {
                    ObserverJson.Require(ObserverJson.IsExactInt(sn, out long sv) && sv >= 0 && sv < majorCount, "Invalid player list");
                    seats.Add(ExportWatchValidators.ReadLong(sn));
                }
                ObserverJson.Require(seats.Distinct().Count() == seats.Count, "Invalid player list");
            }
            else if (ObserverJson.IsExactInt(c["EmpireCount"], out long ec) && ec == majorCount)
            {
                seats = Enumerable.Range(0, (int)majorCount).Select(i => (long)i).ToList();
            }
            else
            {
                return;
            }
            if (seats.Count == 0) return;

            var models = new JsonObject();
            JsonObject? ovs = ObserverJson.GetObj(c, "EmpireModelOverrides");
            JsonObject? defProf = ObserverJson.GetObj(c, "DefaultModelProfile");
            foreach (long s in seats)
            {
                string sk = s.ToString();
                JsonObject? prof = ObserverJson.GetObj(ovs, sk) ?? defProf;
                string name = ObserverJson.GetStrOrNull(prof, "Model") ?? string.Empty;
                if (SafeModelRegex.IsMatch(name) && !BadModelRegex.IsMatch(name))
                    models[sk] = new JsonObject { ["Model"] = name };
            }
            Manifest["RedactedConfig"] = new JsonObject
            {
                ["PlayerSeats"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)).ToArray()),
                ["EmpireModelOverrides"] = models
            };
            if (!m.TryGetPropertyValue("TotalLlmCalls", out JsonNode? rawCalls) || rawCalls == null)
                Manifest["TotalLlmCalls"] = null;
            else if (ObserverJson.IsExactInt(rawCalls, out long tc) && tc >= 0)
                Manifest["TotalLlmCalls"] = tc;
            else
                throw new InvalidDataException("Invalid TotalLlmCalls in match_manifest.json");

            if (!save) return;
            string logPath = Path.Combine(RunDir, "tool_calls.jsonl");
            if (File.Exists(logPath) && !IsReparsePoint(logPath))
            {
                var seatSet = seats.ToHashSet();
                long firstTurn = ExportWatchValidators.ReadLong(Manifest["FirstRecordedTurn"]);
                long lastTurn = ExportWatchValidators.ReadLong(Manifest["LastRecordedTurn"]);
                int skippedMalformed = 0;
                using var buf = new MemoryStream();
                byte[] rawLog = File.ReadAllBytes(logPath);
                int bomOff = (rawLog.Length >= 3 && rawLog[0] == 0xEF && rawLog[1] == 0xBB && rawLog[2] == 0xBF) ? 3 : 0;
                string text = ObserverJson.Utf8NoBom.GetString(rawLog, bomOff, rawLog.Length - bomOff);
                foreach (string line in SplitCompleteLines(text))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    JsonObject row;
                    try
                    {
                        JsonNode? parsed = JsonNode.Parse(line);
                        if (parsed is not JsonObject obj) { skippedMalformed++; continue; }
                        row = obj;
                    }
                    catch (JsonException) { skippedMalformed++; continue; }
                    if (!ObserverJson.IsExactInt(row["EmpireIndex"], out long emp) || !seatSet.Contains(emp)) continue;
                    if (!ObserverJson.IsExactInt(row["Turn"], out long turn) || turn < firstTurn || turn > lastTurn) continue;
                    string action = ObserverJson.GetStrOrNull(row, "ToolName") ?? string.Empty;
                    if (!TicketRegex.IsMatch(action) || ReadOnlyTools.Contains(action)) continue;
                    JsonObject item = RecordWatchCore.Pick(row, "Turn EmpireIndex Round ToolName Succeeded PendingVerification");
                    string? stamp = ObserverJson.GetStrOrNull(row, "TimestampUtc");
                    if (!string.IsNullOrEmpty(stamp) && StampRegex.IsMatch(stamp)) item["TimestampUtc"] = stamp;
                    if (ObserverJson.GetStrOrNull(row, "ErrorCode") == "TurnAdvancedBeforeDispatch")
                        item["ErrorCode"] = "TurnAdvancedBeforeDispatch";
                    byte[] enc = Encode(item);
                    buf.Write(enc, 0, enc.Length);
                    buf.WriteByte((byte)'\n');
                }
                if (skippedMalformed > 0) Manifest["SkippedMalformedToolLogLines"] = skippedMalformed;
                _publisher(Path.Combine(Root, "tool_calls.jsonl"), buf.ToArray());
            }
            _publisher(Path.Combine(Root, "match_manifest.json"), Encode(Manifest));
        }

        private static IEnumerable<string> SplitCompleteLines(string text)
        {
            int start = 0;
            while (start < text.Length)
            {
                int nl = text.IndexOf('\n', start);
                if (nl < 0) yield break;
                yield return text.Substring(start, nl - start);
                start = nl + 1;
            }
        }

        private static int ComparePos((long Turn, long Frame) a, (long Turn, long Frame) b)
        {
            int cmp = a.Turn.CompareTo(b.Turn);
            return cmp != 0 ? cmp : a.Frame.CompareTo(b.Frame);
        }

        private static byte[] GzipCompress(byte[] payload)
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                gz.Write(payload, 0, payload.Length);
            return ms.ToArray();
        }
    }

    internal static void Convert(Library lib, string sourceDir, Func<string, bool>? symlinkCheck = null)
    {
        Func<string, bool> isLink = symlinkCheck ?? IsReparsePoint;
        ObserverJson.Require(!isLink(sourceDir), "Refusing symlinked archive");
        string framesDir = Path.Combine(sourceDir, "frames");
        bool isFrames = Directory.Exists(framesDir);
        string modeDir = isFrames ? framesDir : Path.Combine(sourceDir, "turns");
        ObserverJson.Require(Directory.Exists(modeDir) && !isLink(modeDir), "Refusing symlinked archive folder");
        Regex pat = isFrames ? FrameDirRegex : TurnDirRegex;

        var points = new List<((long Turn, long Frame) Key, string Folder)>();
        foreach (string folder in Directory.EnumerateDirectories(modeDir))
        {
            if (isLink(folder)) continue;
            Match match = pat.Match(Path.GetFileName(folder));
            if (!match.Success) continue;
            long t = long.Parse(match.Groups[1].Value);
            long f = isFrames ? long.Parse(match.Groups[2].Value) : 0L;
            points.Add(((t, f), folder));
        }
        foreach (var entry in points.OrderBy(p => p.Key.Turn).ThenBy(p => p.Key.Frame))
        {
            string snap = Path.Combine(entry.Folder, "god_view_full_hexes.json.gz");
            if (!File.Exists(snap)) snap = Path.Combine(entry.Folder, "god_view_summary.json.gz");
            ObserverJson.Require(File.Exists(snap) && !isLink(snap), "Refusing symlinked snapshot");
            JsonObject world = ObserverJson.ReadObject(snap);
            JsonObject meta = ObserverJson.GetObj(world, "Overview") ?? throw new InvalidDataException("Missing Overview");
            ObserverJson.Require(
                ExportWatchValidators.ReadLong(meta["Turn"]) == entry.Key.Turn &&
                (!isFrames || ExportWatchValidators.ReadLong(meta["SandboxFrame"]) == entry.Key.Frame),
                "Mismatched recording");
            long count = ExportWatchValidators.ReadLong(meta["NumberOfMajorEmpires"]);
            var seatData = new Dictionary<long, JsonObject>();
            for (long i = 0; i < count; i++)
            {
                string seatDir = Path.Combine(entry.Folder, "empire_" + i);
                if (isLink(seatDir)) continue;
                string f = Path.Combine(seatDir, "human_view.json.gz");
                if (File.Exists(f) && !isLink(f)) seatData[i] = ObserverJson.ReadObject(f);
            }
            ObserverJson.Require(lib.Add(world, seatData, perTurn: !isFrames), "Archive size limit reached, preserved previous frames");
        }
        ObserverJson.Require(lib.SampleCount > 0, "No complete observations");
    }
}
