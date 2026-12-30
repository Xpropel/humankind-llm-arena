using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal static class BattlePinReceiptAudit
{
    private const string PinnedPlan = "d964ec1ec948211e9a041b0dfd2f89191e01babef093eb62323559582051f6b6";
    private const string ActionName = "ack_battle_aftermath";
    private const string TicketName = "OrderChangeNotificationStatus";
    private static readonly Regex FlagSplit = new("[|, ]+", RegexOptions.Compiled);

    public static int RunCli(string[] args)
    {
        string? spec = null, opening = null, opRoot = null, specSha = null, reportSha = null, chainSha = null;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--spec" && i + 1 < args.Length) spec = args[++i];
            else if (args[i] == "--opening" && i + 1 < args.Length) opening = args[++i];
            else if (args[i] == "--operator-root" && i + 1 < args.Length) opRoot = args[++i];
            else if (args[i] == "--spec-sha256" && i + 1 < args.Length) specSha = args[++i];
            else if (args[i] == "--report-sha256" && i + 1 < args.Length) reportSha = args[++i];
            else if (args[i] == "--receipt-chain-sha256" && i + 1 < args.Length) chainSha = args[++i];
            else
            {
                Console.Error.WriteLine($"Unknown or incomplete option: {args[i]}");
                return 2;
            }
        }
        if (spec == null || opening == null)
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-battle-pin --spec <p> --opening <p> [--operator-root <p>] [--spec-sha256 <h>] [--report-sha256 <h>] [--receipt-chain-sha256 <h>]");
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
        var (code, json) = Assess(Path.GetFullPath(spec), Path.GetFullPath(opening), Path.GetFullPath(opRoot), specSha, reportSha, chainSha);
        Console.WriteLine(json);
        return code;
    }

    public static (int Code, string Json) Assess(string specPath, string openingDir, string opRoot, string? specPin, string? reportPin, string? chainPin)
    {
        var ctx = new DeploymentReceiptAudit.Ctx();
        using var proof = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var summary = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fullBattleVerified"] = false,
            ["hmacReverified"] = false,
            ["mode"] = "pin20-retreat",
            ["officialMatchVerified"] = false,
            ["operatorsOnly"] = true,
            ["opponentActionVerified"] = false,
            ["schema"] = 1,
        };
        try
        {
            string pinKey = LoadContext(ctx, proof, specPath, openingDir, opRoot, specPin, reportPin);
            string inputStatus = VerifyEvidence(ctx, proof, pinKey, out string usedKey);
            bool immediate = VerifyFinal(ctx, usedKey);
            string chainHex = Convert.ToHexString(proof.GetHashAndReset()).ToLowerInvariant();
            if (chainPin != null)
                ReceiptJson.Need(chainHex == ReceiptJson.DigestHex(DeploymentReceiptAudit.Str(chainPin)), "receipt_chain_mismatch");

            summary["bridge"] = ctx.Bridge;
            summary["buildHost"] = ctx.Host;
            summary["dismissed"] = 1;
            summary["endFrame"] = ctx.EndFrame;
            summary["inputStatus"] = inputStatus;
            summary["modelCalls"] = 0;
            summary["operatorReportSha256"] = ctx.ReportSha;
            summary["ownPin"] = true;
            summary["ownRetreat"] = true;
            summary["receiptChainSha256"] = chainHex;
            summary["retreatNoticeAlreadyObserved"] = immediate;
            summary["specSha256"] = ctx.SpecSha;
            summary["toolOrders"] = ctx.Steps.Count;
            summary["turn"] = ctx.Turn;
            summary["verdict"] = "verified_own_retreat_and_dismissal";
            return (0, DeploymentReceiptAudit.WriteSortedJson(summary));
        }
        catch (Exception ex)
        {
            summary["ownPin"] = false;
            summary["ownRetreat"] = false;
            summary["reason"] = ex is ReceiptAuditError ? ex.Message : "invalid_or_missing_input";
            summary["step"] = ctx.Checking;
            summary["verdict"] = "not_verified";
            return (2, DeploymentReceiptAudit.WriteSortedJson(summary));
        }
    }

    private static byte[] Artifact(IncrementalHash proof, string path)
    {
        ReceiptJson.Need(!ReceiptJson.IsLink(path), "linked_artifact");
        byte[] raw = ReceiptJson.ReadRegularFile(path);
        using var sha = SHA256.Create();
        proof.AppendData(sha.ComputeHash(raw));
        return raw;
    }

    private static List<RVal> ReadJournal(IncrementalHash proof, string runDir, string name)
    {
        byte[] data = Artifact(proof, Path.Combine(runDir, name));
        ReceiptJson.Need(data.Length > 0 && data[^1] == (byte)'\n', "unfinished_journal");
        string text = ReceiptJson.Utf8Strict.GetString(data);
        var list = new List<RVal>();
        int start = 0;
        while (start < text.Length)
        {
            int nl = text.IndexOf('\n', start);
            int end = nl < 0 ? text.Length : nl;
            string line = text.Substring(start, end - start);
            if (line.EndsWith('\r')) line = line.Substring(0, line.Length - 1);
            start = nl < 0 ? text.Length : nl + 1;
            if (line.Length == 0 && nl < 0) break;
            list.Add(ReceiptJson.Parse(line));
        }
        return list;
    }

    private static string LoadContext(DeploymentReceiptAudit.Ctx ctx, IncrementalHash proof, string specFile, string opening, string operators, string? specPin, string? reportPin)
    {
        byte[] raw = Artifact(proof, specFile);
        ctx.SpecSha = ReceiptJson.Sha256Lower(raw);
        if (specPin != null) ReceiptJson.Need(ctx.SpecSha == ReceiptJson.DigestHex(DeploymentReceiptAudit.Str(specPin)), "unexpected_spec_digest");
        RVal plan = ReceiptJson.Parse(raw);
        ReceiptJson.Need(ReceiptJson.Sha256Lower(ReceiptJson.Utf8NoBom.GetBytes(ReceiptJson.Canonical(plan))) == PinnedPlan, "not_reviewed_pin_case");
        var steps = plan.Get("AtHandoff")!.ArrVal;
        var singleDict = new Dictionary<string, RVal>(plan.ObjVal, StringComparer.Ordinal) { ["AtHandoff"] = RVal.FromArr(new() { steps[0] }) };
        var p = DeploymentReceiptAudit.SelectedPlan(RVal.FromObj(singleDict));
        RVal expectedStep = DeploymentReceiptAudit.Obj(
            ("Seat", DeploymentReceiptAudit.Int(p.Defender)),
            ("Tool", DeploymentReceiptAudit.Str("acknowledge_report")),
            ("Args", DeploymentReceiptAudit.Obj(("reportId", DeploymentReceiptAudit.Str("battleResult:" + p.Battle)))));
        ReceiptJson.Need(p.Mode == "field-retreat" && !p.Attacker.HasValue && ReceiptJson.Equal(RVal.FromArr(steps.Skip(1).ToList()), RVal.FromArr(new() { expectedStep })), "invalid_pin_steps");

        string leaf = "turn_" + p.Turn.ToString("D4", CultureInfo.InvariantCulture);
        string archive = Path.Combine(opening, "turns", leaf);
        ReceiptJson.Need(Directory.Exists(archive) && !ReceiptJson.IsLink(archive), "missing_directory");
        byte[] payload = Artifact(proof, Path.Combine(archive, "operator.json"));
        ctx.ReportSha = ReceiptJson.Sha256Lower(payload);
        if (reportPin != null) ReceiptJson.Need(ctx.ReportSha == ReceiptJson.DigestHex(DeploymentReceiptAudit.Str(reportPin)), "unexpected_report_digest");
        RVal report = ReceiptJson.Parse(payload);
        string prep = ReceiptJson.DigestHex(report.Get("PreparationId"), 32);
        string stem = Path.GetFileNameWithoutExtension(specFile);
        byte[] sibling = Artifact(proof, Path.Combine(Path.GetDirectoryName(specFile)!, $"{stem}.{prep}.operator.json"));
        ReceiptJson.Need(payload.AsSpan().SequenceEqual(sibling), "operator_reports_differ");
        DeploymentReceiptAudit.SubmittedPlan(plan, report.Get("Plan"));
        DeploymentReceiptAudit.Require(report, "report_not_completed",
            ("Schema", DeploymentReceiptAudit.Int(2)), ("ConditionsMet", DeploymentReceiptAudit.Bool(true)),
            ("Failures", RVal.FromArr(new())), ("Turn", DeploymentReceiptAudit.Int(p.Turn)),
            ("FingerprintVersion", DeploymentReceiptAudit.Int(14)), ("PluginVersion", DeploymentReceiptAudit.Str("0.6.20")));
        ReceiptJson.Need(!string.IsNullOrWhiteSpace(report.GetStr("GameId")) && !string.IsNullOrWhiteSpace(report.GetStr("LoadId")), "missing_identity");
        RVal build = report.Get("Build")!, mods = report.Get("Modules")!;
        DeploymentReceiptAudit.Require(build, "component_identity", ("Game", mods), ("Contracts", mods.Get("Contracts")!));
        foreach (string k in new[] { "Bridge", "Contracts", "Simulation" }) ReceiptJson.DigestHex(mods.Get(k), 32);
        foreach (string k in new[] { "Host", "Client" }) ReceiptJson.DigestHex(build.Get(k), 32);
        ReceiptJson.DigestHex(build.Get("ManualsSha256"));
        ReceiptJson.DigestHex(report.Get("BeforeTargetOrders"));
        BigInteger start = ReceiptJson.ExactInt(report.Get("StartFrame")), end = ReceiptJson.ExactInt(report.Get("EndFrame"));
        var captures = report.Get("Captures")!.ArrVal;
        var frames = captures.Select(c => ReceiptJson.ExactInt(c.Get("SandboxFrame"))).ToList();
        string active = ReceiptJson.DigestHex(report.Get("Fingerprint"));
        ReceiptJson.Need(frames.Count >= 3 && frames.SequenceEqual(frames.OrderBy(x => x)) && frames[0] == start && frames[^1] == end &&
                         ReceiptJson.ExactInt(report.Get("DistinctCaptureFrames")) == frames.Distinct().Count() &&
                         captures.Skip(captures.Count - 3).All(c => ReceiptJson.DigestHex(c.Get("Fingerprint")) == active && c.GetBool("Automatic") == false), "unstable_handoff");

        string run = DeploymentReceiptAudit.LocateRun(operators, prep, p.Turn);
        RVal manifest = ReceiptJson.Parse(Artifact(proof, Path.Combine(run, "match_manifest.json")));
        int sz = steps.Count;
        DeploymentReceiptAudit.Require(manifest, "not_completed_operator_only",
            ("RunId", DeploymentReceiptAudit.Str(Path.GetFileName(run))), ("Status", DeploymentReceiptAudit.Str("Completed")),
            ("GameId", report.Get("GameId")!), ("LastLoadId", report.Get("LoadId")!),
            ("NumberOfMajorEmpires", DeploymentReceiptAudit.Int(p.SeatCount)),
            ("FirstRecordedTurn", DeploymentReceiptAudit.Int(p.Turn)), ("LastRecordedTurn", DeploymentReceiptAudit.Int(p.Turn)),
            ("TotalLlmCalls", DeploymentReceiptAudit.Int(0)), ("TotalPromptTokens", DeploymentReceiptAudit.Int(0)),
            ("TotalCompletionTokens", DeploymentReceiptAudit.Int(0)), ("TotalReasoningTokens", DeploymentReceiptAudit.Int(0)),
            ("TotalCachedTokens", DeploymentReceiptAudit.Int(0)), ("TotalCommandsExecuted", DeploymentReceiptAudit.Int(sz)),
            ("TotalCommandsSucceeded", DeploymentReceiptAudit.Int(sz)), ("TotalCommandsFailed", DeploymentReceiptAudit.Int(0)),
            ("TotalToolCalls", DeploymentReceiptAudit.Int(sz)), ("AppliedOrders", DeploymentReceiptAudit.Int(sz)),
            ("PendingOrders", DeploymentReceiptAudit.Int(0)), ("RejectedOrders", DeploymentReceiptAudit.Int(0)),
            ("TurnControlRows", DeploymentReceiptAudit.Int(0)), ("VerifiedQueueMembers", DeploymentReceiptAudit.Int(0)),
            ("NonGameRows", DeploymentReceiptAudit.Int(0)));
        ReceiptJson.Need(manifest.GetBool("ConfirmedGameEnd") != true && (manifest.Get("GameResult") is null || manifest.Get("GameResult")!.IsNull), "unexpected_end");
        var modelArtifacts = Directory.GetFiles(Path.Combine(run, "turns"), "llm_call*", SearchOption.AllDirectories);
        ReceiptJson.Need(modelArtifacts.Length == 0, "unexpected_model_artifact");

        ctx.Width = (int)ReceiptJson.ExactInt(manifest.Get("WorldWidth"), 1);
        ctx.Height = (int)ReceiptJson.ExactInt(manifest.Get("WorldHeight"), 1);
        var hashes = report.Get("ArchiveSeatSha256")!.ArrVal;
        ReceiptJson.Need(hashes.Count == p.SeatCount && hashes.Select(h => ReceiptJson.DigestHex(h)).Distinct(StringComparer.Ordinal).Count() == p.SeatCount, "archive_identity");
        var expectedFiles = Enumerable.Range(0, p.SeatCount).Select(s => Path.Combine(archive, "empire_" + s, "human_view.json.gz")).ToHashSet(StringComparer.Ordinal);
        var actualFiles = Directory.GetFiles(Path.Combine(opening, "turns"), "human_view.json.gz", SearchOption.AllDirectories).ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(actualFiles.SetEquals(expectedFiles), "unexpected_openings");

        ctx.Mode = p.Mode; ctx.Attacker = p.Attacker; ctx.Defender = p.Defender; ctx.Battle = p.Battle;
        ctx.Turn = p.Turn; ctx.SeatCount = p.SeatCount; ctx.Steps = steps; ctx.RunDir = run;
        ctx.Game = report.GetStr("GameId")!; ctx.Load = report.GetStr("LoadId")!;
        ctx.StartFrame = start; ctx.EndFrame = end; ctx.Leaf = leaf;
        ctx.Host = build.GetStr("Host")!; ctx.Bridge = mods.GetStr("Bridge")!;

        for (int seat = 0; seat < p.SeatCount; seat++)
        {
            byte[] body = ReceiptJson.ReadGzip(Path.Combine(archive, "empire_" + seat, "human_view.json.gz"));
            ReceiptJson.Need(ReceiptJson.Sha256Lower(body) == ReceiptJson.DigestHex(hashes[seat]), "archive_hash");
            RVal view = ReceiptJson.Parse(body);
            DeploymentReceiptAudit.Require(view.Get("Meta"), "archive_scope",
                ("Turn", DeploymentReceiptAudit.Int(ctx.Turn)), ("SandboxFrame", DeploymentReceiptAudit.Int(ctx.EndFrame)),
                ("EmpireIndex", DeploymentReceiptAudit.Int(seat)), ("GameId", DeploymentReceiptAudit.Str(ctx.Game)),
                ("LoadId", DeploymentReceiptAudit.Str(ctx.Load)), ("WorldWidth", DeploymentReceiptAudit.Int(ctx.Width)),
                ("WorldHeight", DeploymentReceiptAudit.Int(ctx.Height)), ("NumberOfMajorEmpires", DeploymentReceiptAudit.Int(ctx.SeatCount)),
                ("BridgeVersion", DeploymentReceiptAudit.Str("0.6.20")));
            ReceiptJson.Need((view.Get("Meta")!.Get("WorldSeed") is null || view.Get("Meta")!.Get("WorldSeed")!.IsNull) && view.Get("Map")!.GetBool("HexTilesIncluded") == true, "unsafe_view");
            if (seat == ctx.Defender)
            {
                ReceiptJson.Need(view.Get("Meta")!.GetBool("IsAlive") == true && view.Get("UnavailableSections")!.ArrVal.Count == 0, "incomplete_view");
                ctx.Players[seat] = view.Get("Military")!;
                ctx.Inboxes[seat] = view.Get("EventsAndNotifications");
            }
        }
        return string.Empty;
    }

    private static string PinObservation(RVal section, DeploymentReceiptAudit.Ctx ctx, string call, bool pending)
    {
        ReceiptJson.Need(section.IsObj && section.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "Selections", "UnavailableSections" }) &&
                         section.Get("UnavailableSections")!.ArrVal.Count == 0, "incomplete_pin");
        RVal row = DeploymentReceiptAudit.Only(section.Get("Selections")!.ArrVal, "missing_pin_observation");
        ReceiptJson.Need(row.IsObj && row.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "ActionId", "Battle", "Status", "ObservedAtTurn", "SameNotification", "Pending" }), "wrong_observation_shape");
        DeploymentReceiptAudit.Require(row, "different_pin",
            ("ActionId", DeploymentReceiptAudit.Str(call)), ("Battle", DeploymentReceiptAudit.Int(ctx.Battle)),
            ("ObservedAtTurn", DeploymentReceiptAudit.Int(ctx.Turn)), ("SameNotification", DeploymentReceiptAudit.Bool(true)),
            ("Pending", DeploymentReceiptAudit.Bool(pending)));
        string? st = row.GetStr("Status");
        ReceiptJson.Need(pending ? (st == "None" || st == "Read") : st == "Dismissed", "pin_status_did_not_change");
        return st!;
    }

    private static string VerifyEvidence(DeploymentReceiptAudit.Ctx ctx, IncrementalHash proof, string _, out string usedKey)
    {
        usedKey = string.Empty;
        var tools = ReadJournal(proof, ctx.RunDir, "tool_calls.jsonl");
        var actions = ReadJournal(proof, ctx.RunDir, "action_audit.jsonl");
        ReceiptJson.Need(actions.Count == tools.Count && tools.Count == ctx.Steps.Count, "extra_or_missing_orders");
        var executions = Directory.GetFiles(Path.Combine(ctx.RunDir, "turns"), "execution_subphase_*.json", SearchOption.AllDirectories)
            .ToHashSet(StringComparer.Ordinal);
        ReceiptJson.Need(executions.Count == actions.Count, "incomplete_execution_receipts");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? state = null;
        BigInteger previous = BigInteger.MinusOne;

        for (int i = 0; i < ctx.Steps.Count; i++)
        {
            int k = i + 1;
            ctx.Checking = k;
            RVal step = ctx.Steps[i], tool = tools[i], audit = actions[i];
            int seat = (int)ReceiptJson.ExactInt(step.Get("Seat"));
            string call = "operator-" + k;
            string receipt = ReceiptJson.DigestHex(tool.Get("ReceiptId"), 32);
            ReceiptJson.Need(seen.Add(receipt), "reused_receipt");
            var common = new[] { ("Turn", DeploymentReceiptAudit.Int(ctx.Turn)), ("Round", DeploymentReceiptAudit.Int(k)), ("EmpireIndex", DeploymentReceiptAudit.Int(seat)), ("ToolCallId", DeploymentReceiptAudit.Str(call)), ("ReceiptId", DeploymentReceiptAudit.Str(receipt)) };
            DeploymentReceiptAudit.Require(tool, "wrong_tool", common.Concat(new[] { ("ToolName", step.Get("Tool")!), ("Succeeded", DeploymentReceiptAudit.Bool(true)), ("VerifiedActions", DeploymentReceiptAudit.Int(1)), ("OrderRows", DeploymentReceiptAudit.Int(1)), ("PendingVerification", DeploymentReceiptAudit.Bool(false)), ("IsEndTurnGate", DeploymentReceiptAudit.Bool(false)) }).ToArray());
            ReceiptJson.Need((tool.Get("ProviderCallSequence") is null || tool.Get("ProviderCallSequence")!.IsNull) && string.IsNullOrEmpty(tool.GetStr("ErrorCode")), "uncertain_tool");
            var detail = common.Concat(new[] { ("PhaseKind", DeploymentReceiptAudit.Str("Operator")), ("SubPhaseIndex", DeploymentReceiptAudit.Int(1)), ("SubPhase", DeploymentReceiptAudit.Int(k)) }).ToArray();
            DeploymentReceiptAudit.Require(audit, "wrong_order", detail.Concat(new[] { ("Outcome", DeploymentReceiptAudit.Str("Applied")) }).ToArray());
            RVal obs = tool.Get("Observation")!;
            DeploymentReceiptAudit.Require(obs, "observation_identity", ("Turn", DeploymentReceiptAudit.Int(ctx.Turn)), ("EmpireIndex", Int(seat)), ("GameId", DeploymentReceiptAudit.Str(ctx.Game)), ("LoadId", DeploymentReceiptAudit.Str(ctx.Load)), ("ActionIds", RVal.FromArr(new() { DeploymentReceiptAudit.Str(call) })));
            BigInteger start = ReceiptJson.ExactInt(obs.Get("InputFrame")), stop = ReceiptJson.ExactInt(obs.Get("ReturnedFrame"));
            ReceiptJson.Need(previous <= start && start < stop && stop <= ctx.StartFrame, "out_of_order_observations");
            previous = stop;
            ReceiptJson.Need(obs.Get("Input")!.Get("UnavailableSections")!.ArrVal.Count == 0 && obs.Get("Returned")!.Get("UnavailableSections")!.ArrVal.Count == 0, "missing_domain");
            RVal args = ReceiptJson.Parse(tool.GetStr("ArgumentsJson")!);
            string act, native;
            RVal paramsObj;
            if (k == 1)
            {
                ReceiptJson.Need(ReceiptJson.Equal(args, step.Get("Args")), "opening_args");
                (act, native, paramsObj) = DeploymentReceiptAudit.ExpectedOrder(ctx, step, null);
            }
            else
            {
                ReceiptJson.Need(args.IsObj && args.ObjVal.Count == 1 && args.Has("reportId"), "non_pin_order");
                string keyHex = ReceiptJson.DigestHex(args.Get("reportId"));
                ReceiptJson.Need(keyHex.ToUpperInvariant() == args.GetStr("reportId"), "invalid_pin_token");
                usedKey = args.GetStr("reportId")!;
                act = ActionName; native = TicketName; paramsObj = args;
                state = PinObservation(obs.Get("Input")!, ctx, call, true);
                PinObservation(obs.Get("Returned")!, ctx, call, false);
            }
            DeploymentReceiptAudit.Require(audit, "wrong_parameters", ("Parameters", paramsObj));
            string execPath = Path.Combine(ctx.RunDir, "turns", ctx.Leaf, "empire_" + seat, $"execution_subphase_{k:D2}.json");
            ReceiptJson.Need(executions.Remove(execPath), "no_execution");
            RVal exec = ReceiptJson.Parse(Artifact(proof, execPath));
            DeploymentReceiptAudit.Require(exec, "execution_binding", detail);
            RVal req = exec.Get("Request")!, resp = exec.Get("Response")!;
            DeploymentReceiptAudit.Require(req, "wrong_turn", ("ExpectedTurn", DeploymentReceiptAudit.Int(ctx.Turn)));
            RVal cmd = DeploymentReceiptAudit.Only(req.Get("Commands")!.ArrVal, "not_one_command");
            ReceiptJson.Need(cmd.ObjVal.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "ActionId", "ActionType", "Parameters" }), "extra_command_fields");
            DeploymentReceiptAudit.Require(cmd, "different_request", ("ActionId", DeploymentReceiptAudit.Str(call)), ("ActionType", DeploymentReceiptAudit.Str(act)), ("Parameters", paramsObj));
            DeploymentReceiptAudit.Require(resp, "bad_response", ("EmpireIndex", Int(seat)), ("Turn", Int(ctx.Turn)), ("TotalCommands", Int(1)), ("SucceededCount", Int(1)), ("FailedCount", Int(0)));
            RVal result = DeploymentReceiptAudit.Only(resp.Get("Results")!.ArrVal, "not_one_result");
            DeploymentReceiptAudit.Require(result, "wrong_outcome", ("OutcomeKind", Int(1)));
            foreach (RVal rec in new[] { audit, result })
            {
                DeploymentReceiptAudit.Require(rec, "bad_native_receipt", ("ActionId", DeploymentReceiptAudit.Str(call)), ("ActionType", DeploymentReceiptAudit.Str(act)), ("OrderType", DeploymentReceiptAudit.Str(native)), ("OrderResponse", DeploymentReceiptAudit.Str("Valid")), ("PostOrderResponse", DeploymentReceiptAudit.Str("Valid")), ("PostOrderResponseValue", Int(1)), ("Succeeded", DeploymentReceiptAudit.Bool(true)), ("IsTimeout", DeploymentReceiptAudit.Bool(false)));
                ReceiptJson.Need(rec.ObjVal.All(kv => (!kv.Key.StartsWith("Observed", StringComparison.Ordinal) && kv.Key != "EngagementReceipt") || kv.Value.IsNull), "unrelated_callback");
                ReceiptJson.Need(string.IsNullOrEmpty(rec.GetStr("FailureCode")) &&
                                 (rec.Get("EngineFailureFlags") is null || rec.Get("EngineFailureFlags")!.IsNull || (rec.Get("EngineFailureFlags")!.IsArr && rec.Get("EngineFailureFlags")!.ArrVal.Count == 0)) &&
                                 (rec.Get("SubmittedTargetTile") is null || rec.Get("SubmittedTargetTile")!.IsNull) &&
                                 (rec.Get("SubmittedTargetKind") is null || rec.Get("SubmittedTargetKind")!.IsNull) &&
                                 (rec.Get("SubmittedVisibleSettlement") is null || rec.Get("SubmittedVisibleSettlement")!.IsNull) &&
                                 (rec.Get("PathResultStatus") is null || rec.Get("PathResultStatus")!.IsNull), "conflicting_order_result");
            }
            if (k == 1)
            {
                RVal own = DeploymentReceiptAudit.BattleRow(obs.Get("Input")!, ctx, seat)!;
                ReceiptJson.Need(own.GetBool("OwnRetreatInProgress") != true, "retreat_already_started");
                DeploymentReceiptAudit.Choice(ctx, seat, "retreat", own, null, obs, result, new(), new(), new(), new());
                ctx.Closing = (start, start);
                ctx.Clock = own.Get("CurrentTurn")!.IntVal;
            }
        }
        ReceiptJson.Need(executions.Count == 0 && state != null, "missing_pin_receipt");
        ctx.Checking = null;
        return state!;
    }

    private static bool VerifyFinal(DeploymentReceiptAudit.Ctx ctx, string usedKey)
    {
        int seat = ctx.Defender;
        BigInteger battle = ctx.Battle;
        RVal m = ctx.Players[seat];
        foreach (string key in new[] { "ActiveBattles", "ActiveSieges", "RetainedBattleResults" })
        {
            ReceiptJson.Need(m.Get(key) is { IsArr: true } arr && arr.ArrVal.All(r => ReceiptJson.ExactInt(r.Get("BattleGuid")) != battle), "battle_not_closed");
        }
        ReceiptJson.Need(m.Get("ReportAcknowledgements") is { IsArr: true } reps && reps.ArrVal.All(r =>
            r.IsObj &&
            !MatchesBattle(r.Get("ResultBattleGuid"), battle) &&
            r.GetStr("ReportId") != usedKey), "pin_still_pending");
        RVal mailbox = ctx.Inboxes[seat]!;
        var rows = mailbox.Get("RecentNotifications")!.ArrVal;
        DeploymentReceiptAudit.Require(mailbox, "incomplete_mailbox", ("NotificationCount", Int(rows.Count)), ("UnreadableNotificationCount", Int(0)), ("NotificationsTruncated", DeploymentReceiptAudit.Bool(false)));
        var outcome = DeploymentReceiptAudit.FieldPhase(ctx);
        ReceiptJson.Need(outcome.OwnResult == true && outcome.Fields.TryGetValue("channel", out object? ch) && ch as string == "delivered", "missing_direct_retreat_result");
        RVal notice = DeploymentReceiptAudit.Only(rows.Where(n => n.GetStr("DataType") == "BattleAftermathNotificationData" && n.Get("Fields")!.GetStr("BattleGUID") == battle.ToString(CultureInfo.InvariantCulture)).ToList(), "no_unique_dismissed_notice");
        DeploymentReceiptAudit.Require(notice, "not_dismissed", ("Status", DeploymentReceiptAudit.Str("Dismissed")), ("ViewerEmpireIndex", Int(seat)), ("ObservedAtTurn", Int(ctx.Turn)), ("FirstSeenTurn", Int(ctx.Turn)), ("IsNewThisTurn", DeploymentReceiptAudit.Bool(true)), ("Category", DeploymentReceiptAudit.Str("BattleAftermath")));
        string? flags = notice.GetStr("Flags");
        var names = flags != null ? FlagSplit.Split(flags.Trim()).Where(x => x.Length > 0).ToList() : new List<string>();
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "None", "Juicyness", "NarratorRead", "UsedToBeDeletionLocked" };
        ReceiptJson.Need(names.Count > 0 && names.All(allowed.Contains) && names.Distinct(StringComparer.Ordinal).Count() == names.Count &&
                         (!names.Contains("None") || names.Count == 1), "locked_or_obsolete");
        foreach (var (tbl, asStr) in new[] { ("Fields", true), ("Payload", false) })
        {
            RVal row = notice.Get(tbl)!;
            RVal seatVal = asStr ? DeploymentReceiptAudit.Str(seat.ToString(CultureInfo.InvariantCulture)) : Int(seat);
            RVal zeroVal = asStr ? DeploymentReceiptAudit.Str("0") : Int(0);
            DeploymentReceiptAudit.Require(row, "participant_mismatch", ("DefenderEmpireIndex", seatVal), ("VictoryType", DeploymentReceiptAudit.Str("Retreat")), ("DefenderResult", DeploymentReceiptAudit.Str("Defeat")), ("NumberOfRounds", zeroVal));
            if (row.Has("AttackerEmpireIndex"))
            {
                BigInteger atk = asStr ? BigInteger.Parse(row.GetStr("AttackerEmpireIndex")!, CultureInfo.InvariantCulture) : row.Get("AttackerEmpireIndex")!.IntVal;
                ReceiptJson.Need(atk >= ctx.SeatCount, "not_minor_field_case");
            }
            ReceiptJson.Need(row.ObjVal.Keys.All(k => !k.StartsWith("Attacker", StringComparison.Ordinal) || k == "AttackerEmpireIndex"), "foreign_result_data");
        }
        return ctx.Withdrawn.HasValue;
    }

    private static bool MatchesBattle(RVal? node, BigInteger battle) =>
        node != null && !node.IsNull && ((node.IsInt && node.IntVal == battle) || (node.IsStr && node.StrVal == battle.ToString(CultureInfo.InvariantCulture)));

    private static RVal Int(long v) => DeploymentReceiptAudit.Int(v);
}
