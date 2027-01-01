using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class Program
{
    private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 0;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.WriteLine("\n[Arena] Ctrl+C received — flushing current logs & shutting down gracefully...");
            cts.Cancel();
        };

        var cmd = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        try
        {
            return cmd switch
            {
                "unit-test" or "selftest" => ArchitectureUnitTests.RunAll(),
                "smoke-test" => await CmdSmokeTestAsync(rest, cts.Token),
                "run" => await CmdRunAsync(rest, cts.Token),
                "inspect-run" => CmdInspectRun(rest),
                "audit-views" => PlayerViewReplay.Run(rest, cts.Token),
                "player-trial" => await PlayerTrial.RunAsync(rest,cts.Token),
                "scenario" => await ScenarioRunner.RunAsync(rest, cts.Token),
                "held-decision" => await HeldDecisionCommand.Run(rest, cts.Token),
                "audit-live" => await LivePlayerAudit.RunAsync(rest, cts.Token),
                "audit-battle-reads" => await BattleReadAudit.RunAsync(rest, cts.Token),
                "audit-military-reads" => await MilitaryReadAudit.RunAsync(rest, cts.Token),
                _ => PrintUnknown(cmd)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FATAL] {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static string ConfigInput(string[] opts)
    {
        var path=GetFlagValue(opts,"--config");
        if (opts.Count(k=>k.Equals("--config",StringComparison.OrdinalIgnoreCase))!=1 ||
            string.IsNullOrWhiteSpace(path) || path.StartsWith("--",StringComparison.Ordinal))
            throw new ArgumentException("Supply one --config <path.json> for the selected model run.");
        return path;
    }

    private static async Task<int> CmdSmokeTestAsync(string[] opts,CancellationToken ct)
    {
        if(opts.Length!=2 || !opts[0].Equals("--config",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("smoke-test --config <path.json>");
        var config=ArenaMatchConfig.LoadFromFile(ConfigInput(opts));
        using var client=new OpenAiStreamingClient();
        var report=await TransportProbe.RunAsync(config.DefaultModelProfile,client,ct);
        var path=report.Save(config.RunsOutputDirectory);
        Console.WriteLine($"[CONNECTION] {report.Status} HTTP={report.HttpStatusCode} StreamRequested={report.StreamRequested} " +
            $"SseChunks={report.SseChunkCount} Attempts={report.Attempts} Total={report.TotalElapsedMs:F0}ms");
        Console.WriteLine($"[CONNECTION] Report={path}");
        return report.Passed ? 0 : 2;
    }

    private static async Task<int> CmdRunAsync(string[] opts, CancellationToken ct)
    {
        string configPath = ConfigInput(opts);
        int waitSec = int.TryParse(GetFlagValue(opts, "--wait-for-game"), out int w) ? w : 600;
        bool attachExisting = opts.Contains("--attach-existing", StringComparer.OrdinalIgnoreCase);
        bool startFresh = opts.Contains("--start-fresh", StringComparer.OrdinalIgnoreCase);
        string? resumeRunDir = GetFlagValue(opts, "--resume-run");

        var config = ArenaMatchConfig.LoadFromFile(configPath);
        if (config.MissingPlayerCredential())
        {
            Console.Error.WriteLine("Missing ApiKey in config (or HUMANKIND_ARENA_API_KEY env var).");
            return 1;
        }

        using var bridge = new BridgeApiClient(config.BridgeBaseUrl);
        using var llm = new OpenAiStreamingClient();
        var manuals = new ManualRepository();
        var runner = new ArenaMatchRunner(config, bridge, llm, manuals);

        await runner.RunMatchAsync(waitSec, attachExisting, ct, resumeRunDir, startFresh);
        return 0;
    }

    internal static int CmdInspectRun(string[] opts)
    {
        if (opts.Length == 0 || !Directory.Exists(opts[0]))
        {
            Console.Error.WriteLine("Usage: inspect-run <runDirectory>");
            return 1;
        }

        string dir = Path.GetFullPath(opts[0]);
        string manifestPath = Path.Combine(dir, "match_manifest.json");
        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine($"match_manifest.json not found in {dir}");
            return 1;
        }

        var manifest = JsonSerializer.Deserialize<MatchManifestRecord>(ManifestFile.ReadText(manifestPath), ReadOpts)!;
        Console.WriteLine($"=== RUN ANALYTICS: {manifest.RunId} ===");
        Console.WriteLine($"Status={manifest.Status} ({manifest.CompletionReason})");
        Console.WriteLine($"Model={manifest.RedactedConfig?.DefaultModelProfile?.Model} | Reasoning={manifest.RedactedConfig?.DefaultModelProfile?.ReasoningEffort} | MaxOut={manifest.RedactedConfig?.DefaultModelProfile?.MaxOutputTokens} | ApiKey={ArenaMatchConfig.RedactSecret(manifest.RedactedConfig?.DefaultModelProfile?.ApiKey)}");
        Console.WriteLine($"SeatModels={MatchTelemetryRecorder.FormatEffectiveSeatModels(manifest)}");
        Console.WriteLine($"Turns={manifest.FirstRecordedTurn}..{manifest.LastRecordedTurn} ({manifest.TotalTurnsCompleted} completed) | Calls={manifest.TotalLlmCalls} | Direct={manifest.AppliedOrders} VerifiedQueueRows={manifest.VerifiedQueueMembers} Pending={manifest.PendingOrders} Rejected={manifest.RejectedOrders} Control={manifest.TurnControlRows} Meta={manifest.NonGameRows} | Telegrams={manifest.TotalDiplomaticTelegrams}");
        Console.WriteLine($"Tokens: Prompt={manifest.TotalPromptTokens:N0} | Completion={manifest.TotalCompletionTokens:N0} (Reasoning={manifest.TotalReasoningTokens:N0}, Cached={manifest.TotalCachedTokens:N0})");

        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
        long totalBytes = files.Sum(f => new FileInfo(f).Length);
        Console.WriteLine($"Archived Files: {files.Length} files ({totalBytes / 1024.0:F1} KB total)");
        foreach (var f in files.OrderBy(x => x))
        {
            Console.WriteLine($"  - {Path.GetRelativePath(dir, f)} ({new FileInfo(f).Length:N0} B)");
        }
        return 0;
    }

    private static string? GetFlagValue(string[] opts, string flag)
    {
        for (int i = 0; i < opts.Length - 1; i++)
        {
            if (opts[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return opts[i + 1];
        }
        return null;
    }

    private static int PrintUnknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command: {cmd}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("HumankindArena.Orchestrator (.NET 8 Pure-C# Multi-LLM Match Runner & Telemetry Recorder)");
        Console.WriteLine("Commands:");
        Console.WriteLine("  unit-test");
        Console.WriteLine("  smoke-test --config <path.json>  (paid JSON connection check, no game or seat)");
        Console.WriteLine("  player-trial --config <path.json> --trial <case.json>");
        Console.WriteLine("  scenario --spec <file.json> [--validate | --config <file.json> [--play-turns N]]");
        Console.WriteLine("  scenario --handoff <report.operator.json> --config <file.json> [--play-turns N]");
        Console.WriteLine("  run --config <path.json> [--wait-for-game 600] [--start-fresh] [--attach-existing] [--resume-run <runDir>]");
        Console.WriteLine("  inspect-run <runDirectory>");
        Console.WriteLine("  audit-views <runDirectory>");
        Console.WriteLine("  audit-views --journey <recording> | --battle-phases <recording>");
        Console.WriteLine("  audit-views --openings <bank> <out.csv> [--palette-only]");
        Console.WriteLine("  " + LivePlayerAudit.Usage);
        Console.WriteLine("  " + BattleReadAudit.Usage);
        Console.WriteLine("  " + MilitaryReadAudit.Usage);
    }
}
