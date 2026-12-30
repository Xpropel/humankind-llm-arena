using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

public static class OrderCheckPort
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly string[] Logs = { "llm_calls", "tool_calls", "action_audit" };
    private static readonly string[] Outcomes =
    {
        "Applied", "VerifiedQueueMember", "PendingOrUnverified", "Rejected",
        "TurnControl", "NotGameOrder", "MissingOrUnknownOutcome"
    };
    private static readonly HashSet<string> OutcomeSet = new(Outcomes, StringComparer.Ordinal);
    private static readonly string[] Layers = { "tool", "dispatch", "order" };

    private static readonly Regex StripCommentsRegex = new(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex ToolRegex = new(@"\bMake\(\s*""(\w+)""\s*,\s*isFixed:\s*(true|false)", RegexOptions.Compiled);
    private static readonly Regex OrderRegex = new(@"\bnew\s+(?:[\w]+\.)*(Order\w+)", RegexOptions.Compiled);
    private static readonly Regex SwitchRegex = new(
        @"^\s*private static [^\n]+\bTryDispatch\w+\([^{]+\{[^{}]*?(?<indent>^ +)switch\s*\(key\)\s*\{(?<body>.*?)\n\k<indent>\}",
        RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.Compiled);

    public sealed class LayerCounters
    {
        public int Mounted;
        public int OfferedRuns;
        public int Calls;
        public int Ok;
        public int Runs;
        public int Present;
        public long Verified;
        public int Pending;
        public readonly Dictionary<string, int> ByOutcome = new(StringComparer.Ordinal);

        public int OutcomeCount(string outcome) => ByOutcome.TryGetValue(outcome, out int v) ? v : 0;
        public void AddOutcome(string outcome, int delta = 1) => ByOutcome[outcome] = OutcomeCount(outcome) + delta;

        public void MergeFrom(LayerCounters other)
        {
            Mounted += other.Mounted;
            OfferedRuns += other.OfferedRuns;
            Calls += other.Calls;
            Ok += other.Ok;
            Runs += other.Runs;
            Present += other.Present;
            Verified += other.Verified;
            Pending += other.Pending;
            foreach (var kv in other.ByOutcome)
                AddOutcome(kv.Key, kv.Value);
        }
    }

    public static List<string> Archives(IEnumerable<string> paths, string? collection)
    {
        var items = new List<string>(paths);
        if (!string.IsNullOrEmpty(collection))
        {
            if (Directory.Exists(collection))
            {
                items.AddRange(Directory.EnumerateDirectories(collection)
                    .Where(d => File.Exists(Path.Combine(d, "llm_calls.jsonl")))
                    .OrderBy(d => d, StringComparer.Ordinal));
            }
        }
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (string rawPath in items)
        {
            var info = new DirectoryInfo(rawPath);
            if (!info.Exists)
                throw new InvalidDataException($"Missing match folder: {rawPath}");
            string resolved = ResolveDir(info.FullName);
            if (!found.Add(resolved) || !Logs.All(n => File.Exists(Path.Combine(resolved, n + ".jsonl"))))
                throw new InvalidDataException("Duplicate or incomplete match folder. Supply each complete archive once.");
        }
        if (found.Count == 0)
            throw new InvalidDataException("No complete match folders");
        return found.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static string ResolveDir(string fullPath)
    {
        var target = new DirectoryInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true);
        string chosen = target != null ? target.FullName : Path.GetFullPath(fullPath);
        return chosen.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static IEnumerable<JsonElement> Records(string folder, string name)
    {
        byte[] raw = File.ReadAllBytes(Path.Combine(folder, name + ".jsonl"));
        int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        string content = StrictUtf8NoBom.GetString(raw, offset, raw.Length - offset);
        foreach (string line in content.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid trace record");
            yield return doc.RootElement.Clone();
        }
    }

    private static string ReadCode(string file)
    {
        using var fs = File.OpenRead(file);
        using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string text = sr.ReadToEnd().Replace("\r\n", "\n").Replace("\r", "\n");
        return StripCommentsRegex.Replace(text, m => new string('\n', m.Value.Count(c => c == '\n')));
    }

    private static string Loc(string repoRoot, string file, string code, int index)
    {
        string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
        int line = 1;
        for (int i = 0; i < index; i++)
            if (code[i] == '\n') line++;
        return $"{rel}:{line}";
    }

    public static Dictionary<string, Dictionary<string, (string Declaration, string Location)>> Inventory(string repoRoot)
    {
        var tools = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var actions = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var orders = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        string catalogDir = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "Tools", "Catalog");
        if (Directory.Exists(catalogDir))
        {
            foreach (string f in Directory.EnumerateFiles(catalogDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
            {
                string code = ReadCode(f);
                foreach (Match m in ToolRegex.Matches(code))
                    tools[m.Groups[1].Value] = (m.Groups[2].Value == "true" ? "fixed" : "dynamic", Loc(repoRoot, f, code, m.Index));
            }
        }

        string ordersDir = Path.Combine(repoRoot, "src", "HumankindLLMBridge", "Orders");
        if (Directory.Exists(ordersDir))
        {
            foreach (string f in Directory.EnumerateFiles(ordersDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
            {
                string code = ReadCode(f);
                foreach (Match m in OrderRegex.Matches(code))
                    orders.TryAdd(m.Groups[1].Value, ("new", Loc(repoRoot, f, code, m.Index)));
                foreach (Match s in SwitchRegex.Matches(code))
                {
                    var body = s.Groups["body"];
                    string indent = s.Groups["indent"].Value;
                    var caseRegex = new Regex("^" + Regex.Escape(indent) + @"    case ""(\w+)""\s*:", RegexOptions.Multiline);
                    string slice = code.Substring(0, body.Index + body.Length);
                    for (Match cm = caseRegex.Match(slice, body.Index); cm.Success; cm = cm.NextMatch())
                        actions.TryAdd(cm.Groups[1].Value, ("case", Loc(repoRoot, f, code, cm.Index)));
                }
            }
        }

        if (tools.Count == 0 || actions.Count == 0 || orders.Count == 0)
            throw new InvalidDataException("No declarations. Run from the arena source root and check the dispatchers.");

        return new Dictionary<string, Dictionary<string, (string, string)>>(StringComparer.Ordinal)
        {
            ["tool"] = tools,
            ["dispatch"] = actions,
            ["order"] = orders
        };
    }

    private static bool IsStrictNonNegativeLong(JsonElement el, out long value)
    {
        value = 0L;
        if (el.ValueKind != JsonValueKind.Number) return false;
        string raw = el.GetRawText();
        return raw.IndexOf('.') < 0 && raw.IndexOf('e') < 0 && raw.IndexOf('E') < 0 &&
               el.TryGetInt64(out value) && value >= 0L;
    }

    private static bool IsFalsyPalette(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.False => true,
        JsonValueKind.String => string.IsNullOrEmpty(el.GetString()),
        JsonValueKind.Number => el.TryGetDouble(out double d) && d == 0.0,
        JsonValueKind.Object => !el.EnumerateObject().Any(),
        JsonValueKind.Array => el.GetArrayLength() == 0,
        _ => false
    };

    private static LayerCounters GetOrAdd(Dictionary<(string Layer, string Name), LayerCounters> stats, string layer, string name)
    {
        var key = (layer, name);
        if (!stats.TryGetValue(key, out var c))
            stats[key] = c = new LayerCounters();
        return c;
    }

    private static void Inc(Dictionary<string, int> totals, string key) =>
        totals[key] = totals.TryGetValue(key, out int v) ? v + 1 : 1;

    public static (Dictionary<(string Layer, string Name), LayerCounters> Stats, Dictionary<string, int> Totals) Count(List<string> runs)
    {
        var stats = new Dictionary<(string, string), LayerCounters>();
        var totals = new Dictionary<string, int>(StringComparer.Ordinal) { ["matches"] = runs.Count };
        foreach (string folder in runs)
        {
            var called = new HashSet<(string, string)>();
            var offered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in Records(folder, "llm_calls"))
            {
                Inc(totals, "model_records");
                if (row.TryGetProperty("ActiveTools", out var palette) && !IsFalsyPalette(palette))
                {
                    if (palette.ValueKind != JsonValueKind.Array)
                        throw new InvalidDataException("Invalid tool palette");
                    var distinct = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var item in palette.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String)
                            throw new InvalidDataException("Invalid tool palette");
                        distinct.Add(item.GetString()!);
                    }
                    foreach (string name in distinct)
                    {
                        GetOrAdd(stats, "tool", name).Mounted++;
                        offered.Add(name);
                    }
                }
            }
            foreach (string name in offered)
                GetOrAdd(stats, "tool", name).OfferedRuns++;

            foreach (var (file, fields) in new[]
            {
                ("tool_calls", new[] { ("tool", "ToolName") }),
                ("action_audit", new[] { ("dispatch", "ActionType"), ("order", "OrderType") })
            })
            {
                foreach (var row in Records(folder, file))
                {
                    Inc(totals, file);
                    bool succeeded = row.TryGetProperty("Succeeded", out var sp) && sp.ValueKind == JsonValueKind.True;
                    foreach (var (layer, key) in fields)
                    {
                        string name = row.TryGetProperty(key, out var np) && np.ValueKind == JsonValueKind.String
                            ? np.GetString()! : string.Empty;
                        var s = GetOrAdd(stats, layer, name);
                        called.Add((layer, name));
                        s.Calls++;
                        if (succeeded) s.Ok++;
                        if (layer == "tool")
                        {
                            if (row.TryGetProperty("VerifiedActions", out var vp) && IsStrictNonNegativeLong(vp, out long verified))
                            {
                                s.Verified += verified;
                                s.Present++;
                            }
                            if (row.TryGetProperty("PendingVerification", out var pp) && pp.ValueKind == JsonValueKind.True)
                                s.Pending++;
                        }
                        else
                        {
                            string kind = row.TryGetProperty("Outcome", out var op) && op.ValueKind == JsonValueKind.String &&
                                          OutcomeSet.Contains(op.GetString()!)
                                ? op.GetString()! : Outcomes[^1];
                            s.AddOutcome(kind);
                            if (layer == "dispatch") Inc(totals, kind);
                        }
                    }
                }
            }
            foreach (var pair in called)
                GetOrAdd(stats, pair.Item1, pair.Item2).Runs++;
        }
        return (stats, totals);
    }

    private static string CsvEsc(string s) =>
        s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static void OutputTable(
        string dstCsv,
        Dictionary<string, Dictionary<string, (string Declaration, string Location)>> declarations,
        Dictionary<(string Layer, string Name), LayerCounters> stats,
        TextWriter? logOut = null)
    {
        var writerOut = logOut ?? Console.Out;
        string? dir = Path.GetDirectoryName(Path.GetFullPath(dstCsv));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var fs = new FileStream(dstCsv, FileMode.Create, FileAccess.Write, FileShare.None);
        using var sw = new StreamWriter(fs, Utf8Bom) { NewLine = "\r\n" };
        sw.WriteLine("Layer,Name,Declaration,FirstSourceLocation,LLMCallsWithTool,ArchivedCalls,RecordedSucceeded,RunsWithToolOffered,RunsWithCall,ToolCallsWithVerificationField,ToolVerifiedActions,ToolsPending," + string.Join(",", Outcomes));

        void EmitRow(string layer, string name, string decl, string origin, LayerCounters s)
        {
            bool tool = layer == "tool";
            var cols = new List<string>
            {
                CsvEsc(layer), CsvEsc(name), CsvEsc(decl), CsvEsc(origin),
                tool ? s.Mounted.ToString() : "", s.Calls.ToString(), s.Ok.ToString(),
                tool ? s.OfferedRuns.ToString() : "", s.Runs.ToString(),
                tool ? s.Present.ToString() : "", tool ? s.Verified.ToString() : "", tool ? s.Pending.ToString() : ""
            };
            foreach (string outcome in Outcomes)
                cols.Add(tool ? "" : s.OutcomeCount(outcome).ToString());
            sw.WriteLine(string.Join(",", cols));
        }

        foreach (string layer in Layers)
        {
            var items = declarations[layer];
            int calledCount = 0, totalCalls = 0;
            foreach (string name in items.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var s = stats.TryGetValue((layer, name), out var found) ? found : new LayerCounters();
                if (s.Calls > 0) calledCount++;
                totalCalls += s.Calls;
                EmitRow(layer, name, items[name].Declaration, items[name].Location, s);
            }
            var outside = new LayerCounters();
            bool hasOutside = false;
            foreach (var kv in stats)
            {
                if (kv.Key.Layer == layer && !items.ContainsKey(kv.Key.Name))
                {
                    outside.MergeFrom(kv.Value);
                    hasOutside = true;
                }
            }
            if (hasOutside) EmitRow(layer, "other_records", "outside", "", outside);
            writerOut.WriteLine($"{layer} declared {items.Count} called {calledCount} calls {totalCalls} outside {outside.Calls}");
            if (layer == "tool")
            {
                int fixedCount = items.Values.Count(v => v.Declaration == "fixed");
                int offeredCount = items.Keys.Count(n => stats.TryGetValue(("tool", n), out var st) && st.Mounted > 0);
                var notOffered = items.Keys.Where(n => !stats.TryGetValue(("tool", n), out var st) || st.Mounted == 0).OrderBy(k => k, StringComparer.Ordinal).ToList();
                var offeredNoCall = items.Keys.Where(n => stats.TryGetValue(("tool", n), out var st) && st.Mounted > 0 && st.Calls == 0).OrderBy(k => k, StringComparer.Ordinal).ToList();
                writerOut.WriteLine($"fixed {fixedCount} offered {offeredCount}");
                writerOut.WriteLine($"not offered [{string.Join(", ", notOffered)}]");
                writerOut.WriteLine($"offered without call [{string.Join(", ", offeredNoCall)}]");
            }
        }
    }

    public static int RunCli(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--self-test")
            return RunSelfTest(args.Length >= 2 ? args[1] : Directory.GetCurrentDirectory());
        var runPaths = new List<string>();
        string? collection = null;
        string? outCsv = null;
        string repoRoot = Directory.GetCurrentDirectory();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--collection" && i + 1 < args.Length) collection = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outCsv = args[++i];
            else if (args[i] == "--root" && i + 1 < args.Length) repoRoot = args[++i];
            else runPaths.Add(args[i]);
        }
        outCsv ??= Path.Combine(repoRoot, "tools", "PlayerDataAudit", "order_interfaces.csv");
        try
        {
            if (!outCsv.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use a separate CSV output");
            var runs = Archives(runPaths, collection);
            var (stats, totals) = Count(runs);
            OutputTable(outCsv, Inventory(repoRoot), stats);
            Console.WriteLine(string.Join(", ", totals.Select(kv => $"'{kv.Key}': {kv.Value}")));
            Console.WriteLine("RecordedSucceeded is the legacy flag. Use Applied for direct effects. Queue members share a batch.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or DecoderFallbackException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg) { if (!ok) throw new InvalidOperationException("OrderCheckPort self-test failed: " + msg); }
        static void ExpectFail(Action act, string msg)
        {
            try { act(); } catch (InvalidDataException) { return; }
            throw new InvalidOperationException("OrderCheckPort self-test expected failure: " + msg);
        }

        string tmp = Path.Combine(Path.GetTempPath(), "order_check_port_" + Guid.NewGuid().ToString("N"));
        try
        {
            string a = Path.Combine(tmp, "a"), b = Path.Combine(tmp, "b");
            foreach (string d in new[] { a, b })
            {
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "llm_calls.jsonl"),
                    "{\"ActiveTools\":[\"inspect\",\"inspect\"]}\n{\"ActiveTools\":[\"inspect\"]}", Utf8Bom);
                File.WriteAllText(Path.Combine(d, "tool_calls.jsonl"),
                    "{\"ToolName\":\"inspect\",\"Succeeded\":true,\"VerifiedActions\":1}\n{\"ToolName\":\"=DO_NOT_ECHO\",\"Succeeded\":false,\"PendingVerification\":true}", Utf8Bom);
                File.WriteAllText(Path.Combine(d, "action_audit.jsonl"),
                    "{\"ActionType\":\"op\",\"OrderType\":\"OrderX\",\"Succeeded\":true,\"Outcome\":\"VerifiedQueueMember\"}\n" +
                    "{\"ActionType\":\"op\",\"OrderType\":\"OrderX\",\"Succeeded\":true,\"Outcome\":\"PendingOrUnverified\"}\n" +
                    "{\"ActionType\":\"op\",\"OrderType\":\"OrderX\",\"Succeeded\":true}", Utf8Bom);
            }
            var known = new Dictionary<string, Dictionary<string, (string, string)>>(StringComparer.Ordinal)
            {
                ["tool"] = new(StringComparer.Ordinal) { ["inspect"] = ("fixed", "f") },
                ["dispatch"] = new(StringComparer.Ordinal) { ["op"] = ("case", "f") },
                ["order"] = new(StringComparer.Ordinal) { ["OrderX"] = ("new", "f") }
            };

            Check(Archives(Array.Empty<string>(), tmp).Count == 2, "two unique archives");
            ExpectFail(() => Archives(new[] { a }, tmp), "duplicate archive");

            var (stats, totals) = Count(new List<string> { a, b });
            Check(totals["action_audit"] == 6, "action_audit count");
            Check(stats[("tool", "inspect")].Mounted == 4 && stats[("tool", "inspect")].OfferedRuns == 2, "mounted/offered");

            string csvPath = Path.Combine(tmp, "test.csv");
            using var log = new StringWriter();
            OutputTable(csvPath, known, stats, log);
            string csvText = File.ReadAllText(csvPath, Encoding.UTF8);
            Check(!(log.ToString() + csvText).Contains("DO_NOT_ECHO", StringComparison.Ordinal), "no echo of undeclared tool");

            var lines = csvText.TrimStart('\uFEFF').Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            var headers = lines[0].Split(',');
            var byName = lines.Skip(1).Select(l => l.Split(',')).ToDictionary(cols => cols[1], cols =>
                headers.Select((h, i) => (h, cols[i])).ToDictionary(x => x.h, x => x.Item2, StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (string key in new[] { "OrderX", "op" })
            {
                var r = byName[key];
                Check(r["RecordedSucceeded"] == "6" && r["Applied"] == "0" &&
                      r["VerifiedQueueMember"] == "2" && r["PendingOrUnverified"] == "2" &&
                      r["MissingOrUnknownOutcome"] == "2", $"outcome preservation for {key}");
            }
            Check(byName["other_records"]["ToolsPending"] == "2", "other_records pending");
            Check(byName["inspect"]["ToolVerifiedActions"] == "2", "inspect verified");

            File.Delete(Path.Combine(b, "action_audit.jsonl"));
            ExpectFail(() => Archives(Array.Empty<string>(), tmp), "missing action_audit");

            var inv = Inventory(repoRoot);
            Check(inv["tool"].Count > 0 && inv["dispatch"].Count > 0 && inv["order"].Count > 0, "repo inventory non-empty");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
