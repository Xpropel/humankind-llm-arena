using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static partial class Program
{
    private const string BaseUrl = "http://127.0.0.1:18765";

    private static readonly JsonSerializerOptions JsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true
    };

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 0;
        }

        using var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(15)
        };

        var cmd = args[0].ToLowerInvariant();
        try
        {
            return cmd switch
            {
                "health" => await CmdHealthAsync(http),
                "wait-health" => await CmdWaitHealthAsync(http, args.Skip(1).ToArray()),
                "overview" => await CmdOverviewAsync(http, args.Contains("--fresh")),
                "spectator" => await CmdSpectatorAsync(http, args.Skip(1).ToArray()),
                "render" => await CmdRenderAsync(http, args.Skip(1).ToArray()),
                "session" => await CmdSessionAsync(http, args.Skip(1).ToArray()),
                "dump-empire" => await CmdDumpEmpireAsync(http, args.Skip(1).ToArray()),
                "god-view" => await CmdGodViewAsync(http, args.Skip(1).ToArray()),
                "verify-fow" => await CmdVerifyFowAsync(http),
                "manual" => CmdManual(args.Skip(1).ToArray()),
                "barrier" => await CmdBarrierAsync(http, args.Skip(1).ToArray()),
                "telegram" => await CmdTelegramAsync(http, args.Skip(1).ToArray()),
                "act" => await CmdActAsync(http, args.Skip(1).ToArray()),
                "preview-prompt" => await CmdPreviewPromptAsync(http, args.Skip(1).ToArray()),
                "selftest" => await CmdSelfTestAsync(args.Skip(1).ToArray()),
                _ => PrintUnknown(cmd)
            };
        }
        catch (HttpRequestException ex)
        {
            Console.Error.WriteLine($"[CONNECTION ERROR] Cannot reach HumankindLLMBridge at {BaseUrl}: {ex.Message}");
            Console.Error.WriteLine("Make sure Humankind.exe is running with BepInEx loaded.");
            return 2;
        }
    }

    private static bool ParseBoolArg(string s)
    {
        return s.Trim().ToLowerInvariant() switch
        {
            "on" or "true" or "1"=>true,
            "off" or "false" or "0"=>false,
            _=>throw new ArgumentException("Specify on or off.")
        };
    }

    private static string Trunc(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length <= max ? s : s[..(max - 1)] + "~";
    }

    private static int PrintUnknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command: {cmd}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("HumankindArena.CliHost (.NET 8 Pure-C# Client)");
        Console.WriteLine("Commands:");
        Console.WriteLine("  health | wait-health [timeoutSec]");
        Console.WriteLine("  overview [--fresh]");
        Console.WriteLine("  spectator [--all-ai on|off] [--vision omni|default|empire:N] [--hud on|off]");
        Console.WriteLine("  render [--mode normal|zerorender|headless] [--fps N] [--interval N] [--mute on|off]");
        Console.WriteLine("  session status | saves | load-save (--title NAME | --latest) | new-game [--slots N --world SIZE --speed NAME --difficulty NAME --all-ai on|off] | save-game (--quick | --title NAME) | leave-game");
        Console.WriteLine("  dump-empire <empireIndex> [--out <path.json>] [--no-hexes] [--fresh]");
        Console.WriteLine("  god-view [--with-hexes] [--out <path.json>] [--fresh]");
        Console.WriteLine("  verify-fow");
        Console.WriteLine("  manual <list|read <topicId>>");
        Console.WriteLine("  barrier <status|config [--enable on|off] [--empires 0,1,...] [--hold on|off] [--suppress-ai on|off]>");
        Console.WriteLine("  telegram <list [--empire N] [--since-turn T]|send --from N --to N|all --subject S --msg M>");
        Console.WriteLine("  act <empireIndex> --type <actionType> [--param k=v ...] | --file <batch.json>");
        Console.WriteLine("  preview-prompt <empireIndex> [--out <path.md>] [--fresh]");
        Console.WriteLine("  selftest [--out <path.md>]");
    }
}
