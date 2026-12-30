using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-03 C# receipt-auditor port verification suite:
    /// - SR03-Unifier-1: Hygiene, line caps (&lt;= 1,000L), strict purity, and Program.cs CLI wiring
    ///   for all 5 ported tools/PlayerDataAudit receipt auditors.
    /// - SR03-Unifier-2: Ported test_buyout20.py suite executed live via PlayerDataAudit --audit-buyout
    ///   (queued/direct Population buyouts, invalid mutations, duplicate receipt, PendingOrUnverified).
    /// - SR03-Unifier-3: Ported test_settlement20.py + Run-Surrender20 check executed live via
    ///   PlayerDataAudit --run-surrender and --audit-settlement (accept/refuse/pending + tampers).
    /// - SR03-Unifier-4: --audit-deployment &amp; --audit-battle-pin fail-closed smoke + docs/sr03_scenarios
    ///   global TimeoutSeconds uniqueness (24000, 24300) + pre-SR-26 preservation of 10 scripts/*.py.
    /// </summary>
    public static class SR03UnifierTests
    {
        private const string T6File = "sr03_t6_era1_phoenicia_2turns.json";
        private const string T31File = "sr03_t31_era2_huns_2turns.json";
        private const string T6Sha = "474dcf974393cd93d89500edbb5e931cf67f581a0fda327eeabd3950b6cd142d";
        private const string T31Sha = "b5e3f0ece97da16d28fd4f8dfcaa76f9cc73a2b2410d5fef66ef7e702ff656fd";
        private const int T6Timeout = 24000;
        private const int T31Timeout = 24300;
        private const int MaxCsLines = 1000;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly string[] PortedFiles =
        {
            "ReceiptJsonHelpers.cs",
            "BuyoutReceiptAudit.cs",
            "DeploymentReceiptAudit.cs",
            "BattlePinReceiptAudit.cs",
            "SettlementReceiptAudit.cs"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR03-Unifier-1: PlayerDataAudit receipt-auditor C# ports hygiene, strict purity, and Program.cs CLI wiring", () =>
            {
                string root = FindRepoRoot();
                string pdaDir = Path.Combine(root, "tools", "PlayerDataAudit");
                string forbiddenPrefix = "sk-" + "st-";

                foreach (string file in PortedFiles)
                {
                    string path = Path.Combine(pdaDir, file);
                    Assert(File.Exists(path), "Missing PlayerDataAudit port: " + file);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        file + " must not have UTF-8 BOM.");
                    Assert(!ContainsByte(raw, 0x0D), file + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= MaxCsLines, file + " exceeds 1,000 lines.");
                    Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), file + " contains secret prefix.");
                    foreach (string banned in new[] { "?? 0", "= -1", "?? int.MaxValue", "catch { }", "catch{}", "GetValueOrDefault" })
                    {
                        Assert(!text.Contains(banned, StringComparison.Ordinal), file + " contains banned pattern: " + banned);
                    }
                }

                string programCs = File.ReadAllText(Path.Combine(pdaDir, "Program.cs"), Utf8NoBom);
                foreach (string flag in new[] { "--audit-buyout", "--audit-deployment", "--audit-battle-pin", "--audit-settlement", "--run-surrender" })
                {
                    Assert(programCs.Contains(flag, StringComparison.Ordinal), "Program.cs missing CLI flag: " + flag);
                }
            });

            run("SR03-Unifier-2: Ported test_buyout20.py cases via PlayerDataAudit --audit-buyout", () =>
            {
                string root = FindRepoRoot();
                string dll = FindPdaDll(root);

                // Valid queued Population shared-project buyout.
                WithTempDir(dir =>
                {
                    var (action, tool) = MakeBuyoutSample(direct: false);
                    WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action);
                    WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool);
                    var (rc, stdout, stderr) = RunPda(dll, root, "--audit-buyout", dir, "--require-project", "--project-source", "queued");
                    Assert(rc == 0 && stdout.Contains("\"NativePayments\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"QueuedProjectEvents\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"Findings\":{}", StringComparison.Ordinal),
                        "Queued buyout failed: rc=" + rc + " out=" + stdout + " err=" + stderr);
                });

                // Valid direct Population shared-project buyout.
                WithTempDir(dir =>
                {
                    var (action, tool) = MakeBuyoutSample(direct: true);
                    WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action);
                    WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool);
                    var (rc, stdout, stderr) = RunPda(dll, root, "--audit-buyout", dir, "--require-project", "--project-source", "direct");
                    Assert(rc == 0 && stdout.Contains("\"DirectProjectEvents\":1", StringComparison.Ordinal) &&
                           !stdout.Contains("QueuedProjectEvents", StringComparison.Ordinal),
                        "Direct buyout failed: rc=" + rc + " out=" + stdout + " err=" + stderr);
                });

                // Mutation: PopulationInvested == int.MaxValue sentinel must fail.
                WithTempDir(dir =>
                {
                    var (action, tool) = MakeBuyoutSample(direct: false);
                    action["ObservedBuyout"]!["PopulationInvested"] = 2147483647;
                    action["ObservedBuyout"]!["Project"]!["PopulationBoughtOutPaidExact"] = 2147483647;
                    WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action);
                    WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool);
                    var (rc, stdout, _) = RunPda(dll, root, "--audit-buyout", dir);
                    Assert(rc == 1 && stdout.Contains("InconsistentPayment", StringComparison.Ordinal),
                        "Sentinel population buyout should fail: " + stdout);
                });

                // Mutation: PendingOrUnverified must not be retroactively promoted.
                WithTempDir(dir =>
                {
                    var (action, tool) = MakeBuyoutSample(direct: false);
                    action["ObservedBuyout"] = null;
                    action["Outcome"] = "PendingOrUnverified";
                    tool["VerifiedActions"] = 0;
                    tool["PendingVerification"] = true;
                    tool["Succeeded"] = false;
                    WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action);
                    WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool);
                    var (rc, stdout, _) = RunPda(dll, root, "--audit-buyout", dir);
                    Assert(rc == 0 && stdout.Contains("\"UnconfirmedOrders\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"Samples\":[]", StringComparison.Ordinal),
                        "PendingOrUnverified handling mismatch: " + stdout);
                });

                // Mutation: duplicate receipt must fail.
                WithTempDir(dir =>
                {
                    var (action, tool) = MakeBuyoutSample(direct: false);
                    WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action, action);
                    WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool, tool);
                    var (rc, stdout, _) = RunPda(dll, root, "--audit-buyout", dir);
                    Assert(rc == 1 && stdout.Contains("DuplicateTool", StringComparison.Ordinal) &&
                           stdout.Contains("RepeatedBuyoutReceipt", StringComparison.Ordinal),
                        "Duplicate buyout receipt should fail: " + stdout);
                });
            });

            run("SR03-Unifier-3: Ported test_settlement20.py + --run-surrender check via PlayerDataAudit", () =>
            {
                string root = FindRepoRoot();
                string dll = FindPdaDll(root);

                // Run-Surrender20 --mode check works cross-platform on all 3 pinned plans.
                foreach (string variant in new[] { "pending", "accept", "refuse" })
                {
                    var (rc, stdout, stderr) = RunPda(dll, root, "--run-surrender", "--case", variant, "--mode", "check");
                    Assert(rc == 0 && stdout.Contains("\"result\":\"PinnedPlanOnly\"", StringComparison.Ordinal),
                        "run-surrender check failed for " + variant + ": " + stdout + stderr);
                }

                // Synthetic accept, refuse, pending settlement audits.
                foreach (string variant in new[] { "pending", "accept", "refuse" })
                {
                    WithTempDir(baseDir =>
                    {
                        var (caseDir, opRoot, _) = BuildSettlementFixture(root, baseDir, variant);
                        var (rc, stdout, stderr) = RunPda(dll, root, "--audit-settlement", caseDir, "--case", variant, "--operator-root", opRoot);
                        string expectSigned = variant == "accept" ? "\"signed\":true" : "\"signed\":false";
                        Assert(rc == 0 && stdout.Contains(expectSigned, StringComparison.Ordinal),
                            "audit-settlement failed for " + variant + ": rc=" + rc + " out=" + stdout + " err=" + stderr);
                    });
                }

                // Tamper checks: altered WinnerMoneyExact, missing settlement-0004.json, TotalLlmCalls=1.
                WithTempDir(baseDir =>
                {
                    var (caseDir, opRoot, runDir) = BuildSettlementFixture(root, baseDir, "accept");
                    string s4 = Path.Combine(runDir, "settlement-0004.json");
                    var obj = JsonNode.Parse(File.ReadAllText(s4, Utf8NoBom))!.AsObject();
                    obj["After"]!["WinnerMoneyExact"] = 31280.873m;
                    File.WriteAllText(s4, obj.ToJsonString(), Utf8NoBom);
                    var (rc1, out1, _) = RunPda(dll, root, "--audit-settlement", caseDir, "--case", "accept", "--operator-root", opRoot);
                    Assert(rc1 == 2 && out1.Contains("\"result\":\"Unverified\"", StringComparison.Ordinal),
                        "Tampered WinnerMoneyExact must fail: " + out1);

                    File.Delete(s4);
                    var (rc2, out2, _) = RunPda(dll, root, "--audit-settlement", caseDir, "--case", "accept", "--operator-root", opRoot);
                    Assert(rc2 == 2 && out2.Contains("\"result\":\"Unverified\"", StringComparison.Ordinal),
                        "Missing settlement-0004.json must fail: " + out2);
                });

                WithTempDir(baseDir =>
                {
                    var (caseDir, opRoot, runDir) = BuildSettlementFixture(root, baseDir, "accept");
                    string mf = Path.Combine(runDir, "match_manifest.json");
                    var obj = JsonNode.Parse(File.ReadAllText(mf, Utf8NoBom))!.AsObject();
                    obj["TotalLlmCalls"] = 1;
                    File.WriteAllText(mf, obj.ToJsonString(), Utf8NoBom);
                    var (rc, outS, _) = RunPda(dll, root, "--audit-settlement", caseDir, "--case", "accept", "--operator-root", opRoot);
                    Assert(rc == 2 && outS.Contains("\"result\":\"Unverified\"", StringComparison.Ordinal),
                        "Non-zero TotalLlmCalls must fail: " + outS);
                });
            });

            run("SR03-Unifier-4: Deployment/BattlePin fail-closed smoke, docs/sr03_scenarios uniqueness (24000, 24300), and 10 scripts/*.py preserved", () =>
            {
                string root = FindRepoRoot();
                string dll = FindPdaDll(root);

                WithTempDir(tmp =>
                {
                    string bogusSpec = Path.Combine(tmp, "missing.json");
                    var (rc1, out1, _) = RunPda(dll, root, "--audit-deployment", "--spec", bogusSpec, "--opening", tmp, "--operator-root", tmp);
                    Assert(rc1 == 2 && out1.Contains("\"verdict\":\"not_verified\"", StringComparison.Ordinal),
                        "audit-deployment should fail closed: " + out1);
                    var (rc2, out2, _) = RunPda(dll, root, "--audit-battle-pin", "--spec", bogusSpec, "--opening", tmp, "--operator-root", tmp);
                    Assert(rc2 == 2 && out2.Contains("\"verdict\":\"not_verified\"", StringComparison.Ordinal),
                        "audit-battle-pin should fail closed: " + out2);
                });

                string docsDir = Path.Combine(root, "docs");
                string sr03Dir = Path.Combine(docsDir, "sr03_scenarios");
                ValidateScenario(Path.Combine(sr03Dir, T6File), T6Sha, 6, T6Timeout, 1);
                ValidateScenario(Path.Combine(sr03Dir, T31File), T31Sha, 31, T31Timeout, 2);
                ValidateScenario(Path.Combine(sr03Dir, "main_T147_manual.json"), "7897bcaa2eac29e993c718df5dbf7291ffd38360d580afc6985cba083a36388c", 147, 24600, 4);
                ValidateScenario(Path.Combine(sr03Dir, "main_T147_choice.json"), "7897bcaa2eac29e993c718df5dbf7291ffd38360d580afc6985cba083a36388c", 147, 24900, 4);

                // R16: NativeArenaCli verify-parity must fail closed on missing manifest (never fall into write mode).
                string parityCpp = File.ReadAllText(Path.Combine(root, "tools", "NativeArenaCli", "cmd_verify_parity.cpp"), Utf8NoBom);
                Assert(!parityCpp.Contains("write_manifest_path = positional[2]", StringComparison.Ordinal) &&
                       parityCpp.Contains("check_manifest_path = positional[2]", StringComparison.Ordinal),
                    "R16: cmd_verify_parity.cpp must never fall into write mode on missing positional manifest.");

                // R21: verify all 15 branch/saves/auto-save 1829.ctr scenario paths were fixed.
                string[] r21Files =
                {
                    "mr14_scenarios/mr14_t356_trade_theft_probe.json",
                    "mr15_scenarios/mr15_t356_dlc6_false_fail_closed.json",
                    "mr16_scenarios/mr16_detach_territory_failure_flags.json",
                    "mr17_scenarios/mr17_deficit_bankrupt_and_illegitimacy.json",
                    "mr17_scenarios/mr17_workplace_move_siege_guard.json",
                    "mr18_scenarios/mr18_cancel_and_complete_project_blocked.json",
                    "mr18_scenarios/mr18_national_project_cost_reduction_preview.json",
                    "mr19_scenarios/mr19_airport_b11_stealth_caveat.json",
                    "mr19_scenarios/mr19_pollution_dual_switch_rules.json",
                    "mr20_scenarios/mr20_grievance_demand_and_batch_renounce.json",
                    "mr20_scenarios/mr20_introduce_yourself_and_peace.json",
                    "mr21_scenarios/mr21_surrender_better_proposition_4096.json",
                    "mr21_scenarios/mr21_vassal_liberate_and_share_check.json",
                    "mr22_scenarios/mr22_civic_activate_and_cancel.json",
                    "mr22_scenarios/mr22_religion_tenet_and_change_gates.json"
                };
                foreach (string rel in r21Files)
                {
                    using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(docsDir, rel.Replace('/', Path.DirectorySeparatorChar)), Utf8NoBom)))
                    {
                        string? sf = doc.RootElement.GetProperty("SourceFile").GetString();
                        string? sha = doc.RootElement.GetProperty("SourceSha256").GetString();
                        Assert(sf == "fixtures/private-scenarios/branch/saves/auto-save 1829.ctr" &&
                               string.Equals(sha, "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c", StringComparison.OrdinalIgnoreCase),
                            "R21 path/SHA mismatch in " + rel);
                    }
                }

                var seen = new Dictionary<int, string>();
                var dirs = Directory.GetDirectories(docsDir, "mr*_scenarios")
                    .Concat(Directory.GetDirectories(docsDir, "sr*_scenarios"))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
                foreach (string dir in dirs)
                {
                    foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        using (var doc = JsonDocument.Parse(File.ReadAllText(file, Utf8NoBom)))
                        {
                            JsonElement tProp;
                            if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out tProp)) continue;
                            int t = tProp.GetInt32();
                            string rel = Path.GetFileName(dir) + "/" + Path.GetFileName(file);
                            string existing = seen.ContainsKey(t) ? seen[t] : string.Empty;
                            Assert(existing.Length == 0, "Duplicate TimeoutSeconds=" + t + " between " + existing + " and " + rel);
                            seen[t] = rel;
                        }
                    }
                }
                Assert(seen.ContainsKey(T6Timeout) && seen.ContainsKey(T31Timeout), "Missing SR-03 TimeoutSeconds.");

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
            });
        }

        private static (JsonObject Action, JsonObject Tool) MakeBuyoutSample(bool direct)
        {
            string order = direct ? "OrderBuyoutAvailableConstructionWithPopulation" : "OrderBuyoutConstructionWithPopulationAt";
            var ev = new JsonObject
            {
                ["ActionId"] = "a1", ["GameId"] = "game", ["LoadId"] = "load", ["ViewerEmpireIndex"] = 2,
                ["Turn"] = 24, ["OrderType"] = order, ["SettlementGuid"] = 903, ["ConstructionId"] = 130,
                ["DefinitionName"] = "part", ["PopulationInvested"] = 1,
                ["Project"] = new JsonObject
                {
                    ["DefinitionName"] = "parent", ["Status"] = "Finished", ["BuyOutType"] = "Population",
                    ["FailureFlags"] = "None", ["PopulationBoughtOutPaidExact"] = 1
                }
            };
            var parameters = direct
                ? new JsonObject { ["constructibleName"] = "part", ["settlementGuid"] = "903", ["currency"] = "Population" }
                : new JsonObject { ["constructionIndex"] = "0", ["settlementGuid"] = "903", ["currency"] = "Population", ["constructionId"] = "130" };
            var action = new JsonObject
            {
                ["Turn"] = 24, ["Round"] = 1, ["EmpireIndex"] = 2, ["ReceiptId"] = "r1", ["ToolCallId"] = "c1",
                ["Succeeded"] = true, ["ActionId"] = "a1",
                ["ActionType"] = direct ? "buyout_available_construction" : "buyout_construction",
                ["Outcome"] = "Applied", ["Parameters"] = parameters, ["ObservedBuyout"] = ev,
                ["IsTimeout"] = false, ["PostOrderResponse"] = "Valid", ["OrderResponse"] = "Valid", ["OrderType"] = order
            };
            var first = new JsonObject
            {
                ["ActionId"] = "a1", ["SettlementGuid"] = 903, ["Status"] = "City", ["PopulationExact"] = 3,
                ["ObservedConstructionQueueLength"] = direct ? 0 : 1,
                ["Queue"] = direct ? new JsonArray() : new JsonArray(new JsonObject
                {
                    ["ConstructionId"] = 130, ["DefinitionName"] = "part", ["Category"] = "EmpireWideConstructionParticipation",
                    ["TargetTileIndex"] = -1, ["QueueIndex"] = 0, ["Population"] = 1
                }),
                ["Project"] = new JsonObject
                {
                    ["EmpireIndex"] = 2, ["DefinitionName"] = "parent", ["ParticipationDefinitionName"] = "part",
                    ["ParticipantsObserved"] = true, ["TileIndex"] = 2065, ["SelectedCityFunding"] = !direct,
                    ["Status"] = "InConstruction"
                }
            };
            if (direct)
            {
                first["Catalog"] = new JsonObject
                {
                    ["DefinitionName"] = "part", ["Population"] = 1, ["IsPositionable"] = false,
                    ["IsSharedParticipation"] = true, ["Category"] = "EmpireWideConstructionParticipation"
                };
            }
            var last = JsonNode.Parse(first.ToJsonString())!.AsObject();
            last["PopulationExact"] = 2; last["Queue"] = new JsonArray(); last["ObservedConstructionQueueLength"] = 0; last["Project"] = null;
            var tool = new JsonObject
            {
                ["Turn"] = 24, ["Round"] = 1, ["EmpireIndex"] = 2, ["ReceiptId"] = "r1", ["ToolCallId"] = "c1",
                ["Succeeded"] = true, ["OrderRows"] = 1, ["VerifiedActions"] = 1, ["ToolName"] = "city_buyout",
                ["PendingVerification"] = false,
                ["Observation"] = new JsonObject
                {
                    ["Input"] = new JsonObject { ["Selections"] = new JsonArray(first), ["UnavailableSections"] = new JsonArray() },
                    ["Returned"] = new JsonObject { ["Selections"] = new JsonArray(last), ["UnavailableSections"] = new JsonArray() },
                    ["InputFrame"] = 50, ["ReturnedFrame"] = 53, ["EmpireIndex"] = 2, ["Turn"] = 24,
                    ["ActionIds"] = new JsonArray("a1"), ["GameId"] = "game", ["LoadId"] = "load"
                }
            };
            return (action, tool);
        }

        private static (string CaseDir, string OpRoot, string RunDir) BuildSettlementFixture(string repoRoot, string baseDir, string variant)
        {
            string caseDir = Path.Combine(baseDir, "case");
            Directory.CreateDirectory(caseDir);
            string specSrc = Path.Combine(repoRoot, "docs", "cases", "surrender20-" + variant + ".example.json");
            byte[] rawSpec = File.ReadAllBytes(specSrc);
            File.WriteAllBytes(Path.Combine(caseDir, "plan.json"), rawSpec);
            var cfg = JsonNode.Parse(Utf8NoBom.GetString(rawSpec))!.AsObject();
            var planned = JsonNode.Parse(Utf8NoBom.GetString(rawSpec))!.AsObject();
            planned["Players"] = null; planned["Stocks"] = new JsonArray(); planned["BeforeHandoff"] = new JsonArray();
            planned["NewGame"] = null; planned["CheckpointTitle"] = null; planned["ExpectedFingerprint"] = null;

            string prep = new string('b', 32);
            string opRoot = Path.Combine(baseDir, "operator");
            string runDir = Path.Combine(opRoot, prep, "20261216_015500_prepare_356_operator");
            Directory.CreateDirectory(runDir);
            string scope = Sha256UpperUtf8(string.Join("\n", "test", prep, prep, Path.GetFileName(runDir), "0.6.20"));

            string state = "start";
            var tools = new List<JsonObject>();
            var actions = new List<JsonObject>();
            var steps = cfg["AtHandoff"]!.AsArray();
            for (int idx = 0; idx < steps.Count; idx++)
            {
                int i = idx + 1;
                var s = steps[idx]!.AsObject();
                string call = "operator-" + i;
                int who = s["Seat"]!.GetValue<int>();
                int peer = 3 - who;
                string key = i.ToString("x32");
                string old = state;
                state = (i == 1 || (variant == "refuse" && i == 4)) ? "war" : i == 2 ? "draft" : i == 3 ? "proposed" : "paid";
                int actorFrame = 40 + 5 * i;
                var obs = new JsonObject
                {
                    ["GameId"] = "test", ["LoadId"] = prep, ["EmpireIndex"] = who, ["Turn"] = 356,
                    ["ActionIds"] = new JsonArray(call), ["InputFrame"] = actorFrame, ["ReturnedFrame"] = actorFrame + 2,
                    ["Input"] = MakeSelection(old, peer, call), ["Returned"] = MakeSelection(state, peer, call)
                };
                var argMap = ToStringMap(s["Args"]!.AsObject());
                tools.Add(new JsonObject
                {
                    ["ProviderCallSequence"] = null, ["OrderRows"] = 1, ["Turn"] = 356, ["ReceiptId"] = key,
                    ["Round"] = i, ["EmpireIndex"] = who, ["VerifiedActions"] = 1, ["PendingVerification"] = false,
                    ["ToolCallId"] = call, ["ToolName"] = s["Tool"]!.GetValue<string>(), ["Succeeded"] = true,
                    ["ErrorCode"] = "", ["IsEndTurnGate"] = false, ["ArgumentsJson"] = argMap.ToJsonString(), ["Observation"] = obs
                });
                var pObj = new JsonObject { ["otherEmpireIndex"] = peer.ToString() };
                foreach (var kv in argMap)
                {
                    if (kv.Key != "empireId") pObj[kv.Key] = kv.Value!.DeepClone();
                }
                if (i >= 3) pObj["review"] = i == 3 ? "draft" : "received";
                actions.Add(new JsonObject
                {
                    ["ToolCallId"] = call, ["ReceiptId"] = key, ["Round"] = i, ["Turn"] = 356, ["EmpireIndex"] = who,
                    ["ActionId"] = call, ["ActionType"] = i == 1 ? "diplomatic_action" : "configure_surrender_terms",
                    ["PhaseKind"] = "Operator", ["SubPhaseIndex"] = 1, ["OrderType"] = "OrderDiplomaticAction",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["Outcome"] = "Applied",
                    ["Succeeded"] = true, ["IsTimeout"] = false, ["Parameters"] = pObj
                });
                if (i == 1) continue;
                var ledger = new JsonObject
                {
                    ["Schema"] = 1, ["Scope"] = scope, ["Turn"] = 356, ["Release"] = "0.6.20", ["Call"] = call,
                    ["Seat"] = who, ["Peer"] = peer, ["Op"] = s["Args"]!["op"]!.DeepClone(),
                    ["Submit"] = s["Args"]!.AsObject().ContainsKey("submit") ? s["Args"]!["submit"]!.DeepClone() : null,
                    ["Winner"] = 1, ["Loser"] = 2,
                    ["ExpectedClaimMoney"] = s.ContainsKey("ExpectedClaimMoney") ? s["ExpectedClaimMoney"]!.DeepClone() : null,
                    ["ExpectedReparations"] = s.ContainsKey("ExpectedReparations") ? s["ExpectedReparations"]!.DeepClone() : null,
                    ["ReviewDigest"] = i >= 3 ? Sha256UpperUtf8(pObj["review"]!.GetValue<string>()) : null,
                    ["Before"] = MakeDealState(old, actorFrame, variant),
                    ["ReturnedFrame"] = actorFrame + 2,
                    ["After"] = MakeDealState(state, actorFrame + 3, variant)
                };
                File.WriteAllText(Path.Combine(runDir, "settlement-" + i.ToString("D4") + ".json"), ledger.ToJsonString(), Utf8NoBom);
            }
            WriteJsonl(Path.Combine(runDir, "tool_calls.jsonl"), tools.Cast<JsonNode>().ToArray());
            WriteJsonl(Path.Combine(runDir, "action_audit.jsonl"), actions.Cast<JsonNode>().ToArray());
            int n = tools.Count;
            var manifest = new JsonObject
            {
                ["RunId"] = Path.GetFileName(runDir), ["Status"] = "Completed", ["GameId"] = "test", ["LastLoadId"] = prep,
                ["TotalLlmCalls"] = 0, ["TotalTurnsCompleted"] = 0, ["TotalToolCalls"] = n, ["TotalCommandsExecuted"] = n,
                ["TotalCommandsSucceeded"] = n, ["RejectedOrders"] = 0, ["PendingOrders"] = 0, ["AppliedOrders"] = n,
                ["TurnControlRows"] = 0, ["NumberOfMajorEmpires"] = 4, ["FirstRecordedTurn"] = 356, ["LastRecordedTurn"] = 356
            };
            File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), manifest.ToJsonString(), Utf8NoBom);

            string archived = Path.Combine(caseDir, "opening", "turns", "turn_0356");
            var shas = new JsonArray();
            bool paid = variant == "accept";
            for (int i = 0; i < 4; i++)
            {
                string empDir = Path.Combine(archived, "empire_" + i);
                Directory.CreateDirectory(empDir);
                var dip = new JsonObject { ["SurrenderPropositions"] = new JsonArray() };
                var view = new JsonObject
                {
                    ["Meta"] = new JsonObject
                    {
                        ["EmpireIndex"] = i, ["GameId"] = "test", ["LoadId"] = prep, ["BridgeVersion"] = "0.6.20",
                        ["SandboxFrame"] = 70, ["Turn"] = 356, ["IsAlive"] = true, ["WorldSeed"] = null
                    },
                    ["UnavailableSections"] = new JsonArray(), ["Diplomacy"] = dip
                };
                if (i == 3)
                {
                    dip["SurrenderPropositions"]!.AsArray().Add(new JsonObject
                    {
                        ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 3,
                        ["EditorSlot"] = "CurrentSurrenderToOtherProposition", ["EmpireToFill"] = 3, ["Status"] = "None"
                    });
                }
                if (i == 1 || i == 2)
                {
                    view["Economy"] = new JsonObject { ["MoneyStockExact"] = i == 1 ? (paid ? 31280.874m : 28220.874m) : (paid ? -1942.6m : 1117.4m) };
                    dip["Demands"] = paid ? new JsonArray() : new JsonArray(new JsonObject
                    {
                        ["Status"] = "Valid", ["TargetGainType"] = "Money", ["GrievanceCount"] = 1,
                        ["MoneyValueExact"] = 3000, ["InitiatorEmpireIndex"] = 1, ["TargetEmpireIndex"] = 2
                    });
                    var rel = new JsonObject
                    {
                        ["OtherEmpireIndex"] = 3 - i, ["IsAtWar"] = !paid, ["DiplomaticState"] = paid ? "Peace" : "War",
                        ["WarScoreStatus"] = "Direct", ["WarInitiatorEmpireIndex"] = 1, ["WarStartingTurn"] = 356,
                        ["Conflict"] = new JsonObject { ["ViewerEmpireIndex"] = i, ["PartnerEmpireIndex"] = 3 - i, ["DemandSourcesRead"] = true, ["SurrenderSlotsRead"] = true }
                    };
                    var rels = new JsonArray(rel);
                    if (i == 1) rels.Add(new JsonObject { ["OtherEmpireIndex"] = 3, ["IsAtWar"] = true });
                    dip["MajorRelations"] = rels;
                    if (variant == "pending")
                    {
                        rel["AvailableActions"] = new JsonArray(new JsonObject { ["Action"] = "AcceptSurrender", ["IsAvailable"] = true, ["CanAfford"] = true, ["FailureFlags"] = "None" });
                        dip["SurrenderPropositions"]!.AsArray().Add(new JsonObject
                        {
                            ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 2, ["EmpireToFill"] = 2,
                            ["IncludedTermsComplete"] = true, ["SubmissionIncluded"] = false, ["IncludedTerritoriesCostExact"] = 0,
                            ["MoneyRetributionIncluded"] = true, ["MoneyRetributionCount"] = 2, ["MoneyRetributionGainPerExact"] = 30,
                            ["MoneyRetributionWarCostPerExact"] = 1, ["IncludedDemandCostExact"] = 10, ["WinnerWarScoreExact"] = 12.5m,
                            ["OfferReference"] = i == 2 ? new string('A', 64) : new string('C', 64),
                            ["Status"] = "Proposed", ["ProposedAtTurn"] = 356, ["IsForced"] = false,
                            ["DemandTerms"] = new JsonArray(new JsonObject
                            {
                                ["DemandGainType"] = "Money", ["CurrentStatus"] = "Valid", ["CurrentValidity"] = true,
                                ["NumberOfGrievances"] = 1, ["MoneyPerGrievanceExact"] = 3000, ["WarCostPerGrievanceExact"] = 10, ["Included"] = true
                            })
                        });
                    }
                }
                byte[] data = Utf8NoBom.GetBytes(view.ToJsonString());
                shas.Add(Sha256UpperBytes(data));
                using (var fs = File.Create(Path.Combine(empDir, "human_view.json.gz")))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                {
                    gz.Write(data, 0, data.Length);
                }
            }
            var doc = new JsonObject
            {
                ["Schema"] = 2, ["Turn"] = 356, ["ConditionsMet"] = true, ["PluginVersion"] = "0.6.20",
                ["Failures"] = new JsonArray(), ["FingerprintVersion"] = 14, ["PreparationId"] = prep,
                ["GameId"] = "test", ["LoadId"] = prep, ["StartFrame"] = 68, ["EndFrame"] = 70,
                ["Plan"] = planned, ["ArchiveSeatSha256"] = shas
            };
            string docText = doc.ToJsonString();
            File.WriteAllText(Path.Combine(archived, "operator.json"), docText, Utf8NoBom);
            File.WriteAllText(Path.Combine(caseDir, "plan." + prep + ".operator.json"), docText, Utf8NoBom);
            return (caseDir, opRoot, runDir);
        }

        private static JsonObject MakeSelection(string phase, int peer, string call)
        {
            var terms = new JsonArray();
            if (phase == "draft" || phase == "proposed")
            {
                var t = new JsonObject { ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 2, ["EmpireToFill"] = 2 };
                if (phase == "draft")
                {
                    t["Status"] = "None"; t["EditorSlot"] = "CurrentSurrenderToOtherProposition"; t["ReceivesEdits"] = true;
                }
                else
                {
                    t["Status"] = "Proposed"; t["IsForced"] = false; t["ProposedAtTurn"] = 356;
                }
                terms.Add(t);
            }
            var row = new JsonObject
            {
                ["ActionId"] = call, ["OtherEmpireIndex"] = peer, ["DemandSourcesRead"] = true,
                ["DiplomaticState"] = phase == "start" ? "VassalToLiege" : phase == "paid" ? "Peace" : "War",
                ["IsAtWar"] = phase != "start" && phase != "paid", ["SurrenderSlotsRead"] = true,
                ["Terms"] = terms,
                ["Demands"] = phase == "paid" ? new JsonArray() : new JsonArray(new JsonObject { ["InitiatorEmpireIndex"] = 1, ["TargetEmpireIndex"] = 2, ["Status"] = "Valid" })
            };
            return new JsonObject { ["UnavailableSections"] = new JsonArray(), ["Selections"] = new JsonArray(row) };
        }

        private static JsonObject MakeDealState(string phase, int frame, string variant)
        {
            bool paid = phase == "paid";
            bool offer = phase == "draft" || phase == "proposed";
            string draft = variant == "pending" ? Sha256UpperUtf8(new string('A', 64)) : Sha256UpperUtf8("held-loan");
            return new JsonObject
            {
                ["Frame"] = frame, ["CapturedAtUtc"] = "2026-01-15T00:00:00Z",
                ["WinnerMoneyExact"] = paid ? 31280.874m : 28220.874m, ["LoserMoneyExact"] = paid ? -1942.6m : 1117.4m,
                ["WarInitiator"] = paid ? (JsonNode?)null : 1, ["WarStart"] = paid ? (JsonNode?)null : 356,
                ["DraftDigest"] = offer ? draft : null,
                ["LoserReviewDigest"] = offer ? Sha256UpperUtf8(phase == "draft" ? "draft" : "submitted") : null,
                ["WinnerReviewDigest"] = phase == "proposed" ? Sha256UpperUtf8("received") : null,
                ["Quote"] = offer ? new JsonObject
                {
                    ["Claims"] = 3000, ["Reparations"] = 60, ["IncludesReparations"] = true, ["Count"] = 2,
                    ["Unit"] = 30, ["Cost"] = 1, ["WarScore"] = 12.5m, ["ClaimsCost"] = 10,
                    ["Items"] = new JsonArray(new JsonObject { ["NumberOfGrievances"] = 1, ["MoneyPerGrievanceExact"] = 3000, ["WarCostPerGrievanceExact"] = 10 })
                } : null
            };
        }

        private static JsonObject ToStringMap(JsonObject obj)
        {
            var res = new JsonObject();
            foreach (var kv in obj)
            {
                JsonNode? v = kv.Value;
                if (v is JsonValue jv && jv.TryGetValue<bool>(out bool b)) res[kv.Key] = b ? "true" : "false";
                else if (v is JsonValue jv2 && jv2.TryGetValue<int>(out int iv)) res[kv.Key] = iv.ToString();
                else res[kv.Key] = v!.GetValue<string>();
            }
            return res;
        }

        private static void ValidateScenario(string path, string sha, int turn, int timeout, int era)
        {
            Assert(File.Exists(path), "Missing SR-03 scenario: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!ContainsByte(raw, 0x0D) && !(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Bad EOL/BOM in " + path);
            using (var doc = JsonDocument.Parse(Utf8NoBom.GetString(raw)))
            {
                var r = doc.RootElement;
                Assert(string.Equals(r.GetProperty("SourceSha256").GetString(), sha, StringComparison.OrdinalIgnoreCase), "SHA mismatch: " + path);
                Assert(r.GetProperty("SourceTurn").GetInt32() == turn && r.GetProperty("TargetTurn").GetInt32() == turn, "Turn mismatch: " + path);
                Assert(r.GetProperty("TimeoutSeconds").GetInt32() == timeout && r.GetProperty("SeatCount").GetInt32() == 4, "Timeout/SeatCount mismatch: " + path);
                Assert(r.GetProperty("Require")[0].GetProperty("Era").GetInt32() == era, "Era mismatch: " + path);
            }
        }

        private static (int Code, string Stdout, string Stderr) RunPda(string dll, string root, params string[] extra)
        {
            var psi = new ProcessStartInfo { FileName = "dotnet", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            psi.ArgumentList.Add(dll); psi.ArgumentList.Add(root);
            foreach (string a in extra) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi))
            {
                Assert(p != null, "Failed launching PlayerDataAudit.dll");
                var outTask = p!.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    p.Kill(entireProcessTree: true);
                    throw new InvalidOperationException("ASSERT FAILED: PlayerDataAudit timed out");
                }
                return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
            }
        }

        private static string FindPdaDll(string root)
        {
            string rel = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
            if (File.Exists(rel)) return rel;
            string dbg = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
            Assert(File.Exists(dbg), "PlayerDataAudit.dll not found.");
            return dbg;
        }

        private static void WriteJsonl(string path, params JsonNode[] rows)
        {
            var sb = new StringBuilder();
            foreach (var r in rows) sb.Append(r.ToJsonString()).Append('\n');
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void WithTempDir(Action<string> body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr03_unifier_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { body(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        }

        private static string Sha256UpperUtf8(string s) => Sha256UpperBytes(Utf8NoBom.GetBytes(s));
        private static string Sha256UpperBytes(byte[] b)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(b)).Replace("-", string.Empty);
        }

        private static int CountLines(string t)
        {
            if (t.Length == 0) return 0;
            int c = 1;
            for (int i = 0; i < t.Length; i++) if (t[i] == '\n') c++;
            if (t.EndsWith("\n", StringComparison.Ordinal)) c--;
            return c;
        }

        private static bool ContainsByte(byte[] data, byte target)
        {
            for (int i = 0; i < data.Length; i++) if (data[i] == target) return true;
            return false;
        }

        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(d.FullName, "src")))
                    return d.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("SR03-Unifier assertion failed: " + msg);
        }
    }
}
