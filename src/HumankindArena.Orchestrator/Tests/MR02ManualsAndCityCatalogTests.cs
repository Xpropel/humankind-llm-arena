using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MajorRound-02 tests verifying:
/// 1) Complete 54-tool coverage and protocol drift fixes in manuals/06 plus &lt;= 900-char lines across manuals/*.md.
/// 2) Honest FreeHexes / ReplacesBuiltHexes rendering in mature-city compact catalogs (never guessed when unhydrated or truncated).
/// 3) Crisp offline/uncached disclosure for rules:pollution without fabricated base thresholds.
/// 4) Fail-closed routing of malformed property_breakdown:bad selectors on economy, resources, and empire tabs.
/// </summary>
public static class MR02ManualsAndCityCatalogTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "manuals", "06_action_tools_and_protocol_reference.md")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.Orchestrator", "Tools", "Catalog")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate repository root for MR02 tests.");
    }

    private static EmpireCompleteHumanView BuildMatureCityCatalogView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "game-mr02",
            LoadId = "load-mr02",
            Turn = 120,
            SandboxFrame = 420,
            EmpireIndex = 0,
            EmpireGuid = 9001UL,
            WorldWidth = 40,
            WorldHeight = 24,
            IsAlive = true,
            EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "Pollution", IsEnabled = true, IsHidden = false }
                }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 500f,
            InfluenceStock = 300f,
            PollutionEnabled = true
        },
        Map = new MapVisionState
        {
            TotalWorldTiles = 960,
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 10, OwnerEmpireIndex = 0, SettlementGuid = 818UL, TotalTileCount = 12, ExploredRatio = 1f }
            },
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 200, Column = 10, Row = 5, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Grassland" },
                new() { TileIndex = 201, Column = 11, Row = 5, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Grassland" },
                new() { TileIndex = 202, Column = 12, Row = 5, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "Plain" }
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 818UL,
                Name = "Testopolis",
                Status = "City",
                IsCapital = true,
                IsAbleToProduce = true,
                MainTerritoryIndex = 10,
                AttachedTerritoryIndices = new List<int> { 10 },
                TileIndex = 200,
                Column = 10,
                Row = 5,
                Population = 8f,
                PopulationLimit = 10f,
                StabilityCurrent = 70f,
                StabilityTarget = 70f,
                Yields = new FimsDto { Food = 20f, Industry = 40f, Money = 15f, Science = 10f },
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 11UL, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", TileIndex = 201, Column = 11, Row = 5 },
                    new() { DistrictGuid = 12UL, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", DistrictType = "Extension", TileIndex = 202, Column = 12, Row = 5 }
                }
            }
        }
    };

    public static void Run(Action<string, Action> run)
    {
        run("MR02-1: manuals/06 documents all 54 registered tools and protocol additions with every manual line <= 900 chars", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length >= 7, $"Expected at least 7 manuals, found {files.Length}.");

            foreach (string file in files)
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    Assert(lines[i].Length <= 900,
                        $"{Path.GetFileName(file)} line {i + 1} exceeds 900 chars ({lines[i].Length}).");
                }
            }

            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"));
            var allToolNames = TurnToolCatalog.AllSpecs.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            Assert(allToolNames.Count == 54, $"Expected 54 registered tools in TurnToolCatalog, got {allToolNames.Count}.");

            var missing = allToolNames
                .Where(name => !Regex.IsMatch(m06, $@"\b{Regex.Escape(name)}\b"))
                .ToList();
            Assert(missing.Count == 0,
                $"manuals/06 is missing registered tools: {string.Join(", ", missing)}");

            string[] requiredTerms =
            {
                "property_breakdown:<entityGuid>:<propertyName>[:<subPropertyName>]",
                "ack_battle_aftermath",
                "ack_bombardment",
                "ack_air_strike_start",
                "ack_air_strike_result",
                "ack_artillery_strike_start",
                "ack_artillery_strike_result",
                "dismiss_battle_pin",
                "military",
                "previews",
                "stealth_detection:<terrIdx>",
                "HighCapacity",
                "EffectiveInputTokenBudget",
                "MaxOutputTokens",
                "FreeHexes",
                "ReplacesBuiltHexes",
                "split=unknown (use map_city preview)"
            };
            foreach (string term in requiredTerms)
            {
                Assert(m06.Contains(term, StringComparison.Ordinal),
                    $"manuals/06 must document '{term}'.");
            }
        });

        run("MR02-2: mature-city compact catalog renders exact FreeHexes/ReplacesBuiltHexes only on live non-truncated evaluations", () =>
        {
            var view = BuildMatureCityCatalogView();
            var city = view.Settlements[0];
            var optFree = new DistrictPlacementOptionDto { TileIndex = 200, Column = 10, Row = 5, TerritoryIndex = 10 };
            var optRepA = new DistrictPlacementOptionDto { TileIndex = 201, Column = 11, Row = 5, TerritoryIndex = 10, OverbuiltDistrictDefinitionName = "Extension_Base_Food" };
            var optRepB = new DistrictPlacementOptionDto { TileIndex = 202, Column = 12, Row = 5, TerritoryIndex = 10, OverbuiltDistrictDefinitionName = "Extension_Base_Military" };

            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_Industry",
                    LocalizedName = "Makers Quarter",
                    Category = "ExtensionDistrict",
                    IsAvailable = true,
                    IsPositionable = true,
                    AllowsBoroughExtension = true,
                    ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineEvaluation",
                    ValidPlacementTilesTotalCount = 3,
                    ValidPlacementTilesTruncated = false,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto> { optFree, optRepA, optRepB }
                },
                new()
                {
                    DefinitionName = "Extension_Base_Money",
                    LocalizedName = "Market Quarter",
                    Category = "ExtensionDistrict",
                    IsAvailable = true,
                    IsPositionable = true,
                    AllowsBoroughExtension = true,
                    ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineEvaluation",
                    ValidPlacementTilesTotalCount = 2,
                    ValidPlacementTilesTruncated = false,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto> { optRepA, optRepB }
                },
                new()
                {
                    DefinitionName = "Extension_Base_Science",
                    LocalizedName = "Research Quarter",
                    Category = "ExtensionDistrict",
                    IsAvailable = true,
                    IsPositionable = true,
                    AllowsBoroughExtension = true,
                    ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineTerritoryOrder",
                    ValidPlacementTilesTotalCount = 2,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto> { optFree, optRepA }
                },
                new()
                {
                    DefinitionName = "Extension_Base_PublicOrder",
                    LocalizedName = "Commons Quarter",
                    Category = "ExtensionDistrict",
                    IsAvailable = true,
                    IsPositionable = true,
                    AllowsBoroughExtension = true,
                    ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineFimsSorted",
                    ValidPlacementTilesTotalCount = 12,
                    ValidPlacementTilesTruncated = true,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto> { optFree, optRepA }
                }
            };

            string compact = EnginePanelInspector.InspectPanel(view, "cities", "818:districts:compact");
            Assert(compact.Contains("Hexes=3 (FreeHexes=1, ReplacesBuiltHexes=2)", StringComparison.Ordinal),
                $"Live non-truncated mixed row must report exact split. Got:\n{compact}");
            Assert(compact.Contains("free 1, ReplacesBuilt 2", StringComparison.Ordinal),
                $"Live mixed row must preserve legacy free/ReplacesBuilt wording. Got:\n{compact}");
            Assert(compact.Contains("Hexes=2 (FreeHexes=0, ReplacesBuiltHexes=2)", StringComparison.Ordinal) &&
                   compact.Contains("free 0, ReplacesBuilt 2 (overbuild-only)", StringComparison.Ordinal),
                $"Live overbuild-only row must report FreeHexes=0, ReplacesBuiltHexes=2 and preserve overbuild-only tag. Got:\n{compact}");

            string sciLine = compact.Split('\n').FirstOrDefault(l => l.Contains("Extension_Base_Science", StringComparison.Ordinal)) ?? string.Empty;
            Assert(sciLine.Contains("Hexes=2 (split=unknown (use map_city preview))", StringComparison.Ordinal) &&
                   !sciLine.Contains("FreeHexes=", StringComparison.Ordinal) &&
                   !sciLine.Contains("ReplacesBuiltHexes=", StringComparison.Ordinal),
                $"Unhydrated snapshot row must never invent FreeHexes/ReplacesBuiltHexes. Got: {sciLine}");

            string commonsLine = compact.Split('\n').FirstOrDefault(l => l.Contains("Extension_Base_PublicOrder", StringComparison.Ordinal)) ?? string.Empty;
            Assert(commonsLine.Contains("Hexes=2 (split=unknown (use map_city preview))", StringComparison.Ordinal) &&
                   !commonsLine.Contains("FreeHexes=", StringComparison.Ordinal) &&
                   !commonsLine.Contains("ReplacesBuiltHexes=", StringComparison.Ordinal),
                $"Truncated live row must report split=unknown rather than guessing totals. Got: {commonsLine}");
        });

        run("MR02-3: rules:pollution offline/uncached disclosure never leaks fabricated base thresholds", () =>
        {
            var view = BuildMatureCityCatalogView();
            string panel = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(panel.Contains("offline view or uncached rulebook", StringComparison.Ordinal) &&
                   panel.Contains("base unscaled thresholds", StringComparison.Ordinal) &&
                   panel.Contains("EndGamePollutionThreshold=unknown", StringComparison.Ordinal) &&
                   !panel.Contains("base=0", StringComparison.Ordinal),
                $"Offline rules:pollution must disclose uncached rulebook and keep missing thresholds unknown. Got:\n{panel}");
        });

        run("MR02-4: malformed property_breakdown:bad fails closed on economy, resources, and empire tabs", () =>
        {
            var view = BuildMatureCityCatalogView();
            var handler = new InspectionAndMetaToolHandler();
            var spec = TurnToolCatalog.AllSpecs["view_panel"];
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), null!, null!, null!);

            foreach (string tab in new[] { "economy", "resources", "empire" })
            {
                var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["tab"] = tab,
                    ["targetId"] = "property_breakdown:bad"
                };
                var call = new LlmToolCall { Id = $"pb-{tab}", Name = "view_panel", ArgumentsJson = "{}" };
                var outcome = handler.ExecuteAsync(ctx, call, spec, args, view, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && outcome.ErrorCode == "InvalidEmpirePreviewSelector",
                    $"tab={tab} targetId=property_breakdown:bad must fail closed with InvalidEmpirePreviewSelector. Got Succeeded={outcome.Succeeded}, ErrorCode={outcome.ErrorCode}, Feedback={outcome.Feedback}");
            }
        });
    }
}
