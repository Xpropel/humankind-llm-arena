using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static partial class Program
{
    private static async Task<int> CmdVerifyFowAsync(HttpClient http)
    {
        GameOverviewDto? overview = JsonSerializer.Deserialize<GameOverviewDto>(await http.GetStringAsync("/api/v1/game/overview?fresh=true"), JsonReadOptions);
        if (overview == null || !overview.IsInGame || overview.MajorEmpires.Count < 2)
        {
            Console.Error.WriteLine("Need an active game with at least 2 major empires to verify Fog-of-War isolation.");
            return 1;
        }
        Dictionary<int, HashSet<int>> sets = new Dictionary<int, HashSet<int>>();
        foreach (EmpireSummaryDto e in overview.MajorEmpires)
        {
            EmpireCompleteHumanView? view = JsonSerializer.Deserialize<EmpireCompleteHumanView>(await http.GetStringAsync($"/api/v1/empires/{e.EmpireIndex}/human-view?includeHexes=true"), JsonReadOptions);
            if (view == null) continue;
            HashSet<int> exploredSet = view.Map.ExploredHexTiles.Select((HexTileCompleteState h) => h.TileIndex).ToHashSet();
            sets[e.EmpireIndex] = exploredSet;
            bool leakDetected = view.Map.ExploredHexTiles.Any((HexTileCompleteState h) => h.VisibilityState == "Unexplored");
            Console.WriteLine($"Empire #{e.EmpireIndex} ({e.EmpireName}): ExploredHexes={exploredSet.Count}/{view.Map.TotalWorldTiles}, VisibleForeignArmies={view.Military.VisibleForeignArmyCount}, UnexploredLeak={leakDetected}");
            if (leakDetected)
            {
                Console.Error.WriteLine($"[FOW FAIL] Empire #{e.EmpireIndex} received an Unexplored tile!");
                return 2;
            }
        }
        KeyValuePair<int, HashSet<int>> first = sets.First();
        bool anyDifferent = sets.Skip(1).Any<KeyValuePair<int, HashSet<int>>>((KeyValuePair<int, HashSet<int>> kv) => !kv.Value.SetEquals(first.Value));
        Console.WriteLine("Cross-Empire FoW Distinctness Check: " + (anyDifferent ? "PASS (distinct explored masks)" : "WARN (all empires have identical map exploration — expected only if full map explored)"));
        return 0;
    }

    private static int CmdManual(string[] opts)
    {
        ManualRepository manualRepository = new ManualRepository();
        if (opts.Length == 0 || opts[0].Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            List<ManualChapterSummaryDto> list = manualRepository.ListChapters();
            Console.WriteLine($"[OBJECTIVE RULES MANUAL] Dir={manualRepository.ManualsDir} ({list.Count} chapters)");
            Console.WriteLine($"{"TopicId",-42} {"Tier",-5} {"Chars",-7} {"~Tokens",-8} Title");
            int num = 0;
            foreach (ManualChapterSummaryDto item in list)
            {
                num += item.EstimatedTokens;
                Console.WriteLine($"{item.TopicId,-42} T{item.Tier,-4} {item.CharCount,-7} {item.EstimatedTokens,-8} {item.Title}");
            }
            Console.WriteLine($"Total across all chapters: ~{num} tokens (Tier 1 always-loaded charter: ~{list.Where((ManualChapterSummaryDto c) => c.Tier == 1).Sum((ManualChapterSummaryDto c) => c.EstimatedTokens)} tokens)");
            return 0;
        }
        if (opts[0].Equals("read", StringComparison.OrdinalIgnoreCase) && opts.Length >= 2)
        {
            ManualChapterDto? manualChapterDto = manualRepository.ReadChapter(opts[1]);
            if (manualChapterDto == null)
            {
                Console.Error.WriteLine($"Manual topic '{opts[1]}' not found in {manualRepository.ManualsDir}.");
                return 1;
            }
            Console.WriteLine($"=== {manualChapterDto.Summary.TopicId} (Tier {manualChapterDto.Summary.Tier}, ~{manualChapterDto.Summary.EstimatedTokens} tokens) ===");
            Console.WriteLine(manualChapterDto.MarkdownContent);
            return 0;
        }
        Console.Error.WriteLine("Usage: manual list | manual read <topicId>");
        return 1;
    }

    private static async Task<int> CmdBarrierAsync(HttpClient http, string[] opts)
    {
        if (opts.Length == 0 || opts[0].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            TurnBarrierStatusDto? dto = JsonSerializer.Deserialize<TurnBarrierStatusDto>(await http.GetStringAsync("/api/v1/turn-barrier/status"), JsonReadOptions);
            Console.WriteLine(JsonSerializer.Serialize(dto, JsonWriteOptions));
            return 0;
        }
        if (opts[0].Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            if (opts.Length == 1)
            {
                TurnBarrierConfigDto? cfg = JsonSerializer.Deserialize<TurnBarrierConfigDto>(await http.GetStringAsync("/api/v1/turn-barrier/config"), JsonReadOptions);
                Console.WriteLine(JsonSerializer.Serialize(cfg, JsonWriteOptions));
                return 0;
            }
            TurnBarrierConfigUpdateRequest req = new TurnBarrierConfigUpdateRequest();
            foreach (var (key,value) in NamedArguments(opts.Skip(1).ToArray()))
            {
                switch(key)
                {
                    case "--enable":req.Enabled=ParseBoolArg(value);break;
                    case "--hold":req.HoldTurnUntilLlmReady=ParseBoolArg(value);break;
                    case "--suppress-ai":req.SuppressNativeAiBrainOnLlmEmpires=ParseBoolArg(value);break;
                    case "--manual-battles":req.RequireManualBattles=ParseBoolArg(value);break;
                    case "--tactical":req.EnableTacticalBattles=ParseBoolArg(value);break;
                    case "--empires":
                        req.LlmControlledEmpireIndices=value.Split(',').Select(x=>
                            int.TryParse(x.Trim(),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int id)
                                ? id : throw new ArgumentException("Invalid empire index.")).ToList();
                        break;
                    default:throw new ArgumentException("Unknown barrier option. Battle delegation requires an explicit player order.");
                }
            }
            HttpResponseMessage resp = await http.PostAsync("/api/v1/turn-barrier/config", new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json"));
            string body = await resp.Content.ReadAsStringAsync();
            Console.WriteLine($"[TURN BARRIER {resp.StatusCode}] {body}");
            return (!resp.IsSuccessStatusCode) ? 1 : 0;
        }
        Console.Error.WriteLine("Usage: barrier status | barrier config [--enable on|off] [--empires 0,1,...] [--hold on|off] [--suppress-ai on|off] [--tactical on|off] [--manual-battles on|off]");
        return 1;
    }

    private static async Task<int> CmdTelegramAsync(HttpClient http, string[] opts)
    {
        static int Invalid(string reason)
        {
            Console.Error.WriteLine(reason);
            return 1;
        }
        if (opts.Length == 0 || opts[0].Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var query = new List<string>();
            int? viewer=null;
            int since=0;
            for (int j = 1; j < opts.Length; j += 2)
            {
                string key = opts[j];
                if (key is not ("--empire" or "--since-turn") || !keys.Add(key) || j + 1 == opts.Length ||
                    !int.TryParse(opts[j + 1],out int number) || number < 0)
                    return Invalid("Supply each telegram filter once with a non-negative number.");
                if (key=="--empire")viewer=number;else since=number;
                query.Add((key == "--empire" ? "empire=" : "sinceTurn=") + number);
            }
            string qs = query.Count == 0 ? "" : "?" + string.Join("&", query);
            var frame=await CurrentGame(http);
            if (frame.Turn is not int turn || frame.NumberOfMajorEmpires is not int roster ||
                roster<=0 || viewer>=roster || since>turn)return Invalid("Invalid current mailbox selection.");
            using var request=new HttpRequestMessage(HttpMethod.Get,"/api/v1/diplomacy/telegrams"+qs);
            request.Headers.Add("X-Arena-Session",frame.LoadId);
            request.Headers.Add("X-Arena-Game",frame.GameId);
            using var response=await http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var feed=TelegramWire.ReadFeed(await response.Content.ReadAsStringAsync());
            if (viewer is int seat)TelegramWire.RequireMailbox(feed,frame.GameId,frame.LoadId,turn,since,roster,seat);
            else TelegramWire.RequireObserver(feed,frame.GameId,frame.LoadId,turn,since,roster);
            Console.WriteLine(JsonSerializer.Serialize(feed, JsonWriteOptions));
            return 0;
        }
        if (opts[0].Equals("send", StringComparison.OrdinalIgnoreCase))
        {
            var req = new SendTelegramRequest();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < opts.Length; i += 2)
            {
                string key = opts[i];
                if (!keys.Add(key) || i + 1 == opts.Length)
                    return Invalid("Each telegram option requires one explicit value.");
                string value = opts[i + 1];
                switch (key)
                {
                    case "--from" when int.TryParse(value,out int sender) && sender >= 0:
                        req.SenderEmpireIndex = sender;
                        break;
                    case "--to" when value.Equals("all",StringComparison.OrdinalIgnoreCase):
                        req.RecipientEmpireIndex = -1;
                        break;
                    case "--to" when int.TryParse(value,out int recipient) && recipient >= 0:
                        req.RecipientEmpireIndex = recipient;
                        break;
                    case "--subject": req.Subject = value; break;
                    case "--msg": req.Message = value; break;
                    default: return Invalid("Invalid telegram option or seat. Use --to all for broadcast.");
                }
            }
            if (!keys.Contains("--from") || !keys.Contains("--to") || string.IsNullOrWhiteSpace(req.Message))
                return Invalid("Supply --from, --to and a nonempty --msg.");
            var frame=await CurrentGame(http);
            using var message=new HttpRequestMessage(HttpMethod.Post,"/api/v1/diplomacy/telegrams")
            {
                Content=new StringContent(JsonSerializer.Serialize(req),Encoding.UTF8,"application/json")
            };
            message.Headers.Add("X-Arena-Session",frame.LoadId);
            message.Headers.Add("X-Arena-Game",frame.GameId);
            if (frame.Turn is not int current || current<0)return Invalid("A current turn is required to send a telegram.");
            message.Headers.Add("X-Arena-Turn",current.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var resp=await http.SendAsync(message);
            object arg = (int)resp.StatusCode;
            Console.WriteLine($"[TELEGRAM {arg}] {await resp.Content.ReadAsStringAsync()}");
            return (!resp.IsSuccessStatusCode) ? 1 : 0;
        }
        Console.Error.WriteLine("Usage: telegram list [--empire N] [--since-turn T] | telegram send --from <idx> --to <idx|all> --subject <subj> --msg <text>");
        return 1;
    }

    private static async Task<int> CmdActAsync(HttpClient http, string[] opts)
    {
        if (opts.Length < 2 || !int.TryParse(opts[0], out var empireIdx))
        {
            Console.Error.WriteLine("Usage: act <empireIndex> --type <actionType> [--param k=v ...] [--expected-turn T] | act <empireIndex> --file <batch.json>");
            return 1;
        }
        string? filePath = null;
        for (int i = 1; i < opts.Length - 1; i++)
        {
            if (opts[i] == "--file")
            {
                filePath = opts[i + 1];
            }
        }
        GameActionBatchRequest batch;
        if (!string.IsNullOrEmpty(filePath))
        {
            batch = JsonSerializer.Deserialize<GameActionBatchRequest>(await File.ReadAllTextAsync(filePath, Encoding.UTF8), JsonReadOptions) ?? new GameActionBatchRequest();
        }
        else
        {
            string? actionType = null;
            int? expectedTurn = null;
            Dictionary<string, string> parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int j = 1; j < opts.Length; j++)
            {
                int et;
                if (opts[j] == "--type" && j + 1 < opts.Length)
                {
                    int num = j + 1;
                    j = num;
                    actionType = opts[num];
                }
                else if (opts[j] == "--expected-turn" && j + 1 < opts.Length && int.TryParse(opts[j + 1], out et))
                {
                    expectedTurn = et;
                    j++;
                }
                else if (opts[j] == "--param" && j + 1 < opts.Length)
                {
                    int num = j + 1;
                    j = num;
                    string kv = opts[num];
                    int eq = kv.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = kv.Substring(0, eq);
                        string text = kv;
                        num = eq + 1;
                        if (!parameters.TryAdd(key,text.Substring(num,text.Length-num)))throw new ArgumentException("Duplicate parameter.");
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(actionType))
            {
                Console.Error.WriteLine("Missing --type <actionType> or --file <batch.json>.");
                return 1;
            }
            batch = new GameActionBatchRequest
            {
                ExpectedTurn = expectedTurn,
                Commands = new List<GameActionCommandDto>
                {
                    new GameActionCommandDto
                    {
                        ActionId = "cli-1",
                        ActionType = actionType,
                        Parameters = parameters
                    }
                }
            };
        }
        var frame=await CurrentGame(http);
        if (batch.ExpectedTurn.HasValue && batch.ExpectedTurn!=frame.Turn)
            throw new ArgumentException("Expected turn no longer matches the game.");
        batch.ExpectedTurn=frame.Turn;
        http.DefaultRequestHeaders.Add("X-Arena-Session",frame.LoadId);
        http.DefaultRequestHeaders.Add("X-Arena-Game",frame.GameId);
        Stopwatch sw = Stopwatch.StartNew();
        HttpResponseMessage resp = await http.PostAsync($"/api/v1/empires/{empireIdx}/actions", new StringContent(JsonSerializer.Serialize(batch), Encoding.UTF8, "application/json"));
        string body = await resp.Content.ReadAsStringAsync();
        sw.Stop();
        Console.WriteLine($"[ACTION BATCH {resp.StatusCode}] RTT={sw.Elapsed.TotalMilliseconds:F2} ms");
        try
        {
            GameActionBatchResponse? parsed = JsonSerializer.Deserialize<GameActionBatchResponse>(body, JsonReadOptions);
            Console.WriteLine(JsonSerializer.Serialize(parsed, JsonWriteOptions));
        }
        catch
        {
            Console.WriteLine(body);
        }
        return (!resp.IsSuccessStatusCode) ? 1 : 0;
    }

    private static async Task<int> CmdPreviewPromptAsync(HttpClient http, string[] opts)
    {
        if (opts.Length == 0 || !int.TryParse(opts[0], out var empireIdx))
        {
            Console.Error.WriteLine("Usage: preview-prompt <empireIndex> [--out <file.md>] [--fresh] [--run-dir <runs/...>] [--match-max-turns N] [--end-game <name>] [--from-view <human_view.json[.gz]>]");
            return 1;
        }
        bool fresh = opts.Contains("--fresh");
        string? outPath = null;
        string? runDirectory = null;
        string? endGameConditions = null;
        string? fromViewPath = null;
        int matchMaxTurns = 0;
        for (int i = 1; i < opts.Length; i++)
        {
            switch (opts[i])
            {
                case "--out" when i + 1 < opts.Length:
                    outPath = opts[++i];
                    break;
                case "--run-dir" when i + 1 < opts.Length:
                    runDirectory = opts[++i];
                    break;
                case "--match-max-turns" when i + 1 < opts.Length:
                    int.TryParse(opts[++i], out matchMaxTurns);
                    break;
                case "--end-game" when i + 1 < opts.Length:
                    endGameConditions = opts[++i];
                    break;
                case "--from-view" when i + 1 < opts.Length:
                    fromViewPath = opts[++i];
                    break;
            }
        }

        EmpireCompleteHumanView? view;
        if (!string.IsNullOrWhiteSpace(fromViewPath))
        {
            // Batch 3 (P12): offline acceptance path — replay an archived/synthetic human_view.json(.gz) without a
            // running game, which is the only reliable way to validate long-game prompt budgets.
            string fullPath = Path.GetFullPath(fromViewPath);
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine($"--from-view file not found: {fullPath}");
                return 1;
            }
            view = await ReadHumanViewFileAsync(fullPath);
            if (view == null)
            {
                Console.Error.WriteLine($"Failed to deserialize EmpireCompleteHumanView from {fullPath}.");
                return 1;
            }
        }
        else
        {
            view = JsonSerializer.Deserialize<EmpireCompleteHumanView>(await http.GetStringAsync($"/api/v1/empires/{empireIdx}/human-view?includeHexes=false&fresh={fresh.ToString().ToLowerInvariant()}"), JsonReadOptions);
            if (view == null)
            {
                Console.Error.WriteLine("Failed to deserialize EmpireCompleteHumanView.");
                return 1;
            }
        }

        ManualRepository repo = new ManualRepository();
        var (promptMd, breakdown, report) = TurnPromptAssembler.AssembleWithReport(
            view, repo, previousTurnRejections: null, runDirectory: runDirectory,
            matchMaxTurns: matchMaxTurns, publicFameEraStars: null,
            endGameConditions: endGameConditions, excludedTools: null);
        Console.WriteLine($"[4-LAYER LLM TURN PROMPT PREVIEW] Empire #{breakdown.EmpireIndex} | Turn {breakdown.Turn}");
        Console.WriteLine($"  Layer 1 (Core Charter + Tier 2 Pointers): ~{breakdown.Layer1CharterTokens} tokens");
        Console.WriteLine($"  Layer 2 (P0/P1/P2 Complete Human View):   ~{breakdown.Layer2StateAndFeedTokens} tokens");
        Console.WriteLine($"  Layer 3 (Diplomatic Telegrams + Notes):   ~{breakdown.Layer3DiplomacyAndNotesTokens} tokens");
        Console.WriteLine($"  Layer 4 (Scratchpad + Action Reference):  ~{breakdown.Layer4MemoryAndActionsTokens} tokens");
        Console.WriteLine($"  TOTAL: {breakdown.TotalChars:N0} chars (~{breakdown.TotalEstimatedTokens:N0} tokens)");
        Console.WriteLine("  Recommended Tier 2 Chapters: " + string.Join(", ", breakdown.RecommendedTier2Topics));
        Console.WriteLine("  Per-section chars:");
        Console.WriteLine(report.FormatSectionTable());
        Console.WriteLine($"  USER PROMPT BUDGET: {report.TotalChars:N0} chars vs target <= {PromptBudget.TargetUserPromptChars:N0} => {(report.WithinTarget ? "PASS" : "FAIL")}" +
                          $" (headroom {PromptBudget.TargetUserPromptChars - report.TotalChars:N0}); soft guard {PromptBudget.SoftBudgetChars:N0}");
        Console.WriteLine($"  Guard level: {report.GuardLevel}" + (report.GuardDemotions.Count > 0
            ? $" | demotions: {string.Join("; ", report.GuardDemotions)}"
            : " | no demotions (natural verbosity)"));
        if (!string.IsNullOrWhiteSpace(runDirectory))
            Console.WriteLine($"  L4 notebook source: {Path.GetFullPath(runDirectory)}");
        if (!string.IsNullOrEmpty(outPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, promptMd, Encoding.UTF8);
            Console.WriteLine("Saved assembled 4-layer prompt to " + outPath);
        }
        return 0;
    }

    /// <summary>
    /// Reads a human_view JSON file (optionally gzip-compressed, detected by content magic) for the offline
    /// `preview-prompt --from-view` acceptance path.
    /// </summary>
    private static async Task<EmpireCompleteHumanView?> ReadHumanViewFileAsync(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path);
        bool isGzip = bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;
        if (!isGzip)
            return JsonSerializer.Deserialize<EmpireCompleteHumanView>(bytes, JsonReadOptions);
        using var compressed = new MemoryStream(bytes);
        using var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionMode.Decompress);
        using var decompressed = new MemoryStream();
        await gzip.CopyToAsync(decompressed);
        decompressed.Position = 0;
        return await JsonSerializer.DeserializeAsync<EmpireCompleteHumanView>(decompressed, JsonReadOptions);
    }

}
