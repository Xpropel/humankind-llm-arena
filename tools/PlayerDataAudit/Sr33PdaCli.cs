using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

internal static class Sr33PdaCli
{
    public static int Dispatch(string verb, string? rootArg, string[] rootRest)
    {
        if (string.IsNullOrEmpty(rootArg))
        {
            Console.Error.WriteLine(Usage(verb));
            return 2;
        }
        try
        {
            string fullRoot = Path.GetFullPath(rootArg);
            switch (verb)
            {
                case "--historical-regression":
                    return HistoricalRegression36.RunCli(fullRoot, rootRest);
                case "--counterfactual-fow":
                    return DispatchCounterfactualFow(fullRoot, rootRest);
                case "--five-column-ledger":
                    return DispatchFiveColumnLedger(fullRoot, rootRest);
                default:
                    Console.Error.WriteLine("Unknown SR-33 PDA verb: " + verb);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or
                                   InvalidDataException or InvalidOperationException or JsonException or
                                   FormatException or OverflowException)
        {
            Console.Error.WriteLine($"{verb} failed: {ex.Message}");
            return 2;
        }
    }

    private static int DispatchCounterfactualFow(string fullRoot, string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test")
            return CounterfactualFow6.RunSelfTest(fullRoot);
        if (!TryExtractOptionalOut(args, out List<string> positional, out string? outPath, out string? error) || positional.Count != 0)
        {
            Console.Error.WriteLine(error ?? Usage("--counterfactual-fow"));
            return 2;
        }
        return CounterfactualFow6.Run(fullRoot, outPath);
    }

    private static int DispatchFiveColumnLedger(string fullRoot, string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test")
            return FiveColumnEvidenceExporter.RunSelfTest(fullRoot);
        if (!TryExtractOptionalOut(args, out List<string> runDirs, out string? outPath, out string? error) || runDirs.Count == 0)
        {
            Console.Error.WriteLine(error ?? Usage("--five-column-ledger"));
            return 2;
        }
        return FiveColumnEvidenceExporter.Run(runDirs, outPath);
    }

    private static bool TryExtractOptionalOut(string[] args, out List<string> positional, out string? outPath, out string? error)
    {
        positional = new List<string>();
        outPath = null;
        error = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    error = "Missing path value after --out.";
                    return false;
                }
                if (outPath != null)
                {
                    error = "Duplicate --out option.";
                    return false;
                }
                outPath = args[++i];
            }
            else if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                error = "Unknown option: " + args[i];
                return false;
            }
            else
            {
                positional.Add(args[i]);
            }
        }
        return true;
    }

    private static string Usage(string verb) => verb switch
    {
        "--historical-regression" => "Usage: --historical-regression <repoRoot> [<archiveRoot> [--out <report.json>] | --self-test]",
        "--counterfactual-fow" => "Usage: --counterfactual-fow <repoRoot> [--out <report.json> | --self-test]",
        "--five-column-ledger" => "Usage: --five-column-ledger <repoRoot> [<runDir1> [<runDir2> ...] [--out <report.json>] | --self-test]",
        _ => "Unknown SR-33 PDA verb."
    };
}
