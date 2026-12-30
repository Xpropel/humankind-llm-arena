using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 24 Track 1 (Bridge Security, Thread Safety, L1 ZeroRender, Formula Filter &amp; PlayerScope)
/// deterministic offline unit test suite.
/// Covers A-P0-1, A-P1-6, A-P0-2, A-P0-3, A-P0-4, B-P0-2, A-P1-1..A-P1-5, A-P2-1, C-P0-3,
/// B-P1-3, B-P2-3, A-P2-2, and strict C# 7.3 / line-cap / isolation invariants.
/// </summary>
public static class Round24BridgeSecurityConcurrencyL120Tests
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

    private static EmpireCompleteHumanView BuildR24View(
        int seat = 0,
        int turn = 110,
        int frame = 1400,
        int width = 10,
        int height = 10,
        bool wrap = true,
        bool includeForeignArmy = false,
        int foreignArmyTile = 15)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "r24-game",
                LoadId = "r24-load",
                EmpireIndex = seat,
                EmpireGuid = (ulong)(3000 + seat),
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
            TerritoryIndex = 1,
            OwnerEmpireIndex = seat,
            Claimed = true,
            SettlementGuid = 791UL,
            AdminCenterTileIndex = 12,
            TotalTileCount = 50
        });
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 791UL,
            Name = "Capital",
            Status = "City",
            IsCapital = true,
            TileIndex = 12,
            Column = 2,
            Row = 1,
            MainTerritoryIndex = 1,
            AttachedTerritoryIndices = new List<int> { 1 },
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Food", Category = "ExtensionDistrict", IsPositionable = true },
                new() { DefinitionName = "Extension_NationalProject_NukeSite", Category = "ExtensionDistrict", IsPositionable = true }
            }
        });
        view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
        {
            DefinitionName = "Extension_NationalProject_NukeSite",
            Family = "NuclearTest",
            ExclusionRadius = 1
        });
        // Tiles 0..29 LiveVisible, 30..49 ExploredFogged, 50..99 Unexplored.
        for (int t = 0; t < 50; t++)
        {
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t,
                Column = t % width,
                Row = t / width,
                TerritoryIndex = 1,
                VisibilityState = t < 30 ? "LiveVisible" : "ExploredFogged"
            });
        }
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 5101UL,
            OwnerEmpireIndex = seat,
            TileIndex = 14,
            Column = 4,
            Row = 1,
            UnitsTotalCount = 1,
            MovementSpeed = 1f,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 6101UL, DefinitionName = "Unit_Era6_SpecOps", HealthRatio = 1f }
            }
        });
        if (includeForeignArmy)
        {
            var hex = view.Map.ExploredHexTiles.Find(h => h.TileIndex == foreignArmyTile);
            if (hex != null) hex.VisibleArmyGuid = 8201UL;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 8201UL,
                OwnerEmpireIndex = 1,
                TileIndex = foreignArmyTile,
                Column = foreignArmyTile % width,
                Row = foreignArmyTile / width
            });
        }
        return view;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R24-1 (A-P0-1 + A-P1-6): National Project CheckRadius FoW oracle closure, unseen-radius CanPlace=null & prefix fix", () =>
        {
            var view = BuildR24View();

            // (a) Fully LiveVisible radius (tile 12, radius 1 -> rows 0..2 all LiveVisible)
            Assert(EmpirePreviewChecks.AllTilesInNationalProjectRadiusLiveVisible(view, "Extension_NationalProject_NukeSite", 12),
                "Tile 12 radius 1 must be fully LiveVisible.");
            Assert(!EmpirePreviewChecks.HasUnexploredTileInNationalProjectRadius(view, "Extension_NationalProject_NukeSite", 12),
                "Tile 12 radius 1 has no unexplored tiles.");

            var visReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 110,
                GameId = "r24-game", LoadId = "r24-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_NationalProject_NukeSite", TileIndices = new List<int> { 12 }
            };
            var visResp = new NativeEmpireQueryResponse
            {
                Selection = visReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 1400,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_NationalProject_NukeSite",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 12, Column = 2, Row = 1, CanPlace = true, FailureFlags = "None" }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, visReq, visResp),
                "Fully LiveVisible National Project radius must accept CanPlace=true with FailureFlags=None.");
            visResp.DistrictFailures.Tiles[0].CanPlace = null;
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, visReq, visResp),
                "Fully LiveVisible National Project radius must NOT accept CanPlace=null with FailureFlags=None.");

            // (b) Fogged (explored but unseen) tile in radius (tile 22, row 3 is ExploredFogged)
            Assert(!EmpirePreviewChecks.AllTilesInNationalProjectRadiusLiveVisible(view, "Extension_NationalProject_NukeSite", 22),
                "Tile 22 radius 1 touches fogged row 3.");
            Assert(!EmpirePreviewChecks.HasUnexploredTileInNationalProjectRadius(view, "Extension_NationalProject_NukeSite", 22),
                "Tile 22 radius 1 is all explored (row 3 is ExploredFogged, not unexplored).");

            var fogReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 110,
                GameId = "r24-game", LoadId = "r24-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_NationalProject_NukeSite", TileIndices = new List<int> { 22 }
            };
            var fogResp = new NativeEmpireQueryResponse
            {
                Selection = fogReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 1400,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_NationalProject_NukeSite",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 22, Column = 2, Row = 2, CanPlace = true, FailureFlags = "None" }
                    }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "A-P0-1: CanPlace=true MUST fail when unseen fogged tiles exist in National Project radius.");
            fogResp.DistrictFailures.Tiles[0].CanPlace = false;
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "A-P0-1: CanPlace=false with FailureFlags=None MUST fail when unseen tiles exist in radius.");
            fogResp.DistrictFailures.Tiles[0].CanPlace = null;
            Assert(EmpirePreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "A-P0-1: CanPlace=null with FailureFlags=None MUST pass when unseen tiles exist in National Project radius.");
            fogResp.DistrictFailures.Tiles[0].CanPlace = false;
            fogResp.DistrictFailures.Tiles[0].FailureFlags = "TileNotExplored";
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, fogReq, fogResp),
                "A-P0-1: Spurious TileNotExplored MUST fail when radius is explored-fogged (no unexplored tiles).");

            // (c) Unexplored tile in radius (tile 42, row 5 is not in ExploredHexTiles)
            Assert(EmpirePreviewChecks.HasUnexploredTileInNationalProjectRadius(view, "Extension_NationalProject_NukeSite", 42),
                "Tile 42 radius 1 touches unexplored row 5.");
            var unexpReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 110,
                GameId = "r24-game", LoadId = "r24-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_NationalProject_NukeSite", TileIndices = new List<int> { 42 }
            };
            var unexpResp = new NativeEmpireQueryResponse
            {
                Selection = unexpReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 1400,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_NationalProject_NukeSite",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 42, Column = 2, Row = 4, CanPlace = false, FailureFlags = "TileNotExplored" }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, unexpReq, unexpResp),
                "A-P0-1: Deterministic TileNotExplored with CanPlace=false MUST pass when an unexplored tile exists in radius.");

            // (d) A-P1-6: Exact ConstructibleType / Extension_NationalProject_ prefix matching
            var prefixView = BuildR24View();
            prefixView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "NationalProjectFakeName",
                ConstructibleType = "ArtificialWonder",
                EmpireIndex = 0,
                TileIndex = 12
            });
            Assert(!EmpirePreviewChecks.HasVisibleConstructionCoveringTile(prefixView, 0, 13),
                "A-P1-6: Bare StartsWith(\"NationalProject\") must NOT falsely grant 6-tile radius coverage.");
            prefixView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "CustomSite_NoPrefix",
                ConstructibleType = "NationalProject",
                EmpireIndex = 0,
                TileIndex = 12
            });
            Assert(EmpirePreviewChecks.HasVisibleConstructionCoveringTile(prefixView, 0, 13),
                "A-P1-6: ConstructibleType == \"NationalProject\" MUST match radius coverage.");

            // (e) Bridge & PlayerScope source invariants
            string root = FindRepoRoot();
            string bridgeDf = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.DistrictFailures.cs");
            string bridgeExt = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs");
            string scopeDf = ReadCode(root, "src", "PlayerScope", "BridgeGuard", "EmpirePreviewChecks.DistrictFailures.cs");
            string scopeExt = ReadCode(root, "src", "PlayerScope", "BridgeGuard", "EmpirePreviewChecks.Extended.cs");

            Assert(!bridgeDf.Contains("LiveHasVisibleOverlappingEnemyNationalProject", StringComparison.Ordinal) &&
                   bridgeDf.Contains("HasUnexploredTileInNationalProjectRadius", StringComparison.Ordinal) &&
                   bridgeExt.Contains("DistrictPlacementFailureFlags.TileNotExplored", StringComparison.Ordinal) &&
                   bridgeExt.Contains("HasUnexploredTileInNationalProjectRadius", StringComparison.Ordinal) &&
                   bridgeExt.Contains("tileDto.CanPlace = null;", StringComparison.Ordinal),
                "Bridge DistrictFailures must close CheckRadius early-return FoW oracle and drop dead LiveHasVisibleOverlappingEnemyNationalProject.");
            Assert(!scopeDf.Contains("HasVisibleOverlappingEnemyNationalProject", StringComparison.Ordinal) &&
                   !scopeDf.Contains("StartsWith(\"NationalProject\"", StringComparison.Ordinal) &&
                   scopeDf.Contains("StartsWith(\"Extension_NationalProject_\"", StringComparison.Ordinal) &&
                   scopeDf.Contains("ewc.ConstructibleType, \"NationalProject\"", StringComparison.Ordinal) &&
                   !scopeExt.Contains("NationalProjectRadiusOverlap", StringComparison.Ordinal),
                "PlayerScope DistrictFailures/Extended must replace dead NationalProjectRadiusOverlap & prefix bug with A-P0-1/A-P1-6 guards.");
        });

        run("R24-2 (A-P0-2): /army-unit-actions blocks ArmyDecoy, gates TrackArmy/DisorganizeArmy, filters FailureFlags & enforces ArmyActionsGuard", () =>
        {
            var viewNoEnemy = BuildR24View(includeForeignArmy: false);
            var viewWithEnemy = BuildR24View(includeForeignArmy: true, foreignArmyTile: 15);

            var noTargetReq = new ArmyUnitsActionRequestDto
            {
                Viewer = 0, Turn = 110, GameId = "r24-game", LoadId = "r24-load", ArmyGuid = 5101UL
            };
            var cleanResp = new ArmyUnitsActionResponseDto
            {
                Selection = noTargetReq, Succeeded = true, RequestStatus = "Completed",
                SandboxFrame = 1400, ArmyGuid = 5101UL,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new()
                    {
                        UnitGuid = 6101UL, DefinitionName = "Unit_Era6_SpecOps",
                        Actions = new List<ArmyUnitActionEntryDto>
                        {
                            new() { ActionName = "Heal", ActionValue = 1, IsValid = true, FailureFlags = "None" }
                        }
                    }
                }
            };
            Assert(ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "Valid non-decoy army-unit-actions response must pass ArmyActionsGuard.");

            // (a) ArmyDecoy blocked by name AND by numeric enum value 29
            cleanResp.Units[0].Actions.Add(new ArmyUnitActionEntryDto
            {
                ActionName = "ArmyDecoy", ActionValue = 29, IsValid = false, FailureFlags = "None"
            });
            Assert(!ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "A-P0-2: ArmyDecoy by name must be rejected by ArmyActionsGuard.");
            cleanResp.Units[0].Actions[1].ActionName = "MaskedAlias";
            Assert(!ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "A-P0-2: ArmyDecoy by enum value 29 must be rejected by ArmyActionsGuard.");
            cleanResp.Units[0].Actions.RemoveAt(1);

            // (b) Sensitive flag tokens and redacted FailureFlags==null with non-null IsValid rejected
            cleanResp.Units[0].Actions[0].FailureFlags = "InvisibleArmy";
            Assert(!ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "A-P0-2: Sensitive flag token InvisibleArmy must be rejected.");
            cleanResp.Units[0].Actions[0].FailureFlags = null;
            cleanResp.Units[0].Actions[0].IsValid = true;
            Assert(!ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "A-P0-2: Redacted FailureFlags==null with non-null IsValid must be rejected.");
            cleanResp.Units[0].Actions[0].IsValid = null;
            Assert(ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, noTargetReq, cleanResp),
                "A-P0-2: Redacted FailureFlags==null with IsValid==null must be accepted.");

            // (c) TargetTile + TrackArmy / DisorganizeArmy requires visible foreign army in BOTH before & after
            foreach (string actionName in new[] { "TrackArmy", "DisorganizeArmy" })
            {
                var targetReq = new ArmyUnitsActionRequestDto
                {
                    Viewer = 0, Turn = 110, GameId = "r24-game", LoadId = "r24-load",
                    ArmyGuid = 5101UL, TargetTileIndex = 15
                };
                var targetResp = new ArmyUnitsActionResponseDto
                {
                    Selection = targetReq, Succeeded = true, RequestStatus = "Completed",
                    SandboxFrame = 1400, ArmyGuid = 5101UL,
                    TargetTileIndex = 15, TargetColumn = 5, TargetRow = 1,
                    Units = new List<ArmyUnitActionsRowDto>
                    {
                        new()
                        {
                            UnitGuid = 6101UL,
                            Actions = new List<ArmyUnitActionEntryDto>
                            {
                                new() { ActionName = actionName, ActionValue = 30, IsValid = true, FailureFlags = "None" }
                            }
                        }
                    }
                };
                Assert(!ArmyActionsGuard.SafeResponse(viewNoEnemy, viewNoEnemy, targetReq, targetResp),
                    $"A-P0-2: {actionName} with targetTile and no visible foreign army MUST fail.");
                Assert(!ArmyActionsGuard.SafeResponse(viewWithEnemy, viewNoEnemy, targetReq, targetResp),
                    $"A-P0-2: {actionName} when foreign army vanished in after-view MUST fail.");
                Assert(ArmyActionsGuard.SafeResponse(viewWithEnemy, viewWithEnemy, targetReq, targetResp),
                    $"A-P0-2: {actionName} with visible foreign army in before and after views MUST pass.");
            }

            // (d) Bridge source checks
            string armyActions = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.ArmyActions.cs");
            Assert(armyActions.Contains("ArmyActionType.ArmyDecoy", StringComparison.Ordinal) &&
                   armyActions.Contains("ArmyActionType.TrackArmy", StringComparison.Ordinal) &&
                   armyActions.Contains("ArmyActionType.DisorganizeArmy", StringComparison.Ordinal) &&
                   armyActions.Contains("FieldIdentity.VisibleForeignArmy(before, targetTile)", StringComparison.Ordinal) &&
                   armyActions.Contains("FieldIdentity.VisibleForeignArmy(after, targetTile)", StringComparison.Ordinal) &&
                   armyActions.Contains("PlayerFlags(flags)", StringComparison.Ordinal) &&
                   armyActions.Contains("FormationButtonChecks.SafeFlags(", StringComparison.Ordinal) &&
                   armyActions.Contains("ArmyActionsGuard.SafeResponse(before, after, q, resp)", StringComparison.Ordinal),
                "CombatAndAirPreviews.ArmyActions.cs must skip ArmyDecoy, gate Track/Disorganize, filter flags, and enforce ArmyActionsGuard.");
        });

        run("R24-3 (A-P0-3): /formation-menu closes FillInfiltrationActionFailures IL_017F:pop FoW oracle on TrackArmy/DisorganizeArmy", () =>
        {
            var viewNoEnemy = BuildR24View(includeForeignArmy: false);
            var viewWithEnemy = BuildR24View(includeForeignArmy: true, foreignArmyTile: 15);
            var sel = FormationRoster.Select(viewNoEnemy, false, 5101UL);
            Assert(sel != null, "Own army selection must succeed.");

            Assert(!FormationMenuChecks.HasVisibleForeignArmy(viewNoEnemy),
                "HasVisibleForeignArmy must be false when no foreign armies are visible.");
            Assert(FormationMenuChecks.HasVisibleForeignArmy(viewWithEnemy),
                "HasVisibleForeignArmy must be true when a foreign army is visible.");

            foreach (string sensorBtn in new[] { "TrackArmy", "DisorganizeArmy" })
            {
                var leakingMenu = new FormationMenu
                {
                    Selection = sel,
                    Frame = 1400,
                    Buttons = new List<FormationButton>
                    {
                        new() { Name = sensorBtn, Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                    }
                };
                Assert(!leakingMenu.InView(viewNoEnemy),
                    $"A-P0-3: {sensorBtn} with Ready=true MUST fail FormationMenuChecks.InView when no visible foreign army exists.");

                leakingMenu.Buttons[0].Ready = false;
                Assert(!leakingMenu.InView(viewNoEnemy),
                    $"A-P0-3: {sensorBtn} with Ready=false and non-null FailureFlags MUST fail when no visible foreign army exists.");

                // Withheld state (Ready=null, FailureFlags=null, OwnRestrictions empty) passes when no foreign army visible
                leakingMenu.Buttons[0].Ready = null;
                leakingMenu.Buttons[0].FailureFlags = null;
                Assert(leakingMenu.InView(viewNoEnemy),
                    $"A-P0-3: Withheld {sensorBtn} (Ready=null, FailureFlags=null) MUST pass InView when no visible foreign army exists.");

                // When a visible foreign army DOES exist, Ready=true passes
                var selWithEnemy = FormationRoster.Select(viewWithEnemy, false, 5101UL);
                var okMenu = new FormationMenu
                {
                    Selection = selWithEnemy,
                    Frame = 1400,
                    Buttons = new List<FormationButton>
                    {
                        new() { Name = sensorBtn, Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                    }
                };
                Assert(okMenu.InView(viewWithEnemy),
                    $"A-P0-3: {sensorBtn} with Ready=true MUST pass InView when at least one visible foreign army exists.");
            }

            string menus = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "FormationMenus.cs");
            Assert(menus.Contains("FormationMenuChecks.HasVisibleForeignArmy(before)", StringComparison.Ordinal) &&
                   menus.Contains("FormationMenuChecks.HasVisibleForeignArmy(current)", StringComparison.Ordinal) &&
                   menus.Contains("ArmyActionType.TrackArmy", StringComparison.Ordinal) &&
                   menus.Contains("ArmyActionType.DisorganizeArmy", StringComparison.Ordinal) &&
                   menus.Contains("result.InView(before) && result.InView(current)", StringComparison.Ordinal),
                "FormationMenus.cs must gate TrackArmy/DisorganizeArmy on visible foreign armies in before & current views.");
        });

        run("R24-4 (A-P0-4 + B-P0-2): Sandbox-sync-thread exclusivity for mutating cost helpers, SandboxCostCache, TryEvaluateDistrictPlacement deletion & frame-tick cache hit", () =>
        {
            string root = FindRepoRoot();
            string metaEmp = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.EmpireInfo.cs");
            string costCache = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SandboxCostCache.cs");
            string siegeMerge = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs");
            string armyCare = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.ArmyCare.cs");
            string lateWar = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs");
            string minorQuotes = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MinorQuotes.cs");
            string legality = ReadCode(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.cs");
            string legalityPop = ReadCode(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs");
            string wondersL1 = ReadCode(root, "src", "HumankindLLMBridge", "SandboxWondersL1Access.cs");
            string natProj = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "NationalProjectFacts.cs");
            string sandboxAccess = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");
            string syncHook = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            string syncSingle = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.SingleSeat.cs");

            // A-P0-4: IsOnSandboxSyncThreadSafe + HoldsAiApiLock delegation
            Assert(metaEmp.Contains("internal static bool IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   metaEmp.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   metaEmp.Contains("return IsOnSandboxSyncThreadSafe();", StringComparison.Ordinal),
                "MetaEraL1Facts.EmpireInfo.cs must define IsOnSandboxSyncThreadSafe() backed by SnapshotSyncHook.IsOnSandboxSyncThread and delegate HoldsAiApiLock() to it.");

            // A-P0-4: SandboxCostCache reset lifecycle
            Assert(costCache.Contains("internal static class SandboxCostCache", StringComparison.Ordinal) &&
                   costCache.Contains("internal static void Reset()", StringComparison.Ordinal) &&
                   syncHook.Contains("SandboxCostCache.Reset();", StringComparison.Ordinal),
                "SandboxCostCache must exist and reset on session/cache invalidation.");

            // A-P0-4: Every mutating cost helper guarded + cached
            Assert(siegeMerge.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   siegeMerge.Contains("SandboxCostCache.", StringComparison.Ordinal),
                "SiegeDataMerge.cs must guard GetSiegeUnitPointCost with IsOnSandboxSyncThreadSafe() + SandboxCostCache.");
            Assert(armyCare.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   armyCare.Contains("SandboxCostCache.StoreUnitHealCost", StringComparison.Ordinal) &&
                   armyCare.Contains("SandboxCostCache.TryGetUnitHealCost", StringComparison.Ordinal),
                "SandboxAccess.ArmyCare.cs must guard mutating Heal/Upgrade cost helpers on Sandbox sync thread + SandboxCostCache.");
            Assert(!lateWar.Contains("FillHealUnitCost", StringComparison.Ordinal) &&
                   lateWar.Contains("FillResourceAccessInfoFor", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must replace mutating FillHealUnitCost with read-only FillResourceAccessInfoFor.");
            Assert(minorQuotes.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   minorQuotes.Contains("SandboxCostCache.", StringComparison.Ordinal),
                "MinorQuotes.cs must guard GetMinorTreatyCost with IsOnSandboxSyncThreadSafe() + SandboxCostCache.");
            Assert(legality.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   legalityPop.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   legalityPop.Contains("SandboxCostCache.StoreSettlementConstructibleCost", StringComparison.Ordinal),
                "SandboxLegalityAccess must guard mutating Treasury/ConstructibleHelper calls on Sandbox sync thread + SandboxCostCache.");
            Assert(wondersL1.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   wondersL1.Contains("SandboxCostCache.", StringComparison.Ordinal) &&
                   natProj.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal),
                "SandboxWondersL1Access & NationalProjectFacts must guard mutating cost helpers on Sandbox sync thread.");

            // A-P0-4: Dead TryEvaluateDistrictPlacement deleted
            Assert(!sandboxAccess.Contains("TryEvaluateDistrictPlacement", StringComparison.Ordinal) &&
                   !sandboxAccess.Contains("MiEvaluateDistrictPlacement", StringComparison.Ordinal),
                "Dead SandboxAccess.TryEvaluateDistrictPlacement must be deleted.");

            // A-P0-4: Single-seat sync thread dispatch
            Assert(syncSingle.Contains("TryWaitSingleSeatOnSyncThread", StringComparison.Ordinal) &&
                   syncSingle.Contains("ProcessPendingSingleSeatOnSyncThread", StringComparison.Ordinal),
                "SnapshotSyncHook.SingleSeat.cs must route single-seat captures through Sandbox sync thread queue.");

            // B-P0-2: Frame-tick cache hit in SnapshotSyncHook.Player(fresh: false)
            int playerIdx = syncHook.IndexOf("internal static PlayerObservation Player(", StringComparison.Ordinal);
            int playerEnd = syncHook.IndexOf("private static int? ReadLiveSandboxFrame()", playerIdx, StringComparison.Ordinal);
            Assert(playerIdx > 0 && playerEnd > playerIdx, "Player() bounds not found in SnapshotSyncHook.cs.");
            string playerBody = syncHook.Substring(playerIdx, playerEnd - playerIdx);
            Assert(playerBody.Contains("&& !fresh &&", StringComparison.Ordinal) &&
                   playerBody.Contains("matchesOverviewFrame", StringComparison.Ordinal) &&
                   playerBody.Contains("_cachedOverview != null && !_cachedOverviewStale", StringComparison.Ordinal) &&
                   playerBody.Contains("_cachedOverview.SandboxFrame == cached.View.Meta.SandboxFrame", StringComparison.Ordinal) &&
                   playerBody.Contains("if (matchesLiveFrame || matchesOverviewFrame)", StringComparison.Ordinal),
                "B-P0-2: SnapshotSyncHook.Player(fresh: false) must serve coherent cached views matching _cachedOverview.SandboxFrame even when liveGame.SandboxFrame ticked F -> F+1.");
        });

        run("R24-5 (A-P1-1..A-P1-4 + A-P2-1): ZeroRender synchronous L1 upgrades replacing 1Hz PresentationData", () =>
        {
            string root = FindRepoRoot();
            string ownQuote = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "OwnFormationQuote.cs");
            string stealth = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Stealth.cs");
            string natProj = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "NationalProjectFacts.cs");
            string wonders = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs");
            string v064 = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.V064Helpers.cs");
            string stateCore = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs");
            string deeds = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "CompetitiveDeedFacts.cs");
            string scenarioL1 = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "ScenarioL1Access.cs");
            string readiness = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ArmyReadiness.cs");
            string ownQueue = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "OwnQueuePresentation.cs");
            string legalityPop = ReadCode(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs");

            // A-P1-1: OwnFormationQuote uses synchronous AISnapshots.Game.MajorEmpires[seat] & zero PresentationData
            Assert(!ownQuote.Contains("PresentationData", StringComparison.Ordinal) &&
                   !ownQuote.Contains("GameUtils", StringComparison.Ordinal) &&
                   ownQuote.Contains("AISnapshots.Game", StringComparison.Ordinal) &&
                   ownQuote.Contains("MoneyStock", StringComparison.Ordinal) &&
                   ownQuote.Contains("FillResourceAccessInfoFor", StringComparison.Ordinal),
                "A-P1-1: OwnFormationQuote.cs must replace 1Hz GameUtils/PresentationData with synchronous AISnapshots.Game.MajorEmpires[seat] & read-only FillResourceAccessInfoFor.");

            // A-P1-2: CombatAndAirPreviews.Stealth uses synchronous EraDefinitionIndex > 0
            Assert(!stealth.Contains("ShowStealthFeatureFor", StringComparison.Ordinal) &&
                   stealth.Contains("AISnapshots.Game", StringComparison.Ordinal) &&
                   stealth.Contains("EraDefinitionIndex > 0", StringComparison.Ordinal),
                "A-P1-2: CombatAndAirPreviews.Stealth.cs must replace ShowStealthFeatureFor with synchronous EraDefinitionIndex > 0.");

            // A-P1-3: NationalProjectFacts & WondersProjects prefer synchronous L1 primary
            Assert(natProj.Contains("NationalProjects", StringComparison.Ordinal) &&
                   natProj.Contains("NationalProjectInfo", StringComparison.Ordinal) &&
                   wonders.Contains("SandboxWondersL1Access.TryGetEwcPoolRows", StringComparison.Ordinal),
                "A-P1-3: NationalProjectFacts & WondersProjects must read synchronous L1 pools before 1Hz PresentationData fallback.");

            // A-P1-4: OrderExecutorCore.V064Helpers checks MilitaryL1Pools first
            Assert(v064.Contains("MilitaryL1Pools.TryGetSquadronInfoPool", StringComparison.Ordinal) &&
                   v064.Contains("MilitaryL1Pools.TryGetArmyInfoPool", StringComparison.Ordinal),
                "A-P1-4: OrderExecutorCore.V064Helpers.cs must check frame-validated MilitaryL1Pools before 1Hz PresentationData.");

            // A-P2-1: GetFameRank prefers L1 -> gameSnap.FameRanksPerEmpire before uiInfo
            int fameStart = stateCore.IndexOf("private static int? GetFameRank(", StringComparison.Ordinal);
            int fameEnd = stateCore.IndexOf("private static string ResolveLiveGlobalEndGameStatus(", fameStart, StringComparison.Ordinal);
            Assert(fameStart > 0 && fameEnd > fameStart, "GetFameRank bounds not found.");
            string fameBody = stateCore.Substring(fameStart, fameEnd - fameStart);
            int idxL1 = fameBody.IndexOf("MetaEraL1Facts.TryReadFameRank(", StringComparison.Ordinal);
            int idxAi = fameBody.IndexOf("gameSnap.FameRanksPerEmpire", StringComparison.Ordinal);
            int idxUi = fameBody.IndexOf("uiInfo.Value.CurrentFameRank", StringComparison.Ordinal);
            Assert(idxL1 > 0 && idxAi > idxL1 && idxUi > idxAi,
                "A-P2-1: GetFameRank must order L1 FameRankingController -> AI FameRanksPerEmpire -> 1Hz uiInfo.");

            // A-P2-1: CompetitiveDeedFacts + ScenarioL1Access across all 4 ScenarioUtils callers
            Assert(deeds.Contains("ScenarioL1Access.AreCompetitiveDeedsEnabled()", StringComparison.Ordinal) &&
                   deeds.Contains("MetaEraL1Facts.TryReadFameGainBonus(", StringComparison.Ordinal) &&
                   scenarioL1.Contains("ScenarioController", StringComparison.Ordinal) &&
                   scenarioL1.Contains("ScenarioDefinition", StringComparison.Ordinal) &&
                   readiness.Contains("ScenarioL1Access.TryIsArmyActionEnabled(", StringComparison.Ordinal) &&
                   ownQueue.Contains("ScenarioL1Access.AreAffinitiesEnabled()", StringComparison.Ordinal) &&
                   legalityPop.Contains("ScenarioL1Access.IsActionEnabled(", StringComparison.Ordinal) &&
                   legalityPop.Contains("ScenarioL1Access.AreTechnologiesEnabled()", StringComparison.Ordinal) &&
                   legalityPop.Contains("ScenarioL1Access.AreCivicsEnabled()", StringComparison.Ordinal),
                "A-P2-1: CompetitiveDeedFacts, ArmyReadiness, OwnQueuePresentation & SandboxLegalityAccess.ProjectPopulation must prefer synchronous ScenarioL1Access / TryReadFameGainBonus.");
        });

        run("R24-6 (A-P1-5): ArmyCare CanHealNow requires damaged HealthRatio < 1f and HealFailureFlags == None", () =>
        {
            string armyCare = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "SandboxAccess.ArmyCare.cs");
            Assert(armyCare.Contains("u.HealthRatio.Value<1f", StringComparison.Ordinal) &&
                   armyCare.Contains("string.Equals(u.HealFailureFlags,\"None\",StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   armyCare.Contains("string.Equals(row.HealFailureFlags,\"None\",StringComparison.Ordinal)", StringComparison.Ordinal),
                "A-P1-5: SandboxAccess.ArmyCare.cs must require HealthRatio < 1f and HealFailureFlags == None for per-unit and army CanHealNow.");
            int unitLoopIdx = armyCare.IndexOf("foreach (var u in units)", StringComparison.Ordinal);
            int armyHealIdx = armyCare.IndexOf("row.CanHealNow=", unitLoopIdx, StringComparison.Ordinal);
            Assert(unitLoopIdx > 0 && armyHealIdx > unitLoopIdx,
                "A-P1-5: Army-level row.CanHealNow must be computed AFTER per-unit loop so full-health armies never emit CanHealNow=true.");
        });

        run("R24-7 (C-P0-3): NativeDescriptorEffectFormatter filters untranslated engine-bookkeeping properties & raw Source.* RPN formulas", () =>
        {
            string fmt = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs");
            foreach (string prop in new[]
                     {
                         "IsInternalUnitLeaderPriorityProperty",
                         "IsInternalEngineBookkeepingProperty",
                         "IsFilteredEngineBookkeepingFallbackLine",
                         "\"ExtensionDistrictsCount\"",
                         "\"MaxLifeTimeBeforeDecay\"",
                         "\"VisionHeight\"",
                         "\"TotalOutput\"",
                         "\"ResourceAccessProduced\"",
                         "\"Source.\"",
                         "\"<RPN>\""
                     })
            {
                Assert(fmt.Contains(prop, StringComparison.Ordinal),
                    $"C-P0-3: NativeDescriptorEffectFormatter.cs missing filter token `{prop}`.");
            }
            int appendIdx = fmt.IndexOf("private static void AppendFilteredDescriptorLines(", StringComparison.Ordinal);
            Assert(appendIdx > 0, "AppendFilteredDescriptorLines not found.");
            string appendBody = fmt.Substring(appendIdx);
            int cleanIdx = appendBody.IndexOf("MatchRulesExtractor.CleanRichText(pe.TranslationCache)", StringComparison.Ordinal);
            int emptyIdx = appendBody.IndexOf("if (string.IsNullOrEmpty(line))", cleanIdx, StringComparison.Ordinal);
            int bookIdx = appendBody.IndexOf("IsInternalEngineBookkeepingProperty(targetProp)", emptyIdx, StringComparison.Ordinal);
            Assert(cleanIdx > 0 && emptyIdx > cleanIdx && bookIdx > emptyIdx,
                "C-P0-3: Engine-bookkeeping filter must apply ONLY when TranslationCache is empty (preserving translated gameplay effects) and on decompiled fallback lines.");
        });

        run("R24-8 (B-P1-3 + B-P2-3 + A-P2-2): CanLiberateSettlement fallthrough, confirm_battle PlayerControl guard & EWC participation district metadata", () =>
        {
            string root = FindRepoRoot();

            // B-P1-3: OrderLiberateSettlement unconditionally checks CanLiberateSettlement
            string diag = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.CityAndEconomy.cs");
            int libStart = diag.IndexOf("case OrderLiberateSettlement liberate:", StringComparison.Ordinal);
            int libEnd = diag.IndexOf("case OrderChangeCapital capital:", libStart, StringComparison.Ordinal);
            Assert(libStart > 0 && libEnd > libStart, "OrderLiberateSettlement case not found.");
            string libBody = diag.Substring(libStart, libEnd - libStart);
            Assert(libBody.Contains("DepartmentOfTheInterior.CanDetachAllTerritories", StringComparison.Ordinal) &&
                   libBody.Contains("DepartmentOfTheInterior.CanLiberateSettlement", StringComparison.Ordinal) &&
                   !libBody.Contains("else", StringComparison.Ordinal),
                "B-P1-3: OrderLiberateSettlement must record CanLiberateSettlement unconditionally (no else branch).");

            // B-P2-3: PlayerBattleOrders guards confirm_battle consistently with instant_resolve_battle
            string battleOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs");
            Assert(battleOrders.Contains("bool confirm=key==\"confirm_battle\";", StringComparison.Ordinal) &&
                   battleOrders.Contains("if (confirm && !b.ViewerTurn.PlayerControlEnabled && !v.Meta.IsControlledByHuman)return Reject();", StringComparison.Ordinal) &&
                   battleOrders.Contains("if (confirm && !facts.ViewerTurn.PlayerControlEnabled && !v.Meta.IsControlledByHuman)return false;", StringComparison.Ordinal),
                "B-P2-3: PlayerBattleOrders must guard confirm_battle when !PlayerControlEnabled && !IsControlledByHuman both pre-dispatch and in Current().");

            // A-P2-2: MapAndSettlementExtractor.DistrictMeta resolves EmpireWideConstructionParticipationDefinition
            string distMeta = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.DistrictMeta.cs");
            Assert(distMeta.Contains("EmpireWideConstructionParticipationDefinition", StringComparison.Ordinal) &&
                   distMeta.Contains("EmpireWideConstructionReference", StringComparison.Ordinal) &&
                   distMeta.Contains("AISnapshots.Data?.ConstructibleDataPerName", StringComparison.Ordinal) &&
                   distMeta.Contains("ResolveEffectiveDistrictDefinition(def)", StringComparison.Ordinal),
                "A-P2-2: MapAndSettlementExtractor.DistrictMeta.cs must resolve EmpireWideConstructionParticipationDefinition via ConstructibleDataPerName.");
        });

        run("R24-9 (Hygiene): Strict C# 7.3, line caps, zero LocalEmpire / unauthorized EffectMapper / sk- secrets across all R24 files", () =>
        {
            string root = FindRepoRoot();
            var checkedFiles = new (string Rel, int Cap, bool StrictCs73NewFile)[]
            {
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.DistrictFailures.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Stealth.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/FormationMenus.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/OrderExecutorCore.V064Helpers.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/ArmyReadiness.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/ScenarioL1Access.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.EmpireInfo.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/OwnFormationQuote.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800, false),
                ("src/HumankindLLMBridge/Extractors/MinorQuotes.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs", 970, false),
                ("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/CompetitiveDeedFacts.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.DistrictMeta.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxAccess.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxWondersL1Access.cs", 980, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 980, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 980, false),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.DistrictFailures.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.CityInput.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/ArmyActionsGuard.cs", 980, true),
                ("src/PlayerScope/BridgeGuard/FormationMenu.cs", 980, false)
            };

            foreach (var (rel, cap, isNew) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R24 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secret strings.");

                if (isNew)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"New file {rel} must obey strict C# 7.3 syntax.");
                }
            }
        });
    }
}
