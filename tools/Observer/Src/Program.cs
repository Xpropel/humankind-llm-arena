using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Observer;

try
{
    if (args.Length == 1 && args[0] == "--self-test")
        return ObserverSelfTest.Run();

    if (args.Length == 2 && args[0] == "--verify-scoreboard")
    {
        JsonObject doc = ObserverJson.ReadObject(Path.GetFullPath(args[1]));
        JsonArray? standings = ObserverJson.GetArr(doc, "Standings");
        ObserverJson.Require(standings != null, "Expected Standings array.");
        bool ok = ReconcilePort.VerifyNativeScoreboardOrder(standings!);
        Console.WriteLine(new JsonObject { ["scoreboardRuleMatched"] = ok }.ToJsonString());
        return ok ? 0 : 1;
    }

    if (args.Length == 2 && args[0] == "--audit-b1")
    {
        var rows = new List<JsonNode?>();
        foreach (string line in File.ReadLines(Path.GetFullPath(args[1]), System.Text.Encoding.UTF8))
        {
            if (!string.IsNullOrWhiteSpace(line)) rows.Add(JsonNode.Parse(line));
        }
        var (count, warnings) = ReconcilePort.AuditB1BuyAllTradeRecords(rows);
        var outObj = new JsonObject
        {
            ["b1_buy_all_trade_count"] = count,
            ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)JsonValue.Create(w)!).ToArray())
        };
        Console.WriteLine(outObj.ToJsonString());
        return 0;
    }

    if (args.Length == 3 && args[0] == "--reconcile-diff")
    {
        JsonObject left = ObserverJson.ReadObject(Path.GetFullPath(args[1]));
        JsonObject right = ObserverJson.ReadObject(Path.GetFullPath(args[2]));
        var (spelling, diff) = ReconcilePort.Changes(left, right);
        var outObj = new JsonObject
        {
            ["sameBinary32Spelling"] = spelling,
            ["differentCount"] = diff.Count,
            ["differentFields"] = new JsonArray(diff.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray())
        };
        Console.WriteLine(outObj.ToJsonString());
        return diff.Count == 0 ? 0 : 3;
    }

    if (args.Length >= 1)
    {
        string verb = args[0].ToLowerInvariant();
        string[] rest = args.Skip(1).ToArray();
        if (verb == "export-watch") return RunExportWatch(rest);
        if (verb == "record-watch") return RunRecordWatch(rest);
        if (verb == "case-recording") return RunCaseRecording(rest);
        if (verb == "chronicle") return RunChronicle(rest);
    }

    Console.Error.WriteLine("Usage: HumankindArena.Observer (--self-test | --verify-scoreboard <json> | --audit-b1 <jsonl> | --reconcile-diff <left.json> <right.json> | export-watch | record-watch | case-recording | chronicle)");
    return 2;
}
catch (Exception ex) when (ex is InvalidDataException or FormatException or JsonException or ArgumentException)
{
    Console.Error.WriteLine($"Observer error ({ex.GetType().Name}): {ex.Message}");
    return 2;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WatchHttpException or HttpRequestException)
{
    Console.Error.WriteLine($"Observer I/O error ({ex.GetType().Name}): {ex.Message}");
    return 1;
}

static int RunExportWatch(string[] rest)
{
    int port = 18780, stride = 1;
    long? first = null, last = null;
    bool listOnly = false;
    string? initial = null, outPath = null, editorFile = null, resultsFile = null, staticDir = null;
    var sources = new List<string>();
    for (int i = 0; i < rest.Length; i++)
    {
        switch (rest[i])
        {
            case "--list": listOnly = true; break;
            case "--port": port = ParseIntArg(rest, ref i, "--port"); break;
            case "--source": sources.Add(NeedVal(rest, ref i, "--source")); break;
            case "--first": first = ParseLongArg(rest, ref i, "--first"); break;
            case "--last": last = ParseLongArg(rest, ref i, "--last"); break;
            case "--stride": stride = ParseIntArg(rest, ref i, "--stride"); break;
            case "--initial": initial = NeedVal(rest, ref i, "--initial"); break;
            case "--out": outPath = NeedVal(rest, ref i, "--out"); break;
            case "--editor-file": editorFile = NeedVal(rest, ref i, "--editor-file"); break;
            case "--results-file": resultsFile = NeedVal(rest, ref i, "--results-file"); break;
            case "--static-dir": staticDir = NeedVal(rest, ref i, "--static-dir"); break;
            default: throw new InvalidDataException("Unknown export-watch flag: " + rest[i]);
        }
    }
    ObserverJson.Require(port is >= 1 and <= 65535 && stride > 0, "Invalid port or stride.");
    using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(30) };
    JsonNode Fetch(string kind, Dictionary<string, string?> query)
    {
        string qs = string.Join("&", query.Where(kv => !string.IsNullOrEmpty(kv.Value))
            .Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value!)));
        string url = qs.Length > 0 ? $"api/watch/{kind}?{qs}" : $"api/watch/{kind}";
        using HttpResponseMessage resp = http.GetAsync(url).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
            throw new WatchHttpException((int)resp.StatusCode, $"HTTP {(int)resp.StatusCode} on {kind}");
        string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        return JsonNode.Parse(body) ?? throw new InvalidDataException("Empty watch response for " + kind);
    }
    JsonObject catalog = Fetch("catalog", new()) as JsonObject ?? throw new InvalidDataException("Expected catalog object.");
    var matches = (ObserverJson.GetArr(catalog, "matches") ?? throw new InvalidDataException("Expected matches array."))
        .OfType<JsonObject>().ToDictionary(m => ObserverJson.GetStrOrNull(m, "id") ?? string.Empty, StringComparer.Ordinal);
    if (listOnly)
    {
        foreach (var kv in matches)
        {
            string dt = ObserverJson.GetStrOrNull(kv.Value, "date") ?? string.Empty;
            string dtShort = dt.Length > 16 ? dt.Substring(0, 16) : dt;
            Console.WriteLine($"{kv.Key} {dtShort} {ObserverJson.GetStrOrNull(kv.Value, "title")} {kv.Value["first"]} {kv.Value["last"]}");
        }
        return 0;
    }
    ObserverJson.Require(!string.IsNullOrWhiteSpace(outPath) && sources.Count > 0, "Expected --out and at least one --source.");
    string fullOut = Path.GetFullPath(outPath!);
    ObserverJson.Require(!File.Exists(fullOut), "Refusing to overwrite existing output file.");
    var selected = sources.Select(id => matches.TryGetValue(id, out JsonObject? m) ? m : throw new InvalidDataException("Unknown source: " + id)).ToList();
    string resolvedStatic = !string.IsNullOrWhiteSpace(staticDir) ? Path.GetFullPath(staticDir!) : FindDefaultStaticDir();
    JsonObject data = ExportWatchPacker.Build(selected, Fetch, first, last, stride, initial);
    if (!string.IsNullOrEmpty(editorFile)) data["editorFile"] = editorFile;
    if (!string.IsNullOrEmpty(resultsFile)) data["resultsFile"] = resultsFile;
    string html = ExportWatchPacker.Render(data, resolvedStatic);
    File.WriteAllText(fullOut, html, ObserverJson.Utf8NoBom);
    Console.WriteLine($"Exported {selected.Count} match(es) to {fullOut}");
    return 0;
}

static int RunRecordWatch(string[] rest)
{
    bool live = false;
    string? archive = null, runDir = null, title = null, outDir = null;
    int maxMb = 512, samples = 180, seconds = 3600, interval = 15;
    for (int i = 0; i < rest.Length; i++)
    {
        switch (rest[i])
        {
            case "--live": live = true; break;
            case "--archive": archive = NeedVal(rest, ref i, "--archive"); break;
            case "--run": runDir = NeedVal(rest, ref i, "--run"); break;
            case "--title": title = NeedVal(rest, ref i, "--title"); break;
            case "--out": outDir = NeedVal(rest, ref i, "--out"); break;
            case "--max-mb": maxMb = ParseIntArg(rest, ref i, "--max-mb"); break;
            case "--samples": samples = ParseIntArg(rest, ref i, "--samples"); break;
            case "--seconds": seconds = ParseIntArg(rest, ref i, "--seconds"); break;
            case "--interval": interval = ParseIntArg(rest, ref i, "--interval"); break;
            default: throw new InvalidDataException("Unknown record-watch flag: " + rest[i]);
        }
    }
    ObserverJson.Require(live != !string.IsNullOrWhiteSpace(archive), "Specify exactly one of --live or --archive.");
    ObserverJson.Require(!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(outDir), "Expected --title and --out.");
    ObserverJson.Require(maxMb > 0 && samples > 0 && seconds > 0 && interval > 0, "Expected positive limits.");
    if (live)
    {
        Console.Error.WriteLine("record-watch --live polling requires an active loopback bridge recorder; use --archive for offline conversion.");
        return 2;
    }
    var lib = new RecordWatchLibrary.Library(Path.GetFullPath(outDir!), title!, maxMb, runDir != null ? Path.GetFullPath(runDir) : null);
    RecordWatchLibrary.Convert(lib, Path.GetFullPath(archive!));
    lib.Link(save: true);
    Console.WriteLine($"Recorded {lib.SampleCount} samples, {lib.WrittenBytes} bytes -> {lib.Root}");
    return 0;
}

static int RunCaseRecording(string[] rest)
{
    if (rest.Length > 0 && (rest[0] == "--match" || rest[0] == "--run-for-case"))
        return CaseRecordingPort.RunCli(rest);
    string? casePath = null, runsDir = null;
    int limit = 120;
    for (int i = 0; i < rest.Length; i++)
    {
        switch (rest[i])
        {
            case "--case": casePath = NeedVal(rest, ref i, "--case"); break;
            case "--runs": runsDir = NeedVal(rest, ref i, "--runs"); break;
            case "--bank": _ = NeedVal(rest, ref i, "--bank"); break;
            case "--limit": limit = ParseIntArg(rest, ref i, "--limit"); break;
            default: throw new InvalidDataException("Unknown case-recording flag: " + rest[i]);
        }
    }
    ObserverJson.Require(!string.IsNullOrWhiteSpace(casePath) && !string.IsNullOrWhiteSpace(runsDir) && limit > 0,
        "Expected --case, --runs, and positive --limit.");
    JsonObject doc = ObserverJson.ReadObject(Path.GetFullPath(casePath!));
    ObserverJson.Require(ObserverJson.GetBoolOrFalse(doc, "ConditionsMet"), "Verified case required.");
    string? matched = CaseRecordingPort.RunForCase(Path.GetFullPath(runsDir!), doc);
    if (matched == null)
    {
        Console.Error.WriteLine("No unique matching trial run found.");
        return 1;
    }
    Console.WriteLine($"MatchedRunDir={matched}");
    Console.Error.WriteLine("case-recording live bridge polling is not enabled on CLI; run matched verification succeeded without contacting the bridge.");
    return 2;
}

static int RunChronicle(string[] rest)
{
    if (rest.Length > 0 && (rest[0] == "--identity" || rest[0] == "--metric"))
        return ChroniclePort.RunCli(rest);
    string? samples = null, entry = null, outDir = null, title = null;
    long? first = null, last = null;
    for (int i = 0; i < rest.Length; i++)
    {
        switch (rest[i])
        {
            case "--samples": samples = NeedVal(rest, ref i, "--samples"); break;
            case "--entry": entry = NeedVal(rest, ref i, "--entry"); break;
            case "--out": outDir = NeedVal(rest, ref i, "--out"); break;
            case "--title": title = NeedVal(rest, ref i, "--title"); break;
            case "--first": first = ParseLongArg(rest, ref i, "--first"); break;
            case "--last": last = ParseLongArg(rest, ref i, "--last"); break;
            default: throw new InvalidDataException("Unknown chronicle flag: " + rest[i]);
        }
    }
    if (!first.HasValue || !last.HasValue)
        throw new InvalidDataException("Expected --first and --last.");
    long firstTurn = first.Value, lastTurn = last.Value;
    ObserverJson.Require(!string.IsNullOrWhiteSpace(samples) && !string.IsNullOrWhiteSpace(entry) &&
        !string.IsNullOrWhiteSpace(outDir) && !string.IsNullOrWhiteSpace(title) &&
        firstTurn > 0 && firstTurn <= lastTurn && lastTurn - firstTurn < 10000,
        "Expected --samples, --entry, --out, --title, and valid --first/--last.");
    string fullOut = Path.GetFullPath(outDir!);
    ObserverJson.Require(!Directory.Exists(fullOut) && !File.Exists(fullOut), "Refusing existing chronicle output path.");
    string opPath = Path.Combine(Path.GetFullPath(entry!), "turns", $"turn_{firstTurn:D4}", "operator.json");
    JsonObject identity = ChroniclePort.Identity(ObserverJson.ReadObject(opPath));
    Console.WriteLine($"ValidatedOpeningTurn={identity["Turn"]} Seats={identity["NumberOfMajorEmpires"]}");
    Console.Error.WriteLine("chronicle multi-turn assembly is not yet exposed on ChroniclePort; no output written.");
    return 2;
}

static string NeedVal(string[] rest, ref int i, string flag)
{
    if (i + 1 >= rest.Length) throw new InvalidDataException("Missing value for " + flag);
    return rest[++i];
}

static int ParseIntArg(string[] rest, ref int i, string flag) =>
    int.TryParse(NeedVal(rest, ref i, flag), NumberStyles.None, CultureInfo.InvariantCulture, out int v)
        ? v : throw new InvalidDataException("Expected integer for " + flag);

static long ParseLongArg(string[] rest, ref int i, string flag) =>
    long.TryParse(NeedVal(rest, ref i, flag), NumberStyles.None, CultureInfo.InvariantCulture, out long v)
        ? v : throw new InvalidDataException("Expected integer for " + flag);

static string FindDefaultStaticDir()
{
    foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
    {
        string? cur = start;
        while (!string.IsNullOrEmpty(cur))
        {
            string candidate = Path.Combine(cur, "src", "HumankindArena.WebDashboard", "wwwroot");
            if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
            cur = Path.GetDirectoryName(cur);
        }
    }
    throw new InvalidDataException("Could not locate WebDashboard wwwroot static directory.");
}
