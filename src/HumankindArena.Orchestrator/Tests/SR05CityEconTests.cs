using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 City/Economy verification suite:
/// - SR05-CE-1 (R08): NationalProjects with empty/missing history report unknown history (never "0 completed so far")
///   in both overview (wonders panel / prompt summary) and detail (InspectNationalProjectFamily).
/// - SR05-CE-2 (R08): Unknown prohibition (IsForbidden=null) and unknown unlock (IsUnlocked=null) are never counted
///   as unlocked &amp; available in either overview or detail, and remain explicitly labeled as unknown.
/// - SR05-CE-3 (R08): Completed NationalProject family preserves Status=COMPLETE parity with zero spurious remaining line.
/// - SR05-CE-4: SettlementAndEconomyOrders.cs:49 cleans int origin=-1 to int? origin=null with origin.HasValue guard,
///   plus line caps, exact EOL, zero BOM, balanced braces, and strict-gate purity.
/// - SR05-CE-5 (R10): All 4 Forwarding/Program.cs curiosity probes (visibleUnavailable, corruptMissingSlot,
///   corruptSlot, corruptUnobserved) + legitimate DetectedThroughFog retention + pin.CollectibleIndex&lt;0.
/// - SR05-CE-6 (R08): MapAtlasLens.BuildCompactPromptSpatialIndex renders Visible Foreign Armies=`unknown`
///   when total/count is negative and list is empty (preserving true `0` and non-empty counts), plus hygiene.
/// </summary>
public static class SR05CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR05-CE-1 (R08): Missing NationalProject history reports unknown in both overview and detail (never 0 completed)", () =>
        {
            var view = BuildMixedProjectView();
            string overview = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string detail = EnginePanelInspector.InspectNationalProjectFamily(view, new DefinitionInspectionRequestDto
            {
                DefinitionType = "constructible",
                DefinitionName = "NationalProjectFamily_Test"
            }) ?? string.Empty;

            Assert(!overview.Contains("`0` completed so far", StringComparison.Ordinal) &&
                   !overview.Contains("completed 0", StringComparison.OrdinalIgnoreCase) &&
                   overview.Contains("History unknown (no family history observed)", StringComparison.Ordinal),
                $"Overview must report unknown history instead of 0 completed:\n{overview}");
            Assert(!detail.Contains("`0` completed so far", StringComparison.Ordinal) &&
                   !detail.Contains("completed 0", StringComparison.OrdinalIgnoreCase) &&
                   detail.Contains("No family history was observed (completed count unknown).", StringComparison.Ordinal),
                $"Detail must report unknown history instead of 0 completed:\n{detail}");
        });

        run("SR05-CE-2 (R08): Unknown prohibition/unlock states are excluded from available counts and surfaced consistently", () =>
        {
            var view = BuildMixedProjectView();
            string overview = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string detail = EnginePanelInspector.InspectNationalProjectFamily(view, new DefinitionInspectionRequestDto
            {
                DefinitionType = "constructible",
                DefinitionName = "NationalProjectFamily_Test"
            }) ?? string.Empty;

            const string expectedCounts = "`1/4` stage(s) unlocked & not forbidden, `1` unlocked with prohibition status unknown, `1` with unlock status unknown";
            Assert(overview.Contains(expectedCounts, StringComparison.Ordinal),
                $"Overview must count only (IsUnlocked=true, IsForbidden=false) as available:\n{overview}");
            Assert(detail.Contains("Stage availability: " + expectedCounts + ".", StringComparison.Ordinal),
                $"Detail must use identical stage availability semantics as overview:\n{detail}");

            Assert(overview.Contains("Extension_NationalProject_Test_Level2 unlocked; prohibition status unknown (availability unconfirmed).", StringComparison.Ordinal) &&
                   overview.Contains("Extension_NationalProject_Test_Level3 unlock status unknown (availability unconfirmed).", StringComparison.Ordinal) &&
                   !overview.Contains("Extension_NationalProject_Test_Level2 unlocked & available", StringComparison.Ordinal) &&
                   !overview.Contains("Extension_NationalProject_Test_Level3 locked/not yet in catalogue.", StringComparison.Ordinal),
                $"Overview stage tags must distinguish unknown prohibition/unlock from available or locked:\n{overview}");

            // Compact overview must still show unlocked-with-unknown-prohibition without fabricating availability.
            var miCompactPolicy = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverviewForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miCompactPolicy != null, "Expected internal EnginePanelInspector.NationalProjectsOverviewForPolicy.");
            string compact = (string)(miCompactPolicy!.Invoke(null, new object?[] { view, true, PromptBudgetPolicy.HighCapacity1M70 }) ?? string.Empty);
            Assert(compact.Contains(expectedCounts, StringComparison.Ordinal) &&
                   compact.Contains("Extension_NationalProject_Test_Level2 unlocked; prohibition status unknown (availability unconfirmed).", StringComparison.Ordinal),
                $"Compact overview must keep unknown prohibition visible and uncounted as available:\n{compact}");
        });

        run("SR05-CE-3 (R08): Completed NationalProject family keeps Status=COMPLETE parity with zero remaining-stages line", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr05-ce", LoadId = "sr05-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 1, Turn = 320, SandboxFrame = 900, WorldWidth = 40, WorldHeight = 24, WorldWrap = true
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 45, Column = 5, Row = 1, VisibilityState = "LiveVisible" }
                    }
                },
                WondersAndProjects = new WondersAndProjectsState
                {
                    NationalProjects = new List<NationalProjectDto>
                    {
                        new()
                        {
                            Guid = 9100UL, Family = "NationalProjectFamily_Done", EmpireIndex = 1,
                            Level = 2, IterationCount = 2, IsPlacedOnTerrain = false, ExclusionRadius = 1,
                            LastCompletionTileIndex = 45, IsOwnEmpire = true
                        }
                    },
                    NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
                    {
                        new()
                        {
                            ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Done",
                            DefinitionName = "Extension_NationalProject_Done_Level1", NationalProjectLevel = 1,
                            IsUnlocked = true, IsForbidden = true, LockOnCompletion = true,
                            HasNextProject = true, NextProjectDefinitionName = "Extension_NationalProject_Done_Level2"
                        },
                        new()
                        {
                            ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Done",
                            DefinitionName = "Extension_NationalProject_Done_Level2", NationalProjectLevel = 2,
                            IsUnlocked = true, IsForbidden = true, LockOnCompletion = true, HasNextProject = false
                        }
                    }
                }
            };
            string overview = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string detail = EnginePanelInspector.InspectNationalProjectFamily(view, new DefinitionInspectionRequestDto
            {
                DefinitionType = "constructible",
                DefinitionName = "NationalProjectFamily_Done"
            }) ?? string.Empty;
            const string expected = "Status=COMPLETE (2/2 stages completed; last completion at (5,1); no remaining stages)";
            Assert(overview.Contains(expected, StringComparison.Ordinal) &&
                   detail.Contains(expected, StringComparison.Ordinal) &&
                   !overview.Contains("Remaining stages:", StringComparison.Ordinal) &&
                   !detail.Contains("Stage availability:", StringComparison.Ordinal),
                $"Completed family drifted:\nOVERVIEW:\n{overview}\nDETAIL:\n{detail}");
        });

        run("SR05-CE-4: SettlementAndEconomyOrders cleans origin=-1, plus line caps, exact EOL, zero BOM, braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            string orders = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));
            Assert(orders.Contains("int? origin=null;", StringComparison.Ordinal) &&
                   orders.Contains("origin.HasValue && FindOwnArmy(empireIndex,armyGuid)?.TileIndex==origin.Value", StringComparison.Ordinal),
                "SettlementAndEconomyOrders.cs must use int? origin=null and guard origin.HasValue.");

            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/NationalProjects.cs", 1000, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, false),
                ("src/HumankindArena.Orchestrator/Tests/SR05CityEconTests.cs", 1000, true)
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
                if (!rel.EndsWith("SR05CityEconTests.cs", StringComparison.Ordinal))
                {
                    Assert(!Regex.IsMatch(code, @"(?<![><=!])=\s*-1\b"), rel + " contains '= -1' assignment.");
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
                }
            }
        });

        run("SR05-CE-5 (R10): TryVerifyViewerCuriosity handles visibleUnavailable, corruptMissingSlot, corruptSlot, corruptUnobserved, and fog detection", () =>
        {
            static EmpireCompleteHumanView BuildCuriosityView(int cellSlot, CuriosityDto pin, string vis = "LiveVisible") => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr05-r10", LoadId = "sr05-r10-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 0, Turn = 12, SandboxFrame = 40, WorldWidth = 80, WorldHeight = 40, WorldWrap = true
                },
                EraAndCulture = new EraAndCultureState { CurrentEraIndex = 1 },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new()
                        {
                            TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3,
                            TerrainType = "TerrainType_Prairie", VisibilityState = vis, CollectibleIndex = cellSlot
                        }
                    },
                    VisibleCollectibles = new List<CuriosityDto> { pin }
                }
            };

            // (1) visibleUnavailable: verified pin that is currently unavailable must NOT say "None currently visible or detected."
            var vUnavail = BuildCuriosityView(7, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3, CollectibleIndex = 7,
                IsVisible = true, IsAvailableToCollect = false
            });
            string txtUnavail = LiveMapDatabase.ExecuteMapPins(vUnavail, "curiosities", null);
            Assert(!txtUnavail.Contains("None currently visible or detected.", StringComparison.Ordinal) &&
                   txtUnavail.Contains("None currently collectible right now", StringComparison.Ordinal) &&
                   txtUnavail.Contains("[NotAvailable]", StringComparison.Ordinal),
                $"visibleUnavailable must admit non-collectible visible pin without claiming none visible:\n{txtUnavail}");

            // (2) corruptMissingSlot: cell slot missing (-1) vs pin slot 7 must NOT mislabel as EraGated.
            var vMissingCellSlot = BuildCuriosityView(-1, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3, CollectibleIndex = 7,
                IsVisible = true, IsAvailableToCollect = true
            });
            string txtMissingCellSlot = LiveMapDatabase.ExecuteMapPins(vMissingCellSlot, "curiosities", null);
            Assert(!txtMissingCellSlot.Contains("[EraGated/NotCollectibleNow]", StringComparison.Ordinal) &&
                   LiveMapDatabase.GetActionableVisibleCuriosities(vMissingCellSlot).Count == 0,
                $"corruptMissingSlot (cell=-1, pin=7) must be excluded:\n{txtMissingCellSlot}");

            // (2b) pin CollectibleIndex < 0 must also be rejected cleanly.
            var vNegPinSlot = BuildCuriosityView(7, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3, CollectibleIndex = -1,
                IsVisible = true, IsAvailableToCollect = true
            });
            string txtNegPinSlot = LiveMapDatabase.ExecuteMapPins(vNegPinSlot, "curiosities", null);
            Assert(!txtNegPinSlot.Contains("[EraGated/NotCollectibleNow]", StringComparison.Ordinal) &&
                   LiveMapDatabase.GetActionableVisibleCuriosities(vNegPinSlot).Count == 0,
                $"Negative pin CollectibleIndex must be excluded:\n{txtNegPinSlot}");

            // (3) corruptSlot: pin slot 7 != live cell slot 9 must return 0 actionable and zero non-actionable leak.
            var vSlotMismatch = BuildCuriosityView(9, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3, CollectibleIndex = 7,
                IsVisible = true, IsAvailableToCollect = true
            });
            string txtSlotMismatch = LiveMapDatabase.ExecuteMapPins(vSlotMismatch, "curiosities", null);
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(vSlotMismatch).Count == 0 &&
                   !txtSlotMismatch.Contains("(2,1)", StringComparison.Ordinal),
                $"corruptSlot (pin=7, cell=9) must be excluded from both actionable and non-actionable:\n{txtSlotMismatch}");

            // (4) corruptUnobserved: known tile 82, pin tile 325 (5,4) Terr#6 must NEVER print (5,4).
            var vUnobserved = BuildCuriosityView(-1, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 325, Column = 5, Row = 4, TerritoryIndex = 6, CollectibleIndex = 7,
                IsVisible = true, IsAvailableToCollect = true
            });
            string txtUnobserved = LiveMapDatabase.ExecuteMapPins(vUnobserved, "curiosities", null);
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(vUnobserved).Count == 0 &&
                   !txtUnobserved.Contains("(5,4)", StringComparison.Ordinal),
                $"corruptUnobserved (tile=325 vs known=82) must never print (5,4):\n{txtUnobserved}");

            // (5) Legitimate DetectedThroughFog on an ExploredFogged tile must remain actionable even when cell slot is -1.
            var vFogDetected = BuildCuriosityView(-1, new CuriosityDto
            {
                DefinitionName = "Curiosity_Era1_World_Money01", CollectibleType = "Curiosity_Era1_World_Money01",
                TileIndex = 82, Column = 2, Row = 1, TerritoryIndex = 3, CollectibleIndex = 7,
                IsVisible = true, DetectedThroughFog = true, IsAvailableToCollect = true
            }, vis: "ExploredFogged");
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(vFogDetected).Count == 1,
                "Legitimate DetectedThroughFog pin on ExploredFogged tile must remain actionable.");
        });

        run("SR05-CE-6 (R08): MapAtlasLens renders Visible Foreign Armies=unknown when counts are negative and empty, plus R10 file hygiene", () =>
        {
            static EmpireCompleteHumanView BuildAtlasView(int total, int count, int listRows)
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr05-atlas", LoadId = "sr05-atlas-load", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 12, WorldWidth = 40, WorldHeight = 24, WorldWrap = true
                    },
                    Map = new MapVisionState(),
                    Military = new MilitaryCompleteState
                    {
                        VisibleForeignArmiesTotalCount = total,
                        VisibleForeignArmyCount = count,
                        VisibleForeignArmies = new List<ArmyCompleteState>()
                    }
                };
                for (int i = 0; i < listRows; i++)
                    v.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = (ulong)(900 + i), OwnerEmpireIndex = 1 });
                return v;
            }

            string unkTotal = LiveMapDatabase.BuildCompactPromptSpatialIndex(BuildAtlasView(-1, 0, 0));
            string unkCount = LiveMapDatabase.BuildCompactPromptSpatialIndex(BuildAtlasView(0, -1, 0));
            string trueZero = LiveMapDatabase.BuildCompactPromptSpatialIndex(BuildAtlasView(0, 0, 0));
            string twoRows = LiveMapDatabase.BuildCompactPromptSpatialIndex(BuildAtlasView(2, 2, 2));
            Assert(unkTotal.Contains("Visible Foreign Armies=`unknown`", StringComparison.Ordinal) &&
                   unkCount.Contains("Visible Foreign Armies=`unknown`", StringComparison.Ordinal) &&
                   trueZero.Contains("Visible Foreign Armies=`0`", StringComparison.Ordinal) &&
                   twoRows.Contains("Visible Foreign Armies=`2`", StringComparison.Ordinal),
                $"MapAtlasLens foreign count mismatch:\nunkTotal={unkTotal}\nunkCount={unkCount}\ntrueZero={trueZero}\ntwoRows={twoRows}");

            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 970, false),
                ("src/HumankindArena.CliHost/Map/MapAtlasLens.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.Tail.cs", 1000, true)
            };
            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(CountLines(text) <= cap, $"{rel} exceeded cap ({CountLines(text)} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildMixedProjectView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr05-ce", LoadId = "sr05-load", BridgeVersion = "0.6.20",
            EmpireIndex = 1, Turn = 280, SandboxFrame = 700, WorldWidth = 40, WorldHeight = 24, WorldWrap = true
        },
        Map = new MapVisionState { HexTilesIncluded = true },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 4001UL, Name = "CapCity", Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        Category = "NationalProject",
                        DefinitionName = "Extension_NationalProject_Test_Level1",
                        IsAvailable = true,
                        ProductionCostExact = 1200m
                    }
                }
            }
        },
        WondersAndProjects = new WondersAndProjectsState
        {
            NationalProjects = new List<NationalProjectDto>(),
            NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
            {
                new()
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Test",
                    DefinitionName = "Extension_NationalProject_Test_Level1", NationalProjectLevel = 1,
                    IsUnlocked = true, IsForbidden = false, HasNextProject = true,
                    NextProjectDefinitionName = "Extension_NationalProject_Test_Level2"
                },
                new()
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Test",
                    DefinitionName = "Extension_NationalProject_Test_Level2", NationalProjectLevel = 2,
                    IsUnlocked = true, IsForbidden = null, HasNextProject = true,
                    NextProjectDefinitionName = "Extension_NationalProject_Test_Level3"
                },
                new()
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Test",
                    DefinitionName = "Extension_NationalProject_Test_Level3", NationalProjectLevel = 3,
                    IsUnlocked = null, IsForbidden = false, HasNextProject = true,
                    NextProjectDefinitionName = "Extension_NationalProject_Test_Level4"
                },
                new()
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_Test",
                    DefinitionName = "Extension_NationalProject_Test_Level4", NationalProjectLevel = 4,
                    IsUnlocked = true, IsForbidden = true, HasNextProject = false
                }
            }
        }
    };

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
            throw new InvalidOperationException("SR05-CityEcon assertion failed: " + message);
    }
}
