using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-33 UX feedback patch tests (from SR32-A2 bridge_feedback #1 & #2):
///   1. LiveVisible curiosity staleness filtering + (id=N) disambiguation + RememberedFogMayBeCollected tag.
///   2. [EmpireSymbol_*] and Amplitude UI sprite/symbol tag cleanup in narrative previews, localization, and notifications.
///   3. Pure LF / zero-BOM / zero-secret / line-cap hygiene across all owned files.
/// </summary>
public static class SR33UxFeedbackPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR33-UX-1: LiveVisible stale curiosity dropped, respawned (id=N) distinct, fogged pin tagged RememberedFogMayBeCollected", () =>
        {
            const int w = 60, h = 40;
            static int Tile(int x, int y) => y * w + x;

            // (a) LiveVisible (48,26) with CollectibleIndex=-1 and stale pin id=14 (even with DetectedThroughFog=true) => dropped everywhere.
            var staleView = BuildMapView(w, h, era: 0, hexTilesIncluded: true);
            staleView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Tile(48, 26), Column = 48, Row = 26, TerritoryIndex = 37,
                TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible", CollectibleIndex = -1
            });
            staleView.Map.VisibleCollectibles.Add(new CuriosityDto
            {
                CollectibleIndex = 14, CollectibleType = "Curiosity_Era0_Nomadic_Science01",
                DefinitionName = "Curiosity_Era0_Nomadic_Science01", TileIndex = Tile(48, 26),
                Column = 48, Row = 26, TerritoryIndex = 37, IsAvailableToCollect = true, IsVisible = true, DetectedThroughFog = true
            });
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(staleView).Count == 0,
                "Stale pin on LiveVisible hex with CollectibleIndex=-1 must never be actionable.");
            string stalePins = LiveMapDatabase.ExecuteMapPins(staleView, "curiosities", null);
            string staleHex = LiveMapDatabase.ExecuteMapHex(staleView, 48, 26, null, null, radius: 0);
            Assert(!stalePins.Contains("(48,26)", StringComparison.Ordinal) && !staleHex.Contains("Curiosity:", StringComparison.Ordinal),
                $"Stale live pin leaked into map_pins or map_hex:\n{stalePins}\n---\n{staleHex}");

            // (b) LiveVisible (48,26) with respawned id=15 alongside stale id=14 => only id=15 shown with (id=15), no fog tag.
            var respawnView = BuildMapView(w, h, era: 0, hexTilesIncluded: true);
            respawnView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Tile(48, 26), Column = 48, Row = 26, TerritoryIndex = 37,
                TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible", CollectibleIndex = 15
            });
            respawnView.Map.VisibleCollectibles.AddRange(new[]
            {
                MakeCur(14, Tile(48, 26), 48, 26, 37, fog: false, vis: true, collected: false),
                MakeCur(15, Tile(48, 26), 48, 26, 37, fog: false, vis: true, collected: false)
            });
            var respawnAct = LiveMapDatabase.GetActionableVisibleCuriosities(respawnView);
            Assert(respawnAct.Count == 1 && respawnAct[0].CollectibleIndex == 15,
                $"Expected only respawned id=15, got {respawnAct.Count}.");
            string respawnPins = LiveMapDatabase.ExecuteMapPins(respawnView, "curiosities", null);
            string respawnHex = LiveMapDatabase.ExecuteMapHex(respawnView, 48, 26, null, null, radius: 0);
            Assert(respawnPins.Contains("(id=15)", StringComparison.Ordinal) &&
                   !respawnPins.Contains("(id=14)", StringComparison.Ordinal) &&
                   !respawnPins.Contains("[RememberedFogMayBeCollected]", StringComparison.Ordinal) &&
                   respawnHex.Contains("(id=15)", StringComparison.Ordinal) &&
                   !respawnHex.Contains("[RememberedFogMayBeCollected]", StringComparison.Ordinal),
                $"Respawned live curiosity must show (id=15) without stale id=14 or fog tag:\n{respawnPins}\n---\n{respawnHex}");

            // (c) LiveVisible hex with IsVisible=false (HexTilesIncluded=true) dropped; IsCollected=true row never listed (without poisoning a valid live row, matching SR13-4).
            var unvisView = BuildMapView(w, h, era: 0, hexTilesIncluded: true);
            unvisView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Tile(48, 26), Column = 48, Row = 26, TerritoryIndex = 37,
                TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible", CollectibleIndex = 15
            });
            unvisView.Map.VisibleCollectibles.Add(MakeCur(15, Tile(48, 26), 48, 26, 37, fog: false, vis: false, collected: false));
            Assert(LiveMapDatabase.GetActionableVisibleCuriosities(unvisView).Count == 0,
                "LiveVisible curiosity with IsVisible=false must not pass when HexTilesIncluded=true.");

            var dupView = BuildMapView(w, h, era: 0, hexTilesIncluded: true);
            dupView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Tile(48, 26), Column = 48, Row = 26, TerritoryIndex = 37,
                TerrainType = "TerrainType_StoneField", VisibilityState = "LiveVisible", CollectibleIndex = 15
            });
            dupView.Map.VisibleCollectibles.AddRange(new[]
            {
                MakeCur(15, Tile(48, 26), 48, 26, 37, fog: false, vis: true, collected: false),
                MakeCur(15, Tile(48, 26), 48, 26, 37, fog: false, vis: true, collected: true)
            });
            var dupAct = LiveMapDatabase.GetActionableVisibleCuriosities(dupView);
            Assert(dupAct.Count == 1 && !dupAct[0].IsCollected,
                "IsCollected=true row must be excluded while valid uncollected live row remains (SR13-4 contract).");

            // (d) Fogged ExploredFogged hex with DetectedThroughFog=true stays actionable and is tagged RememberedFogMayBeCollected.
            var fogView = BuildMapView(w, h, era: 0, hexTilesIncluded: true);
            fogView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Tile(23, 28), Column = 23, Row = 28, TerritoryIndex = 5,
                TerrainType = "TerrainType_Ocean", IsWater = true, VisibilityState = "ExploredFogged", CollectibleIndex = -1
            });
            fogView.Map.VisibleCollectibles.Add(MakeCur(11, Tile(23, 28), 23, 28, 5, fog: true, vis: false, collected: false));
            fogView.Map.VisibleCollectibles.Add(MakeCur(12, Tile(23, 28), 23, 28, 5, fog: false, vis: true, collected: false));
            var fogAct = LiveMapDatabase.GetActionableVisibleCuriosities(fogView);
            Assert(fogAct.Count == 1 && fogAct[0].CollectibleIndex == 11,
                $"Expected only fog-detected id=11, got {fogAct.Count}.");
            string fogPins = LiveMapDatabase.ExecuteMapPins(fogView, "curiosities", null);
            string fogHex = LiveMapDatabase.ExecuteMapHex(fogView, 23, 28, null, null, radius: 0);
            Assert(fogPins.Contains("**(23,28)** [Terr#5, Water: Ocean] **[GLOWING_THROUGH_FOG]**", StringComparison.Ordinal) &&
                   fogPins.Contains("(id=11) [RememberedFogMayBeCollected]", StringComparison.Ordinal) &&
                   fogPins.Contains("`RememberedFogMayBeCollected` pins are fog-detected/remembered only", StringComparison.Ordinal) &&
                   fogHex.Contains("(id=11)[FOG_PIN][RememberedFogMayBeCollected]", StringComparison.Ordinal),
                $"Fogged pin must keep GLOWING_THROUGH_FOG and add RememberedFogMayBeCollected:\n{fogPins}\n---\n{fogHex}");
        });

        run("SR33-UX-2: [EmpireSymbol_*] and Amplitude sprite tags sanitized cleanly across previews, localization, and notifications", () =>
        {
            const string rawLine = "On [EmpireSymbol_Era3_Mississippi] Leader Alex (The Nomadic Tribe): +2 Food on City or Outpost";
            string cleanedNative = LateTelemetryInlineSummaries.CleanNativeMarkup(rawLine);
            Assert(cleanedNative == "On Mississippi emblem Leader Alex (The Nomadic Tribe): +2 Food on City or Outpost",
                $"CleanNativeMarkup mismatch: `{cleanedNative}`");

            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("+2[EmpireSymbol_Era3_Mississippi]Food") == "+2 Mississippi emblem Food",
                "Adjacent symbol spacing must separate words cleanly.");
            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("On <sprite name=\"EmpireSymbol_Era3_Mississippi\"> Leader Alex") == "On Leader Alex",
                "Unity <sprite ...> tags must be stripped without double spaces.");
            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("Keep %RawKey and Health < 50% and Power > 10") == "Keep %RawKey and Health < 50% and Power > 10",
                "CleanNativeMarkup must still preserve %Key tokens and comparison operators.");

            // Exact SR32-A2 narrative:826:1 preview path (BridgeVersion 0.6.20, satisfying NarrativeScope & NarrativePreviewScope).
            var narrView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr33-ux", LoadId = "sr33-ux-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 5, SandboxFrame = 755
                },
                EventsAndNotifications = new EventsAndNotificationsState
                {
                    HasPendingNarrativeChoice = true, NarrativeListComplete = true,
                    PendingNarrativeEvents = new List<NarrativeEventDto>
                    {
                        new()
                        {
                            ViewerEmpireIndex = 0, ObservedAtTurn = 5, ObservedLoadId = "sr33-ux-load",
                            EventGuid = 826UL, DefinitionName = "NarrativeEvent_SeedOfAnIdea", Title = "Seed of an Idea",
                            Description = "For [EmpireSymbol_Era3_Mississippi] people.", TriggerTurn = 5,
                            LocalizationArgs = new List<string>(),
                            Choices = new List<NarrativeChoiceDto>
                            {
                                new()
                                {
                                    ChoiceIndex = 1, Title = "Grind", IsAvailable = true, FailureFlags = "None",
                                    Effects = new List<NarrativeEffectDto> { new() { Kind = "SimulationEventEffect_ApplyDescriptor" } }
                                }
                            }
                        }
                    }
                }
            };
            string previewText = NativeEmpirePreviewPanels.Format(narrView, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest
                {
                    Kind = EmpirePreviewChecks.NarrativeEventKind, Viewer = 0, Turn = 5,
                    GameId = "sr33-ux", LoadId = "sr33-ux-load", NarrativeEventGuid = 826UL, ChoiceIndex = 1
                },
                SandboxFrame = 755, Succeeded = true, RequestStatus = "Completed",
                NarrativeEvent = new NarrativeEventDetailsPreviewDto
                {
                    NarrativeEventGuid = 826UL,
                    Choices = new List<NarrativeChoiceDetailDto>
                    {
                        new()
                        {
                            ChoiceIndex = 1, FailureFlags = "None",
                            Effects = new List<NarrativeChoiceEffectDetailDto>
                            {
                                new() { EffectType = "SimulationEventEffect_ApplyDescriptor", Localization = rawLine }
                            }
                        }
                    }
                }
            });
            Assert(!previewText.Contains("[EmpireSymbol_", StringComparison.Ordinal) &&
                   previewText.Contains("On Mississippi emblem Leader Alex (The Nomadic Tribe): +2 Food on City or Outpost", StringComparison.Ordinal),
                $"Narrative preview failed to sanitize [EmpireSymbol_Era3_Mississippi]:\n{previewText}");

            // OfficialEnglishLocalization.CleanMarkup + ResolveNarrativeEvent/Choice.
            Assert(OfficialEnglishLocalization.CleanMarkup("[EmpireSymbol_Era3_Mississippi] +2 [FoodColored]") == "Mississippi emblem +2 Food" &&
                   OfficialEnglishLocalization.CleanMarkup("[EmpireSymbol_Player]") == "your empire" &&
                   OfficialEnglishLocalization.CleanMarkup("[CultureSymbol_Era2_Carthage]") == "Carthage emblem" &&
                   OfficialEnglishLocalization.CleanMarkup("[ReligionSymbol_Christianity]") == "Christianity symbol" &&
                   OfficialEnglishLocalization.CleanMarkup("[DistrictSymbol_FarmersQuarter]") == "Farmers Quarter" &&
                   OfficialEnglishLocalization.CleanMarkup("[Sprite_ArrowRight] [Icon_Gold]") == "Arrow Right Gold",
                "OfficialEnglishLocalization.CleanMarkup must humanize all Amplitude symbol/sprite tokens.");
            var (evTitle, evDesc) = OfficialEnglishLocalization.ResolveNarrativeEvent(
                "NarrativeEvent_Custom_Test", "[EmpireSymbol_Era3_Mississippi] Dawn", "On <sprite=3> [EmpireSymbol_Era3_Mississippi] lands");
            Assert(!evTitle.Contains("EmpireSymbol_", StringComparison.Ordinal) && evTitle.Contains("Mississippi emblem", StringComparison.Ordinal) &&
                   !evDesc.Contains("<sprite", StringComparison.Ordinal) && evDesc.Contains("Mississippi emblem", StringComparison.Ordinal),
                $"ResolveNarrativeEvent failed cleanup: title=`{evTitle}`, desc=`{evDesc}`");

            // NotificationReadout.EnrichSummary via reflection (matching SR24 convention).
            var nrType = typeof(EnginePanelInspector).Assembly.GetType("HumankindArena.CliHost.NotificationReadout", throwOnError: true)!;
            var enrich = nrType.GetMethod("EnrichSummary", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
            string notifOut = (string)enrich.Invoke(null, new object?[]
            {
                "StatusCategoryCanceled [CancelledStatus=Festival] <sprite=2> [EmpireSymbol_Era3_Mississippi] %UnresolvedKey",
                new TurnNotificationDto { Category = "StatusCategoryCanceled" },
                null
            })!;
            Assert(!notifOut.Contains("[EmpireSymbol_", StringComparison.Ordinal) &&
                   !notifOut.Contains("<sprite", StringComparison.Ordinal) &&
                   notifOut.Contains("Mississippi emblem", StringComparison.Ordinal) &&
                   notifOut.Contains("[CancelledStatus=Festival]", StringComparison.Ordinal) &&
                   notifOut.Contains("%UnresolvedKey", StringComparison.Ordinal),
                $"NotificationReadout.EnrichSummary cleanup mismatch: `{notifOut}`");
        });

        run("SR33-UX-3: Owned files satisfy EOL (MapHexAndPinsLens CRLF per SR05/SR28, others LF), 0 BOM, 0 secrets, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secret = "sk" + "-live";
            foreach (var (rel, cap, expectLf, forbidLegacy) in new[]
                     {
                         ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 970, false, true),
                         ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 970, true, true),
                         ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", 970, true, false),
                         ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 970, true, false),
                         ("src/HumankindArena.Orchestrator/Tests/SR33UxFeedbackPatchTests.cs", 300, true, false)
                     })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                bool eolOk = expectLf
                    ? !raw.Contains('\r')
                    : raw.Replace("\r\n", string.Empty, StringComparison.Ordinal).IndexOfAny(new[] { '\r', '\n' }) < 0 && raw.Contains("\r\n", StringComparison.Ordinal);
                Assert(eolOk && raw.EndsWith('\n') && !raw.Contains(secret, StringComparison.Ordinal),
                    $"{rel} violated EOL/trailing-newline/secret hygiene.");
                int lines = raw.Split('\n').Length - 1;
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
                if (forbidLegacy)
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal) && !raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{rel} must not contain LocalEmpire or EffectMapper.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildMapView(int w, int h, int era, bool hexTilesIncluded) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "sr33-map", LoadId = "sr33-map-load", BridgeVersion = "0.6.20",
            EmpireIndex = 0, Turn = 5, WorldWidth = w, WorldHeight = h, WorldWrap = true
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = era },
        Map = new MapVisionState { HexTilesIncluded = hexTilesIncluded }
    };

    private static CuriosityDto MakeCur(int id, int tile, int x, int y, int terr, bool fog, bool vis, bool collected) => new()
    {
        CollectibleIndex = id, CollectibleType = "Curiosity_Era0_Nomadic_Science01",
        DefinitionName = "Curiosity_Era0_Nomadic_Science01", TileIndex = tile, Column = x, Row = y,
        TerritoryIndex = terr, DetectedThroughFog = fog, IsAvailableToCollect = true, IsVisible = vis, IsCollected = collected
    };

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
