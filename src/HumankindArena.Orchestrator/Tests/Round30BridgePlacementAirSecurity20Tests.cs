using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 30 Track 1 (Authoritative Native Placement, Air/Missile Squadron Metadata,
/// FoW Radius Oracle Closure, Unmet Ransack Morale Redaction, Zero-Oracle Foreign Anti-Air,
/// &amp; MainThreadWork / PlayerBattleInput Concurrency Hardening) offline unit test suite.
/// </summary>
public static class Round30BridgePlacementAirSecurity20Tests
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

    private static EmpireCompleteHumanView BuildBaseView(
        int seat = 0,
        int frame = 400,
        string bridgeVersion = "0.6.20",
        int width = 10,
        int height = 6)
    {
        var baseFims = new FimsDto { Food = 2f, Industry = 3f, Money = 1f, Science = 0f, Influence = 0f, Faith = 0f };
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                EmpireGuid = 100UL + (ulong)seat,
                IsAlive = true,
                GameId = "r30-game",
                LoadId = "r30-load",
                Turn = 120,
                SandboxFrame = frame,
                BridgeVersion = bridgeVersion,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = true,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = seat == 0 },
                    new() { EmpireIndex = 1, IsSelf = seat == 1 }
                }
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentEraName = "Contemporary" },
            Map = new MapVisionState
            {
                TotalWorldTiles = width * height,
                HexTilesIncluded = true,
                RawTileYieldsFilteredInBridge = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 1,
                        OwnerEmpireIndex = seat,
                        SettlementGuid = 5001UL,
                        SettlementCenterTileIndex = 11,
                        AdminCenterTileIndex = 11,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City",
                        TotalTileCount = 3
                    },
                    new()
                    {
                        TerritoryIndex = 2,
                        OwnerEmpireIndex = 1,
                        SettlementGuid = 7001UL,
                        SettlementCenterTileIndex = 15,
                        AdminCenterTileIndex = 15,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City",
                        TotalTileCount = 2
                    },
                    new()
                    {
                        TerritoryIndex = 3,
                        OwnerEmpireIndex = 1,
                        SettlementGuid = 7001UL,
                        SettlementCenterTileIndex = 15,
                        AdminCenterTileIndex = 25,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City",
                        TotalTileCount = 2
                    },
                    new()
                    {
                        TerritoryIndex = 4,
                        OwnerEmpireIndex = null,
                        Claimed = true,
                        IsOwnedByCity = true,
                        TotalTileCount = 1
                    },
                    new()
                    {
                        TerritoryIndex = 5,
                        OwnerEmpireIndex = null,
                        Claimed = false,
                        TotalTileCount = 1
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible", BaseFims = baseFims },
                    new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible", BaseFims = baseFims },
                    new() { TileIndex = 13, Column = 3, Row = 1, TerritoryIndex = 1, VisibilityState = "ExploredFogged", BaseFims = baseFims },
                    new() { TileIndex = 15, Column = 5, Row = 1, TerritoryIndex = 2, VisibilityState = "LiveVisible", DistrictName = "District_CityCenter", VisibleDistrictGuid = 7101UL },
                    new() { TileIndex = 16, Column = 6, Row = 1, TerritoryIndex = 2, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 25, Column = 5, Row = 2, TerritoryIndex = 3, VisibilityState = "LiveVisible", DistrictName = "District_AdminCenter", VisibleDistrictGuid = 7102UL },
                    new() { TileIndex = 26, Column = 6, Row = 2, TerritoryIndex = 3, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 34, Column = 4, Row = 3, TerritoryIndex = 4, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 35, Column = 5, Row = 3, TerritoryIndex = 5, VisibilityState = "LiveVisible" }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 5001UL,
                    Name = "Capital",
                    Status = "City",
                    TileIndex = 11,
                    MainTerritoryIndex = 1,
                    AttachedTerritoryIndices = new List<int>(),
                    AvailableConstructions = new List<AvailableConstructionDto>(),
                    DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>()
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 6001UL,
                        OwnerEmpireIndex = seat,
                        TileIndex = 12,
                        UnitsTotalCount = 1,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 6101UL, DefinitionName = "Unit_Infantry" }
                        }
                    }
                },
                OwnSquadrons = new List<SquadronCompleteState>(),
                VisibleForeignArmies = new List<ArmyCompleteState>(),
                VisibleForeignSquadrons = new List<SquadronCompleteState>()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>(),
                KnownMinorFactions = new List<MinorFactionRelationDto>()
            },
            UnavailableSections = new List<string>()
        };
        return view;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R30-1 (P0-2): Native placement extractor invokes L1 ConstructibleHelper on sync thread and preserves HasSafeCityPlacements 0.6.20 contract", () =>
        {
            string root = FindRepoRoot();
            string nativePlacement = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.NativePlacement.cs");
            string legalityFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.cs");

            // 1. Source invariants for L1 ConstructibleHelper authoritative placement
            Assert(legalityFacts.Contains("if (TryPopulateNativeValidPlacementTiles(acDto, ac, settlement, viewer, worldSnap))", StringComparison.Ordinal) &&
                   legalityFacts.Contains("if (placementSnap == null) return;", StringComparison.Ordinal) &&
                   legalityFacts.Contains("VisitPlacementSnapshot(", StringComparison.Ordinal),
                "P0-2: PopulateValidPlacementTiles must run TryPopulateNativeValidPlacementTiles first and keep VisitPlacementSnapshot only as fallback.");

            Assert(nativePlacement.Contains("SandboxAccess.TryGetRawSimulationEntityObject(settlementGuid)", StringComparison.Ordinal) &&
                   nativePlacement.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   nativePlacement.Contains("\"FillValidPositionFor\"", StringComparison.Ordinal) &&
                   nativePlacement.Contains("MiFillValidPositionForNp.Invoke(null, new object[] { extDef, simSettlement, tileArea })", StringComparison.Ordinal) &&
                   nativePlacement.Contains("\"CheckPrerequisite\"", StringComparison.Ordinal) &&
                   nativePlacement.Contains("new object[] { (ConstructibleActionDefinition)terraDef, simSettlement, tile, -1 }", StringComparison.Ordinal) &&
                   nativePlacement.Contains("SimConstructionFailureFlags.None", StringComparison.Ordinal) &&
                   nativePlacement.Contains("acDto.ValidPlacementTilesLimit = null;", StringComparison.Ordinal) &&
                   nativePlacement.Contains("acDto.ValidPlacementTilesTotalCount = acDto.ValidPlacementTiles.Count;", StringComparison.Ordinal) &&
                   nativePlacement.Contains("acDto.ValidPlacementTilesTruncated = false;", StringComparison.Ordinal) &&
                   nativePlacement.Contains("acDto.ValidPlacementTileOrder = \"EngineTerritoryOrder\";", StringComparison.Ordinal) &&
                   !nativePlacement.Contains("IsAIBrainActivated", StringComparison.Ordinal),
                "P0-2: SettlementLegalityFacts.NativePlacement.cs must resolve live Simulation.Settlement on sync thread, call FillValidPositionFor + Terraformation CheckPrerequisite(-1), preserve EngineTerritoryOrder & 0.6.20 contract, and have zero IsAIBrainActivated gating.");

            // 2. Behavioral verification against PlayerViewBoundary.HasSafeCityPlacements (0.6.20)
            var view = BuildBaseView();
            var matchingFims = new FimsDto { Food = 2f, Industry = 3f, Money = 1f, Science = 0f, Influence = 0f, Faith = 0f };
            var ac = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Industry",
                Category = "District",
                ValidPlacementTilesLimit = null,
                ValidPlacementTilesTotalCount = 2,
                ValidPlacementTilesTruncated = false,
                ValidPlacementTileOrder = "EngineTerritoryOrder",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 1, RawTileFims = matchingFims },
                    new() { TileIndex = 13, Column = 3, Row = 1, TerritoryIndex = 1, RawTileFims = matchingFims }
                }
            };
            var terra = new AvailableConstructionDto
            {
                DefinitionName = "Terraformation_PlantForest",
                Category = "Action",
                ValidPlacementTilesLimit = null,
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTilesTruncated = false,
                ValidPlacementTileOrder = "EngineTerritoryOrder",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 1, RawTileFims = matchingFims }
                }
            };
            var emptyValid = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Harbor",
                Category = "District",
                ValidPlacementTilesLimit = null,
                ValidPlacementTilesTotalCount = 0,
                ValidPlacementTilesTruncated = false,
                ValidPlacementTileOrder = "EngineTerritoryOrder",
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>()
            };
            view.Settlements[0].AvailableConstructions.Add(ac);
            view.Settlements[0].AvailableConstructions.Add(terra);
            view.Settlements[0].AvailableConstructions.Add(emptyValid);

            Assert(PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Valid EngineTerritoryOrder placements (including Terraformation & empty list) must pass HasSafeCityPlacements.");

            // Boundary / anti-regression counterexamples
            ac.ValidPlacementTilesLimit = 10;
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Non-null ValidPlacementTilesLimit on 0.6.20 must be rejected.");
            ac.ValidPlacementTilesLimit = null;

            ac.ValidPlacementTilesTruncated = true;
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: ValidPlacementTilesTruncated=true on 0.6.20 must be rejected.");
            ac.ValidPlacementTilesTruncated = false;

            ac.ValidPlacementTileOrder = "FimsDescending";
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Non-EngineTerritoryOrder ValidPlacementTileOrder on 0.6.20 must be rejected.");
            ac.ValidPlacementTileOrder = "EngineTerritoryOrder";

            ac.ValidPlacementTilesTotalCount = 3;
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Mismatched ValidPlacementTilesTotalCount != ValidPlacementTiles.Count must be rejected.");
            ac.ValidPlacementTilesTotalCount = 2;

            ac.ValidPlacementTiles[0].RawTileFims = new FimsDto { Food = 99f };
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Mismatched RawTileFims != hex.BaseFims must be rejected.");
            ac.ValidPlacementTiles[0].RawTileFims = matchingFims;

            ac.ValidPlacementTiles[0].TileIndex = 15; // foreign city tile!
            Assert(!PlayerViewBoundary.HasSafeCityPlacements(view),
                "P0-2: Foreign tile outside settlement territories must be rejected.");
        });

        run("R30-2 (P0-2): NationalProject native placement enforces live radius + strict FoW live-visibility BEFORE CheckRadius", () =>
        {
            string root = FindRepoRoot();
            string nativePlacement = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.NativePlacement.cs");

            int helperStart = nativePlacement.IndexOf("internal static bool HasUnseenTileInPlacementRadius(", StringComparison.Ordinal);
            int helperEnd = nativePlacement.IndexOf("private static bool TryPopulateNativeValidPlacementTiles(", helperStart, StringComparison.Ordinal);
            Assert(helperStart > 0 && helperEnd > helperStart, "HasUnseenTileInPlacementRadius bounds not found.");
            string helperBody = nativePlacement.Substring(helperStart, helperEnd - helperStart);

            int centerVisIdx = helperBody.IndexOf("!game.IsPositionVisibleFor(centerTile, viewer)", StringComparison.Ordinal);
            int radZeroIdx = helperBody.IndexOf("if (exclusionRadius <= 0)", StringComparison.Ordinal);
            Assert(centerVisIdx > 0 && radZeroIdx > centerVisIdx &&
                   helperBody.Contains("!game.IsPositionExploredFor(centerTile, viewer)", StringComparison.Ordinal) &&
                   helperBody.Contains("WorldPosition.TryFillNeighboursInRadius(centerTile, exclusionRadius, ref radiusBuf, ref radiusCount)", StringComparison.Ordinal) &&
                   helperBody.Contains("!game.IsPositionExploredFor(nTile, viewer)", StringComparison.Ordinal) &&
                   helperBody.Contains("!game.IsPositionVisibleFor(nTile, viewer)", StringComparison.Ordinal),
                "P0-2: HasUnseenTileInPlacementRadius must require BOTH explored AND live-visible on center and every radius tile (checking center BEFORE exclusionRadius <= 0).");

            int evalStart = nativePlacement.IndexOf("var natDef = extDef as NationalProjectDefinition;", StringComparison.Ordinal);
            int evalEnd = nativePlacement.IndexOf("else if (terraDef != null)", evalStart, StringComparison.Ordinal);
            Assert(evalStart > 0 && evalEnd > evalStart, "NationalProject evaluation block not found.");
            string natBody = nativePlacement.Substring(evalStart, evalEnd - evalStart);

            int unseenGuardIdx = natBody.IndexOf("HasUnseenTileInPlacementRadius(viewer.EmpireIndex, tile, radius, game, worldSnap, ref radiusBuf)", StringComparison.Ordinal);
            int checkRadIdx = natBody.IndexOf("MiCheckRadiusNp.Invoke(null, radiusArgs)", StringComparison.Ordinal);
            Assert(unseenGuardIdx > 0 && checkRadIdx > unseenGuardIdx &&
                   natBody.Contains("ResolveLiveNationalProjectRadius(natDef, viewer.EmpireIndex)", StringComparison.Ordinal) &&
                   natBody.Contains("if (!resolvedRadius.HasValue)", StringComparison.Ordinal) &&
                   natBody.Contains("return NativePlacementResult.Incomplete();", StringComparison.Ordinal) &&
                   natBody.Contains("if (!ok || flags != DistrictPlacementFailureFlags.None)", StringComparison.Ordinal),
                "P0-2: NationalProject placement must compute live radius, fail-closed if unresolved, gate unseen/fogged radius tiles BEFORE CheckRadius, and require BOTH CheckRadius==true AND DistrictPlacementFailureFlags.None.");

            Assert(nativePlacement.Contains("EvaluateNationalProjectExclusionRadiusL1(natDef, viewerEmpireIndex)", StringComparison.Ordinal) &&
                   nativePlacement.Contains("MiComputeEmpireWideConstructionRadiusNp.Invoke(null, new object[] { natDef, viewerEmpireIndex })", StringComparison.Ordinal),
                "P0-2: ResolveLiveNationalProjectRadius must prefer synchronous L1 radius with SimulationEvaluator.ComputeEmpireWideConstructionRadius fallback.");
        });

        run("R30-3 (P0-3): SquadronCompleteState new own-only fields default null, round-trip JSON, and are strictly redacted by ForeignArmyDesensitizer", () =>
        {
            // 1. Default fail-closed null contract
            var fresh = new SquadronCompleteState();
            Assert(fresh.OwnSquadronType == null &&
                   fresh.CanFlyWholeSquadronNow == null &&
                   fresh.OwnPatrolCoveredTerritoryIndices == null,
                "P0-3: New SquadronCompleteState own-only fields must default strictly to null.");

            // 2. JSON round-trip (including CanFlyWholeSquadronNow=false after patrol=false)
            var ownReady = new SquadronCompleteState
            {
                SquadronGuid = 8001UL,
                OwnerEmpireIndex = 0,
                OwnSquadronType = "Aircraft",
                CanFlyWholeSquadronNow = true,
                OwnPatrolCoveredTerritoryIndices = new List<int> { 1, 2, 5 }
            };
            var rtReady = JsonSerializer.Deserialize<SquadronCompleteState>(JsonSerializer.Serialize(ownReady));
            Assert(rtReady != null &&
                   rtReady.OwnSquadronType == "Aircraft" &&
                   rtReady.CanFlyWholeSquadronNow == true &&
                   rtReady.OwnPatrolCoveredTerritoryIndices != null &&
                   rtReady.OwnPatrolCoveredTerritoryIndices.SequenceEqual(new[] { 1, 2, 5 }),
                "P0-3: OwnSquadronType, CanFlyWholeSquadronNow=true, and OwnPatrolCoveredTerritoryIndices must round-trip cleanly.");

            var ownStoppedPatrol = new SquadronCompleteState
            {
                SquadronGuid = 8002UL,
                OwnerEmpireIndex = 0,
                OwnSquadronType = "Missile",
                MovementRatioExact = 0m,
                CanFlyWholeSquadronNow = false,
                OwnPatrolCoveredTerritoryIndices = null
            };
            var rtStopped = JsonSerializer.Deserialize<SquadronCompleteState>(JsonSerializer.Serialize(ownStoppedPatrol));
            Assert(rtStopped != null &&
                   rtStopped.OwnSquadronType == "Missile" &&
                   rtStopped.CanFlyWholeSquadronNow == false &&
                   rtStopped.OwnPatrolCoveredTerritoryIndices == null,
                "P0-3: CanFlyWholeSquadronNow=false and null OwnPatrolCoveredTerritoryIndices must round-trip without collapsing false to null.");

            // 3. ForeignArmyDesensitizer MUST strip all 3 own-only fields on foreign squadrons
            var foreign = new SquadronCompleteState
            {
                SquadronGuid = 9001UL,
                OwnerEmpireIndex = 1,
                OwnSquadronType = "Aircraft",
                CanFlyWholeSquadronNow = true,
                OwnPatrolCoveredTerritoryIndices = new List<int> { 2, 3 },
                MovementRatioExact = 1m,
                IsLockedByBattle = false,
                IsLockedByAirStrike = false
            };
            HumankindLLMBridge.ForeignArmyDesensitizer.Sanitize(foreign);
            Assert(foreign.OwnSquadronType == null &&
                   foreign.CanFlyWholeSquadronNow == null &&
                   foreign.OwnPatrolCoveredTerritoryIndices == null &&
                   foreign.MovementRatioExact == null &&
                   foreign.IsLockedByBattle == null &&
                   foreign.IsLockedByAirStrike == null,
                "P0-3: ForeignArmyDesensitizer.Sanitize must clear OwnSquadronType, CanFlyWholeSquadronNow, and OwnPatrolCoveredTerritoryIndices to null.");
        });

        run("R30-4 (P0-3): MilitaryAndCombatExtractor.SquadronMeta computes native GetSquadronType, CanFlyWholeSquadronNow, and FoW-safe patrol coverage", () =>
        {
            string root = FindRepoRoot();
            string sqMeta = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.SquadronMeta.cs");
            string milExt = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs");
            string limitsCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "ExposureLimitsPort.Rules.cs"));

            Assert(sqMeta.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.DepartmentOfDefense\")", StringComparison.Ordinal) &&
                   sqMeta.Contains("GetNestedType(\"SquadronType\"", StringComparison.Ordinal) &&
                   sqMeta.Contains("AccessTools.Method(SqMetaDeptDefenseType, \"GetSquadronType\", new[] { SqMetaSquadronType })", StringComparison.Ordinal) &&
                   sqMeta.Contains("movementRatioExact.Value == 1m &&", StringComparison.Ordinal) &&
                   sqMeta.Contains("!isLockedByBattle.Value &&", StringComparison.Ordinal) &&
                   sqMeta.Contains("!isLockedByAirStrike.Value &&", StringComparison.Ordinal) &&
                   sqMeta.Contains("!string.Equals(ownSquadronType, \"None\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   sqMeta.Contains("if (!HasAnyPatrollingUnit(sqDto.Units))", StringComparison.Ordinal) &&
                   sqMeta.Contains("\"AdjacentTerritories\"", StringComparison.Ordinal) &&
                   sqMeta.Contains("HasAnyExploredTileInTerritory(worldSnap, gameSnap, viewerIndex, adj)", StringComparison.Ordinal) &&
                   sqMeta.Contains("list.Sort();", StringComparison.Ordinal),
                "P0-3: MilitaryAndCombatExtractor.SquadronMeta.cs must call DepartmentOfDefense.GetSquadronType, enforce exact CanFlyWholeSquadronNow rule, and gate OwnPatrolCoveredTerritoryIndices on HasAnyPatrollingUnit + explored-territory FoW check.");

            int simDetStart = milExt.IndexOf("private static void ReadOwnSquadronSimDetails(", StringComparison.Ordinal);
            int simDetEnd = milExt.IndexOf("private static bool TryGetOwnNomadicArmyGrowth(", simDetStart, StringComparison.Ordinal);
            Assert(simDetStart > 0 && simDetEnd > simDetStart, "ReadOwnSquadronSimDetails bounds not found.");
            string simDetBody = milExt.Substring(simDetStart, simDetEnd - simDetStart);
            Assert(simDetBody.Contains("PopulateOwnSquadronMeta(viewerIndex, sqDto, simSq, gameSnap);", StringComparison.Ordinal),
                "P0-3: MilitaryAndCombatExtractor.cs must invoke PopulateOwnSquadronMeta strictly inside ReadOwnSquadronSimDetails (own squadrons only).");

            // Confirm zero conflict with PlayerDataAudit ExposureLimitsPort.Rules.cs protected list
            Assert(!limitsCs.Contains("OwnSquadronType", StringComparison.Ordinal) &&
                   !limitsCs.Contains("CanFlyWholeSquadronNow", StringComparison.Ordinal) &&
                   !limitsCs.Contains("OwnPatrolCoveredTerritoryIndices", StringComparison.Ordinal),
                "P0-3: New SquadronCompleteState own-only fields must not collide with tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs.");
        });

        run("R30-5 (P1-1): WonderPlacementPreviewOrders closes FoW ExclusionRadius oracle before adding valid sites", () =>
        {
            string root = FindRepoRoot();
            string wonderCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "WonderPlacementPreviewOrders.cs");

            int projStart = wonderCode.IndexOf("bool Project()", StringComparison.Ordinal);
            int projEnd = wonderCode.IndexOf("bool projectedRan = false;", projStart, StringComparison.Ordinal);
            Assert(projStart > 0 && projEnd > projStart, "WonderPlacementPreviewOrders.Project bounds not found.");
            string projBody = wonderCode.Substring(projStart, projEnd - projStart);

            int nullRadiusGuard = projBody.IndexOf("if (!response.ExclusionRadius.HasValue) return false;", StringComparison.Ordinal);
            int unseenGuard = projBody.IndexOf("CompleteHumanStateExtractor.HasUnseenTileInPlacementRadius(", StringComparison.Ordinal);
            int seenAdd = projBody.IndexOf("if (!seen.Add(tileIndex)) continue;", StringComparison.Ordinal);
            int countInc = projBody.IndexOf("city.ValidTileCount++;", StringComparison.Ordinal);

            Assert(nullRadiusGuard > 0 && unseenGuard > nullRadiusGuard && seenAdd > unseenGuard && countInc > seenAdd &&
                   projBody.Contains("if (exclusionRadius > 0 &&", StringComparison.Ordinal),
                "P1-1: WonderPlacementPreviewOrders.Project must fail closed on invalid ExclusionRadius and guard ExclusionRadius > 0 via HasUnseenTileInPlacementRadius BEFORE seen.Add and city.ValidTileCount++.");
        });

        run("R30-6 (P1-2): InspectRansackTargetsPreview redacts unmet-empire diplomatic morale gains and CombatPreviewChecks enforces on 0.6.20", () =>
        {
            // 1. Bridge source verification
            string root = FindRepoRoot();
            string combatCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs");
            int rtStart = combatCode.IndexOf("private static NativeCombatQueryResponse InspectRansackTargetsPreview(", StringComparison.Ordinal);
            Assert(rtStart > 0, "InspectRansackTargetsPreview not found.");
            string rtBody = combatCode.Substring(rtStart);
            Assert(rtBody.Contains("bool redactUnmetTargetDiplomacy = raw.TargetEmpireIndex >= 0 && !safeTargetEmpire.HasValue;", StringComparison.Ordinal) &&
                   rtBody.Contains("DiplomaticMoralGainForInitiatorExact = redactUnmetTargetDiplomacy", StringComparison.Ordinal) &&
                   rtBody.Contains("DiplomaticMoralGainForTargetExact = redactUnmetTargetDiplomacy", StringComparison.Ordinal),
                "P1-2: InspectRansackTargetsPreview must null both DiplomaticMoralGainForInitiatorExact and DiplomaticMoralGainForTargetExact when TargetEmpireIndex >= 0 is unmet.");

            // 2. PlayerScope behavioral verification (normal, boundary, and counterexamples)
            var before = BuildBaseView(seat: 0, frame: 400, bridgeVersion: "0.6.20");
            var after = BuildBaseView(seat: 0, frame: 402, bridgeVersion: "0.6.20");

            Assert(CombatPreviewChecks.IsClaimedUnmetTerritory(before, 4), "Territory 4 is claimed by an unmet empire.");
            Assert(!CombatPreviewChecks.IsClaimedUnmetTerritory(before, 5), "Territory 5 is unclaimed neutral.");
            Assert(!CombatPreviewChecks.IsClaimedUnmetTerritory(before, 2), "Territory 2 is owned by known Empire 1.");

            NativeCombatQueryRequest MakeReq(int territoryIdx) => new()
            {
                Viewer = 0, GameId = "r30-game", LoadId = "r30-load", Turn = 120,
                Kind = CombatPreviewChecks.RansackTargetsKind, ArmyGuid = 6001UL, TerritoryIndex = territoryIdx
            };
            NativeCombatQueryResponse MakeResp(NativeCombatQueryRequest req, int tile, int? targetEmp, decimal? initGain, decimal? tgtGain) => new()
            {
                Selection = req, SandboxFrame = 401, Succeeded = true,
                RansackTargets = new RansackTargetsPreviewDto
                {
                    ArmyGuid = 6001UL, TerritoryIndex = req.TerritoryIndex!.Value,
                    Targets = new List<RansackTargetPreviewDto>
                    {
                        new()
                        {
                            TileIndex = tile, TargetEmpireIndex = targetEmp,
                            DiplomaticMoralGainForInitiatorExact = initGain,
                            DiplomaticMoralGainForTargetExact = tgtGain
                        }
                    }
                }
            };

            // Counterexamples on unmet claimed territory 4 (tile 34)
            var reqUnmet = MakeReq(4);
            Assert(!CombatPreviewChecks.SafeResponse(before, after, reqUnmet, MakeResp(reqUnmet, 34, null, 5m, null)),
                "P1-2: Non-null DiplomaticMoralGainForInitiatorExact on claimed unmet territory must be rejected.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, reqUnmet, MakeResp(reqUnmet, 34, null, null, -5m)),
                "P1-2: Non-null DiplomaticMoralGainForTargetExact on claimed unmet territory must be rejected.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, reqUnmet, MakeResp(reqUnmet, 34, null, 0m, 0m)),
                "P1-2: Even 0m non-null morale gains on claimed unmet territory must be rejected (must be redacted null).");
            Assert(CombatPreviewChecks.SafeResponse(before, after, reqUnmet, MakeResp(reqUnmet, 34, null, null, null)),
                "P1-2: Properly redacted null morale gains on claimed unmet territory must pass.");

            // Unclaimed neutral territory 5 (tile 35): 0m allowed, non-zero rejected
            var reqNeutral = MakeReq(5);
            Assert(CombatPreviewChecks.SafeResponse(before, after, reqNeutral, MakeResp(reqNeutral, 35, null, 0m, 0m)),
                "P1-2: Neutral unclaimed target with 0m morale gain must pass.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, reqNeutral, MakeResp(reqNeutral, 35, null, 4m, -4m)),
                "P1-2: Null TargetEmpireIndex with non-zero morale gain must be rejected.");

            // Known empire territory 2 (tile 16): morale gains allowed
            var reqKnown = MakeReq(2);
            Assert(CombatPreviewChecks.SafeResponse(before, after, reqKnown, MakeResp(reqKnown, 16, 1, 5m, -5m)),
                "P1-2: Known met target empire with diplomatic morale gains must pass.");
        });

        run("R30-7 (P1-3): Foreign Anti-Air eliminates boolean stealth-army presence oracle via sync-thread visible-only evaluation", () =>
        {
            string root = FindRepoRoot();
            string antiAir = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.AntiAir.cs");
            string antiAirExt = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs");

            // 1. Extended delegates foreign AntiAir to InspectForeignAntiAirPreview; own retains RequestAntiAirStrengthBreakdown
            int aaStart = antiAirExt.IndexOf("private static NativeCombatQueryResponse InspectAntiAirPreview(", StringComparison.Ordinal);
            int aaEnd = antiAirExt.IndexOf("private static NativeCombatQueryResponse InspectRansackTradeNodePreview(", aaStart, StringComparison.Ordinal);
            Assert(aaStart > 0 && aaEnd > aaStart, "InspectAntiAirPreview bounds not found.");
            string aaBody = antiAirExt.Substring(aaStart, aaEnd - aaStart);
            Assert(aaBody.Contains("if (targetEmpire != viewer)", StringComparison.Ordinal) &&
                   aaBody.Contains("return InspectForeignAntiAirPreview(viewer, targetEmpire, territoryIndex, pin, district, q, before);", StringComparison.Ordinal) &&
                   !aaBody.Contains("hiddenEnemyArmy", StringComparison.Ordinal),
                "P1-3: InspectAntiAirPreview must route foreign territories to InspectForeignAntiAirPreview without a hiddenEnemyArmy Unavailable oracle.");

            // 2. CombatAndAirPreviews.AntiAir computes visible AA directly on sync thread & calls AirTooltipValue off sync thread
            Assert(!antiAir.Contains("hiddenEnemyArmy", StringComparison.Ordinal) &&
                   antiAir.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   antiAir.Contains("\"PatrollingUnits\"", StringComparison.Ordinal) &&
                   antiAir.Contains("\"Armies\"", StringComparison.Ordinal) &&
                   antiAir.Contains("\"Districts\"", StringComparison.Ordinal) &&
                   antiAir.Contains("\"IsCollectionInvisible\"", StringComparison.Ordinal) &&
                   antiAir.Contains("ShouldIncludeForeignPatrolUnit(QuerySimCollectionInvisible(uc, viewerMajor))", StringComparison.Ordinal) &&
                   antiAir.Contains("ShouldIncludeForeignAntiAirArmy(isLocked, tileVisible, QuerySimCollectionInvisible(army, viewerMajor))", StringComparison.Ordinal) &&
                   antiAir.Contains("\"Amplitude.Mercury.Simulation.AntiAirBreakdownWorker\"", StringComparison.Ordinal) &&
                   antiAir.Contains("MiAaWorkerClear.Invoke(boxedWorker, null);", StringComparison.Ordinal) &&
                   antiAir.Contains("MiAaWorkerAddPart.Invoke(boxedWorker,", StringComparison.Ordinal) &&
                   antiAir.Contains("MiAaWorkerTranslate.Invoke(boxedWorker, new object[] { output });", StringComparison.Ordinal),
                "P1-3: CombatAndAirPreviews.AntiAir.cs must compute foreign AA on sync thread from Districts + visible PatrollingUnits + visible unlocked Armies, excluding invisible units via StealthAncillary.IsCollectionInvisible and translating via AntiAirBreakdownWorker.");

            // Verify AirTooltipValue (MainThreadWork.TryRun) is NOT invoked inside EvaluateForeignVisibleAntiAirOnSyncThread (deadlock prevention)
            int evalStart = antiAir.IndexOf("private static ForeignAntiAirEvalResult EvaluateForeignVisibleAntiAirOnSyncThread(", StringComparison.Ordinal);
            int evalEnd = antiAir.IndexOf("private static NativeCombatQueryResponse InspectForeignAntiAirPreview(", evalStart, StringComparison.Ordinal);
            Assert(evalStart > 0 && evalEnd > evalStart, "EvaluateForeignVisibleAntiAirOnSyncThread bounds not found.");
            string evalBody = antiAir.Substring(evalStart, evalEnd - evalStart);
            Assert(!evalBody.Contains("AirTooltipValue", StringComparison.Ordinal) &&
                   !evalBody.Contains("MainThreadWork", StringComparison.Ordinal),
                "P1-3: EvaluateForeignVisibleAntiAirOnSyncThread must never call MainThreadWork/AirTooltipValue from inside the Sandbox sync thread.");

            // 3. PlayerScope SafeResponse behavioral verification for foreign AntiAir
            var before = BuildBaseView(seat: 0, frame: 400, bridgeVersion: "0.6.20");
            var after = BuildBaseView(seat: 0, frame: 402, bridgeVersion: "0.6.20");
            var req = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = "r30-game", LoadId = "r30-load", Turn = 120,
                Kind = CombatPreviewChecks.AntiAirKind, EmpireIndex = 1, TerritoryIndex = 3
            };
            var goodResp = new NativeCombatQueryResponse
            {
                Selection = req, SandboxFrame = 401, Succeeded = true, RequestStatus = "Completed",
                AntiAir = new AntiAirStrengthPreviewDto
                {
                    EmpireIndex = 1, TerritoryIndex = 3,
                    SelectedSettlementGuid = 7001UL, SelectedAdminTileIndex = 25, SelectedDistrictGuid = 7102UL,
                    TotalAntiAirStrengthExact = null,
                    TotalDisplay = "30", TotalDisplaySource = "FormatUtils.FormatAmount",
                    Lines = new List<CombatBreakdownLineDto> { new() { Line = "+30 Anti-Air from Districts (1)" } }
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, goodResp),
                "P1-3: Sanitized foreign AntiAir preview (same with or without hidden stealth unit) must pass SafeResponse.");

            // Counterexample: foreign response leaking exact total or line GainExact
            goodResp.AntiAir.TotalAntiAirStrengthExact = 30m;
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, goodResp),
                "P1-3: Foreign AntiAir preview exposing TotalAntiAirStrengthExact must be rejected.");
            goodResp.AntiAir.TotalAntiAirStrengthExact = null;
            goodResp.AntiAir.Lines[0].GainExact = 30m;
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, goodResp),
                "P1-3: Foreign AntiAir preview exposing Line.GainExact must be rejected.");
        });

        run("R30-8 (P1-4): MainThreadWork timeout drains StateRunning completion without racing caller locals & PlayerBattleInput synchronizes Bound/Ready", () =>
        {
            string root = FindRepoRoot();
            string mtw = ReadCode(root, "src", "HumankindLLMBridge", "MainThreadWork.cs");
            string pbi = ReadCode(root, "src", "HumankindLLMBridge", "PlayerBattleInput.cs");

            // 1. MainThreadWork timeout drain + ScopeMatches inside try-catch
            int waitIdx = mtw.IndexOf("if (!completion.Task.Wait(boundedTimeout))", StringComparison.Ordinal);
            Assert(waitIdx > 0, "MainThreadWork timeout wait block not found.");
            string waitBlock = mtw.Substring(waitIdx, Math.Min(450, mtw.Length - waitIdx));
            Assert(waitBlock.Contains("if (Interlocked.CompareExchange(ref state, StateCancelled, StatePending) != StatePending)", StringComparison.Ordinal) &&
                   waitBlock.Contains("completion.Task.Wait();", StringComparison.Ordinal),
                "P1-4: MainThreadWork.TryRun must drain completion.Task.Wait() whenever StateRunning was already claimed before timeout.");

            int runTryIdx = mtw.IndexOf("_insideDispatchedWork = true;", StringComparison.Ordinal);
            int scopeIdx = mtw.IndexOf("if (!ScopeMatches(expectedLoadId, expectedTurn))", runTryIdx, StringComparison.Ordinal);
            Assert(runTryIdx > 0 && scopeIdx > runTryIdx,
                "P1-4: ScopeMatches inside MainThreadWork enqueued delegate must execute inside try/catch so completion always signals after StateRunning.");

            // 2. PlayerBattleInput thread-safe Bound + volatile _ready
            Assert(pbi.Contains("private static readonly object BoundGate=new object();", StringComparison.Ordinal) &&
                   pbi.Contains("private static volatile bool _ready;", StringComparison.Ordinal) &&
                   pbi.Contains("internal static bool Ready => _ready;", StringComparison.Ordinal) &&
                   pbi.Contains("lock (BoundGate)", StringComparison.Ordinal) &&
                   pbi.Contains("Bound.Add(original.Name);", StringComparison.Ordinal) &&
                   pbi.Contains("if (Seat!=null && Bound.Count==Names.Length) _ready=true;", StringComparison.Ordinal),
                "P1-4: PlayerBattleInput must guard Bound mutations with lock(BoundGate) and publish Ready via volatile bool _ready.");
        });

        run("R30-9 (Bindings): All newly introduced R30 Bridge reflection bindings use exact Firstpass.dll signatures", () =>
        {
            string root = FindRepoRoot();
            string np = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.NativePlacement.cs");
            string sq = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.SquadronMeta.cs");
            string aa = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.AntiAir.cs");

            foreach (string token in new[]
            {
                "Amplitude.Mercury.Simulation.Settlement",
                "Amplitude.Mercury.Simulation.Region",
                "Amplitude.Mercury.Simulation.Territory",
                "Amplitude.Mercury.Simulation.SimulationEvaluator",
                "\"FillValidPositionFor\"",
                "typeof(ExtensionDistrictDefinition), SimSettlementTypeNp, typeof(CustomTileIndexArea)",
                "\"CheckRadius\"",
                "typeof(DistrictPlacementFailureFlags).MakeByRefType()",
                "\"CheckPrerequisite\"",
                "typeof(ConstructibleActionDefinition), SimSettlementTypeNp, typeof(int), typeof(int)",
                "\"ComputeEmpireWideConstructionRadius\"",
                "typeof(NationalProjectDefinition), typeof(int)"
            })
                Assert(np.Contains(token, StringComparison.Ordinal), $"Missing expected L1 placement binding token: {token}");

            foreach (string token in new[]
            {
                "Amplitude.Mercury.Simulation.DepartmentOfDefense",
                "\"SquadronType\"",
                "\"GetSquadronType\"",
                "\"TerritoryIndex\"",
                "\"AdjacentTerritories\""
            })
                Assert(sq.Contains(token, StringComparison.Ordinal), $"Missing expected squadron meta binding token: {token}");

            foreach (string token in new[]
            {
                "Amplitude.Mercury.Simulation.StealthAncillary",
                "\"IsCollectionInvisible\"",
                "Amplitude.Mercury.Simulation.AntiAirBreakdownWorker",
                "Amplitude.Mercury.Simulation.BreakdownSources",
                "\"AntiAirTypes\"",
                "\"antiAirBreakdownWorker\"",
                "\"AntiAirCombatStrength\"",
                "\"PatrollingUnits\"",
                "\"Clear\"",
                "\"AddPart\"",
                "\"Translate\""
            })
                Assert(aa.Contains(token, StringComparison.Ordinal), $"Missing expected foreign AntiAir binding token: {token}");
        });

        run("R30-10 (Hygiene): Strict C# 7.3, line caps (<= 960), zero LocalEmpire / EffectMapper / sk- secrets & PlayerScope/Contracts purity", () =>
        {
            string root = FindRepoRoot();
            var checkedFiles = new (string Rel, int Cap, bool StrictCs73, bool PlayerScopePure)[]
            {
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.NativePlacement.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 959, true, false),
                ("src/HumankindArena.Contracts/SquadronDetailsModels.cs", 960, true, true),
                ("src/HumankindLLMBridge/ForeignArmyDesensitizer.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 960, true, false),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs", 960, true, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.AntiAir.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 960, true, false),
                ("src/HumankindLLMBridge/MainThreadWork.cs", 960, true, false),
                ("src/HumankindLLMBridge/PlayerBattleInput.cs", 960, true, false)
            };

            string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests",
                "Round30BridgePlacementAirSecurity20Tests.cs");
            Assert(File.Exists(selfPath), "R30 test file missing.");
            string selfRaw = File.ReadAllText(selfPath);
            int selfLines = File.ReadAllLines(selfPath).Length;
            Assert(selfLines <= 960, $"Round30BridgePlacementAirSecurity20Tests.cs has {selfLines} lines (cap 960).");
            Assert(!Regex.IsMatch(selfRaw, @"sk-[A-Za-z0-9]{10,}"),
                "Round30BridgePlacementAirSecurity20Tests.cs must not contain sk- secrets.");

            foreach (var (rel, cap, strictCs73, playerScopePure) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R30 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= cap, $"{rel} has {lines} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain sk- secrets.");

                if (strictCs73)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(code, @"\busing\s+var\b"),
                        $"Strict C# 7.3 violation in {rel}.");
                }

                if (playerScopePure)
                {
                    Assert(!code.Contains("Amplitude.", StringComparison.Ordinal) &&
                           !code.Contains("HarmonyLib", StringComparison.Ordinal) &&
                           !code.Contains("UnityEngine", StringComparison.Ordinal),
                        $"Pure Contracts/PlayerScope file {rel} must not reference Amplitude/Harmony/Unity.");
                }
            }
        });
    }
}
