using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-15 tests covering:
/// - B06: city-coupled same-city worker transfer pairs &amp; per-city spawnType descriptions
///   (matching the SR10 schema review of worker and spawn options by city).
/// - Section IX / R09: dynamic 700,000-token / 2,800,000-char effective budget per model config
///   while preserving legacy R46/MR02/MR28 570K/1.25M defaults intact.
/// </summary>
public static class SR15PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR15-1 (B06): EnrichCityWorkers computes strict same-city transfer pairs and embeds per-city breakdown idempotently", () =>
        {
            // Mirrors SR10 T296 Seat 1 cities 903 (only Science open) and 1550 (all full -> none).
            var view = BuildBaseView();
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 903UL, Name = "City903", Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 9f, MaxSlots = 9f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 19f, MaxSlots = 19f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 14f, MaxSlots = 14f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 18f, MaxSlots = 19f }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1550UL, Name = "City1550", Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 10f, MaxSlots = 10f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 29f, MaxSlots = 29f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 17f, MaxSlots = 17f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 17f, MaxSlots = 17f }
                }
            });

            var p = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", p, view);
            DynamicActionSchemaPersonalizer.Enrich("city_workers", p, view);

            Assert(ReadEnum(p, "job").SequenceEqual(new[] { "food", "industry", "money" }),
                $"Expected job=[food, industry, money], got [{string.Join(",", ReadEnum(p, "job"))}].");
            Assert(ReadEnum(p, "toJob").SequenceEqual(new[] { "science" }),
                $"Expected toJob=[science], got [{string.Join(",", ReadEnum(p, "toJob"))}].");
            string jobDesc = p["properties"]!["job"]!["description"]!.GetValue<string>();
            string toJobDesc = p["properties"]!["toJob"]!["description"]!.GetValue<string>();
            Assert(jobDesc.Contains("Global enum describes parameter type across cities; per-city valid moves:", StringComparison.Ordinal) &&
                   jobDesc.Contains("903(Food 9/9, Industry 19/19, Money 14/14, Science 18/19: food>science; industry>science; money>science)", StringComparison.Ordinal) &&
                   jobDesc.Contains("1550(Food 10/10, Industry 29/29, Money 17/17, Science 17/17: none)", StringComparison.Ordinal) &&
                   jobDesc.Split(" Live note:").Length == 2 &&
                   toJobDesc.Split(" Live note:").Length == 2 &&
                   toJobDesc.EndsWith("See job for transfers and limits by city.", StringComparison.Ordinal) &&
                   !toJobDesc.Contains("903(") && !toJobDesc.Contains("1550("),
                   "Worker details must be complete under job and referenced from toJob.");

            // Cross-city non-overlapping slots (City A has only full Food workers; City B has only empty Food capacity) -> 0 valid same-city pairs, no empty enum.
            var splitView = BuildBaseView();
            splitView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1UL, Name = "SplitA", Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 2f, MaxSlots = 2f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 0f, MaxSlots = 0f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 0f, MaxSlots = 0f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 0f, MaxSlots = 0f }
                }
            });
            splitView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2UL, Name = "SplitB", Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 0f, MaxSlots = 2f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 0f, MaxSlots = 0f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 0f, MaxSlots = 0f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 0f, MaxSlots = 0f }
                }
            });
            var splitParams = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", splitParams, splitView);
            Assert(ReadEnum(splitParams, "job").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   ReadEnum(splitParams, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   splitParams["properties"]!["job"]!["description"]!.GetValue<string>().Contains("0 valid same-city transfer pairs", StringComparison.Ordinal),
                "Cross-city non-overlapping slots must fail open without empty enum and note 0 valid same-city pairs.");
        });

        run("SR15-2 (B06): EnrichChangeUnitSpawnPosition embeds exact per-city [cityGuid: spawnTypes] mapping idempotently", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 818UL, Name = "Port", Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = true },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Air, CanSelectNow = false, IsSelected = true }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = false },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = false },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Air, CanSelectNow = true, IsSelected = false }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 903UL, Name = "Inland", Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = false }
                }
            });

            var p = CloneParameters("change_unit_spawn_position");
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", p, view);
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", p, view);
            Assert(ReadEnum(p, "spawnType").SequenceEqual(new[] { UnitSpawnTypeNames.Land, UnitSpawnTypeNames.Maritime }),
                "Per-city intersection must exclude blocked Air.");
            string spDesc = p["properties"]!["spawnType"]!["description"]!.GetValue<string>();
            string cDesc = p["properties"]!["cityId"]!["description"]!.GetValue<string>();
            Assert(spDesc.Contains("Ready spawn types with unselected alternatives: Land, Maritime.", StringComparison.Ordinal) &&
                   spDesc.EndsWith("See cityId for types and listed coordinates.", StringComparison.Ordinal) &&
                   !spDesc.Contains("[818:") && !spDesc.Contains("[903:") &&
                   spDesc.Split(" Live note:").Length == 2 &&
                   cDesc.Contains("[818: Land, Maritime]; [903: Land]", StringComparison.Ordinal) &&
                   cDesc.Split(" Live note:").Length == 2,
                $"Unexpected spawn descriptions: spawnType={spDesc}; cityId={cDesc}");
        });

        run("SR15-3 (R09): PromptContextBudgetConfig scales dynamically to 700k tokens / 2.8M chars while preserving legacy 570k/1.25M defaults", () =>
        {
            var cfg = new PromptContextBudgetConfig();
            Assert(cfg.EffectiveInputTokenBudget == 570_000 && cfg.EffectiveInputCharBudget <= 1_250_000,
                "Legacy R46/MR02/MR28 default EffectiveInputTokenBudget/CharBudget pins must remain intact.");

            var qwen = new LlmEndpointProfile { Model = "qwen4-max", MaxOutputTokens = 262_144 };
            var (qTok, qChars) = cfg.ResolveForProfile(qwen);
            Assert(qTok == 700_000 && qChars == 2_800_000,
                $"Expected qwen4-max 1M/0.70 dynamic budget (700000t, 2800000c), got ({qTok}t, {qChars}c).");

            var flash = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1214", MaxOutputTokens = 393_216 };
            var (fTok, fChars) = cfg.ResolveForProfile(flash);
            Assert(fTok == 570_784 && fChars == 2_283_136 &&
                   fTok + flash.MaxOutputTokens + cfg.SystemAndToolSchemaReserveTokens == cfg.ContextWindowTokens,
                $"Expected 1214 dynamic reserve-bounded budget (570784t, 2283136c), got ({fTok}t, {fChars}c).");

            var twoM = new PromptContextBudgetConfig { ContextWindowTokens = 2_000_000, TargetContextUtilizationRatio = 0.70 };
            Assert(twoM.ResolveDynamicInputTokenBudget(262_144) == 1_400_000 &&
                   twoM.ResolveDynamicInputCharBudget(262_144) == 5_600_000,
                "2M/0.70 dynamic budget must scale proportionally past legacy caps.");

            var disabled = new PromptContextBudgetConfig { EnableHighCapacityPromptBudget = false };
            Assert(disabled.ResolveDynamicInputTokenBudget(262_144) == 20_000 &&
                   disabled.ResolveDynamicInputCharBudget(262_144) == 80_000,
                "Disabled high-capacity mode must return legacy 20K/80K.");

            var tiny = new PromptContextBudgetConfig { ContextWindowTokens = 100_000 };
            Assert(tiny.ResolveDynamicInputTokenBudget(262_144) == 0 && tiny.ResolveDynamicInputCharBudget(262_144) == 0,
                "Window smaller than reserve must clamp to 0.");
        });

        run("SR15-4: SR-15 modified and created files obey line caps, pure LF, zero BOM, and strict purity", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.City.cs", 970),
                ("src/HumankindArena.Orchestrator/OrchestratorConfig.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR15PromptSchemaTests.cs", 1000)
            })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
                if (rel.EndsWith(".City.cs", StringComparison.Ordinal))
                    Assert(!text.Contains(".Take(", StringComparison.Ordinal), $"{rel} must not clip items with .Take().");
            }
        });
    }

    private static JsonObject CloneParameters(string toolName)
    {
        var def = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!.AsObject();
        return JsonSerializer.SerializeToNode(def["function"]!["parameters"])!.AsObject();
    }

    private static string[] ReadEnum(JsonObject parameters, string propName) =>
        parameters["properties"]![propName]!["enum"]!.AsArray()
            .Select(n => n!.GetValue<string>())
            .ToArray();

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0, Turn = 296, SandboxFrame = 18,
            WorldWidth = 20, WorldHeight = 10, IsAlive = true,
            LoadId = "sr15-load", BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Settlements = new List<SettlementCompleteState>()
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
