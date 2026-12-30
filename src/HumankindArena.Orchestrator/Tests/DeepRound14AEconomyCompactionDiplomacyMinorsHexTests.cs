using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound14AEconomyCompactionDiplomacyMinorsHexTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 2) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r14a",
                LoadId = "load-r14a",
                SandboxFrame = 6100,
                Turn = turn,
                WorldWidth = 60,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Assyrians", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true }
                    // E3 intentionally unmet unless added
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 1,
                CurrentFactionName = "Civilization_Era1_Mycenaeans",
                CurrentFactionLocalizedName = "Mycenaeans"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                MoneyStockExact = 500m,
                MoneyNet = 25f,
                MoneyNetExact = 25m,
                InfluenceStock = 300f,
                InfluenceStockExact = 300m,
                InfluenceNet = 15f,
                CityCap = 4,
                CityCountingTowardCap = 1
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = false
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = 60 * 40
            }
        };

    private static EmpireResourceStateDto ZeroResource(string id, string mapId, string title, bool isStrategic) =>
        new()
        {
            Name = id,
            MapResourceName = mapId,
            LocalizedName = title,
            IsStrategic = isStrategic,
            HasAppeared = true,
            IsDiscovered = true,
            HaveGodAccess = false,
            IsExtractionUnlocked = false,
            TotalAccessCount = 0f,
            TotalAccessCountExact = 0m,
            DepositsInOwnTerritories = 0,
            ExtractedInOwnTerritories = 0,
            ProducedAccessCount = 0m,
            BuyableAccesses = 0,
            WondrousOwnerEmpireIndex = -1,
            IsWondrous = false,
            HasResourceSupremacy = false
        };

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
        runTest("DeepR14A-1: Economy zero-activity resource compaction collapses >=4 zero rows by Strategic/Luxury while preserving <4 verbatim and never collapsing unobserved null access", () =>
        {
            // (a) Threshold guard: 3 zero-activity resources (< 4) stay expanded verbatim!
            var smallView = BuildBaseView(seat: 0, turn: 2);
            smallView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                ZeroResource("TestStrat01", "TestMap41", "AlphaOre", isStrategic: true),
                ZeroResource("TestStrat02", "TestMap42", "BetaAlloy", isStrategic: true),
                ZeroResource("TestLux01", "TestMap11", "AmberSpice", isStrategic: false)
            };
            string smallPanel = EnginePanelInspector.InspectPanel(smallView, "economy", null);
            Assert(smallPanel.Contains("ResourceId=`TestStrat01`", StringComparison.Ordinal) &&
                   smallPanel.Contains("ResourceId=`TestStrat02`", StringComparison.Ordinal) &&
                   smallPanel.Contains("ResourceId=`TestLux01`", StringComparison.Ordinal) &&
                   !smallPanel.Contains("Inactive / Unaccessed", StringComparison.Ordinal),
                $"<4 zero-activity resources must stay expanded verbatim:\n{smallPanel}");

            // (b) >=4 zero-activity resources collapse into crisp Strategic + Luxury lines
            var bigView = BuildBaseView(seat: 0, turn: 2);
            bigView.Economy.Resources = new List<EmpireResourceStateDto>
            {
                ZeroResource("TestStrat01", "TestMap41", "AlphaOre", isStrategic: true),
                ZeroResource("TestStrat02", "TestMap42", "BetaAlloy", isStrategic: true),
                ZeroResource("TestLux01", "TestMap11", "AmberSpice", isStrategic: false),
                ZeroResource("TestLux02", "TestMap12", "CoralDye", isStrategic: false),
                ZeroResource("TestLux03", "TestMap13", "JadeTea", isStrategic: false),
                // Unobserved TotalAccessCount == null must NEVER be collapsed as zero!
                new()
                {
                    Name = "TestLux04", MapResourceName = "TestMap14", LocalizedName = "OpalSilk",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    TotalAccessCount = null, TotalAccessCountExact = null
                }
            };
            Assert(!EnginePanelInspector.IsZeroActivityResource(bigView, bigView.Economy.Resources[^1]),
                "Unobserved null TotalAccessCount must never classify as zero-activity.");

            string bigPanel = EnginePanelInspector.InspectPanel(bigView, "economy", null);
            Assert(bigPanel.Contains("- **Inactive / Unaccessed Strategic (2)**: AlphaOre, BetaAlloy (0 access, 0 own deposits, 0 foreign offers)", StringComparison.Ordinal) &&
                   bigPanel.Contains("- **Inactive / Unaccessed Luxury (3)**: AmberSpice, CoralDye, JadeTea (0 access, 0 own deposits, 0 foreign offers)", StringComparison.Ordinal) &&
                   !bigPanel.Contains("ResourceId=`TestStrat01`", StringComparison.Ordinal) &&
                   !bigPanel.Contains("ResourceId=`TestLux01`", StringComparison.Ordinal) &&
                   bigPanel.Contains("ResourceId=`TestLux04`", StringComparison.Ordinal) &&
                   bigPanel.Contains("TotalAccess=`unknown`", StringComparison.Ordinal),
                $">=4 zero-activity resources must collapse cleanly while keeping unobserved null-access row expanded:\n{bigPanel}");

            // (c) Unobserved living foreign partner market switches suffix honestly instead of claiming 0 foreign offers
            bigView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Assyrians",
                OtherIsAlive = true,
                ExternalTrade = null
            });
            string unobsMarketPanel = EnginePanelInspector.InspectPanel(bigView, "economy", null);
            Assert(unobsMarketPanel.Contains("(0 access, 0 own deposits, 0 active known foreign offers)", StringComparison.Ordinal),
                $"Unobserved living partner market must not falsely claim 0 foreign offers:\n{unobsMarketPanel}");
        });

        runTest("DeepR14A-2: Economy compaction keeps active, own-deposit, trade-offer, wondrous, and manufactory-eligible resources fully expanded", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 120);
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Assyrians",
                OtherIsAlive = true,
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "TestLux15", ResourceType = "TestMap15", LocalizedName = "LotusTea",
                            IsStrategic = false, AvailableCount = 2, PurchasedCount = 0, SharedCount = 0,
                            IncreaseTradeFailures = "MissingAgreement"
                        }
                    }
                }
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 5,
                OwnerEmpireIndex = 0,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { DepositIndex = 1, TileIndex = 42, TerritoryIndex = 5, OwnerEmpireIndex = 0, ResourceName = "TestMap43", HasExtractor = false, ExtractorStateKnown = true }
                }
            });

            var ownDepositRes = ZeroResource("TestStrat03", "TestMap43", "CobaltOre", isStrategic: true); // 0 access, 0 DepositsInOwnTerritories, but map deposit owned by viewer!
            var ownDepositCountRes = ZeroResource("TestLux16", "TestMap16", "IndigoDye", isStrategic: false);
            ownDepositCountRes.DepositsInOwnTerritories = 1;
            var foreignOfferRes = ZeroResource("TestLux15", "TestMap15", "LotusTea", isStrategic: false); // AvailableCount=2 even with IncreaseTradeFailures
            var supremacyEligibleRes = ZeroResource("TestLux26", "TestMap26", "SunAmber", isStrategic: false);
            supremacyEligibleRes.HasResourceSupremacy = true;
            supremacyEligibleRes.WondrousDefinitionName = "Extension_Wondrous_TestMap26";
            supremacyEligibleRes.WondrousTechnologyResearched = true;
            var knownWondrousRes = ZeroResource("TestLux25", "TestMap25", "RoyalGold", isStrategic: false);
            knownWondrousRes.WondrousOwnerEmpireIndex = 1;
            knownWondrousRes.WondrousDefinitionName = "Extension_Wondrous_TestMap25";
            var activeAccessRes = ZeroResource("TestStrat01", "TestMap41", "AlphaOre", isStrategic: true);
            activeAccessRes.TotalAccessCount = 2f;
            activeAccessRes.TotalAccessCountExact = 2m;
            activeAccessRes.ProducedAccessCount = 2m;

            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                activeAccessRes,
                ownDepositRes,
                ownDepositCountRes,
                foreignOfferRes,
                supremacyEligibleRes,
                knownWondrousRes,
                ZeroResource("TestLux01", "TestMap01", "RubySpice", isStrategic: false),
                ZeroResource("TestLux02", "TestMap02", "CedarIncense", isStrategic: false),
                ZeroResource("TestLux03", "TestMap03", "BlackGlass", isStrategic: false),
                ZeroResource("TestLux04", "TestMap04", "FineChina", isStrategic: false)
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(panel.Contains("ResourceId=`TestStrat01`", StringComparison.Ordinal) &&
                   panel.Contains("ResourceId=`TestStrat03`", StringComparison.Ordinal) &&
                   panel.Contains("ResourceId=`TestLux16`", StringComparison.Ordinal) &&
                   panel.Contains("ResourceId=`TestLux15`", StringComparison.Ordinal) &&
                   panel.Contains("ResourceId=`TestLux26`", StringComparison.Ordinal) &&
                   panel.Contains("ResourceId=`TestLux25`", StringComparison.Ordinal) &&
                   panel.Contains("- **Inactive / Unaccessed Luxury (4)**: RubySpice, CedarIncense, BlackGlass, FineChina (0 access, 0 own deposits, 0 foreign offers)", StringComparison.Ordinal) &&
                   !panel.Contains("ResourceId=`TestLux01`", StringComparison.Ordinal) &&
                   !panel.Contains("ResourceId=`TestLux04`", StringComparison.Ordinal),
                $"Active/deposit/offer/supremacy/wondrous resources must remain expanded while 4 truly zero rows collapse:\n{panel}");
        });

        runTest("DeepR14A-3: Vassalage zero-state line, OccupiedByOthers= rename, and Base Equilibrium (after ideologies/traits) label", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 200);

            // (a) Pre-contact (0 MajorRelations) -> FormatLiegeVassalStatusLine stays empty
            Assert(EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy) == string.Empty,
                "0 MajorRelations must not emit a Vassalage zero-state line.");

            // Dead-only peer -> stays empty
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Assyrians", OtherIsAlive = false, IsFullyKnown = true, DiplomaticState = "Peace"
            });
            Assert(EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy) == string.Empty,
                "Dead-only MajorRelations must not emit a Vassalage zero-state line.");

            // Living peer with zero Liege/Vassal links -> emits explicit zero-state Vassalage line
            view.Diplomacy.MajorRelations[0].OtherIsAlive = true;
            const string expectedZeroVassal = "- **Vassalage**: No active Liege/Vassal relationships among known living empires.";
            Assert(EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy) == expectedZeroVassal,
                $"Expected zero-state Vassalage line; got '{EnginePanelInspector.FormatLiegeVassalStatusLine(view.Diplomacy)}'");

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipPanel.Contains(expectedZeroVassal, StringComparison.Ordinal),
                $"Diplomacy panel must include zero-state Vassalage line when living peers exist:\n{dipPanel}");

            // (b) OccupiedByOthers=[...] rename on Pre-War Impact
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 12, Name = "Muscovy", SettlementName = "Moscow", OwnerEmpireIndex = 0 });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 7001UL, Name = "Moscow", Status = "City", CityFlags = "Captured", OriginalEmpireIndex = 1, MainTerritoryIndex = 12
            });
            view.Diplomacy.MajorRelations[0].DiplomaticState = "War";
            view.Diplomacy.MajorRelations[0].IsAtWar = true;
            view.Diplomacy.MajorRelations[0].KnownPartnerOccupiedCityTerritoryCount = 1;
            string preWar = EnginePanelInspector.FormatPreWarImpactLine(view, view.Diplomacy.MajorRelations[0]);
            Assert(preWar.Contains("OccupiedByOthers=[Moscow (Terr#12, held by YOU)]", StringComparison.Ordinal) &&
                   !preWar.Contains("Occupied=[", StringComparison.Ordinal),
                $"Pre-War Impact must use OccupiedByOthers=[...] instead of Occupied=[...]:\n{preWar}");

            // (c) Base Equilibrium (after ideologies/traits) on :morale panel
            var moraleResp = new DiplomaticDetailResponse
            {
                SandboxFrame = 6101,
                MyMorale = new MoraleSideBreakdownDto { EmpireIndex = 0, OpponentEmpireIndex = 1, MoraleExact = 62m, MaxMoraleExact = 100m, DefaultMoraleExact = 55m, BonusDefaultMoraleFromAffinityExact = 5m },
                TheirMorale = new MoraleSideBreakdownDto { EmpireIndex = 1, OpponentEmpireIndex = 0, MoraleExact = 48m, MaxMoraleExact = 100m, DefaultMoraleExact = 50m, BonusDefaultMoraleFromAffinityExact = 0m }
            };
            string moralePanel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(view, view.Diplomacy.MajorRelations[0], moraleResp);
            Assert(moralePanel.Contains("Base Equilibrium (after ideologies/traits): `55` (Base=`50`, AffinityBonus=`+5`)", StringComparison.Ordinal) &&
                   moralePanel.Contains("Base Equilibrium (after ideologies/traits): `50`", StringComparison.Ordinal) &&
                   !moralePanel.Contains("Equilibrium (Default)", StringComparison.Ordinal),
                $"Morale breakdown panel must rename Equilibrium (Default) to Base Equilibrium (after ideologies/traits):\n{moralePanel}");
        });

        runTest("DeepR14A-4: Cityless rebel minors suppress embedded lifecycle legend, drop MyPatronageStock tail while keeping DeepR13C prefix, and suppress dead FormatSphereAndMinor tables", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 356);
            var rebel = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 7,
                Name = " Rebels from the Brazilians ",
                Status = "Young",
                EraIndex = 6,
                IsPeaceful = false,
                HomeStatus = "POI",
                RemainingLifeTurns = 0f,
                RemainingLifeTurnsExact = 0m,
                MyPatronageStock = 0f,
                MyPatronageStockExact = 0m,
                TotalPatronage = 0f,
                TotalPatronageExact = 0m,
                CurrentPermission = "None",
                PatronizeFailures = "NoCity",
                TerritoryIndices = new List<int>()
            };
            view.Diplomacy.KnownMinorFactions.Add(rebel);

            // (a) Rebel-only diplomacy panel: NO lifecycle legend, NO MyPatronageStock/AllEmpiresPool/Permission tail, exact DeepR13C prefix preserved!
            string rebelOnlyDip = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(!rebelOnlyDip.Contains("Independent Peoples Lifecycle", StringComparison.Ordinal) &&
                   rebelOnlyDip.Contains("**`minorId=7` Rebels from the Brazilians** | Peaceful=`False`, [Cityless Rebel — Patronage/Treaties unavailable], Era=`6`, Terrs=[], Contact/PatronizeFlags=`NoCity`", StringComparison.Ordinal) &&
                   rebelOnlyDip.Contains("City-less hostile Rebels/Raiders (`NoCity`)", StringComparison.Ordinal) &&
                   !rebelOnlyDip.Contains("MyPatronageStock=", StringComparison.Ordinal) &&
                   !rebelOnlyDip.Contains("AllEmpiresPool=", StringComparison.Ordinal) &&
                   !rebelOnlyDip.Contains("Permission=`None`", StringComparison.Ordinal),
                $"Rebel-only embedded diplomacy minors section must omit lifecycle legend and dead patronage tail:\n{rebelOnlyDip}");

            // (b) Mixed view (rebel + settled minor): lifecycle legend returns, settled minor keeps MyPatronageStock, rebel stays clean
            var settled = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Minoans",
                Status = "Zenith",
                EraIndex = 3,
                IsPeaceful = true,
                HomeStatus = "City",
                RemainingLifeTurns = 24f,
                RemainingLifeTurnsExact = 24m,
                MyPatronageStock = 40f,
                MyPatronageStockExact = 40m,
                TotalPatronage = 100f,
                TotalPatronageExact = 100m,
                CurrentPermission = "OpenContact",
                PatronizeFailures = "None",
                TerritoryIndices = new List<int> { 12 }
            };
            view.Diplomacy.KnownMinorFactions.Add(settled);
            string mixedDip = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            string[] dipLines = mixedDip.Split('\n');
            string rebelLine = dipLines.Single(l => l.Contains("`minorId=7`", StringComparison.Ordinal));
            string settledLine = dipLines.Single(l => l.Contains("`minorId=5`", StringComparison.Ordinal));
            Assert(mixedDip.Contains("Independent Peoples Lifecycle", StringComparison.Ordinal) &&
                   !rebelLine.Contains("MyPatronageStock=", StringComparison.Ordinal) &&
                   settledLine.Contains("MyPatronageStock=`40`", StringComparison.Ordinal) &&
                   settledLine.Contains("AllEmpiresPool=`100`", StringComparison.Ordinal),
                $"Mixed diplomacy panel must show lifecycle legend and keep settled patronage while stripping rebel tail:\n{mixedDip}");

            // (c) NativeEmpirePreviewPanels FormatSphereAndMinor suppresses dead breakdown/stocks for cityless rebel and keeps them for settled minor
            var rebelResp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Viewer = 0, GameId = "game-r14a", LoadId = "load-r14a", Turn = 356, Kind = EmpirePreviewChecks.SphereMinorKind, MinorEmpireIndex = 7 },
                SandboxFrame = 6102, Succeeded = true, RequestStatus = "Completed",
                SphereAndMinor = new SphereAndMinorPreviewDto
                {
                    MinorEmpireIndex = 7,
                    PatronageNetLines = new List<NativeBreakdownLineDto>(),
                    KnownEmpirePatronageStocks = new List<EmpirePatronageStockDto>
                    {
                        new() { EmpireIndex = 0, PatronageStockExact = 0m },
                        new() { EmpireIndex = 1, PatronageStockExact = 0m }
                    }
                }
            };
            string rebelPreview = NativeEmpirePreviewPanels.Format(view, rebelResp);
            Assert(rebelPreview.Contains("Cityless Rebel Band (`PatronizeFailures=NoCity`)", StringComparison.Ordinal) &&
                   rebelPreview.Contains("no patronage pool", StringComparison.Ordinal) &&
                   rebelPreview.Contains("patronage tiers", StringComparison.Ordinal) &&
                   !rebelPreview.Contains("Patronage Net Breakdown", StringComparison.Ordinal) &&
                   !rebelPreview.Contains("Known Empire Patronage Stocks", StringComparison.Ordinal),
                $"FormatSphereAndMinor must suppress dead patronage net/stocks tables for cityless rebel:\n{rebelPreview}");

            var settledResp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Viewer = 0, GameId = "game-r14a", LoadId = "load-r14a", Turn = 356, Kind = EmpirePreviewChecks.SphereMinorKind, MinorEmpireIndex = 5 },
                SandboxFrame = 6102, Succeeded = true, RequestStatus = "Completed",
                SphereAndMinor = new SphereAndMinorPreviewDto
                {
                    MinorEmpireIndex = 5,
                    PatronageNetLines = new List<NativeBreakdownLineDto> { new() { Line = "Money Investment", GainExact = 2m, BaseValue = "Investment" } },
                    KnownEmpirePatronageStocks = new List<EmpirePatronageStockDto> { new() { EmpireIndex = 0, PatronageStockExact = 40m } }
                }
            };
            string settledPreview = NativeEmpirePreviewPanels.Format(view, settledResp);
            Assert(settledPreview.Contains("Patronage Net Breakdown (1)", StringComparison.Ordinal) &&
                   settledPreview.Contains("Known Empire Patronage Stocks (1)", StringComparison.Ordinal) &&
                   settledPreview.Contains("Stock=`40`", StringComparison.Ordinal),
                $"FormatSphereAndMinor must preserve patronage breakdown and stocks for settled minor:\n{settledPreview}");
        });

        runTest("DeepR14A-5: map_hex formats minor faction armies as Minor#5 (+ localized name when known) while keeping major empires as E1", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 80);
            view.Meta.NumberOfMajorEmpires = 4;
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Minoans",
                Status = "Zenith",
                IsPeaceful = true
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, Name = "Crete", OwnerEmpireIndex = -1, Claimed = false, AnyClaimableTile = true });
            int TileIdx(int col, int row) => row * view.Meta.WorldWidth + col;
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = TileIdx(10, 10), Column = 10, Row = 10, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland", MovementType = "Ground", MovementCost = 1f, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 2 } },
                new() { TileIndex = TileIdx(11, 10), Column = 11, Row = 10, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland", MovementType = "Ground", MovementCost = 1f, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 2 } },
                new() { TileIndex = TileIdx(10, 11), Column = 10, Row = 11, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland", MovementType = "Ground", MovementCost = 1f, NodeFlags = "Stoppable", BaseFims = new FimsDto { Food = 2 } }
            };
            view.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 9001UL, OwnerEmpireIndex = 5, TileIndex = TileIdx(10, 10), Column = 10, Row = 10, CombatStrength = 25f, CombatStrengthExact = 25m },
                new() { ArmyGuid = 9002UL, OwnerEmpireIndex = 6, TileIndex = TileIdx(11, 10), Column = 11, Row = 10, CombatStrength = 18f, CombatStrengthExact = 18m },
                new() { ArmyGuid = 9003UL, OwnerEmpireIndex = 1, TileIndex = TileIdx(10, 11), Column = 10, Row = 11, CombatStrength = 40f, CombatStrengthExact = 40m }
            };

            string hexOut = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, 2);
            Assert(hexOut.Contains("ForeignArmy:9001(Minor#5 Minoans,Str=25)", StringComparison.Ordinal) &&
                   !hexOut.Contains("ForeignArmy:9001(E5", StringComparison.Ordinal) &&
                   hexOut.Contains("ForeignArmy:9002(Minor#6,Str=18)", StringComparison.Ordinal) &&
                   !hexOut.Contains("ForeignArmy:9002(E6", StringComparison.Ordinal) &&
                   hexOut.Contains("ForeignArmy:9003(E1,Str=40)", StringComparison.Ordinal),
                $"map_hex must label minor armies as Minor#<id> (+ name when known) and keep major empires as E<id>:\n{hexOut}");
        });

        runTest("DeepR14A-6: cities panel targetId=\"outposts\" renders Owned Outposts cleanly (with outposts and with 0 outposts) without ERROR", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 30);
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL, Name = "Mycenae", Status = "City", IsCapital = true,
                    MainTerritoryIndex = 1, Column = 5, Row = 5, Population = 4f,
                    AttachableTerritories = new List<AttachableTerritoryDto>
                    {
                        new() { CampSettlementGuid = 2001UL, TerritoryIndex = 2, AttachCurrency = "Influence", AttachCost = 40f, AttachCostExact = 40m, CanAttachNow = true, FailureFlags = "None" }
                    }
                },
                new()
                {
                    SettlementGuid = 2001UL, Name = "Knossos", Status = "Camp",
                    MainTerritoryIndex = 2, Column = 8, Row = 6, Population = 1f, GrowthNet = 2f,
                    EvolveCityAction = new SettlementActionDto { ActionName = "EvolveToCity", IsAvailable = true, Cost = 160f, CostExact = 160m, FailureFlags = "None" }
                },
                new()
                {
                    SettlementGuid = 2002UL, Name = "Pylos", Status = "BeingSettled",
                    MainTerritoryIndex = 3, Column = 12, Row = 7, Population = 0f, GrowthNet = 0f
                }
            };

            string withOutposts = EnginePanelInspector.InspectPanel(view, "cities", "outposts");
            string upperCase = EnginePanelInspector.InspectPanel(view, "cities", "OUTPOSTS");
            Assert(!withOutposts.StartsWith("ERROR:", StringComparison.Ordinal) &&
                   withOutposts == upperCase &&
                   withOutposts.Contains("## Owned Outposts (2) [Filter=outposts]", StringComparison.Ordinal) &&
                   withOutposts.Contains("**Knossos** (`outpostId=2001`, Status=`Camp`, MainTerr=#2 @ (8,6))", StringComparison.Ordinal) &&
                   withOutposts.Contains("EvolveToCity=`True` (Cost=`160` Inf, Flags=`None`)", StringComparison.Ordinal) &&
                   withOutposts.Contains("Attach=[Mycenae(cityId=1001):", StringComparison.Ordinal) &&
                   withOutposts.Contains("**Pylos** (`outpostId=2002`, Status=`BeingSettled`, MainTerr=#3 @ (12,7))", StringComparison.Ordinal) &&
                   !withOutposts.Contains("`outpostId=1001`", StringComparison.Ordinal),
                $"cities targetId=\"outposts\" must list owned outposts with evolve/attach details and exclude cities:\n{withOutposts}");

            // Zero outposts case (only City remaining)
            view.Settlements.RemoveAll(s => !string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase));
            string noOutposts = EnginePanelInspector.InspectPanel(view, "cities", "outposts");
            Assert(!noOutposts.StartsWith("ERROR:", StringComparison.Ordinal) &&
                   noOutposts.Contains("## Owned Outposts (0) [Filter=outposts]", StringComparison.Ordinal) &&
                   noOutposts.Contains("No owned Outposts.", StringComparison.Ordinal),
                $"cities targetId=\"outposts\" with 0 outposts must emit clean zero-state message without ERROR:\n{noOutposts}");

            // Exact city literally named "Outposts" still resolves to that city
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3001UL, Name = "Outposts", Status = "City", MainTerritoryIndex = 4 });
            string namedCity = EnginePanelInspector.InspectPanel(view, "cities", "outposts");
            Assert(namedCity.Contains("(`cityId=3001`, Status=`City`", StringComparison.Ordinal),
                $"Real city named 'Outposts' must still resolve via MapIdentity.OwnCity:\n{namedCity}");
        });

        runTest("DeepR14A-7: Source hygiene and strict line caps across all Round 14A owned files", () =>
        {
            string root = FindRepoRoot();
            var ownedLimits = new (string RelPath, int MaxLines, bool CheckSourceHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound13AWarSupportSurrenderVassalsTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound14AEconomyCompactionDiplomacyMinorsHexTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in ownedLimits)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 14A owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 14A owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 14A production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
