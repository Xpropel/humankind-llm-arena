using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-04 tests for R13 per-battle Confirmation AI-delegation guidance (schema + MandatoryDecisionService),
/// LiveLateTelemetryPanel HighCapacity policy wiring, and unclipped SummarizeReadySpawnSlotTypes.
/// </summary>
public static class SR04PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR04-1 (R13): FormatConfirmationAiNote covers all 6 single-battle states without naming disabled or manual-blocked actions", () =>
        {
            BattleCompleteState MakeBattle(ulong id, bool? ownReady, bool? defReady, bool forceAi, bool manual) => new BattleCompleteState
            {
                BattleGuid = id,
                ViewerBattleSlot = 0,
                BattleState = BattleActionPolicy.StateConfirmation,
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 2,
                AttackerConfirmationReady = true,
                DefenderConfirmationReady = defReady,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2,
                    BattleState = BattleActionPolicy.StateConfirmation,
                    OwnContenderVerified = true,
                    OwnConfirmationReady = ownReady,
                    CanConfirmNow = ownReady == false,
                    CanSetAiControlNow = true,
                    ForceAIControl = forceAi,
                    RequireManualBattles = manual,
                    PlayerControlEnabled = true
                }
            };

            // 1. Already confirmed with ai/auto_deploy only -> wait for opponent, zero confirm/instant/retreat commands.
            string confirmed = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(101UL, true, true, false, false), 2, new[] { "ai", "auto_deploy" }, enforceManual: false);
            Assert(confirmed.Contains("wait for opponent", StringComparison.Ordinal) &&
                   !ContainsCommandWord(confirmed, "confirm") &&
                   !ContainsCommandWord(confirmed, "instant") &&
                   !ContainsCommandWord(confirmed, "retreat"),
                $"Confirmed battle note leaked disabled command: {confirmed}");

            // 2. Unknown confirmation eligibility -> refresh, zero confirm/instant/retreat commands.
            string unknown = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(102UL, null, null, true, false), 2, new[] { "ai" }, enforceManual: false);
            Assert(unknown.Contains("unknown", StringComparison.Ordinal) &&
                   unknown.Contains("refresh `battle:102`", StringComparison.Ordinal) &&
                   !ContainsCommandWord(unknown, "confirm") &&
                   !ContainsCommandWord(unknown, "instant") &&
                   !ContainsCommandWord(unknown, "retreat"),
                $"Unknown confirmation note leaked disabled command: {unknown}");

            // 3. Unconfirmed manual with confirm/ai only -> (call confirm)., zero instant/retreat.
            string manualOnly = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(103UL, false, false, false, true), 2, new[] { "confirm", "ai" }, enforceManual: true);
            Assert(manualOnly.Contains("(call confirm).", StringComparison.Ordinal) &&
                   !manualOnly.Contains("instant", StringComparison.Ordinal) &&
                   !manualOnly.Contains("retreat", StringComparison.Ordinal),
                $"Manual battle note leaked instant/retreat: {manualOnly}");

            // 4. Unconfirmed with confirm/instant/ai (no retreat) -> (call confirm or instant)., zero retreat.
            string noRetreat = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(104UL, false, false, false, false), 2, new[] { "confirm", "instant", "ai" }, enforceManual: false);
            Assert(noRetreat.Contains("(call confirm or instant).", StringComparison.Ordinal) &&
                   !noRetreat.Contains("retreat", StringComparison.Ordinal),
                $"No-retreat battle note leaked retreat: {noRetreat}");

            // 5. Unconfirmed with all three -> (call confirm, instant, or retreat).
            string allThree = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(105UL, false, false, false, false), 2, new[] { "confirm", "instant", "retreat", "ai" }, enforceManual: false);
            Assert(allThree.Contains("(call confirm, instant, or retreat).", StringComparison.Ordinal),
                $"All-three battle note mismatch: {allThree}");

            // 6. Unconfirmed with ai only (no resolution command confirmed) -> refresh, zero confirm/instant/retreat.
            string noRes = MandatoryDecisionService.FormatConfirmationAiNote(
                MakeBattle(106UL, false, false, false, false), 2, new[] { "ai" }, enforceManual: false);
            Assert(noRes.Contains("no resolution command is currently confirmed", StringComparison.Ordinal) &&
                   noRes.Contains("refresh `battle:106`", StringComparison.Ordinal) &&
                   !noRes.Contains("instant", StringComparison.Ordinal) &&
                   !noRes.Contains("retreat", StringComparison.Ordinal),
                $"No-resolution note leaked instant/retreat: {noRes}");
        });

        run("SR04-2 (R13): Mixed 2-battle schema and MandatoryDecisionService stay strictly scoped per battle", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 2,
                    Turn = 148,
                    BridgeVersion = "0.6.20",
                    NumberOfMajorEmpires = 4,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new FameStandingDto { EmpireIndex = 0 },
                        new FameStandingDto { EmpireIndex = 2 }
                    }
                },
                EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4 },
                Military = new MilitaryCompleteState
                {
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = 9001UL,
                            ViewerBattleSlot = 0,
                            BattleState = BattleActionPolicy.StateConfirmation,
                            IsFinished = false,
                            AttackerEmpireIndex = 0,
                            DefenderEmpireIndex = 2,
                            AttackerConfirmationReady = false,
                            DefenderConfirmationReady = true,
                            CanHumanInstantResolve = true,
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = 2,
                                BattleState = BattleActionPolicy.StateConfirmation,
                                ViewerRole = "Defender",
                                OwnGroupRole = "Defender",
                                OwnContenderVerified = true,
                                OwnConfirmationReady = true,
                                CanConfirmNow = false,
                                CanSetAiControlNow = true,
                                CanSetAutoDeployNow = true,
                                ForceAIControl = true,
                                RequireManualBattles = true,
                                PlayerControlEnabled = true
                            }
                        },
                        new BattleCompleteState
                        {
                            BattleGuid = 9002UL,
                            ViewerBattleSlot = 1,
                            BattleState = BattleActionPolicy.StateConfirmation,
                            IsFinished = false,
                            AttackerEmpireIndex = 0,
                            DefenderEmpireIndex = 2,
                            AttackerConfirmationReady = true,
                            DefenderConfirmationReady = false,
                            CanHumanInstantResolve = true,
                            ViewerTurn = new BattleViewerTurnDto
                            {
                                EmpireIndex = 2,
                                BattleState = BattleActionPolicy.StateConfirmation,
                                ViewerRole = "Defender",
                                OwnGroupRole = "Defender",
                                OwnContenderVerified = true,
                                OwnConfirmationReady = false,
                                CanConfirmNow = true,
                                CanRetreatNow = false,
                                CanRequestInstantResolveNow = true,
                                CanSetAiControlNow = true,
                                ForceAIControl = true,
                                RequireManualBattles = true,
                                PlayerControlEnabled = true
                            }
                        }
                    }
                }
            };

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["battleId"] = new JsonObject { ["type"] = "string" },
                    ["action"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("confirm", "instant", "retreat", "ai", "auto_deploy"),
                        ["description"] = "static"
                    }
                }
            };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", parameters, view, requireManualBattles: true, replyOnly: false);
            string desc = parameters["properties"]!["action"]!["description"]!.GetValue<string>();
            int idx9001 = desc.IndexOf("Battle 9001:", StringComparison.Ordinal);
            int idx9002 = desc.IndexOf("Battle 9002:", StringComparison.Ordinal);
            Assert(idx9001 >= 0 && idx9002 > idx9001, $"Missing per-battle R13 segments in description: {desc}");
            string seg9001 = desc.Substring(idx9001, idx9002 - idx9001);
            string seg9002 = desc.Substring(idx9002);

            Assert(seg9001.Contains("wait for opponent", StringComparison.Ordinal) &&
                   !ContainsCommandWord(seg9001, "confirm") &&
                   !ContainsCommandWord(seg9001, "instant") &&
                   !ContainsCommandWord(seg9001, "retreat"),
                $"Confirmed battle 9001 segment leaked resolution commands: {seg9001}");
            Assert(seg9002.Contains("(call confirm).", StringComparison.Ordinal) &&
                   !desc.Contains("instant", StringComparison.Ordinal) &&
                   !desc.Contains("retreat", StringComparison.Ordinal),
                $"Manual battle 9002 segment leaked instant/retreat: {desc}");

            var items = MandatoryDecisionService.EvaluateAll(view).Where(i => i.Category == "ActiveBattle").ToList();
            var item9001 = items.Single(i => i.ReferenceId == "9001");
            var item9002 = items.Single(i => i.ReferenceId == "9002");
            Assert(item9001.IsAdvisoryOnly && !item9001.IsHardEngineLock &&
                   !item9001.ShortPromptLine.Contains("instant", StringComparison.Ordinal) &&
                   !item9001.ShortPromptLine.Contains("retreat", StringComparison.Ordinal),
                $"Battle 9001 advisory item invalid: {item9001.ShortPromptLine}");
            Assert(item9002.IsHardEngineLock &&
                   item9002.ShortPromptLine.Contains("(call confirm).", StringComparison.Ordinal) &&
                   !item9002.ShortPromptLine.Contains("instant", StringComparison.Ordinal) &&
                   !item9002.ShortPromptLine.Contains("retreat", StringComparison.Ordinal),
                $"Battle 9002 hard-lock item leaked instant/retreat: {item9002.ShortPromptLine}");
        });

        run("SR04-3: LiveLateTelemetryPanel wires PromptBudgetPolicy into AppendAirPatrolsAndInfrastructure and AppendCompactLateWarDetails", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs"), Encoding.UTF8);
            Assert(src.Contains("PromptBudgetPolicy? policy = highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : null;", StringComparison.Ordinal) &&
                   src.Split("LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sb, data, view, policy);").Length == 3 &&
                   src.Contains("LateWarTelemetryPanels.AppendCompactLateWarDetails(sb, view, data, policy);", StringComparison.Ordinal),
                "LiveLateTelemetryPanel.cs must pass policy to both AppendAirPatrolsAndInfrastructure call sites and AppendCompactLateWarDetails.");
        });

        run("SR04-4: ActionAvailabilityHelpers SummarizeReadySpawnSlotTypes returns all ready spawn types and line caps hold", () =>
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 7001UL,
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new UnitSpawnSlotDto { UnitSpawnType = "Land", CanSelectNow = true },
                    new UnitSpawnSlotDto { UnitSpawnType = "Maritime", CanSelectNow = true },
                    new UnitSpawnSlotDto { UnitSpawnType = "Air", CanSelectNow = true },
                    new UnitSpawnSlotDto { UnitSpawnType = "Carrier", CanSelectNow = true },
                    new UnitSpawnSlotDto { UnitSpawnType = "Missile", CanSelectNow = true },
                    new UnitSpawnSlotDto { UnitSpawnType = "Strategic", CanSelectNow = true }
                }
            };
            string readyTypes = ActionAvailabilityEvaluator.SummarizeReadySpawnSlotTypes(city);
            Assert(readyTypes == "Land|Maritime|Air|Carrier|Missile|Strategic",
                $"SummarizeReadySpawnSlotTypes must not clip at 4 types: {readyTypes}");

            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new (string Path, int Max)[]
            {
                ("src/HumankindArena.CliHost/MandatoryDecisionService.cs", 940),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 970),
                ("src/HumankindArena.CliHost/ActionAvailabilityHelpers.cs", 940),
                ("src/HumankindArena.Orchestrator/Tests/SR01PromptSchemaTests.cs", 1_000),
                ("src/HumankindArena.Orchestrator/Tests/SR04PromptSchemaTests.cs", 1_000)
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full, Encoding.UTF8);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }
        });
    }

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

    private static bool ContainsCommandWord(string text, string word) =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
