using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Full C# port of tools/ScenarioBank/test_battle_pin20.py (all 8 synthetic operator audit suites
/// exercising live PlayerDataAudit.dll --audit-battle-pin and --audit-deployment cross-checks,
/// plus unconditional spec and token-hygiene checks).
/// </summary>
public static class SbTestBattlePin20Port
{
    private const int Unset = 0 - 1;

    private sealed class PinTrial : IDisposable
    {
        public readonly SbTestDeploymentReceiptsPort.DeploymentTrial Base;
        public JsonObject Notice;
        public string SpecPath;

        public PinTrial(string repoRoot, bool read = false, bool immediate = true)
        {
            Base = new SbTestDeploymentReceiptsPort.DeploymentTrial(repoRoot, "field20-retreat", field: true);
            Base.OpeningDir = Path.Combine(Base.Tmp, "pin-opening");
            Base.ArchiveDir = Path.Combine(Base.OpeningDir, "turns", "turn_0147");
            Directory.CreateDirectory(Base.ArchiveDir);
            Notice = Base.Players[1]["EventsAndNotifications"]!["RecentNotifications"]![0]!.AsObject();
            Notice["Status"] = "Dismissed";
            Notice["Flags"] = "UsedToBeDeletionLocked";
            Base.Players[1]["Military"]!["ActiveSieges"] = new JsonArray();
            Base.Players[1]["Military"]!["ReportAcknowledgements"] = new JsonArray();
            SpecPath = Path.Combine(Base.Tmp, "pin20-retreat.example.json");
            File.Copy(Path.Combine(Base.CasesDir, "pin20-retreat.example.json"), SpecPath, overwrite: true);
            Base.SpecPath = SpecPath;
            Base.Plan = ScenarioJson.ReadStrictObject(SpecPath);
            JsonObject planCopy = SbTestDeploymentReceiptsPort.CloneObj(Base.Plan);
            planCopy["Stocks"] = new JsonArray();
            planCopy["BeforeHandoff"] = new JsonArray();
            planCopy["NewGame"] = null;
            planCopy["Players"] = null;
            planCopy["TimeoutSeconds"] = 21600;
            foreach (JsonObject s in planCopy["AtHandoff"]!.AsArray().OfType<JsonObject>())
            {
                s["Turn"] = Unset;
                s["ExpectedPurchased"] = null;
            }
            Base.Report["Plan"] = planCopy;
            foreach (string key in new[] { "TotalToolCalls", "TotalCommandsExecuted", "TotalCommandsSucceeded", "AppliedOrders" })
                Base.Manifest[key] = 2;
            Base.Manifest["TotalReasoningTokens"] = 0;
            Base.Manifest["TotalCachedTokens"] = 0;
            Base.Manifest["ConfirmedGameEnd"] = false;
            if (!immediate)
            {
                JsonObject battle = SbTestDeploymentReceiptsPort.CloneObj(SbTestDeploymentReceiptsPort.Sel0(Base.Tools[0], "Input")!);
                battle["BattleState"] = "DefenderRetreat";
                battle["CanRetreatNow"] = false;
                battle["OwnRetreatInProgress"] = true;
                Base.Tools[0]["Observation"]!["Returned"]!["Selections"] = new JsonArray(new JsonObject { ["OwnBattle"] = battle });
            }
            const string call = "operator-2";
            string token = new string('F', 64);
            var args = new JsonObject { ["reportId"] = token };
            string rid = 2.ToString("x32");
            var cmd = new JsonObject { ["ActionId"] = call, ["ActionType"] = "ack_battle_aftermath", ["Parameters"] = SbTestDeploymentReceiptsPort.CloneObj(args) };
            var res = new JsonObject
            {
                ["ActionId"] = call, ["ActionType"] = "ack_battle_aftermath", ["PostOrderResponse"] = "Valid",
                ["PostOrderResponseValue"] = 1, ["OrderResponse"] = "Valid", ["OrderType"] = "OrderChangeNotificationStatus",
                ["Succeeded"] = true, ["IsTimeout"] = false, ["OutcomeKind"] = 1
            };
            static JsonObject Section(bool pending, bool isRead) => new()
            {
                ["UnavailableSections"] = new JsonArray(),
                ["Selections"] = new JsonArray(new JsonObject
                {
                    ["ActionId"] = call, ["Battle"] = 7826,
                    ["Status"] = pending ? (isRead ? "Read" : "None") : "Dismissed",
                    ["SameNotification"] = true, ["Pending"] = pending, ["ObservedAtTurn"] = 147
                })
            };
            var obs = new JsonObject
            {
                ["Turn"] = 147, ["GameId"] = "game", ["LoadId"] = "scope", ["EmpireIndex"] = 1,
                ["InputFrame"] = 12, ["ReturnedFrame"] = 15, ["ActionIds"] = new JsonArray(call),
                ["Input"] = Section(true, read), ["Returned"] = Section(false, read)
            };
            var ord = new JsonObject
            {
                ["Turn"] = 147, ["Round"] = 2, ["EmpireIndex"] = 1, ["ToolCallId"] = call, ["ReceiptId"] = rid,
                ["SubPhase"] = 2, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Operator", ["Outcome"] = "Applied",
                ["Parameters"] = SbTestDeploymentReceiptsPort.CloneObj(args)
            };
            foreach (var kv in res) ord[kv.Key] = kv.Value?.DeepClone();
            Base.Orders.Add(ord);
            Base.Tools.Add(new JsonObject
            {
                ["Turn"] = 147, ["Round"] = 2, ["EmpireIndex"] = 1, ["ToolCallId"] = call, ["ReceiptId"] = rid,
                ["ToolName"] = "acknowledge_report", ["ArgumentsJson"] = args.ToJsonString(),
                ["Observation"] = obs, ["Succeeded"] = true, ["IsEndTurnGate"] = false,
                ["VerifiedActions"] = 1, ["OrderRows"] = 1, ["PendingVerification"] = false, ["ProviderCallSequence"] = null
            });
            Base.Executions.Add(new JsonObject
            {
                ["Turn"] = 147, ["Round"] = 2, ["EmpireIndex"] = 1, ["ToolCallId"] = call, ["ReceiptId"] = rid,
                ["SubPhase"] = 2, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Operator",
                ["Request"] = new JsonObject { ["ExpectedTurn"] = 147, ["Commands"] = new JsonArray(cmd) },
                ["Response"] = new JsonObject { ["EmpireIndex"] = 1, ["Turn"] = 147, ["TotalCommands"] = 1, ["SucceededCount"] = 1, ["FailedCount"] = 0, ["Results"] = new JsonArray(res) }
            });
            Base.Flush();
        }

        public void ReplaceToken(string value)
        {
            var args = new JsonObject { ["reportId"] = value };
            Base.Tools[1]["ArgumentsJson"] = args.ToJsonString();
            Base.Orders[1]["Parameters"] = SbTestDeploymentReceiptsPort.CloneObj(args);
            Base.Executions[1]["Request"]!["Commands"]![0]!["Parameters"] = SbTestDeploymentReceiptsPort.CloneObj(args);
        }

        public (int Code, JsonObject Json, string StdErr) VerifyPin(string pdaDll, string repoRoot, string? specSha = null, string? reportSha = null, string? chainSha = null)
        {
            var cli = new List<string> { "--audit-battle-pin", "--spec", SpecPath, "--opening", Base.OpeningDir, "--operator-root", Base.OperatorDir };
            if (specSha != null) { cli.Add("--spec-sha256"); cli.Add(specSha); }
            if (reportSha != null) { cli.Add("--report-sha256"); cli.Add(reportSha); }
            if (chainSha != null) { cli.Add("--receipt-chain-sha256"); cli.Add(chainSha); }
            var (code, stdout, stderr) = SbTestDeploymentReceiptsPort.InvokePda(pdaDll, repoRoot, cli.ToArray());
            return (code, ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(stdout.Trim())), stderr);
        }

        public void Dispose() => Base.Dispose();
    }

    public static int RunSelfTest(string repoRoot)
    {
        string casesDir = Path.Combine(repoRoot, "docs", "cases");
        string retreatPath = Path.Combine(casesDir, "pin20-retreat.example.json");
        string surrenderPath = Path.Combine(casesDir, "pin20-surrender.example.json");
        ScenarioJson.Check(File.Exists(retreatPath) && File.Exists(surrenderPath), "pin20 example specs exist");
        JsonObject retreatSpec = ScenarioJson.ReadStrictObject(retreatPath, rejectDuplicateKeys: true);
        JsonObject surrenderSpec = ScenarioJson.ReadStrictObject(surrenderPath, rejectDuplicateKeys: true);
        ScenarioJson.Check(ScenarioJson.GetArr(retreatSpec, "AtHandoff") is JsonArray rAh && rAh.Count == 2 &&
                           SbTestDeploymentReceiptsPort.IsInt(retreatSpec["TargetTurn"], 147), "pin20-retreat spec has 2 steps at T147");
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(surrenderSpec, "SourceTitle") != null ||
                           ScenarioJson.GetArr(surrenderSpec, "AtHandoff") is JsonArray sAh && sAh.Count > 0, "pin20-surrender spec valid");

        string goodToken = new string('F', 64);
        ScenarioJson.Check(ScenarioJson.IsHex64(goodToken, upperOnly: true) && goodToken.Any(c => c != '0'), "valid reportId token");
        ScenarioJson.Check(!ScenarioJson.IsHex64("battleResult:7826", upperOnly: true) && !ScenarioJson.IsHex64(new string('a', 64), upperOnly: true), "bad tokens rejected");
        bool dup = false;
        try { ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes("{\"reportId\":\"x\",\"reportId\":\"" + goodToken + "\"}")); } catch (InvalidDataException) { dup = true; }
        ScenarioJson.Check(dup, "duplicate reportId JSON key rejected");

        string? pdaDll = SbTestDeploymentReceiptsPort.FindPdaDll(repoRoot);
        if (pdaDll == null) { Console.WriteLine("SbTestBattlePin20Port self-test: 2/2 structural passed (PlayerDataAudit.dll absent; 8 live suites skipped)"); return 0; }

        void Rejected(PinTrial v, string label)
        {
            var (code, fact, _) = v.VerifyPin(pdaDll, repoRoot);
            ScenarioJson.Check(code == 2 && SbTestDeploymentReceiptsPort.IsFalse(fact["ownPin"]) &&
                               SbTestDeploymentReceiptsPort.IsFalse(fact["ownRetreat"]) &&
                               !fact.ToJsonString().Contains(goodToken, StringComparison.Ordinal), label);
        }
        void Refused(Action<PinTrial> fn, string label)
        {
            using var v = new PinTrial(repoRoot);
            fn(v); v.Base.Flush(); Rejected(v, label);
        }

        var suites = new (string Name, Action Run)[]
        {
            ("test_read_and_unread_with_immediate_notice_or_real_retreat_phase", () => {
                foreach (bool read in new[] { true, false })
                    foreach (bool immediate in new[] { true, false })
                    {
                        using var v = new PinTrial(repoRoot, read, immediate);
                        var (code, proof, _) = v.VerifyPin(pdaDll, repoRoot);
                        ScenarioJson.Check(code == 0 && SbTestDeploymentReceiptsPort.IsTrue(proof["ownPin"]) &&
                            SbTestDeploymentReceiptsPort.IsTrue(proof["ownRetreat"]) &&
                            ScenarioJson.IsBool(proof["retreatNoticeAlreadyObserved"], out bool imm) && imm == immediate &&
                            SbTestDeploymentReceiptsPort.IsInt(proof["dismissed"], 1) &&
                            ScenarioJson.GetStrOrNull(proof, "inputStatus") == (read ? "Read" : "None") &&
                            SbTestDeploymentReceiptsPort.IsFalse(proof["officialMatchVerified"]) &&
                            SbTestDeploymentReceiptsPort.IsFalse(proof["fullBattleVerified"]) &&
                            SbTestDeploymentReceiptsPort.IsFalse(proof["hmacReverified"]) &&
                            SbTestDeploymentReceiptsPort.IsFalse(proof["opponentActionVerified"]), "proof fields");
                        ScenarioJson.Check(v.Base.Verify(pdaDll, repoRoot).Code == 2, "deploy cross-check fails");
                        string raw = proof.ToJsonString();
                        foreach (string forbidden in new[] { goodToken, "scope", "NotificationId", "reportId" })
                            ScenarioJson.Check(!raw.Contains(forbidden, StringComparison.Ordinal), "leaked " + forbidden);
                        string? rSha = ScenarioJson.GetStrOrNull(proof, "operatorReportSha256");
                        string? sSha = ScenarioJson.GetStrOrNull(proof, "specSha256");
                        ScenarioJson.Check(v.VerifyPin(pdaDll, repoRoot, sSha, rSha).Code == 0, "matching pins");
                        ScenarioJson.Check(v.VerifyPin(pdaDll, repoRoot, sSha, new string('A', 64)).Code == 2, "bad reportSha");
                        ScenarioJson.Check(v.VerifyPin(pdaDll, repoRoot, new string('A', 64), rSha).Code == 2, "bad specSha");
                    }
            }),
            ("test_surrender_has_no_native_delivery_and_must_never_qualify", () => {
                using var v = new PinTrial(repoRoot); v.SpecPath = surrenderPath;
                var (code, fact, _) = v.VerifyPin(pdaDll, repoRoot);
                ScenarioJson.Check(code == 2 && ScenarioJson.GetStrOrNull(fact, "reason") == "not_reviewed_pin_case" &&
                                   SbTestDeploymentReceiptsPort.IsFalse(fact["ownPin"]), "surrender refused");
            }),
            ("test_retreat_order_is_mandatory_and_turn_round_and_scope_match", () => {
                Action<PinTrial>[] edits = {
                    v => v.Base.Tools[0]["ArgumentsJson"] = "{}", v => v.Base.Orders[0]["OrderResponse"] = "Invalid",
                    v => v.Base.Executions[0]["Response"]!["Results"]![0]!["OrderType"] = "OrderBattleSurrender",
                    v => SbTestDeploymentReceiptsPort.Sel0(v.Base.Tools[0], "Input")!["CanRetreatNow"] = false,
                    v => SbTestDeploymentReceiptsPort.Sel0(v.Base.Tools[0], "Input")!["OwnRetreatInProgress"] = true,
                    v => SbTestDeploymentReceiptsPort.Sel0(v.Base.Tools[0], "Input")!["CurrentRound"] = 0,
                    v => SbTestDeploymentReceiptsPort.Sel0(v.Base.Tools[0], "Input")!["BattleGuid"] = 123,
                    v => SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ArrAt(SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ObjAt(v.Base.Tools[0], "Observation"), "Returned"), "Selections")?[0], "OwnRetreatResult")!["NumberOfRounds"] = 1,
                    v => SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ArrAt(SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ObjAt(v.Base.Tools[0], "Observation"), "Returned"), "Selections")?[0], "OwnRetreatResult")!["AttackerResult"] = "Victory",
                    v => SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ArrAt(SbTestDeploymentReceiptsPort.ObjAt(SbTestDeploymentReceiptsPort.ObjAt(v.Base.Tools[0], "Observation"), "Returned"), "Selections")?[0], "OwnRetreatResult")!["NotificationId"] = 20,
                    v => v.Base.Report["Plan"]!["AtHandoff"]![0]!["Seat"] = 2,
                    v => v.Base.Report["Plan"]!["AtHandoff"]![1]!["Args"]!["reportId"] = "battleResult:07826",
                    v => v.Base.Report["Plan"]!["Players"] = new JsonObject(),
                    v => v.Base.Tools[1]["ProviderCallSequence"] = 0,
                    v => v.Base.Manifest["TotalReasoningTokens"] = 1,
                    v => v.Base.Manifest["TotalLlmCalls"] = 1,
                    v => v.Base.Tools.Add(SbTestDeploymentReceiptsPort.CloneObj(v.Base.Tools[^1])),
                    v => v.Base.Report["Captures"]![1]!["Automatic"] = true
                };
                for (int i = 0; i < edits.Length; i++) Refused(edits[i], "retreat edit #" + i);
            }),
            ("test_token_must_match_all_three_records_and_cannot_be_a_public_id", () => {
                Action<PinTrial>[] edits = {
                    v => v.ReplaceToken("battleResult:7826"), v => v.ReplaceToken(new string('0', 64)),
                    v => v.ReplaceToken("19"), v => v.ReplaceToken(new string('a', 64)),
                    v => v.Base.Executions[1]["Request"]!["Commands"]![0]!["Parameters"]!["reportId"] = new string('C', 64),
                    v => v.Base.Executions[1]["Request"]!["Commands"]!.AsArray().Add(new JsonObject()),
                    v => v.Base.Executions[1]["Response"]!["Results"]![0]!["OutcomeKind"] = 0,
                    v => v.Base.Orders[1]["Parameters"] = new JsonObject { ["notificationId"] = "19" },
                    v => v.Base.Orders[1]["ObservedPingAcknowledgement"] = "other",
                    v => v.Base.Orders[1]["OrderType"] = "OrderBattleResultAcknowledge",
                    v => v.Base.Tools[1]["ArgumentsJson"] = "{\"reportId\":\"x\",\"reportId\":\"" + goodToken + "\"}",
                    v => v.Base.Executions[1]["ReceiptId"] = new string('0', 32),
                    v => v.Base.Executions[1]["Response"]!["EmpireIndex"] = 2,
                    v => v.Base.Orders[1]["IsTimeout"] = true,
                    v => v.Base.Tools[1]["PendingVerification"] = true
                };
                for (int i = 0; i < edits.Length; i++) Refused(edits[i], "token edit #" + i);
            }),
            ("test_chain_pin_detects_consistent_token_replacement_without_claiming_to_recompute_hmac", () => {
                using var v = new PinTrial(repoRoot);
                var (code, proof, _) = v.VerifyPin(pdaDll, repoRoot);
                ScenarioJson.Check(code == 0 && SbTestDeploymentReceiptsPort.IsFalse(proof["hmacReverified"]), "chain baseline");
                string? chain = ScenarioJson.GetStrOrNull(proof, "receiptChainSha256");
                v.ReplaceToken(new string('E', 64)); v.Base.Flush();
                ScenarioJson.Check(v.VerifyPin(pdaDll, repoRoot, chainSha: chain).Code == 2, "chain mismatch rejected");
            }),
            ("test_pin_keeps_identity_until_observed_dismissal", () => {
                foreach (var (sec, f, val) in new (string, string, JsonNode)[] { ("Input", "Pending", false), ("Input", "Status", "Dismissed"), ("Input", "SameNotification", false), ("Returned", "Status", "Read"), ("Returned", "Pending", true), ("Returned", "SameNotification", false), ("Returned", "Battle", 7827), ("Returned", "ObservedAtTurn", 146), ("Returned", "ActionId", "operator-1"), ("Returned", "Pending", 0), ("Input", "NotificationId", 19) })
                    Refused(v => v.Base.Tools[1]["Observation"]![sec]!["Selections"]![0]![f] = val.DeepClone(), sec + "." + f);
                Action<PinTrial>[] obsEdits = {
                    v => v.Base.Tools[1]["Observation"]!["LoadId"] = "other",
                    v => v.Base.Tools[1]["Observation"]!["EmpireIndex"] = 2,
                    v => v.Base.Tools[1]["Observation"]!["ReturnedFrame"] = 12,
                    v => v.Base.Tools[1]["Observation"]!["InputFrame"] = 8,
                    v => v.Base.Tools[1]["Observation"]!["Returned"]!["Selections"] = new JsonArray((JsonNode?)null),
                    v => v.Base.Tools[1]["Observation"]!["Returned"]!["UnavailableSections"] = new JsonArray("Diplomacy")
                };
                for (int i = 0; i < obsEdits.Length; i++) Refused(obsEdits[i], "obs edit #" + i);
            }),
            ("test_final_notification_is_not_inferred_from_disappearance_or_other_seat", () => {
                Action<PinTrial>[] edits = {
                    v => v.Base.Players[1]["Meta"]!["LoadId"] = "elsewhere",
                    v => v.Base.Players[2]["Meta"]!["WorldSeed"] = 1,
                    v => v.Base.Players[1]["Military"]!["ReportAcknowledgements"]!.AsArray().Add(new JsonObject { ["ResultBattleGuid"] = 7826 }),
                    v => v.Base.Players[1]["Military"]!["ReportAcknowledgements"]!.AsArray().Add(new JsonObject { ["ReportId"] = goodToken }),
                    v => v.Base.Players[1]["Military"]!["ActiveSieges"]!.AsArray().Add(new JsonObject { ["BattleGuid"] = 7826 }),
                    v => v.Base.Players[1]["EventsAndNotifications"]!["NotificationsTruncated"] = true,
                    v => v.Base.Players[1]["EventsAndNotifications"]!["UnreadableNotificationCount"] = 1,
                    v => v.Notice["Status"] = "Read",
                    v => v.Notice["Flags"] = "DeletionLock|NarratorRead",
                    v => v.Notice["Flags"] = "Obsolete",
                    v => v.Notice["Flags"] = "0x00000010",
                    v => v.Notice["FirstSeenTurn"] = 146,
                    v => v.Notice["ViewerEmpireIndex"] = 2,
                    v => v.Notice["Fields"]!["BattleGUID"] = "7827",
                    v => v.Notice["Payload"]!["AttackerHealthBefore"] = 1,
                    v => v.Notice["Payload"]!["AttackerResult"] = "Victory",
                    v => v.Notice["Payload"]!["NumberOfRounds"] = 17,
                    v => v.Notice["Fields"]!["DefenderResult"] = "Victory",
                    v => { v.Notice["Fields"]!["VictoryType"] = "Surrender"; v.Notice["Payload"]!["VictoryType"] = "Surrender"; }
                };
                for (int i = 0; i < edits.Length; i++) Refused(edits[i], "notice edit #" + i);
                using var vOk = new PinTrial(repoRoot);
                vOk.Notice["Fields"]!["AttackerEmpireIndex"] = "5"; vOk.Notice["Payload"]!["AttackerEmpireIndex"] = 5; vOk.Base.Flush();
                ScenarioJson.Check(vOk.VerifyPin(pdaDll, repoRoot).Code == 0, "minor attacker 5 allowed");
                vOk.Notice["Fields"]!["AttackerEmpireIndex"] = "0"; vOk.Notice["Payload"]!["AttackerEmpireIndex"] = 0; vOk.Base.Flush();
                Rejected(vOk, "major attacker 0 rejected");
            }),
            ("test_only_completed_operator_branch_and_no_duplicate_receipts", () => {
                Action<PinTrial>[] edits = {
                    v => File.WriteAllBytes(Path.Combine(v.Base.RunDir, "llm_calls.jsonl"), ScenarioJson.Utf8NoBom.GetBytes("{}\n")),
                    v => File.WriteAllBytes(Path.Combine(v.Base.RunDir, "tool_calls.jsonl"), ScenarioJson.Utf8NoBom.GetBytes("{\"name\":1,\"name\":2}\n")),
                    v => File.WriteAllBytes(Path.Combine(v.Base.ArchiveDir, "operator.json"), ScenarioJson.Utf8NoBom.GetBytes("{}")),
                    v => File.WriteAllBytes(Path.Combine(v.Base.ArchiveDir, "empire_0", "human_view.json.gz"), ScenarioJson.Utf8NoBom.GetBytes("bad")),
                    v => File.WriteAllBytes(Path.Combine(v.Base.RunDir, "turns", "execution_subphase_extra.json"), ScenarioJson.Utf8NoBom.GetBytes("{}"))
                };
                for (int i = 0; i < edits.Length; i++) { using var v = new PinTrial(repoRoot); edits[i](v); Rejected(v, "branch edit #" + i); }
                using var ok = new PinTrial(repoRoot);
                var (c0, proof, _) = ok.VerifyPin(pdaDll, repoRoot);
                ScenarioJson.Check(c0 == 0, "cli baseline");
                var (c1, full, err) = ok.VerifyPin(pdaDll, repoRoot,
                    ScenarioJson.GetStrOrNull(proof, "specSha256"),
                    ScenarioJson.GetStrOrNull(proof, "operatorReportSha256"),
                    ScenarioJson.GetStrOrNull(proof, "receiptChainSha256"));
                ScenarioJson.Check(c1 == 0 && err.Length == 0 && ScenarioJson.SameJson(full, proof), "full pinned CLI match");
            })
        };
        Parallel.ForEach(suites, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item => item.Run());
        Console.WriteLine($"SbTestBattlePin20Port self-test: {suites.Length}/{suites.Length} passed");
        return 0;
    }
}
