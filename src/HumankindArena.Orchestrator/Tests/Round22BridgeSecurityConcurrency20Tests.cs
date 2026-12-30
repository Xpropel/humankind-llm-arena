using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 22 Track 1 (Bridge FoW Security, Concurrency/Lock-Ordering, Synchronous L1 ZeroRender,
/// Airport Diagnostics, BattlePinRetention &amp; ArmyCare) deterministic offline unit test suite.
/// Covers P0-C1, P0-C2, P1-C1, P1-C2, P1-C3, P2-C1, P2-B1, P0-A2, P0-A3, P1-A11, P1-A7, P1-B2, P1-B3, P2-B2.
/// </summary>
public static class Round22BridgeSecurityConcurrency20Tests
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
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    private static EmpireCompleteHumanView BuildR22View(
        int seat = 0, int turn = 45, int frame = 600, int width = 10, int height = 10, bool wrap = true)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "r22-game",
                LoadId = "r22-load",
                EmpireIndex = seat,
                EmpireGuid = (ulong)(1000 + seat),
                NumberOfMajorEmpires = 4,
                Turn = turn,
                SandboxFrame = frame,
                IsAlive = true,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = wrap
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6, CurrentEraName = "Contemporary" }
        };
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = false });
        view.Map.HexTilesIncluded = true;
        view.Map.TotalWorldTiles = width * height;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 1, OwnerEmpireIndex = seat, Claimed = true,
            SettlementGuid = 791UL, AdminCenterTileIndex = 22, TotalTileCount = 25
        });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 2, OwnerEmpireIndex = 1, Claimed = true,
            SettlementGuid = 891UL, AdminCenterTileIndex = 75, TotalTileCount = 12
        });
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 791UL, Name = "Cap", Status = "City", IsCapital = true,
            TileIndex = 22, Column = 2, Row = 2, MainTerritoryIndex = 1,
            AttachedTerritoryIndices = new List<int> { 1 },
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Extractor_Strategic", Category = "ExtensionDistrict", IsPositionable = true },
                new() { DefinitionName = "Extension_Base_Food", Category = "ExtensionDistrict", IsPositionable = true },
                new() { DefinitionName = "NationalProject_TestSite", Category = "ExtensionDistrict", IsPositionable = true }
            }
        });
        // Tiles 0..49 belong to territory 1 (0..24 LiveVisible, 25..49 ExploredFogged)
        for (int t = 0; t < 50; t++)
        {
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t, Column = t % width, Row = t / width,
                TerritoryIndex = 1,
                VisibilityState = t < 25 ? "LiveVisible" : "ExploredFogged"
            });
        }
        // Tiles 70..75 belong to territory 2 (LiveVisible; only 6 of 12 tiles visible -> NOT fully live-visible)
        for (int t = 70; t < 76; t++)
        {
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t, Column = t % width, Row = t / width,
                TerritoryIndex = 2, VisibilityState = "LiveVisible"
            });
        }
        return view;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R22-1 (P0-C1): district_failures Triple FoW Oracle closure (InvalidExtractor, ConstructionInProgressOnPosition, NationalProjectRadius*)", () =>
        {
            var view = BuildR22View();
            // Add a visible deposit ONLY on tile 12 (tile 13 has NO visible deposit -> unrevealed strategic oracle test)
            var hex12 = view.Map.ExploredHexTiles.First(h => h.TileIndex == 12);
            hex12.ResourceDepositIndex = 4;
            hex12.ResourceDepositName = "Resource_Copper";

            // (a) Oracle 1: InvalidExtractor rejected on tile without visible deposit; generic POI flag accepted; accepted when deposit IS visible
            var extReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_Extractor_Strategic", TileIndices = new List<int> { 13 }
            };
            var leakedExt = new NativeEmpireQueryResponse
            {
                Selection = extReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 600,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_Extractor_Strategic",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 13, Column = 3, Row = 1, CanPlace = false, FailureFlags = "InvalidExtractor" }
                    }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, extReq, leakedExt),
                "InvalidExtractor on tile without viewer-visible deposit must fail SafeResponse (unrevealed Oil/Uranium oracle).");

            leakedExt.DistrictFailures.Tiles[0].FailureFlags = "POIPrerequisiteAnyStrategicDeposit";
            Assert(EmpirePreviewChecks.SafeResponse(view, view, extReq, leakedExt),
                "Replaced generic POIPrerequisiteAnyStrategicDeposit on empty/unrevealed-deposit tile must pass SafeResponse.");

            extReq.TileIndices = new List<int> { 12 };
            leakedExt.DistrictFailures.Tiles[0] = new DistrictTileFailureDto
            {
                TileIndex = 12, Column = 2, Row = 1, CanPlace = false, FailureFlags = "InvalidExtractor"
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, extReq, leakedExt),
                "InvalidExtractor on tile WITH a viewer-visible deposit must pass SafeResponse.");

            // (b) Oracle 2: ConstructionInProgressOnPosition rejected without own or live-visible covering construction/project
            var conReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_Base_Food", TileIndices = new List<int> { 14 }
            };
            var conResp = new NativeEmpireQueryResponse
            {
                Selection = conReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 600,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_Base_Food",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 14, Column = 4, Row = 1, CanPlace = false, FailureFlags = "ConstructionInProgressOnPosition" }
                    }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, conReq, conResp),
                "ConstructionInProgressOnPosition without own or live-visible construction/project must fail SafeResponse.");

            // Hidden/fogged rival national project at tile 34 (ExploredFogged) with radius 3 does NOT authorize tile 14
            view.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                EmpireIndex = 1, IsOwnEmpire = false, CurrentTileIndex = 34, ExclusionRadius = 3
            });
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, conReq, conResp),
                "Fogged foreign NationalProject must NOT authorize ConstructionInProgressOnPosition.");

            // Live-visible foreign national project at tile 15 (LiveVisible, dist 1 <= radius 2) DOES authorize
            view.WondersAndProjects.NationalProjects[0].CurrentTileIndex = 15;
            view.WondersAndProjects.NationalProjects[0].ExclusionRadius = 2;
            Assert(EmpirePreviewChecks.SafeResponse(view, view, conReq, conResp),
                "Live-visible foreign NationalProject within ExclusionRadius must authorize ConstructionInProgressOnPosition.");
            view.WondersAndProjects.NationalProjects.Clear();

            // Own ConstructionQueue targeting tile 14 DOES authorize
            view.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto { DefinitionName = "Extension_Base_Food", TargetTileIndex = 14 });
            Assert(EmpirePreviewChecks.SafeResponse(view, view, conReq, conResp),
                "Own queued construction on tile must authorize ConstructionInProgressOnPosition.");
            view.Settlements[0].ConstructionQueue.Clear();

            // (c) Oracle 3: NationalProjectRadius* flags rejected when ANY tile in ExclusionRadius is fogged/unexplored
            // Center tile 22 has neighbors on row 3 (tiles 31/32/33) which are ExploredFogged!
            var natReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", SettlementGuid = 791UL,
                DefinitionName = "NationalProject_TestSite", TileIndices = new List<int> { 22 }
            };
            foreach (string natFlag in new[]
                     {
                         "NationalProjectRadiusOnOtherEmpire",
                         "NationalProjectRadiusDistrictInside",
                         "NationalProjectRadiusConstructionInside"
                     })
            {
                var natResp = new NativeEmpireQueryResponse
                {
                    Selection = natReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 600,
                    DistrictFailures = new DistrictPlacementFailuresPreviewDto
                    {
                        SettlementGuid = 791UL, DistrictName = "NationalProject_TestSite",
                        Tiles = new List<DistrictTileFailureDto>
                        {
                            new() { TileIndex = 22, Column = 2, Row = 2, CanPlace = false, FailureFlags = natFlag }
                        }
                    }
                };
                Assert(!EmpirePreviewChecks.SafeResponse(view, view, natReq, natResp),
                    $"{natFlag} must fail SafeResponse when any tile in ExclusionRadius is fogged/unexplored.");
            }

            // Center tile 12 has ALL radius-1 neighbors inside rows 0..2 (all LiveVisible: tiles 1,2,3,11,13,21,22,23) -> passes!
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                DefinitionName = "NationalProject_TestSite", Family = "NuclearTest", ExclusionRadius = 1
            });
            natReq.TileIndices = new List<int> { 12 };
            var okNatResp = new NativeEmpireQueryResponse
            {
                Selection = natReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 600,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "NationalProject_TestSite",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 12, Column = 2, Row = 1, CanPlace = false, FailureFlags = "NationalProjectRadiusOnOtherEmpire" }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, natReq, okNatResp),
                "NationalProjectRadiusOnOtherEmpire must pass when every tile in ExclusionRadius is LiveVisible.");

            // If ExclusionRadius = 2 on the family, row 3 (ExploredFogged) falls inside radius 2 of tile 12 -> rejected!
            view.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                Family = "NuclearTest", IsOwnEmpire = true, EmpireIndex = 0, ExclusionRadius = 2, CurrentTileIndex = 0
            });
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, natReq, okNatResp),
                "NationalProjectRadiusOnOtherEmpire must fail when ExclusionRadius=2 reaches fogged row 3.");

            // (d) Bridge source verification
            string root = FindRepoRoot();
            string extCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs");
            string dfCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.DistrictFailures.cs");
            Assert(extCode.Contains("DistrictPlacementFailureFlags.InvalidExtractor", StringComparison.Ordinal) &&
                   extCode.Contains("DistrictPlacementFailureFlags.ConstructionInProgressOnPosition", StringComparison.Ordinal) &&
                   extCode.Contains("NationalProjectRadiusOnOtherEmpire", StringComparison.Ordinal) &&
                   extCode.Contains("NationalProjectRadiusDistrictInside", StringComparison.Ordinal) &&
                   extCode.Contains("NationalProjectRadiusConstructionInside", StringComparison.Ordinal) &&
                   extCode.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) &&
                   dfCode.Contains("POIPrerequisiteAnyStrategicDeposit", StringComparison.Ordinal) &&
                   dfCode.Contains("POIPrerequisiteAnyLuxuryDeposit", StringComparison.Ordinal) &&
                   dfCode.Contains("ComputeEmpireWideConstructionRadius", StringComparison.Ordinal) &&
                   dfCode.Contains("WorldPosition.TryFillNeighboursInRadius", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews DistrictFailures must mask all three FoW oracles via IL-verified bindings.");
        });

        run("R22-2 (P0-C2): join_battle fog & undetected stealth army OccupiedPosition radar closure", () =>
        {
            var view = BuildR22View();
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL, OwnerEmpireIndex = 0, TileIndex = 11, Column = 1, Row = 1
            });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                IsFinished = false, BattleState = "ContenderRound"
            });

            // (a) Fogged tile (tile 30 = ExploredFogged) MUST fail SafeResponse
            var fogReq = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.JoinBattleKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", BattleGuid = 9001UL, ArmyGuid = 501UL, TileIndex = 30
            };
            var fogResp = new NativeCombatQueryResponse
            {
                Selection = fogReq, Succeeded = true, SandboxFrame = 600, RequestStatus = "Completed",
                JoinBattle = new JoinBattlePreviewDto
                {
                    BattleGuid = 9001UL, ArmyGuid = 501UL, TargetTileIndex = 30, FailureFlags = "None", CanJoin = true
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "join_battle preview on an ExploredFogged tile must fail SafeResponse.");

            // (b) Live-visible empty tile (tile 12) with unexplained OccupiedPosition (stealth radar!) MUST fail
            var liveReq = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.JoinBattleKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", BattleGuid = 9001UL, ArmyGuid = 501UL, TileIndex = 12
            };
            var stealthLeakResp = new NativeCombatQueryResponse
            {
                Selection = liveReq, Succeeded = true, SandboxFrame = 600, RequestStatus = "Completed",
                JoinBattle = new JoinBattlePreviewDto
                {
                    BattleGuid = 9001UL, ArmyGuid = 501UL, TargetTileIndex = 12,
                    FailureFlags = "OccupiedPosition", CanJoin = false
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, liveReq, stealthLeakResp),
                "Unexplained OccupiedPosition on empty live-visible tile must fail SafeResponse (stealth army radar).");

            // Stripped flags ("None") pass (0-bit indistinguishability)
            stealthLeakResp.JoinBattle.FailureFlags = "None";
            stealthLeakResp.JoinBattle.CanJoin = true;
            Assert(CombatPreviewChecks.SafeResponse(view, view, liveReq, stealthLeakResp),
                "Stripped join_battle preview on live-visible tile must pass SafeResponse.");

            // (c) OccupiedPosition explained by visible foreign army passes
            stealthLeakResp.JoinBattle.FailureFlags = "OccupiedPosition";
            stealthLeakResp.JoinBattle.CanJoin = false;
            view.Map.ExploredHexTiles.First(h => h.TileIndex == 12).VisibleArmyGuid = 7777UL;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7777UL, OwnerEmpireIndex = 1, TileIndex = 12, Column = 2, Row = 1
            });
            Assert(CombatPreviewChecks.SafeResponse(view, view, liveReq, stealthLeakResp),
                "OccupiedPosition explained by a visible foreign army must pass SafeResponse.");
            view.Map.ExploredHexTiles.First(h => h.TileIndex == 12).VisibleArmyGuid = 0UL;
            view.Military.VisibleForeignArmies.Clear();

            // (d) OccupiedPosition explained by live-visible fortified district passes
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new() { TileIndex = 12, IsOwnedByViewer = false, FortificationBonusDisplay = "4" }
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, liveReq, stealthLeakResp),
                "OccupiedPosition explained by a live-visible fortified district must pass SafeResponse.");

            // (e) Bridge source check
            string combatCode = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs");
            Assert(combatCode.Contains("!CombatPreviewChecks.VisibleTile(before, targetTile)", StringComparison.Ordinal) &&
                   combatCode.Contains("!game.IsPositionVisibleFor(targetTile, viewer)", StringComparison.Ordinal) &&
                   combatCode.Contains("BattleReinforcementFailureFlags.OccupiedPosition", StringComparison.Ordinal) &&
                   combatCode.Contains("CanExplainJoinBattleOccupiedPosition(", StringComparison.Ordinal),
                "InspectJoinBattlePreview must enforce live vision and strip unexplained OccupiedPosition.");
        });

        run("R22-3 (P1-C1): stealing_trade unappeared-resource boolean oracle closure", () =>
        {
            var view = BuildR22View();
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 501UL, OwnerEmpireIndex = 0, TileIndex = 12 });
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
            {
                AllocationVerified = true, StealerEmpireIndex = 0, TileIndex = 12, IsStealing = true
            });
            var req = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.StealingTradeKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", ArmyGuid = 501UL
            };
            var resp = new NativeCombatQueryResponse
            {
                Selection = req, Succeeded = true, SandboxFrame = 600, RequestStatus = "Completed",
                StealingTrade = new StealingTradeBreakdownPreviewDto
                {
                    StealingTradeInfoIndex = -1, ArmyGuid = 501UL, TileIndex = 12, IsStealing = true,
                    KnownEmpires = new List<StealingTradeEmpireBreakdownDto>
                    {
                        new()
                        {
                            EmpireIndex = 1, OverallResources = null, NumberOfDifferentResources = null,
                            Resources = new List<StealingTradeResourceDto>
                            {
                                new() { ResourceIndex = 1, ResourceName = "Copper", MaxTransit = 2 }
                            }
                        }
                    }
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, resp),
                "StealingTrade with null OverallResources/NumberOfDifferentResources (hidden-resource oracle) must fail.");

            // Empty Resources row (empire only trading unappeared Oil/Uranium) MUST fail
            resp.StealingTrade.KnownEmpires[0].OverallResources = 0;
            resp.StealingTrade.KnownEmpires[0].NumberOfDifferentResources = 0;
            resp.StealingTrade.KnownEmpires[0].Resources.Clear();
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, resp),
                "StealingTrade with empty visible Resources row must fail SafeResponse.");

            // Recomputed counts matching visible Resources pass
            resp.StealingTrade.KnownEmpires[0].Resources.Add(new StealingTradeResourceDto { ResourceIndex = 1, ResourceName = "Copper", MaxTransit = 2 });
            resp.StealingTrade.KnownEmpires[0].Resources.Add(new StealingTradeResourceDto { ResourceIndex = 2, ResourceName = "Iron", MaxTransit = 3 });
            resp.StealingTrade.KnownEmpires[0].OverallResources = 5;
            resp.StealingTrade.KnownEmpires[0].NumberOfDifferentResources = 2;
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, resp),
                "StealingTrade with counts recomputed strictly from visible resources must pass.");

            string extCode = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs");
            Assert(extCode.Contains("if (visibleCount == 0 || visibleOverall <= 0)", StringComparison.Ordinal) &&
                   extCode.Contains("OverallResources = visibleOverall", StringComparison.Ordinal) &&
                   extCode.Contains("NumberOfDifferentResources = visibleCount", StringComparison.Ordinal) &&
                   !extCode.Contains("filteredHiddenResource", StringComparison.Ordinal),
                "InspectStealingTradePreview must recompute counts strictly from HasAppeared resources and drop empty rows.");
        });

        run("R22-4 (P1-C2): TerritoryAirPatrols zero-enemy fog assertion & AdminCenterTileIndex oracle closure", () =>
        {
            var view = BuildR22View();
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8801UL, OwnerEmpireIndex = 0, TileIndex = 10, TerritoryIndex = 1,
                SquadronState = "Patrolling",
                Units = new List<UnitCompleteState> { new() { UnitGuid = 88011UL, IsPatrolling = true } }
            });
            // Territory 2 has AdminCenterTileIndex=75 (LiveVisible), but TotalTileCount=12 and only 6 tiles LiveVisible!
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 45, SandboxFrame = 600,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 2, OwnPatrollingUnitGuids = new List<ulong> { 88011UL }, ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1 }
                }
            };
            Assert(!LateMapVisibility.Scoped(view),
                "Zero-enemy fog assertion (ForeignPatrollingUnitCount=0 on partially fogged territory) must be rejected.");

            view.LateWarTelemetry.TerritoryAirPatrols[0].ForeignPatrollingUnitCount = null;
            view.LateWarTelemetry.TerritoryAirPatrols[0].PatrollingUnitCount = 1;
            Assert(!LateMapVisibility.Scoped(view),
                "Non-null PatrollingUnitCount on partially fogged territory without visibility proof must be rejected.");

            view.LateWarTelemetry.TerritoryAirPatrols[0].ForeignPatrollingUnitCount = 1;
            view.LateWarTelemetry.TerritoryAirPatrols[0].PatrollingUnitCount = 2;
            Assert(!LateMapVisibility.Scoped(view),
                "LiveVisible AdminCenterTileIndex alone on partially fogged territory must NOT authorize ForeignPatrollingUnitCount.");

            // Visible foreign squadron on live-visible tile 72 authorizes non-zero foreign count, but NOT zero-enemy assertion
            view.Military.VisibleForeignSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9901UL, OwnerEmpireIndex = 1, TileIndex = 72, TerritoryIndex = 2, UnitCount = 1, SquadronState = "Patrolling"
            });
            Assert(LateMapVisibility.Scoped(view),
                "Visible foreign patrolling squadron on LiveVisible tile must authorize non-zero ForeignPatrollingUnitCount.");
            view.LateWarTelemetry.TerritoryAirPatrols[0].ForeignPatrollingUnitCount = 0;
            view.LateWarTelemetry.TerritoryAirPatrols[0].PatrollingUnitCount = 1;
            Assert(!LateMapVisibility.Scoped(view),
                "Zero-enemy assertion on partially fogged territory must fail even if another foreign squadron is visible.");
            view.Military.VisibleForeignSquadrons.Clear();

            // Territory 1 has TotalTileCount=25 and all 25 tiles (0..24) LiveVisible -> zero-enemy assertion PASSES
            view.Map.ExploredHexTiles.RemoveAll(h => h.TerritoryIndex == 1 && h.TileIndex >= 25);
            view.LateWarTelemetry.TerritoryAirPatrols[0] = new TerritoryAirPatrolDto
            {
                TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 88011UL },
                ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1
            };
            Assert(LateMapVisibility.Scoped(view),
                "Fully live-visible territory may assert ForeignPatrollingUnitCount=0.");
        });

        run("R22-5 (P1-C3, P2-B1, P2-C1): Nuclear CannotNuclearStrikeSameTarget anti-leak, NoTargetOnTile & SharedUnits Safe guard", () =>
        {
            var view = BuildR22View();
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8801UL, OwnerEmpireIndex = 0, TileIndex = 10, TerritoryIndex = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 88011UL } }
            });
            var req = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.NuclearReadinessKind, Viewer = 0, Turn = 45,
                GameId = "r22-game", LoadId = "r22-load", SquadronGuid = 8801UL, TileIndex = 12
            };

            // (a) CannotNuclearStrikeSameTarget without matching ActiveNuclearStrikes MUST fail
            var leakResp = new NativeCombatQueryResponse
            {
                Selection = req, Succeeded = true, SandboxFrame = 600, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 12, TargetColumn = 2, TargetRow = 1,
                    TargetExists = true, TargetFailureFlags = "CannotNuclearStrikeSameTarget",
                    CanStrikeTarget = false, WillDeclareWar = false
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, leakResp),
                "CannotNuclearStrikeSameTarget without own or exposed strike in ActiveNuclearStrikes must fail SafeResponse.");

            // With own strike in ActiveNuclearStrikes targeting tile 12 -> passes
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 0, TargetEmpireIndex = 1, TargetTileIndex = 12, Radius = 2
            });
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, leakResp),
                "CannotNuclearStrikeSameTarget with own strike targeting tile 12 must pass SafeResponse.");

            // (b) TargetExists == false MUST carry TargetFailureFlags="NoTargetOnTile" and CanStrikeTarget=false
            var noTargetResp = new NativeCombatQueryResponse
            {
                Selection = req, Succeeded = true, SandboxFrame = 600, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 12, TargetColumn = 2, TargetRow = 1,
                    TargetExists = false, TargetFailureFlags = "NoTargetOnTile",
                    CanStrikeTarget = false, WillDeclareWar = null
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, noTargetResp),
                "TargetExists=false with TargetFailureFlags=NoTargetOnTile and CanStrikeTarget=false must pass SafeResponse.");
            noTargetResp.NuclearReadiness.TargetFailureFlags = null;
            noTargetResp.NuclearReadiness.CanStrikeTarget = null;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, noTargetResp),
                "TargetExists=false with null TargetFailureFlags/CanStrikeTarget must fail SafeResponse.");

            // (c) Bridge source verification for Nuclear & WarDiplomacyDetails SharedUnits
            string root = FindRepoRoot();
            string nukeCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Nuclear.cs");
            string dipCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "WarDiplomacyDetails.cs");
            Assert(nukeCode.Contains("SquadronActionFailureFlags.CannotNuclearStrikeSameTarget", StringComparison.Ordinal) &&
                   nukeCode.Contains("CombatPreviewChecks.HasKnownNuclearStrikeOnTile(before, tile)", StringComparison.Ordinal) &&
                   nukeCode.Contains("ResolveNuclearTargetStatus(", StringComparison.Ordinal) &&
                   nukeCode.Contains("return \"NoTargetOnTile\";", StringComparison.Ordinal) &&
                   nukeCode.Contains("canStrikeTarget = false;", StringComparison.Ordinal),
                "CombatAndAirPreviews.Nuclear.cs must strip hidden CannotNuclearStrikeSameTarget and emit NoTargetOnTile.");
            int sharedIdx = dipCode.IndexOf("InspectSharedUnitsDetails(", StringComparison.Ordinal);
            Assert(sharedIdx > 0, "InspectSharedUnitsDetails not found.");
            string sharedBody = dipCode.Substring(sharedIdx);
            Assert(sharedBody.Contains("WarDiplomacyDetailChecks.Safe(before, q, response)", StringComparison.Ordinal) &&
                   sharedBody.Contains("WarDiplomacyDetailChecks.Safe(after, q, response)", StringComparison.Ordinal),
                "InspectSharedUnitsDetails must validate response with WarDiplomacyDetailChecks.Safe on both before and after.");
        });

        run("R22-6 (P0-A2, P0-A3, P1-A11): Bridge concurrency, main-thread inline guard, monotonic UTC, frame-pinned cache & lock ordering", () =>
        {
            string root = FindRepoRoot();
            string mtw = ReadCode(root, "src", "HumankindLLMBridge", "MainThreadWork.cs");
            string plugin = ReadCode(root, "src", "HumankindLLMBridge", "Plugin.cs");
            string sync = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            string syncSingle = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.SingleSeat.cs");
            string core = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs");
            string meta = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs");
            string bScope = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "BattleScopeExtraction.cs");
            string rules = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs");
            string barrier = ReadCode(root, "src", "HumankindLLMBridge", "LlmTurnBarrierController.cs");
            string tactical = ReadCode(root, "src", "HumankindLLMBridge", "TacticalControl.cs");
            string prep = ReadCode(root, "src", "HumankindLLMBridge", "ScenarioPreparation.cs");

            // MainThreadWork + Plugin
            Assert(mtw.Contains("RegisterMainThread()", StringComparison.Ordinal) &&
                   mtw.Contains("_mainThreadId", StringComparison.Ordinal) &&
                   mtw.Contains("if (_insideDispatchedWork || IsOnMainThread)", StringComparison.Ordinal) &&
                   plugin.Contains("MainThreadWork.RegisterMainThread();", StringComparison.Ordinal),
                "MainThreadWork must capture _mainThreadId in Plugin.Awake and execute inline on the main thread.");

            // Frame-pinned fresh=false cache hit
            int playerIdx = sync.IndexOf("internal static PlayerObservation Player(", StringComparison.Ordinal);
            int playerEnd = sync.IndexOf("private static int? ReadLiveSandboxFrame()", playerIdx, StringComparison.Ordinal);
            string playerBody = sync.Substring(playerIdx, playerEnd - playerIdx);
            Assert(playerBody.Contains("cached.View.Meta.Turn == liveGame.Turn", StringComparison.Ordinal) &&
                   playerBody.Contains("cached.View.Meta.SandboxFrame == liveGame.SandboxFrame", StringComparison.Ordinal),
                "SnapshotSyncHook.Player(fresh: false) must require SandboxFrame equality in addition to Turn.");

            // Strictly monotonic CapturedAtUtc across all producers
            Assert(sync.Contains("internal static DateTimeOffset NextCapturedAtUtc()", StringComparison.Ordinal) &&
                   sync.Contains("Interlocked.CompareExchange(ref _lastCapturedUtcTicks", StringComparison.Ordinal) &&
                   !sync.Contains("CapturedAtUtc = DateTimeOffset.UtcNow", StringComparison.Ordinal) &&
                   !syncSingle.Contains("DateTimeOffset.UtcNow", StringComparison.Ordinal) &&
                   core.Contains("SnapshotSyncHook.NextCapturedAtUtc()", StringComparison.Ordinal) &&
                   meta.Contains("SnapshotSyncHook.NextCapturedAtUtc()", StringComparison.Ordinal) &&
                   bScope.Contains("SnapshotSyncHook.NextCapturedAtUtc()", StringComparison.Ordinal),
                "All snapshot captures must stamp strictly monotonic CapturedAtUtc via SnapshotSyncHook.NextCapturedAtUtc().");

            // ClearLocked must NOT invoke secondary resets or SessionCleared inside RefreshGate
            int clearIdx = sync.IndexOf("private static void ClearLocked()", StringComparison.Ordinal);
            int flushIdx = sync.IndexOf("private static void FlushDeferredSessionResets(", clearIdx, StringComparison.Ordinal);
            int invIdx = sync.IndexOf("internal static void InvalidateCache()", flushIdx, StringComparison.Ordinal);
            string clearOnly = sync.Substring(clearIdx, flushIdx - clearIdx);
            string flushBody = sync.Substring(flushIdx, invIdx - flushIdx);
            Assert(!clearOnly.Contains("SessionCleared", StringComparison.Ordinal) &&
                   !clearOnly.Contains(".Reset()", StringComparison.Ordinal) &&
                   !clearOnly.Contains("ResetSlowSections()", StringComparison.Ordinal) &&
                   clearOnly.Contains("Interlocked.Exchange(ref _pendingSessionResets, 1);", StringComparison.Ordinal) &&
                   flushBody.Contains("MatchRulesExtractor.Reset()", StringComparison.Ordinal) &&
                   flushBody.Contains("SessionCleared?.Invoke()", StringComparison.Ordinal) &&
                   flushBody.Contains("IsOnSandboxSyncThread || _extracting != null", StringComparison.Ordinal),
                "ClearLocked must defer SessionCleared and secondary cache resets outside RefreshGate and AiApiMutex.");

            // MatchRulesExtractor subscribes Reset to SessionCleared and never nests CacheLock -> RefreshGate
            Assert(rules.Contains("SnapshotSyncHook.SessionCleared += Reset;", StringComparison.Ordinal) &&
                   rules.Contains("internal static void Reset()", StringComparison.Ordinal) &&
                   rules.Contains("_cachedSnapshot = null;", StringComparison.Ordinal) &&
                   !Regex.IsMatch(rules, @"lock\s*\(\s*CacheLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey"),
                "MatchRulesExtractor must subscribe Reset() to SessionCleared and avoid nesting CacheLock -> RefreshGate.");

            // LlmTurnBarrierController, TacticalControl, ScenarioPreparation never read SnapshotSyncHook.CacheKey inside BarrierLock
            Assert(barrier.Contains("private static void SyncTurnLocked(string gameId)", StringComparison.Ordinal) &&
                   !barrier.Contains("SyncTurnLocked()", StringComparison.Ordinal) &&
                   !Regex.IsMatch(barrier, @"lock\s*\(\s*BarrierLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey") &&
                   !Regex.IsMatch(tactical, @"lock\s*\(\s*BarrierLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey") &&
                   !Regex.IsMatch(prep, @"lock\s*\(\s*BarrierLock\s*\)\s*\{[^}]*SnapshotSyncHook\.CacheKey"),
                "LlmTurnBarrierController/TacticalControl/ScenarioPreparation must read SnapshotSyncHook.CacheKey BEFORE BarrierLock.");
        });

        run("R22-7 (P1-A7): ZeroRender synchronous L1 pool upgrades across Farmer, CompetitiveDeeds, BattlePreview, Ownership & Collectibles", () =>
        {
            string root = FindRepoRoot();
            string farmer = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "AffinityTargets.Farmer.cs");
            string deeds = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "CompetitiveDeedFacts.cs");
            string bp = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.cs");
            string bpL1 = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.L1Lookup.cs");
            string own = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutor.Ownership.cs");
            string mapExt = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs");
            string core = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs");

            Assert(!farmer.Contains("PresentationData", StringComparison.Ordinal) &&
                   farmer.Contains("WorldL1Pools.TryGetSettlementInfo", StringComparison.Ordinal),
                "AffinityTargets.Farmer.cs must remove 1Hz PresentationData hard-gate and use synchronous L1 checks.");

            int aiDeedIdx = deeds.IndexOf("game.CompetitiveDeedInfo.Data", StringComparison.Ordinal);
            int uiDeedIdx = deeds.IndexOf("Snapshots.FameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(aiDeedIdx > 0 && uiDeedIdx > aiDeedIdx,
                "CompetitiveDeedFacts.cs must prefer synchronous AISnapshots.Game.CompetitiveDeedInfo BEFORE FameSnapshot.PresentationData.");

            Assert(bp.Contains("TryPopulateL1Lookup(", StringComparison.Ordinal) &&
                   bpL1.Contains("MilitaryL1Pools.TryGetDistrictInfoMapAndPool(", StringComparison.Ordinal) &&
                   bpL1.Contains("MilitaryL1Pools.TryGetArmyInfoPool(", StringComparison.Ordinal),
                "BattlePreviewOrders must prefer MilitaryL1Pools primary with PresentationData fallback.");

            int ownL1Idx = own.IndexOf("MilitaryL1Pools.TryGetSquadronInfoPool(", StringComparison.Ordinal);
            int ownUiIdx = own.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(ownL1Idx > 0 && ownUiIdx > ownL1Idx,
                "OrderExecutor.Ownership.TryMatchOwnSquadronSelectionFromSnapshots must prefer MilitaryL1Pools primary.");

            Assert(mapExt.Contains("BuildCollectibleIndexByTile(\n", StringComparison.Ordinal) ||
                   mapExt.Contains("BuildCollectibleIndexByTile(\r\n", StringComparison.Ordinal) ||
                   mapExt.Contains("BuildCollectibleIndexByTile(null,", StringComparison.Ordinal),
                "MapAndSettlementExtractor must not eagerly pass PresentationData into BuildCollectibleIndexByTile.");
            int godColL1 = core.IndexOf("WorldL1Pools.TryGetCollectibleInfoPool(", StringComparison.Ordinal);
            int godColUi = core.IndexOf("uiCollectibleData.CollectibleInfo", StringComparison.Ordinal);
            Assert(godColL1 > 0 && godColUi > godColL1,
                "StateExtractorCore.BuildGodView must prefer synchronous L1 World.CollectibleInfo before PresentationData.");
        });

        run("R22-8 (P1-B2, P1-B3, P2-B2): BattlePinRetention un-ready clear, Airport destination diagnostics + HasAirport DTO, and ArmyCare UpgradeCostExact", () =>
        {
            // (a) DistrictCombatDetailDto.HasAirport defaults to null and Foreign PublicDistrictCard contract
            var emptyDist = new DistrictCombatDetailDto();
            Assert(emptyDist.HasAirport == null, "DistrictCombatDetailDto.HasAirport must default strictly to null.");
            var foreignAirport = new DistrictCombatDetailDto { IsOwnedByViewer = false, HasAirport = true };
            Assert(LateMapVisibility.PublicDistrictCard(foreignAirport),
                "Live-visible foreign airport district card with HasAirport=true must pass PublicDistrictCard.");
            var badForeignAirport = new DistrictCombatDetailDto { IsOwnedByViewer = false, HasAirport = false };
            Assert(!LateMapVisibility.PublicDistrictCard(badForeignAirport),
                "Foreign district card must never emit HasAirport=false.");

            // (b) Source checks
            string root = FindRepoRoot();
            string pin = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "BattlePinRetention.cs");
            string fieldDiag = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.Field.cs");
            string lateWar = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs");
            string foreignDist = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.ForeignDistrict.cs");
            string care = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.ArmyCare.cs");

            Assert(pin.Contains("ClearWatermark(scope, turn, seat);", StringComparison.Ordinal) &&
                   pin.Contains("table.ReadyWatermarks.Remove(", StringComparison.Ordinal),
                "BattlePinRetention.ReadyWatermarkPatch.Postfix must clear ReadyWatermarks[key] when ready == false.");

            Assert(fieldDiag.Contains("GetDestinationAirportFailureFlags", StringComparison.Ordinal) &&
                   fieldDiag.Contains("ReadDestinationAirportFailures(", StringComparison.Ordinal) &&
                   fieldDiag.Contains("Visible(seat, order.DestinationTileIndex)", StringComparison.Ordinal) &&
                   fieldDiag.Contains("is AirportDefinition", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Field.cs must wire FoW-gated DepartmentOfTransportation.GetDestinationAirportFailureFlags into use_airport.");

            Assert(lateWar.Contains("HasAirport = hasAirport", StringComparison.Ordinal) &&
                   lateWar.Contains("hasAirport == true", StringComparison.Ordinal) &&
                   foreignDist.Contains("AirportDefinition", StringComparison.Ordinal) &&
                   foreignDist.Contains("row.HasAirport=true;", StringComparison.Ordinal),
                "LateWarTelemetryExtractor must populate HasAirport from AirportDefinition for own and live-visible foreign districts.");

            Assert(care.Contains("u.UpgradeCost=null;", StringComparison.Ordinal) &&
                   care.Contains("u.UpgradeCostExact=null;", StringComparison.Ordinal),
                "SandboxAccess.ArmyCare.cs must clear UpgradeCostExact alongside UpgradeCost on definition mismatch.");
        });

        run("R22-9 (Hygiene): Strict C# 7.3 net472/netstandard2.0, file line caps & zero forbidden symbols across all Track 1 files", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int Cap)[]
            {
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.DistrictFailures.cs", 980),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.DistrictFailures.cs", 980),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 980),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 980),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs", 980),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs", 980),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs", 980),
                ("src/PlayerScope/BridgeGuard/LateMapVisibility.cs", 980),
                ("src/PlayerScope/BridgeGuard/LateMapVisibility.Districts.cs", 980),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.ForeignDistrict.cs", 980),
                ("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs", 980),
                ("src/HumankindLLMBridge/MainThreadWork.cs", 980),
                ("src/HumankindLLMBridge/Plugin.cs", 980),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 980),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 980),
                ("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 980),
                ("src/HumankindLLMBridge/Extractors/BattleScopeExtraction.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs", 980),
                ("src/HumankindLLMBridge/LlmTurnBarrierController.cs", 980),
                ("src/HumankindLLMBridge/TacticalControl.cs", 980),
                ("src/HumankindLLMBridge/ScenarioPreparation.cs", 980),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.Farmer.cs", 980),
                ("src/HumankindLLMBridge/Extractors/CompetitiveDeedFacts.cs", 980),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.L1Lookup.cs", 980),
                ("src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 980),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 980),
                ("src/HumankindLLMBridge/Extractors/BattlePinRetention.cs", 980),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs", 980),
                ("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs", 980),
                ("src/HumankindArena.Contracts/LateWarTelemetryModels.cs", 980)
            };

            foreach (var (rel, cap) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
                string code = StripComments(File.ReadAllText(full));
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
                Assert(!code.Contains("LocalEmpireInfo", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bLocalEmpire\b"),
                    $"{rel} must never reference Amplitude LocalEmpire/LocalEmpireInfo.");
                if (rel != "src/HumankindLLMBridge/SnapshotSyncHook.cs" &&
                    rel != "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs")
                {
                    Assert(!code.Contains("LocalEmpireIndex", StringComparison.Ordinal), $"{rel} must never reference LocalEmpireIndex.");
                }
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[\w.]+;", RegexOptions.Multiline),
                    $"{rel} must obey strict C# 7.3 syntax.");
            }
            int testLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round22BridgeSecurityConcurrency20Tests.cs")).Length;
            Assert(testLines <= 980, $"Round22BridgeSecurityConcurrency20Tests.cs has {testLines} lines (cap 980).");
        });
    }
}
