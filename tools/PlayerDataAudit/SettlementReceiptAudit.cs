using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

internal static class SettlementReceiptAudit
{
    private static readonly Dictionary<string, string> Cases = new(StringComparer.Ordinal)
    {
        ["pending"] = "f2b871ebebc2c591779c5bdf431a17ac8a7b8f0ddf2b1109507bae0bc78c5eac",
        ["accept"] = "855d9985b09e5ae7c8be985fabca67822898b903280f379951e00de3c159eb25",
        ["refuse"] = "7e00803432796c94b33115fb521990340c6ad5d3fd65e35ea0fa1084e47eca57",
    };
    private static readonly Dictionary<string, string> Historical = new(StringComparer.Ordinal)
    {
        ["p08draft"] = "a2ae528c1c31e967005ac0f57950d3a2a4b8275dd4a51a6ec7e46c09e7d071a3",
        ["p08cancelpeace"] = "7dc77f8ecf4a2a0d93e8c595fe49043e76d21ad849a4c03652bec5d78651e95a",
    };
    private const string SourceSha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
    private const int PinnedTurn = 356, Winner = 1, Loser = 2;
    private const decimal InitWinner = 28220.874m, InitLoser = 1117.4m;

    public static int RunCli(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-settlement <dir> (--case pending|accept|refuse | --history p08draft|p08cancelpeace) [--operator-root <p>]");
            return 2;
        }
        string directory = Path.GetFullPath(args[2]);
        string? caseName = null, histName = null, opRoot = null;
        for (int i = 3; i < args.Length; i++)
        {
            if (args[i] == "--case" && i + 1 < args.Length) caseName = args[++i];
            else if (args[i] == "--history" && i + 1 < args.Length) histName = args[++i];
            else if (args[i] == "--operator-root" && i + 1 < args.Length) opRoot = args[++i];
            else { Console.Error.WriteLine($"Unknown option: {args[i]}"); return 2; }
        }
        if ((caseName != null) == (histName != null) ||
            (caseName != null && !Cases.ContainsKey(caseName)) ||
            (histName != null && !Historical.ContainsKey(histName)))
        {
            Console.Error.WriteLine("Specify exactly one valid --case or --history.");
            return 2;
        }
        try
        {
            if (opRoot == null)
            {
                string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                ReceiptJson.Need(!string.IsNullOrEmpty(local), "missing-operator-root");
                opRoot = Path.Combine(local!, "HumankindLLMArena", "Operator");
            }
            var result = Audit(directory, Path.GetFullPath(opRoot), caseName ?? histName!);
            Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(result));
            return 0;
        }
        catch (ReceiptAuditError err)
        {
            Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = err.Message, ["result"] = "Unverified" }));
            return 2;
        }
        catch (Exception ex) when (ex is IOException or KeyNotFoundException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = "incomplete-or-malformed-evidence", ["result"] = "Unverified" }));
            return 2;
        }
    }

    public static int RunSurrenderCli(string[] args)
    {
        string projectRoot = Path.GetFullPath(args[0]);
        string? caseName = null, mode = null, directory = null;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--case" && i + 1 < args.Length) caseName = args[++i];
            else if (args[i] == "--mode" && i + 1 < args.Length) mode = args[++i];
            else if (args[i] == "--directory" && i + 1 < args.Length) directory = args[++i];
            else { Console.Error.WriteLine($"Unknown option: {args[i]}"); return 2; }
        }
        if (caseName == null || !Cases.ContainsKey(caseName) || mode is not ("check" or "validate" or "run") ||
            ((directory != null) != (mode == "run")))
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --run-surrender --case pending|accept|refuse --mode check|validate|run [--directory <freshDir>]");
            return 2;
        }
        string specPath = Path.Combine(projectRoot, "docs", "cases", $"surrender20-{caseName}.example.json");
        string dllPath = Path.Combine(projectRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0", "HumankindArena.Orchestrator.dll");
        string phase = "pinned-plan";
        try
        {
            byte[] raw = ReadStrict(specPath);
            RVal plan = PlanRecord(raw, caseName);
            if (mode == "check")
            {
                Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["result"] = "PinnedPlanOnly",
                    ["steps"] = plan.Get("AtHandoff")!.ArrVal.Count,
                    ["variant"] = caseName,
                }));
                return 0;
            }
            phase = "bank-save";
            string? srcFile = plan.GetStr("SourceFile");
            ReceiptJson.Need(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && File.Exists(dllPath) && srcFile != null && Path.IsPathRooted(srcFile), "win-release-required");
            ReceiptJson.Need(ReceiptJson.Sha256Lower(ReadStrict(srcFile!)) == SourceSha, "source-mismatch");
            phase = "validate-only";
            InvokeOrchestrator(projectRoot, dllPath, specPath, "--validate");
            if (mode == "validate")
            {
                Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(new Dictionary<string, object?>(StringComparer.Ordinal) { ["result"] = "LocalPlanAndSaveValid", ["variant"] = caseName }));
                return 0;
            }
            phase = "new-branch";
            string branch = Path.GetFullPath(directory!);
            ReceiptJson.Need(!Directory.Exists(branch), "branch-exists");
            Directory.CreateDirectory(branch);
            string copied = Path.Combine(branch, "plan.json");
            using (var fs = new FileStream(copied, FileMode.CreateNew, FileAccess.Write, FileShare.None)) fs.Write(raw, 0, raw.Length);
            PlanRecord(ReadStrict(copied), caseName);
            phase = "operator-orders";
            InvokeOrchestrator(projectRoot, dllPath, copied, "--record-opening", Path.Combine(branch, "opening"));
            phase = "paired-ledger";
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            ReceiptJson.Need(!string.IsNullOrEmpty(local), "missing-operator-root");
            var res = Audit(branch, Path.Combine(local!, "HumankindLLMArena", "Operator"), caseName);
            Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(res));
            return 0;
        }
        catch (Exception)
        {
            Console.WriteLine(DeploymentReceiptAudit.WriteSortedJson(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["phase"] = phase,
                ["result"] = "Unverified",
                ["variant"] = caseName,
                ["warning"] = "Stop here. A dispatched order may already have changed the disposable branch. Do not retry.",
            }));
            return 2;
        }
    }

    private static void InvokeOrchestrator(string cwd, string dll, string spec, params string[] extra)
    {
        var psi = new ProcessStartInfo { FileName = "dotnet", WorkingDirectory = cwd, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add(dll); psi.ArgumentList.Add("scenario"); psi.ArgumentList.Add("--spec"); psi.ArgumentList.Add(spec);
        foreach (string a in extra) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        ReceiptJson.Need(proc != null, "scenario-stopped");
        proc!.StandardInput.Close();
        proc.WaitForExit();
        ReceiptJson.Need(proc.ExitCode == 0, "scenario-stopped");
    }

    public static RVal ParseCi(byte[] raw) =>
        ReceiptJson.Parse(raw, allowBom: false, caseInsensitiveKeys: true, dupErr: "duplicate-key", nonFiniteErr: "non-finite-number");

    private static RVal PlanRecord(byte[] raw, string variant)
    {
        string approved = Cases.TryGetValue(variant, out string? c) ? c : Historical[variant];
        byte[] lf = NormalizeCrlf(raw);
        ReceiptJson.Need(ReceiptJson.Sha256Lower(lf) == approved, "unexpected-input-plan");
        RVal cfg = ParseCi(raw);
        CheckEq(cfg, "source-or-clock", ("SourceSha256", Str(SourceSha)), ("SourceTurn", Int(PinnedTurn)), ("TargetTurn", Int(PinnedTurn)), ("SeatCount", Int(4)));
        return cfg;
    }

    private static Dictionary<string, object?> Audit(string dir, string opRoot, string variant)
    {
        bool history = Historical.ContainsKey(variant);
        if (history) ReceiptJson.Need(Path.GetFileName(dir) == variant, "wrong-control-folder");
        var (cfg, doc, finalBal, ends, reportSha) = VerifyOpening(dir, variant, history);
        var (runDir, tools, actions) = ReadReceipts(opRoot, doc, cfg);
        var checks = VerifyJournals(tools, actions, cfg, doc);
        string status;
        if (history)
        {
            ReceiptJson.Need(finalBal.W == InitWinner && finalBal.L == InitLoser, "unexpected-control-balance");
            status = "HistoricalControlOnly";
        }
        else status = VerifySettlement(runDir, cfg, doc, checks, finalBal, ends, variant);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["held"] = true, ["modelCalls"] = 0, ["operatorSha256"] = reportSha,
            ["release"] = doc.GetStr("PluginVersion"), ["result"] = status, ["schema"] = 1,
            ["signed"] = variant == "accept", ["steps"] = checks.Count, ["turn"] = PinnedTurn,
            ["variant"] = variant, ["verification"] = "Net balance changes and matching order receipts only. No native payment hook.",
        };
    }

    private static (RVal Cfg, RVal Doc, (decimal W, decimal L) FinalBal, List<string> Ends, string ReportSha) VerifyOpening(string dir, string variant, bool history)
    {
        RVal cfg = PlanRecord(ReadStrict(Path.Combine(dir, "plan.json")), variant);
        var reports = Directory.GetFiles(dir, "plan.*.operator.json");
        ReceiptJson.Need(reports.Length == 1, "missing-or-repeated-operator-report");
        byte[] raw = ReadStrict(reports[0]);
        RVal doc = ParseCi(raw);
        string? prep = doc.GetStr("PreparationId");
        ReceiptJson.Need(ReceiptJson.IsLowerHex32(prep) && Path.GetFileName(reports[0]) == $"plan.{prep}.operator.json", "wrong-preparation");
        string expected = history ? "0.6.19" : "0.6.20";
        CheckEq(doc, "incomplete-or-wrong-release", ("Schema", Int(2)), ("Turn", Int(PinnedTurn)), ("ConditionsMet", Bool(true)), ("PluginVersion", Str(expected)), ("Failures", RVal.FromArr(new())));
        ReceiptJson.Need(ReceiptJson.ExactInt(doc.Get("FingerprintVersion"), 0, "incomplete-or-wrong-release") == (history ? 13 : 14), "incomplete-or-wrong-release");
        ReceiptJson.Need(!string.IsNullOrWhiteSpace(doc.GetStr("GameId")) && !string.IsNullOrWhiteSpace(doc.GetStr("LoadId")) &&
                         Nat(doc.Get("StartFrame")) <= Nat(doc.Get("EndFrame")), "unknown-game-scope");
        RVal p = doc.Get("Plan")!;
        foreach (string k in new[] { "SourceTitle", "SourceFile", "SourceSha256", "SourceTurn", "TargetTurn", "SeatCount" })
            ReceiptJson.Need(ReceiptJson.Equal(p.Get(k), cfg.Get(k)), "changed-input-source");
        CheckEq(p, "not-an-isolated-test", ("Players", RVal.Null), ("Stocks", RVal.FromArr(new())), ("BeforeHandoff", RVal.FromArr(new())), ("NewGame", RVal.Null), ("CheckpointTitle", RVal.Null), ("ExpectedFingerprint", RVal.Null));
        var pSteps = p.Get("AtHandoff")!.ArrVal; var cSteps = cfg.Get("AtHandoff")!.ArrVal;
        ReceiptJson.Need(pSteps.Count == cSteps.Count, "wrong-step-count");
        for (int i = 0; i < pSteps.Count; i++)
        {
            CheckEq(pSteps[i], "changed-operator-step", ("Seat", cSteps[i].Get("Seat")!), ("Tool", cSteps[i].Get("Tool")!));
            ReceiptJson.Need(ArgsEqual(pSteps[i], cSteps[i]) &&
                             ReceiptJson.Equal(OptOrNull(pSteps[i], "ExpectedClaimMoney"), OptOrNull(cSteps[i], "ExpectedClaimMoney")) &&
                             ReceiptJson.Equal(OptOrNull(pSteps[i], "ExpectedReparations"), OptOrNull(cSteps[i], "ExpectedReparations")), "changed-operator-step");
        }
        string root = Path.Combine(dir, "opening", "turns", $"turn_{PinnedTurn:D4}");
        ReceiptJson.Need(raw.AsSpan().SequenceEqual(ReadStrict(Path.Combine(root, "operator.json"))) && doc.Get("ArchiveSeatSha256")!.ArrVal.Count == 4, "operator-copy-or-seat-hashes");
        var empDirs = Directory.GetDirectories(root, "empire_*").Select(Path.GetFileName)
            .Where(n => File.Exists(Path.Combine(root, n!, "human_view.json.gz"))).ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(empDirs.SetEquals(new[] { "empire_0", "empire_1", "empire_2", "empire_3" }), "unverified-player-list");

        var balances = new List<decimal>();
        var ends = new List<string>();
        var hashes = doc.Get("ArchiveSeatSha256")!.ArrVal;
        for (int i = 0; i < 4; i++)
        {
            byte[] buf = ReceiptJson.ReadGzip(Path.Combine(root, $"empire_{i}", "human_view.json.gz"));
            ReceiptJson.Need(ReceiptJson.Sha256Upper(buf) == ReceiptJson.ProofUpper64(hashes[i]), "opening-hash");
            RVal v = ParseCi(buf); RVal m = v.Get("Meta")!;
            CheckEq(m, "inactive-or-mixed-seat", ("EmpireIndex", Int(i)), ("GameId", doc.Get("GameId")!), ("LoadId", doc.Get("LoadId")!),
                ("BridgeVersion", Str(expected)), ("SandboxFrame", doc.Get("EndFrame")!), ("Turn", Int(PinnedTurn)), ("IsAlive", Bool(true)));
            ReceiptJson.Need(v.Get("UnavailableSections")!.ArrVal.Count == 0 && (m.Get("WorldSeed") is null || m.Get("WorldSeed")!.IsNull), "inactive-or-mixed-seat");
            var offers = v.Get("Diplomacy")!.Get("SurrenderPropositions")!.ArrVal;
            foreach (RVal s in offers)
            {
                ReceiptJson.Need((ReceiptJson.ExactInt(s.Get("WinnerEmpireIndex")) == i || ReceiptJson.ExactInt(s.Get("LoserEmpireIndex")) == i) &&
                                 (s.Get("PoolAllocationIndex") is null || s.Get("PoolAllocationIndex")!.IsNull), "foreign-offer-or-pool");
                if (!string.IsNullOrEmpty(s.GetStr("EditorSlot")))
                    CheckEq(s, "wrong-private-editor", ("EmpireToFill", Int(i)), ("Status", Str("None")));
            }
            if (i == 3)
                ReceiptJson.Need(offers.Any(s => MatchAll(s, ("WinnerEmpireIndex", Int(1)), ("LoserEmpireIndex", Int(3)), ("EditorSlot", Str("CurrentSurrenderToOtherProposition")), ("EmpireToFill", Int(3)), ("Status", Str("None")))), "unrelated-draft-changed");
            if (i != Winner && i != Loser) continue;
            balances.Add(Money(v.Get("Economy")!.Get("MoneyStockExact")));
            var rels = v.Get("Diplomacy")!.Get("MajorRelations")!.ArrVal.Where(r => ReceiptJson.Equal(r.Get("OtherEmpireIndex"), Int(3 - i))).ToList();
            ReceiptJson.Need(rels.Count == 1, "missing-peer");
            RVal rel = rels[0];
            bool closed = variant == "accept";
            CheckEq(rel, "final-state", ("IsAtWar", Bool(!closed)), ("DiplomaticState", Str(closed ? "Peace" : "War")));
            CheckEq(rel.Get("Conflict"), "final-state", ("ViewerEmpireIndex", Int(i)), ("PartnerEmpireIndex", Int(3 - i)), ("DemandSourcesRead", Bool(true)));
            if (!closed)
            {
                CheckEq(rel, "wrong-direct-war", ("WarScoreStatus", Str("Direct")), ("WarInitiatorEmpireIndex", Int(1)), ("WarStartingTurn", Int(356)));
                ReceiptJson.Need(rel.Get("Conflict")!.GetBool("SurrenderSlotsRead") == true, "wrong-direct-war");
            }
            var terms = offers.Where(s =>
            {
                BigInteger w = ReceiptJson.ExactInt(s.Get("WinnerEmpireIndex"));
                BigInteger l = ReceiptJson.ExactInt(s.Get("LoserEmpireIndex"));
                return (w == 1 && l == 2) || (w == 2 && l == 1);
            }).ToList();
            bool pending = variant == "pending";
            ReceiptJson.Need(terms.Count == ((pending || (variant == "p08draft" && i == 2)) ? 1 : 0), "stale-or-missing-final-offer");
            var claims = v.Get("Diplomacy")!.Get("Demands")!.ArrVal.Where(c => new HashSet<BigInteger> { ReceiptJson.ExactInt(c.Get("InitiatorEmpireIndex")), ReceiptJson.ExactInt(c.Get("TargetEmpireIndex")) }.SetEquals(new BigInteger[] { 1, 2 })).ToList();
            ReceiptJson.Need(claims.Count == (!closed ? 1 : 0), "unexpected-final-claims");
            if (claims.Count > 0)
                CheckEq(claims[0], "wrong-public-claim", ("Status", Str("Valid")), ("TargetGainType", Str("Money")), ("GrievanceCount", Int(1)), ("MoneyValueExact", Int(3000)), ("InitiatorEmpireIndex", Int(1)), ("TargetEmpireIndex", Int(2)));
            if (terms.Count > 0)
            {
                RVal s = terms[0];
                CheckEq(s, "offer-price-shadow", ("WinnerEmpireIndex", Int(1)), ("LoserEmpireIndex", Int(2)), ("EmpireToFill", Int(2)),
                    ("IncludedTermsComplete", Bool(true)), ("SubmissionIncluded", Bool(false)), ("IncludedTerritoriesCostExact", Int(0)),
                    ("MoneyRetributionIncluded", Bool(true)), ("MoneyRetributionCount", Int(2)), ("MoneyRetributionGainPerExact", Int(30)),
                    ("MoneyRetributionWarCostPerExact", Int(1)), ("IncludedDemandCostExact", Int(10)), ("WinnerWarScoreExact", RVal.FromDec(12.5m, "12.5")));
                var inc = s.Get("DemandTerms")!.ArrVal.Where(d => d.GetBool("Included") == true).ToList();
                ReceiptJson.Need(inc.Count == 1, "missing-included-term");
                RVal line = inc[0];
                CheckEq(line, "missing-current-claim", ("DemandGainType", Str("Money")), ("CurrentStatus", Str("Valid")), ("CurrentValidity", Bool(true)), ("NumberOfGrievances", Int(1)), ("MoneyPerGrievanceExact", Int(3000)), ("WarCostPerGrievanceExact", Int(10)));
                if (pending)
                {
                    CheckEq(s, "stale-proposal", ("Status", Str("Proposed")), ("ProposedAtTurn", Int(356)), ("IsForced", Bool(false)));
                    ReceiptJson.Need((s.Get("EditorSlot") is null || s.Get("EditorSlot")!.IsNull) &&
                                     new[] { "IsObsolete", "MoneyGainedForObsolescence", "MoneyAmount" }.All(k => line.Get(k) is null || line.Get(k)!.IsNull), "stale-proposal");
                    ends.Add(ReceiptJson.Sha256UpperUtf8(ReceiptJson.ProofUpper64(s.Get("OfferReference"))));
                    if (i == 1)
                        ReceiptJson.Need(rel.Get("AvailableActions")!.ArrVal.Any(x => MatchAll(x, ("Action", Str("AcceptSurrender")), ("IsAvailable", Bool(true)), ("CanAfford", Bool(true)), ("FailureFlags", Str("None")))), "no-native-signing-button");
                }
            }
            if (i == 1)
                ReceiptJson.Need(v.Get("Diplomacy")!.Get("MajorRelations")!.ArrVal.Any(x => MatchAll(x, ("OtherEmpireIndex", Int(3)), ("IsAtWar", Bool(true)))), "other-war-changed");
        }
        if (variant == "pending") ReceiptJson.Need(ends.Distinct(StringComparer.Ordinal).Count() == 2, "shared-private-offer");
        return (cfg, doc, (balances[0], balances[1]), ends, ReceiptJson.Sha256Upper(raw));
    }

    private static (string RunDir, List<RVal> Tools, List<RVal> Actions) ReadReceipts(string folder, RVal doc, RVal cfg)
    {
        string prep = doc.GetStr("PreparationId")!;
        string root = Path.Combine(folder, prep);
        ReceiptJson.Need(Directory.Exists(root) && !ReceiptJson.IsLink(root) && Path.GetDirectoryName(Path.GetFullPath(root)) == Path.GetFullPath(folder), "preparation-directory");
        var rx = new System.Text.RegularExpressions.Regex("^[0-9]{8}_[0-9]{6}_prepare_356_operator$");
        var runs = Directory.GetDirectories(root).Where(d => rx.IsMatch(Path.GetFileName(d))).ToList();
        ReceiptJson.Need(runs.Count == 1, "missing-or-repeated-operator-run");
        string run = runs[0];
        ReceiptJson.Need(!ReceiptJson.IsLink(run) && Path.GetDirectoryName(Path.GetFullPath(run)) == Path.GetFullPath(root), "foreign-run");
        int n = cfg.Get("AtHandoff")!.ArrVal.Count;
        RVal manifest = ParseCi(ReadStrict(Path.Combine(run, "match_manifest.json")));
        CheckEq(manifest, "not-a-complete-operator-run", ("RunId", Str(Path.GetFileName(run))), ("Status", Str("Completed")),
            ("GameId", doc.Get("GameId")!), ("LastLoadId", doc.Get("LoadId")!), ("TotalLlmCalls", Int(0)), ("TotalTurnsCompleted", Int(0)),
            ("TotalToolCalls", Int(n)), ("TotalCommandsExecuted", Int(n)), ("TotalCommandsSucceeded", Int(n)), ("RejectedOrders", Int(0)),
            ("PendingOrders", Int(0)), ("AppliedOrders", Int(n)), ("TurnControlRows", Int(0)), ("NumberOfMajorEmpires", Int(4)),
            ("FirstRecordedTurn", Int(PinnedTurn)), ("LastRecordedTurn", Int(PinnedTurn)));
        List<RVal> ReadRows(string name)
        {
            byte[] raw = ReadStrict(Path.Combine(run, name + ".jsonl"));
            ReceiptJson.Need(raw.Length > 0 && raw[^1] == (byte)'\n', "partial-or-extra-tool-record");
            var lines = ReceiptJson.Utf8Strict.GetString(raw).Split('\n');
            int count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
            ReceiptJson.Need(count == n, "partial-or-extra-tool-record");
            return lines.Take(count).Select(l => ParseCi(ReceiptJson.Utf8NoBom.GetBytes(l.TrimEnd('\r')))).ToList();
        }
        return (run, ReadRows("tool_calls"), ReadRows("action_audit"));
    }

    private static List<(RVal Obs, string? ReviewDigest)> VerifyJournals(List<RVal> tools, List<RVal> actions, RVal cfg, RVal doc)
    {
        var steps = cfg.Get("AtHandoff")!.ArrVal;
        var checkedList = new List<(RVal, string?)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        BigInteger latest = BigInteger.MinusOne;
        string status = "start";
        for (int idx = 0; idx < steps.Count; idx++)
        {
            int i = idx + 1;
            RVal s = steps[idx], q = tools[idx], a = actions[idx];
            int party = (int)s.Get("Seat")!.IntVal, peer = 3 - party;
            string call = "operator-" + i;
            string? key = q.GetStr("ReceiptId");
            ReceiptJson.Need(ReceiptJson.IsLowerHex32(key) && ids.Add(key!), "absent-or-duplicate-receipt");
            CheckEq(q, "operator-input", ("ProviderCallSequence", RVal.Null), ("OrderRows", Int(1)), ("Turn", Int(PinnedTurn)), ("Round", Int(i)), ("EmpireIndex", Int(party)),
                ("VerifiedActions", Int(1)), ("PendingVerification", Bool(false)), ("ToolCallId", Str(call)), ("ToolName", s.Get("Tool")!), ("Succeeded", Bool(true)), ("ErrorCode", Str("")), ("IsEndTurnGate", Bool(false)));
            ReceiptJson.Need(ReceiptJson.Equal(ArgsMap(ParseCi(ReceiptJson.Utf8NoBom.GetBytes(q.GetStr("ArgumentsJson")!))), ArgsMap(s.Get("Args")!)), "operator-input");
            CheckEq(a, "order-not-verified", ("ToolCallId", Str(call)), ("ReceiptId", Str(key!)), ("Round", Int(i)), ("Turn", Int(PinnedTurn)), ("EmpireIndex", Int(party)),
                ("ActionId", Str(call)), ("ActionType", Str(i == 1 ? "diplomatic_action" : "configure_surrender_terms")), ("PhaseKind", Str("Operator")), ("SubPhaseIndex", Int(1)),
                ("OrderType", Str("OrderDiplomaticAction")), ("OrderResponse", Str("Valid")), ("PostOrderResponse", Str("Valid")), ("Outcome", Str("Applied")), ("Succeeded", Bool(true)), ("IsTimeout", Bool(false)));
            ReceiptJson.Need(IsEmptyOrNull(a.Get("EngineFailureFlags")) && string.IsNullOrEmpty(a.GetStr("FailureCode")), "order-not-verified");
            var pDict = new Dictionary<string, RVal>(a.Get("Parameters")!.ObjVal, StringComparer.Ordinal);
            string? review = pDict.Remove("review") ? a.Get("Parameters")!.GetStr("review") : null;
            var expectedP = ArgsMap(s.Get("Args")!).ObjVal.Where(kv => kv.Key != "empireId").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            expectedP["otherEmpireIndex"] = Str(peer.ToString(CultureInfo.InvariantCulture));
            ReceiptJson.Need((i >= 3) == !string.IsNullOrEmpty(review) && ReceiptJson.Equal(RVal.FromObj(pDict), RVal.FromObj(expectedP)), "wrong-action-parameters");
            RVal obs = q.Get("Observation")!;
            CheckEq(obs, "mixed-observation-or-clock", ("GameId", doc.Get("GameId")!), ("LoadId", doc.Get("LoadId")!), ("EmpireIndex", Int(party)), ("Turn", Int(PinnedTurn)), ("ActionIds", RVal.FromArr(new() { Str(call) })));
            BigInteger inf = Nat(obs.Get("InputFrame")), outf = Nat(obs.Get("ReturnedFrame"));
            ReceiptJson.Need(latest <= inf && inf < outf && outf <= doc.Get("StartFrame")!.IntVal, "mixed-observation-or-clock");
            CheckSelection(obs.Get("Input")!, peer, status, call);
            string? op = s.Get("Args")!.GetStr("op");
            status = (i == 1 || op == "cancel" || op == "refuse") ? "war" : i == 2 ? "draft" : i == 3 ? "proposed" : "paid";
            CheckSelection(obs.Get("Returned")!, peer, status, call);
            latest = outf;
            checkedList.Add((obs, !string.IsNullOrEmpty(review) ? ReceiptJson.Sha256UpperUtf8(review) : null));
        }
        return checkedList;
    }

    private static void CheckSelection(RVal o, int peer, string status, string phase)
    {
        ReceiptJson.Need(o.Get("UnavailableSections")!.ArrVal.Count == 0 && o.Get("Selections")!.ArrVal.Count == 1, "no-single-party-observation");
        RVal q = o.Get("Selections")!.ArrVal[0];
        CheckEq(q, "unreadable-observation", ("ActionId", Str(phase)), ("OtherEmpireIndex", Int(peer)), ("DemandSourcesRead", Bool(true)));
        string state = status == "start" ? "VassalToLiege" : status == "paid" ? "Peace" : "War";
        CheckEq(q, "wrong-action-state", ("IsAtWar", Bool(state == "War")), ("DiplomaticState", Str(state)));
        if (state == "War") ReceiptJson.Need(q.GetBool("SurrenderSlotsRead") == true, "wrong-action-state");
        var terms = q.Get("Terms")!.ArrVal;
        ReceiptJson.Need(terms.Count == ((status == "draft" || status == "proposed") ? 1 : 0), "wrong-proposal-visibility");
        if (terms.Count > 0)
        {
            CheckEq(terms[0], "reversed-party", ("WinnerEmpireIndex", Int(1)), ("LoserEmpireIndex", Int(2)), ("EmpireToFill", Int(2)));
            if (status == "draft") CheckEq(terms[0], "not-a-new-draft", ("EditorSlot", Str("CurrentSurrenderToOtherProposition")), ("ReceivesEdits", Bool(true)), ("Status", Str("None")));
            else { CheckEq(terms[0], "wrong-submission", ("Status", Str("Proposed")), ("IsForced", Bool(false)), ("ProposedAtTurn", Int(PinnedTurn))); ReceiptJson.Need(terms[0].Get("EditorSlot") is null || terms[0].Get("EditorSlot")!.IsNull, "wrong-submission"); }
        }
        var demands = q.Get("Demands")!.ArrVal;
        ReceiptJson.Need(demands.Count == (status != "paid" ? 1 : 0), "wrong-demand-count");
        if (demands.Count > 0) CheckEq(demands[0], "wrong-claimant", ("InitiatorEmpireIndex", Int(1)), ("TargetEmpireIndex", Int(2)), ("Status", Str("Valid")));
    }

    private static string VerifySettlement(string run, RVal cfg, RVal doc, List<(RVal Obs, string? ReviewDigest)> checks, (decimal W, decimal L) finalBal, List<string> ends, string variant)
    {
        int n = checks.Count;
        var expectedFiles = Enumerable.Range(2, n - 1).Select(i => $"settlement-{i:D4}.json").ToHashSet(StringComparer.Ordinal);
        var actualFiles = Directory.GetFiles(run, "settlement-*.json").Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(actualFiles.SetEquals(expectedFiles), "incomplete-settlement-files");
        string seal = ReceiptJson.Sha256UpperUtf8(string.Join("\n", doc.GetStr("GameId"), doc.GetStr("LoadId"), doc.GetStr("PreparationId"), Path.GetFileName(run), doc.GetStr("PluginVersion")));
        RVal? after = null;
        var expectedLedgerKeys = new HashSet<string>(StringComparer.Ordinal) { "Schema", "Scope", "Turn", "Release", "Call", "Seat", "Peer", "Op", "Submit", "Winner", "Loser", "ExpectedClaimMoney", "ExpectedReparations", "ReviewDigest", "Before", "ReturnedFrame", "After" };
        for (int i = 2; i <= n; i++)
        {
            RVal q = ParseCi(ReadStrict(Path.Combine(run, $"settlement-{i:D4}.json")));
            RVal step = cfg.Get("AtHandoff")!.ArrVal[i - 1];
            var (obs, expRev) = checks[i - 1];
            int actor = (int)step.Get("Seat")!.IntVal;
            ReceiptJson.Need(q.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedLedgerKeys), "mixed-operator-ledger");
            CheckEq(q, "receipt-identity-or-price", ("Schema", Int(1)), ("Scope", Str(seal)), ("Turn", Int(PinnedTurn)), ("Release", doc.Get("PluginVersion")!),
                ("Call", Str($"operator-{i}")), ("Seat", Int(actor)), ("Peer", Int(3 - actor)), ("Op", step.Get("Args")!.Get("op")!), ("Submit", OptOrNull(step.Get("Args")!, "submit")),
                ("Winner", Int(Winner)), ("Loser", Int(Loser)), ("ExpectedClaimMoney", OptOrNull(step, "ExpectedClaimMoney")), ("ExpectedReparations", OptOrNull(step, "ExpectedReparations")),
                ("ReviewDigest", expRev != null ? Str(expRev) : RVal.Null), ("ReturnedFrame", obs.Get("ReturnedFrame")!));
            RVal? prior = after;
            RVal before = q.Get("Before")!;
            after = q.Get("After")!;
            CheckDeal(before, new[] { "start", "editor", "sent" }[i - 2]);
            CheckDeal(after, new[] { "editor", "sent", variant == "accept" ? "paid" : "refused" }[i - 2]);
            ReceiptJson.Need(Nat(before.Get("Frame")) == obs.Get("InputFrame")!.IntVal && obs.Get("InputFrame")!.IntVal < Nat(q.Get("ReturnedFrame")) &&
                             Nat(q.Get("ReturnedFrame")) <= Nat(after.Get("Frame")) && Nat(after.Get("Frame")) <= doc.Get("StartFrame")!.IntVal, "an-outcome-preceded-its-order");
            if (prior != null) ReceiptJson.Need(prior.Get("Frame")!.IntVal <= before.Get("Frame")!.IntVal && Continuity(prior) == Continuity(before), "broken-bilateral-chain");
            ReceiptJson.Need(Balances(before) == (InitWinner, InitLoser), "initial-balance-drift");
            if (i != 4 || variant != "accept") ReceiptJson.Need(Balances(before) == Balances(after), "movement-before-acceptance");
            if (i == 3)
                ReceiptJson.Need(expRev == ReceiptJson.ProofUpper64(before.Get("LoserReviewDigest")) && ReceiptJson.Equal(before.Get("DraftDigest"), after.Get("DraftDigest")) &&
                                 ReceiptJson.Equal(before.Get("Quote"), after.Get("Quote")) && !ReceiptJson.Equal(before.Get("LoserReviewDigest"), after.Get("LoserReviewDigest")), "different-or-unreviewed-offer");
            if (i == 4)
            {
                ReceiptJson.Need(expRev == ReceiptJson.ProofUpper64(before.Get("WinnerReviewDigest")), "unverified-reply");
                if (variant == "accept")
                {
                    var (ow, ol) = Balances(before); var (nw, nl) = Balances(after);
                    decimal chg = Charge(before.Get("Quote")!);
                    ReceiptJson.Need(nw - ow == ol - nl && ol - nl == chg, "nonreciprocal-treasury-readback");
                }
            }
        }
        ReceiptJson.Need(after != null && Balances(after) == finalBal, "stabilization-changed-balances");
        if (variant == "pending") ReceiptJson.Need(ends.Count == 2 && ends[1] == after!.GetStr("DraftDigest"), "payer-identity-changed");
        return variant == "accept" ? "BilateralSameTurnBalanceMatch" : "WarContinuesWithoutPayment";
    }

    private static void CheckDeal(RVal row, string phase)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { "Frame", "CapturedAtUtc", "WinnerMoneyExact", "LoserMoneyExact", "WarInitiator", "WarStart", "DraftDigest", "LoserReviewDigest", "WinnerReviewDigest", "Quote" };
        ReceiptJson.Need(row.IsObj && row.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(keys), "unscoped-state");
        ReceiptJson.Need(!string.IsNullOrWhiteSpace(row.GetStr("CapturedAtUtc")), "no-capture-stamp");
        Nat(row.Get("Frame"));
        CheckEq(row, "changed-war", ("WarInitiator", phase == "paid" ? RVal.Null : Int(1)), ("WarStart", phase == "paid" ? RVal.Null : Int(PinnedTurn)));
        if (phase != "editor" && phase != "sent")
        {
            ReceiptJson.Need(new[] { "DraftDigest", "LoserReviewDigest", "WinnerReviewDigest", "Quote" }.All(k => row.Get(k)!.IsNull), "stale-offer");
            return;
        }
        ReceiptJson.ProofUpper64(row.Get("DraftDigest"));
        ReceiptJson.ProofUpper64(row.Get("LoserReviewDigest"));
        if (phase == "editor") ReceiptJson.Need(row.Get("WinnerReviewDigest")!.IsNull, "private-draft-shared");
        else ReceiptJson.Need(ReceiptJson.ProofUpper64(row.Get("WinnerReviewDigest")) != row.GetStr("LoserReviewDigest"), "reused-cross-seat-authorization");
        ReceiptJson.Need(Charge(row.Get("Quote")!) == 3060m, "unexpected-price");
    }

    private static decimal Charge(RVal q)
    {
        var qk = new HashSet<string>(StringComparer.Ordinal) { "Claims", "Reparations", "IncludesReparations", "Count", "Unit", "Cost", "WarScore", "ClaimsCost", "Items" };
        ReceiptJson.Need(q.IsObj && q.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(qk), "missing-or-mixed-price");
        CheckEq(q, "unexpected-components", ("IncludesReparations", Bool(true)), ("Count", Int(2)), ("Unit", Int(30)), ("Cost", Int(1)), ("WarScore", RVal.FromDec(12.5m, "12.5")), ("ClaimsCost", Int(10)), ("Claims", Int(3000)), ("Reparations", Int(60)));
        ReceiptJson.Need(q.Get("Items")!.ArrVal.Count == 1, "unexpected-claim-list");
        RVal line = q.Get("Items")!.ArrVal[0];
        ReceiptJson.Need(line.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "NumberOfGrievances", "MoneyPerGrievanceExact", "WarCostPerGrievanceExact" }), "claim-unit-mismatch");
        CheckEq(line, "claim-unit-mismatch", ("NumberOfGrievances", Int(1)), ("MoneyPerGrievanceExact", Int(3000)), ("WarCostPerGrievanceExact", Int(10)));
        BigInteger n = Nat(line.Get("NumberOfGrievances"));
        ReceiptJson.Need((decimal)n * Money(line.Get("MoneyPerGrievanceExact")) == Money(q.Get("Claims")) &&
                         (decimal)n * Money(line.Get("WarCostPerGrievanceExact")) == Money(q.Get("ClaimsCost")) &&
                         (decimal)Nat(q.Get("Count")) * Money(q.Get("Unit")) == Money(q.Get("Reparations")), "quote-not-conserved");
        return Money(q.Get("Claims")) + Money(q.Get("Reparations"));
    }

    private static (decimal W, decimal L) Balances(RVal row) => (Money(row.Get("WinnerMoneyExact")), Money(row.Get("LoserMoneyExact")));
    private static string Continuity(RVal row) => ReceiptJson.Canonical(RVal.FromObj(row.ObjVal.Where(kv => kv.Key != "Frame" && kv.Key != "CapturedAtUtc").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal)));
    private static decimal Money(RVal? v) { decimal? d = v?.AsExactDecimal(); ReceiptJson.Need(d.HasValue, "missing-amount"); return d!.Value; }
    private static BigInteger Nat(RVal? v) => ReceiptJson.ExactInt(v, 0, "invalid-counter");
    private static byte[] ReadStrict(string path) { ReceiptJson.Need(File.Exists(path) && !ReceiptJson.IsLink(path), "missing-or-linked-file"); return File.ReadAllBytes(path); }
    private static RVal OptOrNull(RVal obj, string k) => obj.Get(k) ?? RVal.Null;
    private static bool IsEmptyOrNull(RVal? v) => v is null || v.IsNull || (v.IsArr && v.ArrVal.Count == 0) || (v.IsStr && v.StrVal.Length == 0);
    private static bool ArgsEqual(RVal a, RVal b) => ReceiptJson.Equal(ArgsMap(a.Get("Args")!), ArgsMap(b.Get("Args")!));
    private static RVal ArgsMap(RVal obj) => RVal.FromObj(obj.ObjVal.ToDictionary(kv => kv.Key, kv => Str(kv.Value.IsBool ? (kv.Value.BoolVal ? "true" : "false") : kv.Value.IsInt ? kv.Value.IntVal.ToString(CultureInfo.InvariantCulture) : kv.Value.IsStr ? kv.Value.StrVal : throw new ReceiptAuditError("unexpected-argument")), StringComparer.Ordinal));
    private static byte[] NormalizeCrlf(byte[] raw) { var o = new List<byte>(raw.Length); for (int i = 0; i < raw.Length; i++) { if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n') continue; o.Add(raw[i]); } return o.ToArray(); }
    private static void CheckEq(RVal? d, string code, params (string K, RVal V)[] exp) => ReceiptJson.Need(MatchAll(d, exp), code);
    private static bool MatchAll(RVal? d, params (string K, RVal V)[] exp)
    {
        if (d is not { IsObj: true }) return false;
        foreach (var (k, v) in exp)
        {
            if (!d.Has(k)) return false;
            RVal act = d.Get(k)!;
            if ((act.IsInt || act.IsDec) && (v.IsInt || v.IsDec)) { if (!ReceiptJson.NumericEqual(act, v)) return false; }
            else if (act.Kind != v.Kind || !ReceiptJson.Equal(act, v)) return false;
        }
        return true;
    }
    private static RVal Int(long v) => DeploymentReceiptAudit.Int(v);
    private static RVal Bool(bool v) => DeploymentReceiptAudit.Bool(v);
    private static RVal Str(string v) => DeploymentReceiptAudit.Str(v);
}
