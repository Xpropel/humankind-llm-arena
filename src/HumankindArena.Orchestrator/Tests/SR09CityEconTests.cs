using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 City/Economy verification suite (SR07 reboot BF#1 — Terraformation routing in city_queue):
/// - SR09-CE-1: CityQueueWonderPlacement routes Category=="Terraformation" through native
///   RequestTerraformationPlacementEvaluation (TryEmpirePreviewAsync) instead of NoDistrictMetadata.
/// - SR09-CE-2: VerifyTerraformationPlacementWithQueryAsync accepts exact confirmed tile and rejects
///   null/failed/stale-frame/missing-tile/mismatched-coord responses with exact :terraformation: hint.
/// - SR09-CE-3: LiveMapDatabase.NoDistrictMetadata remains unchanged for MapCatalog45Tests compatibility.
/// - SR09-CE-4: Line caps, pure LF, zero BOM, balanced delimiters, and strict-gate purity.
/// </summary>
public static class SR09CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-CE-1: CityQueueWonderPlacement routes Terraformation items to TryEmpirePreviewAsync instead of ReadCityPreview", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs"));
            int terraBranch = src.IndexOf("if (string.Equals(item.Category, \"Terraformation\", StringComparison.OrdinalIgnoreCase))", StringComparison.Ordinal);
            int readCityIdx = src.IndexOf("InspectionAndMetaToolHandler.ReadCityPreview(", StringComparison.Ordinal);
            Assert(terraBranch > 0 && readCityIdx > terraBranch &&
                   src.Contains("VerifyTerraformationPlacementWithQueryAsync(", StringComparison.Ordinal) &&
                   src.Contains("ctx.Bridge.TryEmpirePreviewAsync", StringComparison.Ordinal),
                "CityQueueWonderPlacement.cs must route Terraformation through TryEmpirePreviewAsync BEFORE ReadCityPreview.");
        });

        run("SR09-CE-2: VerifyTerraformationPlacementWithQueryAsync enforces confirmed tile, frame freshness, and exact coord binding", () =>
        {
            const ulong cityGuid = 939UL;
            const string defName = "Extension_Base_Reforestation";
            const int w = 40;
            const int targetTile = 33 * w + 20;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "sr09-terra", LoadId = "sr09-terra-load", BridgeVersion = "0.6.20",
                    EmpireIndex = 2, Turn = 253, SandboxFrame = 400, WorldWidth = w, WorldHeight = 40, WorldWrap = true
                },
                Map = new MapVisionState { HexTilesIncluded = true },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = cityGuid, Name = "Byblos", Status = "City" }
                }
            };

            static NativeEmpireQueryResponse MakeResp(bool ok, string status, int? frame, ulong city, string def, params TerraformationValidTileDto[] tiles) => new()
            {
                Succeeded = ok,
                RequestStatus = status,
                SandboxFrame = frame,
                Terraformation = new TerraformationPreviewDto
                {
                    SettlementGuid = city,
                    TerraformationName = def,
                    ValidTiles = tiles.ToList()
                }
            };

            static bool FailsUnverified(Func<Task> act, string expectedSubstr)
            {
                try { act().GetAwaiter().GetResult(); return false; }
                catch (Exception ex)
                {
                    return ex.GetType().Name == "QueueInputException" &&
                           ex.Message.Contains(expectedSubstr, StringComparison.Ordinal) &&
                           ex.Message.Contains("939:terraformation:Extension_Base_Reforestation", StringComparison.Ordinal);
                }
            }

            // Positive: exact matching tile, coord, settlement, definition, and fresh frame.
            EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid,
                (req, v, ct) =>
                {
                    Assert(req.Kind == EmpirePreviewChecks.TerraformationKind &&
                           req.SettlementGuid == cityGuid && req.DefinitionName == defName,
                        "Terraformation query must bind Kind, SettlementGuid, and DefinitionName.");
                    return Task.FromResult<NativeEmpireQueryResponse?>(MakeResp(
                        true, "Completed", 401, cityGuid, defName,
                        new TerraformationValidTileDto { TileIndex = targetTile, Column = 20, Row = 33 }));
                },
                CancellationToken.None).GetAwaiter().GetResult();

            // Negative 1: null reply.
            Assert(FailsUnverified(() => EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid, (_, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(null), CancellationToken.None),
                "status=Unavailable"),
                "Null terraformation reply must fail closed with PlacementUnverified.");

            // Negative 2: stale SandboxFrame.
            Assert(FailsUnverified(() => EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid,
                (_, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(MakeResp(
                    true, "Completed", 399, cityGuid, defName,
                    new TerraformationValidTileDto { TileIndex = targetTile, Column = 20, Row = 33 })),
                CancellationToken.None),
                "status=Completed"),
                "Stale SandboxFrame terraformation reply must fail closed.");

            // Negative 3: tile absent from native ValidTiles.
            Assert(FailsUnverified(() => EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid,
                (_, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(MakeResp(
                    true, "Completed", 401, cityGuid, defName,
                    new TerraformationValidTileDto { TileIndex = targetTile + 1, Column = 21, Row = 33 })),
                CancellationToken.None),
                "RequestTerraformationPlacementEvaluation"),
                "Unconfirmed tile must fail closed with RequestTerraformationPlacementEvaluation diagnostic.");

            // Negative 4: mismatched (Column, Row) for same TileIndex.
            Assert(FailsUnverified(() => EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid,
                (_, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(MakeResp(
                    true, "Completed", 401, cityGuid, defName,
                    new TerraformationValidTileDto { TileIndex = targetTile, Column = 21, Row = 33 })),
                CancellationToken.None),
                "RequestTerraformationPlacementEvaluation"),
                "Mismatched coordinates must fail closed.");

            // Negative 5: wrong DefinitionName in reply.
            Assert(FailsUnverified(() => EditableQueueToolHandler.VerifyTerraformationPlacementWithQueryAsync(
                2, view, defName, targetTile, cityGuid,
                (_, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(MakeResp(
                    true, "Completed", 401, cityGuid, "Other_Def",
                    new TerraformationValidTileDto { TileIndex = targetTile, Column = 20, Row = 33 })),
                CancellationToken.None),
                "status=Completed"),
                "Mismatched TerraformationName in reply must fail closed.");
        });

        run("SR09-CE-3: NoDistrictMetadata remains intact for MapCatalog45Tests compatibility", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 10 }
            };
            var row = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Reforestation",
                Category = "Terraformation",
                IsPositionable = true,
                IsEmpireWideConstruction = false,
                IsSharedParticipation = false,
                IsArtificialWonder = false,
                AllowsBoroughExtension = null
            };
            Assert(LiveMapDatabase.NoDistrictMetadata(view, row),
                "NoDistrictMetadata must remain true for non-district rows lacking AllowsBoroughExtension.");
        });

        run("SR09-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, int MaxGvod)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs", 1000, 1),
                ("src/HumankindArena.Orchestrator/Tests/SR09CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(CountLines(text) <= cap && !text.Contains('\r'), rel + " must satisfy cap and pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(Regex.Matches(code, @"\.GetValueOrDefault\(").Count <= maxGvod, rel + " introduced GetValueOrDefault().");
                Assert(!Regex.IsMatch(code, @"(?<![><=!])=\s*-1\b"), rel + " contains '= -1' assignment.");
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
            throw new InvalidOperationException("SR09-CityEcon assertion failed: " + message);
    }
}
