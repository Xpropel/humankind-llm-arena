using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
    /// SR-04 unifier verification suite (10/10 scripts/*.py ported):
    /// - SR04-Unifier-1: Hygiene, caps, strict purity, and wiring for ResearchArchiveAudit.cs,
    ///   Program.cs (--audit-archive), and NativeArenaCli cmd_summarize_run.{hpp,cpp}.
    /// - SR04-Unifier-2: Remaining test_buyout20.py mutation parity executed live via --audit-buyout.
    /// - SR04-Unifier-3: Remaining test_settlement20.py mutation parity via --audit-settlement plus
    ///   --audit-archive fail-closed smoke and synthetic strict bilateral archive verification.
    /// - SR04-Unifier-4: docs/sr04_scenarios paired specs (25200/25500/25800/26100), global
    ///   TimeoutSeconds uniqueness across mr*_scenarios + sr*_scenarios, and 10 scripts/*.py preserved.
    /// </summary>
    public static class SR04UnifierTests
    {
        private const int MaxCsLines = 1000;
        private const int MaxCppLines = 600;
        private const string T93Sha = "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf";
        private const string T253Sha = "d0585e0710f9cf9ee366b6ffc55370490694b37963e0e379354fc86f1f116c20";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR04-Unifier-1: ResearchArchiveAudit.cs + NativeArenaCli summarize-run hygiene, caps, strict purity, and wiring", () =>
            {
                string root = FindRepoRoot();
                string forbiddenPrefix = "sk-" + "st-";
                string[] banned = { "?? 0", "= -1", "?? int.MaxValue", "catch { }", "catch{}", "GetValueOrDefault" };

                string archiveCs = Path.Combine(root, "tools", "PlayerDataAudit", "ResearchArchiveAudit.cs");
                string archiveSecCs = Path.Combine(root, "tools", "PlayerDataAudit", "ResearchArchiveAudit.Sections.cs");
                AssertFileHygiene(archiveCs, MaxCsLines, forbiddenPrefix, banned);
                AssertFileHygiene(archiveSecCs, MaxCsLines, forbiddenPrefix, banned);
                string programCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), Utf8NoBom);
                Assert(programCs.Contains("--audit-archive", StringComparison.Ordinal) &&
                       programCs.Contains("ResearchArchiveAudit.RunCli", StringComparison.Ordinal),
                    "Program.cs missing --audit-archive wiring.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string name in new[] { "cmd_summarize_run.hpp", "cmd_summarize_run.cpp", "native_arena_cli.cpp", "cmd_self_test.cpp" })
                {
                    AssertFileHygiene(Path.Combine(cliDir, name), MaxCppLines, forbiddenPrefix, Array.Empty<string>());
                }
                string cliMain = File.ReadAllText(Path.Combine(cliDir, "native_arena_cli.cpp"), Utf8NoBom);
                string buildMac = File.ReadAllText(Path.Combine(cliDir, "build_mac.sh"), Utf8NoBom);
                string buildWin = File.ReadAllText(Path.Combine(cliDir, "build_win.ps1"), Utf8NoBom);
                Assert(cliMain.Contains("cmd_summarize_run", StringComparison.Ordinal) &&
                       cliMain.Contains("\"summarize-run\"", StringComparison.Ordinal),
                    "native_arena_cli.cpp missing summarize-run dispatch.");
                Assert(buildMac.Contains("cmd_summarize_run.cpp", StringComparison.Ordinal) &&
                       buildWin.Contains("cmd_summarize_run.cpp", StringComparison.Ordinal),
                    "Build scripts missing cmd_summarize_run.cpp.");
            });

            run("SR04-Unifier-2: Remaining test_buyout20.py mutation parity via PlayerDataAudit --audit-buyout", () =>
            {
                string root = FindRepoRoot();
                string dll = FindPdaDll(root);

                var orderMutations = new (string Label, Action<JsonObject, JsonObject, JsonObject, JsonObject, JsonObject> Mut)[]
                {
                    ("action.EmpireIndex=true", (a, t, e, b, f) => a["EmpireIndex"] = true),
                    ("action.Round=true", (a, t, e, b, f) => a["Round"] = true),
                    ("action.ActionId=empty", (a, t, e, b, f) => a["ActionId"] = ""),
                    ("action.ReceiptId=empty", (a, t, e, b, f) => a["ReceiptId"] = ""),
                    ("tool.ToolName=develop_deposit", (a, t, e, b, f) => t["ToolName"] = "develop_deposit"),
                    ("tool.PendingVerification=true", (a, t, e, b, f) => t["PendingVerification"] = true),
                    ("tool.OrderRows=true", (a, t, e, b, f) => t["OrderRows"] = true),
                    ("tool.VerifiedActions=true", (a, t, e, b, f) => t["VerifiedActions"] = true),
                    ("tool.Succeeded=false", (a, t, e, b, f) => t["Succeeded"] = false),
                    ("event.PopulationInvested=true", (a, t, e, b, f) => e["PopulationInvested"] = true),
                    ("event.PopulationInvested=2", (a, t, e, b, f) => e["PopulationInvested"] = 2),
                    ("event.Turn=25", (a, t, e, b, f) => e["Turn"] = 25),
                    ("event.SettlementGuid=true", (a, t, e, b, f) => e["SettlementGuid"] = true),
                    ("event.ViewerEmpireIndex=false", (a, t, e, b, f) => e["ViewerEmpireIndex"] = false),
                    ("event.MoneyPaidExact=0", (a, t, e, b, f) => e["MoneyPaidExact"] = 0),
                    ("before.ObservedQueueLength=true", (a, t, e, b, f) => b["ObservedConstructionQueueLength"] = true),
                    ("after.ObservedQueueLength=null", (a, t, e, b, f) => f["ObservedConstructionQueueLength"] = null),
                    ("after.Status=Camp", (a, t, e, b, f) => f["Status"] = "Camp"),
                    ("queue.Category=ExtensionDistrict", (a, t, e, b, f) => b["Queue"]![0]!["Category"] = "ExtensionDistrict"),
                    ("queue.ConstructionId=0", (a, t, e, b, f) => b["Queue"]![0]!["ConstructionId"] = 0),
                    ("queue.TargetTileIndex=2", (a, t, e, b, f) => b["Queue"]![0]!["TargetTileIndex"] = 2),
                    ("queue.QueueIndex=false", (a, t, e, b, f) => b["Queue"]![0]!["QueueIndex"] = false),
                    ("queue.UnremovedAfter", (a, t, e, b, f) => { f["Queue"] = b["Queue"]!.DeepClone(); f["ObservedConstructionQueueLength"] = 1; }),
                    ("parent.DefinitionName=other", (a, t, e, b, f) => { var p = b["Project"]!.DeepClone().AsObject(); p["Status"] = "Finished"; p["DefinitionName"] = "other"; f["Project"] = p; }),
                    ("parent.Participation=wrong", (a, t, e, b, f) => { var p = b["Project"]!.DeepClone().AsObject(); p["Status"] = "Finished"; p["ParticipationDefinitionName"] = "wrong"; f["Project"] = p; }),
                    ("parent.TileIndex=2066", (a, t, e, b, f) => { var p = b["Project"]!.DeepClone().AsObject(); p["Status"] = "Finished"; p["TileIndex"] = 2066; f["Project"] = p; }),
                    ("parent.Status=InConstruction", (a, t, e, b, f) => { var p = b["Project"]!.DeepClone().AsObject(); p["Status"] = "InConstruction"; f["Project"] = p; }),
                    ("parent.MissingAfter", (a, t, e, b, f) => f.Remove("Project"))
                };
                foreach (var item in orderMutations)
                {
                    AssertBuyoutRejected(dll, root, direct: false, item.Label, item.Mut);
                }

                var directMutations = new (string Label, Action<JsonObject, JsonObject, JsonObject, JsonObject, JsonObject> Mut)[]
                {
                    ("direct.IsSharedParticipation=false", (a, t, e, b, f) => b["Catalog"]!["IsSharedParticipation"] = false),
                    ("direct.IsPositionable=true", (a, t, e, b, f) => b["Catalog"]!["IsPositionable"] = true),
                    ("direct.SelectedCityFunding=true", (a, t, e, b, f) => b["Project"]!["SelectedCityFunding"] = true),
                    ("direct.EmpireIndex=1", (a, t, e, b, f) => b["Project"]!["EmpireIndex"] = 1),
                    ("direct.AfterEmpireIndex=false", (a, t, e, b, f) => { var p = b["Project"]!.DeepClone().AsObject(); p["Status"] = "Finished"; p["EmpireIndex"] = false; f["Project"] = p; }),
                    ("direct.ExtraConstructionIndex", (a, t, e, b, f) => a["Parameters"]!["constructionIndex"] = "0"),
                    ("direct.WrongConstructibleName", (a, t, e, b, f) => a["Parameters"]!["constructibleName"] = "x"),
                    ("direct.NonNullDeposit", (a, t, e, b, f) => b["Deposit"] = new JsonObject()),
                    ("direct.BeforeQueueNonEmpty", (a, t, e, b, f) => { b["ObservedConstructionQueueLength"] = 1; b["Queue"] = MakeQueuedItem(); }),
                    ("direct.AfterQueueNonEmpty", (a, t, e, b, f) => { f["ObservedConstructionQueueLength"] = 1; f["Queue"] = MakeQueuedItem(); })
                };
                foreach (var item in directMutations)
                {
                    AssertBuyoutRejected(dll, root, direct: true, item.Label, item.Mut);
                }
            });

            run("SR04-Unifier-3: Remaining test_settlement20.py parity + --audit-archive smoke and strict bilateral verification", () =>
            {
                string root = FindRepoRoot();
                string dll = FindPdaDll(root);

                WithTempDir(baseDir =>
                {
                    var (caseDir, opRoot, runDir) = BuildSettlementFixture(root, baseDir, "accept");
                    string s4 = Path.Combine(runDir, "settlement-0004.json");
                    byte[] oldS4 = File.ReadAllBytes(s4);
                    var s4Muts = new (string Label, Action<JsonObject> Mut)[]
                    {
                        ("Scope", q => q["Scope"] = new string('0', 64)),
                        ("Peer", q => q["Peer"] = 1),
                        ("Seat", q => q["Seat"] = 2),
                        ("ExpectedClaimMoney", q => q["ExpectedClaimMoney"] = 2999),
                        ("ReviewDigest", q => q["ReviewDigest"] = new string('0', 64)),
                        ("After.LoserMoneyExact", q => q["After"]!["LoserMoneyExact"] = -1942.599m),
                        ("Before.Frame", q => q["Before"]!["Frame"] = 61),
                        ("After.Frame", q => q["After"]!["Frame"] = 61),
                        ("Before.WarStart", q => q["Before"]!["WarStart"] = 355),
                        ("After.WarStart", q => q["After"]!["WarStart"] = 356),
                        ("Before.Quote=null", q => q["Before"]!["Quote"] = null),
                        ("Before.WinnerReviewDigest=null", q => q["Before"]!["WinnerReviewDigest"] = null),
                        ("After.DraftDigest", q => q["After"]!["DraftDigest"] = new string('A', 64)),
                        ("Quote.MoneyPerGrievanceExact", q => q["Before"]!["Quote"]!["Items"]![0]!["MoneyPerGrievanceExact"] = 3050)
                    };
                    foreach (var m in s4Muts)
                    {
                        var q = JsonNode.Parse(Utf8NoBom.GetString(oldS4))!.AsObject();
                        m.Mut(q);
                        File.WriteAllText(s4, q.ToJsonString(), Utf8NoBom);
                        AssertSettlementUnverified(dll, root, caseDir, opRoot, "accept", "s4." + m.Label);
                    }
                    File.WriteAllText(s4, "{\"Step\":2,\"step\":3}", Utf8NoBom);
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "accept", "s4.DupCaseInsensitiveKey");
                    File.WriteAllBytes(s4, oldS4);

                    string aaPath = Path.Combine(runDir, "action_audit.jsonl");
                    byte[] oldAa = File.ReadAllBytes(aaPath);
                    var aaMuts = new (string Key, JsonNode Val)[]
                    {
                        ("PostOrderResponse", "Invalid"),
                        ("Outcome", "PendingOrUnverified"),
                        ("PhaseKind", "Player"),
                        ("EmpireIndex", 2),
                        ("ToolCallId", "another"),
                        ("ReceiptId", new string('0', 32)),
                        ("IsTimeout", true)
                    };
                    foreach (var m in aaMuts)
                    {
                        var rows = Utf8NoBom.GetString(oldAa).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Select(l => JsonNode.Parse(l)!.AsObject()).ToArray();
                        rows[^1][m.Key] = m.Val.DeepClone();
                        WriteJsonl(aaPath, rows.Cast<JsonNode>().ToArray());
                        AssertSettlementUnverified(dll, root, caseDir, opRoot, "accept", "aa." + m.Key);
                    }
                    File.WriteAllBytes(aaPath, oldAa);

                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "refuse", "reuse-as-refuse");
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "p08draft", "reuse-as-p08draft", "--history");

                    string extra = Path.Combine(runDir, "settlement-0008.json");
                    File.WriteAllText(extra, "{}", Utf8NoBom);
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "accept", "extra-settlement-0008");
                    File.Delete(extra);

                    string snap = Path.Combine(caseDir, "opening", "turns", "turn_0356", "empire_0", "human_view.json.gz");
                    WriteGzipUtf8(snap, "{}");
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "accept", "corrupt-archive-hash");
                });

                WithTempDir(baseDir =>
                {
                    var (caseDir, opRoot, runDir) = BuildSettlementFixture(root, baseDir, "refuse");
                    string s4 = Path.Combine(runDir, "settlement-0004.json");
                    var q = JsonNode.Parse(File.ReadAllText(s4, Utf8NoBom))!.AsObject();
                    q["After"]!["WinnerMoneyExact"] = q["After"]!["WinnerMoneyExact"]!.GetValue<decimal>() + 1m;
                    File.WriteAllText(s4, q.ToJsonString(), Utf8NoBom);
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "refuse", "refuse-money-drift");
                });

                WithTempDir(baseDir =>
                {
                    var (caseDir, opRoot, runDir) = BuildSettlementFixture(root, baseDir, "pending");
                    string s3 = Path.Combine(runDir, "settlement-0003.json");
                    var q = JsonNode.Parse(File.ReadAllText(s3, Utf8NoBom))!.AsObject();
                    q["After"]!["WinnerReviewDigest"] = q["After"]!["LoserReviewDigest"]!.DeepClone();
                    File.WriteAllText(s3, q.ToJsonString(), Utf8NoBom);
                    AssertSettlementUnverified(dll, root, caseDir, opRoot, "pending", "pending-reused-review-digest");
                });

                WithTempDir(emptyDir =>
                {
                    var (rc, _, stderr) = RunPda(dll, root, "--audit-archive", emptyDir, "--strict");
                    Assert(rc == 1 && stderr.Contains("No player archives found", StringComparison.Ordinal),
                        "audit-archive empty dir should fail closed: rc=" + rc + " err=" + stderr);
                });

                WithTempDir(archDir =>
                {
                    string gzPath = Path.Combine(archDir, "turns", "turn_0093", "empire_0", "human_view.json.gz");
                    var validView = BuildSyntheticResearchView(tamperSelector: false, dropNativeUnlocks: false);
                    WriteGzipUtf8(gzPath, validView.ToJsonString());
                    var (rc, stdout, stderr) = RunPda(dll, root, "--audit-archive", archDir, "--strict");
                    Assert(rc == 0 &&
                           stdout.Contains("\"Findings\":{}", StringComparison.Ordinal) &&
                           stdout.Contains("\"Technologies\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"IncomingClaims\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"BilateralSurrenders\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"PublishedGifts\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"CongressCrisisRecords\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"EraStarRows\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"CityAbilityTargets\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"OsmosisChoices\":1", StringComparison.Ordinal),
                        "audit-archive strict valid failed: rc=" + rc + " out=" + stdout + " err=" + stderr);

                    WriteGzipUtf8(gzPath, BuildSyntheticResearchView(tamperSelector: true, dropNativeUnlocks: false).ToJsonString());
                    var (rcBadSel, outBadSel, _) = RunPda(dll, root, "--audit-archive", archDir, "--strict");
                    Assert(rcBadSel == 1 && outBadSel.Contains("\"InvalidIncomingSelector\":1", StringComparison.Ordinal),
                        "audit-archive tampered selector must fail: " + outBadSel);

                    WriteGzipUtf8(gzPath, BuildSyntheticResearchView(tamperSelector: false, dropNativeUnlocks: true).ToJsonString());
                    var (rcNoNat, outNoNat, _) = RunPda(dll, root, "--audit-archive", archDir, "--strict");
                    Assert(rcNoNat == 1 && outNoNat.Contains("\"NoNativeCard\":1", StringComparison.Ordinal),
                        "audit-archive missing NativeUnlocks must fail strict: " + outNoNat);
                });
            });

            run("SR04-Unifier-4: docs/sr04_scenarios (25200/25500/25800/26100), global TimeoutSeconds uniqueness, and 10 scripts/*.py preserved", () =>
            {
                string root = FindRepoRoot();
                string docsDir = Path.Combine(root, "docs");
                string sr04Dir = Path.Combine(docsDir, "sr04_scenarios");
                ValidatePairedScenario(Path.Combine(sr04Dir, "main_T093_manual.json"), T93Sha, 93, 25200, manualBattles: true, era0: 3);
                ValidatePairedScenario(Path.Combine(sr04Dir, "main_T093_choice.json"), T93Sha, 93, 25500, manualBattles: false, era0: 3);
                ValidatePairedScenario(Path.Combine(sr04Dir, "main_T253_manual.json"), T253Sha, 253, 25800, manualBattles: true, era0: 5);
                ValidatePairedScenario(Path.Combine(sr04Dir, "main_T253_choice.json"), T253Sha, 253, 26100, manualBattles: false, era0: 5);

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
                            if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out JsonElement tProp)) continue;
                            int t = tProp.GetInt32();
                            string rel = Path.GetFileName(dir) + "/" + Path.GetFileName(file);
                            string existing = seen.ContainsKey(t) ? seen[t] : string.Empty;
                            Assert(existing.Length == 0, "Duplicate TimeoutSeconds=" + t + " between " + existing + " and " + rel);
                            seen[t] = rel;
                        }
                    }
                }
                Assert(seen.Count >= 83 &&
                       seen.ContainsKey(25200) && seen.ContainsKey(25500) &&
                       seen.ContainsKey(25800) && seen.ContainsKey(26100),
                    "Expected >= 83 unique TimeoutSeconds including 25200/25500/25800/26100, got " + seen.Count);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
            });
        }

        private static void AssertBuyoutRejected(
            string dll, string root, bool direct, string label,
            Action<JsonObject, JsonObject, JsonObject, JsonObject, JsonObject> mutate)
        {
            WithTempDir(dir =>
            {
                var (action, tool, ev, before, after) = MakeBuyoutSample(direct);
                mutate(action, tool, ev, before, after);
                WriteJsonl(Path.Combine(dir, "action_audit.jsonl"), action);
                WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tool);
                var (rc, stdout, stderr) = RunPda(dll, root, "--audit-buyout", dir);
                Assert(rc == 1 && !stdout.Contains("\"Findings\":{}", StringComparison.Ordinal),
                    "Buyout mutation should fail (" + label + "): rc=" + rc + " out=" + stdout + " err=" + stderr);
            });
        }

        private static void AssertSettlementUnverified(
            string dll, string root, string caseDir, string opRoot, string variant, string label, string selectorFlag = "--case")
        {
            var (rc, stdout, stderr) = RunPda(dll, root, "--audit-settlement", caseDir, selectorFlag, variant, "--operator-root", opRoot);
            Assert(rc == 2 && stdout.Contains("\"result\":\"Unverified\"", StringComparison.Ordinal),
                "Settlement mutation should fail (" + label + "): rc=" + rc + " out=" + stdout + " err=" + stderr);
        }

        private static JsonObject BuildSyntheticResearchView(bool tamperSelector, bool dropNativeUnlocks)
        {
            string proof = new string('a', 64);
            string offerRef = new string('b', 64);
            string giftRef = new string('c', 64);
            byte[] mat = Utf8NoBom.GetBytes("claim-selector/0/1/" + proof);
            byte[] digest = SHA256.HashData(mat);
            uint rawSel = ((uint)digest[0] << 24) | ((uint)digest[1] << 16) | ((uint)digest[2] << 8) | digest[3];
            int selector = (int)(rawSel & 0x7fffffffU);
            if (tamperSelector) selector = selector == 0 ? 1 : selector - 1;

            var techNode = new JsonObject
            {
                ["DefinitionName"] = "Tech_Wheel",
                ["NativeUnlocks"] = dropNativeUnlocks ? (JsonNode?)null : new JsonArray(new JsonObject { ["UnlockType"] = "Constructible", ["UnlockElementName"] = "Dist_Market" }),
                ["UnlockedConstructibles"] = new JsonArray("Dist_Market"),
                ["UnlockedActions"] = new JsonArray("Act_Build"),
                ["UnlockedBy"] = new JsonArray("Act_Build"),
                ["PublicEffects"] = new JsonArray(new JsonObject
                {
                    ["Kind"] = "SimulationEventEffect_UnlockConstructible",
                    ["DefinitionNames"] = new JsonArray("Dist_Market")
                })
            };

            return new JsonObject
            {
                ["Meta"] = new JsonObject
                {
                    ["BridgeVersion"] = "0.6.20", ["EmpireIndex"] = 0, ["Turn"] = 93, ["SandboxFrame"] = 100,
                    ["KnownFameStandings"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1 }),
                    ["EmpireInfo"] = new JsonObject { ["EraStarCatchupInfos"] = new JsonArray() }
                },
                ["UnavailableSections"] = new JsonArray(),
                ["Settlements"] = new JsonArray(new JsonObject { ["SettlementGuid"] = 700, ["Status"] = "City" }),
                ["Diplomacy"] = new JsonObject
                {
                    ["Demands"] = new JsonArray(new JsonObject
                    {
                        ["InitiatorEmpireIndex"] = 1, ["TargetEmpireIndex"] = 0, ["Index"] = selector,
                        ["IncomingReference"] = proof, ["TurnCreated"] = 90, ["GrievanceType"] = "Border",
                        ["GrievanceCount"] = 1, ["TargetGainType"] = "Money", ["Status"] = "Valid",
                        ["TargetTerritoryIndex"] = 12, ["TargetGainParamName"] = "", ["MoneyValueExact"] = 50,
                        ["MoneyValue"] = 50, ["ConversionGain"] = 0, ["ConversionGainExact"] = 0
                    }),
                    ["SurrenderPropositions"] = new JsonArray(new JsonObject
                    {
                        ["WinnerEmpireIndex"] = 1, ["LoserEmpireIndex"] = 0, ["EmpireToFill"] = 0,
                        ["Status"] = "Proposed", ["OfferReference"] = offerRef,
                        ["DemandTerms"] = new JsonArray(new JsonObject
                        {
                            ["DemandIndex"] = selector, ["IncomingReference"] = proof, ["ClaimCreated"] = 90,
                            ["GrievanceType"] = "Border", ["NumberOfGrievances"] = 1, ["DemandGainType"] = "Money",
                            ["CurrentStatus"] = "Valid", ["CurrentValidity"] = true, ["TargetTerritoryIndex"] = 12,
                            ["TargetGainParamName"] = "", ["MoneyPerGrievanceExact"] = 50, ["MoneyPerGrievance"] = 50,
                            ["ConversionGain"] = 0, ["ConversionGainExact"] = 0
                        })
                    }),
                    ["PendingGifts"] = new JsonArray(new JsonObject
                    {
                        ["InitiatorEmpireIndex"] = 0, ["OtherEmpireIndex"] = 1, ["IsInitiator"] = true,
                        ["Status"] = "Proposed", ["ProposedAtTurn"] = 92, ["Review"] = giftRef
                    }),
                    ["InternationalCongress"] = new JsonObject
                    {
                        ["ViewerEmpireIndex"] = 0, ["AnyActiveCivicVote"] = false,
                        ["ActiveCrisisVotes"] = new JsonArray(new JsonObject
                        {
                            ["TurnBegin"] = 91, ["TurnEnd"] = 95, ["DeclaratorEmpireIndex"] = 0,
                            ["TargetedEmpireIndex"] = 1, ["State"] = "Active", ["MyBallotKnown"] = true
                        }),
                        ["Options"] = new JsonArray(new JsonObject
                        {
                            ["ViewerEmpireIndex"] = 0, ["Action"] = "SideWithCrisisDeclarator",
                            ["CrisisSelection"] = "E0-E0-E1-T91-T95"
                        })
                    }
                },
                ["Technology"] = new JsonObject
                {
                    ["AllTechnologies"] = new JsonArray(techNode),
                    ["Queue"] = new JsonArray(
                        new JsonObject { ["DefinitionName"] = "Tech_Wheel", ["QueueIndex"] = 0 },
                        new JsonObject { ["DefinitionName"] = "Tech_Road", ["QueueIndex"] = 1 }),
                    ["QueueObserved"] = true, ["QueueViewerEmpireIndex"] = 0,
                    ["QueueConstraints"] = new JsonArray(new JsonObject { ["Parent"] = "Tech_Wheel", ["Child"] = "Tech_Road" })
                },
                ["EraAndCulture"] = new JsonObject
                {
                    ["EraStars"] = new JsonArray(new JsonObject
                    {
                        ["DefinitionName"] = "Star_Builder", ["UnlockedLevel"] = 1, ["MaxLevel"] = 2,
                        ["AllThresholdsExact"] = new JsonArray(10, 20), ["NextThresholdExact"] = 20,
                        ["FameRewardKnown"] = true, ["FameRewardExact"] = 100,
                        ["EarnedTiers"] = new JsonArray(new JsonObject { ["Level"] = 1, ["UnlockTurn"] = 80 })
                    }),
                    ["AffinityTargets"] = new JsonObject
                    {
                        ["Ability"] = "builder_industry_mode", ["ViewerEmpireIndex"] = 0, ["Turn"] = 93, ["SandboxFrame"] = 100,
                        ["Targets"] = new JsonArray(new JsonObject
                        {
                            ["TargetId"] = 700, ["CityOrderValid"] = true, ["FailureFlags"] = "None", ["ToggledOn"] = false
                        })
                    },
                    ["NextFactionChoice"] = new JsonObject { ["IsChosen"] = false, ["IsConfirmed"] = false }
                },
                ["CultureAndCivics"] = new JsonObject
                {
                    ["ActiveOsmosisEvents"] = new JsonArray(new JsonObject
                    {
                        ["PlayerEventId"] = "osmosis:" + new string('d', 32), ["InfluencerEmpireIndex"] = 1,
                        ["Receiver"] = 0, ["IsChoice"] = true, ["SettlementGuid"] = 700,
                        ["PurchaseOrderValid"] = true, ["DiscardOrderValid"] = false
                    })
                }
            };
        }

        private static JsonArray MakeQueuedItem() => new JsonArray(new JsonObject
        {
            ["ConstructionId"] = 130, ["DefinitionName"] = "part", ["Category"] = "EmpireWideConstructionParticipation",
            ["TargetTileIndex"] = -1, ["QueueIndex"] = 0, ["Population"] = 1
        });

        private static (JsonObject Action, JsonObject Tool, JsonObject Event, JsonObject Before, JsonObject After) MakeBuyoutSample(bool direct)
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
            var before = new JsonObject
            {
                ["ActionId"] = "a1", ["SettlementGuid"] = 903, ["Status"] = "City", ["PopulationExact"] = 3,
                ["ObservedConstructionQueueLength"] = direct ? 0 : 1,
                ["Queue"] = direct ? new JsonArray() : MakeQueuedItem(),
                ["Project"] = new JsonObject
                {
                    ["EmpireIndex"] = 2, ["DefinitionName"] = "parent", ["ParticipationDefinitionName"] = "part",
                    ["ParticipantsObserved"] = true, ["TileIndex"] = 2065, ["SelectedCityFunding"] = !direct,
                    ["Status"] = "InConstruction"
                }
            };
            if (direct)
            {
                before["Catalog"] = new JsonObject
                {
                    ["DefinitionName"] = "part", ["Population"] = 1, ["IsPositionable"] = false,
                    ["IsSharedParticipation"] = true, ["Category"] = "EmpireWideConstructionParticipation"
                };
            }
            var after = JsonNode.Parse(before.ToJsonString())!.AsObject();
            after["PopulationExact"] = 2; after["Queue"] = new JsonArray(); after["ObservedConstructionQueueLength"] = 0; after["Project"] = null;
            var tool = new JsonObject
            {
                ["Turn"] = 24, ["Round"] = 1, ["EmpireIndex"] = 2, ["ReceiptId"] = "r1", ["ToolCallId"] = "c1",
                ["Succeeded"] = true, ["OrderRows"] = 1, ["VerifiedActions"] = 1, ["ToolName"] = "city_buyout",
                ["PendingVerification"] = false,
                ["Observation"] = new JsonObject
                {
                    ["Input"] = new JsonObject { ["Selections"] = new JsonArray(before), ["UnavailableSections"] = new JsonArray() },
                    ["Returned"] = new JsonObject { ["Selections"] = new JsonArray(after), ["UnavailableSections"] = new JsonArray() },
                    ["InputFrame"] = 50, ["ReturnedFrame"] = 53, ["EmpireIndex"] = 2, ["Turn"] = 24,
                    ["ActionIds"] = new JsonArray("a1"), ["GameId"] = "game", ["LoadId"] = "load"
                }
            };
            return (action, tool, ev, before, after);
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
                string key = i.ToString("x32", CultureInfo.InvariantCulture);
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
                var pObj = new JsonObject { ["otherEmpireIndex"] = peer.ToString(CultureInfo.InvariantCulture) };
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
                File.WriteAllText(Path.Combine(runDir, "settlement-" + i.ToString("D4", CultureInfo.InvariantCulture) + ".json"), ledger.ToJsonString(), Utf8NoBom);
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
                string json = view.ToJsonString();
                shas.Add(Sha256UpperUtf8(json));
                WriteGzipUtf8(Path.Combine(empDir, "human_view.json.gz"), json);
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
                else if (v is JsonValue jv2 && jv2.TryGetValue<int>(out int iv)) res[kv.Key] = iv.ToString(CultureInfo.InvariantCulture);
                else res[kv.Key] = v!.GetValue<string>();
            }
            return res;
        }

        private static void ValidatePairedScenario(string path, string sha, int turn, int timeout, bool manualBattles, int era0)
        {
            Assert(File.Exists(path), "Missing SR-04 scenario: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!ContainsByte(raw, 0x0D) && !(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Bad EOL/BOM in " + path);
            using (var doc = JsonDocument.Parse(Utf8NoBom.GetString(raw)))
            {
                var r = doc.RootElement;
                Assert(string.Equals(r.GetProperty("SourceSha256").GetString(), sha, StringComparison.OrdinalIgnoreCase), "SHA mismatch: " + path);
                Assert(r.GetProperty("SourceTurn").GetInt32() == turn && r.GetProperty("TargetTurn").GetInt32() == turn, "Turn mismatch: " + path);
                Assert(r.GetProperty("TimeoutSeconds").GetInt32() == timeout && r.GetProperty("SeatCount").GetInt32() == 4, "Timeout/SeatCount mismatch: " + path);
                Assert(r.GetProperty("Players").GetProperty("ManualBattles").GetBoolean() == manualBattles, "ManualBattles mismatch: " + path);
                Assert(r.GetProperty("Require")[0].GetProperty("Era").GetInt32() == era0, "Era mismatch: " + path);
            }
        }

        private static void AssertFileHygiene(string path, int maxLines, string forbiddenPrefix, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
            Assert(!ContainsByte(raw, 0x0D), path + " must use pure LF.");
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), path + " contains forbidden secret prefix.");
            foreach (string token in banned)
            {
                Assert(!text.Contains(token, StringComparison.Ordinal), path + " contains banned pattern: " + token);
            }
        }

        private static void WriteGzipUtf8(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] data = Utf8NoBom.GetBytes(text);
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
            {
                gz.Write(data, 0, data.Length);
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
            string dir = Path.Combine(Path.GetTempPath(), "sr04_unifier_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { body(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        }

        private static string Sha256UpperUtf8(string s) =>
            BitConverter.ToString(SHA256.HashData(Utf8NoBom.GetBytes(s))).Replace("-", string.Empty);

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
            if (!ok) throw new InvalidOperationException("SR04-Unifier assertion failed: " + msg);
        }
    }
}
