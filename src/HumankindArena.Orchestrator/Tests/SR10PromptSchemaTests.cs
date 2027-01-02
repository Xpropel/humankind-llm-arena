using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 tests covering:
/// - Full 54/54 TurnToolCatalog audit, zero .Take() caps across DynamicActionSchemaPersonalizer*.cs,
///   and preserved unconstrained minor_action.treaty contract.
/// - Dynamic live narrowing, fail-open behavior, non-empty enums, idempotency, and AllSpecs immutability
///   for culture_transition, change_unit_spawn_position, and city_workers.
/// - Line caps, pure LF, zero BOM, and strict hygiene.
/// </summary>
public static class SR10PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR10-1: 54/54 TurnToolCatalog audit, zero .Take() schema caps, and minor_action.treaty remains unconstrained", () =>
        {
            Assert(TurnToolCatalog.AllSpecs.Count == 54,
                $"Expected 54 registered tools in TurnToolCatalog.AllSpecs, got {TurnToolCatalog.AllSpecs.Count}.");
            int fixedCount = TurnToolCatalog.AllSpecs.Values.Count(s => s.IsFixedPanelTool);
            int dynamicCount = TurnToolCatalog.AllSpecs.Values.Count(s => !s.IsFixedPanelTool);
            Assert(fixedCount == 12 && dynamicCount == 42,
                $"Expected 12 fixed (Zone A) + 42 dynamic (Zone B) tools, got {fixedCount}+{dynamicCount}.");

            string root = FindRepoRoot();
            foreach (string rel in new[]
            {
                "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Economy.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs"
            })
            {
                string src = File.ReadAllText(Path.Combine(root, rel));
                Assert(!src.Contains(".Take(", StringComparison.Ordinal),
                    $"{rel} must not contain any .Take(...) clipping cap under HighCapacity.");
            }

            var minorParams = CloneParameters("minor_action");
            var view = BuildBaseView();
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 9,
                Status = "Alive",
                PatronizeFailures = "None",
                EnactTreatyFailures = new List<string> { "OpenBorders=None" }
            });
            DynamicActionSchemaPersonalizer.Enrich("minor_action", minorParams, view);
            var treatyProp = minorParams["properties"]!["treaty"]!.AsObject();
            Assert(!treatyProp.ContainsKey("enum"),
                "minor_action.treaty must stay an unconstrained string without enum (GameplayParityTests).");
        });

        run("SR10-2: EnrichCultureTransition narrows op enum from CanConfirm/CanCancel idempotently and fails open without empty enum", () =>
        {
            var confirmOnlyView = BuildPendingCultureView(canConfirm: true, canCancel: false);
            var confirmParams = CloneParameters("culture_transition");
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", confirmParams, confirmOnlyView);
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", confirmParams, confirmOnlyView);
            Assert(ReadEnum(confirmParams, "op").SequenceEqual(new[] { "confirm" }),
                $"Expected [confirm] only, got [{string.Join(",", ReadEnum(confirmParams, "op"))}].");
            string opDesc = confirmParams["properties"]!["op"]!["description"]!.GetValue<string>();
            string targetDesc = confirmParams["properties"]!["target"]!["description"]!.GetValue<string>();
            Assert(opDesc.Split(" Live note:").Length == 2 && targetDesc.Split(" Live note:").Length == 2 &&
                   targetDesc.Contains("Culture_Era4_A", StringComparison.Ordinal),
                $"Expected idempotent Live note annotations (op={opDesc}; target={targetDesc}).");

            var cancelOnlyView = BuildPendingCultureView(canConfirm: false, canCancel: true);
            var cancelParams = CloneParameters("culture_transition");
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", cancelParams, cancelOnlyView);
            Assert(ReadEnum(cancelParams, "op").SequenceEqual(new[] { "cancel" }),
                $"Expected [cancel] only, got [{string.Join(",", ReadEnum(cancelParams, "op"))}].");

            var bothView = BuildPendingCultureView(canConfirm: true, canCancel: true);
            var bothParams = CloneParameters("culture_transition");
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", bothParams, bothView);
            Assert(ReadEnum(bothParams, "op").SequenceEqual(new[] { "confirm", "cancel" }),
                "Expected [confirm, cancel] when both native flags are true.");

            var noneView = BuildPendingCultureView(canConfirm: false, canCancel: false);
            var noneParams = CloneParameters("culture_transition");
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", noneParams, noneView);
            Assert(ReadEnum(noneParams, "op").SequenceEqual(new[] { "confirm", "cancel" }),
                "When neither CanConfirm nor CanCancel is true, EnrichCultureTransition must fail open without emitting an empty enum.");

            var missingView = BuildBaseView();
            var missingParams = CloneParameters("culture_transition");
            DynamicActionSchemaPersonalizer.Enrich("culture_transition", missingParams, missingView);
            Assert(ReadEnum(missingParams, "op").SequenceEqual(new[] { "confirm", "cancel" }),
                "Without a pending culture choice, EnrichCultureTransition must fail open.");

            Assert(ReadEnum(CloneParameters("culture_transition"), "op").SequenceEqual(new[] { "confirm", "cancel" }),
                "TurnToolCatalog.AllSpecs[culture_transition] must never be mutated.");
        });

        run("SR10-3: EnrichChangeUnitSpawnPosition intersects per-city ready slots and unselected candidates in canonical order", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 101UL,
                Name = "Alpha",
                Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, TileIndex = 10 },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Air, CanSelectNow = false, IsSelected = true, TileIndex = 11 }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, TileIndex = 10 },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = false, TileIndex = 12 },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Air, CanSelectNow = true, IsSelected = false, TileIndex = 13 }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 202UL,
                Name = "Beta",
                Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = true, TileIndex = 20 },
                    new() { UnitSpawnType = UnitSpawnTypeNames.Air, CanSelectNow = true, IsSelected = true, TileIndex = 21 }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Maritime, CanSelectNow = true, IsSelected = false, TileIndex = 22 }
                }
            });

            var spawnParams = CloneParameters("change_unit_spawn_position");
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", spawnParams, view);
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", spawnParams, view);
            Assert(ReadEnum(spawnParams, "spawnType").SequenceEqual(new[] { UnitSpawnTypeNames.Land, UnitSpawnTypeNames.Maritime }),
                $"Expected [Land, Maritime] without cross-city Air leak, got [{string.Join(",", ReadEnum(spawnParams, "spawnType"))}].");
            string cityDesc = spawnParams["properties"]!["cityId"]!["description"]!.GetValue<string>();
            Assert(cityDesc.Contains("101", StringComparison.Ordinal) &&
                   cityDesc.Contains("202", StringComparison.Ordinal) &&
                   cityDesc.Split(" Live note:").Length == 2,
                $"cityId description should list ready cities idempotently: {cityDesc}");

            // Fail-open when a city carries an untyped ready candidate.
            view.Settlements[0].AvailableSpawns.Add(new AvailableSpawnDto
            {
                UnitSpawnType = string.Empty, CanSelectNow = true, IsSelected = false, TileIndex = 14
            });
            var untypedParams = CloneParameters("change_unit_spawn_position");
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", untypedParams, view);
            Assert(ReadEnum(untypedParams, "spawnType").SequenceEqual(UnitSpawnTypeNames.All),
                "Untyped ready spawn candidate must fail open to UnitSpawnTypeNames.All.");

            // Fail-open when zero ready alternatives match (no empty enum).
            var emptyView = BuildBaseView();
            emptyView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 303UL,
                Name = "Gamma",
                Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, TileIndex = 30 }
                },
                AvailableSpawns = new List<AvailableSpawnDto>
                {
                    new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, TileIndex = 30 }
                }
            });
            var emptyParams = CloneParameters("change_unit_spawn_position");
            DynamicActionSchemaPersonalizer.Enrich("change_unit_spawn_position", emptyParams, emptyView);
            Assert(ReadEnum(emptyParams, "spawnType").SequenceEqual(UnitSpawnTypeNames.All),
                "Zero matching ready spawn pairs must fail open without emitting an empty enum.");
            Assert(ReadEnum(CloneParameters("change_unit_spawn_position"), "spawnType").SequenceEqual(UnitSpawnTypeNames.All),
                "TurnToolCatalog.AllSpecs[change_unit_spawn_position] must never be mutated.");
        });

        run("SR10-4: EnrichCityWorkers narrows job and toJob in FIMS order across own cities and fails open on partial/unknown slots", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 401UL,
                Name = "Capital",
                Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 3f, MaxSlots = 5f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 0f, MaxSlots = 4f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 2f, MaxSlots = 2f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 1f, MaxSlots = 1f }
                }
            });
            // Camps must be ignored so outposts never trigger false fail-open.
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 402UL,
                Name = "Outpost",
                Status = "Camp",
                Workplaces = new List<WorkplaceSlotDto>()
            });

            var workerParams = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", workerParams, view);
            DynamicActionSchemaPersonalizer.Enrich("city_workers", workerParams, view);
            Assert(ReadEnum(workerParams, "job").SequenceEqual(new[] { "food", "money", "science" }),
                $"Expected job=[food, money, science], got [{string.Join(",", ReadEnum(workerParams, "job"))}].");
            Assert(ReadEnum(workerParams, "toJob").SequenceEqual(new[] { "food", "industry" }),
                $"Expected toJob=[food, industry], got [{string.Join(",", ReadEnum(workerParams, "toJob"))}].");
            string jobDesc = workerParams["properties"]!["job"]!["description"]!.GetValue<string>();
            string toJobDesc = workerParams["properties"]!["toJob"]!["description"]!.GetValue<string>();
            Assert(jobDesc.Split(" Live note:").Length == 2 && toJobDesc.Split(" Live note:").Length == 2,
                "city_workers Live note annotations must be idempotent.");
            Assert(jobDesc.Contains("401(occ=6/12, vac=6, maxMov=3,", StringComparison.Ordinal) &&
                   jobDesc.Contains("science>industry<=1", StringComparison.Ordinal),
                "A full science job must still supply one worker to another job.");

            // One worker in zero slots contradicts the reported capacity, even if a different limit is absent.
            var slots = view.Settlements[0].Workplaces;
            slots[3].MaxSlots = 0f;
            foreach (float? foodLimit in new float?[] { 5f, null })
            {
                slots[0].MaxSlots = foodLimit;
                DynamicActionSchemaPersonalizer.Enrich("city_workers", workerParams, view);
                string unavailable = workerParams["properties"]!["job"]!["description"]!.GetValue<string>();
                Assert(ReadEnum(workerParams, "job").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                       ReadEnum(workerParams, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                       unavailable.Contains("401(occ=?, vac=?, maxMov=?)", StringComparison.Ordinal) &&
                       !unavailable.Contains("science>", StringComparison.Ordinal),
                    "Conflicting capacity must clear the previous restrictions and transfer limits.");
            }
            slots[3].MaxSlots = 1f;

            // Null MaxSlots fails open toJob while preserving safe job narrowing from known AssignedPopulation.
            view.Settlements[0].Workplaces[0].MaxSlots = null;
            var partialMaxParams = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", partialMaxParams, view);
            Assert(ReadEnum(partialMaxParams, "job").SequenceEqual(new[] { "food", "money", "science" }),
                "Known AssignedPopulation should still narrow job when only MaxSlots is null.");
            Assert(ReadEnum(partialMaxParams, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }),
                "Null MaxSlots must fail open toJob.");

            // Null AssignedPopulation fails open both axes.
            view.Settlements[0].Workplaces[1].AssignedPopulation = null;
            var unknownAssignedParams = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", unknownAssignedParams, view);
            Assert(ReadEnum(unknownAssignedParams, "job").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   ReadEnum(unknownAssignedParams, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }),
                "Null AssignedPopulation must fail open both job and toJob.");

            // Duplicate slot row fails open both axes.
            var dupView = BuildBaseView();
            dupView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 403UL,
                Name = "DupCity",
                Status = "City",
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 2f, MaxSlots = 4f },
                    new() { WorkplaceType = "Food", AssignedPopulation = 0f, MaxSlots = 1f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 1f, MaxSlots = 2f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 1f, MaxSlots = 2f }
                }
            });
            var dupParams = CloneParameters("city_workers");
            DynamicActionSchemaPersonalizer.Enrich("city_workers", dupParams, dupView);
            Assert(ReadEnum(dupParams, "job").SequenceEqual(new[] { "food", "industry", "money", "science" }) &&
                   ReadEnum(dupParams, "toJob").SequenceEqual(new[] { "food", "industry", "money", "science" }),
                "Duplicate WorkplaceType row must fail open both axes.");

            Assert(ReadEnum(CloneParameters("city_workers"), "job").SequenceEqual(new[] { "food", "industry", "money", "science" }),
                "TurnToolCatalog.AllSpecs[city_workers] must never be mutated.");
        });

        run("SR10-5: SR-10 modified and created files obey line caps, pure LF, and zero UTF-8 BOM", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Path, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Economy.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR10PromptSchemaTests.cs", 1000)
            };
            foreach (var (rel, maxLines) in checks)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = Encoding.UTF8.GetString(raw);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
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

    private static EmpireCompleteHumanView BuildPendingCultureView(bool canConfirm, bool canCancel)
    {
        var view = BuildBaseView();
        view.EraAndCulture.IsNextEraUnlocked = true;
        view.EraAndCulture.HasChosenNextFaction = true;
        view.EraAndCulture.IsNextFactionConfirmed = false;
        view.EraAndCulture.NextFactionName = "Culture_Era4_A";
        view.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
        {
            NextFactionName = "Culture_Era4_A",
            NextFactionDisplayName = "Culture A",
            IsChosen = true,
            IsConfirmed = false,
            CanConfirm = canConfirm,
            CanCancel = canCancel,
            PendingSinceTurn = null
        };
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 147,
            SandboxFrame = 1500,
            WorldWidth = 20,
            WorldHeight = 10,
            IsAlive = true,
            LoadId = "sr10-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "TestFaction" },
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
