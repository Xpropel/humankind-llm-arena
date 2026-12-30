using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 tests covering:
/// - Dynamic 700k profile JSON configs (xover_armA.json, xover_armB.json, highcap_700k_default.json):
///   UseDynamicProfileBudget=true, symmetric crossover arms, zero 1017/secrets, redacted clone round-trip.
/// - SchemaReview (R13) 6-case battle_command schema &amp; end_turn gate verification.
/// - ScopeReview regression guard ensuring contender_not_verified and mismatched BattleState never leak
///   into DynamicActionSchemaPersonalizer.EnrichMilitarySchema or PlayerReplyScope.Allows.
/// </summary>
public static class SR18PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-1a: xover_arm{A,B} and highcap_700k_default remain credential-free on disk without 1017 or secrets", () =>
        {
            string root = FindRepoRoot();
            string armAPath = Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armA.json");
            string armBPath = Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armB.json");
            string defPath = Path.Combine(root, "docs/sr12_scenarios/profiles/highcap_700k_default.json");

            string secretPrefix = "sk-" + "st-";
            foreach (string path in new[] { armAPath, armBPath, defPath })
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                Assert(!raw.Contains(secretPrefix, StringComparison.Ordinal), $"{Path.GetFileName(path)} must not contain secrets.");
                Assert(!raw.Contains("1017", StringComparison.Ordinal), $"{Path.GetFileName(path)} must not reference deprecated 1017 models.");
                var rawObj = JsonNode.Parse(raw)!.AsObject();
                Assert(string.IsNullOrEmpty(rawObj["DefaultModelProfile"]?["ApiKey"]?.GetValue<string>()),
                    $"{Path.GetFileName(path)} DefaultModelProfile must remain credential-free on disk.");
                if (rawObj["EmpireModelOverrides"] is JsonObject overrides)
                    Assert(overrides.All(kv => string.IsNullOrEmpty(kv.Value?["ApiKey"]?.GetValue<string>())),
                        $"{Path.GetFileName(path)} EmpireModelOverrides must remain credential-free on disk.");
            }
        });

        run("SR18-1b: xover_arm{A,B} and highcap_700k_default enable dynamic 700k/570,784 runtime policies symmetrically (env keys excluded from redacted clone)", () =>
        {
            string root = FindRepoRoot();
            string armAPath = Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armA.json");
            string armBPath = Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armB.json");
            string defPath = Path.Combine(root, "docs/sr12_scenarios/profiles/highcap_700k_default.json");

            var armA = ArenaMatchConfig.LoadFromFile(armAPath);
            var armB = ArenaMatchConfig.LoadFromFile(armBPath);
            var defCfg = ArenaMatchConfig.LoadFromFile(defPath);

            foreach (var cfg in new[] { armA, armB, defCfg })
            {
                var cb = cfg.ContextBudget;
                Assert(cb.UseDynamicProfileBudget && cb.EnableHighCapacityPromptBudget &&
                       cb.ContextWindowTokens == 1_000_000 && Math.Abs(cb.TargetContextUtilizationRatio - 0.70) < 1e-9,
                    $"{cfg.RunName} must enable UseDynamicProfileBudget at 1M/0.70.");
                var redacted = cfg.CreateRedactedClone();
                Assert(redacted.ContextBudget.UseDynamicProfileBudget &&
                       redacted.DefaultModelProfile.ApiKey is "" or "****" &&
                       redacted.EmpireModelOverrides.Values.All(v => v.ApiKey is "" or "****"),
                    $"{cfg.RunName} CreateRedactedClone must preserve UseDynamicProfileBudget=true and scrub ApiKey.");
            }

            Assert(armA.ContextBudget.UseDynamicProfileBudget == armB.ContextBudget.UseDynamicProfileBudget &&
                   armA.ContextBudget.EnableHighCapacityPromptBudget == armB.ContextBudget.EnableHighCapacityPromptBudget &&
                   armA.ContextBudget.ContextWindowTokens == armB.ContextBudget.ContextWindowTokens &&
                   Math.Abs(armA.ContextBudget.TargetContextUtilizationRatio - armB.ContextBudget.TargetContextUtilizationRatio) < 1e-9 &&
                   armA.ContextBudget.OutputReserveTokens == armB.ContextBudget.OutputReserveTokens &&
                   armA.ContextBudget.SystemAndToolSchemaReserveTokens == armB.ContextBudget.SystemAndToolSchemaReserveTokens,
                "xover_armA and xover_armB must share identical ContextBudget settings.");

            Assert(armA.ResolveProfileForEmpire(0).Model == "deepseek-v4.1-flash-1214" &&
                   armA.ResolveProfileForEmpire(1).Model == "qwen4-max" &&
                   armB.ResolveProfileForEmpire(0).Model == "qwen4-max" &&
                   armB.ResolveProfileForEmpire(1).Model == "deepseek-v4.1-flash-1214",
                "xover_armA and xover_armB must mirror 1214/qwen4-max seat assignments.");

            var pA0 = EmpireTurnToolSession.ResolvePromptPolicy(armA.ContextBudget, armA.ResolveProfileForEmpire(0), 36_000);
            var pA1 = EmpireTurnToolSession.ResolvePromptPolicy(armA.ContextBudget, armA.ResolveProfileForEmpire(1), 36_000);
            var pDef1 = EmpireTurnToolSession.ResolvePromptPolicy(defCfg.ContextBudget, defCfg.ResolveProfileForEmpire(1), 36_000);
            Assert(pA0.TargetUserPromptChars == 420_578 && pA0.ContinuationHardBudgetChars == 981_348,
                $"Expected 1214 dynamic policy 420578/981348, got {pA0.TargetUserPromptChars}/{pA0.ContinuationHardBudgetChars}.");
            Assert(pA1.TargetUserPromptChars == 515_789 && pA1.ContinuationHardBudgetChars == 1_203_509 &&
                   pDef1 == pA1,
                $"Expected qwen4-max dynamic policy 515789/1203509, got {pA1.TargetUserPromptChars}/{pA1.ContinuationHardBudgetChars}.");
        });

        run("SR18-2: SchemaReview (R13) preserves exact 6-case battle_command schema, panel note, and end_turn gate", () =>
        {
            var (view, battle, me) = BuildConfirmationBattleView();
            void Check(string label, bool? confirmed, bool? allow, bool manual, bool force, string[] expectedChoices, bool expectedAllowed, bool expectNote)
            {
                me.OwnConfirmationReady = confirmed;
                battle.DefenderConfirmationReady = confirmed;
                me.CanConfirmNow = allow;
                me.ForceAIControl = force;
                me.CanRequestInstantResolveNow = false;
                me.CanRetreatNow = false;
                me.RequireManualBattles = manual;
                battle.CanHumanInstantResolve = false;

                var schema = CloneBattleCommandSchema();
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", schema, view, manual, replyOnly: false);
                var choices = schema["properties"]!["action"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();
                string panel = EnginePanelInspector.RenderBattleTurnPanelForPolicy(view, "5580", PromptBudgetPolicy.HighCapacity1M70);
                bool hasNote = panel.Split('\n').Any(x => x.Contains("auto-confirm Confirmation", StringComparison.Ordinal));
                var gate = MandatoryDecisionService.EvaluateEndTurnGate(view, currentRound: 1, turnSummary: "probe");

                Assert(choices.SequenceEqual(expectedChoices),
                    $"{label}: expected choices [{string.Join(",", expectedChoices)}], got [{string.Join(",", choices)}].");
                Assert(gate.AllowedToEndTurn == expectedAllowed,
                    $"{label}: expected AllowedToEndTurn={expectedAllowed}, got {gate.AllowedToEndTurn}.");
                Assert(hasNote == expectNote,
                    $"{label}: expected panel auto-confirm note={expectNote}, got {hasNote}.");
            }

            Check("confirmed", true, false, false, true, new[] { "ai", "auto_deploy" }, true, false);
            Check("unknown_confirmation", null, null, false, true, new[] { "ai", "auto_deploy" }, true, true);
            Check("manual_confirm_only", false, true, true, true, new[] { "confirm", "ai" }, false, true);
            Check("native_confirm_only", false, true, false, true, new[] { "confirm", "ai", "auto_deploy" }, false, true);
            Check("validator_no", false, false, false, true, new[] { "ai", "auto_deploy" }, true, true);
            Check("unforced", false, true, false, false, new[] { "confirm", "ai", "auto_deploy" }, false, false);
        });

        run("SR18-3: ScopeReview contender_not_verified and mismatched BattleState never leak into battle_command schema or PlayerReplyScope", () =>
        {
            bool hasBattleSpec = TurnToolCatalog.TryGetSpec("battle_command", out var battleSpec);
            bool hasCitySpec = TurnToolCatalog.TryGetSpec("city_queue", out var citySpec);
            Assert(hasBattleSpec && hasCitySpec,
                "Catalog must expose battle_command and city_queue.");
            var confirm5580 = new Dictionary<string, string> { { "battleId", "5580" }, { "action", "confirm" } };
            var confirm5064 = new Dictionary<string, string> { { "battleId", "5064" }, { "action", "confirm" } };

            // Baseline valid confirmation.
            var (validView, _, _) = BuildConfirmationBattleView();
            var validSchema = CloneBattleCommandSchema();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", validSchema, validView, false, false);
            Assert(validSchema["properties"]!["battleId"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).SequenceEqual(new[] { "5580" }),
                "Valid confirmation battle must narrow battleId enum to [5580].");
            Assert(PlayerReplyScope.Allows(battleSpec, confirm5580, validView) &&
                   !PlayerReplyScope.Allows(battleSpec, confirm5064, validView) &&
                   !PlayerReplyScope.Allows(citySpec, confirm5580, validView),
                "PlayerReplyScope must allow only battle_command for active battle 5580.");

            // contender_not_verified must NOT leak into EnrichMilitarySchema or PlayerReplyScope or hard lock.
            var (unverifiedView, _, unverifiedMe) = BuildConfirmationBattleView();
            unverifiedMe.OwnContenderVerified = false;
            var unverifiedSchema = CloneBattleCommandSchema();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", unverifiedSchema, unverifiedView, false, false);
            Assert(unverifiedSchema["properties"]!["battleId"]!["enum"] == null &&
                   unverifiedSchema["properties"]!["action"]!["description"]!.GetValue<string>() == "static" &&
                   MandatoryDecisionService.GetBattleHardLockBattles(unverifiedView).Count == 0 &&
                   !PlayerReplyScope.Allows(battleSpec, confirm5580, unverifiedView),
                "contender_not_verified must not enrich battle_command schema, hard-lock, or pass PlayerReplyScope.");

            // Mismatched BattleState (Siege vs Confirmation) must NOT leak into EnrichMilitarySchema or PlayerReplyScope.
            var (diffPhaseView, _, diffMe) = BuildConfirmationBattleView();
            diffMe.BattleState = "Siege";
            var diffSchema = CloneBattleCommandSchema();
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", diffSchema, diffPhaseView, requireManualBattles: false, replyOnly: false);
            Assert(diffSchema["properties"]!["battleId"]!["enum"] == null &&
                   diffSchema["properties"]!["action"]!["description"]!.GetValue<string>() == "static" &&
                   MandatoryDecisionService.GetBattleHardLockBattles(diffPhaseView).Count == 0 &&
                   !PlayerReplyScope.Allows(battleSpec, confirm5580, diffPhaseView),
                "Mismatched BattleState must not enrich battle_command schema, hard-lock, or pass PlayerReplyScope.");

            // Mismatched viewer and finished battle fail closed in PlayerReplyScope.
            var (mismatchViewer, _, mismatchMe) = BuildConfirmationBattleView();
            mismatchMe.EmpireIndex = 1;
            var (finishedView, finishedBattle, _) = BuildConfirmationBattleView();
            finishedBattle.IsFinished = true;
            Assert(!PlayerReplyScope.Allows(battleSpec, confirm5580, mismatchViewer) &&
                   !PlayerReplyScope.Allows(battleSpec, confirm5580, finishedView),
                "mismatched_viewer and finished battles must fail closed in PlayerReplyScope.");
        });

        run("SR18-4: SR-18 files satisfy LF, no-BOM, line-cap, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines)[]
            {
                ("docs/sr12_scenarios/profiles/xover_armA.json", 200),
                ("docs/sr12_scenarios/profiles/xover_armB.json", 200),
                ("docs/sr12_scenarios/profiles/highcap_700k_default.json", 200),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR18PromptSchemaTests.cs", 1000)
            };
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault("
            };
            foreach (var (rel, maxLines) in targets)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                int lineCount = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} exceeds line cap ({lineCount} > {maxLines}).");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains forbidden pattern '{bad}'.");
            }
        });
    }

    private static (EmpireCompleteHumanView View, BattleCompleteState Battle, BattleViewerTurnDto Viewer) BuildConfirmationBattleView()
    {
        var viewer = new BattleViewerTurnDto
        {
            EmpireIndex = 2, CurrentTurn = 94, BattleState = "Confirmation", ViewerRole = "Defender",
            PlayerControlEnabled = true, OwnContenderVerified = true, OwnConfirmationReady = false,
            CanConfirmNow = true, CanRequestInstantResolveNow = true,
            CanSetAiControlNow = true, CanSetAutoDeployNow = true, ForceAIControl = true
        };
        var battle = new BattleCompleteState
        {
            BattleGuid = 5580UL, BattleState = "Confirmation", AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
            IsFinished = false, IsAmbush = false, CanHumanInstantResolve = true, ViewerTurn = viewer
        };
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", IsAlive = true, EmpireIndex = 2, Turn = 94,
                SandboxFrame = 679, IsReady = true, IsLockedByMandatories = false
            },
            Military = new MilitaryCompleteState { ActiveBattles = new List<BattleCompleteState> { battle } }
        };
        return (view, battle, viewer);
    }

    private static JsonObject CloneBattleCommandSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["battleId"] = new JsonObject { ["type"] = "string" },
            ["action"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray("confirm", "instant", "retreat", "ai"),
                ["description"] = "static"
            }
        }
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
