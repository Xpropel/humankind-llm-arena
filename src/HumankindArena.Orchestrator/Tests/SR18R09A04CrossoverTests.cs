using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 R09 / A04 / Crossover blueprint regression tests (non-colliding with SR18PromptSchemaTests).
/// Covers:
/// - PromptCompaction.BuildCompactSpatialIndexForPrompt defaultMaxShown overload
/// - FormatAvailableConstructionLegalityTag RequiredResources overflow count
/// - FormatNextEraUnlockGapLine legacy 3-arg compatibility vs 4-arg overflow count
/// - V065RenderFacts.ShortFlag omitted-flag count
/// - SettlementPromptSection Built Extensions coord count &amp; Pop Policy priority overflow count
/// - RenderCitiesPanelForPolicy ValidPlacementTilesLimit=64 truncation indicator
/// - SandboxCostCache frame-skew guard, SnapshotSyncHook._lastObserverFullViews frame reset,
///   and same-turn same-frame cross-seat isolation
/// - docs/sr18_manifests/xover_manifest_1214_qwen4.json parity with xover_arm{A,B}.json &amp; unique timeouts
/// </summary>
public static class SR18R09A04CrossoverTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-R09-1: BuildCompactSpatialIndexForPrompt honors defaultMaxShown while preserving legacy 12 default", () =>
        {
            var view = MakeMinimalView(empireIndex: 0, turn: 147, frame: 44);
            for (int i = 0; i < 20; i++)
            {
                view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(7000 + i),
                    OwnerEmpireIndex = 1,
                    TileIndex = i,
                    Column = i,
                    Row = 0
                });
            }

            string legacy = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view);
            string highCap = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view, visibleForeignShown: null, defaultMaxShown: 48);

            Assert(legacy.Contains("VisibleForeign=`20` (+8 more in `view_panel(tab=\"military\")`)", StringComparison.Ordinal),
                $"Legacy default must report +8 more:\n{legacy}");
            Assert(highCap.Contains("VisibleForeign=`20`", StringComparison.Ordinal) &&
                   !highCap.Contains("more in `view_panel(tab=\"military\")`", StringComparison.Ordinal),
                $"High-capacity defaultMaxShown=48 must not truncate 20 armies:\n{highCap}");
        });

        run("SR18-R09-2: FormatAvailableConstructionLegalityTag emits exact RequiredResources overflow count when > 4", () =>
        {
            var reqs = new List<ResourceRequirementDto>();
            for (int i = 0; i < 6; i++)
                reqs.Add(new ResourceRequirementDto { ResourceName = $"Res{i}" });

            var c6 = new AvailableConstructionDto { FailureFlags = "None", FullFailureFlags = "None", RequiredResources = reqs };
            string tag6 = EnginePanelInspector.FormatAvailableConstructionLegalityTag(c6);
            Assert(tag6.Contains("Req=[Res0,Res1,Res2,Res3,+2 more]", StringComparison.Ordinal),
                $"6 RequiredResources must emit +2 more, got: {tag6}");

            var c4 = new AvailableConstructionDto { FailureFlags = "None", FullFailureFlags = "None", RequiredResources = reqs.Take(4).ToList() };
            string tag4 = EnginePanelInspector.FormatAvailableConstructionLegalityTag(c4);
            Assert(tag4.Contains("Req=[Res0,Res1,Res2,Res3]", StringComparison.Ordinal) &&
                   !tag4.Contains("more", StringComparison.Ordinal),
                $"4 RequiredResources must not emit overflow count, got: {tag4}");
        });

        run("SR18-R09-3: FormatNextEraUnlockGapLine preserves 3-arg legacy pin and emits (+N more) when showOverflowCount=true", () =>
        {
            var ec = new EraAndCultureState
            {
                CurrentEraIndex = 4,
                EraStarsEarned = 6,
                EraStarsRequired = 7,
                IsNextEraUnlocked = false
            };
            var stars = new List<EraStarDto>
            {
                new() { Orientation = "Builder", UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 94m, NextThresholdExact = 98m },
                new() { Orientation = "Expansionist", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 8m, NextThresholdExact = 9m },
                new() { Orientation = "Cultural", UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 24m, NextThresholdExact = 28m },
                new() { Orientation = "Farmer", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 7m, NextThresholdExact = 10m },
                new() { Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 5m, NextThresholdExact = 10m }
            };

            string legacy = EnginePanelInspector.FormatNextEraUnlockGapLine(ec, false, stars);
            string withCount = EnginePanelInspector.FormatNextEraUnlockGapLine(ec, false, stars, showOverflowCount: true);

            Assert(!legacy.Contains("more)", StringComparison.Ordinal) && legacy.EndsWith(".", StringComparison.Ordinal),
                $"3-arg FormatNextEraUnlockGapLine must keep legacy DeepR14D-2 contract, got: {legacy}");
            Assert(withCount.EndsWith("(+2 more).", StringComparison.Ordinal),
                $"4-arg FormatNextEraUnlockGapLine must emit (+2 more)., got: {withCount}");
        });

        run("SR18-R09-4: V065RenderFacts.ShortFlag appends exact omitted-flag count beyond 3 tokens", () =>
        {
            var v065Type = typeof(EnginePanelInspector).Assembly.GetType("HumankindArena.CliHost.V065RenderFacts", throwOnError: true)!;
            var shortFlag = v065Type.GetMethod("ShortFlag", BindingFlags.Public | BindingFlags.Static);
            Assert(shortFlag != null, "Could not locate V065RenderFacts.ShortFlag.");
            string short5 = (string)shortFlag!.Invoke(null, new object?[] { "FlagA|FlagB|FlagC|FlagD|FlagE", 80 })!;
            string short3 = (string)shortFlag.Invoke(null, new object?[] { "FlagA|FlagB|FlagC", 80 })!;

            Assert(short5 == "FlagA|FlagB|FlagC…(+2)", $"Expected FlagA|FlagB|FlagC…(+2), got: {short5}");
            Assert(short3 == "FlagA|FlagB|FlagC", $"Expected FlagA|FlagB|FlagC, got: {short3}");
        });

        run("SR18-R09-5: SettlementPromptSection reports exact overflow counts for Built Extensions coords and Pop Policy", () =>
        {
            string root = FindRepoRoot();
            var view = MakeMinimalView(empireIndex: 0, turn: 147, frame: 44);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Alpha",
                Status = "City",
                MainTerritoryIndex = 0,
                Population = 10,
                PopulationAssignmentPolicyName = "Policy_Expert",
                WorkplacePriorityOrder = new List<string>
                {
                    "Food", "Industry", "Money", "Science", "Influence", "Faith", "Stability", "Growth", "ExtraA", "ExtraB"
                },
                Districts = Enumerable.Range(0, 6).Select(i => new DistrictCompleteState
                {
                    DistrictGuid = (ulong)(2000 + i),
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension",
                    Column = i,
                    Row = 1,
                    TileIndex = 10 + i
                }).ToList()
            };
            view.Settlements.Add(city);

            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(
                view,
                new ManualRepository(Path.Combine(root, "manuals")),
                PromptBudgetPolicy.HighCapacity1M70);

            Assert(prompt.Contains(",+2 more]", StringComparison.Ordinal),
                $"Built Extensions must emit exact +2 more coord overflow count:\n{prompt}");
            Assert(prompt.Contains("> +2 more]", StringComparison.Ordinal),
                $"Pop Policy must emit exact > +2 more priority overflow count:\n{prompt}");
        });

        run("SR18-R09-6: RenderCitiesPanelForPolicy preserves ValidPlacementTilesLimit=64 truncation indicator", () =>
        {
            var view = MakeMinimalView(empireIndex: 0, turn: 147, frame: 44);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 0,
                OwnerEmpireIndex = 0,
                SettlementGuid = 1001UL,
                SettlementStatus = "City"
            });
            for (int i = 0; i < 64; i++)
            {
                int col = i % 10;
                int row = i / 10;
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = row * 10 + col,
                    Column = col,
                    Row = row,
                    TerritoryIndex = 0,
                    VisibilityState = "LiveVisible"
                });
            }

            var placements = Enumerable.Range(0, 64).Select(i => new DistrictPlacementOptionDto
            {
                TileIndex = (i / 10) * 10 + (i % 10),
                Column = i % 10,
                Row = i / 10,
                TerritoryIndex = 0
            }).ToList();

            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Alpha",
                Status = "City",
                MainTerritoryIndex = 0,
                Population = 8,
                IsAbleToProduce = true,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Industry",
                        LocalizedName = "Makers Quarter",
                        Category = "District",
                        IsAvailable = true,
                        ProductionCostExact = 100m,
                        ValidPlacementTiles = placements,
                        ValidPlacementTilesTotalCount = 80,
                        ValidPlacementTilesTruncated = true,
                        ValidPlacementTilesLimit = 64,
                        ValidPlacementTileOrder = "EngineEvaluation"
                    }
                }
            });

            string panel = EnginePanelInspector.RenderCitiesPanelForPolicy(
                view, "1001", sectionFilter: "catalog", policy: PromptBudgetPolicy.HighCapacity1M70);

            Assert(panel.Contains("engineValidTotal=`80`", StringComparison.Ordinal) &&
                   panel.Contains("truncated=True", StringComparison.Ordinal) &&
                   panel.Contains("cap `64`", StringComparison.Ordinal) &&
                   panel.Contains("map_city", StringComparison.Ordinal),
                $"HighCap city catalog must retain truncation count, cap 64, and map_city hint:\n{panel}");
        });

        run("SR18-A04-1: Cache frame-skew guards, observer reset, and same-turn same-frame cross-seat isolation", () =>
        {
            string root = FindRepoRoot();
            string costCache = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/SandboxCostCache.cs"), Encoding.UTF8);
            string singleSeat = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs"), Encoding.UTF8);

            Assert(!costCache.Contains("Math.Max(snapFrame, liveFrame.Value)", StringComparison.Ordinal) &&
                   costCache.Contains("liveFrame.Value != snapFrame", StringComparison.Ordinal),
                "SandboxCostCache.TryReadScope must reject frame skew instead of using Math.Max(snapFrame, liveFrame).");
            Assert(singleSeat.Contains("if (!sameCachedFrame || _lastObserverFullViews == null)", StringComparison.Ordinal),
                "SnapshotSyncHook.SingleSeat must reset _lastObserverFullViews when SandboxFrame changes.");

            // Cross-seat smoke check on identical (Turn, SandboxFrame): zero bleed across LiveMapDatabase.
            var seat0 = MakeMinimalView(empireIndex: 0, turn: 147, frame: 44);
            var seat1 = MakeMinimalView(empireIndex: 1, turn: 147, frame: 44);
            seat0.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 0, VisibilityState = "LiveVisible", TerrainType = "Plains", VisibleArmyGuid = 5001UL
            });
            seat0.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 0, TileIndex = 0, Column = 0, Row = 0, CombatStrength = 25f
            });
            seat1.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 0, VisibilityState = "ExploredFogged", TerrainType = "Plains", VisibleArmyGuid = 0UL
            });
            string hex0 = LiveMapDatabase.ExecuteMapHex(seat0, 0, 0, null, null);
            string hex1 = LiveMapDatabase.ExecuteMapHex(seat1, 0, 0, null, null);
            Assert(hex0.Contains("5001", StringComparison.Ordinal) && !hex1.Contains("5001", StringComparison.Ordinal),
                $"Same-turn same-frame cross-seat isolation violated:\nhex0={hex0}\nhex1={hex1}");
        });

        run("SR18-XO-1: xover_manifest_1214_qwen4.json matches xover_arm{A,B}.json without secrets/1017 and scenario timeouts are unique", () =>
        {
            string root = FindRepoRoot();
            string manifestPath = Path.Combine(root, "docs/sr18_manifests/xover_manifest_1214_qwen4.json");
            byte[] rawBytes = File.ReadAllBytes(manifestPath);
            Assert(!(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF),
                "xover_manifest_1214_qwen4.json must not contain a UTF-8 BOM.");
            string raw = Encoding.UTF8.GetString(rawBytes);
            string secretPrefix = "sk-" + "st-";
            Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal) &&
                   !raw.Contains("1017", StringComparison.Ordinal),
                "xover_manifest_1214_qwen4.json must be pure LF with zero secrets and zero 1017 references.");

            var manifest = JsonNode.Parse(raw)!.AsObject();
            Assert(manifest["Schema"]!.GetValue<int>() == 1, "Manifest Schema must be 1.");
            var models = manifest["Models"]!.AsArray().Select(n => n!.AsObject()).ToDictionary(
                o => o["Model"]!.GetValue<string>(), StringComparer.Ordinal);
            Assert(models.Count == 2 && models.ContainsKey("deepseek-v4.1-flash-1214") && models.ContainsKey("qwen4-max"),
                "Manifest must declare exactly deepseek-v4.1-flash-1214 and qwen4-max.");

            var armA = ArenaMatchConfig.LoadFromFile(Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armA.json"));
            var armB = ArenaMatchConfig.LoadFromFile(Path.Combine(root, "docs/sr12_scenarios/profiles/xover_armB.json"));
            foreach (var cfg in new[] { armA, armB })
            {
                for (int s = 0; s < 4; s++)
                {
                    var p = cfg.ResolveProfileForEmpire(s);
                    Assert(models.TryGetValue(p.Model, out var spec), $"Undeclared model {p.Model} on seat {s}.");
                    Assert(spec!["ProviderName"]!.GetValue<string>() == p.ProviderName &&
                           spec["BaseUrl"]!.GetValue<string>() == p.BaseUrl &&
                           spec["ReasoningEffort"]!.GetValue<string>() == p.ReasoningEffort &&
                           spec["MaxOutputTokens"]!.GetValue<int>() == p.MaxOutputTokens &&
                           spec["Stream"]!.GetValue<bool>() == p.Stream &&
                           spec["ParallelToolCalls"]!.GetValue<bool>() == p.ParallelToolCalls &&
                           p.RequestFields != null &&
                           JsonNode.DeepEquals(spec["RequestFields"], p.RequestFields),
                        $"Manifest mismatch for {cfg.RunName} seat {s} ({p.Model}).");
                }
            }

            var p1214 = EmpireTurnToolSession.ResolvePromptPolicy(armA.ContextBudget, armA.ResolveProfileForEmpire(0), 36_000);
            var pQwen = EmpireTurnToolSession.ResolvePromptPolicy(armA.ContextBudget, armA.ResolveProfileForEmpire(1), 36_000);
            Assert(p1214.TargetUserPromptChars == 420_578 && p1214.ContinuationHardBudgetChars == 981_348,
                $"Unexpected 1214 dynamic policy: {p1214.TargetUserPromptChars}/{p1214.ContinuationHardBudgetChars}");
            Assert(pQwen.TargetUserPromptChars == 515_789 && pQwen.ContinuationHardBudgetChars == 1_203_509,
                $"Unexpected qwen4-max dynamic policy: {pQwen.TargetUserPromptChars}/{pQwen.ContinuationHardBudgetChars}");

            var scenarioFiles = Directory.GetFiles(Path.Combine(root, "docs/sr12_scenarios"), "*.json")
                .Concat(Directory.GetFiles(Path.Combine(root, "docs/sr21_scenarios"), "*.json"))
                .ToList();
            var timeouts = new HashSet<int>();
            foreach (string sf in scenarioFiles)
            {
                string stxt = File.ReadAllText(sf, Encoding.UTF8);
                Assert(!stxt.Contains(secretPrefix, StringComparison.Ordinal) && !stxt.Contains("1017", StringComparison.Ordinal),
                    $"{Path.GetFileName(sf)} must contain zero secrets and zero 1017 references.");
                var sObj = JsonNode.Parse(stxt)!.AsObject();
                int timeout = sObj["TimeoutSeconds"]!.GetValue<int>();
                Assert(timeouts.Add(timeout), $"Duplicate TimeoutSeconds={timeout} in {Path.GetFileName(sf)}.");
            }
            Assert(timeouts.Count == 21, $"Expected 21 unique sr12/sr21 scenario timeouts, got {timeouts.Count}.");
        });
    }

    private static EmpireCompleteHumanView MakeMinimalView(int empireIndex, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            IsAlive = true,
            EmpireIndex = empireIndex,
            Turn = turn,
            SandboxFrame = frame,
            WorldWidth = 10,
            WorldHeight = 10,
            WorldWrap = true,
            NumberOfMajorEmpires = 4,
            IsReady = true
        },
        Map = new MapVisionState
        {
            TotalWorldTiles = 100,
            ExploredTileCount = 10,
            VisibleTileCount = 10,
            HexTilesIncluded = true
        },
        Military = new MilitaryCompleteState(),
        EraAndCulture = new EraAndCultureState()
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
