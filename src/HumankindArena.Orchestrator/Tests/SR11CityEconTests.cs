using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-11 SR09-BF#3 (SR10/SR13 IL): native ValidTile.OverallFims and PreviousFimsOnTile exposed on
/// on-demand placement previews via NativeNetDelta / NativeExistingSiteFims without manual C# summing
/// and without mutating the 10 frozen 0.6.18 Fog fields enforced by SafePlacementComponents/exposure_limits.py.
/// </summary>
public static class SR11CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR11-CE-1 (SR09-BF#3): NativeNetDelta and NativeExistingSiteFims default null, round-trip, and isolate frozen Fog fields", () =>
        {
            var blank = JsonSerializer.Deserialize<DistrictPlacementOptionDto>(
                JsonSerializer.Serialize(new DistrictPlacementOptionDto()))!;
            Assert(blank.NativeNetDelta == null && blank.NativeExistingSiteFims == null &&
                   blank.OverallFims == null && blank.PreviousFimsOnTile == null &&
                   blank.SettlementGain == null && blank.OverallGains == null && blank.OverallLosses == null,
                "New native preview fields and frozen 0.6.18 Fog fields must default to null.");

            var populated = new DistrictPlacementOptionDto
            {
                TileIndex = 123,
                Column = 3,
                Row = 2,
                TerritoryIndex = 7,
                NativeNetDelta = new FimsDto { Food = 0f, Industry = 0f, Money = 0f, Science = 0f, Influence = 0f, Faith = 0f, Stability = 0f },
                NativeExistingSiteFims = new FimsDto { Food = 2f, Industry = 1f }
            };
            var rt = JsonSerializer.Deserialize<DistrictPlacementOptionDto>(JsonSerializer.Serialize(populated))!;
            Assert(rt.NativeNetDelta != null && rt.NativeNetDelta.Food == 0f && rt.NativeNetDelta.Stability == 0f &&
                   rt.NativeExistingSiteFims != null && rt.NativeExistingSiteFims.Food == 2f && rt.NativeExistingSiteFims.Industry == 1f &&
                   rt.OverallFims == null && rt.PreviousFimsOnTile == null && rt.SettlementGain == null,
                "Round-tripped NativeNetDelta (genuine zero) and NativeExistingSiteFims must remain distinct from null and frozen Fog fields.");
        });

        run("SR11-CE-2 (SR09-BF#3): FormatPlacementBreakdown renders native EngineNetDelta/ExistingSite without summing components", () =>
        {
            var withNative = new DistrictPlacementOptionDto
            {
                Column = 24, Row = 23, TileIndex = 23 * 40 + 24,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Influence = 2f, Stability = -10f },
                SynergyOnDistrictGain = new FimsDto { Influence = 6f, Stability = 20f },
                NativeNetDelta = new FimsDto { Influence = 5f, Stability = 10f },
                NativeExistingSiteFims = new FimsDto { Food = 2f, Money = 1f }
            };
            string rendered = LiveMapDatabase.FormatPlacementBreakdown(withNative, 24, 23);
            Assert(rendered.Contains("EngineNetDelta=[Inf:+5, Stab:+10]", StringComparison.Ordinal) &&
                   rendered.Contains("ExistingSite=[F:+2, M:+1]", StringComparison.Ordinal) &&
                   rendered.Contains("native ValidTile.OverallFims; components above overlap and are NOT summed", StringComparison.Ordinal) &&
                   !rendered.Contains("Inf:+8", StringComparison.Ordinal),
                $"FormatPlacementBreakdown must emit native OverallFims directly instead of summing 2+6:\n{rendered}");

            var withoutNative = new DistrictPlacementOptionDto
            {
                Column = 24, Row = 23, TileIndex = 23 * 40 + 24,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Influence = 2f, Stability = -10f },
                SynergyOnDistrictGain = new FimsDto { Influence = 6f, Stability = 20f }
            };
            string fallback = LiveMapDatabase.FormatPlacementBreakdown(withoutNative, 24, 23);
            Assert(fallback.Contains("Net placement delta unavailable", StringComparison.Ordinal) &&
                   fallback.Contains("no summed net delta is available in any other tool", StringComparison.Ordinal) &&
                   fallback.Contains("do NOT re-query hunting for one", StringComparison.Ordinal) &&
                   fallback.Contains("do NOT sum overlapping components", StringComparison.Ordinal) &&
                   !fallback.Contains("OverallFims", StringComparison.Ordinal) &&
                   !fallback.Contains("EngineNetDelta=[", StringComparison.Ordinal),
                $"Absent NativeNetDelta must keep honest B09 unavailable disclaimer:\n{fallback}");
        });

        run("SR11-CE-3 (SR09-BF#3): MapCityLens exposes NativeNetDelta/ExistingSite on hydrated components and survey list", () =>
        {
            var seatSafeWithDelta = new DistrictPlacementOptionDto
            {
                Column = 4, Row = 3, TileIndex = 3 * 40 + 4, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Food = 3f },
                NativeNetDelta = new FimsDto { Food = 4f, Stability = -10f },
                NativeExistingSiteFims = new FimsDto { Food = 1f }
            };
            string compFull = LiveMapDatabase.FormatSeatSafeComponentBreakdown(seatSafeWithDelta, compact: false);
            string compCompact = LiveMapDatabase.FormatSeatSafeComponentBreakdown(seatSafeWithDelta, compact: true);
            Assert(compFull.Contains("EngineNetDelta:[F:+4, Stab:-10]", StringComparison.Ordinal) &&
                   compFull.Contains("ExistingSite:[F:+1]", StringComparison.Ordinal) &&
                   compFull.Contains("DistrictGain:[F:+3]", StringComparison.Ordinal) &&
                   compCompact.Contains("EngineNetDelta:[F:+4, Stab:-10]", StringComparison.Ordinal) &&
                   !compCompact.Contains("ExistingSite:", StringComparison.Ordinal),
                $"FormatSeatSafeComponentBreakdown mismatch:\nFULL={compFull}\nCOMPACT={compCompact}");

            var surveyOnlyDelta = new DistrictPlacementOptionDto
            {
                Column = 5, Row = 3, TileIndex = 3 * 40 + 5, TerritoryIndex = 10,
                RawTileFims = new FimsDto { Food = 2f },
                NativeNetDelta = new FimsDto { Food = 7f, Influence = 3f, Stability = 5f },
                NativeExistingSiteFims = new FimsDto { Food = 2f }
            };
            string surveyText = LiveMapDatabase.FormatNativePreviewDelta(surveyOnlyDelta);
            Assert(surveyText.Contains("EngineNetDelta: [F:+7, Inf:+3, Stab:+5]", StringComparison.Ordinal) &&
                   surveyText.Contains("ExistingSite:[F:+2]", StringComparison.Ordinal) &&
                   surveyText.Contains("TileRawEndowment: [F:+2]", StringComparison.Ordinal),
                $"FormatNativePreviewDelta mismatch:\n{surveyText}");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 50, WorldWidth = 40, WorldHeight = 40, BridgeVersion = "0.6.20" },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new() { TerritoryIndex = 10, OwnerEmpireIndex = 0, SettlementGuid = 1001UL, Name = "Core" }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = surveyOnlyDelta.TileIndex, Column = 5, Row = 3, TerritoryIndex = 10, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 2f } }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 1001UL, Name = "Babylon", Status = "City", IsAbleToProduce = true, MainTerritoryIndex = 10,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "District",
                                IsAvailable = true, IsPositionable = true,
                                ValidPlacementTileOrder = "EngineEvaluation",
                                ValidPlacementTiles = new List<DistrictPlacementOptionDto> { surveyOnlyDelta }
                            }
                        }
                    }
                }
            };
            string mapCity = LiveMapDatabase.ExecuteMapCity(view, "1001", "Extension_Base_Food", compact: false);
            Assert(mapCity.Contains("EngineNetDelta: [F:+7, Inf:+3, Stab:+5]", StringComparison.Ordinal) &&
                   mapCity.Contains("ExistingSite:[F:+2]", StringComparison.Ordinal) &&
                   mapCity.Contains("TileRawEndowment: [F:+2]", StringComparison.Ordinal),
                $"ExecuteMapCity must display NativeNetDelta/ExistingSite alongside TileRawEndowment:\n{mapCity}");
        });

        run("SR11-CE-4 (SR09-BF#3): SafePlacementComponents allows gated NativeNetDelta while keeping legacy OverallFims blocked", () =>
        {
            var hex = new HexTileCompleteState
            {
                TileIndex = 77, Column = 7, Row = 3, TerritoryIndex = 3,
                VisibilityState = "LiveVisible", BaseFims = new FimsDto { Food = 2f }
            };
            var explored = new Dictionary<int, HexTileCompleteState> { { 77, hex } };
            var opt = new DistrictPlacementOptionDto
            {
                TileIndex = 77, Column = 7, Row = 3, TerritoryIndex = 3,
                RawTileFims = new FimsDto { Food = 2f },
                NativeNetDelta = new FimsDto { Food = 5f, Stability = 10f },
                NativeExistingSiteFims = new FimsDto { Food = 2f }
            };
            Assert(PlayerViewBoundary.SafePlacementComponents(opt, hex, explored),
                "Valid NativeNetDelta + NativeExistingSiteFims must pass SafePlacementComponents.");

            opt.NativeNetDelta = null;
            Assert(!PlayerViewBoundary.SafePlacementComponents(opt, hex, explored),
                "Orphaned NativeExistingSiteFims without NativeNetDelta must fail closed.");

            opt.NativeNetDelta = new FimsDto { Food = 5f };
            opt.OverallFims = new FimsDto { Food = 5f };
            Assert(!PlayerViewBoundary.SafePlacementComponents(opt, hex, explored),
                "Frozen 0.6.18 Fog field OverallFims must remain blocked by SafePlacementComponents.");
        });

        run("SR11-CE-5 (SR09-BF#3 / SR13 IL): DistrictPlacementDetails copies native OverallFims/PreviousFimsOnTile behind FoW/resource gates", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs"));
            Assert(src.Contains("CanExposeNativePreviewNetDelta(vt, viewer, game, world)", StringComparison.Ordinal) &&
                   src.Contains("optDto.NativeNetDelta = MapFimsPublic(vt.OverallFims);", StringComparison.Ordinal) &&
                   src.Contains("optDto.NativeExistingSiteFims = MapFimsPublic(vt.PreviousFimsOnTile);", StringComparison.Ordinal) &&
                   src.Contains("IsTileUnrevealedResourceDeposit(viewer, world, expIdx, out _)", StringComparison.Ordinal) &&
                   src.Contains("game.IsPositionExploredFor(expIdx, viewer.EmpireIndex)", StringComparison.Ordinal) &&
                   src.Contains("game.IsPositionVisibleFor(nIdx, viewer.EmpireIndex)", StringComparison.Ordinal) &&
                   src.Contains("HasResourceAppearedForEmpire(viewer, vt.Resource.ToString())", StringComparison.Ordinal) &&
                   !src.Contains("optDto.OverallFims =", StringComparison.Ordinal) &&
                   !src.Contains("optDto.PreviousFimsOnTile =", StringComparison.Ordinal) &&
                   !src.Contains("optDto.SettlementGain =", StringComparison.Ordinal),
                "DistrictPlacementDetails.cs must gate native ValidTile.OverallFims/PreviousFimsOnTile without touching frozen Fog fields.");
        });

        run("SR11-CE-6: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, int MaxGvod)[] files =
            {
                ("src/HumankindArena.Contracts/MapAndSettlementModels.cs", 1000, 0),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", 1000, 0),
                ("src/HumankindArena.CliHost/Map/MapDynamicInputs.cs", 1000, 0),
                ("src/HumankindArena.CliHost/Map/MapCityLens.Yields.cs", 1000, 0),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860, 0),
                ("src/HumankindArena.Orchestrator/PlayerViewBoundary.Entities.cs", 1000, 8),
                ("src/HumankindArena.Orchestrator/Tests/SR11CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(Regex.Matches(code, @"\.GetValueOrDefault\(").Count <= maxGvod, $"{rel} exceeded maxGvod={maxGvod}.");
                if (!rel.EndsWith("SR11CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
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
            throw new InvalidOperationException("SR11-CityEcon assertion failed: " + message);
    }
}
