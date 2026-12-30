using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-30 Beta final seal verification suite:
/// - MR29b-P2-2: native PopCost rendered on inspect_definition(unit), unit_def:, and own-army roster
///   lines (omitted cleanly when null, never fabricated as 0, strictly own-army gated).
/// - PlayerScope purity: zero Amplitude.Mercury / UnityEngine / HarmonyLib references in code.
/// - manuals/00..06 line-length cap &lt;= 807 chars and 1M / 70% compaction invariants.
/// - UI &amp; dual-model seal: OverlayHud Era-6 ★21 formatting, watch.js W1..W4 (14 labels, zero XSS),
///   LlmEndpointProfile default model deepseek-v4.1-flash-1214, and xs-dual-1214-qwen4.example.json.
/// </summary>
public static class MR30FinalPlayerScopeManualsAndUiSealTests
{
    private const string ActiveDeepSeekModel = "deepseek-v4.1-flash-1214";
    private const string ActiveQwenModel = "qwen4-max";
    private const int ManualsMaxLineChars = 807;

    private static readonly string[] ExpectedW4ToolKeys =
    {
        "claim_wonder",
        "rename_entity",
        "change_unit_spawn_position",
        "detach_territory",
        "pick_tenet",
        "army_cursor_order",
        "army_action",
        "agent_action",
        "acknowledge_report",
        "minor_action",
        "map_ping",
        "consulate_action",
        "congress_action",
        "culture_transition"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR30-Beta-1 (MR29b-P2-2): PopCost renders from native nullable field on unit def cards and own-army roster, omitted when null", () =>
        {
            var view = BuildMilitaryView(seat: 2, turn: 421, frame: 810);

            // (a) inspect_definition(unit): PopCost appears once when populated, omitted when null.
            var unitDefWithPop = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnit,
                DefinitionName = "Unit_Era6_LineInfantry",
                LocalizedName = "Line Infantry",
                ViewerEmpireIndex = 2,
                Turn = 421,
                Groups =
                {
                    new DefinitionEffectGroupDto
                    {
                        Context = "UnitStats",
                        Label = "Base UnitStats",
                        EngineSource = "GetUnitProperties(def, Zero)",
                        NumericValues = { ["PopCost"] = 1m, ["CombatStrength"] = 48m },
                        SimpleEffectLines = { "PopCost: 1", "CombatStrength: 48" }
                    }
                }
            };
            string renderedDefPop = DefinitionInspectFormatter.FormatResult(unitDefWithPop, view, includeDiagnostics: false);
            Assert(renderedDefPop.Split("PopCost: 1").Length == 2,
                $"inspect_definition(unit) must emit 'PopCost: 1' exactly once:\n{renderedDefPop}");

            var unitDefNullPop = new DefinitionInspectionDto
            {
                Succeeded = true,
                Source = DefinitionInspectionCodes.SourceEngine,
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnit,
                DefinitionName = "Unit_Era6_UnknownPop",
                LocalizedName = "Unknown Pop Unit",
                ViewerEmpireIndex = 2,
                Turn = 421,
                Groups =
                {
                    new DefinitionEffectGroupDto
                    {
                        Context = "UnitStats",
                        Label = "Base UnitStats",
                        EngineSource = "GetUnitProperties(def, Zero)",
                        NumericValues = { ["CombatStrength"] = 50m },
                        SimpleEffectLines = { "CombatStrength: 50" }
                    }
                }
            };
            string renderedDefNull = DefinitionInspectFormatter.FormatResult(unitDefNullPop, view, includeDiagnostics: false);
            Assert(!renderedDefNull.Contains("PopCost", StringComparison.Ordinal),
                $"inspect_definition(unit) must omit PopCost when null (never fabricate 0):\n{renderedDefNull}");

            // (b) view_panel(military, targetId="unit_def:...") via NativeEmpirePreviewPanels.Format.
            string RenderUnitPropsPreview(int? popCost) => NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.UnitPropertiesKind, Viewer = 2, Turn = 421 },
                SandboxFrame = 810,
                Succeeded = true,
                RequestStatus = "Completed",
                UnitProperties = new UnitPropertiesPreviewDto
                {
                    DefinitionName = "Unit_Era6_LineInfantry",
                    ContextGuid = 1001UL,
                    CombatStrengthExact = 48m,
                    UnitUpkeepExact = 10m,
                    PopCost = popCost
                }
            });
            string previewPop1 = RenderUnitPropsPreview(1);
            string previewPop0 = RenderUnitPropsPreview(0);
            string previewPopNull = RenderUnitPropsPreview(null);
            Assert(previewPop1.Contains("PopCost=`1`", StringComparison.Ordinal) &&
                   previewPop0.Contains("PopCost=`0`", StringComparison.Ordinal) &&
                   !previewPopNull.Contains("PopCost", StringComparison.Ordinal),
                $"unit_def preview PopCost mismatch:\n[1] {previewPop1}\n[0] {previewPop0}\n[null] {previewPopNull}");

            // (c) Own-army roster lines (compact, full, and focused military panel detail) + strict own-only guard.
            var ownArmy = view.Military.OwnArmies[0];
            string compactRoster = EnginePanelInspector.FormatArmyUnitRoster(ownArmy, compact: true);
            string fullRoster = EnginePanelInspector.FormatArmyUnitRoster(ownArmy, compact: false);
            string armyDetail = EnginePanelInspector.InspectPanel(view, "military", "7001");
            Assert(compactRoster.Contains("`8001`:", StringComparison.Ordinal) &&
                   compactRoster.Contains("(Str=48,HP=100%,Vet=0,MP=4.0/4.0,PopCost=1)", StringComparison.Ordinal) &&
                   compactRoster.Contains("`8002`:", StringComparison.Ordinal) &&
                   compactRoster.Contains("(Str=54,HP=100%,Vet=0,MP=6.0/6.0,PopCost=0)", StringComparison.Ordinal) &&
                   compactRoster.Contains("`8003`:", StringComparison.Ordinal) &&
                   compactRoster.Contains("(Str=20,HP=100%,Vet=0,MP=4.0/4.0)", StringComparison.Ordinal),
                $"Compact own-army roster PopCost mismatch:\n{compactRoster}");
            Assert(fullRoster.Contains("Str=`48`, HP=`100%`, Vet=`0`, MP=`4.0/4.0`, PopCost=`1`)", StringComparison.Ordinal) &&
                   fullRoster.Contains("Str=`54`, HP=`100%`, Vet=`0`, MP=`6.0/6.0`, PopCost=`0`)", StringComparison.Ordinal) &&
                   fullRoster.Contains("Str=`20`, HP=`100%`, Vet=`0`, MP=`4.0/4.0`)", StringComparison.Ordinal),
                $"Full own-army roster PopCost mismatch:\n{fullRoster}");
            Assert(armyDetail.Contains("`unitId=8001`", StringComparison.Ordinal) &&
                   armyDetail.Contains("Upkeep=10/t, PopCost=1", StringComparison.Ordinal) &&
                   armyDetail.Contains("Upkeep=12/t, PopCost=0", StringComparison.Ordinal) &&
                   armyDetail.Contains("Upkeep=1/t, Vision=", StringComparison.Ordinal),
                $"Focused own-army detail PopCost mismatch:\n{armyDetail}");

            // Foreign army guard: AppendOwnArmyDetail must omit PopCost when OwnerEmpireIndex != viewer.
            var foreignArmy = new ArmyCompleteState
            {
                ArmyGuid = 7099UL,
                OwnerEmpireIndex = 1,
                Name = "ForeignStack",
                Column = 14,
                Row = 12,
                TerritoryIndex = 6,
                TileIndex = 14 + 12 * 76,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 8099UL,
                        DefinitionName = "Unit_Era6_LineInfantry",
                        Upkeep = 10f,
                        UpkeepExact = 10m,
                        PopCost = 1,
                        HealthRatio = 1f
                    }
                }
            };
            Assert(EnginePanelInspector.InspectPanel(new EmpireCompleteHumanView
            {
                Meta = view.Meta,
                Military = new MilitaryCompleteState { OwnArmies = new List<ArmyCompleteState> { foreignArmy } }
            }, "military", "7099").Contains("No matching own army.", StringComparison.Ordinal),
                "Military panel must refuse focused inspection of a foreign armyId.");

            // (d) Pure native source wiring (zero hardcoded unit tables, own-only gate at extractor & CliHost).
            string root = FindRepoRoot();
            string unitCardSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindLLMBridge/NativeUnitCard.cs"));
            string defExtSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindLLMBridge/DefinitionInspector.Extended.cs"));
            string defSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindLLMBridge/DefinitionInspector.cs"));
            string previewSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs"));
            string extractorSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs"));
            string detailSrc = StripCommentsPreservingStrings(ReadRepo(root, "src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs"));

            Assert(unitCardSrc.Contains("definition.PopulationInstantCostDefinition.Constant", StringComparison.Ordinal) &&
                   unitCardSrc.Contains("popCost >= 0 && popCost != int.MaxValue", StringComparison.Ordinal),
                "NativeUnitCard.cs must read native PopulationInstantCostDefinition.Constant with fail-closed sentinel guard.");
            Assert(defExtSrc.Contains("UnitPropertiesSnapshot.ReadUnitPopCost(definition)", StringComparison.Ordinal) &&
                   defSrc.Contains("UnitPropertiesSnapshot.ReadUnitPopCost(unit)", StringComparison.Ordinal) &&
                   previewSrc.Contains("UnitPropertiesSnapshot.ReadUnitPopCost(", StringComparison.Ordinal),
                "DefinitionInspector and EmpireAndSocietyPreviews.Units must reuse UnitPropertiesSnapshot.ReadUnitPopCost.");
            Assert(extractorSrc.Contains("PopCost = exposePrivateStats ? UnitPropertiesSnapshot.ReadUnitPopCost(unit.UnitDefinition) : null", StringComparison.Ordinal) &&
                   detailSrc.Contains("army.OwnerEmpireIndex == view.Meta.EmpireIndex && u.PopCost is int pc && pc >= 0", StringComparison.Ordinal),
                "Own-army PopCost must be gated strictly by exposePrivateStats (Bridge) and OwnerEmpireIndex == view.Meta.EmpireIndex (CliHost).");
        });

        run("MR30-Beta-2: PlayerScope purity has zero Amplitude.Mercury / UnityEngine / HarmonyLib references", () =>
        {
            string root = FindRepoRoot();
            string playerScopeDir = Path.Combine(root, "src", "PlayerScope");
            Assert(Directory.Exists(playerScopeDir), $"Missing PlayerScope directory: {playerScopeDir}");
            string[] files = Directory.GetFiles(playerScopeDir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(files.Length >= 140, $"Expected >= 140 PlayerScope .cs files, found {files.Length}.");

            string[] banned = { "Amplitude.Mercury", "UnityEngine", "HarmonyLib" };
            var violations = new List<string>();
            foreach (string file in files)
            {
                string code = StripCommentsPreservingStrings(File.ReadAllText(file, Encoding.UTF8));
                foreach (string token in banned)
                {
                    if (code.Contains(token, StringComparison.Ordinal))
                        violations.Add($"{Path.GetRelativePath(root, file)} -> {token}");
                }
            }
            Assert(violations.Count == 0,
                $"PlayerScope purity violations found: {string.Join("; ", violations)}");
        });

        run("MR30-Beta-3: manuals/00..06 stay <= 807 chars/line and 1M / 70% compaction invariants hold", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] manuals = Directory.GetFiles(manualsDir, "*.md")
                .Where(p => Regex.IsMatch(Path.GetFileName(p), @"^0[0-6]_.*\.md$", RegexOptions.CultureInvariant))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(manuals.Length == 7, $"Expected exactly 7 manuals (00..06), found {manuals.Length}.");

            foreach (string path in manuals)
            {
                string name = Path.GetFileName(path);
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    Assert(lines[i].Length <= ManualsMaxLineChars,
                        $"{name}:{i + 1} length {lines[i].Length} exceeds {ManualsMaxLineChars} chars.");
                    Assert(!Regex.IsMatch(lines[i], @"\b80K\b", RegexOptions.CultureInvariant),
                        $"{name}:{i + 1} contains stale '80K' label.");
                }
            }

            Assert(ContinuationPromptBudget.BudgetChars == 80_000,
                $"ContinuationPromptBudget.BudgetChars must remain 80_000 (got {ContinuationPromptBudget.BudgetChars}).");
            Assert(PromptBudgetPolicy.HighCapacity1M70.ContinuationHardBudgetChars == 980_000,
                $"HighCapacity1M70.ContinuationHardBudgetChars must be 980_000 (got {PromptBudgetPolicy.HighCapacity1M70.ContinuationHardBudgetChars}).");
            Assert(PromptBudgetPolicy.MaxSafeHighCapacityInputTokens == 570_000,
                $"MaxSafeHighCapacityInputTokens must be 570_000 (got {PromptBudgetPolicy.MaxSafeHighCapacityInputTokens}).");
            Assert(ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars == 1_250_000,
                $"MaxSafeHighCapacityHardBudgetChars must be 1_250_000 (got {ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars}).");
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(980_000) == "980K" &&
                   ToolOutputContinuationCompactor.FormatBudgetLabel(1_250_000) == "1250K",
                "FormatBudgetLabel must format 980K and 1250K dynamically.");

            string samplePayload = string.Join("\n", Enumerable.Repeat("city row payload data sample", 120));
            string summary980 = ContinuationPromptBudget.BuildToolSummary(samplePayload, 600, "view_panel", 980_000);
            Assert(summary980.Contains("980K in-turn continuation budget", StringComparison.Ordinal) &&
                   !Regex.IsMatch(summary980, @"\b80K\b", RegexOptions.CultureInvariant),
                $"BuildToolSummary(980K) must emit dynamic 980K label with zero stale '80K' label:\n{summary980}");
        });

        run("MR30-Beta-4: OverlayHud Era-6 ★21, watch.js W1..W4 (14 labels, zero XSS), and dual-1214/qwen4 model seal", () =>
        {
            string root = FindRepoRoot();

            // OverlayHud Era-6 ★21 (omits /0 when EraStarsRequired <= 0).
            string overlaySrc = ReadRepo(root, "src/HumankindArena.OverlayHud/TopLeftOverlayForm.Rendering.cs");
            Assert(overlaySrc.Contains("emp.EraStarsRequired > 0 ? $\"★{emp.EraStarsCount}/{emp.EraStarsRequired}\" : $\"★{emp.EraStarsCount}\"", StringComparison.Ordinal) &&
                   !overlaySrc.Contains("名望{emp.Fame:F0} ★{emp.EraStarsCount}/{emp.EraStarsRequired}", StringComparison.Ordinal),
                "OverlayHud TopLeftOverlayForm.Rendering.cs must render Era-6 stars as ★21 (omitting /0 when EraStarsRequired <= 0).");

            // watch.js W1..W4 + 14 tool labels + zero XSS sinks + no standings.sort(.
            string watchJs = ReadRepo(root, "src/HumankindArena.WebDashboard/wwwroot/watch.js");
            string[] bannedSinks =
            {
                "inner" + "HTML",
                "outer" + "HTML",
                "document." + "write",
                "ev" + "al(",
                "new " + "Function",
                "insertAdjacent" + "HTML"
            };
            foreach (string sink in bannedSinks)
                Assert(!watchJs.Contains(sink, StringComparison.Ordinal), $"Forbidden XSS sink in watch.js: {sink}");
            Assert(!Regex.IsMatch(watchJs, @"standings\s*\.sort\s*\(", RegexOptions.CultureInvariant),
                "watch.js must never re-sort authoritative end.standings.");
            foreach (string anchor in new[] { "lateGameStrip", "turnsUntilDetonation", "coherentLateGame", "tieBreakAuditBadge" })
                Assert(watchJs.Contains(anchor, StringComparison.Ordinal), $"watch.js missing W1..W3 anchor: {anchor}");
            Assert(ExpectedW4ToolKeys.Length == 14, "Expected exactly 14 W4 tool keys.");
            foreach (string key in ExpectedW4ToolKeys)
                Assert(watchJs.Contains(key + ":", StringComparison.Ordinal), $"watch.js missing W4 tool label key: {key}");

            // Dual-model seal: default LlmEndpointProfile + xs-dual-1214-qwen4.example.json.
            var defaultProfile = new LlmEndpointProfile();
            Assert(defaultProfile.Model == ActiveDeepSeekModel &&
                   !defaultProfile.Model.Contains("1017", StringComparison.Ordinal),
                $"LlmEndpointProfile.Model must default to '{ActiveDeepSeekModel}', got '{defaultProfile.Model}'.");

            string dualJson = ReadRepo(root, "scripts/profiles/xs-dual-1214-qwen4.example.json");
            Assert(!dualJson.Contains("1017", StringComparison.Ordinal),
                "xs-dual-1214-qwen4.example.json must contain zero references to retired 1017.");
            var dualCfg = JsonSerializer.Deserialize<ArenaMatchConfig>(dualJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Assert(dualCfg.DefaultModelProfile.Model == ActiveDeepSeekModel &&
                   !dualCfg.DefaultModelProfile.Stream &&
                   dualCfg.ResolveProfileForEmpire(0).Model == ActiveDeepSeekModel &&
                   !dualCfg.ResolveProfileForEmpire(0).Stream &&
                   dualCfg.ResolveProfileForEmpire(1).Model == ActiveQwenModel &&
                   !dualCfg.ResolveProfileForEmpire(1).Stream &&
                   dualCfg.ResolveProfileForEmpire(2).Model == ActiveDeepSeekModel &&
                   !dualCfg.ResolveProfileForEmpire(2).Stream &&
                   dualCfg.ResolveProfileForEmpire(3).Model == ActiveQwenModel &&
                   !dualCfg.ResolveProfileForEmpire(3).Stream,
                "xs-dual-1214-qwen4.example.json must lock Seats 0,2=1214, Seats 1,3=qwen4-max, and Stream=false everywhere.");
        });
    }

    private static EmpireCompleteHumanView BuildMilitaryView(int seat, int turn, int frame)
    {
        var army = new ArmyCompleteState
        {
            ArmyGuid = 7001UL,
            OwnerEmpireIndex = seat,
            Name = "FirstDivision",
            Column = 10,
            Row = 12,
            TerritoryIndex = 5,
            TileIndex = 10 + 12 * 76,
            MovementSpeed = 4f,
            CombatStrength = 122f,
            CombatStrengthExact = 122m,
            Upkeep = 23f,
            UpkeepExact = 23m,
            CanMoveOnWater = false,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = 8001UL,
                    DefinitionName = "Unit_Era6_LineInfantry",
                    LocalizedName = "Line Infantry",
                    CombatStrength = 48f,
                    CombatStrengthExact = 48m,
                    HealthRatio = 1f,
                    VeterancyLevel = 0f,
                    Upkeep = 10f,
                    UpkeepExact = 10m,
                    PopCost = 1,
                    VisionRange = 3f,
                    AttackRange = 1f,
                    LandSpeed = 4f,
                    NavalSpeed = 4f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m
                },
                new()
                {
                    UnitGuid = 8002UL,
                    DefinitionName = "Unit_Era6_Helicopter",
                    LocalizedName = "Helicopter",
                    CombatStrength = 54f,
                    CombatStrengthExact = 54m,
                    HealthRatio = 1f,
                    VeterancyLevel = 0f,
                    Upkeep = 12f,
                    UpkeepExact = 12m,
                    PopCost = 0,
                    VisionRange = 4f,
                    AttackRange = 1f,
                    LandSpeed = 6f,
                    NavalSpeed = 6f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m
                },
                new()
                {
                    UnitGuid = 8003UL,
                    DefinitionName = "Unit_Era1_Scout",
                    LocalizedName = "Scout",
                    CombatStrength = 20f,
                    CombatStrengthExact = 20m,
                    HealthRatio = 1f,
                    VeterancyLevel = 0f,
                    Upkeep = 1f,
                    UpkeepExact = 1m,
                    PopCost = null,
                    VisionRange = 3f,
                    AttackRange = 1f,
                    LandSpeed = 4f,
                    NavalSpeed = 3f,
                    MovementRatio = 1f,
                    MovementRatioExact = 1m
                }
            }
        };

        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "game-mr30-beta",
                LoadId = "load-mr30-beta",
                SandboxFrame = frame,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Brazil",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsInBattle = false
            },
            Military = new MilitaryCompleteState
            {
                TotalCombatStrength = 122f,
                ArmyMaximumSize = 6,
                OwnArmiesTotalCount = 1,
                OwnArmies = new List<ArmyCompleteState> { army }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Brasilia",
                    Status = "City"
                }
            }
        };
    }

    private static string StripCommentsPreservingStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("MR30-Beta assertion failed: " + message);
    }
}
