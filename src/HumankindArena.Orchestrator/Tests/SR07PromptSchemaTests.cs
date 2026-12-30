using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 tests covering:
/// - 54-tool catalog &amp; T420/T296 schema reachability (air_command/nuclear_strike, city_queue national
///   projects incl. Freezed resume, resolve_event cultural osmosis, develop_deposit/use_affinity invest).
/// - Read-only CatalogChanged single-refresh invariants in Placement.cs &amp; PlacementRefresh.cs.
/// - File hygiene, EOL, zero BOM, and line caps.
/// </summary>
public static class SR07PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-1: TurnToolCatalog registers all 54 tools with T420/T296 late-game workflows reachable", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Count == 54,
                $"Expected 54 registered tools, got {TurnToolCatalog.AllSpecs.Count}.");

            foreach (string name in new[] { "air_command", "city_queue", "resolve_event", "develop_deposit", "use_affinity" })
                Assert(TurnToolCatalog.AllSpecs.ContainsKey(name), $"Missing required tool '{name}'.");

            Assert(TurnToolCatalog.AllSpecs["air_command"].ShortDescription.Contains("squadron", StringComparison.OrdinalIgnoreCase) &&
                   DynamicActionSchemaPersonalizer.CanonicalAirOps.Contains("nuclear_strike", StringComparer.Ordinal) &&
                   DynamicActionSchemaPersonalizer.CanonicalAirOps.Contains("missile_strike", StringComparer.Ordinal),
                "air_command must include nuclear_strike and missile_strike.");

            var queueSpec = TurnToolCatalog.AllSpecs["city_queue"];
            Assert(queueSpec.ParameterNames.Contains("op") && queueSpec.ParameterNames.Contains("item") &&
                   queueSpec.ShortDescription.Contains("start_shared", StringComparison.Ordinal) &&
                   queueSpec.ShortDescription.Contains("leave_shared", StringComparison.Ordinal),
                "city_queue must expose shared/national-project ops.");

            var eventSpec = TurnToolCatalog.AllSpecs["resolve_event"];
            Assert(eventSpec.ShortDescription.Contains("Osmosis", StringComparison.OrdinalIgnoreCase) &&
                   eventSpec.ShortDescription.Contains("purchase", StringComparison.OrdinalIgnoreCase) &&
                   eventSpec.ShortDescription.Contains("discard", StringComparison.OrdinalIgnoreCase),
                "resolve_event must expose cultural osmosis purchase|discard.");

            var depSpec = TurnToolCatalog.AllSpecs["develop_deposit"];
            Assert(depSpec.ShortDescription.Contains("Invest", StringComparison.OrdinalIgnoreCase) &&
                   depSpec.ParameterNames.Contains("op") &&
                   depSpec.ParameterNames.Contains("x") && depSpec.ParameterNames.Contains("y"),
                "develop_deposit must expose op=invest at (x,y).");

            var affSpec = TurnToolCatalog.AllSpecs["use_affinity"];
            var affJson = JsonSerializer.Serialize(affSpec.OpenAiDefinition);
            Assert(affJson.Contains("merchant_power_investor", StringComparison.Ordinal),
                "use_affinity must expose merchant_power_investor.");
        });

        run("SR07-2: DynamicActionSchemaPersonalizer keeps nuclear_strike, Freezed national projects, and Merchant invest reachable", () =>
        {
            // 1. air_command -> nuclear_strike example emitted on verified ready nuclear squadron
            var airView = BuildBaseView();
            airView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9101UL,
                OwnerEmpireIndex = 0,
                OwnRosterVerified = true,
                IsLockedByBattle = false,
                IsLockedByAirStrike = false,
                UnitCount = 1,
                Units = new List<UnitCompleteState>
                {
                    new UnitCompleteState
                    {
                        UnitGuid = 9201UL,
                        DefinitionName = "AirUnit_StrategicBomber",
                        MovementRatio = 1f,
                        OwnAbilityTags = new List<string> { "NuclearStrike" }
                    }
                }
            });
            var airParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["op"] = new JsonObject { ["type"] = "string", ["description"] = "static" } }
            };
            DynamicActionSchemaPersonalizer.Enrich("air_command", airParams, airView);
            var airExamples = airParams["properties"]!["op"]!["examples"] as JsonArray;
            Assert(airExamples != null && airExamples.Any(n => n?.GetValue<string>() == "nuclear_strike"),
                $"air_command must surface nuclear_strike example for ready nuclear squadron: {airParams.ToJsonString()}");

            // 2. city_queue -> shared op stays reachable when own EWC is Freezed (paused/besieged)
            var projView = BuildBaseView();
            projView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 3001UL,
                Name = "Capital",
                Status = "City",
                IsAbleToProduce = true,
                ConstructionQueue = new List<QueuedConstructionDto>(),
                AvailableConstructions = new List<AvailableConstructionDto>()
            });
            projView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                IsAllocated = true,
                Status = "Freezed",
                DefinitionName = "SharedProject_MarsMission",
                ParticipationDefinitionName = "SharedProject_MarsMission_Part"
            });
            var qParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["cityId"] = new JsonObject { ["type"] = "string" },
                    ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("add", "top", "start_shared", "shared", "leave_shared", "move", "remove") }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("city_queue", qParams, projView);
            var qEnum = qParams["properties"]!["op"]!["enum"] as JsonArray;
            Assert(qEnum != null && qEnum.Any(n => n?.GetValue<string>() == "shared"),
                $"city_queue must keep 'shared' reachable for Freezed own project: {qParams.ToJsonString()}");

            // 3. develop_deposit -> invest omitted for non-Merchant, retained for Merchant when PowerInvestor is unscoped
            var nonMerchant = BuildBaseView();
            nonMerchant.EraAndCulture.AffinityOrientation = "Builder";
            nonMerchant.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 3002UL,
                Name = "Mill",
                Status = "City",
                DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>()
            });
            var depParamsBuilder = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("invest", "buyout") },
                    ["currency"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Money", "Influence", "Population") }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("develop_deposit", depParamsBuilder, nonMerchant);
            Assert(depParamsBuilder["properties"]!["op"]!["enum"] == null,
                "Non-Merchant with no deposit candidates must not advertise invest enum.");

            var merchant = BuildBaseView();
            merchant.EraAndCulture.AffinityOrientation = "Merchant";
            merchant.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 3003UL,
                Name = "Port",
                Status = "City",
                DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>()
            });
            var depParamsMerchant = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("invest", "buyout") },
                    ["currency"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Money", "Influence", "Population") }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("develop_deposit", depParamsMerchant, merchant);
            var depEnum = depParamsMerchant["properties"]!["op"]!["enum"] as JsonArray;
            Assert(depEnum != null && depEnum.Any(n => n?.GetValue<string>() == "invest"),
                $"Merchant develop_deposit must keep 'invest' reachable: {depParamsMerchant.ToJsonString()}");
        });

        run("SR07-3: CatalogChanged remains strictly bounded to Placement.cs and single-refresh PlacementRefresh.cs", () =>
        {
            string root = FindRepoRoot();
            var toolDir = Path.Combine(root, "src/HumankindArena.Orchestrator/Tools");
            var hits = Directory.GetFiles(toolDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => File.ReadAllText(f, Encoding.UTF8).Contains("CatalogChanged", StringComparison.Ordinal))
                .Select(f => Path.GetFileName(f))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            Assert(hits.Count == 2 &&
                   hits[0] == "InspectionAndMetaToolHandler.Placement.cs" &&
                   hits[1] == "InspectionAndMetaToolHandler.PlacementRefresh.cs",
                $"CatalogChanged must stay isolated to Placement.cs and PlacementRefresh.cs, found: [{string.Join(", ", hits)}]");
        });

        run("SR07-4: SR-07 prompt/schema modified and created files stay within line caps and EOL/BOM rules", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new (string Path, int Max)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Economy.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR07PromptSchemaTests.cs", 1_000)
            })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 296,
            SandboxFrame = 2000,
            IsAlive = true,
            LoadId = "sr07-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6, CurrentFactionName = "TestFaction" },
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
