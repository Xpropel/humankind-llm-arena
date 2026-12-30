using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

public static partial class ScenarioCliDispatch
{
    private static readonly Regex WatchFileRegex = new(@"\A[\w .()-]+\.html\z", RegexOptions.CultureInvariant);

    private static int RunConsole(string[] args, string repoRoot, byte[]? stdinOverride = null)
    {
        if (args.Length == 0) { Console.Error.WriteLine("Missing console operation."); return 2; }
        string op = args[0];
        string? caseId = null;
        string library = Path.Combine(Path.GetDirectoryName(repoRoot) ?? repoRoot, "HumankindScenarioBank", "LateGame-0617");
        bool noReplay = false;
        int? seconds = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--library" && i + 1 < args.Length) library = args[++i];
            else if (args[i] == "--no-replay") noReplay = true;
            else if (args[i] == "--seconds" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out int s)) throw new InvalidDataException("Invalid --seconds value.");
                seconds = s;
            }
            else if (args[i].StartsWith("--", StringComparison.Ordinal))
                throw new InvalidDataException("Unknown console option: " + args[i]);
            else if (caseId == null) caseId = args[i];
            else throw new InvalidDataException("Unexpected extra argument: " + args[i]);
        }

        ConsolePort.CheckOperationArgs(op, caseId, noReplay, seconds);
        string fullLibrary = Path.GetFullPath(library);
        if (!Directory.Exists(fullLibrary))
            throw new InvalidDataException("Install the private scenario bank first");

        if (op is "validate" or "import")
        {
            byte[] raw = stdinOverride ?? ReadBoundedStdin(ConsolePort.MaxPlanBytes + 1);
            JsonObject plan = ConsolePort.ReadPlan(raw, fullLibrary);
            JsonObject players = ScenarioJson.GetObj(plan, "Players") ?? new JsonObject();
            Console.WriteLine($"Turn {plan["SourceTurn"]} -> {plan["TargetTurn"]} Player seats {players["Seats"]?.ToJsonString(ScenarioJson.CompactJson)} turns {players["Turns"]}");
            if (op == "import")
            {
                string store = Path.Combine(fullLibrary, "experiments");
                Directory.CreateDirectory(store);
                ScenarioJson.NoSymlink(store);
                string identity = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                string dst = Path.Combine(store, identity);
                Directory.CreateDirectory(dst);
                File.WriteAllBytes(Path.Combine(dst, "plan.json"), raw);
                File.WriteAllText(Path.Combine(dst, "sha256.txt"), ScenarioJson.Sha256HexLower(raw), ScenarioJson.Utf8NoBom);
                Console.WriteLine("CaseId=" + identity);
            }
            return 0;
        }

        var (_, loadedPlan, reportFile, reportDoc) = ConsolePort.Lookup(fullLibrary, caseId!);
        JsonObject loadedPlayers = ScenarioJson.GetObj(loadedPlan, "Players") ?? new JsonObject();
        Console.WriteLine($"Case {caseId} T{loadedPlan["TargetTurn"]} seats {loadedPlayers["Seats"]?.ToJsonString(ScenarioJson.CompactJson)}");
        string runsDir = Path.Combine(repoRoot, "runs");

        if (op == "status")
        {
            string reportState = reportDoc == null
                ? "No preparation report"
                : (ScenarioJson.GetBoolOrFalse(reportDoc, "ConditionsMet") ? "Opening report accepted" : "No verified handoff");
            Console.WriteLine(reportState);
            if (reportFile != null && reportDoc != null)
            {
                Console.WriteLine("Report " + Path.GetFileName(reportFile));
                try
                {
                    var (_, stage) = FindTrial(reportDoc, runsDir);
                    if (!string.IsNullOrEmpty(stage))
                        Console.WriteLine("Model run " + stage);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or UnauthorizedAccessException)
                {
                    Console.WriteLine("Model run status not confirmed.");
                }
            }
            Console.WriteLine("This case is offline. No live game connected.");
            return 0;
        }

        if (op == "prepare")
        {
            if (reportFile != null)
                throw new InvalidDataException("There is already a preparation report. Import a new copy to prepare again");
            Console.Error.WriteLine($"Console live action 'prepare' {LiveRunnerRequiredSuffix}");
            return 2;
        }

        if (reportDoc == null)
            throw new InvalidDataException("Prepare this case before selecting that action");

        if (op == "summary")
        {
            var (folder, state) = FindTrial(reportDoc, runsDir);
            if (folder == null || state is "Running" or "Unconfirmed")
                throw new InvalidDataException("A finished or paused run is required");
            JsonObject data = AuditPort.Summarize(folder, officialFlash: true);
            if (!ScenarioJson.SameJson(data["Fingerprint"], reportDoc["Fingerprint"]) ||
                !ScenarioJson.SameJson(data["StartTurn"], reportDoc["Turn"]))
                throw new InvalidDataException("Different trial summary");
            string status = ScenarioJson.GetStrOrNull(data, "Status") ?? "Unconfirmed";
            Console.WriteLine($"Trial {status} completed turns {data["TurnsCompleted"]}");
            foreach (JsonObject row in (ScenarioJson.GetArr(data, "PlayerTurns") ?? new JsonArray()).OfType<JsonObject>())
            {
                Console.WriteLine($"T{row["Turn"]} E{row["Seat"]} calls {row["Calls"]} tools {row["Tools"]} confirmed changes {row["VerifiedChanges"]} pending {row["Pending"]} failed {row["Failures"]}.");
            }
            JsonObject totals = ScenarioJson.GetObj(data, "Totals") ?? new JsonObject();
            Console.WriteLine($"Tokens, input {totals["PromptTokens"]} including cached {totals["CachedTokens"]} output {totals["OutputTokens"]}");
            long providerErrors = ScenarioJson.IsExactInt(totals["ProviderErrors"], out long pe) ? pe : 1L;
            return status == "Completed" && providerErrors == 0 ? 0 : 1;
        }

        Console.Error.WriteLine($"Console live action '{op}' {LiveRunnerRequiredSuffix}");
        return 2;
    }

    private static byte[] ReadBoundedStdin(int maxBytes)
    {
        using Stream stdin = Console.OpenStandardInput();
        var buf = new byte[maxBytes];
        int total = 0;
        while (total < buf.Length)
        {
            int n = stdin.Read(buf, total, buf.Length - total);
            if (n == 0) break;
            total += n;
        }
        if (total == 0) return Array.Empty<byte>();
        if (total == buf.Length) return buf;
        var exact = new byte[total];
        Array.Copy(buf, exact, total);
        return exact;
    }

    private static (string? Folder, string State) FindTrial(JsonObject reportDoc, string runsDir)
    {
        if (!ScenarioJson.GetBoolOrFalse(reportDoc, "ConditionsMet") || !Directory.Exists(runsDir))
            return (null, string.Empty);
        string? gameId = ScenarioJson.GetStrOrNull(reportDoc, "GameId");
        string? loadId = ScenarioJson.GetStrOrNull(reportDoc, "LoadId");
        string? matched = null;
        string matchedState = string.Empty;
        foreach (string dir in Directory.EnumerateDirectories(runsDir).OrderBy(p => p, StringComparer.Ordinal))
        {
            string manifestPath = Path.Combine(dir, "match_manifest.json");
            if (!File.Exists(manifestPath)) continue;
            ScenarioJson.NoSymlink(manifestPath);
            JsonObject m = SharedManifestPort.ReadManifest(manifestPath);
            if (ScenarioJson.GetStrOrNull(m, "GameId") == gameId && ScenarioJson.GetStrOrNull(m, "LastLoadId") == loadId)
            {
                if (matched != null) throw new InvalidDataException("Multiple matching runs found for this case.");
                matchedState = ConsolePort.ValidateTrialManifest(m, reportDoc, Path.GetFileName(dir));
                matched = dir;
            }
        }
        return (matched, matchedState);
    }

    private static int RunPair(string[] args, string repoRoot)
    {
        string? first = null, second = null, outDir = null, criteria = null;
        string order = "AB";
        bool live = false, play = false, observe = false;
        int repeat = 1;
        var expects = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string tok = args[i];
            if (tok == "--first" && i + 1 < args.Length) first = args[++i];
            else if (tok == "--second" && i + 1 < args.Length) second = args[++i];
            else if (tok == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (tok == "--criteria" && i + 1 < args.Length) criteria = args[++i];
            else if (tok == "--expect" && i + 1 < args.Length) expects.Add(args[++i]);
            else if (tok == "--order" && i + 1 < args.Length)
            {
                order = args[++i];
                if (order is not ("AB" or "BA"))
                    throw new ArgParseException("--order must be AB or BA.");
            }
            else if (tok == "--repeat" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out repeat))
                    throw new ArgParseException("Invalid --repeat value.");
            }
            else if (tok == "--live") live = true;
            else if (tok == "--play") play = true;
            else if (tok == "--observe") observe = true;
            else if (tok == "--paid")
                throw new ArgParseException("Unknown run-pair argument: --paid (use --play with --live for paid checks).");
            else if (tok.StartsWith("--", StringComparison.Ordinal))
                throw new ArgParseException("Unknown run-pair argument: " + tok);
            else if (first == null) first = tok;
            else if (second == null) second = tok;
            else throw new ArgParseException("Unexpected extra run-pair argument: " + tok);
        }

        RunPairPort.ValidateFlagCombination(live, play, observe, !string.IsNullOrEmpty(outDir), !string.IsNullOrEmpty(criteria), expects.Count, repeat);
        if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
            throw new ArgParseException("Supply both <first> and <second> plan paths.");

        JsonObject? review = null;
        if (!string.IsNullOrEmpty(criteria))
        {
            review = ScenarioJson.ReadStrictObject(Path.GetFullPath(criteria), rejectDuplicateKeys: true);
            expects = ReviewPairPort.Criteria(review).ToList();
        }

        string fullFirst = Path.GetFullPath(first);
        string fullSecond = Path.GetFullPath(second);
        var checkedPlans = RunPairPort.Inputs(fullFirst, fullSecond, expects, play);
        if (review != null)
        {
            checkedPlans = ReviewPairPort.Pin(checkedPlans, review);
            if (play)
            {
                string compPath = Path.Combine(Path.GetDirectoryName(fullFirst)!, "comparison.json");
                JsonObject design = ScenarioJson.ReadStrictObject(compPath, rejectDuplicateKeys: true);
                if (ReviewPairPort.Signature(design["Changes"]) != ScenarioJson.GetStrOrNull(review, "ValuesHash"))
                    throw new InvalidDataException("Different reviewed measurements");
            }
        }

        JsonObject planA = checkedPlans["A"];
        Console.WriteLine($"T {planA["SourceTurn"]} to {planA["TargetTurn"]} players {planA["Players"]?.ToJsonString(ScenarioJson.CompactJson)} pairs {repeat}");
        if (play)
            Console.WriteLine($"Paid Flash runs {repeat * 2} with maximum thinking and output. Keep all archives private.");
        if (live)
        {
            Console.Error.WriteLine($"run-pair --live {LiveRunnerRequiredSuffix}");
            return 2;
        }
        Console.WriteLine("Offline source and plan comparison only. No files written. Use --live --out DIR to check actual openings.");
        return 0;
    }

    private static int RunSweep(string[] args, string repoRoot)
    {
        string? saves = null, entry = null, turnsSpec = null, watch = null;
        string prefix = "auto-save ";
        int seats = 4, batch = 10;
        bool live = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--saves" when i + 1 < args.Length: saves = args[++i]; break;
                case "--entry" when i + 1 < args.Length: entry = args[++i]; break;
                case "--turns" when i + 1 < args.Length: turnsSpec = args[++i]; break;
                case "--watch" when i + 1 < args.Length: watch = args[++i]; break;
                case "--prefix" when i + 1 < args.Length: prefix = args[++i]; break;
                case "--seats" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out seats) || seats < 2 || seats > 10)
                        throw new ArgParseException("Seats must be 2..10.");
                    break;
                case "--batch" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out batch) || batch <= 0)
                        throw new ArgParseException("Use a positive batch size");
                    break;
                case "--live": live = true; break;
                default: throw new ArgParseException("Unknown sweep argument: " + args[i]);
            }
        }
        if (string.IsNullOrEmpty(saves) || string.IsNullOrEmpty(entry) || string.IsNullOrEmpty(turnsSpec))
            throw new ArgParseException("Supply --saves, --entry, and --turns.");

        string fullSaves = Path.GetFullPath(saves);
        string fullEntry = Path.GetFullPath(entry);
        string? fullWatch = watch != null ? Path.GetFullPath(watch) : null;
        if (string.Equals(fullSaves, fullEntry, StringComparison.Ordinal) ||
            (fullWatch != null && (string.Equals(fullWatch, fullSaves, StringComparison.Ordinal) ||
                                   string.Equals(fullWatch, fullEntry, StringComparison.Ordinal))))
            throw new InvalidDataException("Use separate source, entry and recording directories.");

        var wanted = CalibratePort.ParseTurns(turnsSpec);
        var found = CalibratePort.Inventory(fullSaves, prefix, wanted);
        var jobs = SweepPort.PlanJobs(found, fullEntry, fullWatch, seats, TryLoadCurrentBuild(repoRoot));
        Console.WriteLine($"Requested {found.Count} already verified {found.Count - jobs.Count} new {jobs.Count} (batch={batch}, exe={SweepPort.ResolveGameExe()})");
        if (live)
            throw new InvalidOperationException($"sweep --live {LiveRunnerRequiredSuffix}");
        Console.WriteLine("Inventory only. No game started.");
        return 0;
    }

    private static int RunCalibrate(string[] args, string repoRoot)
    {
        string? saves = null, entry = null, turnsSpec = null, watch = null;
        string prefix = "auto-save ";
        int seats = 4;
        int? limit = null;
        bool live = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--saves" when i + 1 < args.Length: saves = args[++i]; break;
                case "--entry" when i + 1 < args.Length: entry = args[++i]; break;
                case "--watch" when i + 1 < args.Length: watch = args[++i]; break;
                case "--turns" when i + 1 < args.Length: turnsSpec = args[++i]; break;
                case "--prefix" when i + 1 < args.Length: prefix = args[++i]; break;
                case "--seats" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out seats) || seats < 2 || seats > 10)
                        throw new ArgParseException("Seats must be 2..10.");
                    break;
                case "--limit" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out int lim) || lim < 1)
                        throw new ArgParseException("--limit must be positive.");
                    limit = lim;
                    break;
                case "--live": live = true; break;
                case "--retry-start":
                case "--keep-imports": break;
                default: throw new ArgParseException("Unknown calibrate argument: " + args[i]);
            }
        }
        if (string.IsNullOrEmpty(saves) || string.IsNullOrEmpty(entry))
            throw new ArgParseException("Supply --saves and --entry.");

        ISet<int>? wanted = turnsSpec != null ? CalibratePort.ParseTurns(turnsSpec) : null;
        var found = CalibratePort.Inventory(Path.GetFullPath(saves), prefix, wanted);
        string? fullWatch = live && watch != null ? Path.GetFullPath(watch) : null;
        var jobs = SweepPort.PlanJobs(found, Path.GetFullPath(entry), fullWatch, seats, TryLoadCurrentBuild(repoRoot));
        int pending = limit.HasValue ? Math.Min(jobs.Count, limit.Value) : jobs.Count;
        Console.WriteLine($"{found.Count} solo saves, {found.Count - jobs.Count} already verified. New this batch {pending}.");
        if (live)
            throw new InvalidOperationException($"calibrate --live {LiveRunnerRequiredSuffix}");
        return 0;
    }

    private static int RunStudio(string[] args, string repoRoot)
    {
        string? indexPath = null, outPath = null, presets = null, watchFile = null;
        string name = "Original";
        var branches = new List<(string Label, string IndexPath)>();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--index" when i + 1 < args.Length: indexPath = args[++i]; break;
                case "--out" when i + 1 < args.Length: outPath = args[++i]; break;
                case "--presets" when i + 1 < args.Length: presets = args[++i]; break;
                case "--name" when i + 1 < args.Length: name = args[++i]; break;
                case "--watch-file" when i + 1 < args.Length: watchFile = args[++i]; break;
                case "--branch" when i + 2 < args.Length:
                    branches.Add((args[++i], args[++i]));
                    break;
                default: throw new InvalidDataException("Unknown studio argument: " + args[i]);
            }
        }
        if (string.IsNullOrEmpty(indexPath) || string.IsNullOrEmpty(outPath))
            throw new InvalidDataException("Supply --index and --out.");

        JsonObject data = StudioPort.Prepare(Path.GetFullPath(indexPath), presets != null ? Path.GetFullPath(presets) : null);
        data["name"] = name;
        var branchArr = new JsonArray();
        var labels = new HashSet<string>(StringComparer.Ordinal) { name };
        var timelines = new List<JsonObject> { data };
        foreach (var (title, branchIdx) in branches)
        {
            if (string.IsNullOrWhiteSpace(title) || !labels.Add(title))
                throw new InvalidDataException("give each timeline a distinct name");
            string fullBranch = Path.GetFullPath(branchIdx);
            string branchPresets = Path.Combine(Path.GetDirectoryName(fullBranch)!, "presets");
            JsonObject item = StudioPort.Prepare(fullBranch, branchPresets);
            item["name"] = title;
            branchArr.Add(item);
            timelines.Add(item);
        }
        data["branches"] = branchArr;

        if (!string.IsNullOrEmpty(watchFile))
        {
            bool allSeries = timelines.All(t => !string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(t, "seriesKey")));
            if (!WatchFileRegex.IsMatch(watchFile) || !allSeries)
                throw new InvalidDataException("Link a local filename and verified timelines only");
            data["watchFile"] = watchFile;
        }

        string html = StudioPort.CompilePage(data, Path.Combine(repoRoot, "tools", "ScenarioBank"));
        using (var fs = new FileStream(Path.GetFullPath(outPath), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = ScenarioJson.Utf8NoBom.GetBytes(html);
            fs.Write(bytes, 0, bytes.Length);
        }
        Console.WriteLine($"Offline editor {outPath} observations {data["rows"]!.AsArray().Count} presets {data["presets"]!.AsArray().Count}");
        return 0;
    }

    private static int RunCrossover(string[] args, string repoRoot)
    {
        if (args.Length == 0) throw new InvalidDataException("Supply crossover subcommand: prepare or compare.");
        string sub = args[0];
        if (sub == "prepare")
            return RunCrossoverPrepare(args, repoRoot);
        if (sub != "compare")
            throw new InvalidDataException("Unknown crossover subcommand: " + sub);

        string? manifestPath = null, outPath = null;
        var runs = new List<string>();
        bool decisionsOnly = false;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--manifest" && i + 1 < args.Length) manifestPath = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
            else if (args[i] == "--decisions-only") decisionsOnly = true;
            else if (!args[i].StartsWith("--", StringComparison.Ordinal)) runs.Add(args[i]);
            else throw new InvalidDataException("Unknown crossover argument: " + args[i]);
        }
        if (string.IsNullOrEmpty(outPath)) throw new InvalidDataException("Supply --out for crossover.");
        if (runs.Count < 2) throw new InvalidDataException("Provide at least two arm directories.");
        string[] fullRuns = runs.Select(Path.GetFullPath).ToArray();
        string? fullManifest = manifestPath != null ? Path.GetFullPath(manifestPath) : null;
        JsonObject comparison = CrossoverPort.CompareArms(fullRuns, repoRoot, decisionsOnly, fullManifest);
        ScenarioJson.WriteJsonNew(Path.GetFullPath(outPath), comparison);
        Console.WriteLine($"Verified opening and model swap {comparison["Checks"]?.ToJsonString(ScenarioJson.CompactJson)}");
        if (decisionsOnly) { Console.WriteLine($"Decision trace only. Outcomes excluded for all arms. {comparison["ReachedStop"]?.ToJsonString(ScenarioJson.CompactJson)}"); return 0; }
        if (!ScenarioJson.GetBoolOrFalse(comparison, "StrictSet")) { Console.WriteLine("Exploratory only. Check inputs, current build, request and seat receipts, interruptions and gates."); return 1; }
        return 0;
    }

    private static int RunCrossoverPrepare(string[] args, string repoRoot)
    {
        string? report = null, manifestPath = null, saves = null, outDir = null;
        var swapSeats = new List<int>();
        var qwenSeats = new List<int>();
        var seats = new List<int>();
        for (int i = 1; i < args.Length; i++)
        {
            string tok = args[i];
            if (tok == "--manifest" && i + 1 < args.Length) manifestPath = args[++i];
            else if (tok == "--saves" && i + 1 < args.Length) saves = args[++i];
            else if (tok == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (tok == "--swap-seats") i = ReadIntList(args, i, swapSeats);
            else if (tok == "--qwen-seats") i = ReadIntList(args, i, qwenSeats);
            else if (tok == "--seats") i = ReadIntList(args, i, seats);
            else if (tok.StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown crossover prepare argument: " + tok);
            else if (report == null) report = tok;
            else throw new InvalidDataException("Unexpected crossover prepare argument: " + tok);
        }
        if (string.IsNullOrEmpty(report) || string.IsNullOrEmpty(outDir))
            throw new InvalidDataException("Supply <report> and --out for crossover prepare.");
        List<int> chosenSwap = swapSeats.Count > 0 ? swapSeats : qwenSeats;
        string fullReport = Path.GetFullPath(report);
        string? fullSaves = !string.IsNullOrEmpty(saves) ? Path.GetFullPath(saves) : null;
        string fullOut = Path.GetFullPath(outDir);
        Dictionary<string, Dictionary<int, string>> assignment;
        if (!string.IsNullOrEmpty(manifestPath))
            assignment = CrossoverPort.PrepareExperiment(fullReport, fullSaves, fullOut, Path.GetFullPath(manifestPath), repoRoot, seats.Count > 0 ? seats : null, chosenSwap.Count > 0 ? chosenSwap : null);
        else if (chosenSwap.Count > 0)
            assignment = CrossoverPort.Prepare(fullReport, fullSaves, fullOut, chosenSwap, repoRoot);
        else
            throw new InvalidDataException("Provide --swap-seats, --qwen-seats, or --manifest");
        var assignObj = new JsonObject();
        foreach (var arm in assignment)
        {
            var seatObj = new JsonObject();
            foreach (var kv in arm.Value) seatObj[kv.Key.ToString()] = kv.Value;
            assignObj[arm.Key] = seatObj;
        }
        Console.WriteLine("Model assignments " + assignObj.ToJsonString(ScenarioJson.CompactJson));
        return 0;
    }

    private static int ReadIntList(string[] args, int flagIndex, List<int> target)
    {
        int i = flagIndex;
        while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            if (!int.TryParse(args[++i], out int val))
                throw new InvalidDataException("Invalid integer seat argument: " + args[i]);
            target.Add(val);
        }
        return i;
    }
}
