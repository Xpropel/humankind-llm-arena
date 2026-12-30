using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound16CUnrenderedDtoSurfacesTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 420)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r16c",
                LoadId = "load-r16c",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Americans", IsSelf = seat == 0, IsAlive = true, EraIndex = 6, Rank = 0 },
                    new() { EmpireIndex = 1, EmpireName = "Egyptians", IsSelf = seat == 1, IsAlive = true, EraIndex = 6, Rank = 1 },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true, EraIndex = 6, Rank = 2 },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", IsSelf = seat == 3, IsAlive = true, EraIndex = 6, Rank = 3 }
                }
            },
            Map = new MapVisionState
            {
                TotalWorldTiles = 76 * 43,
                ExploredTileCount = 1800,
                VisibleTileCount = 520,
                DetectedTileCount = 325,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 10,
                        Name = "Memphis",
                        OwnerEmpireIndex = seat,
                        SettlementGuid = 9001UL,
                        SettlementStatus = "City",
                        IsOwnedByCity = true,
                        ExploredRatio = 1f,
                        TotalTileCount = 24,
                        IsCoastal = true,
                        IsOcean = false,
                        VisualCenterTileIndex = 10 * 76 + 12,
                        VisualCenterColumn = 12,
                        VisualCenterRow = 10
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new()
                    {
                        TileIndex = 10 * 76 + 12,
                        Column = 12,
                        Row = 10,
                        TerritoryIndex = 10,
                        VisibilityState = "LiveVisible",
                        TerrainType = "TerrainType_Prairie",
                        IsWater = false
                    },
                    new()
                    {
                        TileIndex = 10 * 76 + 13,
                        Column = 13,
                        Row = 10,
                        TerritoryIndex = 10,
                        VisibilityState = "LiveVisible",
                        TerrainType = "TerrainType_Prairie",
                        IsWater = false
                    }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 5000f,
                MoneyStockExact = 5000m,
                InfluenceStock = 2000f,
                InfluenceStockExact = 2000m
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                GrievanceViewerEmpireIndex = seat,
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
        runTest("DeepR16C-1: MapAtlasLens and PromptCompaction surface MapVisionState.DetectedTileCount when >= 0 and omit cleanly when null or negative", () =>
        {
            var view = BuildBaseView(seat: 1);
            view.Map.DetectedTileCount = 325;

            string spatial = LiveMapDatabase.BuildCompactPromptSpatialIndex(view);
            string atlas = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
            string compact = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view);

            Assert(spatial.Contains(" | StealthDetected `325`", StringComparison.Ordinal),
                $"BuildCompactPromptSpatialIndex must surface DetectedTileCount=325.\n{spatial}");
            Assert(atlas.Contains(" | StealthDetected `325`", StringComparison.Ordinal),
                $"ExecuteMapAtlas Coverage line must surface DetectedTileCount=325.\n{atlas}");
            Assert(compact.Contains(" | StealthDetected=325", StringComparison.Ordinal),
                $"BuildCompactSpatialIndexForPrompt must surface DetectedTileCount=325.\n{compact}");

            // Native 0 must be preserved distinctly from null.
            view.Map.DetectedTileCount = 0;
            string spatialZero = LiveMapDatabase.BuildCompactPromptSpatialIndex(view);
            string atlasZero = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
            string compactZero = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view);
            Assert(spatialZero.Contains(" | StealthDetected `0`", StringComparison.Ordinal) &&
                   atlasZero.Contains(" | StealthDetected `0`", StringComparison.Ordinal) &&
                   compactZero.Contains(" | StealthDetected=0", StringComparison.Ordinal),
                $"Native DetectedTileCount=0 must be displayed on all three map summaries.\nSpatial:\n{spatialZero}\nAtlas:\n{atlasZero}\nCompact:\n{compactZero}");

            // Null (unobserved/legacy) and negative sentinels must be omitted cleanly.
            foreach (int? absent in new int?[] { null, -1 })
            {
                view.Map.DetectedTileCount = absent;
                string sAbsent = LiveMapDatabase.BuildCompactPromptSpatialIndex(view);
                string aAbsent = LiveMapDatabase.ExecuteMapAtlas(view, "all", null);
                string cAbsent = TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(view);
                Assert(!sAbsent.Contains("StealthDetected", StringComparison.Ordinal) &&
                       !aAbsent.Contains("StealthDetected", StringComparison.Ordinal) &&
                       !cAbsent.Contains("StealthDetected", StringComparison.Ordinal),
                    $"DetectedTileCount={absent?.ToString() ?? "null"} must be omitted cleanly without masking as 0.");
            }
        });

        runTest("DeepR16C-2: MilitaryAndDiplomacyPanels.Minor surfaces MercenaryUnitSummaryDto.CombatStrengthExact when > 0, omits null/0, and preserves DeepRound04D substrings", () =>
        {
            var view = BuildBaseView(seat: 0);
            var army = new RentableMercenaryArmyDto
            {
                ArmyGuid = 7701UL,
                Column = 12,
                Row = 10,
                CombatStrength = 68.5f,
                CombatStrengthExact = 68.5m,
                UnitCount = 4,
                RentCost = 180f,
                RentCostExact = 180m,
                LiveRentQuote = true,
                RentFailureFlags = "None",
                CanRentNow = true,
                IsDefenderArmy = true,
                RentDurationTurns = 15,
                Units = new List<MercenaryUnitSummaryDto>
                {
                    new() { DefinitionName = "Unit_Era2_Swordsman", LocalizedName = "Swordsmen", HealthPercent = 85f, CombatStrengthExact = 24m },
                    new() { DefinitionName = "Unit_Era2_Archer", LocalizedName = "Archers", HealthPercent = 100f, CombatStrengthExact = 20.5m },
                    new() { DefinitionName = "Unit_Era2_Scout", LocalizedName = "Scout", HealthPercent = null, CombatStrengthExact = 18m },
                    new() { DefinitionName = "Unit_Era2_Spearman", LocalizedName = "Spearmen", HealthPercent = 70f, CombatStrengthExact = null },
                    new() { DefinitionName = "Unit_Era2_Zero", LocalizedName = "Recruits", HealthPercent = 60f, CombatStrengthExact = 0m }
                }
            };
            var minor = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 8,
                Name = "Hittites",
                Status = "Zenith",
                CurrentPermission = "AllowHire",
                RentableArmies = new List<RentableMercenaryArmyDto> { army }
            };
            view.Diplomacy.KnownMinorFactions.Add(minor);

            string status = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, army);
            string panel = EnginePanelInspector.FormatMinorsOnlyPanel(view);

            // Preserve all DeepRound04D substrings AND surface per-unit CombatStrengthExact.
            Assert(status.Contains("Duration=15t", StringComparison.Ordinal) &&
                   status.Contains("Defender=True", StringComparison.Ordinal) &&
                   status.Contains("Roster=[", StringComparison.Ordinal) &&
                   status.Contains("Swordsmen", StringComparison.Ordinal) &&
                   status.Contains("85%HP, Str=24)", StringComparison.Ordinal) &&
                   status.Contains("Archers", StringComparison.Ordinal) &&
                   status.Contains("100%HP, Str=20.5)", StringComparison.Ordinal) &&
                   status.Contains("Scout", StringComparison.Ordinal) &&
                   status.Contains("(Str=18)", StringComparison.Ordinal) &&
                   status.Contains("Spearmen", StringComparison.Ordinal) &&
                   status.Contains("(70%HP)", StringComparison.Ordinal) &&
                   status.Contains("Recruits", StringComparison.Ordinal) &&
                   status.Contains("(60%HP)", StringComparison.Ordinal) &&
                   !status.Contains("70%HP, Str=", StringComparison.Ordinal) &&
                   !status.Contains("60%HP, Str=", StringComparison.Ordinal),
                $"Mercenary unit CombatStrengthExact rendering mismatch:\n{status}");

            Assert(panel.Contains("85%HP, Str=24)", StringComparison.Ordinal) &&
                   panel.Contains("100%HP, Str=20.5)", StringComparison.Ordinal),
                $"FormatMinorsOnlyPanel must carry mercenary unit strength display:\n{panel}");
        });

        runTest("DeepR16C-3: WarAndVassalPanels.ConflictLine surfaces EmbassyConflictDto.OwnerIsLiege (You=Liege vs You=Vassal) on VassalToLiege relations, omits null/non-vassalage, and enforces viewer/FoW scope", () =>
        {
            // (a) E1 is Liege of E2 -> OwnerIsLiege=true -> VassalRole=`You=Liege`
            var e1View = BuildBaseView(seat: 1);
            var relAsLiege = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Brazilians",
                OtherFactionName = "Civilization_Era6_Brazilians",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "VassalToLiege",
                IsAtWar = false,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    RelationState = "VassalToLiege",
                    EffectiveState = "VassalToLiege",
                    OwnerIsLiege = true,
                    CrisisStatus = "None"
                }
            };
            e1View.Diplomacy.MajorRelations.Add(relAsLiege);
            string liegeConflict = EnginePanelInspector.ConflictLine(e1View, relAsLiege, detail: false);
            string liegePanel = EnginePanelInspector.InspectPanel(e1View, "diplomacy", "2");
            Assert(liegeConflict.Contains("VassalRole=`You=Liege`", StringComparison.Ordinal) &&
                   !liegeConflict.Contains("You=Vassal", StringComparison.Ordinal) &&
                   liegePanel.Contains("VassalRole=`You=Liege`", StringComparison.Ordinal),
                $"Liege perspective must show VassalRole=`You=Liege`.\nConflict:\n{liegeConflict}\nPanel:\n{liegePanel}");

            // (b) E2 is Vassal of E1 -> OwnerIsLiege=false -> VassalRole=`You=Vassal`
            var e2View = BuildBaseView(seat: 2);
            var relAsVassal = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Egyptians",
                OtherFactionName = "Civilization_Era6_Egyptians",
                OtherEraIndex = 6,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "VassalToLiege",
                IsAtWar = false,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 2,
                    PartnerEmpireIndex = 1,
                    RelationState = "VassalToLiege",
                    EffectiveState = "VassalToLiege",
                    OwnerIsLiege = false,
                    CrisisStatus = "None"
                }
            };
            e2View.Diplomacy.MajorRelations.Add(relAsVassal);
            string vassalConflict = EnginePanelInspector.ConflictLine(e2View, relAsVassal, detail: true);
            Assert(vassalConflict.Contains("VassalRole=`You=Vassal`", StringComparison.Ordinal) &&
                   !vassalConflict.Contains("You=Liege", StringComparison.Ordinal),
                $"Vassal perspective must show VassalRole=`You=Vassal`.\nConflict:\n{vassalConflict}");

            // (c) Null OwnerIsLiege -> cleanly omitted (never assumes false/You=Vassal)
            relAsVassal.Conflict.OwnerIsLiege = null;
            Assert(!EnginePanelInspector.ConflictLine(e2View, relAsVassal, detail: true).Contains("VassalRole", StringComparison.Ordinal),
                "Null OwnerIsLiege must omit VassalRole rather than fabricating You=Vassal.");

            // (d) Non-vassalage state -> omitted even if OwnerIsLiege is populated
            relAsLiege.DiplomaticState = "Peace";
            relAsLiege.Conflict.RelationState = "Peace";
            relAsLiege.Conflict.EffectiveState = "Peace";
            Assert(!EnginePanelInspector.ConflictLine(e1View, relAsLiege, detail: true).Contains("VassalRole", StringComparison.Ordinal),
                "Non-vassalage relation must not emit VassalRole.");

            // (e) Cross-seat mismatch -> ConflictVisible rejects and returns empty string
            relAsLiege.DiplomaticState = relAsLiege.Conflict.RelationState = relAsLiege.Conflict.EffectiveState = "VassalToLiege";
            relAsLiege.Conflict.ViewerEmpireIndex = 3;
            Assert(EnginePanelInspector.ConflictLine(e1View, relAsLiege, detail: true).Length == 0,
                "Foreign viewer Conflict row must stay hidden by ConflictVisible.");
        });

        runTest("DeepR16C-4: CityBuildMenuFormatters badges live Unicity and VisibilityConstraint purely from DTO without hardcoding district names", () =>
        {
            var view = BuildBaseView(seat: 1);
            int tile1 = 10 * 76 + 12;
            int tile2 = 10 * 76 + 13;

            var customTerrVision = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Custom_TestFixture",
                LocalizedName = "Custom Relay",
                Category = "Extension",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 400f,
                ProductionCostExact = 400m,
                IsPositionable = true,
                Unicity = "OnePerTerritory",
                VisibilityConstraint = "True",
                VisibilityStatus = "Visible",
                EffectLines = new List<string> { "+3 Food per Territory" }, // "per Territory" yield scaling must NOT suppress [1/Terr]!
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tile1, Column = 12, Row = 10, TerritoryIndex = 10 }
                }
            };
            var customEmpireCap = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Custom_EmpireHub",
                LocalizedName = "Empire Hub",
                Category = "Extension",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 600f,
                ProductionCostExact = 600m,
                IsPositionable = true,
                Unicity = "OnePerEmpire",
                VisibilityConstraint = "Any",
                VisibilityStatus = "Visible",
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tile2, Column = 13, Row = 10, TerritoryIndex = 10 }
                }
            };
            var customAlreadyMentioned = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Custom_Dedup",
                LocalizedName = "Dedup Quarter",
                Category = "Extension",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 300f,
                IsPositionable = true,
                Unicity = "OnePerTerritory",
                VisibilityConstraint = "Any",
                EffectLines = new List<string> { "+5 Industry; Limit: 1 per Territory" },
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tile1, Column = 12, Row = 10, TerritoryIndex = 10 }
                }
            };
            var plainUnlimited = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Industry",
                LocalizedName = "Makers Quarter",
                Category = "Extension",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 200f,
                IsPositionable = true,
                Unicity = "Any",
                VisibilityConstraint = "Any",
                VisibilityStatus = "Visible",
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = tile1, Column = 12, Row = 10, TerritoryIndex = 10 }
                }
            };

            // Direct helper unit assertions
            Assert(EnginePanelInspector.FormatCatalogConstraintBadges(customTerrVision, "+3 Food per Territory") == " [1/Terr] [NeedsLiveVision]",
                $"Expected '[1/Terr] [NeedsLiveVision]' without suppressing on yield prose, got '{EnginePanelInspector.FormatCatalogConstraintBadges(customTerrVision, "+3 Food per Territory")}'");
            Assert(EnginePanelInspector.FormatCatalogConstraintBadges(customEmpireCap) == " [1/Empire]",
                $"Expected '[1/Empire]' for OnePerEmpire + VisibilityConstraint=Any, got '{EnginePanelInspector.FormatCatalogConstraintBadges(customEmpireCap)}'");
            Assert(EnginePanelInspector.FormatCatalogConstraintBadges(customAlreadyMentioned, "+5 Industry; Limit: 1 per Territory") == string.Empty,
                "Row prose already mentioning '1 per Territory' must not duplicate [1/Terr].");
            Assert(EnginePanelInspector.FormatCatalogConstraintBadges(plainUnlimited) == string.Empty &&
                   EnginePanelInspector.FormatCatalogConstraintBadges(new AvailableConstructionDto { Unicity = "None" }) == string.Empty &&
                   EnginePanelInspector.FormatCatalogConstraintBadges(new AvailableConstructionDto { Unicity = "Multiple" }) == string.Empty &&
                   EnginePanelInspector.FormatCatalogConstraintBadges(null) == string.Empty,
                "Any/None/Multiple/null Unicity and VisibilityConstraint=Any must emit empty badges.");
            Assert(EnginePanelInspector.FormatCatalogConstraintBadges(new AvailableConstructionDto { Unicity = "OnePerWorld" }) == " [1/World]" &&
                   EnginePanelInspector.FormatCatalogConstraintBadges(new AvailableConstructionDto { Unicity = "OnePerSettlement" }) == " [1/City]" &&
                   EnginePanelInspector.FormatCatalogConstraintBadges(new AvailableConstructionDto { VisibilityConstraint = "True" }) == " [NeedsLiveVision]",
                "OnePerWorld, OnePerSettlement, and VisibilityConstraint='True' must map cleanly.");

            var city = new SettlementCompleteState
            {
                SettlementGuid = 9001UL,
                Name = "Memphis",
                Status = "City",
                IsCapital = true,
                Column = 12,
                Row = 10,
                MainTerritoryIndex = 10,
                AttachedTerritoryIndices = new List<int> { 10 },
                Population = 12f,
                StabilityCurrent = 90f,
                StabilityTarget = 90f,
                Yields = new FimsDto { Industry = 100f },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    customTerrVision,
                    customEmpireCap,
                    customAlreadyMentioned,
                    plainUnlimited
                }
            };
            view.Settlements.Add(city);

            string fullCatalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, compactMode: false);
            string compactCatalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, compactMode: true);
            string summary = EnginePanelInspector.FormatCityCompactBuildSummary(city, view);

            Assert(fullCatalog.Contains("Custom Relay (`Extension_Custom_TestFixture`) [1/Terr] [NeedsLiveVision]", StringComparison.Ordinal) &&
                   fullCatalog.Contains("Empire Hub (`Extension_Custom_EmpireHub`) [1/Empire]", StringComparison.Ordinal) &&
                   fullCatalog.Contains("Dedup Quarter (`Extension_Custom_Dedup`) |", StringComparison.Ordinal) &&
                   !fullCatalog.Contains("Dedup Quarter (`Extension_Custom_Dedup`) [1/Terr]", StringComparison.Ordinal) &&
                   fullCatalog.Contains("(`Extension_Base_Industry`) |", StringComparison.Ordinal) &&
                   !fullCatalog.Contains("(`Extension_Base_Industry`) [", StringComparison.Ordinal),
                $"Full build catalog constraint badges mismatch:\n{fullCatalog}");

            Assert(compactCatalog.Contains("Custom Relay (`Extension_Custom_TestFixture`) [1/Terr] [NeedsLiveVision]", StringComparison.Ordinal) &&
                   compactCatalog.Contains("Empire Hub (`Extension_Custom_EmpireHub`) [1/Empire]", StringComparison.Ordinal) &&
                   compactCatalog.Contains("Dedup Quarter (`Extension_Custom_Dedup`) |", StringComparison.Ordinal) &&
                   !compactCatalog.Contains("Dedup Quarter (`Extension_Custom_Dedup`) [1/Terr]", StringComparison.Ordinal) &&
                   compactCatalog.Contains("(`Extension_Base_Industry`) |", StringComparison.Ordinal) &&
                   !compactCatalog.Contains("(`Extension_Base_Industry`) [", StringComparison.Ordinal),
                $"Compact build catalog constraint badges mismatch:\n{compactCatalog}");

            Assert(summary.Contains("`Extension_Custom_TestFixture`", StringComparison.Ordinal) &&
                   summary.Contains("[1/Terr] [NeedsLiveVision]", StringComparison.Ordinal) &&
                   summary.Contains("[1/Empire]", StringComparison.Ordinal),
                $"Compact build summary must carry constraint badges on districts:\n{summary}");
        });

        runTest("DeepR16C-5: Strict Round 16C line caps (Minor & BuildMenu <= 975, others <= 980) and zero LocalEmpire/EffectMapper in owned runtime files", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Map/MapAtlasLens.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/PromptCompaction.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 975, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound16CUnrenderedDtoSurfacesTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 16C owned file: {relPath}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 16C owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 16C runtime file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
