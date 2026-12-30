using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class ZeroHardcodingPurge4Tests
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

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.20", int eraIndex = 1)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = "game-purge4",
                LoadId = "load-purge4",
                SandboxFrame = 2400,
                Turn = 18,
                WorldWidth = 10,
                WorldHeight = 10,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Babylonians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                OwnFame = 400f,
                OwnFameExact = 400m,
                FameLeaderboardEnabled = true,
                OwnFameRank = 1
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = eraIndex,
                CurrentFactionName = eraIndex == 0 ? "Tribe" : "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = eraIndex == 0 ? "Neolithic Tribe" : "Babylonians",
                AffinityOrientation = eraIndex == 0 ? "None" : "Builder",
                EraStarsEarned = 1,
                EraStarsRequired = eraIndex == 0 ? 1 : 7
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 250f,
                MoneyNet = 20f,
                InfluenceStock = 1500f,
                InfluenceNet = 30f,
                ResearchNet = 25f,
                CityCap = 3,
                CityCountingTowardCap = 1
            },
            Settlements = new List<SettlementCompleteState>
            {
                new SettlementCompleteState
                {
                    SettlementGuid = 901UL,
                    Name = "Babylon",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    Column = 5,
                    Row = 5,
                    TileIndex = 55,
                    MainTerritoryIndex = 2,
                    AttachedTerritoryIndices = new List<int> { 2 },
                    Population = 5,
                    PopulationLimit = 10,
                    Yields = new FimsDto { Food = 20f, Industry = 18f, Money = 10f, Science = 15f }
                }
            }
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        run("ZeroHardcodingPurge4-1: MapHexAndPinsLens treats RawTileYieldsFilteredInBridge==true as authoritative (skips legacy 1.99..2.01f terrain heuristic) while null + <0.6.14 preserves legacy sanitizer", () =>
        {
            EmpireCompleteHumanView BuildHexView(string bridgeVersion, string gameId, string loadId, bool? rawFiltered)
            {
                var v = BuildBaseView(bridgeVersion: bridgeVersion, eraIndex: 1);
                v.Meta.GameId = gameId;
                v.Meta.LoadId = loadId;
                v.Map.HexTilesIncluded = true;
                v.Map.RawTileYieldsFilteredInBridge = rawFiltered;
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new TerritoryCompleteState
                    {
                        TerritoryIndex = 1,
                        Name = "WildSteppe",
                        Claimed = false,
                        OwnerEmpireIndex = -1
                    }
                };
                v.Map.ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState
                    {
                        TileIndex = 23,
                        Column = 3,
                        Row = 2,
                        TerritoryIndex = 1,
                        VisibilityState = "LiveVisible",
                        TerrainType = "TerrainType_DryGrass",
                        Elevation = 1,
                        IsWater = false,
                        HasRiver = false,
                        MovementType = "Land",
                        MovementCost = 1f,
                        NodeFlags = "Stoppable",
                        BaseFims = new FimsDto { Food = 1f, Industry = 1f, Money = 0f, Science = 2f }
                    }
                };
                return v;
            }

            // (a) Explicit Bridge flag == true skips legacy 1.99..2.01f sanitizer even on Bridge < 0.6.14
            var filteredOldVer = BuildHexView("0.6.13", "game-old", "load-old", rawFiltered: true);
            string filteredOut = LiveMapDatabase.ExecuteMapHex(filteredOldVer, 3, 2, null, null, 0);
            Assert(filteredOut.Contains("Base:[F:+1, I:+1, S:+2]", StringComparison.Ordinal),
                $"RawTileYieldsFilteredInBridge==true must skip legacy 1.99..2.01f sanitizer and preserve real BaseFims Science.\nOutput:\n{filteredOut}");

            // (b) Explicit Bridge flag == true skips legacy sanitizer even on unversioned offline fixture
            var filteredUnversioned = BuildHexView(string.Empty, string.Empty, string.Empty, rawFiltered: true);
            string filteredUnverOut = LiveMapDatabase.ExecuteMapHex(filteredUnversioned, 3, 2, null, null, 0);
            Assert(filteredUnverOut.Contains("Base:[F:+1, I:+1, S:+2]", StringComparison.Ordinal),
                $"RawTileYieldsFilteredInBridge==true on unversioned fixture must skip legacy heuristic.\nOutput:\n{filteredUnverOut}");

            // (c) Legacy archive (RawTileYieldsFilteredInBridge == null and Bridge < 0.6.14) preserves 1.99..2.01f sanitizer
            var legacyArchive = BuildHexView("0.6.13", "game-old", "load-old", rawFiltered: null);
            string legacyOut = LiveMapDatabase.ExecuteMapHex(legacyArchive, 3, 2, null, null, 0);
            Assert(legacyOut.Contains("Base:[F:+1, I:+1]", StringComparison.Ordinal) &&
                   !legacyOut.Contains("S:+2", StringComparison.Ordinal),
                $"Legacy <0.6.14 archive with RawTileYieldsFilteredInBridge==null must still sanitize isolated 2.0 Science on DryGrass.\nOutput:\n{legacyOut}");
        });

        run("ZeroHardcodingPurge4-2: CivicEffectsPopulatedByBridge==true uses native EffectLines/CostModifierLines directly and skips binary assetbundle fallback while legacy null preserves fallback", () =>
        {
            // (a) Native Bridge-populated civic effects render directly (including CostModifierLines and custom unlocked actions)
            var nativeView = BuildBaseView(bridgeVersion: "0.6.20");
            nativeView.CultureAndCivics.EnactCivicInfluenceCost = 100f;
            nativeView.CultureAndCivics.EnactCivicInfluenceCostExact = 100m;
            nativeView.CultureAndCivics.CanAffordEnactCivic = true;
            nativeView.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
            nativeView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new CivicStateDto
                {
                    DefinitionName = "Civics_Mod_Custom01",
                    LocalizedName = "Maritime Charter",
                    Status = "Available",
                    CanEnactNow = true,
                    IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new CivicChoiceDto
                        {
                            ChoiceIndex = 0,
                            Name = "Civics_Mod_Custom01_Choice01",
                            LocalizedName = "Free Harbors",
                            ShiftAxis = "Economic",
                            LocalizedShiftAxis = "Economic",
                            ShiftDelta = 3,
                            EffectLines = new List<string>
                            {
                                "+15% Money on Harbors",
                                "Unlocks action Maritime Expedition"
                            },
                            CostModifierLines = new List<string>
                            {
                                "-20% Production Cost on Naval Units"
                            }
                        }
                    }
                },
                new CivicStateDto
                {
                    DefinitionName = "Civics_Army04",
                    LocalizedName = "Conquered Empires",
                    Status = "Available",
                    CanEnactNow = true,
                    IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new CivicChoiceDto
                        {
                            ChoiceIndex = 0,
                            Name = "Civics_Army04_Choice01",
                            LocalizedName = "Anti-Imperialists",
                            ShiftAxis = "Geopolitical",
                            LocalizedShiftAxis = "Geopolitical",
                            ShiftDelta = 5
                            // Deliberately empty EffectLines/CostModifierLines to prove binary AssetBundle scraper is skipped!
                        }
                    }
                }
            };

            string nativePanel = EnginePanelInspector.InspectPanel(nativeView, "civics", null);
            Assert(nativePanel.Contains("+15% Money on Harbors", StringComparison.Ordinal) &&
                   nativePanel.Contains("Unlocks action Maritime Expedition", StringComparison.Ordinal) &&
                   nativePanel.Contains("-20% Production Cost on Naval Units", StringComparison.Ordinal),
                $"CivicEffectsPopulatedByBridge==true must render native EffectLines & CostModifierLines directly.\nPanel:\n{nativePanel}");

            Assert(!nativePanel.Contains("Prohibits action Vassalize Empire", StringComparison.Ordinal) &&
                   !nativePanel.Contains("Frees all your current Vassals", StringComparison.Ordinal),
                $"CivicEffectsPopulatedByBridge==true must NOT invoke binary AssetBundle CivicChoiceSupplementaryEffects fallback.\nPanel:\n{nativePanel}");

            // (b) Legacy view (CivicEffectsPopulatedByBridge == null) preserves binary AssetBundle fallback when installed
            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%ForceAntiImperialism")))
            {
                var legacyView = BuildBaseView(bridgeVersion: "0.6.17");
                legacyView.CultureAndCivics.CivicEffectsPopulatedByBridge = null;
                legacyView.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    new CivicStateDto
                    {
                        DefinitionName = "Civics_Army04",
                        LocalizedName = "Conquered Empires",
                        Status = "Available",
                        CanEnactNow = true,
                        IsReversible = true,
                        Choices = new List<CivicChoiceDto>
                        {
                            new CivicChoiceDto
                            {
                                ChoiceIndex = 0,
                                Name = "Civics_Army04_Choice01",
                                LocalizedName = "Anti-Imperialists",
                                ShiftAxis = "Geopolitical",
                                LocalizedShiftAxis = "Geopolitical",
                                ShiftDelta = 5
                            }
                        }
                    }
                };
                string legacyPanel = EnginePanelInspector.InspectPanel(legacyView, "civics", null);
                Assert(legacyPanel.Contains("Frees all your current Vassals", StringComparison.Ordinal) &&
                       legacyPanel.Contains("Prohibits action Vassalize Empire", StringComparison.Ordinal),
                    $"Legacy CivicEffectsPopulatedByBridge==null must preserve supplementary fallback.\nPanel:\n{legacyPanel}");
            }
        });

        run("ZeroHardcodingPurge4-3: Native EraStarDto.IsAffinityStar, LocalizedDescription, and LocalizedOrientation take precedence (including modded orientations) while null falls back cleanly", () =>
        {
            var manuals = new ManualRepository();

            // (a) Era 0 Neolithic: native LocalizedDescription & LocalizedOrientation beat hardcoded Era 0 metric strings
            var era0View = BuildBaseView(bridgeVersion: "0.6.20", eraIndex: 0);
            var nativeGrowth = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Prehistoric_Growth",
                LocalizedName = "Growth Star",
                Orientation = "Farmer",
                LocalizedOrientation = "Forager",
                LocalizedDescription = "Reach 5 Population in your Tribe.",
                IsAffinityStar = false,
                UnlockedLevel = 0,
                MaxLevel = 1,
                CurrentScore = 2f,
                CurrentScoreExact = 2m,
                NextThreshold = 5f,
                NextThresholdExact = 5m,
                FameRewardKnown = true,
                FameReward = 100f,
                FameRewardExact = 100m
            };
            var nativeKnowledge = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Prehistoric_Knowledge",
                LocalizedName = "Knowledge Star",
                Orientation = "Scientist",
                LocalizedOrientation = "Lorekeeper",
                LocalizedDescription = "Collect 10 Curiosities.",
                IsAffinityStar = false,
                UnlockedLevel = 0,
                MaxLevel = 1,
                CurrentScore = 3f,
                CurrentScoreExact = 3m,
                NextThreshold = 10f,
                NextThresholdExact = 10m,
                FameRewardKnown = true,
                FameReward = 100f,
                FameRewardExact = 100m
            };
            era0View.EraAndCulture.EraStars = new List<EraStarDto> { nativeGrowth, nativeKnowledge };

            Assert(EnginePanelInspector.GetEra0NeolithicStarMetric(nativeGrowth) == "Reach 5 Population in your Tribe." &&
                   EnginePanelInspector.GetEra0NeolithicStarMetric(nativeKnowledge) == "Collect 10 Curiosities.",
                "GetEra0NeolithicStarMetric must prefer EraStarDto.LocalizedDescription over hardcoded Era 0 strings.");

            string shortGrowth = EnginePanelInspector.FormatEra0NeolithicStarShortLabel(nativeGrowth);
            Assert(shortGrowth == "Growth Star [`Forager` / Reach 5 Population in your Tribe.]",
                $"FormatEra0NeolithicStarShortLabel must prefer LocalizedOrientation & LocalizedDescription. Got: '{shortGrowth}'");

            string era0Panel = EnginePanelInspector.InspectPanel(era0View, "cultures", "stars");
            Assert(era0Panel.Contains("Forager 0/1", StringComparison.Ordinal) &&
                   era0Panel.Contains("Lorekeeper 0/1", StringComparison.Ordinal) &&
                   era0Panel.Contains("[Metric: Reach 5 Population in your Tribe.]", StringComparison.Ordinal) &&
                   era0Panel.Contains("[Metric: Collect 10 Curiosities.]", StringComparison.Ordinal) &&
                   !era0Panel.Contains("Tribe Pop (grown via Food Curiosities & hunts)", StringComparison.Ordinal) &&
                   !era0Panel.Contains("Knowledge Curiosities collected — NOT technologies", StringComparison.Ordinal),
                $"Era 0 cultures panel must use native LocalizedDescription & LocalizedOrientation.\nPanel:\n{era0Panel}");

            var (era0Prompt, _) = TurnPromptAssembler.Assemble(era0View, manuals);
            Assert(era0Prompt.Contains("Growth Star [`Forager` / Reach 5 Population in your Tribe.]", StringComparison.Ordinal) &&
                   era0Prompt.Contains("Knowledge Star [`Lorekeeper` / Collect 10 Curiosities.]", StringComparison.Ordinal),
                $"CoreAndEconomyPromptSection must render native Era 0 LocalizedOrientation & LocalizedDescription.\nPrompt:\n{era0Prompt}");

            // (b) Era 1+: IsAffinityStar true/false overrides hardcoded 8-affinity map (including custom/modded orientations)
            var era1View = BuildBaseView(bridgeVersion: "0.6.20", eraIndex: 1);
            era1View.EraAndCulture.AffinityOrientation = "Builder";
            var moddedAffinityStar = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Mod_Starfarer",
                LocalizedName = "Starfarer Star",
                Orientation = "Starfarer",
                LocalizedOrientation = "Starfarer (Mod)",
                LocalizedDescription = "Chart 4 Starlanes.",
                IsAffinityStar = true,
                UnlockedLevel = 1,
                MaxLevel = 3,
                CurrentScore = 2f,
                CurrentScoreExact = 2m,
                NextThreshold = 4f,
                NextThresholdExact = 4m,
                FameRewardKnown = true,
                FameReward = 300f,
                FameRewardExact = 300m
            };
            var nonBonusBuilderStar = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Era1_BuilderNoBonus",
                LocalizedName = "Builder Star",
                Orientation = "Builder",
                LocalizedOrientation = "Master Builder",
                LocalizedDescription = "Complete 8 Districts.",
                IsAffinityStar = false,
                UnlockedLevel = 0,
                MaxLevel = 3,
                CurrentScore = 3f,
                CurrentScoreExact = 3m,
                NextThreshold = 8f,
                NextThresholdExact = 8m,
                FameRewardKnown = true,
                FameReward = 100f,
                FameRewardExact = 100m
            };
            era1View.EraAndCulture.EraStars = new List<EraStarDto> { moddedAffinityStar, nonBonusBuilderStar };

            Assert(EnginePanelInspector.IsAffinityEraStar(moddedAffinityStar, "Builder") &&
                   !EnginePanelInspector.IsAffinityEraStar(nonBonusBuilderStar, "Builder"),
                "IsAffinityEraStar(EraStarDto, string) must obey explicit IsAffinityStar true/false over hardcoded string map.");

            Assert(EraProgress.AffinityBadge(moddedAffinityStar, era1View.EraAndCulture.EraStars, "Builder").Contains("**[AFFINITY STAR]**", StringComparison.Ordinal) &&
                   EraProgress.AffinityBadge(nonBonusBuilderStar, era1View.EraAndCulture.EraStars, "Builder") == string.Empty,
                "EraProgress.AffinityBadge must obey explicit EraStarDto.IsAffinityStar true/false.");

            string era1Panel = EnginePanelInspector.InspectPanel(era1View, "cultures", "stars");
            Assert(era1Panel.Contains("Starfarer (Mod)* 1/3", StringComparison.Ordinal) &&
                   era1Panel.Contains("Master Builder 0/3", StringComparison.Ordinal) &&
                   !era1Panel.Contains("Master Builder*", StringComparison.Ordinal) &&
                   era1Panel.Contains("[Metric: Chart 4 Starlanes.]", StringComparison.Ordinal) &&
                   era1Panel.Contains("[Metric: Complete 8 Districts.]", StringComparison.Ordinal),
                $"Era 1 cultures panel must apply native IsAffinityStar, LocalizedOrientation, and LocalizedDescription.\nPanel:\n{era1Panel}");

            var (era1Prompt, _) = TurnPromptAssembler.Assemble(era1View, manuals);
            Assert(era1Prompt.Contains("Starfarer (Mod) [AFFINITY]:", StringComparison.Ordinal) &&
                   era1Prompt.Contains("Master Builder:", StringComparison.Ordinal) &&
                   !era1Prompt.Contains("Master Builder [AFFINITY]", StringComparison.Ordinal),
                $"CoreAndEconomyPromptSection must honor native IsAffinityStar & LocalizedOrientation.\nPrompt:\n{era1Prompt}");

            // (c) Legacy null fields fall back cleanly to pre-existing behavior
            var legacyNeo = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Prehistoric_Knowledge",
                LocalizedName = "Knowledge Star",
                Orientation = "Scientist"
            };
            var legacyFarmer = new EraStarDto
            {
                DefinitionName = "Fame_EraStar_Era1_Agrarian",
                LocalizedName = "Agrarian Star",
                Orientation = "Farmer",
                UnlockedLevel = 0,
                MaxLevel = 3,
                FameReward = 150f
            };
            Assert(EnginePanelInspector.GetEra0NeolithicStarMetric(legacyNeo) == "Knowledge Curiosities collected — NOT technologies" &&
                   EnginePanelInspector.IsAffinityEraStar(legacyFarmer, "Agrarian") &&
                   EraProgress.AffinityBadge(legacyFarmer, new List<EraStarDto> { legacyFarmer }, "Agrarian").Contains("**[AFFINITY STAR]**", StringComparison.Ordinal),
                "Legacy EraStarDto with null native fields must fall back cleanly.");
        });

        run("ZeroHardcodingPurge4-4: Bridge/Contract hygiene (<=980 lines, C# 7.3 compatible, zero LocalEmpire/EffectMapper, native bindings wired)", () =>
        {
            string root = FindRepoRoot();
            string[] allOwned =
            {
                "src/HumankindArena.Contracts/MapAndSettlementModels.cs",
                "src/HumankindArena.Contracts/ProgressionAndSocietyModels.cs",
                "src/HumankindLLMBridge/CivicChoiceNativeEffects.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs",
                "src/HumankindLLMBridge/Extractors/EraStarProgress.cs",
                "src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs",
                "src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs",
                "src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs",
                "src/HumankindArena.CliHost/EraProgress.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs",
                "src/HumankindArena.Orchestrator/Tests/ZeroHardcodingPurge4Tests.cs"
            };

            foreach (string rel in allOwned)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned file missing: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 980, $"Owned file {rel} has {lineCount} lines (strict cap <= 980).");
            }

            string[] bridgeAndContracts =
            {
                "src/HumankindArena.Contracts/MapAndSettlementModels.cs",
                "src/HumankindArena.Contracts/ProgressionAndSocietyModels.cs",
                "src/HumankindLLMBridge/CivicChoiceNativeEffects.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs",
                "src/HumankindLLMBridge/Extractors/EraStarProgress.cs"
            };

            foreach (string rel in bridgeAndContracts)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string code = StripCSharpComments(File.ReadAllText(full));
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must contain zero LocalEmpire references.");
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must contain zero EffectMapper references.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\busing\s+var\b") &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                    $"{rel} must stay strictly C# 7.3 compatible (block-scoped namespace, no C# 8+ syntax).");

                if (rel.Contains("/Extractors/", StringComparison.Ordinal))
                {
                    foreach (string forbidden in new[] { "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                        Assert(!code.Contains(forbidden, StringComparison.Ordinal),
                            $"Extractor file {rel} must never reference `{forbidden}`.");
                }
            }

            string mapExt = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs")));
            Assert(mapExt.Contains("RawTileYieldsFilteredInBridge = rawYields != null;", StringComparison.Ordinal),
                "MapAndSettlementExtractor must explicitly set RawTileYieldsFilteredInBridge = rawYields != null.");

            string socExt = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));
            Assert(socExt.Contains("CivicEffectsPopulatedByBridge = CivicChoiceNativeEffects.IsDatabaseReady();", StringComparison.Ordinal) &&
                   socExt.Contains("CivicChoiceNativeEffects.Populate(choiceDto, cvDto.DefinitionName, c);", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor must populate CivicEffectsPopulatedByBridge and call CivicChoiceNativeEffects.Populate.");

            string civicNative = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.cs")));
            Assert(civicNative.Contains("CacheLock", StringComparison.Ordinal) &&
                   civicNative.Contains("Databases.CurrentRevision", StringComparison.Ordinal) &&
                   civicNative.Contains("Databases.GetDatabase<CivicDefinition>(false)", StringComparison.Ordinal) &&
                   civicNative.Contains("Databases.GetDatabase<DescriptorEvaluation>(false)", StringComparison.Ordinal) &&
                   civicNative.Contains("Databases.GetDatabase<CostModifierEvaluation>(false)", StringComparison.Ordinal) &&
                   civicNative.Contains("SimulationEventEffect_UnlockAction", StringComparison.Ordinal) &&
                   civicNative.Contains("SimulationEventEffect_ProhibitAction", StringComparison.Ordinal) &&
                   !civicNative.Contains("24 =>", StringComparison.Ordinal) &&
                   !civicNative.Contains("34 =>", StringComparison.Ordinal),
                "CivicChoiceNativeEffects must be lock-protected, revision-cached, native-DB driven, and free of hardcoded ActionType integer tables.");

            string eraStarExt = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EraStarProgress.cs")));
            Assert(eraStarExt.Contains("Databases.GetDatabase<EraStarDefinition>(false)", StringComparison.Ordinal) &&
                   eraStarExt.Contains("EnableGameplayOrientationBonus", StringComparison.Ordinal) &&
                   eraStarExt.Contains("Databases.GetDatabase<UIMapper>(false)", StringComparison.Ordinal) &&
                   eraStarExt.Contains("star.IsAffinityStar =", StringComparison.Ordinal) &&
                   eraStarExt.Contains("star.LocalizedDescription =", StringComparison.Ordinal) &&
                   eraStarExt.Contains("star.LocalizedOrientation =", StringComparison.Ordinal),
                "EraStarProgress must resolve EraStarDefinition/UIMapper natively and populate IsAffinityStar, LocalizedDescription, and LocalizedOrientation.");
        });
    }
}
