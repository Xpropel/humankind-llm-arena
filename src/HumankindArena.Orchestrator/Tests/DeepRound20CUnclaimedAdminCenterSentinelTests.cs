using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound20CUnclaimedAdminCenterSentinelTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 366, int worldWidth = 76, int worldHeight = 43)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r20c",
                LoadId = "load-r20c",
                SandboxFrame = 36600,
                Turn = turn,
                WorldWidth = worldWidth,
                WorldHeight = worldHeight,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, EmpireName = $"Empire{seat}", IsSelf = true, IsAlive = true, EraIndex = 6, Rank = 0 },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", IsSelf = false, IsAlive = true, EraIndex = 6, Rank = 1 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentEraName = "Contemporary",
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans"
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = worldWidth * worldHeight,
                ExploredTileCount = 10,
                VisibleTileCount = 10
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>()
            }
        };
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR20C-1: Unclaimed territories with engine default AdminCenterTileIndex=0 suppress sentinel AdminCenter@(0,0) across FormatTerritoryStatusTag, map_atlas, and map_hex", () =>
        {
            const int width = 76;

            // Live T366 repro: unclaimed ocean territories Terr#11 (Jurgador) & Terr#12 (Rouster) carry engine default AdminCenterTileIndex=0.
            var jurgador = new TerritoryCompleteState
            {
                TerritoryIndex = 11,
                Name = "Jurgador",
                ContinentIndex = 0,
                IsOcean = true,
                IsIsland = false,
                AnyClaimableTile = false,
                ExploredRatio = 1f,
                TotalTileCount = 42,
                Claimed = false,
                OwnerEmpireIndex = -1,
                AdminCenterTileIndex = 0
            };
            var rouster = new TerritoryCompleteState
            {
                TerritoryIndex = 12,
                Name = "Rouster",
                ContinentIndex = 0,
                IsOcean = true,
                IsIsland = false,
                AnyClaimableTile = false,
                ExploredRatio = 1f,
                TotalTileCount = 38,
                Claimed = false,
                OwnerEmpireIndex = -1,
                IsNewWorld = true,
                Patrolled = true,
                PatrolledByEmpireBits = 1 << 1,
                AdminCenterTileIndex = 0
            };
            var unclaimedLand = new TerritoryCompleteState
            {
                TerritoryIndex = 13,
                Name = "Steppeia",
                ContinentIndex = 1,
                IsOcean = false,
                AnyClaimableTile = true,
                SettleInfluenceCost = 120f,
                ExploredRatio = 0.8f,
                TotalTileCount = 50,
                Claimed = false,
                OwnerEmpireIndex = -1,
                AdminCenterTileIndex = 0
            };

            string jurgadorTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(jurgador, width);
            Assert(jurgadorTag == string.Empty && !jurgadorTag.Contains("AdminCenter@", StringComparison.Ordinal),
                $"Unclaimed ocean Terr#11 (Jurgador) with AdminCenterTileIndex=0 must omit sentinel AdminCenter@(0,0), got '{jurgadorTag}'.");

            string rousterTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(rouster, width);
            Assert(rousterTag == " [PatrolledBy=E1]" && !rousterTag.Contains("AdminCenter@", StringComparison.Ordinal),
                $"Unclaimed ocean Terr#12 (Rouster) with AdminCenterTileIndex=0 must keep other status tags while suppressing AdminCenter@(0,0), got '{rousterTag}'.");

            string landTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(unclaimedLand, width);
            Assert(landTag == string.Empty && !landTag.Contains("AdminCenter@", StringComparison.Ordinal),
                $"Unclaimed land territory with AdminCenterTileIndex=0 must omit sentinel AdminCenter@(0,0), got '{landTag}'.");

            // Unclaimed / unknown-owner combinations with Claimed=null or OwnerEmpireIndex=null also suppress default 0.
            var variants = new[]
            {
                new TerritoryCompleteState { TerritoryIndex = 14, Claimed = null, OwnerEmpireIndex = -1, AdminCenterTileIndex = 0 },
                new TerritoryCompleteState { TerritoryIndex = 15, Claimed = false, OwnerEmpireIndex = null, AdminCenterTileIndex = 0 },
                new TerritoryCompleteState { TerritoryIndex = 16, Claimed = null, OwnerEmpireIndex = null, AdminCenterTileIndex = 0 }
            };
            foreach (var terr in variants)
            {
                string tag = V065FollowupRenderFacts.FormatTerritoryStatusTag(terr, width);
                Assert(tag == string.Empty && !tag.Contains("AdminCenter@", StringComparison.Ordinal),
                    $"Terr#{terr.TerritoryIndex} (Claimed={terr.Claimed}, Owner={terr.OwnerEmpireIndex}, AdminCenter=0) must suppress AdminCenter@(0,0), got '{tag}'.");
            }

            // End-to-end map_atlas (oceans + all/unclaimed) and map_hex verification.
            var view = BuildBaseView(seat: 0, turn: 366, worldWidth: width, worldHeight: 43);
            view.Map.ExploredTerritories.Add(jurgador);
            view.Map.ExploredTerritories.Add(rouster);
            view.Map.ExploredTerritories.Add(unclaimedLand);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 5 * width + 5,
                Column = 5,
                Row = 5,
                TerritoryIndex = 11,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Ocean",
                IsWater = true,
                MovementType = "DeepWater",
                MovementCost = 1f,
                NodeFlags = "CanGoThrough, Stoppable",
                BaseFims = new FimsDto { Food = 1f }
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 6 * width + 6,
                Column = 6,
                Row = 6,
                TerritoryIndex = 13,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Grassland",
                IsWater = false,
                MovementType = "Ground",
                MovementCost = 1f,
                NodeFlags = "CanGoThrough, Stoppable",
                BaseFims = new FimsDto { Food = 2f }
            });

            view.Map.ExploredHexTiles.Add(new(){TileIndex=7*width+7,Column=7,Row=7,TerritoryIndex=12,
                IsWater=true,VisibilityState="LiveVisible"});
            string atlasOceans = LiveMapDatabase.ExecuteMapAtlas(view, "oceans", null);
            Assert(atlasOceans.Contains("Terr#11 `Jurgador`", StringComparison.Ordinal) &&
                   atlasOceans.Contains("Terr#12 `Rouster`", StringComparison.Ordinal) &&
                   atlasOceans.Contains("[PatrolledBy=E1]", StringComparison.Ordinal) &&
                   !atlasOceans.Contains("AdminCenter@(0,0)", StringComparison.Ordinal),
                $"map_atlas(oceans) must render Jurgador/Rouster without sentinel AdminCenter@(0,0):\n{atlasOceans}");

            string atlasUnclaimed = LiveMapDatabase.ExecuteMapAtlas(view, "unclaimed", null);
            Assert(atlasUnclaimed.Contains("Terr#13 `Steppeia`", StringComparison.Ordinal) &&
                   !atlasUnclaimed.Contains("AdminCenter@(0,0)", StringComparison.Ordinal),
                $"map_atlas(unclaimed) must render Steppeia without sentinel AdminCenter@(0,0):\n{atlasUnclaimed}");

            string hexOcean = LiveMapDatabase.ExecuteMapHex(view, 5, 5, null, null, radius: 1);
            Assert(hexOcean.Contains("Terr#11 (Jurgador)", StringComparison.Ordinal) &&
                   !hexOcean.Contains("AdminCenter@(0,0)", StringComparison.Ordinal),
                $"map_hex on unclaimed ocean Terr#11 must never emit sentinel AdminCenter@(0,0):\n{hexOcean}");
        });

        runTest("DeepR20C-2: Claimed or owned territories at genuine tile 0 (0,0) and positive AdminCenterTileIndex > 0 preserve AdminCenter@(x,y), while negative index or non-positive worldWidth omits it", () =>
        {
            const int width = 76;

            // (a) Claimed + owned territory genuinely centered at tile 0 (0,0).
            var claimedOwnedOrigin = new TerritoryCompleteState
            {
                TerritoryIndex = 0,
                Name = "Originia",
                ContinentIndex = 1,
                Claimed = true,
                OwnerEmpireIndex = 0,
                SettlementGuid = 801UL,
                SettlementName = "OriginCity",
                SettlementStatus = "City",
                IsOwnedByCity = true,
                ExploredRatio = 1f,
                TotalTileCount = 40,
                AdminCenterTileIndex = 0
            };
            string claimedOwnedTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(claimedOwnedOrigin, width);
            Assert(claimedOwnedTag == " [Claimed,AdminCenter@(0,0)]",
                $"Claimed owned territory at genuine tile 0 must preserve AdminCenter@(0,0), got '{claimedOwnedTag}'.");

            // (b) Claimed territory with unknown/unmet owner at tile 0 (OwnerEmpireIndex=null or -1).
            var claimedNullOwnerOrigin = new TerritoryCompleteState
            {
                TerritoryIndex = 1,
                Claimed = true,
                OwnerEmpireIndex = null,
                AdminCenterTileIndex = 0
            };
            var claimedNegOwnerOrigin = new TerritoryCompleteState
            {
                TerritoryIndex = 2,
                Claimed = true,
                OwnerEmpireIndex = -1,
                AdminCenterTileIndex = 0
            };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(claimedNullOwnerOrigin, width) == " [Claimed,AdminCenter@(0,0)]" &&
                   V065FollowupRenderFacts.FormatTerritoryStatusTag(claimedNegOwnerOrigin, width) == " [Claimed,AdminCenter@(0,0)]",
                "Claimed territory at genuine tile 0 must preserve AdminCenter@(0,0) even when owner is null or -1.");

            // (c) Owned territory at tile 0 even if Claimed is null or false.
            var ownedNullClaimOrigin = new TerritoryCompleteState
            {
                TerritoryIndex = 3,
                Claimed = null,
                OwnerEmpireIndex = 0,
                AdminCenterTileIndex = 0
            };
            var ownedFalseClaimOrigin = new TerritoryCompleteState
            {
                TerritoryIndex = 4,
                Claimed = false,
                OwnerEmpireIndex = 2,
                AdminCenterTileIndex = 0
            };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(ownedNullClaimOrigin, width) == " [AdminCenter@(0,0)]" &&
                   V065FollowupRenderFacts.FormatTerritoryStatusTag(ownedFalseClaimOrigin, width) == " [AdminCenter@(0,0)]",
                "Owned territory (OwnerEmpireIndex >= 0) at genuine tile 0 must preserve AdminCenter@(0,0).");

            // (d) Positive AdminCenterTileIndex > 0 preservation (claimed, owned, and positive non-zero synthetic).
            int posTile = 33 * width + 20; // (20,33)
            var positiveClaimed = new TerritoryCompleteState
            {
                TerritoryIndex = 20,
                Name = "Kemet",
                ContinentIndex = 1,
                Claimed = true,
                OwnerEmpireIndex = 0,
                SettlementGuid = 802UL,
                SettlementName = "Memphis",
                SettlementStatus = "City",
                IsOwnedByCity = true,
                ExploredRatio = 1f,
                TotalTileCount = 52,
                AdminCenterTileIndex = posTile,
                RoundHouseIndex = 2
            };
            string posTag = V065FollowupRenderFacts.FormatTerritoryStatusTag(positiveClaimed, width);
            Assert(posTag == " [Claimed,AdminCenter@(20,33),RoundHouse=#2]",
                $"Positive claimed AdminCenterTileIndex must preserve AdminCenter@(20,33), got '{posTag}'.");

            var positiveUnclaimedFlag = new TerritoryCompleteState
            {
                TerritoryIndex = 21,
                Claimed = null,
                OwnerEmpireIndex = null,
                AdminCenterTileIndex = width + 1 // (1,1)
            };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(positiveUnclaimedFlag, width) == " [AdminCenter@(1,1)]",
                "Positive AdminCenterTileIndex > 0 must remain emitted cleanly.");

            // (e) Fail-closed negative AdminCenterTileIndex and non-positive worldWidth omit AdminCenter@.
            var negativeAdmin = new TerritoryCompleteState
            {
                TerritoryIndex = 22,
                Claimed = true,
                OwnerEmpireIndex = 0,
                AdminCenterTileIndex = -1
            };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(negativeAdmin, width) == " [Claimed]",
                "AdminCenterTileIndex=-1 must omit AdminCenter@.");

            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(claimedOwnedOrigin, 0) == " [Claimed]" &&
                   V065FollowupRenderFacts.FormatTerritoryStatusTag(claimedOwnedOrigin, -4) == " [Claimed]" &&
                   V065FollowupRenderFacts.FormatTerritoryStatusTag(positiveClaimed, 0) == " [Claimed,RoundHouse=#2]" &&
                   V065FollowupRenderFacts.FormatTerritoryStatusTag(positiveClaimed, -1) == " [Claimed,RoundHouse=#2]",
                "Non-positive worldWidth must omit AdminCenter@ instead of fabricating width=1 coordinates.");

            // (f) End-to-end map_atlas, map_hex, and territories panel confirm genuine (0,0) and (20,33) preservation.
            var view = BuildBaseView(seat: 0, turn: 366, worldWidth: width, worldHeight: 43);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL,
                Name = "OriginCity",
                Status = "City",
                IsCapital = true,
                MainTerritoryIndex = 0,
                AttachedTerritoryIndices = new List<int> { 0 }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 802UL,
                Name = "Memphis",
                Status = "City",
                IsCapital = false,
                MainTerritoryIndex = 20,
                AttachedTerritoryIndices = new List<int> { 20 }
            });
            view.Map.ExploredTerritories.Add(claimedOwnedOrigin);
            view.Map.ExploredTerritories.Add(positiveClaimed);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 0,
                Column = 0,
                Row = 0,
                TerritoryIndex = 0,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Grassland",
                MovementType = "Ground",
                MovementCost = 1f,
                NodeFlags = "CanGoThrough, Stoppable",
                BaseFims = new FimsDto { Food = 2f }
            });

            string atlas = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
            Assert(atlas.Contains("Terr#0 `Originia`", StringComparison.Ordinal) &&
                   atlas.Contains("[Claimed,AdminCenter@(0,0)]", StringComparison.Ordinal) &&
                   atlas.Contains("Terr#20 `Kemet`", StringComparison.Ordinal) &&
                   atlas.Contains("[Claimed,AdminCenter@(20,33),RoundHouse=#2]", StringComparison.Ordinal),
                $"map_atlas must preserve genuine AdminCenter@(0,0) and AdminCenter@(20,33):\n{atlas}");

            string hexOrigin = LiveMapDatabase.ExecuteMapHex(view, 0, 0, null, null, radius: 1);
            Assert(hexOrigin.Contains("Terr#0 (Originia)", StringComparison.Ordinal) &&
                   hexOrigin.Contains("[Claimed,AdminCenter@(0,0)]", StringComparison.Ordinal),
                $"map_hex on claimed owned Terr#0 at tile 0 must preserve AdminCenter@(0,0):\n{hexOrigin}");

            string territoriesPanel = EnginePanelInspector.InspectPanel(view, "territories", null).Replace("\r\n", "\n");
            Assert(territoriesPanel.Contains("### Terr#0 Originia | cityId=801 (City) [Claimed,AdminCenter@(0,0)]", StringComparison.Ordinal) &&
                   territoriesPanel.Contains("### Terr#20 Kemet | cityId=802 (City) [Claimed,AdminCenter@(20,33),RoundHouse=#2]", StringComparison.Ordinal),
                $"territories panel must preserve genuine AdminCenter@(0,0) and AdminCenter@(20,33):\n{territoriesPanel}");
        });

        runTest("DeepR20C-3: Strict file hygiene (V065FollowupRenderFacts.Helpers.cs <= 250 with ZERO static fields, test <= 980, zero LocalEmpire/EffectMapper)", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.Helpers.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound20CUnclaimedAdminCenterSentinelTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 20C owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string helpersRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs"));
            Assert(!helpersRaw.Contains("static readonly", StringComparison.Ordinal) &&
                   helpersRaw.Contains("public static partial class V065FollowupRenderFacts", StringComparison.Ordinal) &&
                   !Regex.IsMatch(helpersRaw, @"(?m)^\s*(?:(?:public|private|internal|protected)\s+)?static\s+(?!partial\s+class\b)[^\r\n(]+;"),
                "V065FollowupRenderFacts.Helpers.cs must declare public static partial class V065FollowupRenderFacts with zero static fields.");
        });
    }
}
