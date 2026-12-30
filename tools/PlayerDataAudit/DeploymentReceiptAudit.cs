using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

internal static class DeploymentReceiptAudit
{
    public sealed record PlanInfo(string Mode, int? Attacker, int Defender, BigInteger Battle, int Turn, int SeatCount, List<RVal> Steps);

    public sealed class Ctx
    {
        public string Preparation = string.Empty;
        public RVal? Receipt;
        public string Mode = string.Empty;
        public int? Attacker;
        public int Defender;
        public BigInteger Battle;
        public int Turn;
        public int SeatCount;
        public List<RVal> Steps = new();
        public string RunDir = string.Empty;
        public int Width;
        public int Height;
        public string Game = string.Empty;
        public string Load = string.Empty;
        public BigInteger StartFrame;
        public BigInteger EndFrame;
        public Dictionary<int, RVal> Players = new();
        public Dictionary<int, RVal?> Inboxes = new();
        public string ReportSha = string.Empty;
        public string SpecSha = string.Empty;
        public string Host = string.Empty;
        public string Bridge = string.Empty;
        public string Leaf = string.Empty;
        public int? Checking;
        public BigInteger Clock;
        public BigInteger? Withdrawn;
        public (BigInteger Start, BigInteger Stop)? Closing;
    }

    public static int RunCli(string[] args)
    {
        string? spec = null, opening = null, opRoot = null, specSha = null;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--spec" && i + 1 < args.Length) spec = args[++i];
            else if (args[i] == "--opening" && i + 1 < args.Length) opening = args[++i];
            else if (args[i] == "--operator-root" && i + 1 < args.Length) opRoot = args[++i];
            else if (args[i] == "--spec-sha256" && i + 1 < args.Length) specSha = args[++i];
            else
            {
                Console.Error.WriteLine($"Unknown or incomplete option: {args[i]}");
                return 2;
            }
        }
        if (spec == null || opening == null)
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-deployment --spec <p> --opening <p> [--operator-root <p>] [--spec-sha256 <hex>]");
            return 2;
        }
        if (opRoot == null)
        {
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(local))
            {
                Console.Error.WriteLine("Provide --operator-root.");
                return 2;
            }
            opRoot = Path.Combine(local, "HumankindLLMArena", "Operator");
        }
        var (code, json) = Assess(Path.GetFullPath(spec), Path.GetFullPath(opening), Path.GetFullPath(opRoot), specSha);
        Console.WriteLine(json);
        return code;
    }

    public static (int Code, string Json) Assess(string specPath, string openingDir, string operatorRoot, string? expectedSha)
    {
        var ctx = new Ctx();
        try
        {
            LoadContext(ctx, specPath, openingDir, operatorRoot, expectedSha);
            var ev = VerifyEvidence(ctx);
            var last = FinalPhase(ctx);
            bool partial = last.PairedResult == false || last.OwnResult == false;
            var res = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["bridge"] = ctx.Bridge,
                ["endFrame"] = ctx.EndFrame,
                ["fullBattleVerified"] = false,
                ["host"] = ctx.Host,
                ["mode"] = ctx.Mode,
                ["modelCalls"] = 0,
                ["officialMatchVerified"] = false,
                ["operatorReportSha256"] = ctx.ReportSha,
                ["operatorsOnly"] = true,
                ["schema"] = 1,
                ["specSha256"] = ctx.SpecSha,
                ["toolOrders"] = ctx.Steps.Count,
                ["turn"] = ctx.Turn,
                ["verdict"] = partial ? (last.OwnResult == false ? "no_own_report" : "no_bound_siege_resolution") : "verified_scenario_segment",
            };
            foreach (var kv in ev) res[kv.Key] = kv.Value;
            foreach (var kv in last.Fields) res[kv.Key] = kv.Value;
            return (partial ? 3 : 0, WriteSortedJson(res));
        }
        catch (Exception ex)
        {
            string reason = ex is ReceiptAuditError ? ex.Message : "invalid_or_missing_input";
            var err = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fullBattleVerified"] = false,
                ["officialMatchVerified"] = false,
                ["reason"] = reason,
                ["schema"] = 1,
                ["step"] = ctx.Checking,
                ["verdict"] = "not_verified",
            };
            return (2, WriteSortedJson(err));
        }
    }

    public static void Require(RVal? d, string code, params (string Key, RVal Val)[] expected)
    {
        ReceiptJson.Need(d is { IsObj: true }, code);
        foreach (var (k, v) in expected)
        {
            ReceiptJson.Need(d!.Has(k) && ReceiptJson.Equal(d.Get(k), v), code);
        }
    }

    public static RVal Only(List<RVal>? xs, string code)
    {
        ReceiptJson.Need(xs != null && xs.Count == 1, code);
        return xs![0];
    }

    public static PlanInfo SelectedPlan(RVal spec)
    {
        var expectedKeys = new HashSet<string>(StringComparer.Ordinal) { "SourceTitle", "SourceFile", "SourceSha256", "SourceTurn", "TargetTurn", "SeatCount", "AtHandoff", "Require" };
        ReceiptJson.Need(spec.IsObj && spec.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedKeys), "not_a_pure_operator_case");
        int turn = (int)ReceiptJson.ExactInt(spec.Get("TargetTurn"), 1);
        int count = (int)ReceiptJson.ExactInt(spec.Get("SeatCount"), 2);
        ReceiptJson.DigestHex(spec.Get("SourceSha256"));
        string? srcFile = spec.GetStr("SourceFile");
        string? srcTitle = spec.GetStr("SourceTitle");
        ReceiptJson.Need(count <= 10 && ReceiptJson.ExactInt(spec.Get("SourceTurn")) == turn &&
                         srcFile != null && srcTitle != null &&
                         srcFile.Replace('\\', '/').Split('/').Last() == srcTitle + ".ctr", "invalid_start");
        ReceiptJson.Need(spec.Get("AtHandoff") is { IsArr: true } hs && hs.ArrVal.Count >= 1 && hs.ArrVal.Count <= 10, "scenario_length");
        var steps = spec.Get("AtHandoff")!.ArrVal;
        var stepKeys = new HashSet<string>(StringComparer.Ordinal) { "Seat", "Tool", "Args" };
        foreach (var s in steps)
        {
            ReceiptJson.Need(s.IsObj && s.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(stepKeys) &&
                             ReceiptJson.ExactInt(s.Get("Seat")) < count, "not_explicit");
            CheckCommand(s);
        }
        if (steps.Count < 4)
        {
            int defender = (int)ReceiptJson.ExactInt(steps[0].Get("Seat"));
            BigInteger battle = ReceiptJson.ParseUIntStr(steps[0].Get("Args")!.Get("battleId"), 1);
            ReceiptJson.Need(battle < (BigInteger.One << 64) && steps.All(s =>
                ReceiptJson.ExactInt(s.Get("Seat")) == defender && s.GetStr("Tool") == "battle_command" &&
                s.Get("Args")!.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "battleId", "action" }) &&
                s.Get("Args")!.GetStr("battleId") == battle.ToString(CultureInfo.InvariantCulture)), "invalid_single_defender_case");
            var actions = steps.Select(s => s.Get("Args")!.GetStr("action")!).ToList();
            string? mode = actions.SequenceEqual(new[] { "confirm" }) ? "field-confirm"
                : actions.SequenceEqual(new[] { "confirm", "end_deployment" }) ? "field-deploy"
                : actions.SequenceEqual(new[] { "retreat" }) ? "field-retreat" : null;
            ReceiptJson.Need(mode != null, "invalid_field_choice");
            RVal expect = mode == "field-retreat"
                ? RVal.FromArr(new())
                : RVal.FromArr(new() { Obj(("Seat", Int(defender)), ("Alive", Bool(true)), ("InBattle", Bool(true))) });
            ReceiptJson.Need(ReceiptJson.Equal(spec.Get("Require"), expect), "invalid_field_conditions");
            return new PlanInfo(mode!, null, defender, battle, turn, count, steps);
        }

        int attacker = (int)ReceiptJson.ExactInt(steps[0].Get("Seat"));
        RVal move = steps[0].Get("Args")!, diplo = steps[1].Get("Args")!, opening = steps[2].Get("Args")!;
        int defSeat = (int)ReceiptJson.ParseUIntStr(diplo.Get("empireId"));
        ReceiptJson.Need(attacker != defSeat && defSeat < count &&
                         steps.Take(3).All(s => ReceiptJson.ExactInt(s.Get("Seat")) == attacker) &&
                         steps.Take(3).Select(s => s.GetStr("Tool")).SequenceEqual(new[] { "move_army", "diplomacy", "attack" }), "opening_ownership");
        ReceiptJson.Need(move.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "armyId", "x", "y", "maxTurns" }) &&
                         diplo.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "empireId", "action" }) &&
                         diplo.GetStr("action") == "DeclareFormalWar" &&
                         opening.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "mode", "armyId", "targetId", "x", "y", "useInstantResolve" }) &&
                         opening.GetStr("mode") == "direct" && opening.GetStr("useInstantResolve") == "false" &&
                         opening.GetStr("armyId") == move.GetStr("armyId"), "opening_parameters");
        ReceiptJson.ParseUIntStr(move.Get("armyId"), 1);
        ReceiptJson.ParseUIntStr(move.Get("maxTurns"), 1);
        ReceiptJson.ParseUIntStr(opening.Get("targetId"), 1);
        ReceiptJson.ParseUIntStr(move.Get("x"));
        ReceiptJson.ParseUIntStr(move.Get("y"));
        ReceiptJson.ParseUIntStr(opening.Get("x"));
        ReceiptJson.ParseUIntStr(opening.Get("y"));

        BigInteger bId = ReceiptJson.ParseUIntStr(steps[3].Get("Args")!.Get("battleId"), 1);
        ReceiptJson.Need(bId < (BigInteger.One << 64), "invalid_battle");
        foreach (var s in steps.Skip(3))
        {
            ReceiptJson.Need(s.Get("Args")!.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "battleId", "action" }) &&
                             s.Get("Args")!.GetStr("battleId") == bId.ToString(CultureInfo.InvariantCulture), "cross_battle");
        }
        var orders = steps.Skip(3).Select(s => (Seat: (int)ReceiptJson.ExactInt(s.Get("Seat")), Tool: s.GetStr("Tool")!, Op: s.Get("Args")!.GetStr("action")!)).ToList();
        var sgA = (attacker, "siege_command", "assault");
        var bcAc = (attacker, "battle_command", "confirm");
        var bcDc = (defSeat, "battle_command", "confirm");
        var bcAd = (attacker, "battle_command", "end_deployment");
        var bcDd = (defSeat, "battle_command", "end_deployment");
        var bcAr = (attacker, "battle_command", "end_round");
        var bcDr = (defSeat, "battle_command", "end_round");
        var variants = new (string Name, (int, string, string)[] Seq)[]
        {
            ("first", new[] { sgA, bcAc, bcDc, bcAd }),
            ("both", new[] { sgA, bcAc, bcDc, bcAd, bcDd }),
            ("reverse", new[] { sgA, bcAc, bcDc, bcDd, bcAd }),
            ("next", new[] { sgA, bcAc, bcDc, bcAd, bcDd, bcAr, bcDr }),
            ("wait", new[] { (defSeat, "siege_command", "continue"), (attacker, "siege_command", "continue") }),
            ("surrender", new[] { (defSeat, "siege_command", "surrender") }),
            ("abandon", new[] { (attacker, "siege_command", "abandon") }),
        };
        var matches = variants.Where(v => v.Seq.SequenceEqual(orders)).Select(v => v.Name).ToList();
        ReceiptJson.Need(matches.Count == 1, "unexpected_step_sequence");
        string matchedMode = matches[0];
        var reqList = new List<RVal>();
        if (matchedMode != "surrender" && matchedMode != "abandon")
        {
            foreach (int seat in new[] { attacker, defSeat })
            {
                var d = new Dictionary<string, RVal>(StringComparer.Ordinal) { ["Seat"] = Int(seat), ["Alive"] = Bool(true), ["ActingInBattle"] = Bool(false) };
                if (matchedMode != "wait")
                {
                    d["InBattle"] = Bool(true);
                    d["BattlePhase"] = Str(matchedMode == "first" ? "Deployment" : "ContenderRound");
                    d["ActingInBattle"] = Bool(seat == (matchedMode == "first" ? defSeat : attacker));
                    if (matchedMode != "first") d["BattleRound"] = Int(matchedMode == "next" ? 1 : 0);
                }
                reqList.Add(RVal.FromObj(d));
            }
        }
        ReceiptJson.Need(ReceiptJson.Equal(spec.Get("Require"), RVal.FromArr(reqList)), "unexpected_expectations");
        return new PlanInfo(matchedMode, attacker, defSeat, bId, turn, count, steps);
    }

    public static void SubmittedPlan(RVal expected, RVal? actual)
    {
        ReceiptJson.Need(actual is { IsObj: true }, "plan_changed");
        static void Compare(RVal entry, RVal prior, Dictionary<string, RVal> extras)
        {
            foreach (var kv in prior.ObjVal)
                ReceiptJson.Need(entry.Has(kv.Key) && ReceiptJson.Equal(entry.Get(kv.Key), kv.Value), "plan_changed");
            foreach (var key in entry.ObjVal.Keys.Where(k => !prior.Has(k)))
            {
                RVal val = entry.Get(key)!;
                ReceiptJson.Need(val.IsNull || (extras.TryGetValue(key, out RVal? ex) && ReceiptJson.Equal(val, ex)), "additional_settings");
            }
        }
        RVal FilterOut(RVal o) => RVal.FromObj(o.ObjVal.Where(kv => kv.Key != "AtHandoff" && kv.Key != "Require").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
        Compare(FilterOut(actual!), FilterOut(expected), new Dictionary<string, RVal>(StringComparer.Ordinal)
        {
            ["BeforeHandoff"] = RVal.FromArr(new()),
            ["Stocks"] = RVal.FromArr(new()),
            ["TimeoutSeconds"] = Int(21600),
        });
        foreach (string k in new[] { "AtHandoff", "Require" })
        {
            var eArr = expected.Get(k)!.ArrVal;
            var aArr = actual!.Get(k)!.ArrVal;
            ReceiptJson.Need(eArr.Count == aArr.Count, "plan_length");
            for (int i = 0; i < eArr.Count; i++)
            {
                var extras = k == "AtHandoff"
                    ? new Dictionary<string, RVal>(StringComparer.Ordinal) { ["Turn"] = Int(-1) }
                    : aArr[i].ObjVal.Where(kv => (kv.Value.IsArr && kv.Value.ArrVal.Count == 0) || (kv.Value.IsObj && kv.Value.ObjVal.Count == 0))
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                Compare(aArr[i], eArr[i], extras);
            }
        }
    }

    public static string LocateRun(string operatorsRoot, string prep, int turn)
    {
        string folder = Path.Combine(operatorsRoot, prep);
        ReceiptJson.Need(Directory.Exists(folder) && !ReceiptJson.IsLink(folder), "operator_root");
        var rx = new Regex($"^[0-9]{{8}}_[0-9]{{6}}_prepare_{turn}_operator(?:_[a-f0-9]{{8}})?$", RegexOptions.CultureInvariant);
        var matches = Directory.GetDirectories(folder).Where(d => rx.IsMatch(Path.GetFileName(d))).ToList();
        ReceiptJson.Need(matches.Count == 1, "non_unique_operator_run");
        string run = matches[0];
        ReceiptJson.Need(!ReceiptJson.IsLink(run), "linked_operator_run");
        string llm = Path.Combine(run, "llm_calls.jsonl");
        ReceiptJson.Need(!ReceiptJson.IsLink(llm) && (!File.Exists(llm) || new FileInfo(llm).Length == 0), "not_zero_model");
        return run;
    }

    private static void LoadContext(Ctx ctx, string specFile, string openingDir, string operatorsRoot, string? expectedSha)
    {
        byte[] raw = ReceiptJson.ReadRegularFile(specFile);
        if (expectedSha != null) ReceiptJson.Need(ReceiptJson.Sha256Lower(raw) == ReceiptJson.DigestHex(Str(expectedSha)), "unexpected_plan_sha");
        RVal spec = ReceiptJson.Parse(raw);
        PlanInfo p = SelectedPlan(spec);
        ctx.Mode = p.Mode; ctx.Attacker = p.Attacker; ctx.Defender = p.Defender; ctx.Battle = p.Battle;
        ctx.Turn = p.Turn; ctx.SeatCount = p.SeatCount; ctx.Steps = p.Steps;
        ctx.Leaf = "turn_" + p.Turn.ToString("D4", CultureInfo.InvariantCulture);
        string archive = Path.Combine(openingDir, "turns", ctx.Leaf);
        byte[] payload = ReceiptJson.ReadRegularFile(Path.Combine(archive, "operator.json"));
        RVal report = ReceiptJson.Parse(payload);
        string prep = ReceiptJson.DigestHex(report.Get("PreparationId"), 32);
        string stem = Path.GetFileNameWithoutExtension(specFile);
        byte[] sibling = ReceiptJson.ReadRegularFile(Path.Combine(Path.GetDirectoryName(specFile)!, $"{stem}.{prep}.operator.json"));
        ReceiptJson.Need(payload.AsSpan().SequenceEqual(sibling), "different_operator_reports");
        SubmittedPlan(spec, report.Get("Plan"));
        Require(report, "unverified_opening", ("Schema", Int(2)), ("ConditionsMet", Bool(true)), ("Failures", RVal.FromArr(new())), ("Turn", Int(ctx.Turn)), ("PluginVersion", Str("0.6.20")));
        ReceiptJson.Need(ReceiptJson.ExactInt(report.Get("FingerprintVersion")) >= 14, "older_fingerprint");
        ReceiptJson.Need(!string.IsNullOrWhiteSpace(report.GetStr("GameId")) && !string.IsNullOrWhiteSpace(report.GetStr("LoadId")), "scope_missing");
        RVal build = report.Get("Build")!;
        RVal mods = report.Get("Modules")!;
        Require(build, "module_mismatch", ("Game", mods), ("Contracts", mods.Get("Contracts")!));
        foreach (string k in new[] { "Bridge", "Contracts", "Simulation" }) ReceiptJson.DigestHex(mods.Get(k), 32);
        foreach (string k in new[] { "Host", "Client" }) ReceiptJson.DigestHex(build.Get(k), 32);
        ReceiptJson.DigestHex(build.Get("ManualsSha256"));
        ReceiptJson.DigestHex(report.Get("BeforeTargetOrders"));
        string active = ReceiptJson.DigestHex(report.Get("Fingerprint"));
        BigInteger start = ReceiptJson.ExactInt(report.Get("StartFrame"));
        BigInteger stop = ReceiptJson.ExactInt(report.Get("EndFrame"));
        var captures = report.Get("Captures")!.ArrVal;
        var frames = captures.Select(c => ReceiptJson.ExactInt(c.Get("SandboxFrame"))).ToList();
        var sorted = frames.OrderBy(x => x).ToList();
        ReceiptJson.Need(captures.Count >= 3 && frames.SequenceEqual(sorted) && frames[0] == start && frames[^1] == stop &&
                         frames.Distinct().Count() == ReceiptJson.ExactInt(report.Get("DistinctCaptureFrames")) &&
                         captures.Skip(captures.Count - 3).All(c => ReceiptJson.DigestHex(c.Get("Fingerprint")) == active && c.GetBool("Automatic") == false), "unstable_opening");

        string run = LocateRun(operatorsRoot, prep, ctx.Turn);
        RVal m = ReceiptJson.Parse(ReceiptJson.ReadRegularFile(Path.Combine(run, "match_manifest.json")));
        int sz = ctx.Steps.Count;
        Require(m, "not_a_complete_operator_run",
            ("RunId", Str(Path.GetFileName(run))), ("Status", Str("Completed")), ("GameId", report.Get("GameId")!),
            ("LastLoadId", report.Get("LoadId")!), ("NumberOfMajorEmpires", Int(ctx.SeatCount)),
            ("FirstRecordedTurn", Int(ctx.Turn)), ("LastRecordedTurn", Int(ctx.Turn)),
            ("TotalLlmCalls", Int(0)), ("TotalPromptTokens", Int(0)), ("TotalCompletionTokens", Int(0)),
            ("TotalCommandsExecuted", Int(sz)), ("TotalCommandsSucceeded", Int(sz)), ("TotalCommandsFailed", Int(0)),
            ("TotalToolCalls", Int(sz)), ("AppliedOrders", Int(sz)), ("PendingOrders", Int(0)), ("RejectedOrders", Int(0)),
            ("TurnControlRows", Int(0)), ("VerifiedQueueMembers", Int(0)), ("NonGameRows", Int(0)));
        ctx.Width = (int)ReceiptJson.ExactInt(m.Get("WorldWidth"), 1);
        ctx.Height = (int)ReceiptJson.ExactInt(m.Get("WorldHeight"), 1);
        ctx.Preparation = prep; ctx.RunDir = run; ctx.Game = report.GetStr("GameId")!; ctx.Load = report.GetStr("LoadId")!;
        ctx.StartFrame = start; ctx.EndFrame = stop; ctx.ReportSha = ReceiptJson.Sha256Lower(payload); ctx.SpecSha = ReceiptJson.Sha256Lower(raw);
        ctx.Host = build.GetStr("Host")!; ctx.Bridge = mods.GetStr("Bridge")!;

        var hashes = report.Get("ArchiveSeatSha256")!.ArrVal;
        ReceiptJson.Need(hashes.Count == ctx.SeatCount, "archive_count");
        for (int seat = 0; seat < ctx.SeatCount; seat++)
        {
            string gzPath = Path.Combine(archive, "empire_" + seat, "human_view.json.gz");
            byte[] body = ReceiptJson.ReadGzip(gzPath);
            ReceiptJson.Need(ReceiptJson.Sha256Lower(body) == ReceiptJson.DigestHex(hashes[seat]), "archive_hash");
            RVal v = ReceiptJson.Parse(body);
            Require(v.Get("Meta"), "archive_scope", ("Turn", Int(ctx.Turn)), ("SandboxFrame", Int(stop)), ("EmpireIndex", Int(seat)),
                ("GameId", Str(ctx.Game)), ("LoadId", Str(ctx.Load)), ("WorldWidth", Int(ctx.Width)), ("WorldHeight", Int(ctx.Height)),
                ("NumberOfMajorEmpires", Int(ctx.SeatCount)), ("BridgeVersion", Str("0.6.20")));
            ReceiptJson.Need((v.Get("Meta")!.Get("WorldSeed") is null || v.Get("Meta")!.Get("WorldSeed")!.IsNull) &&
                             v.Get("Map")!.GetBool("HexTilesIncluded") == true, "unsafe_view");
            if (seat == ctx.Defender || (ctx.Attacker.HasValue && seat == ctx.Attacker.Value))
            {
                ReceiptJson.Need(v.Get("Meta")!.GetBool("IsAlive") == true && v.Get("UnavailableSections")!.ArrVal.Count == 0, "participant_view_missing");
                ctx.Players[seat] = v.Get("Military")!;
                ctx.Inboxes[seat] = v.Get("EventsAndNotifications");
            }
        }
        RVal? obsReceipt = report.Get("ObservedSiegeResolution");
        ReceiptJson.Need(obsReceipt is null || obsReceipt.IsNull || ctx.Mode == "surrender" || ctx.Mode == "abandon", "unexpected_operator_receipt");
        ctx.Receipt = (obsReceipt is null || obsReceipt.IsNull) ? null : obsReceipt;
    }

    public static RVal? BattleRow(RVal section, Ctx ctx, int seat, bool optional = false)
    {
        ReceiptJson.Need(section.Get("UnavailableSections")!.ArrVal.Count == 0, "incomplete_observation");
        RVal outcome = Only(section.Get("Selections")!.ArrVal, "not_one_selection");
        if (outcome.IsNull && optional) return null;
        ReceiptJson.Need(outcome.IsObj && outcome.ObjVal.Count == 1 && outcome.Has("OwnBattle"), "not_own_battle");
        RVal b = outcome.Get("OwnBattle")!;
        string role = ctx.Attacker.HasValue && seat == ctx.Attacker.Value ? "Attacker" : "Defender";
        Require(b, "wrong_participant", ("BattleGuid", Int(ctx.Battle)), ("EmpireIndex", Int(seat)),
            ("ViewerRole", Str(role)), ("OwnGroupRole", Str(role)), ("OwnContenderVerified", Bool(true)),
            ("PlayerControlEnabled", Bool(true)), ("ForceAIControl", Bool(false)), ("IsFinished", Bool(false)));
        ReceiptJson.ExactInt(b.Get("CurrentTurn"));
        return b;
    }

    public static (string Act, string Native, RVal Params) ExpectedOrder(Ctx ctx, RVal step, RVal? own)
    {
        string tool = step.GetStr("Tool")!;
        RVal p = step.Get("Args")!;
        if (tool == "move_army" || tool == "attack")
        {
            BigInteger x = ReceiptJson.ParseUIntStr(p.Get("x"));
            BigInteger y = ReceiptJson.ParseUIntStr(p.Get("y"));
            ReceiptJson.Need(x < ctx.Width && y < ctx.Height, "wrong_coordinates");
            string tile = (x + y * ctx.Width).ToString(CultureInfo.InvariantCulture);
            if (tool == "move_army")
                return ("move_army", "OrderGoTo", Obj(("armyGuid", p.Get("armyId")!), ("tileIndex", Str(tile)), ("maxTurns", p.Get("maxTurns")!)));
            return ("create_battle", "OrderCreateBattle", Obj(("attackerArmyGuid", p.Get("armyId")!), ("tileIndex", Str(tile)), ("targetGuid", p.Get("targetId")!), ("useInstantResolve", Str("false"))));
        }
        if (tool == "diplomacy")
            return ("diplomatic_action", "OrderDiplomaticAction", Obj(("otherEmpireIndex", p.Get("empireId")!), ("action", p.Get("action")!)));
        string op = p.GetStr("action")!;
        RVal key = p.Get("battleId")!;
        if (tool == "siege_command")
        {
            string native = op switch
            {
                "assault" => "OrderBattleLaunchCityAssault",
                "continue" => "OrderBattleContinueSiege",
                "abandon" => "OrderBattleAbandonSiege",
                "surrender" => "OrderBattleSurrender",
                _ => throw new ReceiptAuditError("unexpected_step_sequence")
            };
            return ("manage_siege", native, Obj(("battleGuid", key), ("decision", Str(op))));
        }
        if (op == "retreat") return ("retreat_battle", "OrderBattleRetreat", Obj(("battleGuid", key)));
        if (op == "confirm") return ("confirm_battle", "OrderBattleConfirmation", Obj(("battleGuid", key)));
        bool deploy = op == "end_deployment";
        string phase = deploy ? "Deployment" : "ContenderRound";
        string order = deploy ? "OrderBattleEndDeployment" : "OrderBattleEndRound";
        BigInteger round = ReceiptJson.ExactInt(own!.Get("CurrentRound"), deploy ? -1L : 0L);
        Require(own, "wrong_tactical_phase", ("BattleState", Str(phase)));
        if (!deploy) Require(own, "not_acting", ("CurrentRound", Int(0)), ("OwnActing", Bool(true)));
        return ("battle_tactical", order, Obj(("battleGuid", key), ("operation", Str(op)), ("battleTurn", Str(own.Get("CurrentTurn")!.IntVal.ToString(CultureInfo.InvariantCulture))),
            ("phase", Str(phase)), ("round", Str(round.ToString(CultureInfo.InvariantCulture))), ("battleUnitGuid", Str("0")), ("tileIndex", Str("-1")), ("target", Str("")), ("from", Str("-1"))));
    }

    public static void Choice(Ctx ctx, int seat, string op, RVal own, RVal? after, RVal obs, RVal result,
        List<int> confirmed, List<object?> deployment, List<int> endRound, List<int> wait)
    {
        if (op == "retreat")
        {
            Require(own, "retreat_not_offered", ("BattleState", Str("Confirmation")), ("CanRetreatNow", Bool(true)), ("OwnConfirmationReady", Bool(false)), ("CurrentRound", Int(-1)));
            RVal item = Only(obs.Get("Returned")!.Get("Selections")!.ArrVal, "missing_retreat_observation");
            if (item.Has("OwnRetreatResult"))
            {
                ReceiptJson.Need(item.ObjVal.Count == 1, "mixed_retreat");
                RVal rep = item.Get("OwnRetreatResult")!;
                Require(rep, "wrong_retreat_observation", ("BattleGuid", Int(ctx.Battle)), ("OwnGroupRole", Str("Defender")),
                    ("ObservedAtTurn", Int(ctx.Turn)), ("SeenInFrame", obs.Get("ReturnedFrame")!), ("VictoryType", Str("Retreat")),
                    ("GroupResult", Str("Defeat")), ("NumberOfRounds", Int(0)));
                ctx.Withdrawn = ReceiptJson.ExactInt(rep.Get("NotificationId"));
                ReceiptJson.Need(rep.ObjVal.Count == 8, "wrong_retreat_observation");
            }
            else
            {
                RVal ret = BattleRow(obs.Get("Returned")!, ctx, seat)!;
                Require(ret, "retreat_not_started", ("BattleState", Str("DefenderRetreat")), ("CurrentTurn", own.Get("CurrentTurn")!), ("CurrentRound", own.Get("CurrentRound")!));
            }
            return;
        }
        if (op is "continue" or "abandon" or "surrender" or "assault")
        {
            Require(own, "not_siege", ("BattleState", Str("Siege")));
            if (op == "continue")
            {
                Require(own, "no_continue", ("CanContinueSiegeNow", Bool(true)));
                RVal st = own.Get("OwnSiege")!, en = after!.Get("OwnSiege")!;
                string role = ctx.Attacker.HasValue && seat == ctx.Attacker.Value ? "Besieger" : "Defender";
                Require(st, "not_first_action", ("ViewerRole", Str(role)), ("WaitingForBesiegerFirstAction", Bool(true)), ("WantsToContinueSiege", Bool(false)));
                Require(en, "not_recorded", ("SiegeGuid", Int(ReceiptJson.ExactInt(st.Get("SiegeGuid"), 1))), ("ViewerRole", Str(role)), ("WantsToContinueSiege", Bool(true)));
                wait.Add(seat);
            }
            else if (op is "abandon" or "surrender")
            {
                ReceiptJson.Need(after == null, "siege_still_present_on_return");
                if (op == "abandon") Require(own, "no_abandon", ("CanAbandonSiegeNow", Bool(true)));
                else Require(own, "no_surrender", ("CanSurrenderNow", Bool(true)));
            }
            else ReceiptJson.Need(after!.GetStr("BattleState") == "Confirmation", "assault_not_confirming");
            return;
        }
        if (op == "confirm")
        {
            Require(own, "not_confirmable", ("BattleState", Str("Confirmation")), ("OwnConfirmationReady", Bool(false)), ("CanConfirmNow", Bool(true)));
            Require(after, "not_confirmed", ("OwnConfirmationReady", Bool(true)));
            confirmed.Add(seat);
            return;
        }
        RVal selected;
        if (op == "end_deployment")
        {
            Require(own, "already_ready", ("DeploymentReady", Bool(false)));
            Require(after, "no_personal_transition", ("DeploymentReady", Bool(true)), ("CurrentTurn", own.Get("CurrentTurn")!));
            RVal proof = result.Get("ObservedEndDeployment")!;
            Require(proof, "not_personal_event", ("ActionId", result.Get("ActionId")!), ("EventType", Str("EndDeployment")), ("EmpireIndex", Int(seat)), ("OwnGroupRole", own.Get("OwnGroupRole")!), ("DeploymentReady", Bool(true)));
            BigInteger sel = ReceiptJson.ExactInt(proof.Get("SelectionFrame")), ev = ReceiptJson.ExactInt(proof.Get("ObservedAtFrame"));
            ReceiptJson.Need(ReceiptJson.ExactInt(obs.Get("InputFrame")) <= sel && sel <= ev && ev <= ReceiptJson.ExactInt(obs.Get("ReturnedFrame")), "event_time");
            selected = proof.Get("Selection")!;
            deployment.Add(new Dictionary<string, object?>(StringComparer.Ordinal) { ["event"] = ev, ["input"] = obs.Get("InputFrame")!.IntVal, ["returned"] = obs.Get("ReturnedFrame")!.IntVal, ["seat"] = seat, ["selection"] = sel });
        }
        else
        {
            selected = result.Get("ObservedEndRound")!;
            RVal? bc = own.Get("OwnEndRoundCount"), ac = after!.Get("OwnEndRoundCount");
            if (bc is { IsNull: false } && ac is { IsNull: false })
                ReceiptJson.Need(ReceiptJson.ExactInt(ac) == ReceiptJson.ExactInt(bc) + 1, "end_count");
            ReceiptJson.Need(after.GetStr("BattleState") == "ContenderRoundAcknowledge" ||
                (after.GetStr("BattleState") == "ContenderRound" && (after.GetBool("OwnActing") == false || ReceiptJson.ExactInt(after.Get("CurrentRound")) > own.Get("CurrentRound")!.IntVal)), "round_did_not_exit");
            endRound.Add(seat);
        }
        Require(selected, "battle_selection", ("Viewer", Int(seat)), ("GameId", Str(ctx.Game)), ("LoadId", Str(ctx.Load)), ("Turn", Int(ctx.Turn)),
            ("BattleGuid", Int(ctx.Battle)), ("Phase", own.Get("BattleState")!), ("BattleTurn", own.Get("CurrentTurn")!), ("Round", own.Get("CurrentRound")!),
            ("Unit", Int(0)), ("From", Int(-1)), ("To", Int(-1)), ("Target", Str("")), ("ReservePosition", Int(0)), ("PenultimateTileIndex", RVal.Null));
    }

    private static Dictionary<string, object?> VerifyEvidence(Ctx ctx)
    {
        var tools = ReceiptJson.ReadJournalLines(Path.Combine(ctx.RunDir, "tool_calls.jsonl"));
        var actions = ReceiptJson.ReadJournalLines(Path.Combine(ctx.RunDir, "action_audit.jsonl"));
        ReceiptJson.Need(actions.Count == tools.Count && tools.Count == ctx.Steps.Count, "extra_or_missing_orders");
        var executions = Directory.GetFiles(Path.Combine(ctx.RunDir, "turns"), "execution_subphase_*.json", SearchOption.AllDirectories)
            .ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(executions.Count == actions.Count, "incomplete_native_receipts");
        var used = new HashSet<string>(StringComparer.Ordinal);
        var confirmed = new List<int>();
        var deployment = new List<object?>();
        var endRound = new List<int>();
        var wait = new List<int>();
        var clocks = new HashSet<BigInteger>();
        BigInteger previous = BigInteger.MinusOne;
        string[] cbKeys = { "ObservedEndDeployment", "ObservedEndRound", "ObservedTargetDeath", "ObservedTargetImpact", "ObservedBuyout", "ObservedAirReport", "ObservedDisband", "ObservedLicenseChange", "ObservedPingAcknowledgement", "EngagementReceipt" };

        for (int i = 0; i < ctx.Steps.Count; i++)
        {
            int k = i + 1;
            ctx.Checking = k;
            RVal step = ctx.Steps[i], t = tools[i], a = actions[i];
            int seat = (int)ReceiptJson.ExactInt(step.Get("Seat"));
            string who = "operator-" + k;
            string receipt = ReceiptJson.DigestHex(t.Get("ReceiptId"), 32);
            ReceiptJson.Need(used.Add(receipt), "duplicate_receipt");
            var common = new[] { ("Turn", Int(ctx.Turn)), ("Round", Int(k)), ("EmpireIndex", Int(seat)), ("ToolCallId", Str(who)), ("ReceiptId", Str(receipt)) };
            Require(t, "tool_binding", common.Concat(new[] { ("ToolName", step.Get("Tool")!), ("Succeeded", Bool(true)), ("VerifiedActions", Int(1)), ("OrderRows", Int(1)), ("PendingVerification", Bool(false)), ("IsEndTurnGate", Bool(false)) }).ToArray());
            ReceiptJson.Need((t.Get("ProviderCallSequence") is null || t.Get("ProviderCallSequence")!.IsNull) && ReceiptJson.Equal(ReceiptJson.Parse(t.GetStr("ArgumentsJson")!), step.Get("Args")), "tool_changed");
            Require(a, "order_binding", common.Concat(new[] { ("PhaseKind", Str("Operator")), ("SubPhaseIndex", Int(1)), ("SubPhase", Int(k)), ("Outcome", Str("Applied")) }).ToArray());
            RVal obs = t.Get("Observation")!;
            Require(obs, "observation_binding", ("Turn", Int(ctx.Turn)), ("EmpireIndex", Int(seat)), ("GameId", Str(ctx.Game)), ("LoadId", Str(ctx.Load)), ("ActionIds", RVal.FromArr(new() { Str(who) })));
            BigInteger st = ReceiptJson.ExactInt(obs.Get("InputFrame")), sp = ReceiptJson.ExactInt(obs.Get("ReturnedFrame"));
            ReceiptJson.Need(previous <= st && st < sp && sp <= ctx.StartFrame, "out_of_order_observations");
            previous = sp;
            ReceiptJson.Need(obs.Get("Input")!.Get("UnavailableSections")!.ArrVal.Count == 0 && obs.Get("Returned")!.Get("UnavailableSections")!.ArrVal.Count == 0, "missing_domain");
            RVal? own = (k >= 4 || !ctx.Attacker.HasValue) ? BattleRow(obs.Get("Input")!, ctx, seat) : null;
            var (act, native, paramsObj) = ExpectedOrder(ctx, step, own);
            Require(a, "wrong_parameters", ("Parameters", paramsObj));
            string rawPath = Path.Combine(ctx.RunDir, "turns", ctx.Leaf, "empire_" + seat, $"execution_subphase_{k:D2}.json");
            ReceiptJson.Need(executions.Remove(rawPath), "execution_not_found");
            RVal execution = ReceiptJson.Parse(ReceiptJson.ReadRegularFile(rawPath));
            Require(execution, "execution_binding", common.Concat(new[] { ("SubPhase", Int(k)), ("SubPhaseIndex", Int(1)), ("PhaseKind", Str("Operator")) }).ToArray());
            RVal req = execution.Get("Request")!, resp = execution.Get("Response")!;
            Require(req, "wrong_turn", ("ExpectedTurn", Int(ctx.Turn)));
            Require(Only(req.Get("Commands")!.ArrVal, "expected_one_command"), "actual_command", ("ActionId", Str(who)), ("ActionType", Str(act)), ("Parameters", paramsObj));
            Require(resp, "bad_response", ("EmpireIndex", Int(seat)), ("Turn", Int(ctx.Turn)), ("TotalCommands", Int(1)), ("SucceededCount", Int(1)), ("FailedCount", Int(0)));
            RVal result = Only(resp.Get("Results")!.ArrVal, "expected_one_result");
            Require(result, "wrong_outcome", ("OutcomeKind", Int(1)));
            foreach (RVal entry in new[] { a, result })
            {
                Require(entry, "bad_native_ticket", ("ActionId", Str(who)), ("ActionType", Str(act)), ("OrderType", Str(native)), ("OrderResponse", Str("Valid")), ("PostOrderResponse", Str("Valid")), ("PostOrderResponseValue", Int(1)), ("Succeeded", Bool(true)), ("IsTimeout", Bool(false)));
                foreach (string key in cbKeys)
                {
                    bool belongs = (key == "ObservedEndDeployment" && native == "OrderBattleEndDeployment") || (key == "ObservedEndRound" && native == "OrderBattleEndRound");
                    if (belongs) ReceiptJson.Need(entry.Get(key) is { IsObj: true } && ReceiptJson.Equal(entry.Get(key), result.Get(key)), "missing_or_unmatched_callback");
                    else ReceiptJson.Need(entry.Get(key) is null || entry.Get(key)!.IsNull, "unrelated_receipt");
                }
            }
            if (act == "create_battle")
            {
                string? kind = result.GetStr("SubmittedTargetKind");
                ReceiptJson.Need((kind == "District" || kind == "MainBorough") && ReceiptJson.ExactInt(result.Get("SubmittedTargetTile")) == ReceiptJson.ParseUIntStr(paramsObj.Get("tileIndex")), "attack_target_not_bound");
            }
            if (own != null)
            {
                string op = step.Get("Args")!.GetStr("action")!;
                RVal? after = op == "retreat" ? null : BattleRow(obs.Get("Returned")!, ctx, seat, op == "surrender" || op == "abandon");
                if (after != null) ReceiptJson.Need(ReceiptJson.Equal(after.Get("CurrentTurn"), own.Get("CurrentTurn")), "different_battle_turn");
                clocks.Add(own.Get("CurrentTurn")!.IntVal);
                Choice(ctx, seat, op, own, after, obs, result, confirmed, deployment, endRound, wait);
                if (op == "surrender" || op == "abandon") ctx.Closing = (st, sp);
            }
        }
        ctx.Checking = null;
        ReceiptJson.Need(executions.Count == 0 && clocks.Count == 1, "different_engagements");
        ctx.Clock = clocks.First();
        return new Dictionary<string, object?>(StringComparer.Ordinal) { ["confirmed"] = confirmed, ["deployment"] = deployment, ["endRound"] = endRound, ["wait"] = wait };
    }

    public sealed record PhaseResult(bool? PairedResult, bool? OwnResult, Dictionary<string, object?> Fields);

    public static PhaseResult FieldPhase(Ctx ctx)
    {
        int seat = ctx.Defender;
        RVal m = ctx.Players[seat];
        var current = m.Get("ActiveBattles")!.ArrVal.Where(b => ReceiptJson.Equal(b.Get("BattleGuid"), Int(ctx.Battle))).ToList();
        var retained = m.Get("RetainedBattleResults")!.ArrVal.Where(b => ReceiptJson.Equal(b.Get("BattleGuid"), Int(ctx.Battle))).ToList();
        ReceiptJson.Need(m.Get("ActiveSieges")!.ArrVal.All(s => !ReceiptJson.Equal(s.Get("BattleGuid"), Int(ctx.Battle))), "not_field_battle");
        if (ctx.Mode == "field-retreat")
        {
            if (current.Count > 0)
            {
                RVal b = Only(current, "ambiguous_field_retreat");
                Require(b, "not_retreating", ("BattleState", Str("DefenderRetreat")), ("DefenderEmpireIndex", Int(seat)));
                Require(b.Get("ViewerTurn"), "other_withdrawal", ("EmpireIndex", Int(seat)), ("OwnContenderVerified", Bool(true)), ("ViewerRole", Str("Defender")), ("OwnGroupRole", Str("Defender")), ("BattleState", Str("DefenderRetreat")));
                var inboxRows = ctx.Inboxes.TryGetValue(seat, out RVal? ib) && ib?.Get("RecentNotifications") is { IsArr: true } rn ? rn.ArrVal : new List<RVal>();
                ReceiptJson.Need(retained.Count == 0 && !ctx.Withdrawn.HasValue && inboxRows.All(n => !NamesAftermath(n, ctx.Battle)), "premature_result");
                return new PhaseResult(null, false, new() { ["ownResult"] = false, ["pairedResult"] = null });
            }
            var row = Terminal(ctx, seat, "Defender", retained, false);
            if (row == null) return new PhaseResult(null, false, new() { ["ownResult"] = false, ["pairedResult"] = null });
            ReceiptJson.Need(row.Value.Kind == "Retreat" && row.Value.Verdict == "Defeat" && row.Value.Rounds == 0, "wrong_retreat_outcome");
            if (ctx.Withdrawn.HasValue) ReceiptJson.Need(ctx.Withdrawn.Value == row.Value.Notice, "different_retreat_notification");
            return new PhaseResult(null, true, new() { ["channel"] = row.Value.Channel, ["ownResult"] = true, ["pairedResult"] = null });
        }
        RVal fb = Only(current, "missing_field_engagement");
        Require(fb, "wrong_field_battle", ("DefenderEmpireIndex", Int(seat)), ("IsFinished", Bool(false)), ("IsAmbush", Bool(false)));
        ReceiptJson.Need(retained.Count == 0 && ReceiptJson.ExactInt(fb.Get("AttackerEmpireIndex")) >= ctx.SeatCount, "not_a_minor_battle");
        RVal vt = fb.Get("ViewerTurn")!;
        Require(vt, "wrong_defending_side", ("EmpireIndex", Int(seat)), ("BattleState", fb.Get("BattleState")!), ("OwnContenderVerified", Bool(true)), ("OwnGroupRole", Str("Defender")), ("ViewerRole", Str("Defender")), ("PlayerControlEnabled", Bool(true)), ("ForceAIControl", Bool(false)), ("CurrentTurn", Int(ctx.Clock)), ("OwnConfirmationReady", Bool(true)));
        string bs = fb.GetStr("BattleState")!;
        if (ctx.Mode == "field-deploy") ReceiptJson.Need((bs == "Deployment" || bs == "ContenderRound") && vt.GetBool("DeploymentReady") == true, "personal_deployment_not_observed");
        else ReceiptJson.Need(bs == "Confirmation" || bs == "Deployment", "unexpected_confirmation_stage");
        return new PhaseResult(null, null, new() { ["pairedResult"] = null, ["phase"] = bs });
    }

    private static (string Verdict, string Kind, BigInteger Rounds, string Channel, BigInteger Notice)? Terminal(Ctx ctx, int seat, string role, List<RVal> retained, bool siege)
    {
        ReceiptJson.Need(retained.Count == 0, "retained_is_not_a_same_turn_receipt");
        RVal? mailbox = ctx.Inboxes.TryGetValue(seat, out RVal? mb) ? mb : null;
        if (mailbox is not { IsObj: true }) return null;
        RVal? rowsNode = mailbox.Get("RecentNotifications");
        if (rowsNode is not { IsArr: true } || !ReceiptJson.Equal(mailbox.Get("NotificationCount"), Int(rowsNode.ArrVal.Count)) ||
            !ReceiptJson.Equal(mailbox.Get("UnreadableNotificationCount"), Int(0)) || mailbox.GetBool("NotificationsTruncated") != false)
            return null;
        var seen = new HashSet<BigInteger>();
        var matches = new List<RVal>();
        foreach (RVal r in rowsNode.ArrVal)
        {
            BigInteger nid = ReceiptJson.ExactInt(r.Get("NotificationId"));
            ReceiptJson.Need(seen.Add(nid), "duplicate_notification");
            Require(r, "notification_scope", ("ViewerEmpireIndex", Int(seat)), ("ObservedAtTurn", Int(ctx.Turn)));
            if (!NamesAftermath(r, ctx.Battle)) continue;
            Require(r, "wrong_notice", ("Category", Str("BattleAftermath")), ("DataType", Str("BattleAftermathNotificationData")), ("FirstSeenTurn", Int(ctx.Turn)), ("IsNewThisTurn", Bool(true)));
            ReceiptJson.Need(r.Get("Turn") is null || r.Get("Turn")!.IsNull || ReceiptJson.ExactInt(r.Get("Turn")) == ctx.Turn, "wrong_notice_turn");
            matches.Add(r);
        }
        if (matches.Count == 0) return null;
        RVal row = Only(matches, "multiple_aftermath");
        string peer = role == "Attacker" ? "Defender" : "Attacker";
        RVal fields = row.Get("Fields")!, payload = row.Get("Payload")!;
        void Scalar(string k, RVal exp, string expStr) { Require(payload, "wrong_native_value", (k, exp)); Require(fields, "wrong_display_value", (k, Str(expStr))); }
        Scalar("BattleGUID", Int(ctx.Battle), ctx.Battle.ToString(CultureInfo.InvariantCulture));
        Scalar("WasSiege", Bool(siege), siege ? "True" : "False");
        Scalar("WasAmbush", Bool(false), "False");
        Scalar(role + "EmpireIndex", Int(seat), seat.ToString(CultureInfo.InvariantCulture));
        ReceiptJson.Need(new[] { "Result", "Units", "DeadUnits" }.All(s => !fields.Has(peer + s) && !payload.Has(peer + s)), "cross_seat_result");
        int? other = ctx.Attacker.HasValue ? (seat == ctx.Defender ? ctx.Attacker : ctx.Defender) : null;
        if (fields.Has(peer + "EmpireIndex") || payload.Has(peer + "EmpireIndex"))
        {
            BigInteger obs = ReceiptJson.ExactInt(payload.Get(peer + "EmpireIndex"));
            Scalar(peer + "EmpireIndex", Int(obs), obs.ToString(CultureInfo.InvariantCulture));
            ReceiptJson.Need(obs != seat && (other.HasValue ? obs == other.Value : obs >= ctx.SeatCount), "other_battle_opponent");
        }
        foreach (string k in new[] { role + "Units", role + "DeadUnits", "NumberOfRounds" })
        {
            BigInteger v = ReceiptJson.ExactInt(payload.Get(k));
            Scalar(k, Int(v), v.ToString(CultureInfo.InvariantCulture));
        }
        ReceiptJson.Need(payload.Get(role + "DeadUnits")!.IntVal <= payload.Get(role + "Units")!.IntVal, "inconsistent_losses");
        string kind = payload.GetStr("VictoryType")!, verdict = payload.GetStr(role + "Result")!;
        Scalar("VictoryType", Str(kind), kind);
        Scalar(role + "Result", Str(verdict), verdict);
        ReceiptJson.Need(!siege && role == "Defender" && kind == "Retreat" && verdict == "Defeat" && payload.Get("NumberOfRounds")!.IntVal == 0, "wrong_retreat_outcome");
        ReceiptJson.Need(row.Get("ParticipantVerdictNotificationId") is null || row.Get("ParticipantVerdictNotificationId")!.IsNull, "unexpected_link");
        return (verdict, kind, payload.Get("NumberOfRounds")!.IntVal, "delivered", row.Get("NotificationId")!.IntVal);
    }

    private static PhaseResult FinalPhase(Ctx ctx)
    {
        if (!ctx.Attacker.HasValue) return FieldPhase(ctx);
        int a = ctx.Attacker.Value, d = ctx.Defender;
        var phases = new HashSet<string>(StringComparer.Ordinal);
        foreach (int seat in new[] { a, d })
        {
            RVal m = ctx.Players[seat];
            string role = seat == a ? "Attacker" : "Defender";
            var current = m.Get("ActiveBattles")!.ArrVal.Where(b => ReceiptJson.Equal(b.Get("BattleGuid"), Int(ctx.Battle))).ToList();
            var retained = m.Get("RetainedBattleResults")!.ArrVal.Where(b => ReceiptJson.Equal(b.Get("BattleGuid"), Int(ctx.Battle))).ToList();
            if (ctx.Mode == "surrender" || ctx.Mode == "abandon")
            {
                ReceiptJson.Need(current.Count == 0 && m.Get("ActiveSieges")!.ArrVal.All(s => !ReceiptJson.Equal(s.Get("BattleGuid"), Int(ctx.Battle))), "battle_or_siege_still_active");
                ReceiptJson.Need(retained.Count == 0, "impossible_siege_retained_report");
                var rows = ctx.Inboxes.TryGetValue(seat, out RVal? ib) && ib?.Get("RecentNotifications") is { IsArr: true } rn ? rn.ArrVal : new List<RVal>();
                ReceiptJson.Need(rows.All(r => !NamesAftermath(r, ctx.Battle)), "impossible_siege_aftermath");
                continue;
            }
            ReceiptJson.Need(retained.Count == 0, "conflicting_result");
            RVal b = Only(current, "current_battle_missing");
            Require(b, "wrong_side", ("AttackerEmpireIndex", Int(a)), ("DefenderEmpireIndex", Int(d)), ("IsFinished", Bool(false)));
            RVal vt = b.Get("ViewerTurn")!;
            string ph = b.GetStr("BattleState")!;
            phases.Add(ph);
            Require(vt, "lost_participant", ("EmpireIndex", Int(seat)), ("BattleState", Str(ph)), ("OwnContenderVerified", Bool(true)), ("ViewerRole", Str(role)), ("OwnGroupRole", Str(role)), ("PlayerControlEnabled", Bool(true)), ("ForceAIControl", Bool(false)), ("CurrentTurn", Int(ctx.Clock)));
            if (ctx.Mode == "first") ReceiptJson.Need(ph == "Deployment" && vt.GetBool("DeploymentReady") == (seat == a), "unexpected_first_stage");
            else if (ctx.Mode == "wait") ReceiptJson.Need((ph == "Siege" || ph == "SiegeContinued") && vt.GetBool("WantsToContinueSiege") == true, "own_wait_missing");
            else { Require(vt, "deployment_not_retained", ("DeploymentReady", Bool(true))); Require(b, "wrong_round", ("BattleState", Str("ContenderRound")), ("CurrentRound", Int(ctx.Mode == "next" ? 1 : 0)), ("EmpirePlayingIndex", Int(a))); }
        }
        if (ctx.Mode == "surrender" || ctx.Mode == "abandon")
        {
            if (OperatorSiege(ctx))
                return new PhaseResult(null, true, new() { ["aftermathExpected"] = false, ["hmacReverified"] = false, ["ownResult"] = true, ["pairedResult"] = null, ["resultEvidence"] = "own_order_and_delivered_loss" });
            return new PhaseResult(false, null, new() { ["aftermathExpected"] = false, ["channels"] = Array.Empty<string>(), ["pairedResult"] = false, ["resultEvidence"] = "no_bound_siege_resolution" });
        }
        ReceiptJson.Need(phases.Count == 1, "different_phases");
        return new PhaseResult(null, null, new() { ["pairedResult"] = null, ["phase"] = phases.First() });
    }

    private static bool OperatorSiege(Ctx ctx)
    {
        if (ctx.Receipt is not { IsObj: true } receipt) return false;
        bool defend = ctx.Mode == "surrender";
        int actor = defend ? ctx.Defender : ctx.Attacker!.Value;
        RVal step = ctx.Steps[^1];
        var exp = new Dictionary<string, RVal>(StringComparer.Ordinal)
        {
            ["PreparationId"] = Str(ctx.Preparation), ["GameId"] = Str(ctx.Game), ["LoadId"] = Str(ctx.Load),
            ["Turn"] = Int(ctx.Turn), ["EmpireIndex"] = Int(actor), ["BattleGuid"] = Int(ctx.Battle),
            ["OwnGroupRole"] = Str(defend ? "Defender" : "Attacker"), ["ActionId"] = Str("operator-" + ctx.Steps.Count),
            ["OwnResult"] = Str("Defeat"), ["VictoryType"] = Str("Surrender"), ["BattleState"] = Str("Finished"),
            ["OrderType"] = Str(defend ? "OrderBattleSurrender" : "OrderBattleAbandonSiege"),
        };
        ReceiptJson.Need(ReceiptJson.ExactInt(step.Get("Seat")) == actor && step.Get("Args")!.GetStr("action") == ctx.Mode, "wrong_closing_actor");
        foreach (var kv in exp) ReceiptJson.Need(receipt.Has(kv.Key) && ReceiptJson.Equal(receipt.Get(kv.Key), kv.Value), "wrong_operator_receipt");
        var allKeys = exp.Keys.Concat(new[] { "EntryFrame", "FinishFrame", "NotificationId" }).ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(receipt.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(allKeys), "extra_operator_fields");
        var (start, stop) = ctx.Closing!.Value;
        BigInteger ef = ReceiptJson.ExactInt(receipt.Get("EntryFrame")), ff = ReceiptJson.ExactInt(receipt.Get("FinishFrame"));
        ReceiptJson.Need(start <= ef && ef <= ff && ff <= stop, "wrong_closing_time");
        BigInteger marker = ReceiptJson.ExactInt(receipt.Get("NotificationId"));
        if (!ctx.Inboxes.TryGetValue(actor, out RVal? inbox) || inbox is not { IsObj: true }) return false;
        if (inbox.Get("RecentNotifications") is not { IsArr: true } rows || !ReceiptJson.Equal(inbox.Get("NotificationCount"), Int(rows.ArrVal.Count)) ||
            !ReceiptJson.Equal(inbox.Get("UnreadableNotificationCount"), Int(0)) || inbox.GetBool("NotificationsTruncated") != false) return false;
        var hits = rows.ArrVal.Where(r => ReceiptJson.ExactInt(r.Get("NotificationId")) == marker).ToList();
        if (hits.Count == 0) return false;
        RVal n = Only(hits, "reused_actor_notice");
        Require(n, "wrong_actor_notice", ("Category", Str("BattleLost")), ("DataType", Str("BattleLostNotificationData")), ("ObservedAtTurn", Int(ctx.Turn)), ("ViewerEmpireIndex", Int(actor)), ("FirstSeenTurn", Int(ctx.Turn)), ("IsNewThisTurn", Bool(true)));
        ReceiptJson.Need(n.Get("Turn") is null || n.Get("Turn")!.IsNull || ReceiptJson.ExactInt(n.Get("Turn")) == ctx.Turn, "wrong_actor_notice_turn");
        Require(n.Get("Payload"), "wrong_actor_flags", ("IsSiege", Bool(true)), ("IsRetreat", Bool(true)), ("IsAmbush", Bool(false)));
        Require(n.Get("Fields"), "wrong_actor_flag_text", ("IsSiege", Str("True")), ("IsRetreat", Str("True")), ("IsAmbush", Str("False")));
        return true;
    }

    public static bool NamesAftermath(RVal row, BigInteger battle)
    {
        if (row.GetStr("Category") != "BattleAftermath" && row.GetStr("DataType") != "BattleAftermathNotificationData") return false;
        string bStr = battle.ToString(CultureInfo.InvariantCulture);
        foreach (string k in new[] { "Fields", "Payload" })
        {
            RVal? sub = row.Get(k);
            RVal? g = sub is { IsObj: true } ? sub.Get("BattleGUID") : null;
            if (g != null && !g.IsNull && (g.IsStr ? g.StrVal : g.IsInt ? g.IntVal.ToString(CultureInfo.InvariantCulture) : "") == bStr)
                return true;
        }
        return false;
    }

    private static void CheckCommand(RVal step)
    {
        RVal? args = step.Get("Args");
        ReceiptJson.Need(args is { IsObj: true } && args.ObjVal.Values.All(v => v.IsStr), "non_text_step");
    }

    public static RVal Int(BigInteger v) => RVal.FromInt(v, v.ToString(CultureInfo.InvariantCulture));
    public static RVal Int(long v) => RVal.FromInt(v, v.ToString(CultureInfo.InvariantCulture));
    public static RVal Bool(bool v) => RVal.FromBool(v);
    public static RVal Str(string v) => RVal.FromStr(v);
    public static RVal Obj(params (string K, RVal V)[] pairs) => RVal.FromObj(pairs.ToDictionary(p => p.K, p => p.V, StringComparer.Ordinal));

    public static string WriteSortedJson(Dictionary<string, object?> map)
    {
        var sb = new StringBuilder();
        WriteAny(map, sb);
        return sb.ToString();
    }

    private static void WriteAny(object? val, StringBuilder sb)
    {
        if (val == null) { sb.Append("null"); return; }
        if (val is bool b) { sb.Append(b ? "true" : "false"); return; }
        if (val is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
        if (val is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
        if (val is BigInteger bi) { sb.Append(bi.ToString(CultureInfo.InvariantCulture)); return; }
        if (val is string s) { ReceiptJson.AppendQuoted(sb, s); return; }
        if (val is System.Collections.IEnumerable seq && val is not IDictionary<string, object?>)
        {
            sb.Append('[');
            bool first = true;
            foreach (object? item in seq) { if (!first) sb.Append(','); first = false; WriteAny(item, sb); }
            sb.Append(']');
            return;
        }
        if (val is IDictionary<string, object?> d)
        {
            sb.Append('{');
            var keys = d.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            for (int idx = 0; idx < keys.Count; idx++)
            {
                if (idx > 0) sb.Append(',');
                ReceiptJson.AppendQuoted(sb, keys[idx]);
                sb.Append(':');
                WriteAny(d[keys[idx]], sb);
            }
            sb.Append('}');
            return;
        }
        throw new InvalidOperationException("Unsupported JSON type: " + val.GetType().Name);
    }
}
