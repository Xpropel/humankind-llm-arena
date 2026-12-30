using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 City/Economy verification suite:
/// - SR08-CE-1 (#197): SettlementAndEconomyOrders.EnqueueDiag adds exact-predicate diagnostics on
///   enqueue_construction Invalid outcomes (snapshot checks under CityRead.Locked, sync IsValid/CanAffordPopulationCost
///   strictly after release with zero CityRead.Locked nesting).
/// - SR08-CE-2 (#197): CityBuildMenuFormatters tags Terraformation constructibles as [Terraformation — non-district]
///   across full, compact, and summary catalog renderers.
/// - SR08-CE-3 (SR06-FB#1): MapDynamicInputs explains why overlapping placement components are NOT summed
///   into a synthetic net delta when OverallFims/EngineNetDelta is unavailable.
/// - SR08-CE-4 (SR06-FB#2): OccupationReading.City surfaces explicit captured-city lock text plus any
///   native capture/occupation/resistance ActiveStatus countdown timer (and permanent on int.MaxValue).
/// - SR08-CE-5: Line caps, exact EOL, zero BOM, balanced delimiters, and strict-gate purity.
/// - SR08-CE-6 (#235): Terraformation fails closed in map_city with exact RequestTerraformationPlacementEvaluation
///   view_panel command (cityId:terraformation:Def) while keeping MapCatalog45Tests NoDistrictMetadata prefix.
/// </summary>
public static class SR08CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-CE-1 (#197): SettlementAndEconomyOrders.EnqueueDiag diagnoses bare Invalid enqueue_construction safely without mutex nesting", () =>
        {
            string root = FindRepoRoot();
            string primary = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));
            string diag = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.EnqueueDiag.cs"));
            Assert(primary.Contains("return EnrichEnqueueInvalidDiagnostics(empireIndex,constructible,tile,settlementGuid,", StringComparison.Ordinal),
                "SettlementAndEconomyOrders.cs must route enqueue_construction through EnrichEnqueueInvalidDiagnostics.");
            Assert(diag.Contains("PositionableMismatch(", StringComparison.Ordinal) &&
                   diag.Contains("MaskHiddenSpawnArmyFailureFlags(entry.FullFailureFlags", StringComparison.Ordinal) &&
                   diag.Contains("InsufficientMoneyInstant(", StringComparison.Ordinal) &&
                   diag.Contains("InsufficientInfluenceInstant(", StringComparison.Ordinal) &&
                   diag.Contains("ConstructibleIsValid=false(tile=", StringComparison.Ordinal) &&
                   diag.Contains("CanAffordPopulationCost=false", StringComparison.Ordinal) &&
                   diag.Contains("EnqueueSyncDispatchUnavailable", StringComparison.Ordinal) &&
                   diag.Contains("result.EngineFailureFlags = engineFlags", StringComparison.Ordinal),
                "SettlementAndEconomyOrders.EnqueueDiag.cs must evaluate SR09 ValidateOrderEnqueueConstructible checks.");
            int lockedIdx = diag.IndexOf("CityRead.Locked(", StringComparison.Ordinal);
            int syncIdx = diag.IndexOf("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal);
            Assert(lockedIdx > 0 && syncIdx > lockedIdx, "Sync checks must run AFTER CityRead.Locked exits.");
            string syncTail = diag.Substring(syncIdx);
            string syncBlock = syncTail.Substring(0, syncTail.IndexOf("catch (Exception ex)", StringComparison.Ordinal));
            Assert(!syncBlock.Contains("CityRead.Locked(", StringComparison.Ordinal), "Must never nest CityRead.Locked inside sync dispatch.");
        });

        run("SR08-CE-2 (#197): CityBuildMenuFormatters labels Terraformation entries across full, compact, and summary menus", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr08-ce", LoadId = "sr08-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 2, Turn = 253, SandboxFrame = 268, WorldWidth = 40, WorldHeight = 20, WorldWrap = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 5, Name = "Home", OwnerEmpireIndex = 2, Claimed = true }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 45, Column = 5, Row = 1, TerritoryIndex = 5, IsWater = false, TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible" }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 939UL, Name = "Byblos", Status = "City", MainTerritoryIndex = 5,
                        AttachedTerritoryIndices = new List<int> { 5 }, IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "Extension_Base_Reforestation", LocalizedName = "Forest",
                                Category = "Terraformation", IsAvailable = true, IsPositionable = true,
                                ProductionCostExact = 100m,
                                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                                {
                                    new() { TileIndex = 45, Column = 5, Row = 1, TerritoryIndex = 5 }
                                }
                            }
                        }
                    }
                }
            };
            string full = EnginePanelInspector.FormatCitySelectableBuildMenu(view.Settlements[0], view, compactMode: false);
            string compact = EnginePanelInspector.FormatCitySelectableBuildMenu(view.Settlements[0], view, compactMode: true);
            string summary = EnginePanelInspector.FormatCityCompactBuildSummary(view.Settlements[0], view);
            const string tag = "[Terraformation — non-district]";
            Assert(full.Contains(tag, StringComparison.Ordinal) &&
                   compact.Contains(tag, StringComparison.Ordinal) &&
                   summary.Contains(tag, StringComparison.Ordinal),
                $"All 3 catalog views must label Terraformation:\nFULL:\n{full}\nCOMPACT:\n{compact}\nSUMMARY:\n{summary}");
        });

        run("SR08-CE-3 (SR06-FB#1 / SR15 B09): MapDynamicInputs refuses summing or hunting elsewhere without native EngineNetDelta", () =>
        {
            var opt = new DistrictPlacementOptionDto
            {
                Column = 24, Row = 23, TileIndex = 23 * 40 + 24,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Industry = -1f, Influence = 2f, Stability = 10f },
                SynergyOnDistrictGain = new FimsDto { Stability = 30f },
                OverbuiltDistrictDefinitionName = "Extension_Base_Industry",
                OverbuiltDistrictLostFims = new FimsDto { Industry = 7f, Stability = -8f }
            };
            string tooltip = LiveMapDatabase.FormatPlacementBreakdown(opt, 24, 23);
            Assert(tooltip.Contains("Net placement delta unavailable", StringComparison.Ordinal) &&
                   tooltip.Contains("no summed net delta is available in any other tool", StringComparison.Ordinal) &&
                   tooltip.Contains("do NOT re-query hunting for one", StringComparison.Ordinal) &&
                   tooltip.Contains("do NOT sum overlapping components", StringComparison.Ordinal) &&
                   !tooltip.Contains("check OverallFims/EngineNetDelta", StringComparison.Ordinal) &&
                   !tooltip.Contains("EngineNetDelta=[", StringComparison.Ordinal),
                $"Tooltip must explain non-additive overlap without sending model hunting elsewhere:\n{tooltip}");
        });

        run("SR08-CE-4 (SR06-FB#2): OccupationReading.City explains captured-city production lock and formats native status timers", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 2, Turn = 357, BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4,
                    KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 2, IsSelf = true }, new() { EmpireIndex = 0 } }
                }
            };
            var noTimer = new SettlementCompleteState
            {
                SettlementGuid = 4409UL, Name = "Nassau", Status = "City", CityFlags = "Captured",
                OriginalEmpireIndex = 0, IsAbleToProduce = false
            };
            string noTimerText = OccupationReading.City(view, noTimer);
            Assert(noTimerText.Contains("captured-city lock", StringComparison.Ordinal) &&
                   noTimerText.Contains("no explicit countdown timer reported", StringComparison.Ordinal) &&
                   noTimerText.Contains("original owner E0", StringComparison.Ordinal),
                $"Captured city without timer status must explain lock honestly:\n{noTimerText}");

            var withTimers = new SettlementCompleteState
            {
                SettlementGuid = 7261UL, Name = "Esfahan", Status = "City", CityFlags = "Captured",
                OriginalEmpireIndex = 0, IsAbleToProduce = false,
                ActiveStatuses = new List<ActiveStatusDto>
                {
                    new() { DefinitionName = "Status_Settlement_CapturedResistance", LocalizedName = "Occupation Resistance", RemainingTurns = 3 },
                    new() { DefinitionName = "Status_Settlement_OccupiedLock", LocalizedName = "Occupied Lock", RemainingTurns = int.MaxValue }
                }
            };
            string timerText = OccupationReading.City(view, withTimers);
            Assert(timerText.Contains("Occupation Resistance (3t remaining)", StringComparison.Ordinal) &&
                   timerText.Contains("Occupied Lock (permanent)", StringComparison.Ordinal),
                $"Captured city with status timers must format finite and permanent durations:\n{timerText}");
        });

        run("SR08-CE-5: Line caps, exact EOL, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.EnqueueDiag.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 860, true),
                ("src/HumankindArena.CliHost/Map/MapDynamicInputs.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900, true),
                ("src/HumankindArena.Orchestrator/Tests/SR08CityEconTests.cs", 1000, true)
            };
            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                Assert(!Regex.IsMatch(code, @"(?<![><=!])=\s*-1\b"), rel + " contains '= -1' assignment.");
                if (!rel.EndsWith("SR08CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });

        run("SR08-CE-6 (#235): map_city Terraformation fails closed with exact :terraformation: view_panel command and Bridge stays explored-only", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr08-terra", LoadId = "sr08-terra-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 2, Turn = 253, SandboxFrame = 268, WorldWidth = 40, WorldHeight = 20, WorldWrap = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 5, Name = "Home", OwnerEmpireIndex = 2, Claimed = true }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 939UL, Name = "Byblos", Status = "City", MainTerritoryIndex = 5,
                        AttachedTerritoryIndices = new List<int> { 5 }, IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "Extension_Base_Reforestation", LocalizedName = "Forest",
                                Category = "Terraformation", IsAvailable = true, IsPositionable = true,
                                IsEmpireWideConstruction = false, IsSharedParticipation = false,
                                IsArtificialWonder = false, AllowsBoroughExtension = null
                            }
                        }
                    }
                }
            };
            string output = LiveMapDatabase.ExecuteMapCity(view, "939", "Extension_Base_Reforestation");
            Assert(output.StartsWith("ERROR [PlacementUnverified] NoDistrictMetadata.", StringComparison.Ordinal) &&
                   output.Contains("view_panel(tab=\"cities\", targetId=\"939:terraformation:Extension_Base_Reforestation\")", StringComparison.Ordinal) &&
                   output.Contains("RequestTerraformationPlacementEvaluation", StringComparison.Ordinal),
                $"Expected fail-closed NoDistrictMetadata pointing to exact :terraformation: command:\n{output}");

            string root = FindRepoRoot();
            string bridgeSociety = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs"));
            Assert(bridgeSociety.Contains("new RequestTerraformationPlacementEvaluation", StringComparison.Ordinal) &&
                   bridgeSociety.Contains("!gameSnap.IsPositionExploredFor(tileIndex, viewer)", StringComparison.Ordinal),
                "Bridge InspectTerraformation must keep RequestTerraformationPlacementEvaluation explored-only.");
            byte[] mcRaw = File.ReadAllBytes(Path.Combine(root, "src/HumankindArena.CliHost/Map/MapCityLens.cs"));
            string mcText = Encoding.UTF8.GetString(mcRaw);
            Assert(!(mcRaw.Length >= 3 && mcRaw[0] == 0xEF && mcRaw[1] == 0xBB && mcRaw[2] == 0xBF) &&
                   !mcText.Contains('\r') && CountLines(mcText) <= 860 &&
                   CountBraces(StripCommentsAndStrings(mcText)) == 0,
                "MapCityLens.cs must stay <=860L, pure LF, no BOM, balanced braces.");
        });
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
            throw new InvalidOperationException("SR08-CityEcon assertion failed: " + message);
    }
}
