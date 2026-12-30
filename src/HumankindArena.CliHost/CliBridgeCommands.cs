using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static partial class Program
{
    private static async Task<int> CmdWaitHealthAsync(HttpClient http, string[] opts)
    {
        int timeoutSec = 30;
        if (opts.Length != 0 && int.TryParse(opts[0], out var parsed) && parsed > 0)
        {
            timeoutSec = parsed;
        }
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSec);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                HttpResponseMessage resp = await http.GetAsync("/api/v1/health");
                if (resp.IsSuccessStatusCode)
                {
                    string raw = await resp.Content.ReadAsStringAsync();
                    BridgeHealthDto? dto = JsonSerializer.Deserialize<BridgeHealthDto>(raw, JsonReadOptions);
                    Console.WriteLine($"[HEALTH OK] Bytes={Encoding.UTF8.GetByteCount(raw)}");
                    Console.WriteLine(JsonSerializer.Serialize(dto, JsonWriteOptions));
                    return 0;
                }
                string err = await resp.Content.ReadAsStringAsync();
                Console.Error.WriteLine($"[HEALTH HTTP {resp.StatusCode}] {err}");
                return 4;
            }
            catch
            {
                await Task.Delay(500);
            }
        }
        Console.Error.WriteLine($"[TIMEOUT] HumankindLLMBridge did not respond on {"http://127.0.0.1:18765"} within {timeoutSec}s.");
        return 3;
    }

    private static async Task<int> CmdHealthAsync(HttpClient http)
    {
        Stopwatch sw = Stopwatch.StartNew();
        string raw = await http.GetStringAsync("/api/v1/health");
        sw.Stop();
        BridgeHealthDto? dto = JsonSerializer.Deserialize<BridgeHealthDto>(raw, JsonReadOptions);
        Console.WriteLine($"[HEALTH OK] RTT={sw.Elapsed.TotalMilliseconds:F2} ms | Bytes={Encoding.UTF8.GetByteCount(raw)}");
        Console.WriteLine(JsonSerializer.Serialize(dto, JsonWriteOptions));
        return 0;
    }

    private static async Task<int> CmdOverviewAsync(HttpClient http, bool fresh)
    {
        Stopwatch sw = Stopwatch.StartNew();
        string raw = await http.GetStringAsync("/api/v1/game/overview?fresh=" + fresh.ToString().ToLowerInvariant());
        sw.Stop();
        GameOverviewDto? dto = JsonSerializer.Deserialize<GameOverviewDto>(raw, JsonReadOptions);
        if (dto == null)
        {
            Console.Error.WriteLine("Empty overview response.");
            return 1;
        }
        Console.WriteLine($"[OVERVIEW] RTT={sw.Elapsed.TotalMilliseconds:F2} ms | InGame={dto.IsInGame} | Turn={dto.Turn} | Frame={dto.SandboxFrame} | Map={dto.WorldWidth}x{dto.WorldHeight}");
        Console.WriteLine($"Spectator: AllAI={dto.Spectator?.AllAiAutoPlay} | Vision={dto.Spectator?.VisionMode} (Empire #{dto.Spectator?.VisionEmpireIndex})");
        Console.WriteLine();
        Console.WriteLine($"{"Idx",-4} {"Empire",-22} {"Faction",-18} {"Era",-4} {"Fame",-8} {"Cities",-7} {"Armies",-7} {"Explored",-9} {"Visible",-8} {"AI?",-5}");
        foreach (EmpireSummaryDto e in dto.MajorEmpires)
        {
            Console.WriteLine($"{e.EmpireIndex,-4} {Trunc(e.EmpireName, 21),-22} {Trunc(e.CurrentFactionName, 17),-18} {e.EraIndex,-4} {e.Fame,-8:F0} {e.CityCount + "/" + e.CityCap,-7} {e.ArmyCount,-7} {e.ExploredTileCount,-9} {e.VisibleTileCount,-8} {((!e.IsControlledByHuman) ? "AI" : "HUMAN"),-5}");
        }
        return 0;
    }

    private static async Task<int> CmdSpectatorAsync(HttpClient http, string[] opts)
    {
        if (opts.Length==0)
        {
            Console.WriteLine(await http.GetStringAsync("/api/v1/spectator/config"));
            return 0;
        }
        var req=new SpectatorConfigUpdateRequest();
        foreach (var (key,value) in NamedArguments(opts))
        {
            switch(key)
            {
                case "--all-ai":req.AllAiAutoPlay=ParseBoolArg(value);break;
                case "--hud":req.HudVisible=ParseBoolArg(value);break;
                case "--vision":
                    if (value.StartsWith("empire:",StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(value.AsSpan(7),out int index) && index>=0)
                    {
                        req.VisionMode="Empire";
                        req.VisionEmpireIndex=index;
                    }
                    else req.VisionMode=value.ToLowerInvariant() switch
                    {
                        "omni" or "omnivision"=>"OmniVision",
                        "default"=>"Default",
                        _=>throw new ArgumentException("Choose omni, default, or empire:N.")
                    };
                    break;
                default:throw new ArgumentException("Unknown spectator option.");
            }
        }
        StringContent content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
        HttpResponseMessage resp = await http.PostAsync("/api/v1/spectator/config", content);
        string body = await resp.Content.ReadAsStringAsync();
        Console.WriteLine($"[SPECTATOR CONFIG {resp.StatusCode}] {body}");
        return (!resp.IsSuccessStatusCode) ? 1 : 0;
    }

    private static async Task<int> CmdRenderAsync(HttpClient http, string[] opts)
    {
        if (opts.Length == 0)
        {
            RenderConfigDto? cfg = JsonSerializer.Deserialize<RenderConfigDto>(await http.GetStringAsync("/api/v1/render/config"), JsonReadOptions);
            Console.WriteLine(JsonSerializer.Serialize(cfg, JsonWriteOptions));
            return 0;
        }
        var req=new RenderConfigUpdateRequest();
        foreach (var (key,value) in NamedArguments(opts))
        {
            switch(key)
            {
                case "--mode": req.Mode=value;break;
                case "--fps": req.TargetFrameRate=int.Parse(value,System.Globalization.CultureInfo.InvariantCulture);break;
                case "--interval": req.RenderFrameInterval=int.Parse(value,System.Globalization.CultureInfo.InvariantCulture);break;
                case "--mute": req.MuteAudio=ParseBoolArg(value);break;
                default:throw new ArgumentException("Unknown render option.");
            }
        }
        StringContent content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
        HttpResponseMessage resp = await http.PostAsync("/api/v1/render/config", content);
        string body = await resp.Content.ReadAsStringAsync();
        Console.WriteLine($"[RENDER CONFIG {resp.StatusCode}] {body}");
        return (!resp.IsSuccessStatusCode) ? 1 : 0;
    }

    private static async Task<int> CmdSessionAsync(HttpClient http, string[] opts)
    {
        if (opts.Length == 0)
        {
            Console.WriteLine("Usage: session <status|saves|load-save|new-game|save-game|leave-game> [options]");
            return 1;
        }
        string sub = opts[0].ToLowerInvariant();
        switch (sub)
        {
        case "status":
        {
            SessionStatusDto? dto = JsonSerializer.Deserialize<SessionStatusDto>(await http.GetStringAsync("/api/v1/session/status"), JsonReadOptions);
            Console.WriteLine(JsonSerializer.Serialize(dto, JsonWriteOptions));
            return 0;
        }
        case "saves":
        {
            List<SaveDescriptorDto> saves = JsonSerializer.Deserialize<List<SaveDescriptorDto>>(await http.GetStringAsync("/api/v1/session/saves"), JsonReadOptions) ?? new List<SaveDescriptorDto>();
            Console.WriteLine($"Found {saves.Count} save(s):");
            foreach (SaveDescriptorDto s in saves)
            {
                Console.WriteLine($"  - {s.Title,-28} | Turn {s.Turn,-4} | Fame {s.PublisherFame,-6} | {s.SavedAt:yyyy-MM-dd HH:mm:ss}");
            }
            return 0;
        }
        case "load-save":
        {
            var req=new SessionLoadSaveRequest();
            foreach (var (key,value) in NamedArguments(opts.Skip(1).ToArray(),"--latest","--no-all-ai"))
            {
                switch(key)
                {
                    case "--latest":req.Latest=true; break;
                    case "--title":req.Title=value;break;
                    case "--all-ai" when !req.EnableAllAi.HasValue:req.EnableAllAi=ParseBoolArg(value);break;
                    case "--no-all-ai" when !req.EnableAllAi.HasValue:req.EnableAllAi=false;break;
                    case "--require-idle":req.RequireIdleMenu=ParseBoolArg(value);break;
                    case "--expected-turn":req.ExpectedTurn=int.Parse(value,System.Globalization.CultureInfo.InvariantCulture);break;
                    default:throw new ArgumentException("Unknown or duplicate load option.");
                }
            }
            if ((req.Latest==true)==!string.IsNullOrWhiteSpace(req.Title))
                throw new ArgumentException("Choose exactly one of --latest and --title.");
            return await PostSessionCommand(http,sub,req);
        }
        case "new-game":
        {
            var req=new SessionNewGameRequest();
            foreach (var (key,value) in NamedArguments(opts.Skip(1).ToArray(),"--no-all-ai"))
            {
                switch(key)
                {
                    case "--slots":req.SlotCount=int.Parse(value,System.Globalization.CultureInfo.InvariantCulture);break;
                    case "--world":req.WorldSize=value;break;
                    case "--speed":req.GameSpeed=value;break;
                    case "--difficulty":req.Difficulty=value;break;
                    case "--end-game":req.EndGameConditions=value;break;
                    case "--all-ai" when !req.EnableAllAi.HasValue:req.EnableAllAi=ParseBoolArg(value);break;
                    case "--no-all-ai" when !req.EnableAllAi.HasValue:req.EnableAllAi=false;break;
                    case "--require-idle":req.RequireIdleMenu=ParseBoolArg(value);break;
                    default:throw new ArgumentException("Unknown or duplicate lobby option.");
                }
            }
            if (opts.Length==1)throw new ArgumentException("Specify lobby options, or --require-idle on to use the current lobby.");
            return await PostSessionCommand(http,sub,req);
        }
        case "save-game":
        {
            var options=NamedArguments(opts.Skip(1).ToArray(),"--quick");
            if (options.Count!=1 || !options.ContainsKey("--quick") && !options.ContainsKey("--title"))
                throw new ArgumentException("Choose --quick or --title NAME.");
            var frame=await CurrentGame(http);
            return await PostSessionCommand(http,sub,new SessionSaveGameRequest
            {
                QuickSave=options.ContainsKey("--quick"),Title=options.GetValueOrDefault("--title"),
                ExpectedLoadId=frame.LoadId,ExpectedTurn=frame.Turn
            });
        }
        case "leave-game":
        {
            HttpResponseMessage resp = await http.PostAsync("/api/v1/session/leave-game", new StringContent("{}", Encoding.UTF8, "application/json"));
            object arg = (int)resp.StatusCode;
            Console.WriteLine($"[LEAVE GAME {arg}] {await resp.Content.ReadAsStringAsync()}");
            return (!resp.IsSuccessStatusCode) ? 1 : 0;
        }
        default:
            Console.Error.WriteLine("Unknown session subcommand: " + sub);
            return 1;
        }
    }

    private static async Task<int> CmdDumpEmpireAsync(HttpClient http, string[] opts)
    {
        if (opts.Length == 0 || !int.TryParse(opts[0], out var empireIdx))
        {
            Console.Error.WriteLine("Usage: dump-empire <empireIndex> [--out <filePath>] [--no-hexes] [--fresh]");
            return 1;
        }
        bool includeHexes = !opts.Contains("--no-hexes");
        bool fresh = opts.Contains("--fresh");
        string? outPath = null;
        for (int i = 1; i < opts.Length - 1; i++)
        {
            if (opts[i] == "--out")
            {
                outPath = opts[i + 1];
            }
        }
        Stopwatch sw = Stopwatch.StartNew();
        string raw = await http.GetStringAsync($"/api/v1/empires/{empireIdx}/human-view?includeHexes={includeHexes.ToString().ToLowerInvariant()}&fresh={fresh.ToString().ToLowerInvariant()}");
        sw.Stop();
        EmpireCompleteHumanView? view = JsonSerializer.Deserialize<EmpireCompleteHumanView>(raw, JsonReadOptions);
        if (view == null)
        {
            Console.Error.WriteLine("Failed to deserialize EmpireCompleteHumanView.");
            return 1;
        }
        Console.WriteLine($"[EMPIRE #{empireIdx} COMPLETE HUMAN VIEW] RTT={sw.Elapsed.TotalMilliseconds:F2} ms | ExtractMs={view.ExtractionDurationMs:F2} ms | PayloadBytes={Encoding.UTF8.GetByteCount(raw):N0}");
        Console.WriteLine($"  1. Meta:         Turn={view.Meta.Turn}, Faction={view.EraAndCulture.CurrentFactionName} (Era {view.EraAndCulture.CurrentEraIndex}), Fame={view.Meta.OwnFame:F0} (#{view.Meta.OwnFameRank}), Blockers={view.Meta.MandatoryTurnBlockers.Count}");
        Console.WriteLine($"  2. Era/Culture:  Stars={HumankindArena.CliHost.EraDisplay.StarProgress(view.EraAndCulture.EraStarsEarned,view.EraAndCulture.EraStarsRequired)} ({view.EraAndCulture.EraStars.Count} categories), NextCultures={view.EraAndCulture.NextEraCultureOptions.Count}");
        Console.WriteLine($"  3. Economy:      Money={view.Economy.MoneyStock:F0} ({view.Economy.MoneyNet:+0.#;-0.#}), Inf={view.Economy.InfluenceStock:F0} ({view.Economy.InfluenceNet:+0.#;-0.#}), Sci={view.Economy.ResearchNet:+0.#;-0.#}, Resources={view.Economy.Resources.Count}");
        Console.WriteLine($"  4. Settlements:  {view.Settlements.Count} settlements, TotalDistricts={view.Settlements.Sum((SettlementCompleteState s) => s.Districts.Count)}, TotalAvailConstructions={view.Settlements.Sum((SettlementCompleteState s) => s.AvailableConstructions.Count)}");
        Console.WriteLine($"  5. Technology:   Completed={view.Technology.CompletedCount}, Queue={(view.Technology.QueueObserved==false ? "?" : view.Technology.Queue.Count.ToString())}, TotalTreeNodes={view.Technology.AllTechnologies.Count}");
        Console.WriteLine($"  6. Civics:       Axes={view.CultureAndCivics.IdeologicalAxes.Count}, Civics={view.CultureAndCivics.Civics.Count}, Osmosis={view.CultureAndCivics.ActiveOsmosisEvents.Count}");
        Console.WriteLine($"  7. Religion:     StateReligion={view.Religion.StateReligionName} (#{view.Religion.StateReligionIndex}), KnownReligions={view.Religion.KnownReligions.Count}, Tenets={view.Religion.Tenets.Count}");
        Console.WriteLine($"  8. Map Vision:   ExploredTerritories={view.Map.ExploredTerritories.Count}, ExploredHexes={view.Map.ExploredHexTiles.Count} ({view.Map.ExploredTileCount}/{view.Map.TotalWorldTiles}), Visible={view.Map.VisibleTileCount}, Curiosities={view.Map.VisibleCollectibles.Count}");
        Console.WriteLine($"  9. Military:     OwnArmies={view.Military.OwnArmyCount}, VisibleForeignArmies={view.Military.VisibleForeignArmyCount}, ActiveBattles={view.Military.ActiveBattles.Count}");
        Console.WriteLine($" 10. Diplomacy:    KnownMajors={view.Diplomacy.MajorRelations.Count}, Grievances={view.Diplomacy.Grievances.Count}, Demands={view.Diplomacy.Demands.Count}, KnownMinors={view.Diplomacy.KnownMinorFactions.Count}");
        Console.WriteLine($" 11. Wonders:      ArtificialWonders={view.WondersAndProjects.ArtificialWonders.Count}, Deeds={view.WondersAndProjects.CompetitiveDeeds.Count}");
        Console.WriteLine($" 12. Events:       PendingNarratives={view.EventsAndNotifications.PendingNarrativeEvents.Count}, Notifications={view.EventsAndNotifications.RecentNotifications.Count}, Telegrams={view.IncomingTelegrams.Count}, Warnings={view.DiagnosticsWarnings.Count}");
        if (view.DiagnosticsWarnings.Count > 0)
        {
            Console.WriteLine("  DiagnosticsWarnings:");
            foreach (string w in view.DiagnosticsWarnings)
            {
                Console.WriteLine("    - " + w);
            }
        }
        if (!string.IsNullOrEmpty(outPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, JsonSerializer.Serialize(view, JsonWriteOptions), Encoding.UTF8);
            Console.WriteLine("Saved complete JSON dump to " + outPath);
        }
        return 0;
    }

    private static async Task<int> CmdGodViewAsync(HttpClient http, string[] opts)
    {
        bool includeHexes = opts.Contains("--with-hexes");
        bool fresh = opts.Contains("--fresh");
        string? outPath = null;
        for (int i = 0; i < opts.Length - 1; i++)
        {
            if (opts[i] == "--out")
            {
                outPath = opts[i + 1];
            }
        }
        Stopwatch sw = Stopwatch.StartNew();
        string raw = await http.GetStringAsync("/api/v1/spectator/god-view?includeHexes=" + includeHexes.ToString().ToLowerInvariant() + "&fresh=" + fresh.ToString().ToLowerInvariant());
        sw.Stop();
        SpectatorGodViewDto? god = JsonSerializer.Deserialize<SpectatorGodViewDto>(raw, JsonReadOptions);
        Console.WriteLine($"[GOD VIEW] RTT={sw.Elapsed.TotalMilliseconds:F2} ms | Bytes={Encoding.UTF8.GetByteCount(raw):N0} | Territories={god?.AllTerritories.Count} | MajorViews={god?.MajorEmpireViews.Count} | Battles={god?.AllActiveBattles.Count}");
        if (!string.IsNullOrEmpty(outPath) && god != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            await File.WriteAllTextAsync(outPath, JsonSerializer.Serialize(god, JsonWriteOptions), Encoding.UTF8);
            Console.WriteLine("Saved god-view JSON to " + outPath);
        }
        return 0;
    }

}
